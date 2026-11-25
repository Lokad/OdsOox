using System.Globalization;
using System.Xml;
using static Lokad.OdsOox.DocxWriter;

namespace Lokad.OdsOox;

internal sealed record WordBorder(string Style, int Size, string? Color)
{
    public OdtBorderWidth? SourceWidth { get; init; }
    public OdtDoubleBorderWidths? SourceComponents { get; init; }
    public bool DeferredWidthWarning { get; init; }
    public bool Visible => Size > 0 && Style is not ("nil" or "none");

    public async Task WriteAsync(XmlWriter writer, string side, int? space, bool? shadow)
    {
        await Start(writer, side).ConfigureAwait(false);
        await Attribute(writer, "val", Style).ConfigureAwait(false);
        if (Style is not ("nil" or "none"))
        {
            await Attribute(writer, "sz", Size.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            if (Color is not null) { await Attribute(writer, "color", Color).ConfigureAwait(false); }
        }
        if (space is { } points && Style != "nil") { await Attribute(writer, "space", points.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false); }
        if (shadow is { } applied && Style is not ("nil" or "none")) { await Attribute(writer, "shadow", applied ? "1" : "0").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
