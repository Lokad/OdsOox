using System.Globalization;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal static class NativeCellFormat
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static XElement? Resolve(XDocument styles, XDocument worksheet, XElement? cell, string address, ICollection<string> errors)
    {
        var index = Index(cell, "s");
        if (cell?.Attribute("s") is null)
        {
            var letters = address.TakeWhile(c => c is >= 'A' and <= 'Z').ToArray();
            var column = letters.Aggregate(0, (number, c) => checked(number * 26 + c - 'A' + 1));
            var row = worksheet.Descendants(S + "row").SingleOrDefault(e => (string?)e.Attribute("r") == address[letters.Length..]);
            var col = worksheet.Root?.Element(S + "cols")?.Elements(S + "col").SingleOrDefault(e => Index(e, "min") <= column && column <= Index(e, "max"));
            index = AppliedRowStyle(row) is not null ? Index(row, "s") : Index(col, "style");
        }
        var formats = styles.Root?.Element(S + "cellXfs")?.Elements(S + "xf").ToArray() ?? [];
        if (index >= 0 && index < formats.Length) { return formats[index]; }
        errors.Add(address + ": native cell format is missing."); return null;
    }

    public static XElement? Border(XDocument styles, XElement format, ICollection<string> errors)
    {
        var id = format.Attribute("borderId");
        if ((string?)format.Attribute("applyBorder") is "0" or "false" || id is null)
        {
            var parents = styles.Root?.Element(S + "cellStyleXfs")?.Elements(S + "xf").ToArray() ?? [];
            var basis = Index(format, "xfId");
            if (basis < 0 || basis >= parents.Length) { errors.Add("The native border base style is missing."); return null; }
            id = parents[basis].Attribute("borderId");
        }
        var index = id is null ? 0 : int.TryParse(id.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1;
        var borders = styles.Root?.Element(S + "borders")?.Elements(S + "border").ToArray() ?? [];
        if (index >= 0 && index < borders.Length) { return borders[index]; }
        errors.Add("The native cell border is missing."); return null;
    }

    public static string? NumberCode(XDocument styles, XElement format, ICollection<string> errors)
    {
        if ((string?)format.Attribute("applyNumberFormat") is "0" or "false")
        {
            var parents = styles.Root?.Element(S + "cellStyleXfs")?.Elements(S + "xf").ToArray() ?? [];
            var parent = Index(format, "xfId");
            if (parent < 0 || parent >= parents.Length) { errors.Add("The native number-format parent is missing."); return null; }
            format = parents[parent];
        }
        var id = Index(format, "numFmtId");
        var definitions = styles.Root?.Element(S + "numFmts")?.Elements(S + "numFmt").Where(n => Index(n, "numFmtId") == id).ToArray() ?? [];
        if (definitions.Length == 1) { return (string?)definitions[0].Attribute("formatCode"); }
        if (definitions.Length != 0) { errors.Add("The native number format is ambiguous."); return null; }
        return id switch { 0 => "General", 12 => "# ?/?", 13 => "# ??/??", _ => null };
    }

    public static XAttribute? AppliedRowStyle(XElement? row) => row is not null && (string?)row.Attribute("customFormat") is "1" or "true" ? row.Attribute("s") : null;
    public static int Index(XElement? element, string name) => element?.Attribute(name) is not { } value ? 0
        : int.TryParse(value.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : -1;
}
