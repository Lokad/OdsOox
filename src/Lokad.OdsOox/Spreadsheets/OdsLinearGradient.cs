using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class OdsLinearGradient
{
    private const string Draw = OdsDrawingReader.Draw;
    private const string Extension = OdfPackage.LibreOfficeExtension;
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    public static async Task<DrawingLinearGradient?> ReadAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        var border = reader.GetAttribute("border", Draw).AsSpan();
        if (reader.GetAttribute("style", Draw) != "linear" || border.Length < 2 || border[^1] != '%'
            || border[0] == '0' && border.Length != 2
            || !int.TryParse(border[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var borderPercent) || borderPercent > 99
            || reader.GetAttribute("start-intensity", Draw) != "100%" || reader.GetAttribute("end-intensity", Draw) != "100%"
            || !OdfLexical.TryRgbColor(reader.GetAttribute("start-color", Draw), out var start)
            || !OdfLexical.TryRgbColor(reader.GetAttribute("end-color", Draw), out var end)
            || !OdfLexical.TryAngle(reader.GetAttribute("angle", Draw), out var angle, out var turn)
            || turn != 360 || angle is < 0 or >= 360
            || xml.FirstUnsupportedAttribute((Draw, "name"), (Draw, "display-name"), (Draw, "style"), (Draw, "angle"),
                (Draw, "border"), (Draw, "start-color"), (Draw, "end-color"), (Draw, "start-intensity"), (Draw, "end-intensity")) is not null
            || reader.IsEmptyElement)
        {
            await xml.SkipElementAsync().ConfigureAwait(false);
            return null;
        }
        var tenths = Math.Round(angle * 10);
        if (Math.Abs(angle * 10 - tenths) > 1e-8)
        {
            await xml.SkipElementAsync().ConfigureAwait(false);
            return null;
        }

        var count = 0;
        var valid = true;
        var depth = reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { valid = false; }
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            valid &= xml.Is(Extension, "gradient-stop") && reader.IsEmptyElement && count < 2
                && reader.GetAttribute("offset", Svg) == (count == 0 ? "0" : "1")
                && reader.GetAttribute("color-type", Extension) == "rgb"
                && OdfLexical.TryRgbColor(reader.GetAttribute("color-value", Extension), out var stop)
                && stop == (count == 0 ? start : end)
                && xml.FirstUnsupportedAttribute((Svg, "offset"), (Extension, "color-type"), (Extension, "color-value")) is null;
            count++;
            await xml.SkipElementAsync().ConfigureAwait(false);
        }
        // Calc's flat border becomes the region preceding the first native gradient stop.
        return valid && count == 2 ? new(start, end, (4500 - (int)tenths) % 3600 * 6000, borderPercent * 1000) : null;
    }
}
