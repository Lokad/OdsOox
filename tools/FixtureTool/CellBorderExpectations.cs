using System.Text.Json;
using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public static class CellBorderExpectations
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
        var native = NativeWorksheet.Read(zip, intent.GetProperty("sheet").GetString() ?? "", errors);
        if (native is null) { return errors; }
        foreach (var item in intent.GetProperty("cellBorders").EnumerateObject())
        {
            var cells = native.Sheet.Descendants(S + "c").Where(c => (string?)c.Attribute("r") == item.Name).ToArray();
            if (cells.Length > 1) { errors.Add(item.Name + ": the border cell is ambiguous."); continue; }
            errors.AddRange(Cell(native.Styles, native.Sheet, cells.FirstOrDefault(), item.Value, item.Name));
        }
        return errors;
    }

    public static IReadOnlyList<string> Cell(XDocument styles, XDocument worksheet, XElement? cell, JsonElement expected, string address)
    {
        var errors = new List<string>();
        var format = NativeCellFormat.Resolve(styles, worksheet, cell, address, errors);
        if (format is null) { return errors; }
        var border = NativeCellFormat.Border(styles, format, errors);
        if (border is null) { return errors; }
        var actual = Read(border, errors);
        foreach (var property in expected.EnumerateObject())
        {
            if (!actual.TryGetValue(property.Name, out var value)) { throw new InvalidDataException("Unknown cell border expectation: " + property.Name); }
            if (value != property.Value.GetString()) { errors.Add(address + ": cell border differs: " + property.Name + "."); }
        }
        return errors;
    }

    internal static Dictionary<string, string> Read(XElement border, ICollection<string> errors)
    {
        var result = ReadOuter(border, false, errors); var diagonal = ReadDiagonal(border, errors);
        result["diagonalUp"] = diagonal?.Up == true ? diagonal.Value.Paint : "none";
        result["diagonalDown"] = diagonal?.Down == true ? diagonal.Value.Paint : "none";
        return result;
    }

    internal static Dictionary<string, string> ReadOuter(XElement border, bool differential, ICollection<string> errors)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in new[] { "left", "right", "top", "bottom" })
        {
            var nodes = border.Elements(S + name).ToArray();
            if (nodes.Length > 1) { errors.Add("A native border side is duplicated."); }
            if (nodes.Length != 0 || !differential) { result[name] = Paint(nodes.FirstOrDefault(), errors); }
        }
        foreach (var side in border.Elements().Where(e => e.Name.LocalName is not ("left" or "right" or "top" or "bottom" or "diagonal")))
        { if (Paint(side, errors) != "none") { errors.Add("An unqualified native border side is present."); } }
        return result;
    }

    internal static NativeDiagonalPolicy? ReadDiagonal(XElement border, ICollection<string> errors)
    {
        var diagonals = border.Elements(S + "diagonal").ToArray();
        if (diagonals.Length > 1) { errors.Add("The native diagonal border is duplicated."); }
        var up = Flag("diagonalUp"); var down = Flag("diagonalDown");
        if (diagonals.Length == 0 && up is null && down is null) { return null; }
        return new(up, down, Paint(diagonals.FirstOrDefault(), errors));
        bool? Flag(string name)
        {
            var value = (string?)border.Attribute(name);
            if (value is null) { return null; }
            if (value is not ("1" or "0" or "true" or "false")) { errors.Add("A native diagonal direction is malformed."); }
            return value is "1" or "true";
        }
    }

    private static string Paint(XElement? side, ICollection<string> errors)
    {
        var style = (string?)side?.Attribute("style") ?? "none";
        if (style == "none") { return "none"; }
        var color = side?.Element(S + "color"); var rgb = (string?)color?.Attribute("rgb");
        if (color is not null && (color.Attributes().Any(a => a.Name.LocalName is "indexed" or "theme" or "tint")
            || rgb is not null && (rgb.Length != 8 || rgb.Any(c => !Uri.IsHexDigit(c)))))
        { errors.Add("A border color has no qualified explicit RGB mapping."); }
        return style + ":" + (rgb?.ToUpperInvariant() ?? "auto");
    }
}

internal readonly record struct NativeDiagonalPolicy(bool? Up, bool? Down, string Paint)
{
    public void Apply(Dictionary<string, string> format)
    {
        var up = Up ?? format["diagonalUp"] != "none"; var down = Down ?? format["diagonalDown"] != "none";
        format["diagonalUp"] = up ? Paint : "none"; format["diagonalDown"] = down ? Paint : "none";
    }
}
