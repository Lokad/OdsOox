using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Fixture-only proof over the finite partitions induced by literal comparison bounds.
// Spatial and numeric intervals stay compact; no worksheet grid or formula engine is built.
public static class ConditionalExpectations
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new HashSet<string>(StringComparer.Ordinal);
        var specification = intent.GetProperty("conditionalFormatting");
        var root = Related("", "officeDocument"); var book = Read(root); var links = Links(root);
        var stylePart = Related(root, "styles"); var styles = Read(stylePart);
        var formats = styles.Root?.Element(S + "cellXfs")?.Elements(S + "xf").ToArray() ?? [];
        var parents = styles.Root?.Element(S + "cellStyleXfs")?.Elements(S + "xf").ToArray() ?? [];
        var differentials = styles.Root?.Element(S + "dxfs")?.Elements(S + "dxf").ToArray() ?? [];
        var shared = links.Where(e => (string?)e.Attribute("Type") == R.NamespaceName + "/sharedStrings").ToArray();
        var strings = shared.Length == 1 ? Read(Target(root, shared[0])).Descendants(S + "si").ToArray() : [];
        Require(shared.Length <= 1, "Conditional shared-string binding is ambiguous.");
        var expectedStyles = specification.GetProperty("styles").EnumerateObject().ToDictionary(p => p.Name, p => ExpectedFormat(p.Value), StringComparer.Ordinal);
        var programs = specification.GetProperty("programs").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.EnumerateArray().ToArray(), StringComparer.Ordinal);
        var sheets = book.Descendants(S + "sheet").ToArray(); var expectedSheets = specification.GetProperty("sheets").EnumerateArray().ToArray();
        Require(sheets.Length == expectedSheets.Length, "Conditional worksheet count differs.");
        foreach (var spec in expectedSheets)
        {
            var selected = sheets.Where(n => ContentExpectations.DecodeXstring((string?)n.Attribute("name") ?? "") == spec.GetProperty("sheet").GetString()).ToArray();
            Require(selected.Length == 1, "Conditional worksheet identity differs."); if (selected.Length != 1) { continue; }
            var related = links.Where(n => (string?)n.Attribute("Id") == (string?)selected[0].Attribute(R + "id") && (string?)n.Attribute("Type") == R.NamespaceName + "/worksheet" && (string?)n.Attribute("TargetMode") != "External").ToArray();
            Require(related.Length == 1, "Conditional worksheet relationship differs."); if (related.Length != 1) { continue; }
            var sheet = Read(Target(root, related[0])); var cells = sheet.Descendants(S + "c").ToDictionary(n => (string?)n.Attribute("r") ?? "", StringComparer.Ordinal);
            var rows = sheet.Descendants(S + "row").ToDictionary(n => Integer((string?)n.Attribute("r")), n => n);
            var columns = sheet.Descendants(S + "col").ToArray();
            CheckValues(spec, cells, strings);
            var actual = new List<(Area Area, XElement Rule)>(); var priorities = new HashSet<int>();
            foreach (var binding in sheet.Descendants(S + "conditionalFormatting"))
            {
                var areas = ((string?)binding.Attribute("sqref") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(ParseArea).ToArray();
                Require(areas.Length != 0, "A conditional binding is empty.");
                foreach (var rule in binding.Elements(S + "cfRule"))
                {
                    var priority = Integer((string?)rule.Attribute("priority")); Require(priority > 0 && priorities.Add(priority), "Conditional priorities are invalid or duplicated.");
                    foreach (var area in areas) { actual.Add((area, rule)); }
                }
            }
            actual.Sort((a, b) => Integer((string?)a.Rule.Attribute("priority")).CompareTo(Integer((string?)b.Rule.Attribute("priority"))));
            var regions = spec.GetProperty("regions").EnumerateArray().Select(e => (Area: ParseArea(e.GetProperty("range").GetString() ?? ""), Spec: e)).ToArray();
            var literals = new Dictionary<string, (BigInteger Mantissa, int Exponent)>(StringComparer.Ordinal);
            foreach (var (_, rule) in actual.Where(e => (string?)e.Rule.Attribute("type") == "cellIs"))
            { foreach (var formula in rule.Elements(S + "formula")) { Literal(formula.Value); } }
            foreach (var rule in programs.Values.SelectMany(p => p))
            { Literal(rule.GetProperty("first").GetString() ?? ""); if (rule.TryGetProperty("second", out var second)) { Literal(second.GetString() ?? ""); } }
            var exponent = literals.Count == 0 ? 0 : literals.Values.Min(v => v.Exponent);
            var thresholds = literals.Values.Select(v => v.Mantissa * BigInteger.Pow(10, v.Exponent - exponent)).Distinct().Order().ToArray();
            var probes = thresholds.Select(v => v * 2).Concat(thresholds.Zip(thresholds.Skip(1), (a, b) => a + b)).ToList();
            if (thresholds.Length != 0) { probes.Add(thresholds[0] * 2 - 1); probes.Add(thresholds[^1] * 2 + 1); } else { probes.Add(0); }
            var areasToCheck = actual.Select(e => e.Area).Concat(regions.Select(e => e.Area)).Concat(cells.Keys.Select(ParseArea))
                .Concat(rows.Keys.Select(n => new Area(1, n, 16384, n)))
                .Concat(columns.Select(n => new Area(Integer((string?)n.Attribute("min")), 1, Integer((string?)n.Attribute("max")), 1048576))).ToArray();
            var xs = areasToCheck.SelectMany(a => new[] { a.Left, a.Right + 1 }).Append(1).Append(16385).Distinct().Order().ToArray();
            var ys = areasToCheck.SelectMany(a => new[] { a.Top, a.Bottom + 1 }).Append(1).Append(1048577).Distinct().Order().ToArray();
            foreach (var x in xs.Where(x => x <= 16384))
            {
                foreach (var y in ys.Where(y => y <= 1048576))
                {
                    var wanted = regions.Where(e => e.Area.Contains(x, y)).ToArray(); Require(wanted.Length <= 1, "Authored conditional regions overlap.");
                    var baseline = wanted.Length == 0 ? "plain" : wanted[0].Spec.GetProperty("base").GetString() ?? "plain";
                    var desired = wanted.Length != 0 && wanted[0].Spec.TryGetProperty("program", out var program) ? programs[program.GetString() ?? ""] : [];
                    var address = Address(x, y); cells.TryGetValue(address, out var cell); rows.TryGetValue(y, out var row);
                    var column = columns.Where(n => Integer((string?)n.Attribute("min")) <= x && Integer((string?)n.Attribute("max")) >= x).ToArray();
                    Require(column.Length <= 1, "Conditional base columns overlap.");
                    var id = Integer((string?)cell?.Attribute("s") ?? (string?)ProtectionExpectations.AppliedRowStyle(row) ?? (string?)column.FirstOrDefault()?.Attribute("style") ?? "0");
                    Require(id >= 0 && id < formats.Length, "A conditional base format is invalid."); if (id < 0 || id >= formats.Length) { continue; }
                    var baseFormat = FixedFormat(formats[id]);
                    Require(Equal(baseFormat, expectedStyles[baseline]), "Conditional base formatting differs.");
                    foreach (var probe in probes)
                    {
                        var expected = expectedStyles[baseline];
                        foreach (var rule in desired)
                        {
                            if (!Matches(rule.GetProperty("operator").GetString() ?? "", rule.GetProperty("first").GetString() ?? "", rule.TryGetProperty("second", out var second) ? second.GetString() : null, probe)) { continue; }
                            expected = expectedStyles[rule.GetProperty("format").GetString() ?? ""]; break;
                        }
                        var patches = new List<Dictionary<string, string>>();
                        foreach (var found in actual.Where(e => e.Area.Contains(x, y)))
                        {
                            var node = found.Rule; var formulas = node.Elements(S + "formula").Select(e => e.Value).ToArray(); var type = (string?)node.Attribute("type");
                            var mask = type == "expression" && formulas.Length == 1 && formulas[0].Trim().TrimStart('=').ToUpperInvariant() is "TRUE" or "TRUE()";
                            Require(mask || type == "cellIs", "An unqualified conditional expression is present.");
                            var op = (string?)node.Attribute("operator") ?? "between";
                            Require(mask || formulas.Length == (op is "between" or "notBetween" ? 2 : 1), "Conditional operand count differs.");
                            if (!mask && (type != "cellIs" || formulas.Length == 0 || !Matches(op, formulas[0], formulas.Length > 1 ? formulas[1] : null, probe))) { continue; }
                            if (node.Attribute("dxfId") is { } dxfId)
                            {
                                var dxf = Integer(dxfId.Value); Require(dxf >= 0 && dxf < differentials.Length, "Conditional formatting relationship differs.");
                                if (dxf >= 0 && dxf < differentials.Length) { patches.Add(Patch(differentials[dxf], true)); }
                            }
                            if (Flag(node, "stopIfTrue", false)) { break; }
                        }
                        var rendered = new Dictionary<string, string>(baseFormat, StringComparer.Ordinal);
                        foreach (var patch in patches.AsEnumerable().Reverse()) { foreach (var pair in patch) { rendered[pair.Key] = pair.Value; } }
                        Require(Equal(rendered, expected), "Conditional selection, order, stopping or resulting formatting differs.");
                    }
                }
            }

            void Literal(string text)
            {
                if (literals.ContainsKey(text)) { return; }
                var canonical = NumericLiterals.Canonical(text, true);
                if (canonical == "0") { literals[text] = (0, 0); return; }
                var parts = canonical?.Split('e');
                if (parts is not { Length: 2 } || !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var scale) || scale is < -8192 or > 8192)
                { Require(false, "A conditional operand is not a supported literal."); literals[text] = (0, 0); return; }
                literals[text] = (BigInteger.Parse(parts[0], CultureInfo.InvariantCulture), scale);
            }
            bool Matches(string op, string first, string? second, BigInteger probe)
            {
                var left = Value(first); var right = second is null ? BigInteger.Zero : Value(second);
                return op switch
                {
                    "greaterThan" => probe > left,
                    "greaterThanOrEqual" => probe >= left,
                    "lessThan" => probe < left,
                    "lessThanOrEqual" => probe <= left,
                    "equal" => probe == left,
                    "notEqual" => probe != left,
                    "between" => probe >= left && probe <= right,
                    "notBetween" => probe < left || probe > right,
                    _ => InvalidOperator()
                };
                BigInteger Value(string source)
                { if (!literals.TryGetValue(source, out var number)) { Require(false, "A conditional operand is missing."); return 0; } return number.Mantissa * BigInteger.Pow(10, number.Exponent - exponent) * 2; }
                bool InvalidOperator() { Require(false, "A conditional operator is unsupported."); return false; }
            }
        }
        return errors.ToArray();

        Dictionary<string, string> FixedFormat(XElement xf)
        {
            var parentId = Integer((string?)xf.Attribute("xfId") ?? "0"); var parent = parentId >= 0 && parentId < parents.Length ? parents[parentId] : null;
            var result = Defaults();
            foreach (var (table, element, property, flag) in new[] { ("fonts", "font", "fontId", "applyFont"), ("fills", "fill", "fillId", "applyFill"), ("borders", "border", "borderId", "applyBorder") })
            {
                var id = Integer((string?)(IsFalse(xf, flag) ? parent?.Attribute(property) : xf.Attribute(property) ?? parent?.Attribute(property)) ?? "0");
                var entries = styles.Root?.Element(S + table)?.Elements(S + element).ToArray() ?? [];
                Require(id >= 0 && id < entries.Length, "A conditional base component is invalid.");
                if (id >= 0 && id < entries.Length) { ApplyComponent(result, entries[id], false); }
            }
            var number = Integer((string?)(IsFalse(xf, "applyNumberFormat") ? parent?.Attribute("numFmtId") : xf.Attribute("numFmtId") ?? parent?.Attribute("numFmtId")) ?? "0");
            result["numberFormat"] = NumberCode(number);
            if (parent?.Element(S + "alignment") is { } inherited) { ApplyComponent(result, inherited, false); }
            if (!IsFalse(xf, "applyAlignment") && xf.Element(S + "alignment") is { } alignment) { ApplyComponent(result, alignment, false); }
            var protection = xf.Element(S + "protection");
            if (ProtectionExpectations.UsesParentProtection(xf))
            {
                Require(parent is not null, "A conditional protection base is missing.");
                protection = parent?.Element(S + "protection");
            }
            if (protection is not null) { ApplyComponent(result, protection, false); }
            return result;
        }
        Dictionary<string, string> Patch(XElement dxf, bool differential)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var child in dxf.Elements()) { ApplyComponent(result, child, differential); }
            return result;
        }
        void ApplyComponent(Dictionary<string, string> result, XElement node, bool differential)
        {
            if (node.Name == S + "font")
            {
                foreach (var child in node.Elements())
                {
                    var name = child.Name.LocalName;
                    switch (name)
                    {
                        case "b": result["bold"] = Flag(child, "val", true).ToString(); break;
                        case "i": result["italic"] = Flag(child, "val", true).ToString(); break;
                        case "strike": result["strike"] = Flag(child, "val", true).ToString(); break;
                        case "u": result["underline"] = (string?)child.Attribute("val") ?? "single"; break;
                        case "color": result["color"] = Color(child); break;
                        case "name": result["font"] = ContentExpectations.DecodeXstring((string?)child.Attribute("val") ?? ""); break;
                        case "sz": result["size"] = NumericLiterals.Canonical((string?)child.Attribute("val") ?? "", false) ?? "invalid"; break;
                        case "family" or "charset" or "scheme": break;
                        default: Require(false, "An unqualified conditional font component is present."); break;
                    }
                }
            }
            else if (node.Name == S + "fill")
            {
                var pattern = node.Element(S + "patternFill"); var kind = (string?)pattern?.Attribute("patternType");
                Require(pattern is not null && kind is null or "none" or "solid", "An unqualified conditional fill is present.");
                var color = pattern?.Element(S + "fgColor") ?? pattern?.Element(S + "bgColor");
                result["fill"] = kind == "none" || kind is null && !differential ? "none" : color is null ? "none" : Color(color);
            }
            else if (node.Name == S + "border")
            {
                foreach (var side in node.Elements())
                {
                    var name = side.Name.LocalName; var style = (string?)side.Attribute("style") ?? "none";
                    if (name is "left" or "right" or "top" or "bottom") { result[name] = style == "none" ? "none" : style + ":" + (side.Element(S + "color") is { } color ? Color(color) : "auto"); }
                    else { Require(style == "none", "An unqualified conditional border is present."); }
                }
            }
            else if (node.Name == S + "numFmt") { result["numberFormat"] = ContentExpectations.DecodeXstring((string?)node.Attribute("formatCode") ?? NumberCode(Integer((string?)node.Attribute("numFmtId")))); }
            else if (node.Name == S + "alignment")
            {
                foreach (var name in new[] { "horizontal", "vertical", "textRotation", "indent" })
                { if (node.Attribute(name) is { } value) { result[name == "textRotation" ? "rotation" : name] = value.Value; } }
                foreach (var (name, property) in new[] { ("wrapText", "wrap"), ("shrinkToFit", "shrink") })
                { if (node.Attribute(name) is not null) { result[property] = Flag(node, name, false).ToString(); } }
            }
            else if (node.Name == S + "protection")
            {
                result["locked"] = Flag(node, "locked", true).ToString();
                result["formulaHidden"] = Flag(node, "hidden", false).ToString();
            }
            else { Require(false, "An unqualified conditional format component is present."); }
        }
        string NumberCode(int id) => styles.Descendants(S + "numFmt").FirstOrDefault(n => Integer((string?)n.Attribute("numFmtId")) == id)?.Attribute("formatCode")?.Value
            ?? (id switch { 0 => "General", 1 => "0", 2 => "0.00", _ => "unsupported:" + id.ToString(CultureInfo.InvariantCulture) });
        string Color(XElement node)
        {
            if (node.Attribute("rgb") is { } value) { return value.Value.ToUpperInvariant(); }
            if ((string?)node.Attribute("indexed") is "0" or "8") { return "FF000000"; }
            if ((string?)node.Attribute("indexed") is "1" or "9") { return "FFFFFFFF"; }
            if (Flag(node, "auto", false) || (string?)node.Attribute("indexed") == "64") { return "auto"; }
            Require(false, "A conditional color requires a qualified color binding."); return "unsupported";
        }
        void Require(bool condition, string description) { if (!condition) { errors.Add(description); } }
        Area ParseArea(string text)
        {
            var parts = text.Replace("$", "", StringComparison.Ordinal).Split(':');
            if (parts.Length is < 1 or > 2 || !Position(parts[0], out var x, out var y) || !Position(parts[^1], out var right, out var bottom) || x > right || y > bottom)
            { Require(false, "A conditional region is invalid."); return new(1, 1, 1, 1); }
            return new(x, y, right, bottom);
        }
        string Related(string part, string type)
        {
            var matches = Links(part).Where(e => (string?)e.Attribute("Type") == R.NamespaceName + "/" + type && (string?)e.Attribute("TargetMode") != "External").ToArray();
            if (matches.Length != 1) { throw new InvalidDataException("Conditional package binding is missing or ambiguous."); }
            return Target(part, matches[0]);
        }
        XElement[] Links(string part)
        {
            var slash = part.LastIndexOf('/'); var name = part.Length == 0 ? "_rels/.rels" : part[..(slash + 1)] + "_rels/" + part[(slash + 1)..] + ".rels";
            return Read(name).Root?.Elements(P + "Relationship").ToArray() ?? [];
        }
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing conditional part.")).Open(); return XDocument.Load(stream); }
        void CheckValues(JsonElement spec, Dictionary<string, XElement> cells, XElement[] sharedStrings)
        {
            var expected = spec.GetProperty("cells");
            foreach (var pair in cells)
            {
                var cell = pair.Value; var kind = (string?)cell.Attribute("t");
                Require(!(cell.Element(S + "v") is not null || cell.Element(S + "f") is not null || cell.Element(S + "is") is not null || kind is "s" or "str" or "b") || expected.TryGetProperty(pair.Key, out _), "Unexpected conditional-fixture cell data.");
            }
            foreach (var value in expected.EnumerateObject())
            {
                cells.TryGetValue(value.Name, out var node); var scalar = node?.Element(S + "v")?.Value ?? ""; var type = (string?)node?.Attribute("t");
                if (value.Value.GetProperty("type").GetString() == "number")
                { Require(node is not null && type is null or "n" && NumericLiterals.Canonical(scalar, false) == NumericLiterals.Canonical(value.Value.GetProperty("value").GetString() ?? "", false), "Conditional-fixture numeric data differs."); }
                else
                {
                    var text = type == "s" && int.TryParse(scalar, out var index) && index >= 0 && index < sharedStrings.Length ? sharedStrings[index] : node?.Element(S + "is");
                    var actual = type == "str" ? ContentExpectations.DecodeXstring(scalar) : string.Concat(text?.Descendants(S + "t").Select(n => ContentExpectations.DecodeXstring(n.Value)) ?? []);
                    Require(node is not null && type is "s" or "str" or "inlineStr" && actual == value.Value.GetProperty("value").GetString(), "Conditional-fixture string data differs.");
                }
                Require(node?.Element(S + "f")?.Value == (value.Value.TryGetProperty("formula", out var formula) ? formula.GetString() : null), "Conditional-fixture formula differs.");
            }
        }
    }

    private static Dictionary<string, string> ExpectedFormat(JsonElement source)
    {
        var result = Defaults();
        foreach (var property in source.EnumerateObject())
        { result[property.Name] = property.Name == "size" ? NumericLiterals.Canonical(property.Value.GetString() ?? "", false) ?? "invalid" : property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False ? property.Value.GetBoolean().ToString() : property.Value.GetString() ?? ""; }
        return result;
    }
    private static Dictionary<string, string> Defaults() => new(StringComparer.Ordinal)
    {
        ["font"] = "Arial",
        ["size"] = "11e0",
        ["bold"] = "False",
        ["italic"] = "False",
        ["strike"] = "False",
        ["underline"] = "none",
        ["color"] = "FF000000",
        ["fill"] = "none",
        ["left"] = "none",
        ["right"] = "none",
        ["top"] = "none",
        ["bottom"] = "none",
        ["numberFormat"] = "General",
        ["horizontal"] = "general",
        ["vertical"] = "bottom",
        ["wrap"] = "False",
        ["shrink"] = "False",
        ["rotation"] = "0",
        ["indent"] = "0",
        ["locked"] = "True",
        ["formulaHidden"] = "False"
    };
    private static bool Equal(Dictionary<string, string> left, Dictionary<string, string> right) => left.Count == right.Count && left.All(p => right.TryGetValue(p.Key, out var value) && p.Value == value);
    private static bool IsFalse(XElement node, string name) => (string?)node.Attribute(name) is "0" or "false";
    private static bool Flag(XElement node, string name, bool fallback) => node.Attribute(name) is { } value ? value.Value is "1" or "true" : fallback;
    private static int Integer(string? source) => int.TryParse(source, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : -1;
    private static string Target(string source, XElement link) => Uri.UnescapeDataString(new Uri(new Uri("https://package.invalid/" + source), (string?)link.Attribute("Target") ?? "").AbsolutePath.TrimStart('/'));
    private static string Address(int column, int row)
    { var letters = ""; for (var x = column; x > 0; x = (x - 1) / 26) { letters = (char)('A' + (x - 1) % 26) + letters; } return letters + row.ToString(CultureInfo.InvariantCulture); }
    private static bool Position(string text, out int column, out int row)
    { column = 0; row = 0; var i = 0; while (i < text.Length && text[i] is >= 'A' and <= 'Z') { column = column * 26 + text[i++] - 'A' + 1; if (column > 16384) { return false; } } return column != 0 && int.TryParse(text.AsSpan(i), NumberStyles.None, CultureInfo.InvariantCulture, out row) && row is >= 1 and <= 1048576; }
    private readonly record struct Area(int Left, int Top, int Right, int Bottom)
    { public bool Contains(int x, int y) => x >= Left && x <= Right && y >= Top && y <= Bottom; }
}
