using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class XlsxPrintWriter
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static async Task StartAsync(XmlWriter writer, SheetPrintLayout print)
    {
        await writer.WriteStartElementAsync(null, "sheetPr", Main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "pageSetUpPr", Main).ConfigureAwait(false);
        await Attribute("fitToPage", print.Layout.FitWidth is not null || print.Layout.FitHeight is not null ? "1" : "0").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
    }

    public static async Task FinishAsync(XmlWriter writer, SheetPrintLayout print)
    {
        var layout = print.Layout;
        await writer.WriteStartElementAsync(null, "printOptions", Main).ConfigureAwait(false);
        await Flag("headings", layout.Headings == true).ConfigureAwait(false); await Flag("gridLines", layout.Grid == true).ConfigureAwait(false);
        await Flag("gridLinesSet", true).ConfigureAwait(false);
        await Flag("horizontalCentered", layout.CenterHorizontal == true).ConfigureAwait(false); await Flag("verticalCentered", layout.CenterVertical == true).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "pageMargins", Main).ConfigureAwait(false);
        await Number("left", layout.Left ?? 0).ConfigureAwait(false); await Number("right", layout.Right ?? 0).ConfigureAwait(false);
        await Number("top", layout.Top ?? 0).ConfigureAwait(false); await Number("bottom", layout.Bottom ?? 0).ConfigureAwait(false);
        await Number("header", 0).ConfigureAwait(false); await Number("footer", 0).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "pageSetup", Main).ConfigureAwait(false);
        if (print.Paper is { } paper) { await Integer("paperSize", paper).ConfigureAwait(false); }
        if (print.CustomWidth is { } width) { await Attribute("paperWidth", width.Native).ConfigureAwait(false); }
        if (print.CustomHeight is { } height) { await Attribute("paperHeight", height.Native).ConfigureAwait(false); }
        await Attribute("orientation", print.Orientation).ConfigureAwait(false);
        await Attribute("pageOrder", layout.Order ?? "downThenOver").ConfigureAwait(false);
        await Flag("usePrinterDefaults", false).ConfigureAwait(false);
        await Integer("scale", layout.Scale ?? 100).ConfigureAwait(false);
        if (layout.FitWidth is not null || layout.FitHeight is not null)
        { await Integer("fitToWidth", layout.FitWidth ?? 0).ConfigureAwait(false); await Integer("fitToHeight", layout.FitHeight ?? 0).ConfigureAwait(false); }
        var start = layout.Start ?? new PrintStart(1);
        await Flag("useFirstPageNumber", start.Number is not null).ConfigureAwait(false);
        if (start.Number is { } first) { await Integer("firstPageNumber", first).ConfigureAwait(false); }
        await Attribute("cellComments", layout.Annotations == true ? "atEnd" : "none").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "headerFooter", Main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "oddHeader", Main).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "oddFooter", Main).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        Task Flag(string name, bool value) => Attribute(name, value ? "1" : "0");
        Task Number(string name, double value) => Attribute(name, value.ToString("R", CultureInfo.InvariantCulture));
        Task Integer(string name, uint value) => Attribute(name, value.ToString(CultureInfo.InvariantCulture));
    }
}
