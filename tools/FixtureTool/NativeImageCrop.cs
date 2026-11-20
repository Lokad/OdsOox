using System.Globalization;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

public sealed record PictureCrop(int Left, int Top, int Right, int Bottom);

internal static class NativeImageCrop
{
    public static PictureCrop? Read(XElement? fill, List<string> errors)
    {
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var rectangles = fill?.Elements(a + "srcRect").ToArray() ?? [];
        if (rectangles.Length == 0) { return null; }
        if (rectangles.Length > 1) { errors.Add("Picture source rectangles are duplicated."); }
        var crop = new PictureCrop(Offset("l"), Offset("t"), Offset("r"), Offset("b"));
        return crop == new PictureCrop(0, 0, 0, 0) ? null : crop;

        int Offset(string name)
        {
            var value = (string?)rectangles[0].Attribute(name);
            if (value is null) { return 0; }
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset)) { return offset; }
            if (value.EndsWith('%')
                && decimal.TryParse(value.AsSpan(0, value.Length - 1), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var percent)
                && percent is >= -2147483.648m and <= 2147483.647m
                && decimal.Truncate(percent * 1000) == percent * 1000)
            { return (int)(percent * 1000); }
            errors.Add("A picture source rectangle edge is outside the qualified percentage range or precision.");
            return 0;
        }
    }
}
