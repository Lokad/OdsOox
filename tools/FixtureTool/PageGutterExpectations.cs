using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Check the authored gutter separately from the physical margin which contains it in ODF.
public static class PageGutterExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        var errors = new List<string>(); using var zip = ZipFile.OpenRead(path);
        var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true);
        if (main is null) { return errors; }
        var settings = DocumentPackage.RelatedPart(zip, main, "settings", errors, false);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var top = false;
        if (settings is not null)
        {
            using var stream = (zip.GetEntry(settings) ?? throw new InvalidDataException()).Open();
            var nodes = XDocument.Load(stream).Root?.Elements(w + "gutterAtTop").ToArray() ?? [];
            if (nodes.Length > 1) { errors.Add("The native top-gutter setting is duplicated."); }
            if (nodes.FirstOrDefault() is { } flag)
            {
                var token = (string?)flag.Attribute(w + "val");
                if (token is not (null or "true" or "1" or "on" or "false" or "0" or "off")) { errors.Add("The native top-gutter flag is invalid."); }
                top = token is null or "true" or "1" or "on";
            }
        }
        var sections = DocumentSections.Read(zip, main, errors); var expected = intent.EnumerateArray().ToArray();
        if (sections.Count != expected.Length) { errors.Add("The number of gutter-bearing sections differs."); return errors; }
        for (var index = 0; index < sections.Count; index++)
        {
            var page = sections[index]; var spec = expected[index];
            var edge = top ? "top" : page.RightGutter ? "right" : "left";
            var left = page.Left + (edge == "left" ? page.Gutter : 0);
            var right = page.Right + (edge == "right" ? page.Gutter : 0);
            var upper = page.Top + (edge == "top" ? page.Gutter : 0);
            if (page.Gutter != spec.GetProperty("width").GetInt32() || edge != spec.GetProperty("edge").GetString()
                || left != spec.GetProperty("left").GetInt32() || right != spec.GetProperty("right").GetInt32()
                || upper != spec.GetProperty("top").GetInt32() || page.Bottom != spec.GetProperty("bottom").GetInt32())
            { errors.Add("Gutter width, binding edge or physical body margins differ at section " + index + "."); }
            if (spec.TryGetProperty("columnWidths", out var widths) && !page.ColumnWidths.SequenceEqual(widths.EnumerateArray().Select(n => n.GetInt32())))
            { errors.Add("Text columns use a different physical body width at section " + index + "."); }
        }
        return errors;
    }
}
