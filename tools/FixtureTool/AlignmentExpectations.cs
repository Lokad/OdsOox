using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Fixed alignment intent is independent of stored values, fonts and conditional effects.
public static class AlignmentExpectations
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var native = NativeWorksheet.Read(zip, intent.GetProperty("sheet").GetString() ?? "", errors);
        if (native is null) { return errors; }
        var sheet = native.Sheet; var styles = native.Styles;
        var formats = styles.Root?.Element(s + "cellXfs")?.Elements(s + "xf").ToArray() ?? [];
        var parents = styles.Root?.Element(s + "cellStyleXfs")?.Elements(s + "xf").ToArray() ?? [];
        foreach (var item in intent.GetProperty("alignments").EnumerateObject())
        {
            var cells = sheet.Descendants(s + "c").Where(cell => (string?)cell.Attribute("r") == item.Name).ToArray();
            if (cells.Length != 1) { errors.Add(item.Name + ": the intended alignment cell is missing or ambiguous."); continue; }
            var format = At(formats, Index(cells[0], "s"));
            if (format is null) { continue; }
            var alignment = format.Element(s + "alignment");
            if ((string?)format.Attribute("applyAlignment") is "0" or "false" || alignment is null)
            { alignment = At(parents, Index(format, "xfId"))?.Element(s + "alignment"); }
            if (((string?)alignment?.Attribute("horizontal") ?? "general") != item.Value.GetString())
            { errors.Add(item.Name + ": horizontal alignment differs."); }
        }
        return errors;

        int Index(XElement node, string name) => int.TryParse((string?)node.Attribute(name) ?? "0", NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : -1;
        XElement? At(XElement[] values, int index)
        { if ((uint)index < (uint)values.Length) { return values[index]; } errors.Add("An alignment format binding is invalid."); return null; }
    }
}
