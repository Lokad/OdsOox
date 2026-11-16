using System.Globalization;
using System.Xml;
using static Lokad.OdsOox.DocxWriter;

namespace Lokad.OdsOox;

internal sealed record WordTableColumn(WordTablePatch Format, WordTablePatch CellStyle);

internal static class WordTableWriter
{
    public static async Task StartAsync(XmlWriter writer, WordTableInstanceStyle style, string? name, WordTablePatch format, IReadOnlyList<int?> widths)
    {
        await Start(writer, "tbl").ConfigureAwait(false);
        await Start(writer, "tblPr").ConfigureAwait(false);
        await Value(writer, "tblStyle", style.Id).ConfigureAwait(false);
        await WidthAsync(writer, "tblW", format.PercentWidth ?? format.Width ?? 5000, format.PercentWidth is not null || format.Width is null ? "pct" : "dxa").ConfigureAwait(false);
        await Value(writer, "jc", format.Alignment ?? "left").ConfigureAwait(false);
        if (format.CollapsingBorders == true) { await WidthAsync(writer, "tblCellSpacing", 0, "dxa").ConfigureAwait(false); }
        if (format.LeftMargin is { } left) { await WidthAsync(writer, "tblInd", left, "dxa").ConfigureAwait(false); }
        if (format.CollapsingBorders != true) { await BordersAsync(writer, "tblBorders", format).ConfigureAwait(false); }
        await ShadingAsync(writer, format.Fill).ConfigureAwait(false);
        await Start(writer, "tblLayout").ConfigureAwait(false);
        await Attribute(writer, "type", "fixed").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await Start(writer, "tblCellMar").ConfigureAwait(false);
        foreach (var side in new[] { "top", "left", "bottom", "right" }) { await WidthAsync(writer, side, 0, "dxa").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        if (name is not null) { await Value(writer, "tblCaption", name).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await Start(writer, "tblGrid").ConfigureAwait(false);
        foreach (var width in widths)
        {
            await Start(writer, "gridCol").ConfigureAwait(false);
            if (width is { } value) { await Attribute(writer, "w", Invariant(value)).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public static async Task RowAsync(XmlWriter writer, WordTablePatch format, bool header)
    {
        await Start(writer, "tr").ConfigureAwait(false);
        await Start(writer, "trPr").ConfigureAwait(false);
        if (format.CannotSplit is { } split) { await Value(writer, "cantSplit", split ? "on" : "off").ConfigureAwait(false); }
        if (format.RowHeight is { } height)
        {
            await Start(writer, "trHeight").ConfigureAwait(false);
            await Attribute(writer, "val", Invariant(height)).ConfigureAwait(false);
            await Attribute(writer, "hRule", format.ExactHeight == true ? "exact" : "atLeast").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (header) { await Value(writer, "tblHeader", "on").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public static async Task CellAsync(XmlWriter writer, WordTablePatch format, int span, string? verticalMerge, int? width)
    {
        await Start(writer, "tc").ConfigureAwait(false);
        await CellPropertiesAsync(writer, format, span, verticalMerge, width).ConfigureAwait(false);
    }

    public static async Task CellPropertiesAsync(XmlWriter writer, WordTablePatch format, int span, string? verticalMerge, int? width)
    {
        await Start(writer, "tcPr").ConfigureAwait(false);
        if (width is { } preferred) { await WidthAsync(writer, "tcW", preferred, "dxa").ConfigureAwait(false); }
        if (span != 1) { await Value(writer, "gridSpan", Invariant(span)).ConfigureAwait(false); }
        if (verticalMerge is not null) { await Value(writer, "vMerge", verticalMerge).ConfigureAwait(false); }
        await BordersAsync(writer, "tcBorders", format).ConfigureAwait(false);
        await ShadingAsync(writer, format.Fill).ConfigureAwait(false);
        if (format.PaddingTop is not null || format.PaddingLeft is not null || format.PaddingBottom is not null || format.PaddingRight is not null)
        {
            await Start(writer, "tcMar").ConfigureAwait(false);
            foreach (var (side, value) in new[] { ("top", format.PaddingTop), ("left", format.PaddingLeft), ("bottom", format.PaddingBottom), ("right", format.PaddingRight) })
            { if (value is { } padding) { await WidthAsync(writer, side, padding, "dxa").ConfigureAwait(false); } }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (format.Vertical is { } vertical) { await Value(writer, "vAlign", vertical).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task BordersAsync(XmlWriter writer, string element, WordTablePatch format)
    {
        if (format.Top is null && format.Bottom is null && format.Left is null && format.Right is null) { return; }
        await Start(writer, element).ConfigureAwait(false);
        foreach (var (side, border) in new[] { ("top", format.Top), ("left", format.Left), ("bottom", format.Bottom), ("right", format.Right) })
        {
            if (border is null) { continue; }
            await Start(writer, side).ConfigureAwait(false);
            await Attribute(writer, "val", border.Style).ConfigureAwait(false);
            if (border.Style is not ("nil" or "none"))
            {
                await Attribute(writer, "sz", Invariant(border.Size)).ConfigureAwait(false);
                if (border.Color is not null) { await Attribute(writer, "color", border.Color).ConfigureAwait(false); }
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task ShadingAsync(XmlWriter writer, string? fill)
    {
        if (fill is null) { return; }
        await Start(writer, "shd").ConfigureAwait(false);
        await Attribute(writer, "val", "clear").ConfigureAwait(false);
        await Attribute(writer, "fill", fill).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task WidthAsync(XmlWriter writer, string element, int width, string type)
    {
        await Start(writer, element).ConfigureAwait(false);
        await Attribute(writer, "w", Invariant(width)).ConfigureAwait(false);
        await Attribute(writer, "type", type).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
