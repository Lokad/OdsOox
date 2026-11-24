using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class WordHeaderFooterWriter
{
    public static int StoryWidth(PageGeometry page, bool footer)
    {
        var layout = footer ? page.FooterLayout : page.HeaderLayout;
        return page.Width - page.Left - page.Right - (layout?.Left ?? 0) - (layout?.Right ?? 0);
    }

    public static async Task<int> StartBoxAsync(XmlWriter writer, PageGeometry page, bool footer, ConversionContext context)
    {
        var layout = (footer ? page.FooterLayout : page.HeaderLayout) ?? new(0, false, 0, 0, 0, false);
        var width = StoryWidth(page, footer);
        if (width < 1) { context.Invalid("Header/footer margins leave no positive content width."); }
        var gap = layout.Dynamic ? 0 : layout.Gap;
        var height = Math.Max(0, layout.Height - layout.Gap);
        if (layout.Exact && height == 0) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A fixed header/footer must leave positive content height after its body gap."); }
        await DocxWriter.Start(writer, "tbl").ConfigureAwait(false);
        await DocxWriter.Start(writer, "tblPr").ConfigureAwait(false);
        await Measure("tblW", width, "dxa").ConfigureAwait(false);
        await Measure("tblInd", layout.Left, "dxa").ConfigureAwait(false);
        await DocxWriter.Start(writer, "tblBorders").ConfigureAwait(false);
        foreach (var side in new[] { "top", "left", "bottom", "right", "insideH", "insideV" }) { await DocxWriter.Value(writer, side, "nil").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "tblLayout").ConfigureAwait(false); await DocxWriter.Attribute(writer, "type", "fixed").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "tblGrid").ConfigureAwait(false); await DocxWriter.Start(writer, "gridCol").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "w", width.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        if (footer && gap > 0) { await GapRowAsync(writer, gap).ConfigureAwait(false); }
        await DocxWriter.Start(writer, "tr").ConfigureAwait(false);
        if (height > 0)
        {
            await DocxWriter.Start(writer, "trPr").ConfigureAwait(false); await DocxWriter.Start(writer, "trHeight").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "val", height.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "hRule", layout.Exact ? "exact" : "atLeast").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await DocxWriter.Start(writer, "tc").ConfigureAwait(false); await DocxWriter.Start(writer, "tcPr").ConfigureAwait(false);
        await Measure("tcW", width, "dxa").ConfigureAwait(false);
        await DocxWriter.Start(writer, "tcMar").ConfigureAwait(false);
        foreach (var side in new[] { "top", "left", "bottom", "right" }) { await Measure(side, 0, "dxa").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        return gap;
        async Task Measure(string name, int value, string type)
        {
            await DocxWriter.Start(writer, name).ConfigureAwait(false); await DocxWriter.Attribute(writer, "w", value.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "type", type).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }
    public static async Task EndBoxAsync(XmlWriter writer, bool footer, int gap)
    {
        await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        if (!footer && gap > 0) { await GapRowAsync(writer, gap).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task GapRowAsync(XmlWriter writer, int height)
    {
        await DocxWriter.Start(writer, "tr").ConfigureAwait(false); await DocxWriter.Start(writer, "trPr").ConfigureAwait(false);
        await DocxWriter.Start(writer, "trHeight").ConfigureAwait(false); await DocxWriter.Attribute(writer, "val", height.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "hRule", "exact").ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "tc").ConfigureAwait(false); await DocxWriter.Start(writer, "tcPr").ConfigureAwait(false);
        await DocxWriter.Start(writer, "tcMar").ConfigureAwait(false);
        foreach (var side in new[] { "top", "left", "bottom", "right" })
        {
            await DocxWriter.Start(writer, side).ConfigureAwait(false); await DocxWriter.Attribute(writer, "w", "0").ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "type", "dxa").ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "p").ConfigureAwait(false); await DocxWriter.Start(writer, "pPr").ConfigureAwait(false);
        await DocxWriter.Start(writer, "spacing").ConfigureAwait(false);
        foreach (var (name, value) in new[] { ("before", "0"), ("after", "0"), ("line", "1"), ("lineRule", "exact") }) { await DocxWriter.Attribute(writer, name, value).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
