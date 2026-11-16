using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class ImageBlip
{
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public static async Task WriteAsync(XmlWriter writer, ImageContent image, int opacity)
    {
        await writer.WriteStartElementAsync("a", "blip", A).ConfigureAwait(false);
        if (image.Raster is { } raster) { await writer.WriteAttributeStringAsync("r", "embed", R, raster.Relationship).ConfigureAwait(false); }
        if (opacity != 100000)
        {
            await writer.WriteStartElementAsync("a", "alphaModFix", A).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "amt", null, opacity.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (image.Svg is { } svg)
        {
            await writer.WriteStartElementAsync("a", "extLst", A).ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "ext", A).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "uri", null, "{96DAC541-7B7A-43D3-8B79-37D633B846F1}").ConfigureAwait(false);
            await writer.WriteStartElementAsync("asvg", "svgBlip", "http://schemas.microsoft.com/office/drawing/2016/SVG/main").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("r", "embed", R, svg.Relationship).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
