using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class ImageOpacity
{
    public static async Task WriteAsync(XmlWriter writer, int opacity)
    {
        if (opacity == 100000) { return; }
        await writer.WriteStartElementAsync("a", "alphaModFix", "http://schemas.openxmlformats.org/drawingml/2006/main").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "amt", null, opacity.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
