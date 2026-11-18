using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class XlsxChartWriter
{
    private const string C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Xdr = XlsxDrawingWriter.Xdr;

    public static string RelationshipId(uint id) => "rIdChart" + Number(id);

    public static async Task FrameAsync(XmlWriter writer, DrawingPlacement placement)
    {
        await Start("graphicFrame").ConfigureAwait(false);
        await Start("nvGraphicFramePr").ConfigureAwait(false);
        await XlsxDrawingWriter.WriteIdentityAsync(writer, placement).ConfigureAwait(false);
        await Start("cNvGraphicFramePr").ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await Start("xfrm").ConfigureAwait(false);
        await writer.WriteStartElementAsync("a", "off", A).ConfigureAwait(false);
        await Attr("x", "0").ConfigureAwait(false);
        await Attr("y", "0").ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await writer.WriteStartElementAsync("a", "ext", A).ConfigureAwait(false);
        await Attr("cx", Number(placement.Picture.Width)).ConfigureAwait(false);
        await Attr("cy", Number(placement.Picture.Height)).ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await writer.WriteStartElementAsync("a", "graphic", A).ConfigureAwait(false);
        await writer.WriteStartElementAsync("a", "graphicData", A).ConfigureAwait(false);
        await Attr("uri", C).ConfigureAwait(false);
        await writer.WriteStartElementAsync("c", "chart", C).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("r", "id", R, RelationshipId(placement.Id)).ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);

        Task Start(string name) => writer.WriteStartElementAsync("xdr", name, Xdr);
        Task Attr(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
        Task End() => writer.WriteEndElementAsync();
    }

    public static async Task WriteAsync(XmlWriter writer, SpreadsheetChartContent chart, ConversionContext context)
    {
        await Start("chartSpace").ConfigureAwait(false);
        await Start("chart").ConfigureAwait(false);
        if (chart.Title is { } title)
        {
            await Start("title").ConfigureAwait(false);
            await Start("tx").ConfigureAwait(false);
            await Start("rich").ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "bodyPr", A).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "p", A).ConfigureAwait(false);
            await writer.WriteStartElementAsync("a", "r", A).ConfigureAwait(false);
            await writer.WriteElementStringAsync("a", "t", A, title).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        else { await Value("autoTitleDeleted", "1").ConfigureAwait(false); }
        await Start("plotArea").ConfigureAwait(false);
        var line = chart.Kind == SpreadsheetChartKind.Line;
        var scatter = chart.Kind == SpreadsheetChartKind.Scatter;
        var circular = chart.IsCircular;
        await Start(chart.Kind switch
        {
            SpreadsheetChartKind.Line => "lineChart",
            SpreadsheetChartKind.Scatter => "scatterChart",
            SpreadsheetChartKind.Pie => "pieChart",
            SpreadsheetChartKind.Doughnut => "doughnutChart",
            _ => "barChart"
        }).ConfigureAwait(false);
        if (scatter)
        {
            // Office uses lineMarker with each series' marker hidden for straight lines without markers.
            await Value("scatterStyle", "lineMarker").ConfigureAwait(false);
        }
        else if (circular)
        {
            await Value("varyColors", "1").ConfigureAwait(false);
        }
        else
        {
            if (!line) { await Value("barDir", "col").ConfigureAwait(false); }
            await Value("grouping", line ? "standard" : "clustered").ConfigureAwait(false);
        }
        var categories = chart.Categories is { } range ? Formula(range) : null;
        for (var i = 0; i < chart.Series.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var series = chart.Series[i];
            await Start("ser").ConfigureAwait(false);
            var index = Number(i);
            await Value("idx", index).ConfigureAwait(false);
            await Value("order", index).ConfigureAwait(false);
            if (series.Label is { } label) { await ReferenceAsync("tx", "strRef", Formula(label)).ConfigureAwait(false); }
            if (scatter)
            {
                await Start("spPr").ConfigureAwait(false);
                await writer.WriteStartElementAsync("a", "ln", A).ConfigureAwait(false);
                await writer.WriteStartElementAsync("a", "solidFill", A).ConfigureAwait(false);
                // Match the unstyled ODF scatter stroke without depending on a workbook theme.
                await writer.WriteStartElementAsync("a", "srgbClr", A).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "val", null, "99CCFF").ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            if (line || scatter)
            {
                await Start("marker").ConfigureAwait(false);
                await Value("symbol", "none").ConfigureAwait(false);
                await End().ConfigureAwait(false);
            }
            if (series.XCoordinates is { } xCoordinates)
            {
                await ReferenceAsync("xVal", "numRef", Formula(xCoordinates)).ConfigureAwait(false);
                await ReferenceAsync("yVal", "numRef", Formula(series.Values)).ConfigureAwait(false);
            }
            else
            {
                if (categories is not null) { await ReferenceAsync("cat", "strRef", categories).ConfigureAwait(false); }
                await ReferenceAsync("val", "numRef", Formula(series.Values)).ConfigureAwait(false);
            }
            if (line || scatter) { await Value("smooth", "0").ConfigureAwait(false); }
            await End().ConfigureAwait(false);
        }
        if (line)
        {
            await Value("marker", "0").ConfigureAwait(false);
            await Value("smooth", "0").ConfigureAwait(false);
        }
        if (circular)
        {
            await Value("firstSliceAng", "0").ConfigureAwait(false);
            if (chart.HoleSize is { } hole) { await Value("holeSize", Number(hole)).ConfigureAwait(false); }
        }
        else
        {
            await Value("axId", "1").ConfigureAwait(false);
            await Value("axId", "2").ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);
        if (!circular)
        {
            await AxisAsync(scatter ? "valAx" : "catAx", "1", "2", "b", chart.HorizontalMajorGrid).ConfigureAwait(false);
            await AxisAsync("valAx", "2", "1", "l", chart.MajorGrid).ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);
        if (chart.LegendPosition is { } legend)
        {
            await Start("legend").ConfigureAwait(false);
            await Value("legendPos", legend).ConfigureAwait(false);
            await Value("overlay", "0").ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        if (!circular) { await Value("dispBlanksAs", scatter ? "span" : "gap").ConfigureAwait(false); }
        await End().ConfigureAwait(false);
        await End().ConfigureAwait(false);

        Task Start(string name) => writer.WriteStartElementAsync("c", name, C);
        Task End() => writer.WriteEndElementAsync();
        async Task Value(string name, string text)
        {
            await Start(name).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "val", null, text).ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        async Task ReferenceAsync(string field, string type, string formula)
        {
            await Start(field).ConfigureAwait(false);
            await Start(type).ConfigureAwait(false);
            await writer.WriteElementStringAsync("c", "f", C, formula).ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await End().ConfigureAwait(false);
        }
        async Task AxisAsync(string kind, string id, string cross, string position, bool grid)
        {
            await Start(kind).ConfigureAwait(false);
            await Value("axId", id).ConfigureAwait(false);
            await Start("scaling").ConfigureAwait(false);
            await Value("orientation", "minMax").ConfigureAwait(false);
            await End().ConfigureAwait(false);
            await Value("delete", "0").ConfigureAwait(false);
            await Value("axPos", position).ConfigureAwait(false);
            if (grid) { await Start("majorGridlines").ConfigureAwait(false); await End().ConfigureAwait(false); }
            await Value("tickLblPos", "nextTo").ConfigureAwait(false);
            await Value("crossAx", cross).ConfigureAwait(false);
            await Value("crosses", "autoZero").ConfigureAwait(false);
            if (!scatter && kind == "valAx") { await Value("crossBetween", line ? "midCat" : "between").ConfigureAwait(false); }
            await End().ConfigureAwait(false);
        }
    }

    private static string Formula(ChartRange range)
    {
        var formula = "'" + range.Sheet.Replace("'", "''", StringComparison.Ordinal) + "'!" + Address(range.First);
        return range.Count == 1 ? formula : formula + ":" + Address(range.Last);

        static string Address(OdfCellReference cell) => "$" + XlsxWriter.ColumnName(cell.Column) + "$" + Number(cell.Row);
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
