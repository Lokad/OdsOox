using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class XlsxViewWriter
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static async Task WorkbookAsync(XmlWriter writer, SpreadsheetSettings settings, SheetNames sheets, ConversionContext context)
    {
        settings.Validate(sheets);
        if (settings.Views.Count == 0) { return; }
        await writer.WriteStartElementAsync(null, "bookViews", Main).ConfigureAwait(false);
        foreach (var view in settings.Views)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await writer.WriteStartElementAsync(null, "workbookView", Main).ConfigureAwait(false);
            if (view.ActiveSheet is not { } index) { throw new InvalidOperationException("The workbook view has no visible worksheet."); }
            await Attribute("activeTab", (index - 1).ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await Attribute("showSheetTabs", view.Tabs ? "1" : "0").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
    }

    public static async Task WorksheetAsync(XmlWriter writer, SpreadsheetSettings settings, string name, int index, bool? rightToLeft, ConversionContext context)
    {
        if (settings.Views.Count == 0) { return; }
        await writer.WriteStartElementAsync(null, "sheetViews", Main).ConfigureAwait(false);
        for (var id = 0; id < settings.Views.Count; id++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var view = settings.Views[id]; var table = view.Tables.GetValueOrDefault(name);
            var modeX = table?.ModeX is > 0; var modeY = table?.ModeY is > 0;
            var frozenX = table?.ModeX == 2; var frozenY = table?.ModeY == 2;
            var left = table?.Left ?? 0; var top = modeY ? table?.Top ?? 0 : table?.Bottom ?? 0;
            var boundaryX = table?.TwipsX ?? table?.SplitX ?? 0; var boundaryY = table?.TwipsY ?? table?.SplitY ?? 0;
            var right = modeX ? table!.Right : left;
            var bottom = modeY ? table!.Bottom : top;
            if (frozenX) { right = Math.Max(boundaryX, right); }
            if (frozenY) { bottom = Math.Max(boundaryY, bottom); }
            var active = (table?.ActivePane ?? 2) & ((modeX ? 1 : 0) | (modeY ? 2 : 0));
            var zoom = table?.Zoom ?? view.Zoom ?? 100; var pageZoom = table?.PageZoom ?? view.PageZoom ?? 60;
            await writer.WriteStartElementAsync(null, "sheetView", Main).ConfigureAwait(false);
            await Integer("workbookViewId", id).ConfigureAwait(false);
            if (rightToLeft == true) { await Flag("rightToLeft", true).ConfigureAwait(false); }
            await Flag("tabSelected", view.ActiveSheet == index).ConfigureAwait(false);
            await Flag("showGridLines", (view.Grid ?? true) && (table?.Grid ?? true)).ConfigureAwait(false);
            if (view.GridColorIndex is { } color)
            {
                await Flag("defaultGridColor", false).ConfigureAwait(false);
                await Integer("colorId", color).ConfigureAwait(false);
            }
            await Flag("showRowColHeaders", view.Headers).ConfigureAwait(false); await Flag("showZeros", view.Zeros).ConfigureAwait(false);
            await Flag("showOutlineSymbols", view.Outline).ConfigureAwait(false);
            await Attribute("view", view.Preview ? "pageBreakPreview" : "normal").ConfigureAwait(false);
            await Integer("zoomScale", view.Preview ? pageZoom : zoom).ConfigureAwait(false);
            await Integer("zoomScaleNormal", zoom).ConfigureAwait(false); await Integer("zoomScaleSheetLayoutView", pageZoom).ConfigureAwait(false);
            await Attribute("topLeftCell", Address(left, top)).ConfigureAwait(false);
            if (modeX || modeY)
            {
                await writer.WriteStartElementAsync(null, "pane", Main).ConfigureAwait(false);
                if (modeX) { await Integer("xSplit", frozenX ? boundaryX - left : boundaryX).ConfigureAwait(false); }
                if (modeY) { await Integer("ySplit", frozenY ? boundaryY - top : boundaryY).ConfigureAwait(false); }
                await Attribute("state", frozenX || frozenY ? "frozen" : "split").ConfigureAwait(false); await Attribute("activePane", Pane(active)).ConfigureAwait(false);
                await Attribute("topLeftCell", Address(right, bottom)).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            for (var pane = 0; pane < 4; pane++)
            {
                if ((pane & 1) != 0 && !modeX || (pane & 2) != 0 && !modeY) { continue; }
                var cell = pane == active ? Address(table?.CursorX ?? 0, table?.CursorY ?? 0) : Address((pane & 1) == 0 ? left : right, (pane & 2) == 0 ? top : bottom);
                await writer.WriteStartElementAsync(null, "selection", Main).ConfigureAwait(false);
                if (modeX || modeY) { await Attribute("pane", Pane(pane)).ConfigureAwait(false); }
                await Attribute("activeCell", cell).ConfigureAwait(false); await Attribute("sqref", cell).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Attribute(string key, string value) => writer.WriteAttributeStringAsync(null, key, null, value);
        Task Integer(string key, int value) => Attribute(key, value.ToString(CultureInfo.InvariantCulture));
        Task Flag(string key, bool value) => Attribute(key, value ? "1" : "0");
    }

    private static string Pane(int value) => value switch { 0 => "topLeft", 1 => "topRight", 2 => "bottomLeft", _ => "bottomRight" };
    private static string Address(int column, int row) => XlsxWriter.ColumnName(column + 1) + (row + 1).ToString(CultureInfo.InvariantCulture);
}
