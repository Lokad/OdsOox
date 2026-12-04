using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class XlsxPrintWriter
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static async Task BreaksAsync(XmlWriter writer, SheetGeometry geometry, ConversionContext context)
    {
        await Axis("rowBreaks", geometry.RowBreaks, SheetGeometry.MaxColumns - 1).ConfigureAwait(false);
        await Axis("colBreaks", geometry.ColumnBreaks, SheetGeometry.MaxRows - 1).ConfigureAwait(false);
        async Task Axis(string name, IReadOnlyList<int> breaks, int maximum)
        {
            if (breaks.Count == 0) { return; }
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            var count = breaks.Count.ToString(CultureInfo.InvariantCulture);
            await writer.WriteAttributeStringAsync(null, "count", null, count).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "manualBreakCount", null, count).ConfigureAwait(false);
            foreach (var position in breaks)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "brk", Main).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "id", null, position.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "min", null, "0").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "max", null, maximum.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "man", null, "1").ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    public static async Task FinishAsync(XmlWriter writer, SheetPrintLayout print)
    {
        var layout = print.Layout;
        var stories = print.Stories;
        var header = stories?.ReservesHeader(layout.Header) == true;
        var footer = stories?.ReservesFooter(layout.Footer) == true;
        var scale = layout.Scale ?? 100;
        var singleLine = scale == 100 && layout.FitWidth is null && layout.FitHeight is null;
        var headerPoints = singleLine && stories is { EvenHeader: null, FirstHeader: null } ? stories.HeaderSingleLinePoints : 0;
        var footerPoints = singleLine && stories is { EvenFooter: null, FirstFooter: null } ? stories.FooterSingleLinePoints : 0;
        await writer.WriteStartElementAsync(null, "printOptions", Main).ConfigureAwait(false);
        await Flag("headings", layout.Headings == true).ConfigureAwait(false); await Flag("gridLines", layout.Grid == true).ConfigureAwait(false);
        await Flag("gridLinesSet", true).ConfigureAwait(false);
        await Flag("horizontalCentered", layout.CenterHorizontal == true).ConfigureAwait(false); await Flag("verticalCentered", layout.CenterVertical == true).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "pageMargins", Main).ConfigureAwait(false);
        await Number("left", layout.Left ?? 0).ConfigureAwait(false); await Number("right", layout.Right ?? 0).ConfigureAwait(false);
        await Number("top", (layout.Top ?? 0) + (header ? layout.Header?.Reservation(scale / 100.0, headerPoints) ?? 0 : 0)).ConfigureAwait(false);
        await Number("bottom", (layout.Bottom ?? 0) + (footer ? layout.Footer?.Reservation(scale / 100.0, footerPoints) ?? 0 : 0)).ConfigureAwait(false);
        await Number("header", header ? layout.Top ?? 0 : 0).ConfigureAwait(false); await Number("footer", footer ? layout.Bottom ?? 0 : 0).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "pageSetup", Main).ConfigureAwait(false);
        if (print.Paper is { } paper) { await Integer("paperSize", paper).ConfigureAwait(false); }
        if (print.CustomWidth is { } width) { await Attribute("paperWidth", width.Native).ConfigureAwait(false); }
        if (print.CustomHeight is { } height) { await Attribute("paperHeight", height.Native).ConfigureAwait(false); }
        await Attribute("orientation", print.Orientation).ConfigureAwait(false);
        await Attribute("pageOrder", layout.Order ?? "downThenOver").ConfigureAwait(false);
        // Excel ignores scale when usePrinterDefaults is false without printer settings.
        await Integer("scale", scale).ConfigureAwait(false);
        if (layout.FitWidth is not null || layout.FitHeight is not null)
        { await Integer("fitToWidth", layout.FitWidth ?? 0).ConfigureAwait(false); await Integer("fitToHeight", layout.FitHeight ?? 0).ConfigureAwait(false); }
        var start = layout.Start ?? new PrintStart(1);
        await Flag("useFirstPageNumber", start.Number is not null).ConfigureAwait(false);
        if (start.Number is { } first) { await Integer("firstPageNumber", first).ConfigureAwait(false); }
        await Attribute("cellComments", layout.Annotations == true ? "atEnd" : "none").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "headerFooter", Main).ConfigureAwait(false);
        var even = stories?.EvenHeader is not null || stories?.EvenFooter is not null;
        var firstPage = stories?.FirstHeader is not null || stories?.FirstFooter is not null;
        if (header || footer)
        {
            await Flag("scaleWithDoc", true).ConfigureAwait(false);
            await Flag("alignWithMargins", true).ConfigureAwait(false);
        }
        if (even) { await Flag("differentOddEven", true).ConfigureAwait(false); }
        if (firstPage) { await Flag("differentFirst", true).ConfigureAwait(false); }
        await Story("oddHeader", stories?.Header ?? "").ConfigureAwait(false); await Story("oddFooter", stories?.Footer ?? "").ConfigureAwait(false);
        if (even)
        { await Story("evenHeader", stories?.EvenHeader ?? stories?.Header ?? "").ConfigureAwait(false); await Story("evenFooter", stories?.EvenFooter ?? stories?.Footer ?? "").ConfigureAwait(false); }
        if (firstPage)
        { await Story("firstHeader", stories?.FirstHeader ?? stories?.Header ?? "").ConfigureAwait(false); await Story("firstFooter", stories?.FirstFooter ?? stories?.Footer ?? "").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        Task Flag(string name, bool value) => Attribute(name, value ? "1" : "0");
        Task Number(string name, double value) => Attribute(name, value.ToString("R", CultureInfo.InvariantCulture));
        Task Integer(string name, uint value) => Attribute(name, value.ToString(CultureInfo.InvariantCulture));
        async Task Story(string name, string text)
        {
            await writer.WriteStartElementAsync(null, name, Main).ConfigureAwait(false);
            if (text.Length != 0) { await XlsxWriter.WriteTextAsync(writer, text).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }
}
