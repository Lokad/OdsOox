using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Development-only, bounded symbolic checks for live-list and comparison-bound fixtures.
// Coordinates and original name dependencies are intent, even when copied cells
// happen to contain the same choices. This reader never evaluates source cells.
public static class ReferencedValidationExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace x14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
        XNamespace xm = "http://schemas.microsoft.com/office/excel/2006/main";
        var roots = Links("").Where(n => (string?)n.Attribute("Type") == r.NamespaceName + "/officeDocument" && n.Attribute("TargetMode") is null).ToArray();
        Require(roots.Length == 1, "Live-list workbook root differs."); if (roots.Length != 1) { return errors; }
        var bookPart = Target("", roots[0]); var book = Read(bookPart); var links = Links(bookPart);
        var sheets = book.Root?.Element(s + "sheets")?.Elements(s + "sheet").ToArray() ?? [];
        var names = book.Root?.Element(s + "definedNames")?.Elements(s + "definedName").ToArray() ?? [];
        var comparison = intent.TryGetProperty("liveBounds", out var boundsIntent);
        var expected = (comparison ? boundsIntent : intent.GetProperty("liveLists")).EnumerateArray().ToArray();
        ValidationExpectations.CheckDateSystem(book, intent, errors);
        var originals = intent.GetProperty("namedReferences").GetProperty("names").EnumerateArray().ToArray();
        var authoredSheetCount = intent.GetProperty("namedReferences").GetProperty("sheets").GetArrayLength();
        var usedAuxiliary = new HashSet<XElement>(); var covered = new HashSet<(string Sheet, string Address)>();
        var worksheetParts = new Dictionary<int, XDocument>();
        var projections = new Dictionary<int, HashSet<XElement>>();
        var lookup = new ValidationProjectionIntent(authoredSheetCount, sheets, Worksheet, errors);
        for (var sheetIndex = 0; sheetIndex < sheets.Length; sheetIndex++)
        {
            var sheet = sheets[sheetIndex];
            var sheetName = Name(sheet); var sheetExpected = expected.Where(n => n.GetProperty("sheet").GetString() == sheetName).ToArray();
            if (Worksheet(sheetIndex) is not { } doc) { continue; }
            var legacy = doc.Root?.Elements(s + "dataValidations").ToArray() ?? [];
            var extended = doc.Root?.Elements(s + "extLst").Elements(s + "ext").Elements(x14 + "dataValidations").ToArray() ?? [];
            Require(legacy.Length <= 1 && extended.Length <= 1 && (legacy.Length + extended.Length == 0) == (sheetExpected.Length == 0),
                "Live-list validation collection differs.");
            foreach (var container in legacy.Concat(extended))
            {
                var isExtended = container.Name.Namespace == x14;
                Require(!isExtended || !comparison && (string?)container.Parent?.Attribute("uri") == "{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}",
                    "The extended list validation is outside its native worksheet extension.");
                var ns = isExtended ? x14 : s;
                var rules = container.Elements(ns + "dataValidation").ToArray();
                if (container.Attribute("count") is { } count) { Require(uint.TryParse(count.Value, out var n) && n == rules.Length, "Live-list declared rule count differs."); }
                foreach (var rule in rules)
                {
                    if (!comparison) { Require((string?)rule.Attribute("type") == "list", "A live-list rule changed validation type."); }
                    var formula = isExtended ? rule.Elements(x14 + "formula1").Elements(xm + "f").ToArray() : rule.Elements(s + "formula1").ToArray();
                    Require(formula.Length <= 1, "Live-list source formula differs.");
                    if (formula.Length > 1) { continue; }
                    var targets = isExtended ? rule.Element(xm + "sqref")?.Value : (string?)rule.Attribute("sqref");
                    var addresses = (targets ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    Require(addresses.Length != 0, "A live-list rule lacks target cells.");
                    if (addresses.Length == 0 || !Address(addresses[0].Split(':')[0], out var originRow, out var originColumn)) { continue; }
                    foreach (var address in addresses)
                    {
                        var endpoints = address.Split(':');
                        if (endpoints.Length is < 1 or > 2 || !Address(endpoints[0], out var top, out var left) || !Address(endpoints[^1], out var bottom, out var right) || top > bottom || left > right)
                        { Require(false, "A live-list target rectangle is invalid."); continue; }
                        // Bound enumeration by authored bindings, before walking a mutated area.
                        if ((long)(bottom - top + 1) * (right - left + 1) > sheetExpected.Length)
                        { Require(false, "A live-list target rectangle exceeds authored bindings."); continue; }
                        for (var row = top; row <= bottom; row++)
                        {
                            for (var column = left; column <= right; column++)
                            {
                                var cell = Cell(row, column); var matches = sheetExpected.Where(n => n.GetProperty("address").GetString() == cell).ToArray();
                                if (matches.Length != 1) { Require(false, "An unexpected cell acquired list validation."); continue; }
                                var spec = matches[0]; covered.Add((sheetName, cell));
                                var custom = comparison && spec.GetProperty("type").GetString() == "custom";
                                var typed = comparison && spec.GetProperty("type").GetString() is not ("none" or "list" or "custom");
                                var nativeBlank = Boolean(rule, "allowBlank", false);
                                Require(typed ? !nativeBlank || spec.GetProperty("allowBlank").GetBoolean() : nativeBlank == (!custom && spec.GetProperty("allowBlank").GetBoolean()), "Live-list native empty-cell policy differs.");
                                if (!comparison) { Require(!Boolean(rule, "showDropDown", false) == spec.GetProperty("showList").GetBoolean(), "Live-list dropdown suppression differs."); }
                                Message(rule, spec.GetProperty("help"), false); Message(rule, spec.GetProperty("error"), true);
                                if (comparison && spec.GetProperty("type").GetString() == "none")
                                { Require((string?)rule.Attribute("type") == "none" && formula.Length == 0 && !rule.Elements(s + "formula2").Any(), "An unconstrained validation acquired criteria."); continue; }
                                Require(formula.Length == 1, "Live-list source formula differs."); if (formula.Length != 1) { continue; }
                                NameValue? blankFirst = null; NameValue? blankSecond = null;
                                var namedOperand = false;
                                if (comparison)
                                {
                                    Require((string?)rule.Attribute("type") == spec.GetProperty("type").GetString(), "Comparison validation type differs.");
                                    if (spec.GetProperty("type").GetString() != "custom")
                                    { Require(((string?)rule.Attribute("operator") ?? "between") == spec.GetProperty("operator").GetString(), "Comparison validation operator differs."); }
                                    Operand(formula[0], spec.GetProperty("first"));
                                    var second = rule.Elements(s + "formula2").ToArray();
                                    if (spec.TryGetProperty("second", out var upper))
                                    { Require(second.Length == 1, "A comparison upper bound differs."); if (second.Length == 1) { Operand(second[0], upper); } }
                                    else { Require(second.Length == 0, "A comparison acquired an upper bound."); }
                                    if (typed) { Require(nativeBlank ? !namedOperand : BlankAccepted(spec.GetProperty("operator").GetString() ?? "between", blankFirst, blankSecond) == spec.GetProperty("allowBlank").GetBoolean(), "Native empty-cell acceptance differs or named criteria can be bypassed."); }
                                }
                                else { Operand(formula[0], spec); }

                                void Operand(XElement node, JsonElement wanted)
                                {
                                    var dependencies = new HashSet<XElement>(); var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                    var text = ContentExpectations.DecodeXstring(node.Value);
                                    var origin = new NameCell(originRow, originColumn);
                                    Func<string, IReadOnlyList<NameValue>, NameValue?>? extensions = isExtended
                                        ? (operation, args) => lookup.Read(operation, args, sheetName, false) : null;
                                    var value = Evaluate(text, sheetName, sheetName, row, column, origin, false, [], dependencies, missing, extensions);
                                    if (isExtended && row == top && column == left)
                                    {
                                        var outside = Evaluate(text, sheetName, sheetName, row, column, origin, false, [], dependencies, missing,
                                            (operation, args) => lookup.Read(operation, args, sheetName, true));
                                        Require(outside.Area is { } error && lookup.IsFallback(error), "An uncovered list lost its physical error fallback.");
                                    }
                                    namedOperand |= dependencies.Count != 0 || missing.Count != 0;
                                    if (typed)
                                    {
                                        var bound = SplitBound(value, new(sheetName, row, column, row, column)); value = bound.Body;
                                        if (node.Name.LocalName == "formula1") { blankFirst = bound.Blank; } else { blankSecond = bound.Blank; }
                                    }
                                    if (wanted.TryGetProperty("literal", out var literal))
                                    { Require(LiteralMatches(value, literal.GetString() ?? ""), "A comparison literal differs."); return; }
                                    if (wanted.TryGetProperty("blankOnly", out var blankOnly) && blankOnly.GetBoolean())
                                    { Require(BlankOnlyMatches(value, new(sheetName, row, column, row, column)), "An empty-only constraint lost its current-cell binding."); }
                                    else if (wanted.TryGetProperty("predicate", out var predicate))
                                    {
                                        Require(PredicateMatches(value, predicate, spec.GetProperty("allowBlank").GetBoolean(), new(sheetName, row, column, row, column)), sheetName + "!" + cell + ": validation predicate logical/error/blank policy or live expression differs.");
                                    }
                                    else if (wanted.TryGetProperty("expression", out var expression))
                                    { Require(ExpressionMatches(value, expression), "A validation expression's operators, literals or live operands differ."); }
                                    else if (wanted.TryGetProperty("area", out var area))
                                    {
                                        var bounds = area.GetProperty("bounds").EnumerateArray().Select(n => n.GetInt32()).ToArray();
                                        var resolved = !comparison && value.Area is { } list ? ProjectedSource(list) : value.Area;
                                        Require(resolved is { } actual && string.Equals(actual.Sheet, area.GetProperty("sheet").GetString(), StringComparison.OrdinalIgnoreCase)
                                            && actual.Top == bounds[0] && actual.Left == bounds[1] && actual.Bottom == bounds[2] && actual.Right == bounds[3],
                                            sheetName + "!" + cell + ": validation source area/caller differs.");
                                    }
                                    else if (wanted.TryGetProperty("number", out var number)) { Require(value.Number == number.GetInt64(), "A named scalar validation source differs."); }
                                    else if (wanted.TryGetProperty("unresolved", out var unresolved) && unresolved.GetBoolean()) { Require(value.Error == "#NAME?", "An unresolved validation source became bound."); }
                                    else { throw new InvalidDataException("Missing authored validation operand intent."); }
                                    if (wanted.TryGetProperty("dependency", out var dependency))
                                    {
                                        var identity = dependency.GetProperty("name").GetString() ?? "";
                                        var scope = dependency.TryGetProperty("scopeSheet", out var scopeSheet) ? SheetIndex(scopeSheet.GetString() ?? "") : (int?)null;
                                        var selected = Select(identity, scope);
                                        Require(selected.Length == 1 ? dependencies.Contains(selected[0]) : selected.Length == 0 && missing.Contains(identity), "A validation lost its original named-source dependency/scope.");
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
        Require(covered.Count == expected.Length, "An original live-list binding is missing.");
        var auxiliary = new HashSet<(string Name, int? Scope)>();
        foreach (var name in usedAuxiliary)
        {
            Require(Boolean(name, "hidden", false), "An auxiliary source name is not hidden.");
            Require(!Boolean(name, "function", false) && !Boolean(name, "vbProcedure", false), "An auxiliary source name acquired executable behavior.");
            auxiliary.Add((Name(name), Scope(name)));
        }
        var helperSheets = projections.Keys.Concat(lookup.UsedCells.Keys).Distinct().ToArray();
        foreach (var index in helperSheets)
        {
            Require((string?)sheets[index].Attribute("state") == "veryHidden", "A projection worksheet is visible.");
            var cells = worksheetParts[index].Descendants(s + "c").ToHashSet();
            cells.ExceptWith(projections.GetValueOrDefault(index) ?? []);
            cells.ExceptWith(lookup.UsedCells.GetValueOrDefault(index) ?? []);
            Require(cells.Count == 0, "A projection worksheet has unused or unexpected cells.");
        }
        if (projections.Count != 0)
        {
            var metadata = links.Where(n => (string?)n.Attribute("Type") == r.NamespaceName + "/sheetMetadata" && n.Attribute("TargetMode") is null).ToArray();
            Require(metadata.Length == 1, "A projection workbook lacks its live array metadata relationship.");
            if (metadata.Length == 1)
            {
                var part = Read(Target(bookPart, metadata[0]));
                XNamespace xda = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray";
                Require((string?)part.Root?.Element(s + "metadataTypes")?.Elements(s + "metadataType").SingleOrDefault()?.Attribute("name") == "XLDAPR"
                    && (string?)part.Descendants(xda + "dynamicArrayProperties").SingleOrDefault()?.Attribute("fDynamic") is "1" or "true"
                    && part.Root?.Element(s + "cellMetadata")?.Descendants(s + "rc").SingleOrDefault() is { } entry
                    && (string?)entry.Attribute("t") == "1" && (string?)entry.Attribute("v") == "0", "A projection workbook's dynamic array metadata differs.");
            }
        }
        errors.AddRange(RelativeNameExpectations.Check(path, intent, auxiliary, helperSheets.Select(i => Name(sheets[i])).ToHashSet()));
        return errors;

        XDocument? Worksheet(int index)
        {
            if (worksheetParts.TryGetValue(index, out var known)) { return known; }
            var relations = links.Where(n => (string?)n.Attribute("Id") == (string?)sheets[index].Attribute(r + "id")
                && (string?)n.Attribute("Type") == r.NamespaceName + "/worksheet" && n.Attribute("TargetMode") is null).ToArray();
            Require(relations.Length == 1, "Live-list worksheet relationship differs.");
            if (relations.Length != 1) { return null; }
            var part = Read(Target(bookPart, relations[0]));
            worksheetParts.Add(index, part); return part;
        }

        NameArea? ProjectedSource(NameArea native)
        {
            var index = SheetIndex(native.Sheet);
            if (index < authoredSheetCount) { return native; }
            if (native.Left != native.Right || Worksheet(index) is not { } helper) { return null; }
            NameArea? resolved = null;
            foreach (var cell in helper.Descendants(s + "c"))
            {
                if ((string?)cell.Attribute("cm") != "1" || cell.Element(s + "f") is not { } anchor
                    || (string?)anchor.Attribute("t") != "array") { continue; }
                var ends = ((string?)anchor.Attribute("ref") ?? "").Split(':');
                if (ends.Length != 2 || ends[0] != (string?)cell.Attribute("r") || !Address(ends[0], out var first, out var column)
                    || !Address(ends[1], out var last, out var lastColumn) || column != native.Left || column != lastColumn
                    || native.Top < first || native.Bottom > last) { continue; }
                // Follow both references in the blank normalization. A copied
                // value or a column-major traversal is outside this profile.
                var formula = new NamedReferenceFormula(ContentExpectations.DecodeXstring(anchor.Value), native.Sheet, first, column,
                    true, new(first, column), (_, _) => NameValue.Failure("#NAME?"), errors).Read();
                if (formula.Computation is not { Operator: "_XLFN.TOCOL", Arguments:
                    [{ Computation: { Operator: "IF", Arguments:
                    [{ Computation: { Operator: "ISBLANK", Arguments: [{ Area: { } tested }] } },
                        { Computation: { Operator: "text", Literal: "" } }, { Area: { } source }] } }] }
                    || tested != source || SheetIndex(source.Sheet) is < 0 || SheetIndex(source.Sheet) >= authoredSheetCount) { continue; }
                var width = source.Right - source.Left + 1;
                if ((long)(source.Bottom - source.Top + 1) * width != last - first + 1
                    || (native.Top - first) % width != 0 || (native.Bottom - first + 1) % width != 0) { continue; }
                if (resolved is not null) { return null; }
                resolved = source with { Top = source.Top + (native.Top - first) / width,
                    Bottom = source.Top + (native.Bottom - first) / width };
                if (!projections.TryGetValue(index, out var used)) { used = []; projections.Add(index, used); }
                used.Add(cell);
            }
            return resolved;
        }

        NameValue Evaluate(string formula, string caller, string lookup, int row, int column, NameCell origin, bool inDefinition,
            HashSet<XElement> active, HashSet<XElement> dependencies, HashSet<string> missing,
            Func<string, IReadOnlyList<NameValue>, NameValue?>? extensions = null)
        {
            if (active.Count > 64) { Require(false, "Live-list name indirection exceeds the reader bound."); return NameValue.Failure("#NAME?"); }
            var reader = new NamedReferenceFormula(formula, caller, row, column, inDefinition, origin, (identifier, qualifier) =>
            {
                var id = SheetIndex(qualifier ?? lookup); var local = Select(identifier, id >= 0 ? id : -1);
                var found = local.Length == 0 && qualifier is null ? Select(identifier, null) : local;
                if (found.Length == 0) { missing.Add(identifier); return NameValue.Failure("#NAME?"); }
                if (found.Length != 1) { Require(false, "A live-list name is ambiguous."); return NameValue.Failure("#NAME?"); }
                var definition = found[0]; dependencies.Add(definition);
                if (!IsOriginal(definition)) { usedAuxiliary.Add(definition); }
                if (!active.Add(definition)) { Require(false, "A live-list name is cyclic."); return NameValue.Failure("#NAME?"); }
                try
                {
                    // Definition scope governs identifier lookup; caller coordinates and
                    // unqualified reference areas remain those of the validated cell.
                    var scope = Scope(definition); var lexical = scope is { } index && index >= 0 ? Name(sheets[index]) : Name(sheets[0]);
                    return Evaluate(ContentExpectations.DecodeXstring(definition.Value), caller, lexical, row, column, origin, true, active, dependencies, missing);
                }
                finally { active.Remove(definition); }
            }, errors, extensions);
            var result = reader.Read();
            return result;
        }
        bool IsOriginal(XElement name) => originals.Any(n => string.Equals(n.GetProperty("name").GetString(), Name(name), StringComparison.OrdinalIgnoreCase)
            && ((n.TryGetProperty("scopeSheet", out var scope) ? SheetIndex(scope.GetString() ?? "") : (int?)null) == Scope(name)
                || !n.TryGetProperty("scopeSheet", out _) && n.GetProperty("kind").GetString() == "reference" && n.GetProperty("sheetMode").GetString() == "caller"));
        void Message(XElement rule, JsonElement spec, bool error)
        {
            var prefix = error ? "error" : "prompt"; var display = error ? "showErrorMessage" : "showInputMessage";
            if (spec.ValueKind == JsonValueKind.Null)
            {
                Require(!Boolean(rule, display, false) && string.IsNullOrEmpty((string?)rule.Attribute(prefix)) && string.IsNullOrEmpty((string?)rule.Attribute(prefix + "Title")), "An absent validation message acquired content/display."); return;
            }
            Require(Boolean(rule, display, false) == spec.GetProperty("display").GetBoolean(), "Live-list message display differs.");
            Require(ContentExpectations.DecodeXstring((string?)rule.Attribute(prefix + "Title") ?? "") == spec.GetProperty("title").GetString()
                && ContentExpectations.DecodeXstring((string?)rule.Attribute(prefix) ?? "") == spec.GetProperty("text").GetString(), "Live-list message text differs.");
            if (error) { Require(((string?)rule.Attribute("errorStyle") ?? "stop") == spec.GetProperty("style").GetString(), "Live-list error style differs."); }
        }
        bool Boolean(XElement n, string attribute, bool fallback)
        {
            var value = (string?)n.Attribute(attribute); if (value is null) { return fallback; }
            Require(value is "0" or "1" or "true" or "false", "A live-list boolean is invalid."); return value is "1" or "true";
        }
        int SheetIndex(string name) => Array.FindIndex(sheets, n => string.Equals(Name(n), name, StringComparison.OrdinalIgnoreCase));
        XElement[] Select(string name, int? scope) => names.Where(n => string.Equals(Name(n), name, StringComparison.OrdinalIgnoreCase) && Scope(n) == scope).ToArray();
        int? Scope(XElement n)
        {
            var raw = (string?)n.Attribute("localSheetId"); if (raw is null) { return null; }
            var valid = uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id < sheets.Length;
            Require(valid, "A live-list name has an invalid worksheet scope."); return valid ? (int)id : -1;
        }
        string Name(XElement n) => ContentExpectations.DecodeXstring((string?)n.Attribute("name") ?? "");
        XElement[] Links(string part)
        {
            var i = part.LastIndexOf('/'); var location = part.Length == 0 ? "_rels/.rels" : part[..(i + 1)] + "_rels/" + part[(i + 1)..] + ".rels";
            return Read(location).Root?.Elements(p + "Relationship").ToArray() ?? [];
        }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing live-list package part.")).Open(); return XDocument.Load(stream); }
        static string Target(string part, XElement link) => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + part), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
        static bool Address(string text, out int row, out int column)
        {
            row = 0; column = 0; var i = 0;
            while (i < text.Length && text[i] is >= 'A' and <= 'Z') { if (column > 16384) { return false; } column = column * 26 + text[i++] - 'A' + 1; }
            return i > 0 && column <= 16384 && int.TryParse(text.AsSpan(i), NumberStyles.None, CultureInfo.InvariantCulture, out row) && row is > 0 and <= 1048576;
        }
        static string Cell(int row, int column)
        {
            var letters = ""; while (column > 0) { column--; letters = (char)('A' + column % 26) + letters; column /= 26; }
            return letters + row.ToString(CultureInfo.InvariantCulture);
        }
        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
    }

    internal static (NameValue Body, NameValue Blank) SplitBound(NameValue value, NameArea self)
    {
        NameArea area; NameValue bound; NameValue failure;
        if (value.Computation is { Operator: "IF", Arguments: [{ Computation: { Operator: "ISBLANK", Arguments: [{ Area: { } blank }] } }, var yes, var no] })
        { area = blank; failure = yes; bound = no; }
        else if (value.Computation is { Operator: "IF", Arguments: [{ Computation: { Operator: "NOT", Arguments: [{ Computation: { Operator: "ISBLANK", Arguments: [{ Area: { } nonblank }] } }] } }, var nonblankBound, var blankFailure] })
        { area = nonblank; bound = nonblankBound; failure = blankFailure; }
        else { return (value, value); }
        return string.Equals(area.Sheet, self.Sheet, StringComparison.OrdinalIgnoreCase) && area.Top == self.Top && area.Bottom == self.Bottom && area.Left == self.Left && area.Right == self.Right
            ? (bound, failure) : (value, value);
    }

    internal static bool? BlankAccepted(string op, NameValue? first, NameValue? second)
    {
        if (Error(first) || (op is "between" or "notBetween") && Error(second)) { return false; }
        if (Number(first) is not { } a) { return null; }
        if (op is "between" or "notBetween")
        { return Number(second) is { } b ? op == "between" ? a <= 0 && 0 <= b : !(a <= 0 && 0 <= b) : null; }
        return op switch { "equal" => 0 == a, "notEqual" => 0 != a, "lessThan" => 0 < a, "lessThanOrEqual" => 0 <= a, "greaterThan" => 0 > a, "greaterThanOrEqual" => 0 >= a, _ => null };

        static bool Error(NameValue? value) => value is { Error: not null } or { Computation: { Operator: "NA", Arguments.Count: 0 } };
        static double? Number(NameValue? value) => value?.Number is { } integer ? integer
            : value?.Computation is { Operator: "number", Literal: { } literal } && double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;
    }

    internal static bool BlankOnlyMatches(NameValue value, NameArea self)
    {
        NameArea area;
        if (value.Computation is { Operator: "NOT", Arguments: [{ Computation: { Operator: "ISBLANK", Arguments: [{ Area: { } negative }] } }] }) { area = negative; }
        else if (value.Computation is { Operator: "IF", Arguments: [{ Computation: { Operator: "ISBLANK", Arguments: [{ Area: { } conditional }] } }, { Boolean: false }, { Boolean: true }] }) { area = conditional; }
        else { return false; }
        return string.Equals(area.Sheet, self.Sheet, StringComparison.OrdinalIgnoreCase) && area.Top == self.Top && area.Bottom == self.Bottom && area.Left == self.Left && area.Right == self.Right;
    }

    internal static bool LiteralMatches(NameValue value, string expected)
    {
        var actual = value.Number is { } integer ? NumericLiterals.Canonical(integer.ToString(CultureInfo.InvariantCulture), true)
            : value.Computation is { Operator: "number" } literal ? literal.Literal : null;
        return actual is not null && actual == NumericLiterals.Canonical(expected, true);
    }

    private static NameValue? Predicate(NameValue value)
    {
        // A predicate must reject evaluation errors and convert a scalar to truth.
        // Accept equivalent native Boolean/numeric casts, independently of helper names.
        if (value.Computation is not { Operator: "IFERROR", Arguments: [var cast, var fallback] } || !False(fallback)) { return null; }
        if (cast.Boolean is not null || cast.Error is not null) { return cast; }
        if (cast.Number is 0 or 1) { return NameValue.Logical(cast.Number != 0); }
        if (cast.Computation is { Operator: "IF", Arguments: [var condition, var yes, var no] } && True(yes) && False(no)) { return condition; }
        if (cast.Computation is { Operator: "NOT", Arguments: [{ Computation: { Operator: "NOT", Arguments: [var inner] } }] }) { return inner; }
        return null;

        static bool False(NameValue value) => value.Boolean == false || value.Number == 0;
        static bool True(NameValue value) => value.Boolean == true || value.Number == 1;
    }

    private static bool PredicateMatches(NameValue value, JsonElement expected, bool allowEmpty, NameArea self)
    {
        var original = value;
        NameArea area; NameValue guarded;
        if (value.Computation is { Operator: "IF", Arguments: [{ Computation: { Operator: "ISBLANK", Arguments: [{ Area: { } blankArea }] } }, var blank, var body] } && blank.Boolean == allowEmpty)
        { area = blankArea; guarded = body; }
        else if (value.Computation is { Operator: "IF", Arguments: [{ Computation: { Operator: "NOT", Arguments: [{ Computation: { Operator: "ISBLANK", Arguments: [{ Area: { } nonblankArea }] } }] } }, var nonblankBody, var empty] } && empty.Boolean == allowEmpty)
        { area = nonblankArea; guarded = nonblankBody; }
        else { return false; }
        if (!string.Equals(area.Sheet, self.Sheet, StringComparison.OrdinalIgnoreCase)
            || area.Top != self.Top || area.Bottom != self.Bottom || area.Left != self.Left || area.Right != self.Right) { return false; }
        value = guarded;
        if (Predicate(value) is not { } scalar) { return false; }
        if (expected.TryGetProperty("samples", out var samples)) { return PredicateSamplesMatch(original, samples, self); }
        // The reference reader folds IF over integral constants. Compare their
        // truth value rather than requiring a particular constant representation.
        if (scalar.Boolean is { } logical && expected.TryGetProperty("number", out var number))
        {
            var raw = number.ValueKind == JsonValueKind.String ? number.GetString() : number.GetRawText();
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var numeric)
                && double.IsFinite(numeric) && logical == (numeric != 0);
        }
        return ExpressionMatches(scalar, expected);
    }

    private static bool PredicateSamplesMatch(NameValue predicate, JsonElement samples, NameArea self)
    {
        if (samples.GetArrayLength() == 0) { return false; }
        try
        {
            var reader = new NativeArrayFormula("", self.Sheet, false, false);
            var original = reader.FromResolvedExpression(predicate);
            if (reader.References.Count == 0 || reader.References.Any(reference => !MatchesSelf(reference))) { return false; }
            foreach (var sample in samples.EnumerateArray())
            {
                var input = ArrayCalculationExpectations.Scalar(sample);
                var actual = reader.Calculate(original, (_, _, _) => input, _ => false, null);
                var accepted = actual.Logical ?? (actual.Number is 0 or 1 ? actual.Number == 1 : (bool?)null);
                if (accepted != sample.GetProperty("accept").GetBoolean()) { return false; }
            }
            return true;
        }
        catch (Exception error) when (error is FormatException or OverflowException) { return false; }

        bool MatchesSelf(NativeArrayFormula.Area reference) => reference.Sheet.Equals(self.Sheet, StringComparison.OrdinalIgnoreCase)
            && reference.Top == self.Top && reference.Bottom == self.Bottom && reference.Left == self.Left && reference.Right == self.Right;
    }

    internal static bool ExpressionMatches(NameValue value, JsonElement expected)
    {
        if (expected.TryGetProperty("number", out var number))
        {
            var raw = number.ValueKind == JsonValueKind.String ? number.GetString() : number.GetRawText();
            return LiteralMatches(value, raw ?? "");
        }
        if (expected.TryGetProperty("text", out var text)) { return value.Computation is { Operator: "text" } literal && literal.Literal == text.GetString(); }
        if (expected.TryGetProperty("boolean", out var logical)) { return value.Boolean == logical.GetBoolean(); }
        if (expected.TryGetProperty("error", out var error)) { return value.Error == error.GetString(); }
        if (expected.TryGetProperty("area", out var area))
        {
            var bounds = area.GetProperty("bounds").EnumerateArray().Select(v => v.GetInt32()).ToArray();
            return bounds.Length == 4 && value.Area is { } actual && string.Equals(actual.Sheet, area.GetProperty("sheet").GetString(), StringComparison.OrdinalIgnoreCase)
                && bounds.SequenceEqual(new[] { actual.Top, actual.Left, actual.Bottom, actual.Right });
        }
        if (value.Computation is not { } computation || computation.Operator != expected.GetProperty("operator").GetString()) { return false; }
        var arguments = expected.GetProperty("arguments").EnumerateArray().ToArray();
        return computation.Arguments.Count == arguments.Length && computation.Arguments.Zip(arguments).All(pair => ExpressionMatches(pair.First, pair.Second));
    }
}
