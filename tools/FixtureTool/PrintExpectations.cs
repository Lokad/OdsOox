using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Independent checks for the authored print fixture. Resolve live OPC sheet and
// built-in-name bindings rather than trusting canonical worksheet filenames.
public static class PrintExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rootRels = Read("_rels/.rels").Root?.Elements().Where(r => ((string?)r.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).ToArray() ?? [];
        Require(rootRels.Length == 1, "The print workbook relationship is missing or ambiguous."); if (rootRels.Length != 1) { return errors; }
        var workbookPart = Resolve("", rootRels[0]); var workbook = Read(workbookPart);
        var slash = workbookPart.LastIndexOf('/'); var relationshipsPart = workbookPart[..(slash + 1)] + "_rels/" + workbookPart[(slash + 1)..] + ".rels";
        var relationships = Read(relationshipsPart).Root?.Elements().ToArray() ?? [];
        XNamespace rns = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var sheets = workbook.Descendants(s + "sheet").ToArray(); var expected = intent.GetProperty("printing").EnumerateArray().ToArray();
        Require(sheets.Length == expected.Length, "Printed sheet count differs.");
        var names = workbook.Descendants(s + "definedName").Where(n => (string?)n.Attribute("name") is "_xlnm.Print_Area" or "_xlnm.Print_Titles").ToArray();
        var consumed = new HashSet<XElement>();
        for (var i = 0; i < Math.Min(sheets.Length, expected.Length); i++)
        {
            var item = expected[i]; var sheet = sheets[i]; var name = (string?)sheet.Attribute("name") ?? "";
            Require(name == item.GetProperty("sheet").GetString(), "Print settings are attached to the wrong sheet.");
            var rels = relationships.Where(r => (string?)r.Attribute("Id") == (string?)sheet.Attribute(rns + "id") && ((string?)r.Attribute("Type"))?.EndsWith("/worksheet", StringComparison.Ordinal) == true).ToArray();
            Require(rels.Length == 1, "A printed worksheet relationship is missing or ambiguous."); if (rels.Length != 1) { continue; }
            var native = Read(Resolve(workbookPart, rels[0])); var root = native.Root; var setup = root?.Element(s + "pageSetup");
            Require(setup is not null, "Worksheet page setup is missing."); if (setup is null) { continue; }
            var orientation = (string?)setup.Attribute("orientation") ?? "default"; Require(orientation is "portrait" or "landscape", "Paper orientation is implicit or invalid.");
            var paper = (string?)setup.Attribute("paperSize") ?? "1";
            var size = paper switch { "1" or "2" or "18" => (8.5, 11.0), "3" or "17" => (11.0, 17.0), "5" => (8.5, 14.0), "8" => (297 / 25.4, 420 / 25.4), "9" => (210 / 25.4, 297 / 25.4), "11" => (148 / 25.4, 210 / 25.4), _ => (double.NaN, double.NaN) };
            if (setup.Attribute("paperWidth") is { } customWidth && setup.Attribute("paperHeight") is { } customHeight) { size = (Measure(customWidth.Value), Measure(customHeight.Value)); }
            if (orientation == "landscape") { size = (size.Item2, size.Item1); }
            Near(size.Item1, item.GetProperty("width").GetDouble(), "Paper width differs."); Near(size.Item2, item.GetProperty("height").GetDouble(), "Paper height differs.");
            var margin = root?.Element(s + "pageMargins"); Require(margin is not null, "Page margins are missing.");
            foreach (var property in item.GetProperty("margins").EnumerateObject()) { Near(Number(margin, property.Name, double.NaN), property.Value.GetDouble(), "Page margin differs: " + property.Name); }
            var fit = Flag(root?.Element(s + "sheetPr")?.Element(s + "pageSetUpPr"), "fitToPage", false);
            var expectedFit = item.GetProperty("fit").GetBoolean(); Require(fit == expectedFit, "The print scaling mode differs.");
            if (fit && expectedFit)
            {
                Near(Number(setup, "fitToWidth", 1), item.GetProperty("fitWidth").GetDouble(), "Horizontal fitting limit differs.");
                Near(Number(setup, "fitToHeight", 1), item.GetProperty("fitHeight").GetDouble(), "Vertical fitting limit differs.");
            }
            else if (!fit && !expectedFit) { Near(Number(setup, "scale", 100), item.GetProperty("scale").GetDouble(), "Print scaling percentage differs."); }
            Require(((string?)setup.Attribute("pageOrder") ?? "downThenOver") == item.GetProperty("order").GetString(), "Print page order differs.");
            var first = item.GetProperty("firstPage"); var useFirst = Flag(setup, "useFirstPageNumber", false);
            Require(useFirst == (first.ValueKind != JsonValueKind.Null), "First-page numbering mode differs.");
            if (useFirst && first.ValueKind != JsonValueKind.Null) { Near(Number(setup, "firstPageNumber", 1), first.GetDouble(), "First-page number differs."); }
            var options = root?.Element(s + "printOptions");
            foreach (var (attribute, property) in new[] { ("headings", "headings"), ("gridLines", "grid"), ("horizontalCentered", "centerHorizontal"), ("verticalCentered", "centerVertical") })
            { Require(Flag(options, attribute, false) == item.GetProperty(property).GetBoolean(), "Print option differs: " + attribute); }
            if (item.GetProperty("grid").GetBoolean()) { Require(Flag(options, "gridLinesSet", true), "The grid printing setting is inactive."); }
            Require(!native.Descendants(s + "headerFooter").Elements().Any(e => e.Value.Length != 0), "Unexpected printed header/footer content.");
            Require(((string?)setup.Attribute("cellComments") ?? "none") == "none", "Comment printing differs.");
            CheckName("_xlnm.Print_Area", "areas"); CheckName("_xlnm.Print_Titles", "titles");

            void CheckName(string builtin, string property)
            {
                var values = item.GetProperty(property).EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
                var matches = names.Where(n => (string?)n.Attribute("name") == builtin && (string?)n.Attribute("localSheetId") == i.ToString(CultureInfo.InvariantCulture)).ToArray();
                Require(matches.Length == (values.Length == 0 ? 0 : 1), "Print-area/title count or sheet scope differs."); if (matches.Length != 1) { return; }
                consumed.Add(matches[0]); var ranges = Ranges(matches[0].Value, name);
                Require(ranges.SequenceEqual(values), "Print-area/title cells, order or sheet binding differ.");
            }
        }
        Require(names.All(consumed.Contains), "An unexpected print-area/title definition is present.");
        return errors;

        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        void Near(double actual, double expected, string message) => Require(double.IsFinite(actual) && Math.Abs(actual - expected) <= 1e-9, message);
        double Number(XElement? element, string name, double fallback) => element?.Attribute(name) is not { } attribute ? fallback : double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;
        bool Flag(XElement? element, string name, bool fallback)
        {
            var value = (string?)element?.Attribute(name); if (value is null) { return fallback; }
            Require(value is "true" or "1" or "false" or "0", "A print flag is invalid."); return value is "true" or "1";
        }
        XDocument Read(string part)
        {
            var entry = zip.GetEntry(part); if (entry is null) { errors.Add("Missing print graph part: " + part); return new(); }
            using var stream = entry.Open(); return XDocument.Load(stream);
        }
        string Resolve(string origin, XElement link)
        {
            if ((string?)link.Attribute("TargetMode") is null or "Internal" && Uri.TryCreate(new Uri("https://package.invalid/" + origin), (string?)link.Attribute("Target"), out var target)
                && target.Host == "package.invalid" && target.Query.Length == 0 && target.Fragment.Length == 0) { return Uri.UnescapeDataString(target.AbsolutePath.TrimStart('/')); }
            errors.Add("An invalid external or malformed print graph target was found."); return "";
        }
        static double Measure(string text)
        {
            var suffix = text.Length >= 2 ? text[^2..] : ""; var divisor = suffix switch { "in" => 1.0, "mm" => 25.4, "cm" => 2.54, "pt" => 72, "pc" => 6, _ => double.NaN };
            return text.Length >= 2 && double.TryParse(text.AsSpan(0, text.Length - 2), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value / divisor : double.NaN;
        }
        string[] Ranges(string formula, string sheet)
        {
            var tokens = new List<string>(); var start = 0; var quoted = false;
            for (var index = 0; index <= formula.Length; index++)
            {
                if (index < formula.Length && formula[index] == '\'') { if (quoted && index + 1 < formula.Length && formula[index + 1] == '\'') { index++; } else { quoted = !quoted; } }
                else if (index == formula.Length || !quoted && formula[index] == ',') { tokens.Add(formula[start..index]); start = index + 1; }
            }
            Require(!quoted, "A native print name has an unclosed quote."); var values = new List<string>();
            foreach (var token in tokens)
            {
                var bang = -1; quoted = false;
                for (var i = 0; i < token.Length; i++)
                {
                    if (token[i] == '\'') { if (quoted && i + 1 < token.Length && token[i + 1] == '\'') { i++; } else { quoted = !quoted; } }
                    else if (!quoted && token[i] == '!') { bang = i; break; }
                }
                Require(bang > 0, "A native print name has no sheet qualifier."); if (bang <= 0) { continue; }
                var name = token[..bang]; if (name.Length > 1 && name[0] == '\'' && name[^1] == '\'') { name = name[1..^1].Replace("''", "'", StringComparison.Ordinal); }
                Require(name == sheet, "A print range resolves to another sheet.");
                var address = token[(bang + 1)..].ToUpperInvariant(); values.Add(address.Contains(':') && address.StartsWith('$') && !address.Any(char.IsLetter) ? address : address.Replace("$", "", StringComparison.Ordinal));
            }
            return values.ToArray();
        }
    }
}
