using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class FontExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent, bool document)
    {
        using var zip = ZipFile.OpenRead(path);
        var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (stylePart is null) { return errors; }
        var styles = Read(stylePart);
        var content = Read(main);
        var expected = intent.GetProperty("fontFaces");
        if (document)
        {
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var needsTable = expected.EnumerateArray().Any(item => item.TryGetProperty("family", out _) || item.TryGetProperty("pitch", out _));
            var tablePart = DocumentPackage.RelatedPart(zip, main, "fontTable", errors, needsTable);
            if (tablePart is null && needsTable) { return errors; }
            var table = tablePart is null ? null : Read(tablePart);
            if (table is not null) { Require(table.Root?.Name == w + "fonts", "The live font-table root is invalid."); }
            var runProperties = new NativeRunProperties(styles);
            foreach (var item in expected.EnumerateArray())
            {
                var runs = NativeTextSelections.Find(content, item.GetProperty("text").GetString() ?? "",
                    item.TryGetProperty("paragraph", out var paragraph) ? paragraph.GetInt32() : null);
                Require(runs.Count == 1, "An intended font run is missing or ambiguous.");
                if (runs.Count != 1) { continue; }
                var script = item.TryGetProperty("script", out var selection) ? selection.GetString() : "latin";
                var attributes = script switch { "latin" => new[] { "ascii", "hAnsi" }, "asian" => ["eastAsia"], "complex" => ["cs"], _ => throw new InvalidDataException("An intended font script is unknown.") };
                var name = item.GetProperty("font").GetString();
                Require(runs[0].All(run => attributes.All(attribute => runProperties.Font(run, attribute) == name)), "A run's live font name differs.");
                if (!item.TryGetProperty("family", out _) && !item.TryGetProperty("pitch", out _)) { continue; }
                var faces = table?.Root?.Elements(w + "font").Where(font => string.Equals((string?)font.Attribute(w + "name"), name, StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
                Require(faces.Length == 1, "A run's font-table binding is missing or ambiguous.");
                if (faces.Length != 1) { continue; }
                if (item.TryGetProperty("family", out var family))
                { Require(((string?)faces[0].Element(w + "family")?.Attribute(w + "val") ?? "auto") == family.GetString(), "A run's font family differs."); }
                if (item.TryGetProperty("pitch", out var pitch))
                { Require(((string?)faces[0].Element(w + "pitch")?.Attribute(w + "val") ?? "default") == pitch.GetString(), "A run's font pitch differs."); }
            }
        }
        else
        {
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            var selected = content.Root?.Element(s + "sheets")?.Elements(s + "sheet").Where(sheet => (string?)sheet.Attribute("name") == intent.GetProperty("sheet").GetString()).ToArray() ?? [];
            Require(selected.Length == 1, "An intended font worksheet is missing or ambiguous.");
            if (selected.Length != 1) { return errors; }
            var id = (string?)selected[0].Attribute(r + "id");
            Require(id is not null, "A font worksheet has no relationship identity.");
            if (id is null) { return errors; }
            var part = DocumentPackage.RelatedPart(zip, main, "worksheet", id, errors, true);
            if (part is null) { return errors; }
            var sheet = Read(part);
            var formats = styles.Root?.Element(s + "cellXfs")?.Elements(s + "xf").ToArray() ?? [];
            var bases = styles.Root?.Element(s + "cellStyleXfs")?.Elements(s + "xf").ToArray() ?? [];
            var fonts = styles.Root?.Element(s + "fonts")?.Elements(s + "font").ToArray() ?? [];
            XElement[]? sharedStrings = null;
            foreach (var item in expected.EnumerateArray())
            {
                var cells = sheet.Descendants(s + "c").Where(cell => (string?)cell.Attribute("r") == item.GetProperty("cell").GetString()).ToArray();
                Require(cells.Length == 1, "An intended font cell is missing or ambiguous.");
                if (cells.Length != 1) { continue; }
                var format = At(formats, Index(cells[0], "s"));
                if (format is null) { continue; }
                if ((string?)format.Attribute("applyFont") is "0" or "false") { format = At(bases, Index(format, "xfId")); }
                if (format is null) { continue; }
                var font = At(fonts, Index(format, "fontId"));
                if (font is null) { continue; }
                if (!item.TryGetProperty("text", out var wantedText)) { CheckFont(font, null, item); continue; }
                {
                    var body = cells[0].Element(s + "is");
                    if ((string?)cells[0].Attribute("t") == "s")
                    {
                        if (sharedStrings is null)
                        {
                            var sharedPart = DocumentPackage.RelatedPart(zip, main, "sharedStrings", errors, true);
                            if (sharedPart is null) { continue; }
                            sharedStrings = Read(sharedPart).Root?.Elements(s + "si").ToArray() ?? [];
                        }
                        if (int.TryParse(cells[0].Element(s + "v")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var sharedId))
                        { body = At(sharedStrings, sharedId); }
                        else { Require(false, "A font shared-string index is invalid."); continue; }
                    }
                    Require(body is not null, "A font text selection has no native string body."); if (body is null) { continue; }
                    var runs = body.Elements().Select(node => (Text: ContentExpectations.DecodeXstring(node.Name == s + "t" ? node.Value : node.Element(s + "t")?.Value ?? ""), Properties: node.Name == s + "r" ? node.Element(s + "rPr") : null)).ToArray();
                    var text = string.Concat(runs.Select(run => run.Text)); var selection = wantedText.GetString() ?? "";
                    var start = text.IndexOf(selection, StringComparison.Ordinal);
                    Require(selection.Length != 0 && start >= 0 && text.IndexOf(selection, start + 1, StringComparison.Ordinal) < 0, "A font text selection is missing or ambiguous.");
                    if (selection.Length == 0 || start < 0) { continue; }
                    var offset = 0;
                    foreach (var run in runs)
                    {
                        if (offset < start + selection.Length && offset + run.Text.Length > start)
                        { CheckFont(font, run.Properties, item); }
                        offset += run.Text.Length;
                    }
                }
            }

            string? Color(XElement? node) => node is null ? "auto" : NativeSpreadsheetColor.Read(node, styles);
            void CheckFont(XElement basis, XElement? properties, JsonElement item)
            {
                if (item.TryGetProperty("font", out var name))
                {
                    var face = properties?.Element(s + "rFont") ?? basis.Element(s + "name");
                    var scheme = properties?.Element(s + "scheme") ?? basis.Element(s + "scheme");
                    Require(scheme is null || (string?)scheme.Attribute("val") == "none", "A live font uses an unqualified theme scheme.");
                    Require(ContentExpectations.DecodeXstring((string?)face?.Attribute("val") ?? "") == name.GetString(), "A live font name differs.");
                }
                if (item.TryGetProperty("family", out var wantedFamily))
                {
                    var family = Index(Element("family"), "val") switch { 1 => "roman", 2 => "swiss", 3 => "modern", 4 => "script", 5 => "decorative", _ => "none" };
                    Require(family == wantedFamily.GetString(), "A live font family differs.");
                }
                if (item.TryGetProperty("size", out var size))
                {
                    var expectedSize = size.ValueKind == JsonValueKind.String ? size.GetString() : size.GetRawText();
                    Require(NumericLiterals.Canonical((string?)Element("sz")?.Attribute("val") ?? "", false) == NumericLiterals.Canonical(expectedSize ?? "", false), "A live font size differs.");
                }
                foreach (var (key, element) in new[] { ("bold", "b"), ("italic", "i") })
                {
                    if (item.TryGetProperty(key, out var wanted))
                    { var node = Element(element); Require((node is not null && (string?)node.Attribute("val") is not ("0" or "false")) == wanted.GetBoolean(), "A live font effect differs: " + key); }
                }
                if (item.TryGetProperty("color", out var color)) { Require(Color(Element("color")) == color.GetString(), "A live font color differs."); }
                XElement? Element(string name) => properties?.Element(s + name) ?? basis.Element(s + name);
            }
        }
        return errors;
        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        XElement? At(XElement[] values, int index)
        { if (index >= 0 && index < values.Length) { return values[index]; } errors.Add("A font format/table index is invalid."); return null; }
        static int Index(XElement? element, string name) => element?.Attribute(name) is { } value
            ? int.TryParse(value.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : -1 : 0;
        XDocument Read(string part)
        { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}
