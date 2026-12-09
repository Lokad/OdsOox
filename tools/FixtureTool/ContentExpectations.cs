using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Independent, deliberately fixture-specific semantic checks. These do not normalize
// package differences and are not a general-purpose equivalence proof.
public static class ContentExpectations
{
    private static readonly HashSet<string> SpreadsheetProperties = new(StringComparer.Ordinal)
    {
        "alignments", "calculateOnLoad", "calculation", "calculations", "cellBorders", "cells", "chartBindings", "chartLayout", "comments",
        "conditionalFormatting", "date1904", "dateFormats", "definedNames", "embeddedViewport", "fileSharing", "filtering",
        "drawingGroups", "fontFaces", "formulas", "fractionFormats", "linkUpdates", "liveBounds", "liveLists", "merges", "namedReferences",
        "native", "numberLocales", "pageBreakGuides", "pageBreaks", "pictures", "printStories", "printing", "properties", "shapes",
        "shapeAspect", "sheet", "sheetCodeName", "sheetCount", "sheetDirection", "sheetPassword", "sheetPermissions",
        "sheetProtection", "sourceInventory", "sourceNames", "themePalette", "validationData", "validations",
        "views", "workbookCodeName"
    };

    public static IReadOnlyList<string> Check(string packagePath, string expectationsPath, string fixture)
        => Check(packagePath, expectationsPath, fixture, false);

    // Explicit native contracts supplement source intent without changing reference-study checks.
    public static IReadOnlyList<string> CheckNative(string packagePath, string expectationsPath, string fixture)
        => Check(packagePath, expectationsPath, fixture, true);

    internal static IEnumerable<(string Intent, string Error)> CheckNativeIntents(
        string packagePath, string expectationsPath, IReadOnlyList<string> intents)
    {
        if (intents.Count == 0) { yield break; }

        using var expected = JsonDocument.Parse(File.ReadAllBytes(expectationsPath));
        using var zip = ZipFile.OpenRead(packagePath);
        foreach (var intent in intents)
        {
            foreach (var error in Check(packagePath, zip, expected.RootElement, intent, nativeContract: true))
            { yield return (intent, error); }
        }
    }

    private static IReadOnlyList<string> Check(string packagePath, string expectationsPath, string fixture, bool nativeContract)
    {
        using var expected = JsonDocument.Parse(File.ReadAllBytes(expectationsPath));
        using var zip = ZipFile.OpenRead(packagePath);
        return Check(packagePath, zip, expected.RootElement, fixture, nativeContract);
    }

    private static IReadOnlyList<string> Check(string packagePath, ZipArchive zip, JsonElement expected, string fixture, bool nativeContract)
    {
        var errors = new List<string>();
        if (Path.GetExtension(packagePath) == ".xlsx")
        {
            var intent = expected.GetProperty("spreadsheets").GetProperty(fixture);
            HashSet<string> properties = new(StringComparer.Ordinal);
            foreach (var property in intent.EnumerateObject())
            {
                if (!properties.Add(property.Name)) { errors.Add("Duplicate spreadsheet intent property: " + property.Name + "."); }
                if (!SpreadsheetProperties.Contains(property.Name)) { errors.Add("Unknown spreadsheet intent property: " + property.Name + "."); }
            }
            if (intent.TryGetProperty("cells", out var cellIntents)
                && cellIntents.EnumerateObject().Any(cell => cell.Value.TryGetProperty("dateFormat", out _)))
            { errors.Add("Cell dateFormat is retired; declare dateFormats as a separate formatting expectation."); }
            if (errors.Count != 0) { return errors; }
            var hasCalculations = intent.TryGetProperty("calculations", out var calculations);
            if (hasCalculations) { errors.AddRange(ArrayCalculationExpectations.Check(packagePath, intent, calculations)); }
            if (intent.TryGetProperty("sourceInventory", out var inventory)) { errors.AddRange(PackageInventory.Check(packagePath, inventory)); }
            var hasFormatting = false;
            Formatting("fontFaces", () => FontExpectations.Check(packagePath, intent, false));
            Formatting("alignments", () => AlignmentExpectations.Check(packagePath, intent));
            Formatting("fractionFormats", () => NumberFormatExpectations.Fractions(packagePath, intent));
            Formatting("numberLocales", () => NumberFormatExpectations.Locales(packagePath, intent));
            Formatting("dateFormats", () => NumberFormatExpectations.Dates(packagePath, intent));
            Formatting("cellBorders", () => CellBorderExpectations.Check(packagePath, intent));
            Formatting("pageBreaks", () => PageBreakExpectations.Check(packagePath, intent));
            Formatting("pageBreakGuides", () => PageBreakExpectations.CheckGuides(packagePath, intent));
            Formatting("sheetDirection", () => SheetDirectionExpectations.Check(packagePath, intent));
            Formatting("pictures", () => SpreadsheetPictures.Check(packagePath, intent));
            Formatting("shapes", () => SpreadsheetShapes.Check(packagePath, intent));
            Formatting("drawingGroups", () => SpreadsheetGroups.Check(zip, intent));
            Formatting("chartBindings", () => SpreadsheetCharts.Check(zip, intent, true));
            Formatting("chartLayout", () => SpreadsheetCharts.Check(zip, intent, false));
            Formatting("comments", () => SpreadsheetComments.Check(packagePath, intent));
            Formatting("themePalette", () => ThemePaletteExpectations.Check(packagePath, intent.GetProperty("themePalette")));
            Formatting("properties", () => PropertyExpectations.Check(packagePath, intent));
            Formatting("formulas", () => CheckFormulaBindings(zip, intent));
            // Formatting/calculation-only intents stay independent from saved scalar content.
            if (intent.TryGetProperty("cells", out _) || !hasFormatting && !hasCalculations) { CheckSpreadsheet(intent); }
            void Formatting(string property, Func<IReadOnlyList<string>> check)
            { if (intent.TryGetProperty(property, out _)) { hasFormatting = true; errors.AddRange(check()); } }
        }
        else if (Path.GetExtension(packagePath) == ".docx")
        {
            var intent = expected.GetProperty("documents").GetProperty(fixture);
            (string? Part, List<string> Errors)? mainRelationship = null;
            XDocument? sharedDocument = null;
            XDocument? tableDocument = null;
            var hasFeature = false;
            Feature("sourceInventory", value => PackageInventory.Check(packagePath, value));
            Feature("fontFaces", _ => FontExpectations.Check(packagePath, intent, true));
            Feature("embeddedFonts", value => EmbeddedFontExpectations.Check(packagePath, value));
            Feature("lineNumbering", _ => LineNumberingExpectations.Check(packagePath, intent));
            Feature("annotations", value => DocumentAnnotations.Check(packagePath, value));
            Feature("hyphenation", value => DocumentHyphenation.Check(packagePath, value));
            Feature("revisions", value => DocumentRevisionHistory.Check(packagePath, value));
            Feature("documentSettings", value => DocumentSettingExpectations.Check(packagePath, value));
            Feature("collapsedBorders", value => CheckTable(value, CollapsedBorderExpectations.Check));
            Feature("gutterGeometry", value => PageGutterExpectations.Check(packagePath, value));
            Feature("languages", value => LanguageExpectations.Check(packagePath, value));
            Feature("runFormatting", value => RunFormattingExpectations.Check(packagePath, value));
            Feature("paragraphFormatting", value => ParagraphFormattingExpectations.Check(packagePath, value));
            Feature("nextParagraphStyles", value => NextParagraphStyleExpectations.Check(packagePath, value));
            Feature("paragraphTabs", value => ParagraphTabExpectations.Check(packagePath, value));
            Feature("paragraphSpacingPairs", value => ParagraphSpacingPairExpectations.Check(packagePath, value));
            Feature("headerFooterParts", _ => HeaderFooterExpectations.Check(packagePath, intent));
            Feature("notes", _ => NoteExpectations.Check(packagePath, intent));
            Feature("noteNumbering", value => NoteExpectations.Check(packagePath, value));
            Feature("footnoteSeparator", value => FootnoteSeparatorExpectations.Check(packagePath, value));
            Feature("fields", _ => FieldExpectations.Check(packagePath, intent));
            Feature("indexes", _ => IndexExpectations.Check(packagePath, intent));
            Feature("tableCellFormatting", _ => CheckTable(intent, TableCellExpectations.Check));
            Feature("variableFields", _ => VariableExpectations.Check(packagePath, intent));
            Feature("properties", _ => PropertyExpectations.Check(packagePath, intent));
            Feature("images", _ => DocumentPictures.Check(packagePath, intent));
            Feature("pictureShadows", _ => DocumentPictures.CheckShadows(packagePath, intent));
            Feature("bodyParagraphs", value => DocumentShapes.CheckBody(zip, value));
            Feature("drawingGeometry", value => DocumentShapes.CheckGeometry(zip, value));
            Feature("drawingLabels", value => DocumentShapes.CheckLabels(zip, value));
            Feature("pageDrawings", value => DocumentShapes.CheckPageDrawings(zip, value));
            Feature("textFrameStories", value => DocumentShapes.CheckFrameStories(zip, packagePath, value));
            Feature("linkedTextFrames", value => DocumentShapes.CheckLinkedFrames(zip, value));
            Feature("themePalette", value => ThemePaletteExpectations.Check(packagePath, value));
            Feature("labels", value => DocumentNumbering.Labels(packagePath).SequenceEqual(value.EnumerateArray().Select(l => l.GetString()))
                ? [] : ["Native list labels/counters/levels differ."]);
            if (MainPart(errors) is { } main)
            {
                // Keep the common reader's DTD prohibition at the original check boundary.
                var document = sharedDocument is { DocumentType: null } ? sharedDocument : ReadXml(main);
                CheckDocument(intent, hasFeature, main, document);
            }

            string? MainPart(List<string> destination)
            {
                if (mainRelationship is null)
                {
                    List<string> diagnostics = [];
                    var part = DocumentPackage.RelatedPart(zip, "", "officeDocument", diagnostics, true);
                    mainRelationship = (part, diagnostics);
                }
                var (related, diagnosticsForPart) = mainRelationship.Value;
                // Each intent still reports the failed relationship at its original position.
                destination.AddRange(diagnosticsForPart);
                return related;
            }

            IReadOnlyList<string> CheckTable(JsonElement value,
                Func<ZipArchive, string, XDocument, JsonElement, List<string>, IReadOnlyList<string>> check)
            {
                List<string> diagnostics = [];
                if (MainPart(diagnostics) is not { } part) { return diagnostics; }
                if (sharedDocument is null)
                {
                    using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open();
                    sharedDocument = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
                    tableDocument = sharedDocument;
                    if (TableReaderNeedsOwnWhitespace(sharedDocument))
                    {
                        // Only the text readers observe this whitespace difference.
                        using var tableStream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open();
                        tableDocument = XDocument.Load(tableStream);
                    }
                }
                return check(zip, part, tableDocument ?? sharedDocument, value, diagnostics);
            }

            void Feature(string name, Func<JsonElement, IReadOnlyList<string>> check)
            {
                if (!intent.TryGetProperty(name, out var value)) { return; }
                hasFeature = true;
                errors.AddRange(check(value));
            }
        }
        else
        {
            throw new ArgumentException("Expected .xlsx or .docx.", nameof(packagePath));
        }
        return errors;

        void Require(bool condition, string description)
        {
            if (!condition)
            {
                errors.Add(description);
            }
        }

        void CheckSpreadsheet(JsonElement intent)
        {
            if (intent.TryGetProperty("liveLists", out _) || intent.TryGetProperty("liveBounds", out _))
            { errors.AddRange(ReferencedValidationExpectations.Check(packagePath, intent)); return; }
            if (intent.TryGetProperty("namedReferences", out _)) { errors.AddRange(RelativeNameExpectations.Check(packagePath, intent)); return; }
            if (intent.TryGetProperty("printing", out _)) { errors.AddRange(PrintExpectations.Check(packagePath, intent)); }
            if (intent.TryGetProperty("views", out _)) { errors.AddRange(ViewExpectations.Check(packagePath, intent)); }
            if (intent.TryGetProperty("printStories", out _)) { errors.AddRange(PrintStoryExpectations.Check(packagePath, intent)); }
            if (intent.TryGetProperty("validations", out _))
            {
                errors.AddRange(ValidationExpectations.Check(packagePath, intent));
                if (intent.TryGetProperty("validationData", out var validationData) && validationData.GetBoolean()) { return; }
            }
            if (intent.TryGetProperty("filtering", out _)) { errors.AddRange(FilterExpectations.Check(packagePath, intent)); }
            if (intent.TryGetProperty("conditionalFormatting", out _))
            {
                errors.AddRange(ConditionalExpectations.Check(packagePath, intent));
                if (!intent.TryGetProperty("cells", out _)) { return; }
            }
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
            var mainLinks = ReadXml("_rels/.rels").Root?.Elements(p + "Relationship")
                .Where(link => (string?)link.Attribute("Type") == r.NamespaceName + "/officeDocument").ToArray() ?? [];
            Require(mainLinks.Length == 1, "The workbook relationship is missing or ambiguous.");
            if (mainLinks.Length != 1) { return; }
            var workbookUri = new Uri(new Uri("https://package.invalid/"), (string?)mainLinks[0].Attribute("Target") ?? "");
            var internalWorkbook = (string?)mainLinks[0].Attribute("TargetMode") is null or "Internal"
                && workbookUri.Scheme == "https" && workbookUri.Host == "package.invalid" && workbookUri.Query.Length == 0 && workbookUri.Fragment.Length == 0;
            Require(internalWorkbook, "The workbook relationship is not an internal package target.");
            if (!internalWorkbook) { return; }
            var workbookPart = Uri.UnescapeDataString(workbookUri.AbsolutePath.TrimStart('/'));
            var workbook = ReadXml(workbookPart);
            if (intent.TryGetProperty("linkUpdates", out var linkUpdates))
            { Require(((string?)workbook.Root?.Element(s + "workbookPr")?.Attribute("updateLinks") ?? "userSet") == linkUpdates.GetString(), "The workbook link-update policy differs."); }
            if (intent.TryGetProperty("workbookCodeName", out var workbookCodeName))
            { Require((string?)workbook.Root?.Element(s + "workbookPr")?.Attribute("codeName") == workbookCodeName.GetString(), "The workbook code name differs."); }
            if (intent.TryGetProperty("fileSharing", out var sharing))
            { errors.AddRange(FileSharingExpectations.Check(workbook, sharing)); }
            var sheets = workbook.Descendants(s + "sheet").ToArray();
            if (intent.TryGetProperty("embeddedViewport", out var viewport))
            {
                var nodes = workbook.Root?.Elements(s + "oleSize").ToArray() ?? [];
                Require(nodes.Length == 1, "The embedded viewport range is missing or duplicated.");
                var reference = (string?)nodes.FirstOrDefault()?.Attribute("ref") ?? "";
                if (!System.Text.RegularExpressions.Regex.IsMatch(reference, @"^\$?[A-Za-z]{1,3}\$?[1-9][0-9]{0,6}(?::\$?[A-Za-z]{1,3}\$?[1-9][0-9]{0,6})?$"))
                { Require(false, "The embedded viewport reference is invalid."); }
                else
                {
                    var addresses = reference.ToUpperInvariant().Replace("$", "", StringComparison.Ordinal).Split(':');
                    var first = Position(addresses[0]); var last = Position(addresses[^1]);
                    Require(first == Position(viewport.GetProperty("first").GetString() ?? "")
                        && last == Position(viewport.GetProperty("last").GetString() ?? ""), "The embedded viewport cells differ.");
                }
                var active = (int?)workbook.Root?.Element(s + "bookViews")?.Elements(s + "workbookView").FirstOrDefault()?.Attribute("activeTab") ?? 0;
                Require(active >= 0 && active < sheets.Length && DecodeXstring((string?)sheets[active].Attribute("name") ?? "") == viewport.GetProperty("sheet").GetString(),
                    "The embedded viewport is bound to another active worksheet.");
            }
            Require(sheets.Length == (intent.TryGetProperty("sheetCount", out var count) ? count.GetInt32() : 1), "Sheet count differs.");
            var selected = sheets.Where(sheet => DecodeXstring((string?)sheet.Attribute("name") ?? "") == intent.GetProperty("sheet").GetString()).ToArray();
            Require(selected.Length == 1, "Sheet name differs.");
            if (selected.Length != 1)
            {
                return;
            }
            var sheet = selected[0];
            var workbookSlash = workbookPart.LastIndexOf('/');
            var workbookRelationships = ReadXml(workbookPart[..(workbookSlash + 1)] + "_rels/" + workbookPart[(workbookSlash + 1)..] + ".rels").Descendants(p + "Relationship").ToArray();
            var relationship = workbookRelationships
                .Single(e => (string?)e.Attribute("Id") == (string?)sheet.Attribute(r + "id"));
            var target = new Uri(workbookUri, (string?)relationship.Attribute("Target") ?? "");
            var worksheet = ReadXml(Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/')));
            if (intent.TryGetProperty("sheetCodeName", out var sheetCodeName))
            { Require((string?)worksheet.Root?.Element(s + "sheetPr")?.Attribute("codeName") == sheetCodeName.GetString(), "The worksheet code name differs."); }
            var hyperlinkNodes = worksheet.Descendants(s + "hyperlink").ToArray();
            var worksheetName = Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/'));
            var lastSlash = worksheetName.LastIndexOf('/');
            var linkPart = worksheetName[..(lastSlash + 1)] + "_rels/" + worksheetName[(lastSlash + 1)..] + ".rels";
            var linkRelationships = zip.GetEntry(linkPart) is null ? [] : ReadXml(linkPart).Descendants(p + "Relationship").ToArray();
            var expectedLinks = intent.GetProperty("cells").EnumerateObject().Where(c => c.Value.TryGetProperty("hyperlink", out _)).Select(c => c.Name).ToArray();
            foreach (var link in hyperlinkNodes)
            {
                var rectangle = LinkRange((string?)link.Attribute("ref") ?? "");
                var area = (long)(rectangle.Last.Column - rectangle.First.Column + 1) * (rectangle.Last.Row - rectangle.First.Row + 1);
                Require(area == expectedLinks.Count(address => Covers(rectangle, address)), "Unexpected linked cell or hyperlink range.");
            }
            if (intent.TryGetProperty("calculateOnLoad", out var calculation) && calculation.GetBoolean())
            {
                var properties = workbook.Root?.Element(s + "calcPr");
                Require((string?)properties?.Attribute("calcMode") == "auto" && BooleanAttribute(properties, "fullCalcOnLoad"), "Workbook recalculation intent differs.");
            }
            if (intent.TryGetProperty("calculation", out var policy))
            {
                var properties = workbook.Root?.Element(s + "calcPr");
                Require(((string?)properties?.Attribute("calcMode") ?? "auto") == policy.GetProperty("mode").GetString(), "Workbook calculation mode differs.");
                foreach (var (attribute, property, fallback) in new[] { ("fullCalcOnLoad", "fullOnLoad", false), ("forceFullCalc", "forceFull", false), ("calcOnSave", "onSave", true) })
                {
                    var flag = (string?)properties?.Attribute(attribute);
                    Require(flag is null or "true" or "false" or "1" or "0", "A calculation flag is malformed.");
                    Require((flag is null ? fallback : flag is "true" or "1") == policy.GetProperty(property).GetBoolean(), "Workbook calculation flag differs: " + attribute);
                }
            }
            if (intent.TryGetProperty("definedNames", out var definitions))
            {
                var actual = workbook.Descendants(s + "definedName").ToArray();
                Require(actual.Length == definitions.GetArrayLength(), "Defined-name count differs.");
                foreach (var definition in definitions.EnumerateArray())
                {
                    var local = definition.TryGetProperty("sheet", out var scope) ? scope.GetInt32().ToString(CultureInfo.InvariantCulture) : null;
                    var matches = actual.Where(d => (string?)d.Attribute("name") == definition.GetProperty("name").GetString() && (string?)d.Attribute("localSheetId") == local).ToArray();
                    Require(matches.Length == 1 && matches[0].Value == definition.GetProperty("expression").GetString(), "Defined-name scope/expression differs.");
                }
            }
            var cells = worksheet.Descendants(s + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "");
            var sharedPart = DocumentPackage.RelatedPart(zip, workbookPart, "sharedStrings", errors, false);
            var strings = sharedPart is null ? [] : ReadXml(sharedPart).Descendants(s + "si").ToArray();
            var styleLinks = workbookRelationships.Where(link => (string?)link.Attribute("Type") == r.NamespaceName + "/styles").ToArray();
            Require(styleLinks.Length == 1, "The workbook styles relationship is missing or ambiguous.");
            if (styleLinks.Length != 1) { return; }
            var internalStyles = (string?)styleLinks[0].Attribute("TargetMode") is null or "Internal"
                && Uri.TryCreate(workbookUri, (string?)styleLinks[0].Attribute("Target"), out var stylesUri)
                && stylesUri.Scheme == "https" && stylesUri.Host == "package.invalid" && stylesUri.Query.Length == 0 && stylesUri.Fragment.Length == 0;
            Require(internalStyles, "The workbook styles relationship is not an internal package target.");
            if (!internalStyles) { return; }
            var styles = ReadXml(Uri.UnescapeDataString(new Uri(workbookUri, (string?)styleLinks[0].Attribute("Target") ?? "").AbsolutePath.TrimStart('/')));
            var xfs = styles.Root?.Element(s + "cellXfs")?.Elements().ToArray() ?? [];
            if (intent.TryGetProperty("sheetProtection", out var protection))
            {
                var password = intent.TryGetProperty("sheetPassword", out var sheetPassword) ? sheetPassword.GetString() : null;
                var permissions = intent.TryGetProperty("sheetPermissions", out var sheetPermissions) ? sheetPermissions : default;
                errors.AddRange(ProtectionExpectations.Sheet(worksheet, protection.GetBoolean(), password, permissions));
            }
            var native = nativeContract && intent.TryGetProperty("native", out var nativeIntent) ? nativeIntent : default;
            if (native.ValueKind == JsonValueKind.Object && native.TryGetProperty("automaticRowHeights", out var automatic) && automatic.GetBoolean())
            { Require(!worksheet.Descendants(s + "row").Any(row => BooleanAttribute(row, "customHeight")), "Automatic row sizing became fixed."); }
            var expectedAddresses = intent.GetProperty("cells").EnumerateObject().Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var (address, cell) in cells)
            {
                var meaningful = cell.Element(s + "v") is not null || cell.Element(s + "f") is not null
                    || cell.Element(s + "is") is not null || (string?)cell.Attribute("t") is "s" or "str" or "b" or "inlineStr";
                Require(!meaningful || expectedAddresses.Contains(address), $"{address}: unexpected cell content.");
            }
            foreach (var cellIntent in intent.GetProperty("cells").EnumerateObject())
            {
                var address = cellIntent.Name;
                var spec = cellIntent.Value;
                var nativeCell = native.ValueKind == JsonValueKind.Object && native.TryGetProperty("cells", out var nativeCells)
                    && nativeCells.TryGetProperty(address, out var nativeCellIntent) ? nativeCellIntent : default;
                cells.TryGetValue(address, out var cell);
                if (spec.TryGetProperty("protection", out var cellProtection))
                { errors.AddRange(ProtectionExpectations.Cell(styles, worksheet, cell, cellProtection, address)); }
                if (spec.TryGetProperty("borders", out var cellBorders))
                { errors.AddRange(CellBorderExpectations.Cell(styles, worksheet, cell, cellBorders, address)); }
                var kind = (string?)cell?.Attribute("t");
                var value = cell?.Element(s + "v")?.Value ?? "";
                XElement? text = kind == "inlineStr" ? cell?.Element(s + "is") : cell;
                if (kind == "s")
                {
                    text = strings[int.Parse(value, CultureInfo.InvariantCulture)];
                }
                var expectedValue = spec.GetProperty("value").GetString() ?? "";
                switch (spec.GetProperty("type").GetString())
                {
                    case "string":
                        Require(cell is not null && kind is "s" or "inlineStr" or "str", $"{address}: string type differs (empty strings are data).");
                        var actual = kind == "str" ? DecodeXstring(value) : string.Concat(text?.Descendants(s + "t").Select(t => DecodeXstring(t.Value)) ?? []);
                        Require(actual == expectedValue, $"{address}: text/whitespace differs.");
                        break;
                    case "number":
                        Require(cell is not null && kind is null or "n", $"{address}: number type differs.");
                        Require(NumericLiterals.Canonical(value, false) is { } number
                            && number == NumericLiterals.Canonical(expectedValue, false), $"{address}: numeric/cached value differs.");
                        break;
                    case "boolean":
                        Require(kind == "b" && value == expectedValue, $"{address}: boolean differs.");
                        break;
                    case "error":
                        Require(kind == "e" && value == expectedValue, $"{address}: error type/value differs.");
                        break;
                    case "blank":
                        Require(cell is null || kind is null && value.Length == 0 && !cell.Descendants(s + "t").Any(), $"{address}: blank became a value.");
                        break;
                    case "missing-cache":
                        Require(cell?.Element(s + "f") is not null && cell.Element(s + "v") is null, $"{address}: a missing formula cache was replaced.");
                        break;
                    default:
                        throw new InvalidDataException("Unknown expected cell type.");
                }
                if (spec.TryGetProperty("formula", out var formula))
                {
                    Require(cell?.Element(s + "f")?.Value == formula.GetString(), $"{address}: formula differs.");
                }
                if (spec.TryGetProperty("hyperlink", out var expectedLink))
                {
                    var matches = hyperlinkNodes.Where(link => Covers(LinkRange((string?)link.Attribute("ref") ?? ""), address)).ToArray();
                    Require(matches.Length == 1, $"{address}: hyperlink count differs.");
                    var link = matches.FirstOrDefault();
                    var id = (string?)link?.Attribute(r + "id");
                    if (expectedLink.TryGetProperty("target", out var expectedTarget))
                    {
                        var links = linkRelationships.Where(rel => (string?)rel.Attribute("Id") == id).ToArray();
                        Require(links.Length == 1 && (string?)links[0].Attribute("Type") == r.NamespaceName + "/hyperlink"
                            && (string?)links[0].Attribute("TargetMode") == "External" && (string?)links[0].Attribute("Target") == expectedTarget.GetString(), $"{address}: external hyperlink target differs.");
                    }
                    else { Require(id is null, $"{address}: internal link became external."); }
                    foreach (var attribute in new[] { "location", "tooltip", "display" })
                    {
                        var expectedAttribute = expectedLink.TryGetProperty(attribute, out var expectedText) ? expectedText.GetString() : null;
                        var actualAttribute = (string?)link?.Attribute(attribute);
                        Require((actualAttribute is null ? null : XmlConvert.DecodeName(actualAttribute)) == expectedAttribute, $"{address}: hyperlink {attribute} differs.");
                    }
                }
                if (spec.TryGetProperty("boldSubstring", out var boldText))
                {
                    Require(text?.Elements(s + "r").Any(run => string.Concat(run.Descendants(s + "t").Select(t => t.Value)) == boldText.GetString()
                        && Enabled(run.Element(s + "rPr")?.Element(s + "b"), "val")) == true, $"{address}: rich bold run differs.");
                }
                if (nativeCell.ValueKind == JsonValueKind.Object && nativeCell.TryGetProperty("wrap", out var wrap))
                {
                    var xf = xfs[int.Parse((string?)cell?.Attribute("s") ?? "0", CultureInfo.InvariantCulture)];
                    Require(BooleanAttribute(xf.Element(s + "alignment"), "wrapText") == wrap.GetBoolean(), $"{address}: wrapping differs.");
                }
                var scalarSpec = spec.TryGetProperty("sourceType", out _) ? spec : nativeCell;
                if (scalarSpec.ValueKind == JsonValueKind.Object && scalarSpec.TryGetProperty("sourceType", out var sourceType))
                {
                    XNamespace data = "urn:lokad:odsoox:source-data:1";
                    XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
                    var sources = cell?.Descendants(data + "scalar").ToArray() ?? [];
                    Require(sources.Length == 1, $"{address}: source scalar record differs.");
                    var source = sources.FirstOrDefault();
                    Require((string?)source?.Attribute(office + "value-type") == sourceType.GetString(), $"{address}: source scalar type differs.");
                    var attribute = sourceType.GetString() switch { "date" => "date-value", "time" => "time-value", _ => "value" };
                    Require((string?)source?.Attribute(office + attribute) == scalarSpec.GetProperty("sourceValue").GetString(), $"{address}: exact source scalar differs.");
                    if (scalarSpec.TryGetProperty("currency", out var currency))
                    {
                        Require((string?)source?.Attribute(office + "currency") == currency.GetString(), $"{address}: source currency differs.");
                    }
                }
                if (spec.TryGetProperty("fill", out var fill))
                {
                    if (NativeCellFormat.Resolve(styles, worksheet, cell, address, errors) is { } xf)
                    {
                        var fillElement = styles.Root?.Element(s + "fills")?.Elements().ElementAt(int.Parse((string?)xf.Attribute("fillId") ?? "0", CultureInfo.InvariantCulture));
                        Require((string?)fillElement?.Element(s + "patternFill")?.Element(s + "fgColor")?.Attribute("rgb") == fill.GetString(), $"{address}: fill differs.");
                    }
                }
                if (spec.TryGetProperty("bold", out var bold))
                {
                    var xf = xfs[int.Parse((string?)cell?.Attribute("s") ?? "0", CultureInfo.InvariantCulture)];
                    var font = styles.Root?.Element(s + "fonts")?.Elements().ElementAt(int.Parse((string?)xf.Attribute("fontId") ?? "0", CultureInfo.InvariantCulture));
                    Require(Enabled(font?.Element(s + "b"), "val") == bold.GetBoolean(), $"{address}: bold cell font differs.");
                }
            }
            if (intent.TryGetProperty("merges", out var merges))
            {
                Require(worksheet.Descendants(s + "mergeCell").Select(m => (string?)m.Attribute("ref"))
                    .SequenceEqual(merges.EnumerateArray().Select(m => m.GetString())), "Merged ranges differ.");
            }
        }

        static ((int Column, int Row) First, (int Column, int Row) Last) LinkRange(string reference)
        {
            var cells = reference.Split(':');
            return (Position(cells[0]), Position(cells[^1]));
        }
        static bool Covers(((int Column, int Row) First, (int Column, int Row) Last) rectangle, string address)
        {
            var cell = Position(address);
            return cell.Column >= rectangle.First.Column && cell.Column <= rectangle.Last.Column
                && cell.Row >= rectangle.First.Row && cell.Row <= rectangle.Last.Row;
        }
        static (int Column, int Row) Position(string address)
        {
            var index = 0; var column = 0;
            while (index < address.Length && address[index] is >= 'A' and <= 'Z') { column = checked(column * 26 + address[index++] - 'A' + 1); }
            return (column, int.Parse(address[index..], CultureInfo.InvariantCulture));
        }

        void CheckDocument(JsonElement intent, bool hasFeature, string main, XDocument document)
        {
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            if (intent.TryGetProperty("storedParagraphs", out var storedParagraphs))
            {
                var actual = document.Descendants(w + "p").Select(p => string.Concat(p.Descendants()
                    .Where(n => n.Ancestors(w + "p").First() == p)
                    .Select(n => n.Name == w + "t" ? n.Value : n.Parent?.Name != w + "r" ? "" : n.Name == w + "tab" ? "\t" : n.Name == w + "br" || n.Name == w + "cr" ? "\n" : "")));
                Require(actual.SequenceEqual(storedParagraphs.EnumerateArray().Select(p => p.GetString())), "Stored paragraph text/order/whitespace differs.");
            }
            if (intent.TryGetProperty("paragraphs", out var wantedParagraphs))
            {
                var paragraphs = document.Descendants(w + "del").Any()
                    ? DocumentRevisionHistory.Read(packagePath).AcceptedParagraphs.ToArray()
                    : document.Descendants(w + "p").Select(ParagraphText).ToArray();
                Require(paragraphs.SequenceEqual(wantedParagraphs.EnumerateArray().Select(p => p.GetString())), "Paragraph text/order/whitespace differs.");
            }
            else if (!hasFeature && !intent.TryGetProperty("storedParagraphs", out _) && !intent.TryGetProperty("sections", out _)
                && !intent.TryGetProperty("tableRowHeights", out _))
            { throw new InvalidDataException("A document intent requires paragraph content or a recognized feature."); }
            if (intent.TryGetProperty("sections", out var sectionIntent))
            {
                var expected = JsonSerializer.Deserialize<SectionLayout[]>(sectionIntent.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                Require(JsonSerializer.Serialize(DocumentSections.Read(packagePath)) == JsonSerializer.Serialize(expected), "Native page/column geometry, section boundaries or page numbering differ.");
            }
            if (intent.TryGetProperty("structure", out var structure))
            {
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var expected = structure.EnumerateArray().Select(item => JsonSerializer.Deserialize<ParagraphStructure>(item.GetRawText(), options));
                Require(DocumentOutline.Read(packagePath).SequenceEqual(expected), "Native outline levels or paragraph keep behavior differ.");
            }
            if (intent.TryGetProperty("bookmarks", out var bookmarks) && intent.TryGetProperty("links", out var hyperlinks))
            {
                var navigation = DocumentNavigation.Read(packagePath);
                foreach (var error in navigation.Errors) { Require(false, error); }
                var expectedRanges = bookmarks.EnumerateArray().Select(b => new BookmarkRange(b.GetProperty("name").GetString() ?? "", Position(b.GetProperty("start")), Position(b.GetProperty("end"))));
                Require(navigation.Bookmarks.OrderBy(b => b.Name, StringComparer.Ordinal).SequenceEqual(expectedRanges.OrderBy(b => b.Name, StringComparer.Ordinal)), "Native bookmark names/range positions differ.");
                var expectedLinks = hyperlinks.EnumerateArray().Select(h => new DocumentHyperlink(Position(h.GetProperty("at")), h.GetProperty("length").GetInt32(), Field(h, "target"), Field(h, "anchor"), Field(h, "tooltip"), Field(h, "frame")));
                Require(navigation.Links.SequenceEqual(expectedLinks), "Resolved native hyperlink ranges/destinations differ.");

                static DocumentPosition Position(JsonElement value) => new(value[0].GetInt32(), value[1].GetInt32());
                static string? Field(JsonElement value, string name) => value.TryGetProperty(name, out var field) ? field.GetString() : null;
            }
            if (intent.TryGetProperty("boldSubstring", out var bold))
            {
                var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
                if (stylePart is null) { return; }
                var properties = new NativeRunProperties(ReadXml(stylePart));
                Require(document.Descendants(w + "p").Any(ContainsBoldText), "Bold document run differs.");

                bool ContainsBoldText(XElement paragraph)
                {
                    var text = new StringBuilder();
                    foreach (var run in paragraph.Descendants(w + "r"))
                    {
                        var value = string.Concat(run.Descendants(w + "t").Select(node => node.Value));
                        if (value.Length == 0) { continue; }
                        if (properties.Bold(run)) { text.Append(value); }
                        else
                        {
                            if (text.ToString().Contains(bold.GetString() ?? "", StringComparison.Ordinal)) { return true; }
                            text.Clear();
                        }
                    }
                    return text.ToString().Contains(bold.GetString() ?? "", StringComparison.Ordinal);
                }
            }
            if (intent.TryGetProperty("numberedItems", out var numbered))
            {
                var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
                if (stylePart is null) { return; }
                var properties = new NativeParagraphProperties(ReadXml(stylePart));
                Require(document.Descendants(w + "p").Count(p => (string?)properties.Find(p, "numPr", "numId")?.Attribute(w + "val") is { } id && id != "0") == numbered.GetInt32(), "Numbered item count differs.");
                _ = DocumentPackage.RelatedPart(zip, main, "numbering", errors, true);
            }
            if (intent.TryGetProperty("tableRowHeights", out var expectedHeights))
            {
                var actualRows = document.Descendants(w + "tr").ToArray();
                Require(actualRows.Length == expectedHeights.GetArrayLength(), "Table row height count differs.");
                foreach (var (row, expectedHeight, index) in actualRows.Zip(expectedHeights.EnumerateArray())
                    .Select((pair, i) => (pair.First, pair.Second, i)))
                {
                    var height = row.Element(w + "trPr")?.Element(w + "trHeight");
                    var rule = (string?)height?.Attribute(w + "hRule");
                    var matches = expectedHeight.ValueKind == JsonValueKind.Null
                        ? height is null || rule == "auto"
                        : height is not null && (rule ?? "atLeast") == expectedHeight.GetProperty("rule").GetString()
                            && (int?)height.Attribute(w + "val") == expectedHeight.GetProperty("twips").GetInt32();
                    Require(matches, $"Table row {index}: height or resize mode differs.");
                }
            }
            if (intent.TryGetProperty("tableRows", out var rows))
            {
                var actualRows = document.Descendants(w + "tr").ToArray();
                Require(actualRows.Length == rows.GetArrayLength(), "Table row count differs.");
                foreach (var (row, index) in rows.EnumerateArray().Select((row, index) => (row, index)))
                {
                    Require(index < actualRows.Length && actualRows[index].Elements(w + "tc")
                        .Select(c => string.Join("\n", c.Elements(w + "p").Select(ParagraphText)))
                        .SequenceEqual(row.EnumerateArray().Select(c => c.GetString())), $"Table row {index}: cells differ.");
                }
            }
            if (intent.TryGetProperty("tables", out var tables))
            {
                var actual = document.Descendants(w + "tbl").ToArray();
                Require(actual.Length == tables.GetArrayLength(), "Table count differs.");
                foreach (var table in tables.EnumerateArray())
                {
                    var name = table.GetProperty("name").GetString();
                    var matches = actual.Where(t => (string?)t.Element(w + "tblPr")?.Element(w + "tblCaption")?.Attribute(w + "val") == name).ToArray();
                    Require(matches.Length == 1, "Table name differs.");
                    if (matches.Length != 1) { continue; }
                    var target = matches[0];
                    var grid = target.Element(w + "tblGrid")?.Elements(w + "gridCol").ToArray() ?? [];
                    Require(grid.Length == table.GetProperty("columns").GetInt32(), $"{name}: grid column count differs.");
                    if (table.TryGetProperty("widths", out var widths))
                    {
                        Require(grid.Select(c => (int?)c.Attribute(w + "w")).SequenceEqual(widths.EnumerateArray().Select(c => c.ValueKind == JsonValueKind.Null ? (int?)null : c.GetInt32())), $"{name}: grid widths differ.");
                    }
                    var targetRows = target.Elements(w + "tr").ToArray();
                    var expectedRows = table.GetProperty("rows");
                    Require(targetRows.Length == expectedRows.GetArrayLength(), $"{name}: row count differs.");
                    foreach (var (row, index) in expectedRows.EnumerateArray().Select((r, i) => (r, i)))
                    {
                        if (index >= targetRows.Length) { continue; }
                        var cells = targetRows[index].Elements(w + "tc").ToArray();
                        Require(cells.Length == row.GetArrayLength(), $"{name} row {index}: native cell count differs.");
                        var column = 0;
                        foreach (var (cell, position) in row.EnumerateArray().Select((c, i) => (c, i)))
                        {
                            if (position >= cells.Length) { continue; }
                            var node = cells[position];
                            var span = (int?)node.Element(w + "tcPr")?.Element(w + "gridSpan")?.Attribute(w + "val") ?? 1;
                            Require(column == cell.GetProperty("column").GetInt32() && span == cell.GetProperty("span").GetInt32(), $"{name} row {index}: grid span/column differs.");
                            var merge = node.Element(w + "tcPr")?.Element(w + "vMerge");
                            var vertical = merge is null ? null : (string?)merge.Attribute(w + "val") ?? "continue";
                            Require(vertical == (cell.TryGetProperty("vertical", out var v) ? v.GetString() : null), $"{name} row {index}: vertical merge differs.");
                            Require(string.Join("\n", node.Elements(w + "p").Select(ParagraphText)) == cell.GetProperty("text").GetString(), $"{name} row {index}: cell text differs.");
                            column += span;
                        }
                        Require(column == grid.Length, $"{name} row {index}: row coverage differs from grid.");
                    }
                }
            }

            if (intent.TryGetProperty("columnBreaks", out var columnBreaks))
            {
                var actual = document.Descendants(w + "p").SelectMany((p, i) => p.Descendants(w + "br").Where(b => (string?)b.Attribute(w + "type") == "column").Select(_ => i));
                Require(actual.SequenceEqual(columnBreaks.EnumerateArray().Select(b => b.GetInt32())), "Column break paragraphs differ.");
            }
            string ParagraphText(XElement paragraph) => DocumentText.Read(paragraph);
        }

        XDocument ReadXml(string name)
        {
            using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException($"Missing part: {name}")).Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
    }

    private static bool TableReaderNeedsOwnWhitespace(XDocument document)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        return document.Descendants().Where(node => node.Name == w + "t" || node.Name == w + "instrText")
            .SelectMany(node => node.DescendantNodes().OfType<XText>())
            .Any(text => text is not XCData && text.Value.All(character => character is ' ' or '\t' or '\r' or '\n')
                && text.Parent?.AncestorsAndSelf().Attributes(XNamespace.Xml + "space").FirstOrDefault()?.Value != "preserve");
    }

    private static IReadOnlyList<string> CheckFormulaBindings(ZipArchive zip, JsonElement intent)
    {
        var errors = new List<string>();
        var name = intent.GetProperty("sheet").GetString() ?? throw new InvalidDataException("A formula intent requires a worksheet name.");
        if (NativeWorksheet.ReadSheet(zip, name, errors) is not { } worksheet) { return errors; }
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var formulas = worksheet.Descendants(s + "c").Where(cell => cell.Element(s + "f") is not null)
            .ToDictionary(cell => (string?)cell.Attribute("r") ?? "", cell => cell.Element(s + "f")?.Value, StringComparer.Ordinal);
        foreach (var expected in intent.GetProperty("formulas").EnumerateObject())
        {
            if (!formulas.Remove(expected.Name, out var formula) || formula is null || !FormulaMatches(formula, expected.Value))
            { errors.Add(expected.Name + ": live formula differs."); }
        }
        foreach (var address in formulas.Keys) { errors.Add(address + ": unexpected live formula."); }
        return errors;

        bool FormulaMatches(string formula, JsonElement expected)
        {
            if (expected.ValueKind == JsonValueKind.String) { return string.Equals(formula, expected.GetString(), StringComparison.Ordinal); }
            try
            {
                var reader = new NativeArrayFormula(DecodeXstring(formula), name, false, false);
                reader.Parse();
                return ArrayCalculationExpectations.ReferencesMatch(reader, expected.GetProperty("ranges"));
            }
            catch (Exception error) when (error is FormatException or OverflowException) { return false; }
        }
    }

    // Decode each ST_Xstring item once; patterns spanning runs and eight-digit names stay literal.
    internal static string DecodeXstring(string value)
    {
        if (!value.Contains("_x", StringComparison.Ordinal)) { return value; }
        var result = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (i + 6 < value.Length && value[i] == '_' && value[i + 1] == 'x' && value[i + 6] == '_'
                && ushort.TryParse(value.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            { result.Append((char)code); i += 6; }
            else { result.Append(value[i]); }
        }
        return result.ToString();
    }

    private static bool Enabled(XElement? element, XName attribute) => element is not null
        && (string?)element.Attribute(attribute) is not ("0" or "false" or "off");

    private static bool BooleanAttribute(XElement? element, XName attribute) => (string?)element?.Attribute(attribute) is "1" or "true";
}
