using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class LineNumberingExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var stylePart = DocumentPackage.RelatedPart(zip, main, "styles", errors, true);
        if (stylePart is null) { return errors; }
        var content = Read(main); var styles = Read(stylePart); var expected = intent.GetProperty("lineNumbering");
        var actual = content.Descendants(w + "sectPr").ToArray(); var sections = expected.GetProperty("sections").EnumerateArray().ToArray();
        if (actual.Length != sections.Length) { errors.Add("Line-number section count differs."); }
        for (var index = 0; index < Math.Min(actual.Length, sections.Length); index++)
        {
            var nodes = actual[index].Elements(w + "lnNumType").ToArray(); var specification = sections[index];
            if (!specification.GetProperty("enabled").GetBoolean())
            { if (nodes.Length != 0) { errors.Add("Disabled line numbering became active."); } continue; }
            if (nodes.Length != 1) { errors.Add("A live line-number configuration is missing or ambiguous."); continue; }
            var node = nodes[0];
            Check("countBy", 1); Check("distance", -1);
            // Word interprets explicit start as skipped numbers; omission starts at one.
            if (node.Attribute(w + "start") is { } start && (!int.TryParse(start.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var skipped) || skipped != 0))
            { errors.Add("The line-number starting value differs."); }
            if (((string?)node.Attribute(w + "restart") ?? "newPage") != specification.GetProperty("restart").GetString())
            { errors.Add("The line-number restart mode differs."); }
            void Check(string name, int fallback)
            {
                if (!specification.TryGetProperty(name, out var desired)) { return; }
                if (!int.TryParse((string?)node.Attribute(w + name) ?? fallback.ToString(CultureInfo.InvariantCulture), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) || value != desired.GetInt32())
                { errors.Add("Line-number configuration differs: " + name); }
            }
        }
        if (expected.TryGetProperty("font", out var font))
        {
            var selected = styles.Descendants(w + "style").Where(style => (string?)style.Attribute(w + "type") == "character" && string.Equals((string?)style.Element(w + "name")?.Attribute(w + "val"), "Line Number", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (selected.Length != 1 || (string?)selected[0].Attribute(w + "styleId") is not { } id)
            { errors.Add("The live line-number character style is missing or ambiguous."); }
            else
            {
                var run = new XElement(w + "r", new XElement(w + "rPr", new XElement(w + "rStyle", new XAttribute(w + "val", id)))); var resolver = new NativeRunProperties(styles);
                if (resolver.Font(run) != font.GetProperty("name").GetString()) { errors.Add("The line-number font differs."); }
                if (resolver.Color(run) != font.GetProperty("color").GetString()) { errors.Add("The line-number color differs."); }
                if (!int.TryParse(resolver.Size(run), NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size != font.GetProperty("halfPoints").GetInt32())
                { errors.Add("The line-number font size differs."); }
            }
        }
        if (expected.TryGetProperty("paragraphFormatting", out var paragraphs))
        { errors.AddRange(ParagraphFormattingExpectations.Check(content, styles, paragraphs)); }
        return errors;
        XDocument Read(string part) { using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open(); return XDocument.Load(stream); }
    }
}
