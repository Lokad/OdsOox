using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class DrawingShadowWriter
{
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    public static async Task WriteAsync(XmlWriter writer, DrawingShadow? shadow, ConversionContext context)
    {
        if (shadow is null) { return; }
        var distance = Math.Round(Math.Sqrt((double)shadow.X * shadow.X + (double)shadow.Y * shadow.Y), MidpointRounding.AwayFromZero);
        if (distance > 27273042316900)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The drawing shadow offset exceeds the native radial distance bound."); }
        var direction = (long)Math.Round(Math.Atan2(shadow.Y, shadow.X) * 10800000 / Math.PI, MidpointRounding.AwayFromZero);
        direction = (direction + 21600000) % 21600000;
        await Start("effectLst").ConfigureAwait(false); await Start("outerShdw").ConfigureAwait(false);
        await Number("blurRad", 0).ConfigureAwait(false); await Number("dist", (long)distance).ConfigureAwait(false); await Number("dir", direction).ConfigureAwait(false);
        // ODF offsets are page vectors, independently of drawing mirrors.
        await Attr("rotWithShape", "0").ConfigureAwait(false);
        await Start("srgbClr").ConfigureAwait(false); await Attr("val", shadow.Color[2..]).ConfigureAwait(false);
        await Start("alpha").ConfigureAwait(false); await Number("val", shadow.Opacity).ConfigureAwait(false);
        await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        Task Start(string name) => writer.WriteStartElementAsync("a", name, A);
        Task End() => writer.WriteEndElementAsync();
        Task Attr(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        Task Number(string name, long value) => Attr(name, value.ToString(CultureInfo.InvariantCulture));
    }

}
