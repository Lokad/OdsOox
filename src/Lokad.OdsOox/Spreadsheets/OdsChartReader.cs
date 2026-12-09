using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct ChartRange(string Sheet, OdfCellReference First, OdfCellReference Last)
{
    public int Count => Math.Max(Last.Row - First.Row, Last.Column - First.Column) + 1;
    public bool IsRectangle => First.Row != Last.Row && First.Column != Last.Column;

    public bool RefersToSameCells(ChartRange other)
        => string.Equals(Sheet, other.Sheet, StringComparison.OrdinalIgnoreCase)
            && First.Row == other.First.Row && First.Column == other.First.Column
            && Last.Row == other.Last.Row && Last.Column == other.Last.Column;
}

internal sealed record ChartSeries(ChartRange Values, ChartRange? Label, ChartRange? XCoordinates)
{
    public ChartRange? BubbleSizes { get; init; }
    public ChartStroke Stroke { get; init; }
    public ChartFill Fill { get; init; }
    public int? SliceOffset { get; init; }
    public IReadOnlyList<ChartPointRun>? Points { get; init; }
    public ChartDataLabel DataLabel { get; init; }
    public ChartMarker Marker { get; init; }
    public IReadOnlyList<ChartTrendline>? Trendlines { get; init; }
    public ChartErrorBar? XErrorBar { get; init; }
    public ChartErrorBar? YErrorBar { get; init; }
}
internal readonly record struct ChartPointRun(int Start, int Count, ChartFill Fill, ChartStroke Stroke, int? SliceOffset)
{
    public ChartDataLabel DataLabel { get; init; }
    public ChartMarker? Marker { get; init; }
    public bool MarkerInheritsSeriesPaint { get; init; }
}
internal readonly record struct ChartMarker(string? Symbol, int Size, string? Color);
internal sealed record ChartTitle(string? Text, ChartRange? Source);
internal enum SpreadsheetChartKind { Bar, Line, Scatter, Pie, Doughnut, Area, Radar, FilledRadar, Bubble, Stock }
internal enum ChartGrouping { Standard, Stacked, PercentStacked }
internal enum ChartBlankMode { Gap, Span, Zero }
internal enum ChartCrossingKind { Automatic, Minimum, Maximum, Value }
internal enum ChartLabelPosition { NearAxis, OutsideStart, OutsideEnd, OtherSide, Hidden }
internal enum ChartTickMark { None, Inside, Outside, Cross }
internal readonly record struct BarPlot(bool Horizontal, int? GapWidth, int? Overlap);
internal readonly record struct ChartAxisScale(bool Logarithmic, double? Minimum, double? Maximum);
internal readonly record struct ChartAxisCrossing(ChartCrossingKind Kind, double Value);
internal readonly record struct ChartLabelText(int? Rotation, bool? Stacked);
[Flags]
internal enum ChartLabelFields { None = 0, Value = 1, Percent = 2, Category = 4, Series = 8, LegendKey = 16 }
internal readonly record struct ChartLabelFormats(string? Value, string? Percent, bool? SourceLinked)
{
    public ChartLabelFormats Inherit(ChartLabelFormats parent) =>
        new(Value ?? parent.Value, Percent ?? parent.Percent, SourceLinked ?? parent.SourceLinked);
}
internal readonly record struct ChartLabelOffset(double X, double Y);
internal readonly record struct ChartDataLabel(ChartLabelFields? Fields, string? Position, string? Separator)
{
    public ChartLabelFormats Formats { get; init; }
    public string? Text { get; init; }
    public ChartLabelOffset? ManualOffset { get; init; }
    public ChartLabelFields DisplayFields => Text is null ? Fields.GetValueOrDefault() : ChartLabelFields.None;
    public ChartLabelFields Numbers => DisplayFields & (ChartLabelFields.Value | ChartLabelFields.Percent);
    public bool HasCaptionSettings => Fields.HasValue || Position is not null || Separator is not null || Text is not null || ManualOffset.HasValue;

    public string? NumberFormat => Numbers switch
    {
        ChartLabelFields.Value => Formats.Value ?? (Formats.SourceLinked == false ? "General" : null),
        ChartLabelFields.Percent => Formats.Percent ?? (Formats.SourceLinked == false ? "0%" : null),
        _ => null
    };

    public ChartDataLabel Inherit(ChartDataLabel parent) =>
        new(Fields ?? parent.Fields, Position ?? parent.Position, Separator ?? parent.Separator)
        { Formats = Formats.Inherit(parent.Formats), Text = Text ?? parent.Text, ManualOffset = ManualOffset };
}
internal readonly record struct ChartTicks(ChartTickMark Major, ChartTickMark Minor, double? MajorUnit, double? MinorUnit);
internal enum ChartDashCap { Default, Round, Square }
internal readonly record struct ChartStrokeDash(int FirstLength, int FirstCount, int SecondLength, int SecondCount, int Space)
{
    public ChartDashCap Cap { get; init; }
}
internal readonly record struct ChartStroke(string? Color, long? Width, int? Opacity, bool? Visible)
{
    public ChartStrokeDash Dash { get; init; }
}
internal readonly record struct ChartFill(string? Color, int? Opacity, bool? Visible);
internal readonly record struct ChartStockBody(ChartFill Fill, ChartStroke Outline);
internal readonly record struct ChartStockPaint(ChartStroke Wick, ChartStockBody Gain, ChartStockBody Loss);
internal readonly record struct ChartGridlines(ChartStroke? Major, ChartStroke? Minor);
internal enum ChartDateIntervalUnit : byte { Days, Months, Years }

internal readonly record struct ChartDateInterval(int Count, ChartDateIntervalUnit Unit);

internal readonly record struct ChartDateIntervals(ChartDateInterval? Major, ChartDateInterval? Minor,
    ChartDateIntervalUnit? BaseUnit);
internal readonly record struct ChartAxis(ChartGridlines Gridlines, bool Reversed, ChartLabelPosition LabelPosition, ChartAxisScale Scale,
    ChartAxisCrossing Crossing)
{
    public string? NumberFormat { get; init; }
    public ChartTitle? Title { get; init; }
    public ChartLabelText LabelText { get; init; }
    public ChartTicks Ticks { get; init; }
    public bool Hidden { get; init; }
    public bool IsDate { get; init; }
    public bool NumberFormatSourceLinked { get; init; }
    public ChartDateIntervals? DateIntervals { get; init; }
}
internal readonly record struct SecondaryChartAxis(ChartAxis Axis, int FirstSeries);
internal readonly record struct ChartManualLayout(bool Inner, double X, double Y, double Width, double Height);
internal sealed record SpreadsheetChartContent(SpreadsheetChartKind Kind, ChartRange? Categories, IReadOnlyList<ChartSeries> Series,
    ChartTitle? Title, string? LegendPosition, ChartAxis XAxis, ChartAxis YAxis, int? HoleSize, int FirstSliceAngle, ChartGrouping Grouping, BarPlot Bar,
    bool IncludeHiddenCells, ChartBlankMode BlankMode, long RetainedBytes) : SpreadsheetDrawingContent
{
    public bool IsCircular => Kind is SpreadsheetChartKind.Pie or SpreadsheetChartKind.Doughnut;
    public ChartManualLayout? ManualLayout { get; init; }
    public bool Smooth { get; init; }
    public int? LineSeriesStart { get; init; }
    public SecondaryChartAxis? SecondaryAxis { get; init; }
    public ChartLocalData? LocalData { get; init; }
    public bool WhiteChartSpaceWithoutOutline { get; init; }
    public ChartFill PlotWallFill { get; init; }
    public ChartFill LegendFill { get; init; }
    public ChartStroke LegendStroke { get; init; }
    public int? LegendFontSize { get; init; }
    public ChartStockPaint? StockPaint { get; init; }
}

// One parser for inline chart documents and chart parts. References remain live workbook ranges.
internal sealed partial class OdsChartReader(OdfPackage package, IMemoryBudget budget, IMemoryReservation memory, long frameBytes,
    bool defaultDateCalendar, ConversionContext context)
{
    private const string Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private const string CalcChart = "http://openoffice.org/2010/chart";
    private const string Draw = OdsDrawingReader.Draw;
    private const string Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private const string Loext = DocumentTheme.SourceNamespace;
    private const string Office = OdfPackage.Office;
    private const string Table = OdfPackage.Table;
    private const string Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Xlink = "http://www.w3.org/1999/xlink";
    private const long MaximumStrokeWidth = 20116800;
    [Flags]
    private enum StyleUse
    {
        None = 0, Plot = 1, XAxis = 2, YAxis = 4, Grid = 8,
        Series = 16, Point = 32, Label = 64, Trendline = 128, ErrorBar = 256,
        OverlaySeries = 512, OverlayPoint = 1024, SecondaryXAxis = 2048, SecondaryYAxis = 4096, ChartSpace = 8192, Wall = 16384,
        Legend = 32768, StockBody = 65536, StockWick = 131072, StockVolume = 262144,
        Axes = XAxis | YAxis | SecondaryXAxis | SecondaryYAxis
    }
    private const StyleUse DataLabelStyles = StyleUse.Plot | StyleUse.Series | StyleUse.Point | StyleUse.Label
        | StyleUse.OverlaySeries | StyleUse.OverlayPoint;
    private readonly record struct PlotLayout(bool? AutomaticPosition, bool? AutomaticSize);
    private readonly record struct PlotRectangle(string? X, string? Y, string? Width, string? Height);
    private readonly record struct TickStyle(ChartTickMark? Major, ChartTickMark? Minor, bool? MarksAtLabels,
        double? MajorInterval, int? MinorDivisor);
    private readonly record struct StrokeStyle(string? Kind, string? Color, string? Width, string? Opacity)
    {
        public ChartStrokeDash Dash { get; init; }
    }
    private readonly record struct FillStyle(string? Kind, string? Color, string? Opacity);
    private readonly record struct GraphicStyle(StrokeStyle Stroke, FillStyle Fill);
    private sealed class ChartAxisSource(string? name)
    {
        public string? Name { get; } = name;
        public ChartStyle? Style { get; set; }
        public ChartTitle? Title { get; set; }
        public ChartGridlines Gridlines { get; set; }
        public ChartLabelPosition? Labels { get; set; }
        public bool Reversed { get; set; }
        public ChartRange? Categories { get; set; }
        public bool CategoriesSeen { get; set; }
    }
    private enum CurveInterpolation { Straight, CubicSpline, BSpline, Stepped }
    private readonly record struct CurveStyle(CurveInterpolation? Interpolation, bool? SingleInterval, bool HasOrder);
    private enum MarkerKind { None, Named, Automatic, Image }
    private static readonly string[] AutomaticSymbols =
    [
        "square", "diamond", "arrow-down", "arrow-up", "arrow-right", "arrow-left", "bow-tie", "hourglass",
        "circle", "star", "x", "plus", "asterisk", "horizontal-bar", "vertical-bar"
    ];
    private readonly record struct MarkerStyle(MarkerKind? Kind, string? Name, decimal? Width, decimal? Height)
    {
        public MarkerStyle Inherit(MarkerStyle parent) =>
            new(Kind ?? parent.Kind, Name ?? parent.Name, Width ?? parent.Width, Height ?? parent.Height);
    }
    [Flags]
    private enum AutomaticLegendPaint { None = 0, Transparent = 1, Solid = 2, SolidWithOpacity = 4 }
    private readonly record struct AutomaticLegendOwner(string Name, AutomaticLegendPaint AllowedPaint, string? StackPlotStyle);
    private sealed record AutomaticLegendStyle(int FontSize, bool Transparent, string Diagnostic);

    private sealed record ChartStyle(int? HoleSize, double? AngleOffset, ChartGrouping? Grouping, bool? ShowLabels, bool? Reversed, int? GapWidth, int? Overlap,
        bool? IncludeHiddenCells, ChartBlankMode? BlankMode, PlotLayout Layout, ChartAxisScale Scale)
    {
        public StyleUse UsedBy { get; set; }
        public bool? Vertical { get; init; }
        public bool? JapaneseCandlestick { get; init; }
        public bool HasBarAxisGrouping { get; init; }
        public bool IsGraphicOnly { get; set; }
        public bool? Visible { get; init; }
        public ChartAxisCrossing Crossing { get; init; }
        public ChartLabelPosition? LabelPosition { get; init; }
        public ChartLabelText LabelText { get; init; }
        public TickStyle Ticks { get; init; }
        public int? SliceOffset { get; init; }
        public ChartDataLabel DataLabel { get; set; }
        public MarkerStyle Marker { get; init; }
        public bool? Lines { get; init; }
        public CurveStyle Curve { get; init; }
        public RegressionStyle Regression { get; init; }
        public ErrorBarStyle ErrorBar { get; init; }
        public bool MarkerPointColorUsed { get; set; }
        public bool SeparatorRetained { get; set; }
        public bool TrendlineNameRetained { get; set; }
        public GraphicStyle Graphic { get; set; }
        public ChartStroke? NativeStroke { get; set; }
        public ChartFill? NativeFill { get; set; }
        public string? DataStyle { get; set; }
        public string? PercentageDataStyle { get; set; }
        public ChartLabelFormats? LabelFormats { get; set; }
        public bool? LinkNumberFormat { get; init; }
        public bool IsOutlineOnly { get; set; }
        public bool IsSolidWallFillOnly { get; set; }
        public bool IsLegendPaintOnly { get; set; }
        public AutomaticLegendStyle? AutomaticLegend { get; set; }
        public bool HasThreeDimensionalProperty { get; init; }
        public bool HasUnqualifiedSeriesSource { get; set; }
        public string? RowSeriesDiagnostic { get; init; }
    }
    private long retainedBytes;

    public async Task<SpreadsheetChartContent?> ReadObjectAsync(XmlPart xml, string sheet)
    {
        var reader = xml.Reader;
        var href = reader.GetAttribute("href", Xlink);
        xml.CheckAttributes((Xlink, "href"), (Xlink, "type"), (Xlink, "show"), (Xlink, "actuate"),
            (OdsDrawingReader.Draw, "notify-on-update-of-ranges"));
        if (reader.GetAttribute("type", Xlink) is not (null or "simple")
            || reader.GetAttribute("show", Xlink) is not (null or "embed")
            || reader.GetAttribute("actuate", Xlink) is not (null or "onLoad"))
        {
            xml.Unsupported("The object link behavior has no chart mapping.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return null;
        }

        if (href is null)
        {
            var seen = false;
            SpreadsheetChartContent? chart = null;
            await ChildrenAsync(xml, async () =>
            {
                if (!xml.Is(Office, "document")) { await OmitAsync(xml, "This inline object has no chart mapping.").ConfigureAwait(false); return; }
                Once(ref seen);
                chart = await ReadDocumentAsync(xml, sheet, false, null).ConfigureAwait(false);
            }).ConfigureAwait(false);
            if (!seen) { xml.Unsupported("An inline object without a chart document is omitted."); }
            return chart;
        }

        using var linkMemory = context.Reserve(budget, checked(256 + href.Length * 16L));
        var directory = OdfMemberReference.ResolvePath(href, "chart", context);
        var part = directory is null ? null : directory.TrimEnd('/') + "/content.xml";
        var hasInlineDocument = false;
        await ChildrenAsync(xml, async () =>
        {
            if (xml.Is(Office, "document")) { hasInlineDocument = true; }
            await OmitAsync(xml, "Inline content alongside a linked chart is unsupported.").ConfigureAwait(false);
        }).ConfigureAwait(false);
        if (part is null || hasInlineDocument) { return null; }
        if (!package.IsChartPart(part))
        {
            context.Unsupported("This object has no manifest-declared spreadsheet chart mapping.");
            return null;
        }

        var automaticLegendOwner = await FindAutomaticCombinationLegendAsync(part).ConfigureAwait(false);
        if (automaticLegendOwner is not null)
        { context.Grow(linkMemory, checked(288 + href.Length * 16L + automaticLegendOwner.Value.Name.Length * 2L)); }
        var result = await package.ReadNestedPartAsync(part, async nested =>
        {
            if (!await nested.ReadAsync().ConfigureAwait(false)) { context.Invalid("The embedded chart part is empty."); }
            while (nested.Reader.NodeType != XmlNodeType.Element && await nested.ReadAsync().ConfigureAwait(false)) { }
            if (!nested.Is(Office, "document-content")) { context.Invalid("The embedded chart content root is invalid."); }
            var chart = await ReadDocumentAsync(nested, sheet, true, automaticLegendOwner).ConfigureAwait(false);
            while (await nested.ReadAsync().ConfigureAwait(false)) { }
            return chart;
        }).ConfigureAwait(false);
        package.MarkChartRead(part);
        return result;
    }

    private async Task<SpreadsheetChartContent?> ReadDocumentAsync(XmlPart xml, string sheet, bool embedded, AutomaticLegendOwner? automaticLegendOwner)
    {
        var reader = xml.Reader;
        var media = reader.GetAttribute("mimetype", Office);
        if (!embedded && media != OdfPackage.ChartMime)
        { await OmitAsync(xml, "This inline document is outside the chart profile.").ConfigureAwait(false); return null; }
        if (embedded && media is not (null or OdfPackage.ChartMime))
        { context.Invalid("The embedded chart's document and manifest media types disagree."); }
        OdfPackage.CheckVersion(reader.GetAttribute("version", Office), context);
        xml.CheckAttributes((Office, "version"), (Office, "mimetype"));
        var hasBody = false;
        var hasAutomaticStyles = false;
        Dictionary<string, ChartStyle>? styles = null;
        IMemoryReservation? styleMemory = null;
        SpreadsheetNumberFormats? numberFormats = null;
        SpreadsheetChartContent? result = null;
        try { await ChildrenAsync(xml, ReadDocumentChildAsync).ConfigureAwait(false); }
        finally
        {
            numberFormats?.Dispose();
            styleMemory?.Dispose();
        }
        if (!hasBody) { context.Invalid("A chart document requires a body."); }
        return result;

        async Task ReadDocumentChildAsync()
        {
            if (xml.Is(Office, "automatic-styles"))
            {
                Once(ref hasAutomaticStyles);
                if (hasBody) { context.Invalid("Chart automatic styles must precede the body."); }
                styleMemory = context.Reserve(budget, 4096);
                styles = await ReadStylesAsync(xml, styleMemory, automaticLegendOwner, ReadNumberStyleAsync).ConfigureAwait(false);
                return;
            }
            if (!xml.Is(Office, "body"))
            { await OmitAsync(xml, "This chart document resource is outside the chart profile.").ConfigureAwait(false); return; }
            Once(ref hasBody);
            xml.CheckAttributes();
            var hasChartBody = false;
            await ChildrenAsync(xml, async () =>
            {
                if (!xml.Is(Office, "chart"))
                { await OmitAsync(xml, "This chart body content is unsupported.").ConfigureAwait(false); return; }
                Once(ref hasChartBody);
                xml.CheckAttributes();
                var hasChart = false;
                await ChildrenAsync(xml, async () =>
                {
                    if (!xml.Is(Chart, "chart"))
                    { await OmitAsync(xml, "This chart document element is unsupported.").ConfigureAwait(false); return; }
                    Once(ref hasChart);
                    result = await ReadChartAsync(xml, sheet, styles, numberFormats, embedded).ConfigureAwait(false);
                }).ConfigureAwait(false);
                if (!hasChart) { context.Invalid("A chart body requires a chart."); }
            }).ConfigureAwait(false);
            if (!hasChartBody) { context.Invalid("A chart document requires an office:chart body."); }
        }

        Task ReadNumberStyleAsync(XmlPart style)
        {
            numberFormats ??= new(budget, context);
            return new OdsNumberStyleReader(numberFormats, context, chart: true).ReadAsync(style, StyleScope.ContentAutomatic);
        }
    }

    private async Task<Dictionary<string, ChartStyle>> ReadStylesAsync(XmlPart xml, IMemoryReservation scratch, AutomaticLegendOwner? automaticLegendOwner,
        Func<XmlPart, Task> readNumberStyle)
    {
        xml.CheckAttributes();
        var styles = new Dictionary<string, ChartStyle>(StringComparer.Ordinal);
        var reader = xml.Reader;
        var estimate = scratch.Bytes;
        await ChildrenAsync(xml, async () =>
        {
            if (reader.NamespaceURI == OdsNumberStyleReader.Number)
            { await readNumberStyle(xml).ConfigureAwait(false); return; }
            if (!xml.Is(Style, "style") || reader.GetAttribute("family", Style) != "chart")
            { await OmitAsync(xml, "This automatic chart style has no native mapping.").ConfigureAwait(false); return; }
            var name = reader.GetAttribute("name", Style);
            if (string.IsNullOrWhiteSpace(name)) { context.Invalid("An automatic chart style requires a name."); }
            var dataStyle = reader.GetAttribute("data-style-name", Style);
            var percentageDataStyle = reader.GetAttribute("percentage-data-style-name", Style);
            var inheritsStyle = reader.GetAttribute("parent-style-name", Style) is not null;
            estimate = checked(estimate + 864 + (name.Length + (dataStyle?.Length ?? 0) + (percentageDataStyle?.Length ?? 0)) * 8L);
            context.Grow(scratch, estimate);
            var graphicOnly = xml.CheckAttributes((Style, "name"), (Style, "family"), (Style, "data-style-name"),
                (Style, "percentage-data-style-name")) && dataStyle is null && percentageDataStyle is null;
            ChartStyle? definition = null;
            GraphicStyle? graphic = null;
            AutomaticLegendStyle? automaticLegend = null;
            var automaticLegendPosition = false;
            var automaticLegendPaint = AutomaticLegendPaint.None;
            await ChildrenAsync(xml, async () =>
            {
                if (xml.Is(Style, "graphic-properties"))
                {
                    if (graphic.HasValue) { context.Invalid("A chart style has duplicate graphic properties."); }
                    var stroke = new StrokeStyle(reader.GetAttribute("stroke", Draw), reader.GetAttribute("stroke-color", Svg),
                        reader.GetAttribute("stroke-width", Svg), reader.GetAttribute("stroke-opacity", Svg));
                    var fill = new FillStyle(reader.GetAttribute("fill", Draw), reader.GetAttribute("fill-color", Draw),
                        reader.GetAttribute("opacity", Draw));
                    estimate = checked(estimate + ((stroke.Kind?.Length ?? 0L) + (stroke.Color?.Length ?? 0L)
                        + (stroke.Width?.Length ?? 0L) + (stroke.Opacity?.Length ?? 0L)
                        + (fill.Kind?.Length ?? 0L) + (fill.Color?.Length ?? 0L) + (fill.Opacity?.Length ?? 0L)) * 2);
                    context.Grow(scratch, estimate);
                    if (stroke.Kind?.Trim() == "dash" && reader.GetAttribute("stroke-dash", Draw) is { } dashName)
                    {
                        stroke = stroke with { Dash = package.FindChartDash(context.Part, dashName, reader.GetAttribute("stroke-linecap", Svg)) };
                    }
                    graphic = new(stroke, fill);
                    // The last two attributes are retained only when the dash and its explicit cap qualify.
                    ReadOnlySpan<(string, string)> attributes = [(Draw, "stroke"), (Svg, "stroke-color"),
                        (Svg, "stroke-width"), (Svg, "stroke-opacity"), (Draw, "fill"), (Draw, "fill-color"),
                        (Draw, "opacity"), (Draw, "stroke-dash"), (Svg, "stroke-linecap")];
                    var end = stroke.Dash == default ? ^2 : stroke.Dash.Cap == ChartDashCap.Default ? ^1 : ^0;
                    var validPaint = xml.CheckAttributes(attributes[..end]);
                    graphicOnly &= validPaint;
                    if (validPaint && automaticLegendOwner is { } owner && owner.Name == name)
                    {
                        automaticLegendPaint = ClassifyAutomaticLegendPaint(graphic.Value) & owner.AllowedPaint;
                    }
                    await ChildrenAsync(xml, () =>
                    {
                        graphicOnly = false;
                        automaticLegendPaint = AutomaticLegendPaint.None;
                        return OmitAsync(xml, "This chart graphic style property is omitted.");
                    }).ConfigureAwait(false);
                    return;
                }
                if (automaticLegendPosition && automaticLegendPaint != AutomaticLegendPaint.None && automaticLegend is null
                    && xml.Is(Style, "text-properties") && ReadLegendFontSize(xml) is { } fontSize)
                {
                    var diagnostic = xml.DescribeUnsupported("This chart style property group is omitted.");
                    estimate = checked(estimate + 48 + diagnostic.Length * 2L);
                    context.Grow(scratch, estimate);
                    automaticLegend = new(fontSize, automaticLegendPaint == AutomaticLegendPaint.Transparent, diagnostic);
                    return;
                }
                if (automaticLegend is { } unbound)
                {
                    context.Unsupported(unbound.Diagnostic);
                    automaticLegend = null;
                }
                automaticLegendPosition = graphicOnly && xml.Is(Style, "chart-properties") && reader.IsEmptyElement
                    && reader.GetAttribute("auto-position", Chart) is "true" or "1"
                    && xml.FirstUnsupportedAttribute((Chart, "auto-position")) is null;
                graphicOnly = false;
                if (!xml.Is(Style, "chart-properties"))
                { await OmitAsync(xml, "This chart style property group is omitted.").ConfigureAwait(false); return; }
                if (definition is not null) { context.Invalid("A chart style has duplicate chart properties."); }
                var hole = reader.GetAttribute("hole-size", Chart) is { } value ? ReadHoleSize(xml, value) : null;
                var offset = reader.GetAttribute("angle-offset", Chart) is { } angle ? ReadAngle("angle-offset", angle) : (double?)null;
                var vertical = ReadBoolean("vertical");
                var stacked = ReadBoolean("stacked");
                var percentage = ReadBoolean("percentage");
                var regression = ReadRegressionStyle(xml);
                var errorBar = ReadErrorBarStyle(xml);
                var extraCharacters = (regression.Name?.Length ?? 0L) + (errorBar.Plus?.Length ?? 0) + (errorBar.Minus?.Length ?? 0);
                if (extraCharacters != 0)
                {
                    estimate = checked(estimate + extraCharacters * 2L);
                    context.Grow(scratch, estimate);
                }
                // The authored orientation is usable only after its plot ownership and local ranges are known.
                var seriesSource = reader.GetAttribute("series-source", Chart);
                string? rowSeriesDiagnostic = null;
                if (!inheritsStyle && seriesSource == "rows" && reader.MoveToAttribute("series-source", Chart))
                {
                    rowSeriesDiagnostic = xml.DescribeUnsupported("Unsupported XML attribute.");
                    reader.MoveToElement();
                    estimate = checked(estimate + 32 + rowSeriesDiagnostic.Length * 2L);
                    context.Grow(scratch, estimate);
                }
                ChartGrouping? grouping = percentage == true ? ChartGrouping.PercentStacked : stacked == true ? ChartGrouping.Stacked
                    : stacked.HasValue || percentage.HasValue ? ChartGrouping.Standard : null;
                definition = new(hole, offset, grouping, ReadBoolean("display-label"), ReadBoolean("reverse-direction"),
                    ReadInteger("gap-width", 0, 500, nonnegative: false), ReadInteger("overlap", -100, 100, nonnegative: false),
                    ReadBoolean("include-hidden-cells"), ReadBlankMode(),
                    new(ReadBoolean("auto-position"), ReadBoolean("auto-size")), ReadScale())
                {
                    Vertical = vertical,
                    JapaneseCandlestick = ReadBoolean("japanese-candle-stick"),
                    HasBarAxisGrouping = reader.GetAttribute("group-bars-per-axis", Chart) is not null,
                    Visible = ReadBoolean("visible"),
                    Crossing = ReadCrossing(),
                    LabelPosition = ReadLabelPosition(),
                    LabelText = ReadLabelText(),
                    Ticks = ReadTicks(),
                    SliceOffset = ReadInteger("pie-offset", 0, 100, nonnegative: true),
                    DataLabel = new(ReadDataLabelFields(), ReadDataLabelPosition(), null),
                    Marker = ReadMarkerStyle(),
                    Lines = ReadBoolean("lines"),
                    Curve = ReadCurveStyle(),
                    Regression = regression,
                    ErrorBar = errorBar,
                    HasThreeDimensionalProperty = reader.GetAttribute("three-dimensional", Chart) is not null,
                    HasUnqualifiedSeriesSource = seriesSource is not null && rowSeriesDiagnostic is null,
                    RowSeriesDiagnostic = rowSeriesDiagnostic,
                    LinkNumberFormat = ReadBoolean("link-data-style-to-source")
                };
                xml.CheckAttributes((Chart, rowSeriesDiagnostic is not null ? "series-source" : ""),
                    (Chart, "japanese-candle-stick"), (Chart, "hole-size"), (Chart, "angle-offset"), (Chart, "pie-offset"), (Chart, "vertical"), (Chart, "stacked"), (Chart, "percentage"),
                    (Chart, "display-label"), (Chart, "visible"), (Chart, "reverse-direction"), (Chart, "gap-width"), (Chart, "overlap"),
                    (Chart, "include-hidden-cells"), (Chart, "treat-empty-cells"), (Chart, "auto-position"), (Chart, "auto-size"),
                    (Chart, "logarithmic"), (Chart, "minimum"), (Chart, "maximum"), (Chart, "axis-position"), (Chart, "axis-label-position"),
                    (Chart, "link-data-style-to-source"), (Style, "rotation-angle"), (Style, "direction"),
                    (Chart, "tick-marks-major-inner"), (Chart, "tick-marks-major-outer"), (Chart, "tick-marks-minor-inner"),
                    (Chart, "tick-marks-minor-outer"), (Chart, "tick-mark-position"), (Chart, "interval-major"),
                    (Chart, "interval-minor-divisor"), (Chart, "data-label-number"), (Chart, "data-label-text"),
                    (Chart, "data-label-series"), (Chart, "data-label-symbol"), (Chart, "label-position"),
                    (Chart, "symbol-type"), (Chart, "symbol-name"), (Chart, "symbol-width"), (Chart, "symbol-height"),
                    (Chart, "lines"), (Chart, "interpolation"), (Chart, "spline-resolution"), (Chart, "spline-order"),
                    (Chart, "regression-type"), (Chart, "regression-name"), (Chart, "regression-max-degree"), (Chart, "regression-period"),
                    (Chart, "regression-moving-type"), (Chart, "regression-force-intercept"), (Chart, "regression-intercept-value"),
                    (Loext, "regression-extrapolate-forward"), (Loext, "regression-extrapolate-backward"),
                    (Chart, "error-category"), (Chart, "error-upper-indicator"), (Chart, "error-lower-indicator"),
                    (Chart, "error-upper-limit"), (Chart, "error-lower-limit"), (Chart, "error-percentage"),
                    (Chart, "error-margin"), (Chart, "error-upper-range"), (Chart, "error-lower-range"));
                var separatorSeen = false;
                await ChildrenAsync(xml, async () =>
                {
                    if (!xml.Is(Chart, "label-separator"))
                    { await OmitAsync(xml, "This chart style property is omitted.").ConfigureAwait(false); return; }
                    Once(ref separatorSeen);
                    xml.CheckAttributes();
                    var separator = await ReadChartParagraphAsync(xml, "data-label separator", additional =>
                    {
                        estimate = checked(estimate + additional);
                        context.Grow(scratch, estimate);
                    }).ConfigureAwait(false);
                    definition.DataLabel = definition.DataLabel with { Separator = separator };
                }).ConfigureAwait(false);
            }).ConfigureAwait(false);
            definition ??= new(null, null, null, null, null, null, null, null, null, default, default);
            definition.HasUnqualifiedSeriesSource |= inheritsStyle;
            definition.DataStyle = dataStyle;
            definition.PercentageDataStyle = percentageDataStyle;
            definition.Graphic = graphic.GetValueOrDefault();
            definition.AutomaticLegend = automaticLegend;
            definition.IsGraphicOnly = graphicOnly && graphic is not null;
            if (graphicOnly && graphic is { } paint)
            {
                var noOutline = paint.Stroke == new StrokeStyle("none", null, null, null);
                var opaqueSolidFill = paint.Fill is { Kind: "solid", Color: not null, Opacity: null };
                var noFill = paint.Fill == new FillStyle("none", null, null);
                var solidOutline = paint.Stroke is { Kind: "solid", Color: not null, Width: not null, Opacity: null };
                definition.IsOutlineOnly = noOutline && paint.Fill == default;
                definition.IsSolidWallFillOnly = paint.Stroke == default && opaqueSolidFill;
                definition.IsLegendPaintOnly = noOutline && opaqueSolidFill || solidOutline && (noFill || opaqueSolidFill);
            }
            if (!styles.TryAdd(name, definition))
            { context.Invalid("An automatic chart style name is duplicated."); }
        }).ConfigureAwait(false);
        return styles;

        bool? ReadBoolean(string name) => ReadChartBoolean(xml, name);

        CurveStyle ReadCurveStyle()
        {
            var interpolation = reader.GetAttribute("interpolation", Chart)?.Trim() switch
            {
                null => (CurveInterpolation?)null,
                "none" => CurveInterpolation.Straight,
                "cubic-spline" => CurveInterpolation.CubicSpline,
                "b-spline" => CurveInterpolation.BSpline,
                "step-start" or "step-end" or "step-center-x" or "step-center-y" => CurveInterpolation.Stepped,
                _ => InvalidInterpolation()
            };
            return new(interpolation, ReadSingleInterval("spline-resolution"), ReadSingleInterval("spline-order").HasValue);

            CurveInterpolation? InvalidInterpolation()
            {
                context.Invalid("The chart interpolation requires an ODF straight, spline or step value.");
                return null;
            }

            bool? ReadSingleInterval(string name)
            {
                if (reader.GetAttribute(name, Chart) is not { } value) { return null; }
                context.CancellationToken.ThrowIfCancellationRequested();
                var digits = value.AsSpan().Trim();
                if (digits.StartsWith("+")) { digits = digits[1..]; }
                digits = digits.TrimStart('0');
                if (digits.IsEmpty || digits.IndexOfAnyExceptInRange('0', '9') >= 0)
                { context.Invalid("The chart " + name + " property requires a positive integer."); }
                return digits is "1";
            }
        }

        MarkerStyle ReadMarkerStyle()
        {
            var kind = reader.GetAttribute("symbol-type", Chart)?.Trim() switch
            {
                null => (MarkerKind?)null,
                "none" => MarkerKind.None,
                "named-symbol" => MarkerKind.Named,
                "automatic" => MarkerKind.Automatic,
                "image" => MarkerKind.Image,
                _ => InvalidMarkerType()
            };
            var glyph = reader.GetAttribute("symbol-name", Chart)?.Trim();
            if (glyph is not null && !AutomaticSymbols.Contains(glyph, StringComparer.Ordinal))
            { context.Invalid("A chart symbol-name requires a named ODF marker glyph."); }
            return new(kind, glyph, ReadDimension("symbol-width"), ReadDimension("symbol-height"));

            MarkerKind? InvalidMarkerType()
            {
                context.Invalid("A chart symbol-type requires none, automatic, named-symbol, or image.");
                return null;
            }

            decimal? ReadDimension(string name)
            {
                if (reader.GetAttribute(name, Chart) is not { } length) { return null; }
                if (!OdfDrawingLength.TryReadValue(length, context, out var emu, "The chart marker dimension"))
                {
                    xml.Unsupported("Chart marker dimensions require absolute lengths. The default size is used for this dimension.");
                    return null;
                }
                if (emu < 0) { context.Invalid("A chart marker dimension must be nonnegative."); }
                return emu / 12700;
            }
        }

        ChartLabelFields? ReadDataLabelFields()
        {
            var number = reader.GetAttribute("data-label-number", Chart);
            var category = ReadBoolean("data-label-text");
            var series = ReadBoolean("data-label-series");
            var symbol = ReadBoolean("data-label-symbol");
            if (number is null && category is null && series is null && symbol is null) { return null; }

            // Calc applies the caption flags as a group whenever the style supplies any of them.
            var fields = number?.Trim() switch
            {
                null or "none" => ChartLabelFields.None,
                "value" => ChartLabelFields.Value,
                "percentage" => ChartLabelFields.Percent,
                "value-and-percentage" => ChartLabelFields.Value | ChartLabelFields.Percent,
                _ => InvalidDataLabelNumber()
            };
            if (category == true) { fields |= ChartLabelFields.Category; }
            if (series == true) { fields |= ChartLabelFields.Series; }
            if (symbol == true) { fields |= ChartLabelFields.LegendKey; }
            return fields;

            ChartLabelFields InvalidDataLabelNumber()
            {
                context.Invalid("The chart data-label-number requires none, value, percentage or value-and-percentage.");
                return default;
            }
        }

        string? ReadDataLabelPosition()
        {
            var source = reader.GetAttribute("label-position", Chart);
            if (source is null) { return null; }
            switch (source.AsSpan().Trim(" \t\r\n"))
            {
                case "avoid-overlap": return "bestFit";
                case "center": return "ctr";
                case "top": return "t";
                case "right": return "r";
                case "bottom": return "b";
                case "left": return "l";
                case "inside": return "inEnd";
                case "outside": return "outEnd";
                case "near-origin": return "inBase";
                case "top-right" or "bottom-right" or "bottom-left" or "top-left": return "";
                default: context.Invalid("The chart label-position value is invalid."); return null;
            }
        }

        ChartAxisCrossing ReadCrossing()
        {
            if (reader.GetAttribute("axis-position", Chart) is not { } source) { return default; }
            var text = source.AsSpan().Trim(" \t\r\n");
            if (text is "start") { return new(ChartCrossingKind.Minimum, 0); }
            if (text is "end") { return new(ChartCrossingKind.Maximum, 0); }
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!OdfLexical.TryDouble(text, out var number))
            { context.Invalid("The chart axis-position requires start, end or an XML double."); }
            if (double.IsFinite(number)) { return new(ChartCrossingKind.Value, number); }
            xml.Unsupported("A non-finite chart axis-position uses automatic crossing.");
            return default;
        }

        ChartLabelPosition? ReadLabelPosition()
        {
            if (reader.GetAttribute("axis-label-position", Chart) is not { } source) { return null; }
            switch (source.AsSpan().Trim(" \t\r\n"))
            {
                case "near-axis": return ChartLabelPosition.NearAxis;
                case "near-axis-other-side": return ChartLabelPosition.OtherSide;
                case "outside-start": return ChartLabelPosition.OutsideStart;
                case "outside-end": return ChartLabelPosition.OutsideEnd;
                default: context.Invalid("The chart axis-label-position requires near-axis, near-axis-other-side, outside-start or outside-end."); return null;
            }
        }

        ChartLabelText ReadLabelText()
        {
            bool? stacked = null;
            switch (reader.GetAttribute("direction", Style))
            {
                case null: break;
                case "ltr": stacked = false; break;
                case "ttb": stacked = true; break;
                default: context.Invalid("The chart style:direction requires ltr or ttb."); break;
            }
            if (reader.GetAttribute("rotation-angle", Style) is not { } source) { return new(null, stacked); }
            var degrees = Math.IEEERemainder(ReadAngle("style:rotation-angle", source), 360);
            if (stacked == true && degrees != 0)
            {
                xml.Unsupported("A stacked chart label cannot retain its rotation. Stacking is preserved.");
                return new(null, stacked);
            }
            if (Math.Abs(degrees) > 90)
            {
                xml.Unsupported("A chart label rotation beyond 90 degrees has no qualified native mapping. The default rotation is used.");
                return new(null, stacked);
            }
            // DrawingML uses clockwise 1/60000 degrees. ODF angles are counterclockwise.
            return new((int)Math.Round(-degrees * 60000, MidpointRounding.AwayFromZero), stacked);
        }

        ChartAxisScale ReadScale()
        {
            var logarithmic = ReadBoolean("logarithmic") == true;
            var minimum = Bound("minimum");
            var maximum = Bound("maximum");
            if (minimum >= maximum)
            {
                xml.Unsupported("A chart axis minimum must be below its maximum. Both bounds use automatic scaling.");
                return new(logarithmic, null, null);
            }
            return new(logarithmic, minimum, maximum);

            double? Bound(string name)
            {
                if (reader.GetAttribute(name, Chart) is not { } source) { return null; }
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!OdfLexical.TryDouble(source.AsSpan().Trim(" \t\r\n"), out var value))
                { context.Invalid("The chart axis " + name + " requires an XML double."); }
                if (!double.IsFinite(value))
                {
                    xml.Unsupported("The chart axis " + name + " must be finite. This bound uses automatic scaling.");
                    return null;
                }
                if (logarithmic && value <= 0)
                {
                    xml.Unsupported("The logarithmic chart axis " + name + " must be positive. This bound uses automatic scaling.");
                    return null;
                }
                return value;
            }
        }

        TickStyle ReadTicks()
        {
            var major = Mark(ReadBoolean("tick-marks-major-inner"), ReadBoolean("tick-marks-major-outer"));
            var minor = Mark(ReadBoolean("tick-marks-minor-inner"), ReadBoolean("tick-marks-minor-outer"));
            bool? atLabels = null;
            if (reader.GetAttribute("tick-mark-position", Chart) is { } position)
            {
                switch (position.AsSpan().Trim(" \t\r\n"))
                {
                    case "at-axis": atLabels = false; break;
                    case "at-labels" or "at-labels-and-axis": atLabels = true; break;
                    default: context.Invalid("The chart tick-mark-position requires at-axis, at-labels or at-labels-and-axis."); break;
                }
            }
            double? interval = null;
            if (reader.GetAttribute("interval-major", Chart) is { } value)
            {
                if (!OdfLexical.TryDouble(value.AsSpan().Trim(" \t\r\n"), out var distance))
                { context.Invalid("The chart interval-major requires an XML double."); }
                if (double.IsFinite(distance) && distance > 0) { interval = distance; }
                else { xml.Unsupported("A chart major interval must be finite and positive. Automatic spacing is used."); }
            }
            int? divisor = null;
            if (reader.GetAttribute("interval-minor-divisor", Chart) is { } count)
            {
                var digits = count.AsSpan().Trim(" \t\r\n");
                if (digits.StartsWith("+")) { digits = digits[1..]; }
                if (digits.IsEmpty || digits.IndexOfAnyExceptInRange('0', '9') >= 0 || digits.IndexOfAnyExcept('0') < 0)
                { context.Invalid("The chart interval-minor-divisor requires a positive integer."); }
                if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) { divisor = parsed; }
                else { xml.Unsupported("The chart minor interval divisor exceeds the supported integer range. Automatic spacing is used."); }
            }
            return new(major, minor, atLabels, interval, divisor);

            static ChartTickMark? Mark(bool? inner, bool? outer) => (inner, outer) switch
            {
                (null, null) => null,
                (true, true) => ChartTickMark.Cross,
                (true, _) => ChartTickMark.Inside,
                (_, true) => ChartTickMark.Outside,
                _ => ChartTickMark.None
            };
        }

        ChartBlankMode? ReadBlankMode()
        {
            switch (reader.GetAttribute("treat-empty-cells", Chart))
            {
                case null: return null;
                case "leave-gap": return ChartBlankMode.Gap;
                case "ignore": return ChartBlankMode.Span;
                case "use-zero": return ChartBlankMode.Zero;
                default: context.Invalid("The chart treat-empty-cells property requires leave-gap, ignore or use-zero."); return null;
            }
        }

        int? ReadInteger(string name, int minimum, int maximum, bool nonnegative)
        {
            if (reader.GetAttribute(name, Chart) is not { } value) { return null; }
            var text = value.AsSpan().Trim();
            var digits = !text.IsEmpty && text[0] is '+' or '-' ? text[1..] : text;
            if (digits.IsEmpty || digits.IndexOfAnyExceptInRange('0', '9') >= 0
                || nonnegative && text[0] == '-' && digits.IndexOfAnyExcept('0') >= 0)
            { context.Invalid("The chart " + name + (nonnegative ? " property requires a nonnegative integer." : " property requires an integer.")); }
            if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                && number >= minimum && number <= maximum) { return number; }
            xml.Unsupported("The chart " + name + (nonnegative
                ? " is outside the qualified 0–100% range. The offset is omitted."
                : " is outside the native range. The default is used."));
            return null;
        }
    }

    private int? ReadHoleSize(XmlPart xml, string value)
    {
        var percent = value.AsSpan().Trim();
        if (percent.IsEmpty || percent[^1] != '%' || OdfLexical.SignedDecimal(percent[..^1], context.CancellationToken) != DecimalSyntax.Valid)
        { context.Invalid("A doughnut hole size requires a decimal percentage."); }
        var number = percent[..^1];
        var point = number.IndexOf('.');
        var whole = point < 0 ? number : number[..point];
        if ((point >= 0 && number[(point + 1)..].IndexOfAnyExcept('0') >= 0)
            || !int.TryParse(whole, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var hole) || hole is < 10 or > 90)
        {
            xml.Unsupported("A native doughnut hole size requires a whole percent from 10% through 90%. The default hole is used.");
            return null;
        }
        return hole;
    }

    private double ReadAngle(string property, string value)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (!OdfLexical.TryAngle(value.AsSpan().Trim(" \t\r\n"), out var number, out var fullTurn))
        { context.Invalid("The chart " + property + " requires a finite ODF angle."); }
        var remainder = number % fullTurn;
        return fullTurn switch { 360 => remainder, 400 => remainder * 9 / 10, _ => remainder / fullTurn * 360 };
    }

    private async Task<AutomaticLegendOwner?> FindAutomaticCombinationLegendAsync(string part)
    {
        // Inspect ownership before reading styles, while no chart model is retained.
        // Unrelated charts keep their diagnostics in document order.
        var probe = new ConversionContext(UnsupportedContentHandling.Strict, LegendProbeDiagnostics.Instance, context.CancellationToken);
        try
        {
            var owner = await package.ReadNestedPartAsync(part, probe, ReadLegendOwnerAsync).ConfigureAwait(false);
            if (owner?.StackPlotStyle is not { } style) { return owner; }
            return await package.ReadNestedPartAsync(part, probe, xml => HasStandaloneStackPlotStyleAsync(xml, style))
                .ConfigureAwait(false) ? owner : null;
        }
        catch (ConversionException error) when (error.Failure == ConversionFailure.InvalidInput)
        {
            return null; // The normal parse reports invalid source in document order.
        }
        catch (ConversionException error) when (error.Failure == ConversionFailure.ResourceLimit)
        {
            var outer = context.Part;
            context.Part = part;
            try { context.Fail(error.Failure, error.Diagnostic.Code, error.Diagnostic.Message); }
            finally { context.Part = outer; }
            throw;
        }

        static async Task<AutomaticLegendOwner?> ReadLegendOwnerAsync(XmlPart xml)
        {
            var reader = xml.Reader;
            while (await xml.ReadAsync().ConfigureAwait(false) && reader.NodeType != XmlNodeType.Element) { }
            if (!xml.Is(Office, "document-content") || reader.IsEmptyElement) { return null; }

            var possibleStyle = false;
            var sawStyles = false;
            ulong stackStyles = 0;
            while (await ReadChildAsync(xml, 0).ConfigureAwait(false))
            {
                if (xml.Is(Office, "automatic-styles"))
                {
                    var styles = await ReadLegendStylesAsync(xml, !sawStyles).ConfigureAwait(false);
                    possibleStyle = styles.PossibleLegend;
                    if (!possibleStyle) { return null; }
                    if (!sawStyles) { stackStyles = styles.StackStyles; }
                    sawStyles = true;
                    continue;
                }
                if (!xml.Is(Office, "body"))
                {
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    continue;
                }
                if (!possibleStyle || !await EnterChildAsync(xml, Office, "chart").ConfigureAwait(false)
                    || !await EnterChildAsync(xml, Chart, "chart").ConfigureAwait(false))
                { return null; }
                var kind = Kind(reader, reader.GetAttribute("class", Chart));
                var link = reader.GetAttribute("href", Xlink);
                if (kind == SpreadsheetChartKind.Bar && link == "." || kind == SpreadsheetChartKind.Area && link is "." or "..")
                {
                    var owner = await ReadCombinationAsync(xml, kind.Value, kind == SpreadsheetChartKind.Area && link == ".").ConfigureAwait(false);
                    if (owner?.StackPlotStyle is not { } style) { return owner; }
                    var bit = CalcStyleBit(style);
                    if (bit == 0) { return owner; }
                    return (stackStyles & bit) != 0 ? owner.Value with { StackPlotStyle = null } : null;
                }
                return null;
            }
            return null;
        }

        static async Task<bool> HasStandaloneStackPlotStyleAsync(XmlPart xml, string name)
        {
            var reader = xml.Reader;
            while (await xml.ReadAsync().ConfigureAwait(false) && reader.NodeType != XmlNodeType.Element) { }
            if (!xml.Is(Office, "document-content") || !await EnterChildAsync(xml, Office, "automatic-styles").ConfigureAwait(false)
                || reader.IsEmptyElement)
            { return false; }
            var depth = reader.Depth;
            while (await ReadChildAsync(xml, depth).ConfigureAwait(false))
            {
                if (xml.Is(Style, "style") && reader.GetAttribute("name", Style) == name)
                {
                    if (reader.GetAttribute("family", Style) != "chart" || reader.GetAttribute("parent-style-name", Style) is not null
                        || !await EnterChildAsync(xml, Style, "chart-properties").ConfigureAwait(false))
                    { return false; }
                    return IsStackPlotStyle(reader);
                }
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            return false;
        }

        static bool IsStackPlotStyle(XmlReader reader) =>
            reader.GetAttribute("stacked", Chart) is "true" or "1"
            && reader.GetAttribute("percentage", Chart) is null or "false" or "0"
            && reader.GetAttribute("treat-empty-cells", Chart) == "use-zero"
            && reader.GetAttribute("series-source", Chart) is null
            && reader.GetAttribute("three-dimensional", Chart) is null
            && reader.GetAttribute("vertical", Chart) is null or "false" or "0"
            && reader.GetAttribute("auto-position", Chart) is "true" or "1"
            && reader.GetAttribute("auto-size", Chart) is "true" or "1";

        // Calc gives its automatic chart styles short consecutive names. A bounded mask
        // records first declarations without holding strings or adding a memory reservation.
        // Names outside that range still use the exact style lookup.
        static ulong CalcStyleBit(string? name)
        {
            if (name is null || name.Length is < 3 or > 4 || !name.StartsWith("ch", StringComparison.Ordinal)
                || name[2] is < '1' or > '9'
                || !int.TryParse(name.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || index > 64)
            { return 0; }
            return 1UL << (index - 1);
        }

        static async Task<(bool PossibleLegend, ulong StackStyles)> ReadLegendStylesAsync(XmlPart xml, bool collectStackStyles)
        {
            var reader = xml.Reader;
            if (reader.IsEmptyElement) { return default; }
            var containers = reader.Depth;
            var possibleLegend = false;
            ulong declared = 0, stacks = 0;
            while (await ReadChildAsync(xml, containers).ConfigureAwait(false))
            {
                var style = xml.Is(Style, "style");
                var chartStyle = style && reader.GetAttribute("family", Style) == "chart";
                var bit = style && collectStackStyles ? CalcStyleBit(reader.GetAttribute("name", Style)) : 0;
                var inspectStack = (bit & ~declared) != 0 && chartStyle && reader.GetAttribute("parent-style-name", Style) is null;
                declared |= bit;
                if (reader.IsEmptyElement || !inspectStack && (!chartStyle || possibleLegend))
                {
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    continue;
                }

                var position = false;
                var paint = false;
                var font = false;
                var depth = reader.Depth;
                while (await ReadChildAsync(xml, depth).ConfigureAwait(false))
                {
                    var properties = xml.Is(Style, "chart-properties");
                    if (inspectStack && properties)
                    {
                        if (IsStackPlotStyle(reader)) { stacks |= bit; }
                        inspectStack = false;
                    }
                    if (!possibleLegend)
                    {
                        position |= properties && reader.GetAttribute("auto-position", Chart) is "true" or "1";
                        paint |= xml.Is(Style, "graphic-properties")
                            && (reader.GetAttribute("fill", Draw) == "solid" && reader.GetAttribute("stroke-color", Svg) is not null
                                || reader.GetAttribute("fill", Draw) == "none" && reader.GetAttribute("stroke", Draw) == "none");
                        font |= xml.Is(Style, "text-properties") && ReadLegendFontSize(xml).HasValue;
                        possibleLegend = position && paint && font;
                    }
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
            }
            return (possibleLegend, stacks);
        }

        static async Task<AutomaticLegendOwner?> ReadCombinationAsync(XmlPart xml, SpreadsheetChartKind plotKind, bool localArea)
        {
            var reader = xml.Reader;
            if (reader.IsEmptyElement) { return null; }
            var depth = reader.Depth;
            string? legend = null;
            var primaryCount = 0;
            var paintedWorksheetAreaLegend = false;
            string? stackPlotStyle = null;
            while (await ReadChildAsync(xml, depth).ConfigureAwait(false))
            {
                if (xml.Is(Chart, "legend"))
                {
                    var position = reader.GetAttribute("legend-position", Chart);
                    var supportedDock = plotKind == SpreadsheetChartKind.Area
                        ? IsAreaLineLegendDock(position, reader.GetAttribute("legend-expansion", Style))
                        : position is "end" or "bottom";
                    if (!supportedDock || reader.GetAttribute("style-name", Chart) is not { } style)
                    { return null; }
                    legend = style;
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Is(Chart, "plot-area"))
                {
                    (primaryCount, paintedWorksheetAreaLegend, stackPlotStyle) = await ReadCombinationShapeAsync(xml, plotKind, localArea).ConfigureAwait(false);
                    if (primaryCount == 0) { return null; }
                }
                else { await xml.SkipElementAsync().ConfigureAwait(false); }

                if (legend is not null && primaryCount != 0)
                {
                    var paint = plotKind != SpreadsheetChartKind.Area ? AutomaticLegendPaint.Solid
                        : localArea || primaryCount > 1 || paintedWorksheetAreaLegend
                            ? AutomaticLegendPaint.Solid | AutomaticLegendPaint.Transparent | AutomaticLegendPaint.SolidWithOpacity
                        : AutomaticLegendPaint.Transparent;
                    return new(legend, paint, stackPlotStyle);
                }
            }
            return null;
        }

        static async Task<(int PrimaryCount, bool PaintedWorksheetAreaLegend, string? StackPlotStyle)> ReadCombinationShapeAsync(
            XmlPart xml, SpreadsheetChartKind plotKind, bool localArea)
        {
            var reader = xml.Reader;
            if (reader.IsEmptyElement) { return default; }
            var depth = reader.Depth;
            var primaryCount = 0;
            var stackPlotStyle = localArea ? reader.GetAttribute("style-name", Chart) : null;
            var worksheetArea = plotKind == SpreadsheetChartKind.Area && !localArea;
            var valueAxisCount = 0;
            var lineCount = 0;
            while (await ReadChildAsync(xml, depth).ConfigureAwait(false))
            {
                if (xml.Is(Chart, "series"))
                {
                    var value = reader.GetAttribute("class", Chart);
                    var kind = value is null ? plotKind : Kind(reader, value);
                    var area = plotKind == SpreadsheetChartKind.Area;
                    if (kind == plotKind && lineCount == 0 && (!area || primaryCount < 3))
                    { primaryCount = area ? primaryCount + 1 : 1; }
                    else if (kind == SpreadsheetChartKind.Line && primaryCount != 0
                        && (lineCount == 0 || !localArea && primaryCount == 1))
                    { lineCount++; }
                    else { return default; }
                }
                else if (worksheetArea && xml.Is(Chart, "axis") && reader.GetAttribute("dimension", Chart) == "y")
                { valueAxisCount++; }
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            if (lineCount != 0) { return (primaryCount, valueAxisCount == 2 || valueAxisCount == 1 && lineCount is 1 or 2, null); }
            return primaryCount is 2 or 3 && stackPlotStyle is not null ? (primaryCount, false, stackPlotStyle) : default;
        }

        static async Task<bool> EnterChildAsync(XmlPart xml, string ns, string name)
        {
            if (xml.Reader.IsEmptyElement) { return false; }
            var depth = xml.Reader.Depth;
            while (await ReadChildAsync(xml, depth).ConfigureAwait(false))
            {
                if (xml.Is(ns, name)) { return true; }
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            return false;
        }

        static async Task<bool> ReadChildAsync(XmlPart xml, int depth)
        {
            var reader = xml.Reader;
            while (await xml.ReadAsync().ConfigureAwait(false) && reader.Depth > depth)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == depth + 1) { return true; }
            }
            return false;
        }
    }

    private sealed class LegendProbeDiagnostics : IConversionDiagnosticSink
    {
        public static readonly LegendProbeDiagnostics Instance = new();
        public void Report(ConversionDiagnostic diagnostic) { }
    }

    private static AutomaticLegendPaint ClassifyAutomaticLegendPaint(GraphicStyle graphic)
    {
        if (IsTransparentLegendPaint(graphic)) { return AutomaticLegendPaint.Transparent; }
        if (graphic is not { Fill: { Kind: "solid", Color: not null },
            Stroke: { Kind: null or "solid", Color: not null, Width: not null, Opacity: null } })
        { return AutomaticLegendPaint.None; }
        if (graphic.Fill.Opacity is not { } opacity) { return AutomaticLegendPaint.Solid; }
        return IsEditableLegendOpacity(opacity) ? AutomaticLegendPaint.SolidWithOpacity : AutomaticLegendPaint.None;
    }

    private static bool IsEditableLegendOpacity(string value)
    {
        // Calc rounds fractional legend fill opacity differently across formats.
        var text = value.AsSpan().Trim(" \t\r\n");
        if (!text.EndsWith("%")) { return false; }
        var percent = text[..^1];
        var point = percent.IndexOf('.');
        if (point >= 0)
        {
            if (!percent[(point + 1)..].TrimEnd('0').IsEmpty) { return false; }
            percent = percent[..point];
        }
        return int.TryParse(percent, NumberStyles.None, CultureInfo.InvariantCulture, out var whole) && whole is > 0 and < 100;
    }

    private static bool IsAreaLineLegendDock(string? position, string? expansion) =>
        position == "end" && expansion is null or "high" || position == "bottom" && expansion == "wide";

    private static bool IsTransparentLegendPaint(GraphicStyle graphic) =>
        graphic is { Fill: { Kind: "none", Opacity: null }, Stroke: { Kind: "none", Color: null, Width: null, Opacity: null } }
        && (graphic.Fill.Color is null || OdfLexical.TryRgbColor(graphic.Fill.Color, out _));

    private static int? ReadLegendFontSize(XmlPart xml)
    {
        if (!xml.Reader.IsEmptyElement
            || xml.FirstUnsupportedAttribute((Fo, "font-size"), (Style, "font-size-asian"), (Style, "font-size-complex")) is not null)
        { return null; }
        var reader = xml.Reader;
        var latin = Points(reader.GetAttribute("font-size", Fo));
        return latin is { } size && Points(reader.GetAttribute("font-size-asian", Style)) == size
            && Points(reader.GetAttribute("font-size-complex", Style)) == size ? size : null;

        static int? Points(string? value) =>
            value is not null && value.EndsWith("pt", StringComparison.Ordinal)
            && decimal.TryParse(value.AsSpan(0, value.Length - 2), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var points)
            && points is >= 1 and <= 4000 && points * 100 == decimal.Truncate(points * 100)
                ? (int)(points * 100) : null;
    }

    private async Task<SpreadsheetChartContent?> ReadChartAsync(XmlPart xml, string sheet, Dictionary<string, ChartStyle>? styles,
        SpreadsheetNumberFormats? numberFormats, bool embedded)
    {
        var reader = xml.Reader;
        var link = reader.GetAttribute("href", Xlink);
        var chartLocal = link == ".";
        var kind = Kind(reader, reader.GetAttribute("class", Chart));
        var stock = kind == SpreadsheetChartKind.Stock;
        var rootStyleName = chartLocal || stock ? reader.GetAttribute("style-name", Chart) : null;
        var chartSpace = rootStyleName is not null && styles is not null && styles.TryGetValue(rootStyleName, out var rootStyle)
            && rootStyle.IsOutlineOnly ? rootStyle : null;
        if (kind is null || link is not (null or ".." or ".")
            || stock && (link != ".." || rootStyleName is not null && chartSpace is null
                || xml.FirstUnsupportedAttribute((Chart, "class"), (Svg, "width"), (Svg, "height"), (Xlink, "href"),
                    (Xlink, "type"), (Chart, "style-name")) is not null)
            || chartLocal && (!embedded || kind is not (SpreadsheetChartKind.Bar or SpreadsheetChartKind.Area
                or SpreadsheetChartKind.Line or SpreadsheetChartKind.Pie or SpreadsheetChartKind.Doughnut
                or SpreadsheetChartKind.Scatter or SpreadsheetChartKind.Bubble or SpreadsheetChartKind.Radar or SpreadsheetChartKind.FilledRadar)
                || rootStyleName is not null && chartSpace is null
                || xml.FirstUnsupportedAttribute((Chart, "class"), (Svg, "width"), (Svg, "height"), (Xlink, "href"),
                    (Xlink, "type"), (Chart, "style-name")) is not null)
            || reader.GetAttribute("type", Xlink) is not (null or "simple"))
        {
            if (styles is not null)
            {
                foreach (var style in styles.Values)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (style.RowSeriesDiagnostic is { } diagnostic) { context.Unsupported(diagnostic); }
                    if (style.AutomaticLegend is { } unsupportedLegend) { context.Unsupported(unsupportedLegend.Diagnostic); }
                }
            }
            await OmitAsync(xml, "Only worksheet-linked bar, column, area, line, scatter, radar, pie, doughnut and bubble charts have a qualified mapping.").ConfigureAwait(false);
            return null;
        }
        if (chartLocal) { sheet = ""; } // The first endpoint must name the chart table, never the hosting worksheet.
        Admit(1024);
        if (chartSpace is not null) { chartSpace.UsedBy |= StyleUse.ChartSpace; }
        else { xml.CheckAttributes((Chart, "class"), (Svg, "width"), (Svg, "height"), (Xlink, "href"), (Xlink, "type")); }
        var chartWidth = reader.GetAttribute("width", Svg);
        var chartHeight = reader.GetAttribute("height", Svg);
        ChartTitle? title = null;
        string? legend = null;
        ChartFill legendFill = default;
        ChartStroke legendStroke = default;
        int? legendFontSize = null;
        string? legendExpansionDiagnostic = null;
        (ChartStyle Style, string Diagnostic)? legendPaint = null;
        ChartStyle? transparentAreaLineLegend = null;
        var plot = false;
        var titleSeen = false;
        var legendSeen = false;
        var styledLegend = false;
        ChartAxisSource? xAxis = null, yAxis = null, secondaryXAxis = null, secondaryYAxis = null;
        var valid = true;
        var scatter = kind == SpreadsheetChartKind.Scatter;
        var bubble = kind == SpreadsheetChartKind.Bubble;
        var numericX = scatter || bubble;
        var line = kind == SpreadsheetChartKind.Line;
        var connected = line || scatter;
        var lineRadar = kind == SpreadsheetChartKind.Radar;
        var filledRadar = kind == SpreadsheetChartKind.FilledRadar;
        var radar = lineRadar || filledRadar;
        var supportsMarkers = connected || lineRadar;
        var pie = kind == SpreadsheetChartKind.Pie;
        var doughnut = kind == SpreadsheetChartKind.Doughnut;
        var bars = kind == SpreadsheetChartKind.Bar;
        var area = kind == SpreadsheetChartKind.Area;
        var localBars = chartLocal && bars;
        var localArea = chartLocal && area;
        var localLine = chartLocal && line;
        var localScatter = chartLocal && scatter;
        var localBubble = chartLocal && bubble;
        var localRadar = chartLocal && radar;
        var supportsLocalOrientation = localBars || localArea || localLine || localScatter || localBubble || localRadar;
        var requireDottedLocalRanges = localArea || localLine || localScatter || localBubble || localRadar;
        ChartStyle? rowSeriesStyle = null;
        var supportsGrouping = bars || area || line;
        var circular = pie || doughnut;
        var clockwiseCircularSlices = false;
        var supportsSeriesFill = bars || area || circular || filledRadar || bubble;
        var worksheetLinked = link == "..";
        var worksheetLine = worksheetLinked && line;
        var worksheetDateColumn = worksheetLinked && bars;
        var worksheetAreaLine = false;
        var localAreaLine = false;
        var worksheetScatter = worksheetLinked && scatter;
        var requiresAutomaticLegendLayout = numericX || area || radar;
        var supportsLegendPaint = worksheetLinked && (line || bars || requiresAutomaticLegendLayout) || chartLocal && (bars || area || circular);
        var localTable = false;
        ChartLocalData? localData = null;
        List<ChartSeries> series = [];
        int? lineSeriesStart = null;
        int? secondarySeriesStart = null;
        ChartRange? sharedDomain = null, sharedBubbleY = null;
        int? holeSize = null;
        var firstSliceAngle = 0;
        var grouping = ChartGrouping.Standard;
        var plainLegendPlot = false;
        var qualifiedLocalBarPlot = false;
        var qualifiedLocalColumnLinePlot = false;
        var sparseClusteredLocalBarPlot = false;
        var qualifiedLocalAreaPlot = false;
        var qualifiedLocalLinePlot = false;
        var qualifiedLocalScatterPlot = false;
        var qualifiedLocalBubblePlot = false;
        var qualifiedLocalRadarPlot = false;
        ChartBlankMode? explicitLocalRadarBlankMode = null;
        ChartBlankMode? localScatterBlankMode = null;
        var stackedLocalAreaByRows = false;
        var horizontalBars = false;
        var includeHiddenCells = true;
        var blankMode = area ? ChartBlankMode.Zero : scatter ? ChartBlankMode.Span : ChartBlankMode.Gap;
        PlotLayout layout = default;
        ChartDataLabel plotLabel = default;
        MarkerStyle plotMarker = default;
        var hideScatterLines = false;
        var smooth = false;
        PlotRectangle? coordinateRegion = null;
        ChartManualLayout? manualLayout = null;
        var wallSeen = false;
        var admitWall = false;
        ChartStyle? wallStyle = null;
        string? localLineWallDiagnostic = null;
        ChartFill wallFill = default;
        ChartStockBody? stockGain = null, stockLoss = null;
        ChartStroke? stockWick = null;
        var qualifiedStockPlot = false;
        var dateCategory = false;
        var qualifiedDateIntervals = true;
        ChartDateIntervals? dateIntervals = null;
        var qualifiedDateLinePlot = false;
        var qualifiedDateColumnPlot = false;
        var qualifiedSecondaryColumnPlot = false;
        var worksheetSecondaryLine = false;
        var worksheetCubicLine = false;
        var automaticWorksheetScatter = false;
        var hasStockVolume = false;
        await ChildrenAsync(xml, async () =>
        {
            if (xml.Is(Chart, "plot-area"))
            {
                Once(ref plot);
                var style = BindStyle(StyleUse.Plot, "plot");
                var unknownLocalOrientation = supportsLocalOrientation && (style?.HasUnqualifiedSeriesSource
                    ?? (reader.GetAttribute("style-name", Chart) is not null));
                if (supportsLocalOrientation && style?.RowSeriesDiagnostic is not null) { rowSeriesStyle = style; }
                if (style is not null && supportsGrouping) { grouping = style.Grouping.GetValueOrDefault(); }
                var plotVertical = style?.Vertical == true;
                var groupedLine = line && grouping != ChartGrouping.Standard;
                var automaticLocalBarLayout = localBars && (plotVertical || grouping != ChartGrouping.Standard || rowSeriesStyle is not null);
                var nativeLocalBars = automaticLocalBarLayout && !unknownLocalOrientation && style?.HasThreeDimensionalProperty != true
                    && (grouping == ChartGrouping.Standard || style?.BlankMode == ChartBlankMode.Zero);
                requireDottedLocalRanges |= automaticLocalBarLayout;
                var horizontalLegendPlot = bars && plotVertical && (worksheetLinked || nativeLocalBars);
                var automaticLegendLayout = requiresAutomaticLegendLayout || groupedLine || horizontalLegendPlot;
                stackedLocalAreaByRows = localArea && rowSeriesStyle is not null && grouping != ChartGrouping.Standard
                    && style?.BlankMode == ChartBlankMode.Zero;
                var stackedLocalLine = localLine && groupedLine && style?.BlankMode == ChartBlankMode.Zero;
                plainLegendPlot = (grouping == ChartGrouping.Standard || horizontalLegendPlot || stackedLocalAreaByRows
                        || stackedLocalLine || nativeLocalBars || worksheetLinked && (area || groupedLine && style?.BlankMode == ChartBlankMode.Zero))
                    && (!plotVertical || horizontalLegendPlot)
                    && (!(bars || automaticLegendLayout) || style?.HasThreeDimensionalProperty != true);
                var localZeroRadar = localRadar && lineRadar && style?.BlankMode == ChartBlankMode.Zero;
                if (radar)
                {
                    plainLegendPlot &= style?.Grouping is null && (style?.BlankMode is (null or ChartBlankMode.Gap) || localZeroRadar);
                }
                if (line && !groupedLine || !plainLegendPlot && !HasDeferredStackedAreaLegendPaint())
                { CompleteLegendPaint(plainLegendPlot); }
                if (style is not null)
                {
                    if (doughnut) { holeSize = style.HoleSize; }
                    if (circular && style.AngleOffset is { } offset)
                    {
                        if (offset != Math.Truncate(offset))
                        { xml.Unsupported("A fractional chart angle-offset requires rounding to the nearest whole degree."); }
                        // ODF measures counterclockwise from the right. XLSX measures clockwise from the top.
                        var clockwise = (90 - offset) % 360;
                        if (clockwise < 0) { clockwise += 360; }
                        firstSliceAngle = (int)Math.Round(clockwise, MidpointRounding.AwayFromZero) % 360;
                    }
                    if (bars) { horizontalBars = plotVertical; }
                    plotLabel = BindDataLabel(style);
                    plotMarker = style.Marker;
                    if (scatter) { hideScatterLines = style.Lines == false; }
                    if (connected) { smooth = ResolveSmoothing(style.Curve); }
                    includeHiddenCells = style.IncludeHiddenCells ?? true;
                    layout = style.Layout;
                    if (line && grouping != ChartGrouping.Standard)
                    {
                        // Excel plots missing values as zero in both line stack modes.
                        if (style.BlankMode != ChartBlankMode.Zero)
                        { xml.Unsupported("A stacked line chart uses zero for empty cells in XLSX."); }
                        blankMode = ChartBlankMode.Zero;
                    }
                    else if (style.BlankMode is { } mode)
                    {
                        if (area && mode == ChartBlankMode.Span)
                        { xml.Unsupported("An area chart cannot span empty cells. Blank cells use zero."); }
                        else if (area && mode == ChartBlankMode.Gap && grouping != ChartGrouping.Standard)
                        { xml.Unsupported("A stacked area chart uses zero for empty cells in XLSX."); }
                        else if (connected || area || radar || mode == ChartBlankMode.Gap
                            || nativeLocalBars && grouping != ChartGrouping.Standard) { blankMode = mode; }
                        else { xml.Unsupported("This plot has no qualified mapping for the chart treat-empty-cells policy. Blank cells use gaps."); }
                    }
                }
                var qualifiedPlotAttributes = xml.CheckAttributes((Chart, "style-name"), (Svg, "x"), (Svg, "y"), (Svg, "width"), (Svg, "height"));
                admitWall = (localBars && (!automaticLocalBarLayout || nativeLocalBars)
                        || localLine && (grouping == ChartGrouping.Standard || stackedLocalLine) || localScatter || stock)
                    && style?.HasThreeDimensionalProperty != true;
                worksheetAreaLine = worksheetLinked && !chartLocal && area && qualifiedPlotAttributes && !plotVertical
                    && grouping is ChartGrouping.Standard or ChartGrouping.Stacked
                    && style is { BlankMode: ChartBlankMode.Zero, HasThreeDimensionalProperty: false, HasUnqualifiedSeriesSource: false }
                    && style.Curve == default;
                localAreaLine = localArea && qualifiedPlotAttributes && !plotVertical && !unknownLocalOrientation
                    && rowSeriesStyle is null && grouping is ChartGrouping.Standard or ChartGrouping.Stacked
                    && style is { BlankMode: ChartBlankMode.Zero, HasThreeDimensionalProperty: false, HasUnqualifiedSeriesSource: false }
                    && style.Curve == default;
                worksheetSecondaryLine = worksheetLine && qualifiedPlotAttributes && !plotVertical && !groupedLine
                    && style?.HasThreeDimensionalProperty != true;
                worksheetCubicLine = worksheetLine
                    && style?.Curve is { Interpolation: CurveInterpolation.CubicSpline, HasOrder: false };
                var outer = ReadPlotRectangle();
                await ChildrenAsync(xml, PlotChildAsync).ConfigureAwait(false);
                if (bars && !chartLocal && !automaticLegendLayout) { CompleteLegendPaint(plainLegendPlot); }
                if (lineSeriesStart.HasValue && style is not null) { smooth = ResolveSmoothing(style.Curve); }
                var rectangle = coordinateRegion ?? outer;
                var manualPosition = !(layout.AutomaticPosition ?? (rectangle.X is null && rectangle.Y is null));
                var manualSize = !(layout.AutomaticSize ?? (rectangle.Width is null && rectangle.Height is null));
                qualifiedStockPlot = stock && qualifiedPlotAttributes && !manualPosition && !manualSize
                    && style is { JapaneseCandlestick: true, HasThreeDimensionalProperty: false, HasUnqualifiedSeriesSource: false,
                        Vertical: null, Grouping: null }
                    && style.DataLabel == default && style.Graphic == default;
                worksheetSecondaryLine &= !manualPosition && !manualSize;
                worksheetAreaLine &= !manualPosition && !manualSize;
                localAreaLine &= !manualPosition && !manualSize;
                automaticWorksheetScatter = worksheetScatter && qualifiedPlotAttributes && !plotVertical && !manualPosition && !manualSize
                    && style?.HasThreeDimensionalProperty != true;
                var cubicCalendarLine = worksheetCubicLine && secondaryYAxis is null
                    && xAxis?.Style?.Scale is { Minimum: null, Maximum: null }
                    && (dateIntervals is { Major.Unit: ChartDateIntervalUnit.Years, Minor: null, BaseUnit: null }
                        or { Major.Unit: ChartDateIntervalUnit.Months, Minor: null, BaseUnit: ChartDateIntervalUnit.Months }
                        or { Major.Unit: ChartDateIntervalUnit.Days, Minor: null, BaseUnit: ChartDateIntervalUnit.Days });
                qualifiedDateLinePlot = worksheetSecondaryLine && secondaryXAxis is null
                    && (secondaryYAxis is null || SupportsDualDateIntervals(dateIntervals))
                    && (!smooth || cubicCalendarLine) && blankMode == ChartBlankMode.Gap;
                var automaticClusteredColumns = worksheetDateColumn && qualifiedPlotAttributes && !plotVertical
                    && grouping == ChartGrouping.Standard && !manualPosition && !manualSize
                    && style?.HasThreeDimensionalProperty != true && style?.BlankMode is (null or ChartBlankMode.Gap);
                var dualScaleDateCombination = lineSeriesStart == 1 && secondarySeriesStart == 1 && series.Count == 2
                    && SupportsDualDateIntervals(dateIntervals);
                qualifiedDateColumnPlot = automaticClusteredColumns && !smooth && secondaryXAxis is null
                    && (secondaryYAxis is null || dualScaleDateCombination);
                qualifiedSecondaryColumnPlot = automaticClusteredColumns && style?.HasBarAxisGrouping != true
                    && secondaryXAxis is null && HasDefaultColumnSpacing(yAxis?.Style) && HasDefaultColumnSpacing(secondaryYAxis?.Style);
                if (automaticLegendLayout && worksheetLinked)
                {
                    var markerOnlyRadar = lineRadar && series.Count != 0 && series[0].Stroke.Visible == false;
                    plainLegendPlot = plainLegendPlot && !manualPosition && !manualSize
                        && (!radar || series.TrueForAll(item => item.Points is null
                            && (!lineRadar || (item.Stroke.Visible == false) == markerOnlyRadar
                                && (item.Marker.Symbol is not null) == markerOnlyRadar)));
                    if (!HasDeferredWorksheetAreaLegendPaint()) { CompleteLegendPaint(plainLegendPlot); }
                }
                qualifiedLocalBarPlot = localBars && (!automaticLocalBarLayout || nativeLocalBars && !manualPosition && !manualSize);
                qualifiedLocalColumnLinePlot = qualifiedLocalBarPlot && !unknownLocalOrientation && rowSeriesStyle is null
                    && !plotVertical && grouping == ChartGrouping.Standard && style?.HasThreeDimensionalProperty != true
                    && !manualPosition && !manualSize;
                if (localBars && lineSeriesStart.HasValue) { plainLegendPlot &= qualifiedPlotAttributes; }
                sparseClusteredLocalBarPlot = qualifiedLocalBarPlot && grouping == ChartGrouping.Standard && rowSeriesStyle is null
                    && !unknownLocalOrientation && style is { BlankMode: ChartBlankMode.Gap, HasThreeDimensionalProperty: false }
                    && !manualPosition && !manualSize;
                qualifiedLocalAreaPlot = localArea && !unknownLocalOrientation
                    && (plainLegendPlot || localAreaLine && lineSeriesStart.HasValue)
                    && !manualPosition && !manualSize && blankMode == ChartBlankMode.Zero;
                qualifiedLocalLinePlot = localLine && !unknownLocalOrientation
                    && !plotVertical && style?.HasThreeDimensionalProperty != true
                    && !manualPosition && !manualSize && (!groupedLine || stackedLocalLine);
                qualifiedLocalScatterPlot = localScatter && !unknownLocalOrientation
                    && style?.HasThreeDimensionalProperty != true && !manualPosition && !manualSize && !smooth;
                qualifiedLocalBubblePlot = localBubble && !unknownLocalOrientation && rowSeriesStyle is null
                    && style?.HasThreeDimensionalProperty != true && !plotVertical && !manualPosition && !manualSize
                    && style?.BlankMode is (null or ChartBlankMode.Gap);
                qualifiedLocalRadarPlot = localRadar && !unknownLocalOrientation && rowSeriesStyle is null
                    && plainLegendPlot && style?.HasThreeDimensionalProperty != true && !manualPosition && !manualSize
                    && (!localZeroRadar || HasConnectedMarkedRadarSeries() && HasQualifiedLocalRadarZeroScale());
                explicitLocalRadarBlankMode = qualifiedLocalRadarPlot && lineRadar ? style?.BlankMode : null;
                localScatterBlankMode = style?.BlankMode;
                manualLayout = ManualLayout(rectangle, coordinateRegion.HasValue, manualPosition, manualSize);
            }
            else if (xml.Is(Chart, "title"))
            {
                Once(ref titleSeen);
                title = await ReadTitleAsync(xml, sheet).ConfigureAwait(false);
            }
            else if (xml.Is(Chart, "legend"))
            {
                Once(ref legendSeen);
                var location = reader.GetAttribute("legend-position", Chart);
                var name = reader.GetAttribute("style-name", Chart);
                styledLegend = name is not null;
                if (area && (worksheetLinked || chartLocal)
                    && IsAreaLineLegendDock(location, reader.GetAttribute("legend-expansion", Style))
                    && name is not null && styles is not null && styles.TryGetValue(name, out var transparent)
                    && transparent.AutomaticLegend is { Transparent: true }
                    && AutomaticLegendDock())
                {
                    transparentAreaLineLegend = transparent;
                }
                else if (supportsLegendPaint && location is "bottom" or "end"
                    && name is not null && styles is not null
                    && styles.TryGetValue(name, out var candidate)
                    && (candidate.IsLegendPaintOnly && (line || PairedLegendPaint(candidate))
                        && xml.FirstUnsupportedAttribute((Chart, "legend-position"), (Chart, "style-name")) is null
                        || candidate.AutomaticLegend is { Transparent: false }
                        && (localBars || area && IsAreaLineLegendDock(location, reader.GetAttribute("legend-expansion", Style)))
                        && AutomaticLegendLayout(candidate))
                    && xml.FirstUnsupportedAttribute((Chart, "legend-position")) is { } diagnostic)
                {
                    // The ODF legend precedes the plot and its chart-local data.
                    legendPaint = (candidate, diagnostic);
                    if (candidate.AutomaticLegend is not null
                        && reader.GetAttribute("legend-expansion", Style) is { } expansion && expansion != (location == "end" ? "high" : "wide"))
                    {
                        reader.MoveToAttribute("legend-expansion", Style);
                        legendExpansionDiagnostic = xml.DescribeUnsupported("A chart legend expansion that differs from its dock is omitted. The automatic dock is retained.");
                        reader.MoveToElement();
                    }
                }
                else { xml.CheckAttributes((Chart, "legend-position")); }
                legend = location switch { "start" => "l", "end" => "r", "top" => "t", "bottom" => "b", _ => null };
                if (legend is null) { xml.Unsupported("This legend position is omitted."); }
                await ChildrenAsync(xml, () =>
                {
                    transparentAreaLineLegend = null;
                    CompleteLegendPaint(false);
                    return OmitAsync(xml, "Legend child content is unsupported.");
                }).ConfigureAwait(false);
                if (plot && !chartLocal && !HasDeferredWorksheetAreaLegendPaint()) { CompleteLegendPaint(plainLegendPlot); }
            }
            else
            {
                if (xml.Is(Table, "table"))
                {
                    if (chartLocal)
                    {
                        Once(ref localTable);
                        localData = await ReadLocalDataAsync(xml).ConfigureAwait(false);
                        return;
                    }
                    localTable = true;
                }
                await OmitAsync(xml, "This chart content has no native mapping.").ConfigureAwait(false);
            }
        }).ConfigureAwait(false);

        var categories = xAxis?.Categories;
        if (localData is not null) { localData.SeriesByRows = rowSeriesStyle is not null; }
        string? localLineAxisDisplayLoss = null;
        var localAreaLineAutomaticMinorFifths = localAreaLine && grouping == ChartGrouping.Stacked && lineSeriesStart is not null
            && yAxis?.Gridlines.Minor is { Visible: not false } && HasAutomaticAreaLineMinorFifths(yAxis.Style)
            && HasZeroAreaLineCrossing(xAxis?.Style) && HasZeroAreaLineCrossing(yAxis.Style);
        var positiveFloorLocalAreaLine = localAreaLine && grouping == ChartGrouping.Stacked
            && yAxis?.Style is
            {
                Scale: { Logarithmic: false, Minimum: > 0, Maximum: not null } positiveScale,
                Ticks: { MajorInterval: null or > 0 } positiveTicks,
                Visible: not false, ShowLabels: not false, Reversed: not true
            }
            && (HasZeroAreaLineCrossing(xAxis?.Style)
                || xAxis?.Style?.Crossing is { Kind: ChartCrossingKind.Value } valueCrossing
                    && valueCrossing.Value > positiveScale.Minimum && valueCrossing.Value < positiveScale.Maximum)
            && (HasZeroAreaLineCrossing(yAxis?.Style)
                || yAxis?.Style?.Crossing is { Kind: ChartCrossingKind.Value, Value: > 1 } categoryCrossing
                    && categoryCrossing.Value < categories?.Count && categoryCrossing.Value == Math.Truncate(categoryCrossing.Value))
            && (localAreaLineAutomaticMinorFifths || positiveTicks.MinorDivisor is null
                || positiveTicks is { MajorInterval: > 0, MinorDivisor: > 1 }
                && positiveTicks.MajorInterval / positiveTicks.MinorDivisor > 0
                && HasZeroAreaLineCrossing(xAxis?.Style) && HasZeroAreaLineCrossing(yAxis?.Style));
        var stackedLocalAreaByColumns = localAreaLine && grouping == ChartGrouping.Stacked && lineSeriesStart is null
            && series.Count is 2 or 3 && HasQualifiedLocalAreaLegend() && secondaryYAxis is null && HasAreaLineBindings()
            && (SupportsAutomaticZeroCrossingAreaLineScale(yAxis?.Style)
                || yAxis?.Style is { ShowLabels: true } fixedStackAxis && HasZeroAreaLineCrossing(fixedStackAxis)
                    && (HasNonnegativeAreaLineValueScale(fixedStackAxis)
                        || positiveFloorLocalAreaLine && fixedStackAxis.Ticks.MinorDivisor is not null
                            && fixedStackAxis.Scale.Minimum < fixedStackAxis.Scale.Maximum))
            && HasZeroAreaLineCrossing(xAxis?.Style) && HasGeneralLocalAxis(yAxis) && xAxis?.Style?.Reversed != true;
        var qualifiedLocalTable = chartLocal && HasQualifiedLocalTable();
        if (localLineWallDiagnostic is not null)
        {
            if (qualifiedLocalTable && wallStyle is { } localWall) { BindWallPaint(localWall); }
            else { context.Unsupported(localLineWallDiagnostic); }
        }
        // Keep the existing legend diagnostic first when the stacked chart is omitted.
        if (stackedLocalAreaByRows && !qualifiedLocalTable) { CompleteLegendPaint(false); }
        if (!qualifiedLocalTable && rowSeriesStyle?.RowSeriesDiagnostic is { } orientationDiagnostic)
        {
            context.Unsupported(orientationDiagnostic);
        }
        if (chartLocal && legendPaint is not null)
        {
            CompleteLegendPaint((plainLegendPlot || HasDeferredStackedAreaLegendPaint()) && manualLayout is null && qualifiedLocalTable,
                standaloneStack: stackedLocalAreaByColumns);
        }
        var automaticAreaLineMinorFifths = worksheetAreaLine
            && HasIndependentAreaLineAutomaticMinorFifths(yAxis?.Style, secondaryYAxis?.Style);
        var independentAreaLineFixedMinor = worksheetAreaLine
            && (automaticAreaLineMinorFifths || HasIndependentAreaLineFixedMinor(yAxis?.Style, secondaryYAxis?.Style));
        var independentAreaLinePositiveFloor = worksheetAreaLine && HasIndependentAreaLinePositiveFloor(yAxis?.Style, secondaryYAxis?.Style);
        var independentAreaLineSigned = worksheetAreaLine && HasIndependentAreaLineSignedScales(yAxis?.Style, secondaryYAxis?.Style);
        var sharedAreaLine = worksheetAreaLine && grouping == ChartGrouping.Standard && lineSeriesStart == 1
            && secondaryYAxis is null
            && yAxis?.Style is { ShowLabels: true } && HasZeroAreaLineCrossing(yAxis.Style)
            && xAxis?.Style?.Visible != false && xAxis?.Style?.Reversed != true && HasZeroAreaLineCrossing(xAxis?.Style);
        var sharedAreaLineAutomaticMinorFifths = sharedAreaLine && series.Count == 2
            && yAxis?.Gridlines.Minor is { Visible: not false } && HasAutomaticAreaLineMinorFifths(yAxis.Style);
        var sharedAreaLineFixedMinor = sharedAreaLine && yAxis?.Style is
            { Ticks: { MajorInterval: > 0, MinorDivisor: > 1, Minor: ChartTickMark.Outside } ticks } minorAxis
            && yAxis.Gridlines.Minor is not null
            && (series.Count == 2 && minorAxis.Scale.Minimum > 0 && SupportsAreaLineMinorScale(minorAxis)
                || series.Count == 3 && HasSignedAreaLineFixedMajorScale(minorAxis)
                    && yAxis.Gridlines.Minor is { Visible: not false } && ticks.MajorInterval / ticks.MinorDivisor > 0);
        var sharedAreaLineSigned = sharedAreaLine && series.Count is 2 or 3
            && (HasSignedAreaLineValueScale(yAxis?.Style) || sharedAreaLineFixedMinor && yAxis?.Style?.Scale.Minimum < 0);
        var sharedFixedAreaLine = sharedAreaLineSigned || sharedAreaLineFixedMinor || sharedAreaLineAutomaticMinorFifths
            || sharedAreaLine && series.Count == 2 && HasNonnegativeAreaLineValueScale(yAxis?.Style);
        var qualifiedWorksheetAreaLine = worksheetAreaLine && lineSeriesStart is { } firstWorksheetLine
            && SupportsAreaLineSeriesLayout(firstWorksheetLine) && HasAreaLineBindings()
            && (!automaticAreaLineMinorFifths || secondaryYAxis?.Gridlines.Minor is null)
            && (!(independentAreaLineFixedMinor || independentAreaLinePositiveFloor) || HasZeroAreaLineCrossing(xAxis?.Style));
        var qualifiedIndependentAreaLineLegend = qualifiedWorksheetAreaLine && grouping == ChartGrouping.Standard && secondarySeriesStart == 1
            && (independentAreaLineFixedMinor || independentAreaLinePositiveFloor || independentAreaLineSigned
                || (HasFixedAreaLineValueScale(yAxis?.Style) || SupportsAutomaticAreaLineValueScale(yAxis?.Style))
                    && (HasFixedAreaLineValueScale(secondaryYAxis?.Style) || SupportsAutomaticAreaLineValueScale(secondaryYAxis?.Style)))
            && HasZeroAreaLineCrossing(xAxis?.Style) && HasZeroAreaLineCrossing(yAxis?.Style)
            && yAxis?.Style?.ShowLabels != false && secondaryYAxis?.Style is { ShowLabels: not false, Crossing.Kind: ChartCrossingKind.Maximum };
        var retainPaintedWorksheetAreaLineLegend = qualifiedWorksheetAreaLine && HasDeferredWorksheetAreaLegendPaint()
            && (grouping == ChartGrouping.Stacked || qualifiedIndependentAreaLineLegend || sharedFixedAreaLine
                || secondaryYAxis is null && series.Count == 2 && SupportsAutomaticZeroCrossingAreaLineScale(yAxis?.Style));
        CompleteLegendPaint(retainPaintedWorksheetAreaLineLegend);
        var dualColumns = bars && secondarySeriesStart is not null && lineSeriesStart is null;
        var dateCategoryFormat = BindDateCategoryFormat();
        if ((worksheetLine || worksheetDateColumn) && dateCategory && dateCategoryFormat is null && valid && !dualColumns)
        {
            context.Unsupported(worksheetLine
                ? secondarySeriesStart is not null
                    ? "A dual-scale line date axis requires a shared source-linked calendar range, automatic spacing or whole-day, whole-month or whole-year intervals in one unit, straight series without trendlines, and an implicit hidden category mirror. The chart is omitted."
                    : "A line date axis requires an automatic unstacked plot, straight series without trendlines, automatic spacing or intervals in whole days, months or years, and equal worksheet ranges with a linked date format. Text categories are used."
                : "A column date axis requires an automatic clustered column plot, automatic spacing or intervals in whole days, months or years, and equal worksheet ranges with a linked date format. Text categories are used.");
        }
        var retainTransparentAreaLineLegend = transparentAreaLineLegend is not null
            && (chartLocal ? (localArea && lineSeriesStart.HasValue || stackedLocalAreaByColumns) && qualifiedLocalTable
                : qualifiedIndependentAreaLineLegend || sharedFixedAreaLine && qualifiedWorksheetAreaLine
                    || worksheetAreaLine && secondaryYAxis is null
                    && (grouping == ChartGrouping.Standard
                        ? lineSeriesStart == 1 && SupportsAutomaticAreaLineValueScale(yAxis?.Style)
                        : grouping == ChartGrouping.Stacked && qualifiedWorksheetAreaLine));
        if (retainTransparentAreaLineLegend && transparentAreaLineLegend is { AutomaticLegend: { } automaticLegend } transparentLegend)
        {
            transparentLegend.UsedBy |= StyleUse.Legend;
            legendFill = new(null, null, false);
            legendFontSize = automaticLegend.FontSize;
        }
        CheckStyleUses();

        if (chartLocal)
        {
            if (!qualifiedLocalTable)
            {
                context.Unsupported(circular
                    ? "A chart-local pie or doughnut requires one clockwise series with complete typed local categories, label and values. The chart is omitted."
                    : localArea
                        ? LocalAreaDiagnostic()
                        : localLine
                            ? "A chart-local line chart requires automatic layout, qualified opaque strokes, markers and value-axis format, and typed local categories, series labels and values. The chart is omitted."
                            : localScatter
                                ? "A chart-local scatter chart requires automatic layout and independent typed local X and Y pairs. The chart is omitted."
                                : localBubble
                                    ? "A chart-local bubble chart requires automatic layout and independent typed X, Y and size ranges with a number in each role. The chart is omitted."
                                    : localRadar
                                        ? "A chart-local radar chart requires automatic layout, a qualified consistent set of series, and complete typed local categories, labels and values. The chart is omitted."
                                        : "A chart-local table requires a qualified bar or column layout and typed local categories, series labels and values. The chart is omitted.");
                return null;
            }
            if (localLine && series.Exists(item => item.Marker.Symbol is not null))
            { context.Unsupported("Chart-local line markers retain their authored paint. The marker paint can stay fixed when the series line color changes."); }
            if (localScatter && series.Exists(item => item.Marker.Symbol is not null))
            { context.Unsupported("Chart-local scatter markers retain their authored paint. The marker paint can stay fixed when the series color changes."); }
            if ((localLine || localScatter) && series.Exists(item => item.Points is not null))
            { context.Unsupported("Chart-local point markers keep editable glyphs and sizes. Inherited marker paint may lag series color edits or stay fixed."); }
            if (localLineAxisDisplayLoss is not null) { context.Unsupported(localLineAxisDisplayLoss); }
            if (localRadar)
            { context.Unsupported("Calc can reverse the category order when it saves and reopens this chart-local radar chart in XLSX. The editable chart is retained."); }
        }
        else if (localTable && !worksheetLinked)
        {
            context.Unsupported("The chart's local data table has no worksheet binding. The chart is omitted.");
            return null;
        }
        if (stock && dateCategory && !hasStockVolume && valid)
        { context.Unsupported("A stock date axis requires a fixed-price volume and stock plot. Text categories are used."); }
        if (stock && (!qualifiedStockPlot || legendSeen || stockGain is null || stockLoss is null || stockWick is null
            || secondaryXAxis is not null || xAxis is null || yAxis is null
            || (hasStockVolume ? secondarySeriesStart != 1 || series.Count != 5 : secondaryYAxis is not null || series.Count != 4)
            || hasStockVolume && dateCategory && dateCategoryFormat is null
            || categories is not { IsRectangle: false } stockCategories
            || series.Exists(item => item.Label is null || item.Values.Count != stockCategories.Count)))
        {
            context.Unsupported(hasStockVolume
                ? "A volume and stock chart requires one primary volume series, four equally sized secondary price ranges, qualified category and stock formatting, and no legend. The chart is omitted."
                : "A stock chart requires an automatic worksheet-linked open-high-low-close plot with four equally sized role ranges, qualified stock paint and no legend. The chart is omitted.");
            return null;
        }
        if (!plot || series.Count == 0 || !valid || !bubble && xAxis?.CategoriesSeen == true && categories is null)
        {
            context.Unsupported(bubble ? "A bubble chart requires a plot and equally sized worksheet ranges for X, Y and size. The chart is omitted."
                : "A chart requires a plot and valid worksheet bindings. The chart is omitted.");
            return null;
        }
        if (area && !chartLocal && lineSeriesStart.HasValue
            && (!qualifiedWorksheetAreaLine || legendSeen && !retainTransparentAreaLineLegend && !retainPaintedWorksheetAreaLineLegend))
        {
            context.Unsupported(grouping == ChartGrouping.Stacked
                ? "A stacked area and line chart requires automatic layout, two or three stacked areas followed by one straight line, shared worksheet text categories and an automatic shared value axis, zero display for blanks, and no series annotations. Automatic right or wide bottom legends need uniform font size and either no fill or outline or a solid fill and opaque solid outline. The chart is omitted."
                : "An area and line chart requires automatic layout, one overlapping area followed by straight lines, equally sized worksheet ranges with shared text categories, zero display for blanks, and no series annotations. Multiple lines require one shared automatic value axis. For one line, independent value axes can be automatic or have fixed bounds. Fixed axes require explicit major spacing unless both have positive lower bounds and no minor divisors. Positive lower bounds and paired scales spanning zero require explicitly enabled value-axis labels and the standard crossings. Paired scales spanning zero also require an explicit category label setting. A visible forward category axis can hide its labels. With one line, a shared value scale can have a nonnegative lower bound below a fixed upper bound, visible value labels, zero crossings, and automatic or positive major spacing. A minor divisor needs a positive floor, explicit major spacing, outward minor marks and a minor grid. A qualified shared scale supports a plain automatic right or wide bottom legend. With one line, these docks can also retain solid fill and an opaque solid outline. Qualified independent axes also support solid fill with an opaque solid outline in these docks. The chart is omitted.");
            return null;
        }
        if (bubble && xAxis?.CategoriesSeen == true)
        {
            // Calc can repeat the first numeric domain as the category range of a bubble chart.
            if (!localBubble && (categories is not { } categoryRange || series[0].XCoordinates is not { } firstX
                || !categoryRange.RefersToSameCells(firstX)))
            { context.Unsupported("A bubble chart's separate category labels are omitted. The chart uses its numeric X ranges."); }
            categories = null;
        }
        if (categories is { IsRectangle: true } hierarchy)
        {
            if (lineSeriesStart.HasValue && grouping != ChartGrouping.Standard)
            {
                context.Unsupported("Hierarchical categories in a column and line chart require clustered columns. The chart is omitted.");
                return null;
            }
            // The value vectors determine which dimension supplies the points, including a square range.
            var firstValues = series[0].Values;
            var columnSource = firstValues.First.Column == firstValues.Last.Column;
            var points = columnSource ? hierarchy.Last.Row - hierarchy.First.Row + 1
                : hierarchy.Last.Column - hierarchy.First.Column + 1;
            if (series.Any(value => value.Values.Count != points
                || (value.Values.First.Column == value.Values.Last.Column) != columnSource))
            {
                context.Unsupported("Hierarchical categories require a bar or column plot with equally sized worksheet series in one direction. The chart is omitted.");
                return null;
            }
        }
        else if ((bars || radar) && (categories is not { } data || series.Any(value => value.Values.Count != data.Count)))
        {
            context.Unsupported(radar
                ? "A radar chart requires one category range and equally sized worksheet series. The chart is omitted."
                : "A bar or column chart requires one category range and equally sized worksheet series. The chart is omitted.");
            return null;
        }
        if (dualColumns && (!qualifiedSecondaryColumnPlot || dateCategory && dateCategoryFormat is null || categories is not { IsRectangle: false }
            || secondarySeriesStart != 1 || series.Count != 2))
        {
            context.Unsupported(dateCategory
                ? "A dual-scale column date axis requires an automatic clustered plot with one series per axis, default spacing, overlapping axis groups, a shared worksheet calendar range with a linked or fixed date format, automatic spacing or whole intervals in one unit, and an implicit hidden category mirror. The chart is omitted."
                : "A secondary column axis requires an automatic clustered worksheet plot with one series per axis, shared text categories, default spacing and overlapping axis groups. The chart is omitted.");
            return null;
        }
        if (line && secondarySeriesStart is not null
            && (!worksheetSecondaryLine || categories is not { IsRectangle: false } sharedCategories
                || series.Exists(item => item.Values.Count != sharedCategories.Count)))
        {
            context.Unsupported("A secondary line axis requires an automatic unstacked worksheet plot with one shared category range and equally sized series. The chart is omitted.");
            return null;
        }
        if (line && secondarySeriesStart is not null && dateCategory && dateCategoryFormat is null) { return null; }
        if (worksheetScatter && secondaryYAxis is not null
            && (!automaticWorksheetScatter || smooth || secondarySeriesStart != 1 || series.Count != 2
                || xAxis is null || xAxis.Reversed
                || !SupportsDualScatterXScale(xAxis.Style)
                || series[0].XCoordinates is not { } primaryDomain || primaryDomain.Count != series[0].Values.Count
                || series[1].XCoordinates is not { } alternateDomain || alternateDomain.Count != series[1].Values.Count))
        {
            context.Unsupported("A secondary scatter value axis requires automatic layout, one primary series followed by one secondary series, and one X value per Y value in each series. The visible X scale must be forward with automatic minor spacing. A logarithmic X scale requires two fixed bounds and automatic major spacing. The chart is omitted.");
            return null;
        }
        if (secondarySeriesStart is null && (secondaryYAxis is not null || secondaryXAxis is not null))
        {
            context.Unsupported(worksheetSecondaryLine
                ? "A secondary line axis requires an attached secondary series. The chart is omitted."
                : "A secondary chart axis requires an attached line series in a column and line chart. The chart is omitted.");
            return null;
        }
        if (secondaryXAxis is { } secondaryCategory &&
            (secondaryCategory.Style?.Visible != false || secondaryCategory.Title is not null || secondaryCategory.Gridlines != default
                || secondaryCategory.CategoriesSeen && secondaryCategory.Categories != categories
                || secondaryCategory.Style.Reversed is { } reversed && reversed != (xAxis?.Style?.Reversed == true)))
        {
            context.Unsupported("A secondary category axis must be hidden and share the primary categories and direction. The chart is omitted.");
            return null;
        }
        if (pie && series.Count != 1)
        {
            context.Unsupported("A pie chart requires one worksheet series. The chart is omitted.");
            return null;
        }
        if (doughnut && holeSize is null)
        {
            // The unstyled source renderer reserves one ring's width for the hole radius.
            var bands = series.Count + 1;
            if (bands > 10) { context.Unsupported("The default doughnut hole is below the native minimum. A 10% hole is used."); }
            holeSize = Math.Max(10, (100 + bands / 2) / bands);
        }
        var xFormat = numericX ? AxisFormat(xAxis?.Style, null) : dateCategoryFormat;
        var yFormat = circular ? null : AxisFormat(yAxis?.Style, grouping == ChartGrouping.PercentStacked ? "0%" : null);
        var primaryX = BuildAxis(xAxis, numericX || dateCategoryFormat is not null, xFormat, false, false) with
        {
            IsDate = dateCategoryFormat is not null,
            NumberFormatSourceLinked = dateCategoryFormat is not null && xAxis?.Style?.LinkNumberFormat == true,
            DateIntervals = dateCategoryFormat is not null ? dateIntervals : null
        };
        var primaryY = BuildAxis(yAxis, true, yFormat, false,
            sharedAreaLineAutomaticMinorFifths || localAreaLineAutomaticMinorFifths);
        if (independentAreaLineFixedMinor || sharedAreaLineFixedMinor
            || positiveFloorLocalAreaLine && !localAreaLineAutomaticMinorFifths && yAxis?.Style?.Ticks.MinorDivisor is not null)
        {
            context.Unsupported("A chart minor interval divisor is replaced by the equivalent fixed minor spacing. Changing the major spacing in the target can change the original minor-to-major ratio.");
        }
        if (positiveFloorLocalAreaLine || independentAreaLineSigned || sharedAreaLineSigned
            || (sharedFixedAreaLine || independentAreaLinePositiveFloor || independentAreaLineFixedMinor) && yAxis?.Style?.Scale.Minimum > 0)
        {
            // Calc expresses its zero-crossing mode as ODF axis-position="0", including outside the visible range.
            primaryX = primaryX with { Crossing = NormalizeZeroCrossing(primaryX.Crossing) };
            primaryY = primaryY with { Crossing = NormalizeZeroCrossing(primaryY.Crossing) };
        }
        SecondaryChartAxis? alternate = null;
        if (secondarySeriesStart is { } first && secondaryYAxis is { } secondaryValue)
        {
            alternate = new(BuildAxis(secondaryValue, true, AxisFormat(secondaryValue.Style, null), true, automaticAreaLineMinorFifths), first);
        }
        return new(kind.Value, categories, series, title, legend, primaryX, primaryY, holeSize, firstSliceAngle,
            grouping, new(horizontalBars, yAxis?.Style?.GapWidth, yAxis?.Style?.Overlap), includeHiddenCells, blankMode, retainedBytes)
        {
            ManualLayout = manualLayout, Smooth = smooth, LineSeriesStart = lineSeriesStart, SecondaryAxis = alternate, LocalData = localData,
            WhiteChartSpaceWithoutOutline = chartSpace is not null,
            PlotWallFill = wallFill, LegendFill = legendFill, LegendStroke = legendStroke, LegendFontSize = legendFontSize,
            StockPaint = stock && stockWick is { } wick && stockGain is { } gain && stockLoss is { } loss
                ? new(wick, gain, loss) : null
        };

        bool SupportsAreaLineSeriesLayout(int firstLine)
        {
            if (grouping == ChartGrouping.Stacked)
            {
                return HasStackedAreaLineSeries(firstLine) && secondaryYAxis is null
                    && SupportsAutomaticZeroCrossingAreaLineScale(yAxis?.Style);
            }
            if (firstLine != 1) { return false; }
            if (series.Count > 2)
            {
                return secondaryYAxis is null && (sharedAreaLineSigned || SupportsAutomaticZeroCrossingAreaLineScale(yAxis?.Style));
            }
            return series.Count == 2 && (secondaryYAxis is null
                ? sharedFixedAreaLine || yAxis?.Style?.Scale is not ({ Logarithmic: true } or { Minimum: not null } or { Maximum: not null })
                : secondarySeriesStart == 1);
        }

        bool HasAreaLineBindings() => xAxis is not null && yAxis is not null && secondaryXAxis is null
            && categories is { IsRectangle: false } areaLineCategories
            && series.TrueForAll(item => item.Label is not null && item.Values.Count == areaLineCategories.Count
                && item.Points is null && !item.DataLabel.HasCaptionSettings && item.Marker.Symbol is null
                && item.Trendlines is null && item.XErrorBar is null && item.YErrorBar is null);

        bool HasStackedAreaLineSeries(int firstLine) => firstLine is 2 or 3 && series.Count == firstLine + 1;

        bool HasDeferredWorksheetAreaLegendPaint() => worksheetLinked && area
            && legendPaint is { Style.AutomaticLegend: { Transparent: false } };

        bool HasDeferredStackedAreaLegendPaint() => localArea && grouping == ChartGrouping.Stacked
            && legendPaint is { Style.AutomaticLegend: { Transparent: false } };

        bool HasQualifiedLocalAreaLegend() =>
            !legendSeen || transparentAreaLineLegend is not null || legendPaint is { Style.AutomaticLegend: { Transparent: false } };

        bool HasQualifiedLocalAreaLine(int firstLine) => localAreaLine
            && (grouping == ChartGrouping.Stacked ? HasStackedAreaLineSeries(firstLine) : firstLine == 1 && series.Count == 2)
            && HasQualifiedLocalAreaLegend()
            && secondaryYAxis is null && HasAreaLineBindings()
            && (positiveFloorLocalAreaLine || SupportsAutomaticZeroCrossingAreaLineScale(yAxis?.Style)
                || grouping == ChartGrouping.Stacked && HasFixedZeroCrossingAreaLineValueScale(yAxis?.Style))
            && HasGeneralLocalAxis(yAxis)
            && xAxis?.Style?.Reversed != true;

        static bool SupportsAutomaticZeroCrossingAreaLineScale(ChartStyle? style) => SupportsAutomaticAreaLineValueScale(style)
            && HasZeroAreaLineCrossing(style);

        static ChartAxisCrossing NormalizeZeroCrossing(ChartAxisCrossing crossing) => crossing is
            { Kind: ChartCrossingKind.Value, Value: 0 } ? default : crossing;

        static bool HasZeroAreaLineCrossing(ChartStyle? style) => style?.Crossing is null
            or { Kind: ChartCrossingKind.Automatic } or { Kind: ChartCrossingKind.Value, Value: 0 };

        static bool SupportsAutomaticAreaLineValueScale(ChartStyle? style) => style is null or
        {
            Visible: not false, ShowLabels: not false, Reversed: not true,
            Scale: { Logarithmic: false, Minimum: null, Maximum: null },
            Ticks: { MajorInterval: null, MinorDivisor: null }
        };

        static bool HasFixedZeroCrossingAreaLineValueScale(ChartStyle? style) =>
            HasZeroBasedAreaLineValueScale(style) && style?.ShowLabels != false && HasZeroAreaLineCrossing(style);

        static bool HasFixedAreaLineValueScale(ChartStyle? style) => style?.Ticks.MajorInterval is > 0
            && HasZeroBasedAreaLineValueScale(style);

        static bool HasZeroBasedAreaLineValueScale(ChartStyle? style) =>
            HasNonnegativeAreaLineValueScale(style) && style?.Scale.Minimum == 0;

        static bool HasNonnegativeAreaLineValueScale(ChartStyle? style) => style is
        {
            Scale: { Logarithmic: false, Minimum: >= 0, Maximum: > 0 } scale,
            Ticks: { MajorInterval: null or > 0, MinorDivisor: null },
            Visible: not false, Reversed: not true
        } && scale.Minimum < scale.Maximum;

        static bool HasIndependentAreaLinePositiveFloor(ChartStyle? primary, ChartStyle? secondary) =>
            primary is { ShowLabels: true } && secondary is { ShowLabels: true, Crossing.Kind: ChartCrossingKind.Maximum }
            && HasZeroAreaLineCrossing(primary)
            && (HasPositiveFloor(primary) && (HasPositiveFloor(secondary)
                    || primary.Ticks.MajorInterval is > 0 && SupportsFloorCompanion(secondary))
                || HasPositiveFloor(secondary) && secondary.Ticks.MajorInterval is > 0 && SupportsFloorCompanion(primary));

        static bool HasPositiveFloor(ChartStyle style) => style.Scale.Minimum > 0 && HasNonnegativeAreaLineValueScale(style);

        static bool SupportsFloorCompanion(ChartStyle style) =>
            HasFixedAreaLineValueScale(style) || SupportsAutomaticAreaLineValueScale(style);

        bool HasSignedAreaLineCategoryAxis() => xAxis?.Style is { ShowLabels: true }
            or { ShowLabels: false, Visible: not false, Reversed: not true } && HasZeroAreaLineCrossing(xAxis.Style);

        bool HasIndependentAreaLineSignedScales(ChartStyle? primary, ChartStyle? secondary)
        {
            if (!HasZeroAreaLineCrossing(primary) || secondary?.Crossing.Kind != ChartCrossingKind.Maximum)
            { return false; }
            var signedPrimary = HasSignedAreaLineValueScale(primary);
            var signedSecondary = HasSignedAreaLineValueScale(secondary);
            if (signedPrimary && signedSecondary) { return HasSignedAreaLineCategoryAxis(); }
            return xAxis?.Style is { ShowLabels: true, Visible: not false, Reversed: not true }
                && HasZeroAreaLineCrossing(xAxis.Style)
                && (signedPrimary && SupportsSignedAreaLineCompanion(secondary)
                    || signedSecondary && SupportsSignedAreaLineCompanion(primary));
        }

        static bool SupportsSignedAreaLineCompanion(ChartStyle? style) => style is { ShowLabels: true }
            && (SupportsAutomaticAreaLineValueScale(style)
                || style.Ticks.MajorInterval is > 0 && HasNonnegativeAreaLineValueScale(style));

        static bool HasSignedAreaLineValueScale(ChartStyle? style) =>
            HasSignedAreaLineFixedMajorScale(style) && style?.Ticks.MinorDivisor is null;

        static bool HasSignedAreaLineFixedMajorScale(ChartStyle? style) => style is
        {
            Scale: { Logarithmic: false, Minimum: < 0, Maximum: > 0 },
            Ticks.MajorInterval: > 0,
            Visible: not false, ShowLabels: true, Reversed: not true
        };

        static bool HasIndependentAreaLineFixedMinor(ChartStyle? primary, ChartStyle? secondary) =>
            secondary is { Crossing.Kind: ChartCrossingKind.Maximum }
            && HasZeroAreaLineCrossing(primary)
            && (primary?.Ticks.MinorDivisor is not null || secondary.Ticks.MinorDivisor is not null)
            && SupportsAreaLineMinorScale(primary) && SupportsAreaLineMinorScale(secondary)
            && (primary?.Scale.Minimum > 0) == (secondary.Scale.Minimum > 0);

        bool HasIndependentAreaLineAutomaticMinorFifths(ChartStyle? primary, ChartStyle? secondary) =>
            xAxis?.Style is { ShowLabels: true, Visible: not false, Reversed: not true }
            && HasZeroAreaLineCrossing(xAxis.Style) && HasZeroAreaLineCrossing(primary)
            && primary is { Scale.Minimum: > 0, Ticks: { MinorDivisor: 2, Minor: ChartTickMark.Outside } }
            && SupportsAreaLineMinorScale(primary)
            && secondary is { Crossing.Kind: ChartCrossingKind.Maximum }
            && HasAutomaticAreaLineMinorFifths(secondary);

        static bool HasAutomaticAreaLineMinorFifths(ChartStyle? style) => style is
        {
            Scale: { Logarithmic: false, Minimum: > 0, Maximum: not null } scale,
            Ticks: { MajorInterval: null, MinorDivisor: 5, Minor: ChartTickMark.Outside },
            ShowLabels: true, Visible: not false, Reversed: not true
        } && scale.Minimum < scale.Maximum;

        static bool SupportsAreaLineMinorScale(ChartStyle? style) =>
            style is { ShowLabels: true } && (SupportsAutomaticAreaLineValueScale(style) || style is
            {
                Scale: { Logarithmic: false, Minimum: >= 0, Maximum: > 0 } scale,
                Ticks: { MajorInterval: > 0 } ticks,
                Visible: not false, Reversed: not true
            } && scale.Minimum < scale.Maximum
                && (ticks.MinorDivisor is null || ticks.MinorDivisor > 1 && ticks.MajorInterval / ticks.MinorDivisor > 0));

        bool SupportsAreaLineValueAxes(ChartStyle? primary, string? secondaryStyleName)
        {
            ChartStyle? secondary = null;
            if (secondaryStyleName is not null && (styles is null || !styles.TryGetValue(secondaryStyleName, out secondary)))
            { return false; }
            if (HasFixedAreaLineValueScale(primary) && HasFixedAreaLineValueScale(secondary)
                || HasIndependentAreaLineFixedMinor(primary, secondary)
                    && (primary?.Scale.Minimum is not > 0 || HasZeroAreaLineCrossing(xAxis?.Style))
                || HasIndependentAreaLinePositiveFloor(primary, secondary) && HasZeroAreaLineCrossing(xAxis?.Style)
                || HasIndependentAreaLineSignedScales(primary, secondary)
                || HasIndependentAreaLineAutomaticMinorFifths(primary, secondary))
            { return true; }
            return SupportsAutomaticOrFixedAreaLineValueScale(primary) && SupportsAutomaticOrFixedAreaLineValueScale(secondary)
                && primary?.Crossing is null or { Kind: ChartCrossingKind.Automatic } or { Kind: ChartCrossingKind.Value, Value: 0 }
                && secondary?.Crossing is null or { Kind: ChartCrossingKind.Automatic or ChartCrossingKind.Maximum };

            static bool SupportsAutomaticOrFixedAreaLineValueScale(ChartStyle? style) => style is null
                || style is { Visible: not false, ShowLabels: not false, Reversed: not true }
                    && (HasFixedAreaLineValueScale(style) || SupportsAutomaticAreaLineValueScale(style));
        }

        static bool HasDefaultColumnSpacing(ChartStyle? style) => style?.GapWidth is (null or 100) && style?.Overlap is (null or 0);

        static bool SupportsDualScatterXScale(ChartStyle? style)
            => style?.Ticks.MinorDivisor is null && (style is not { Scale.Logarithmic: true }
                || style is { Scale.Minimum: > 0, Scale.Maximum: > 0, Ticks.MajorInterval: null });

        static bool SupportsDualDateIntervals(ChartDateIntervals? intervals)
        {
            var major = intervals?.Major?.Unit;
            var minor = intervals?.Minor?.Unit;
            return major is null || minor is null || major == minor;
        }

        bool TryReadDateInterval(string unitName, string valueName, out ChartDateInterval? interval)
        {
            var unit = reader.GetAttribute(unitName, Chart);
            var value = reader.GetAttribute(valueName, Chart);
            interval = null;
            if (unit is null && value is null) { return true; }
            ChartDateIntervalUnit? intervalUnit = unit switch
            {
                "days" => ChartDateIntervalUnit.Days,
                "months" => ChartDateIntervalUnit.Months,
                "years" => ChartDateIntervalUnit.Years,
                _ => null
            };
            if (intervalUnit is not { } parsedUnit
                || !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
            {
                return false;
            }
            interval = new(count, parsedUnit);
            return true;
        }

        string? BindDateCategoryFormat()
        {
            var datePlot = qualifiedDateLinePlot || qualifiedDateColumnPlot
                || dualColumns && qualifiedSecondaryColumnPlot && SupportsDualDateIntervals(dateIntervals);
            var supportsDateBounds = dualColumns || qualifiedDateLinePlot && secondaryYAxis is null;
            var formatLink = xAxis?.Style?.LinkNumberFormat;
            if (!dateCategory || !qualifiedDateIntervals || formatLink is null || formatLink == false && !dualColumns
                || xAxis?.Style is not { DataStyle: { } name, Scale: { Logarithmic: false } scale,
                    Ticks: { MajorInterval: null, MinorDivisor: null } }
                || (scale.Minimum.HasValue || scale.Maximum.HasValue)
                    && (!supportsDateBounds || !defaultDateCalendar || !IsDateBound(scale.Minimum) || !IsDateBound(scale.Maximum))
                || numberFormats?.FindDefinition(new(false, name)) is not { Kind: NumberFormatKind.Date, Picture: { ExtendedCode: null } picture }
                || !hasStockVolume && (!datePlot || categories is not { IsRectangle: false } dates
                    || series.Exists(item => item.Values.Count != dates.Count || item.Trendlines is not null)))
            { return null; }
            return RetainNumberFormat(picture);

            // With the default epoch the two serial calendars agree from March 1900.
            static bool IsDateBound(double? value) => value is null || value is >= 61 and <= 2_958_465
                && value == Math.Truncate(value.Value);
        }

        ChartAxis BuildAxis(ChartAxisSource? source, bool numeric, string? format, bool secondary, bool automaticMinorFifths)
        {
            var style = source?.Style;
            var crossing = style?.Crossing ?? default;
            if (secondary && crossing.Kind == ChartCrossingKind.Automatic) { crossing = new(ChartCrossingKind.Maximum, 0); }
            return new(source?.Gridlines ?? default, source?.Reversed == true,
                source?.Labels ?? (bars ? ChartLabelPosition.Hidden : ChartLabelPosition.NearAxis),
                numeric ? style?.Scale ?? default : default, crossing)
            {
                NumberFormat = format, Title = source?.Title, LabelText = style?.LabelText ?? default,
                Ticks = AxisTicks(style, numeric, automaticMinorFifths), Hidden = style?.Visible == false
            };
        }

        ChartStyle? BindStyle(StyleUse use, string role)
        {
            if (reader.GetAttribute("style-name", Chart) is not { } name) { return null; }
            if (styles is null || !styles.TryGetValue(name, out var style))
            {
                xml.Unsupported("The " + role + " has no qualified local automatic style. Its defaults are used.");
                return null;
            }
            style.UsedBy |= use;
            return style;
        }

        bool HasQualifiedLocalTable() =>
            localData is not null && plot && valid
            && (grouping == ChartGrouping.Standard || localAreaLine && lineSeriesStart.HasValue
                || stackedLocalAreaByRows || stackedLocalAreaByColumns || qualifiedLocalLinePlot || qualifiedLocalBarPlot)
            && (!localBars || qualifiedLocalBarPlot)
            && (!circular || clockwiseCircularSlices && (series.Count == 1 || doughnut && series.Count == 2
                && xAxis?.Reversed == true && rowSeriesStyle is null && manualLayout is null && legend is null))
            && (rowSeriesStyle is null or { UsedBy: StyleUse.Plot })
            && (!localArea || qualifiedLocalAreaPlot || stackedLocalAreaByColumns)
            && (!localRadar || qualifiedLocalRadarPlot
                && HasSupportedLocalNumericAxisFormat(yAxis?.Style, allowOptionalAndRegionalPictures: false, allowGroupedDecimals: true, out _)
                && series.TrueForAll(HasQualifiedLocalRadarSeries))
            && (!localLine || qualifiedLocalLinePlot && series.TrueForAll(item => grouping == ChartGrouping.Standard
                ? item.Points is null || item.Points.All(point => point.MarkerInheritsSeriesPaint)
                : item.Points is null && item.Marker.Symbol is null))
            && (lineSeriesStart is { } firstLine
                ? localArea ? HasQualifiedLocalAreaLine(firstLine)
                : qualifiedLocalColumnLinePlot && (!styledLegend || plainLegendPlot && legendPaint is not null)
                    && secondaryYAxis?.Style?.LinkNumberFormat != true && secondaryYAxis?.Title?.Source is null
                    && series.All(item => item.Points is null or [{ MarkerInheritsSeriesPaint: true }])
                : secondaryXAxis is null && secondaryYAxis is null)
            && title?.Source is null && xAxis?.Title?.Source is null && yAxis?.Title?.Source is null
            && (localScatter ? qualifiedLocalScatterPlot && HasLocalScatterAxis(xAxis) && HasLocalScatterAxis(yAxis)
                : localBubble ? qualifiedLocalBubblePlot && HasGeneralLocalAxis(xAxis) && HasGeneralLocalAxis(yAxis)
                : localLine ? HasSupportedLocalNumericAxisFormat(yAxis?.Style, allowOptionalAndRegionalPictures: true,
                    allowGroupedDecimals: grouping == ChartGrouping.Standard, out localLineAxisDisplayLoss) : yAxis?.Style?.LinkNumberFormat != true)
            && (grouping != ChartGrouping.PercentStacked || HasQualifiedLocalPercentAxis())
            && (localScatter ? MatchesLocalScatterData(localData, categories, series, localScatterBlankMode)
                : localBubble ? (xAxis?.CategoriesSeen != true || categories is not null) && MatchesLocalBubbleData(localData, categories, series)
                : MatchesLocalData(localData, categories, series,
                    nonnegativeValues: grouping == ChartGrouping.PercentStacked || stackedLocalAreaByColumns, LocalGaps(localData)));

        LocalGapPolicy LocalGaps(ChartLocalData data)
        {
            if (localLine || sparseClusteredLocalBarPlot || qualifiedLocalBarPlot && grouping != ChartGrouping.Standard
                || yAxis is not null && explicitLocalRadarBlankMode is (ChartBlankMode.Gap or ChartBlankMode.Zero)
                    && HasQualifiedSparseLocalRadar(data))
            { return LocalGapPolicy.Anywhere; }
            if (localAreaLine && lineSeriesStart.HasValue || stackedLocalAreaByColumns)
            {
                return LocalGapPolicy.AnywhereWhenPopulated;
            }
            return yAxis is null && explicitLocalRadarBlankMode == ChartBlankMode.Gap && HasQualifiedSparseLocalRadar(data)
                ? LocalGapPolicy.SingleInterior : LocalGapPolicy.None;
        }

        bool HasQualifiedSparseLocalRadar(ChartLocalData data) => data.PointCount >= 4 && HasConnectedMarkedRadarSeries();

        bool HasConnectedMarkedRadarSeries() => series.Count == 2
            && series[0].Marker.Symbol is not null && series[0].Stroke.Visible != false;

        bool HasQualifiedLocalRadarZeroScale() => yAxis?.Style?.Scale is
            { Logarithmic: false, Minimum: 0, Maximum: > 0 } or { Logarithmic: false, Minimum: null, Maximum: null };

        bool HasGeneralLocalAxis(ChartAxisSource? axis) => axis is not null && (axis.Style?.DataStyle is not { } name
            || numberFormats?.FindDefinition(new(false, name)) is
                { Kind: NumberFormatKind.Number, Picture: { StandardCode: "General", ExtendedCode: null } });

        bool HasLocalScatterAxis(ChartAxisSource? axis) => axis?.Style is { LinkNumberFormat: false } style
            && HasSupportedLocalNumericAxisFormat(style, allowOptionalAndRegionalPictures: false, allowGroupedDecimals: true, out _);

        bool HasSupportedLocalNumericAxisFormat(ChartStyle? style, bool allowOptionalAndRegionalPictures,
            bool allowGroupedDecimals, out string? displayLoss)
        {
            displayLoss = null;
            if (style?.DataStyle is not { } name) { return true; }
            if (numberFormats?.FindDefinition(new(false, name)) is not
                { Kind: NumberFormatKind.Number or NumberFormatKind.Percentage,
                    Picture: { StandardCode: var code, ExtendedCode: null } } format) { return false; }
            if (format.Kind == NumberFormatKind.Number && (code == "General"
                || code == "[$-409]General" && style.LinkNumberFormat == false)) { return true; }
            if (style.LinkNumberFormat != false) { return false; }
            var picture = code.AsSpan();
            const string enUs = "[$-409]";
            const string frFr = "[$-" + OdsNumberStyleReader.FrenchLocale + "]";
            const string deDe = "[$-" + OdsNumberStyleReader.GermanLocale + "]";
            var regionalPercentage = allowOptionalAndRegionalPictures && format.Kind == NumberFormatKind.Percentage
                && (picture.StartsWith(frFr, StringComparison.Ordinal) || picture.StartsWith(deDe, StringComparison.Ordinal));
            const string groupingPrefix = "#,##";
            var explicitEnUs = picture.StartsWith(enUs, StringComparison.Ordinal);
            var groupedGermanDecimal = allowGroupedDecimals && format.Kind == NumberFormatKind.Number
                && picture.StartsWith(deDe + groupingPrefix, StringComparison.Ordinal);
            if (explicitEnUs || groupedGermanDecimal || regionalPercentage
                || allowOptionalAndRegionalPictures && picture.StartsWith("[$-809]", StringComparison.Ordinal))
            { picture = picture[enUs.Length..]; }
            var groupedDecimal = groupedGermanDecimal || allowGroupedDecimals && explicitEnUs && format.Kind == NumberFormatKind.Number
                && picture.StartsWith(groupingPrefix, StringComparison.Ordinal);
            if (groupedDecimal) { picture = picture[groupingPrefix.Length..]; }
            if (format.Kind == NumberFormatKind.Percentage)
            {
                if (!picture.EndsWith("%", StringComparison.Ordinal)) { return false; }
                picture = picture[..^1];
                if (picture.SequenceEqual("0")) { return !regionalPercentage; }
            }
            if (picture.Length <= 2 || !picture.StartsWith("0.", StringComparison.Ordinal)) { return false; }
            var decimals = picture[2..];
            var optional = decimals.IndexOfAnyExcept('0');
            if (optional >= 0 && (!allowOptionalAndRegionalPictures && !groupedDecimal
                || optional == 0 && (groupedDecimal || regionalPercentage) || decimals[optional..].IndexOfAnyExcept('#') >= 0))
            { return false; }
            if (regionalPercentage)
            { displayLoss = "A locale-tagged chart-local percentage axis can show the editor's decimal separator. The editable axis format is retained."; }
            return true;
        }

        static bool HasSupportedLocalMarker(MarkerStyle style)
        {
            if (style.Kind == MarkerKind.None) { return true; }
            if (style is not
                { Kind: MarkerKind.Named, Name: "square" or "diamond" or "circle" or "x" or "plus" or "arrow-up" or "horizontal-bar",
                    Width: { } width, Height: { } height } || width != height) { return false; }
            var points = decimal.Round(width, 0, MidpointRounding.AwayFromZero);
            // Calc saves symbol dimensions on the hundredth-millimeter grid.
            const decimal hundredthMillimeter = 360m;
            const decimal emuPerPoint = 12700m;
            var grid = decimal.Round(points * emuPerPoint / hundredthMillimeter, 0, MidpointRounding.AwayFromZero);
            return points is >= 2 and <= 72 && (width == points || width == grid * hundredthMillimeter / emuPerPoint);
        }

        bool HasQualifiedLocalRadarSeries(ChartSeries item)
        {
            if (item.Points is not null) { return false; }
            if (filledRadar)
            {
                return item.Marker.Symbol is null && item.Fill is { Color: not null, Opacity: null, Visible: not false }
                    && item.Stroke.Visible == false;
            }
            var marked = item.Marker.Symbol is not null;
            var hasStroke = item.Stroke.Visible != false;
            return marked == (series[0].Marker.Symbol is not null) && hasStroke == (series[0].Stroke.Visible != false)
                && (hasStroke ? item.Stroke is { Color: not null, Width: > 0, Opacity: null } : marked);
        }

        string? LocalRadarMarkerColor(ChartStyle? style) => localRadar && lineRadar
            ? PairedLocalMarkerColor(style, allowNoStroke: true, allowDash: false) : null;

        string? LocalOverlayMarkerColor(ChartStyle? style) => localBars
            ? PairedLocalMarkerColor(style, allowNoStroke: false, allowDash: HasQualifiedLocalOverlayDash(style)) : null;

        bool HasQualifiedLocalOverlayDash(ChartStyle? style) => grouping == ChartGrouping.Standard
            && style?.Graphic.Stroke is { Color: not null, Width: not null, Opacity: null,
                Dash: { FirstCount: 1, SecondCount: 0, Cap: ChartDashCap.Default } };

        static string? PairedLocalMarkerColor(ChartStyle? style, bool allowNoStroke, bool allowDash)
        {
            if (style is not { Marker: { Kind: MarkerKind.Named, Name: "square" or "diamond" },
                Graphic: { Stroke: { Kind: null or "none" or "solid" or "dash", Color: { } stroke, Opacity: null },
                    Fill: { Kind: null or "solid", Color: { } fill, Opacity: null } } }
                || !allowNoStroke && style.Graphic.Stroke.Kind == "none"
                || !allowDash && style.Graphic.Stroke.Kind == "dash"
                || !HasSupportedLocalMarker(style.Marker)
                || !OdfLexical.TryRgbColor(stroke, out var strokeColor) || !OdfLexical.TryRgbColor(fill, out var fillColor)
                || !string.Equals(strokeColor, fillColor, StringComparison.OrdinalIgnoreCase)) { return null; }
            return fillColor;
        }

        bool HasQualifiedLocalPercentAxis() =>
            yAxis?.Style is { LinkNumberFormat: false, DataStyle: { } formatName, Reversed: not true,
                Scale: { Logarithmic: false, Minimum: null, Maximum: null },
                Ticks: { MajorInterval: 0.2, MinorDivisor: null, Major: null, Minor: null, MarksAtLabels: null } }
            && numberFormats?.FindDefinition(new(false, formatName)) is
                { Kind: NumberFormatKind.Percentage, Picture: { StandardCode: var code, ExtendedCode: null } }
            && (code == "0%" || (localLine || localBars) && code == "[$-409]0%");

        string LocalAreaDiagnostic() => lineSeriesStart.HasValue && grouping == ChartGrouping.Stacked
            ? "A chart-local stacked area and line chart requires automatic layout, two or three cumulative areas followed by one straight line, typed column-oriented local categories, labels and values, zero display for blanks, and one shared value axis that is automatic, fixed with a nonnegative minimum and automatic or explicit major spacing, with zero crossings or interior crossings on the value scale and whole category slots for a positive minimum, without series annotations. The automatic right or wide bottom legend can have no fill or outline, or a solid fill with whole-percent translucency and an opaque solid outline. Typed blanks can occur independently across the areas and line. At least one series needs a numeric value. The chart is omitted."
            : lineSeriesStart.HasValue
            ? "A chart-local area and line chart requires automatic layout, one overlapping area followed by one straight line, typed column-oriented local categories and labels, typed numeric values and blanks in both series, at least one numeric value across both series, zero display for blanks, and one shared automatic value axis, without series annotations. The automatic right or wide bottom legend can have no fill or outline, or a solid fill with whole-percent translucency and an opaque solid outline. The chart is omitted."
            : rowSeriesStyle is not null && grouping == ChartGrouping.PercentStacked
            ? "A chart-local area chart requires an automatic percentage-stacked plot with explicit zero handling, a fixed 20% value-axis interval and 0% format, and complete nonnegative typed row-oriented data. The chart is omitted."
            : rowSeriesStyle is not null && grouping == ChartGrouping.Stacked
            ? "A chart-local area chart requires an automatic stacked plot with explicit zero handling and complete typed row-oriented local categories, series labels and values. The chart is omitted."
            : localAreaLine && grouping == ChartGrouping.Stacked
            ? "A chart-local area chart requires an automatic stack of two or three column-oriented areas with zero display for blanks and no series annotations. The value axis can be automatic or have fixed bounds with a nonnegative minimum below the maximum, explicitly enabled labels, zero crossings, and automatic or positive major spacing. A legend requires automatic right or wide bottom docking and qualified paint and font. Typed numeric blanks are supported with at least one nonnegative number. The chart is omitted."
            : "A chart-local area chart requires an automatic unstacked plot and complete typed local categories, series labels and values. The chart is omitted.";

        bool AutomaticLegendLayout(ChartStyle style) => AutomaticLegendDock()
            && OdfLexical.TryRgbColor(style.Graphic.Fill.Color, out _)
            && (style.NativeStroke ??= ReadLegendStroke(style.Graphic.Stroke)) is not null;

        bool AutomaticLegendDock()
        {
            if (xml.FirstUnsupportedAttribute((Chart, "legend-position"), (Chart, "style-name"), (Svg, "x"), (Svg, "y"),
                (Style, "legend-expansion")) is not null
                || reader.GetAttribute("legend-expansion", Style) is not (null or "high" or "wide"))
            { return false; }
            var x = reader.GetAttribute("x", Svg);
            var y = reader.GetAttribute("y", Svg);
            // Calc keeps cached offsets for both coordinates even when docking is automatic.
            return x is null && y is null || x is not null && y is not null
                && OdfDrawingLength.TryReadValue(x, context, out _, "The chart legend x coordinate")
                && OdfDrawingLength.TryReadValue(y, context, out _, "The chart legend y coordinate");
        }

        void CompleteLegendPaint(bool qualifiedPlot, bool standaloneStack = false)
        {
            if (legendPaint is not { } paint) { return; }
            legendPaint = null;
            var automatic = paint.Style.AutomaticLegend;
            if (!qualifiedPlot || automatic is not null && !lineSeriesStart.HasValue && !standaloneStack
                || line && grouping != ChartGrouping.Standard && !PairedLegendPaint(paint.Style))
            { context.Unsupported(paint.Diagnostic); return; }
            var graphic = paint.Style.Graphic;
            if (graphic.Stroke.Kind == "solid" || automatic is not null)
            {
                if ((paint.Style.NativeStroke ??= ReadLegendStroke(graphic.Stroke)) is not { } stroke)
                {
                    context.Unsupported(paint.Diagnostic);
                    return;
                }
                legendStroke = stroke;
            }
            legendFill = paint.Style.NativeFill ??= ReadFill(graphic.Fill);
            legendFontSize = automatic?.FontSize;
            if (legendExpansionDiagnostic is { } expansion) { context.Unsupported(expansion); }
            paint.Style.UsedBy |= StyleUse.Legend;
        }

        ChartStroke? ReadLegendStroke(StrokeStyle stroke) =>
            OdfLexical.TryRgbColor(stroke.Color, out var color)
            && OdfDrawingLength.TryReadValue(stroke.Width, context, out var length, "The chart legend stroke width")
            && length is >= 0.5m and <= MaximumStrokeWidth
                ? new ChartStroke(color, OdfDrawingLength.Round(length, false, context), null, true) : null;

        static bool PairedLegendPaint(ChartStyle style) => style.Graphic is { Fill.Kind: "solid", Stroke.Kind: "solid" };

        bool ResolveSmoothing(CurveStyle curve)
        {
            // At unit resolution ODF joins just the original points, even for a spline.
            if (curve.Interpolation is CurveInterpolation.CubicSpline or CurveInterpolation.BSpline && curve.SingleInterval != true)
            {
                xml.Unsupported(localLine ? "Native chart smoothing approximates the ODF spline."
                    : "Native chart smoothing approximates the ODF spline. The worksheet points remain linked.");
                return true;
            }
            if (curve.Interpolation == CurveInterpolation.Stepped)
            { xml.Unsupported("Stepped chart interpolation has no native mapping. Straight segments are used."); }
            return false;
        }

        ChartDataLabel BindDataLabel(ChartStyle? style)
        {
            if (style is null) { return default; }
            var formats = style.LabelFormats ??= new(ReadLabelFormat(style.DataStyle, false),
                ReadLabelFormat(style.PercentageDataStyle, true), style.LinkNumberFormat);
            var label = style.DataLabel with { Formats = formats };
            if (label.Separator is { Length: > 0 } separator && !style.SeparatorRetained)
            {
                Admit(32 + separator.Length * 2L);
                style.SeparatorRetained = true;
            }
            if (!circular && label.Fields is { } fields && fields.HasFlag(ChartLabelFields.Percent))
            {
                xml.Unsupported("Chart data-label percentages require a pie or doughnut chart.");
                label = label with { Fields = fields & ~ChartLabelFields.Percent };
            }
            if (label.Position is not { } position) { return label; }
            var supported = kind switch
            {
                SpreadsheetChartKind.Pie => position is "bestFit" or "inEnd" or "outEnd" or "ctr",
                SpreadsheetChartKind.Doughnut => position is "ctr",
                SpreadsheetChartKind.Bar => position is "inBase" or "inEnd" or "ctr"
                    || position is "outEnd" && grouping == ChartGrouping.Standard,
                _ => position is "l" or "r" or "b" or "t" or "ctr"
            };
            if (!supported) { xml.Unsupported("This chart data-label position has no qualified native mapping."); }
            return label with { Position = supported && !doughnut ? position : null };
        }

        ChartMarker ResolveMarker(MarkerStyle style, int seriesIndex, string? color)
        {
            if (style == default || style.Kind == MarkerKind.None) { return default; }
            if (style.Kind is null or MarkerKind.Image || style.Kind == MarkerKind.Named && style.Name is null)
            {
                xml.Unsupported("A chart marker requires an automatic or named symbol. The marker is omitted.");
                return default;
            }
            var name = style.Kind == MarkerKind.Automatic ? AutomaticSymbols[seriesIndex % AutomaticSymbols.Length] : style.Name;
            var symbol = name switch
            {
                "square" or "diamond" or "circle" or "star" or "x" or "plus" => name,
                "arrow-up" or "arrow-down" or "arrow-left" or "arrow-right" => "triangle",
                "horizontal-bar" => "dash",
                _ => "square"
            };
            if (name is "arrow-down" or "arrow-left" or "arrow-right" or "bow-tie" or "hourglass" or "asterisk" or "vertical-bar")
            { xml.Unsupported("This chart marker glyph has no equivalent native symbol. A substitute glyph is used."); }
            if (style.Width.HasValue && style.Height.HasValue && style.Width != style.Height)
            { xml.Unsupported("A non-square chart marker uses the larger dimension as its native size."); }
            var points = Math.Max(style.Width ?? style.Height ?? 5, style.Height ?? style.Width ?? 5);
            var size = Math.Clamp(decimal.Round(points, 0, MidpointRounding.AwayFromZero), 2, 72);
            if (size != points)
            { xml.Unsupported("A chart marker size requires a whole number from 2 through 72 points. The nearest supported size is used."); }
            return new(symbol, (int)size, color);
        }

        string? ReadLabelFormat(string? name, bool percentage)
        {
            if (name is null) { return null; }
            if (numberFormats?.FindDefinition(new(false, name)) is not { } format)
            {
                xml.Unsupported("A chart data label requires a chart-local automatic number style.");
                return null;
            }
            if (percentage ? format.Kind != NumberFormatKind.Percentage
                : format.Kind is not (NumberFormatKind.Number or NumberFormatKind.Currency or NumberFormatKind.Percentage))
            {
                xml.Unsupported("This chart data-label number-format family is unsupported. The default format is used.");
                return null;
            }
            return RetainNumberFormat(format.Picture);
        }

        async Task<ChartDataLabel> ReadDataLabelAsync(bool retainText)
        {
            var label = BindDataLabel(BindStyle(StyleUse.Label, "chart data label"));
            xml.CheckAttributes((Chart, "style-name"));
            var text = await ReadChartParagraphAsync(xml, "data label", retainText).ConfigureAwait(false);
            return label with { Text = text };
        }

        ChartLabelOffset? ReadLabelOffset()
        {
            var x = Coordinate("custom-label-pos-x");
            var y = Coordinate("custom-label-pos-y");
            if (!x.HasValue && !y.HasValue) { return null; }
            if (x is not { } dx || y is not { } dy || !double.IsFinite(dx) || !double.IsFinite(dy)
                || Math.Abs(dx) > 1 || Math.Abs(dy) > 1)
            {
                xml.Unsupported("A chart data-label offset requires both coordinates between -1 and 1. The default position is used.");
                return null;
            }
            return new(dx, dy);

            double? Coordinate(string name)
            {
                if (reader.GetAttribute(name, Loext) is not { } source) { return null; }
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!OdfLexical.TryDouble(source.AsSpan().Trim(" \t\r\n"), out var value))
                { context.Invalid("A chart data-label offset requires an XML double."); }
                return value;
            }
        }

        ChartStroke ReadStroke(StrokeStyle style, bool? overrideVisibility, ChartStrokeDash dash)
        {
            bool? visible = null;
            switch (style.Kind?.Trim())
            {
                case null: break;
                case "none": visible = false; break;
                case "solid": visible = true; break;
                case "dash":
                    if (dash == default) { xml.Unsupported("Dashed chart strokes use a solid line."); }
                    visible = true;
                    break;
                default: context.Invalid("A chart stroke requires none, solid or dash."); break;
            }
            string? color = null;
            if (style.Color is { } sourceColor && !OdfLexical.TryRgbColor(sourceColor, out color))
            { context.Invalid("A chart stroke color requires an RGB value."); }
            long? width = null;
            if (style.Width is { } sourceWidth)
            {
                if (!OdfDrawingLength.TryReadValue(sourceWidth, context, out var length, "The chart stroke width"))
                { xml.Unsupported("The chart stroke width requires an absolute length. A hairline is used."); }
                else
                {
                    if (length < 0) { context.Invalid("A chart stroke width must be nonnegative."); }
                    if (length > MaximumStrokeWidth)
                    { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The chart stroke exceeds the native width bound."); }
                    width = OdfDrawingLength.Round(length, false, context);
                }
            }
            var opacity = style.Opacity is { } sourceOpacity ? ReadStrokeOpacity(sourceOpacity) : (int?)null;
            if (visible == false && overrideVisibility != true && (color is not null || opacity.HasValue))
            { xml.Unsupported("A chart stroke with no fill cannot retain its color or opacity."); }
            return new ChartStroke(color, width, opacity, overrideVisibility ?? visible) { Dash = dash };
        }

        ChartFill ReadFill(FillStyle style)
        {
            bool? visible = null;
            switch (style.Kind?.Trim())
            {
                case null: break;
                case "none": visible = false; break;
                case "solid": visible = true; break;
                case "gradient" or "hatch" or "bitmap":
                    xml.Unsupported("Non-solid chart fills use a solid fallback.");
                    visible = true;
                    break;
                default: context.Invalid("A chart fill has an invalid kind."); break;
            }
            string? color = null;
            if (style.Color is { } sourceColor && !OdfLexical.TryRgbColor(sourceColor, out color))
            { context.Invalid("A chart fill color requires an RGB value."); }
            var opacity = style.Opacity is { } sourceOpacity ? OdfOpacity.Read(sourceOpacity, context) : (int?)null;
            if (visible == false && (color is not null || opacity.HasValue))
            { xml.Unsupported("A chart shape with no fill cannot retain its fill color or opacity."); }
            return new(color, opacity, visible);
        }

        int ReadStrokeOpacity(string value)
        {
            var text = value.AsSpan().Trim(" \t\r\n");
            if (text.EndsWith("%")) { return OdfOpacity.Read(value, context); }
            if (!OdfLexical.TryDouble(text, out var fraction) || !double.IsFinite(fraction) || fraction < 0 || fraction > 1)
            { context.Invalid("A chart stroke opacity requires a number from zero to one or a percentage."); }
            var alpha = (int)Math.Round(fraction * 100000, MidpointRounding.AwayFromZero);
            if (alpha / 100000.0 != fraction)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Opacity precision exceeds the native one-thousandth of a percent."); }
            return alpha;
        }

        ChartLabelPosition AxisLabels(ChartStyle? style)
        {
            var position = style?.LabelPosition ?? ChartLabelPosition.NearAxis;
            if (!(style?.ShowLabels ?? !bars))
            {
                if (position != ChartLabelPosition.NearAxis)
                { xml.Unsupported("The chart axis-label-position cannot be retained with hidden tick labels."); }
                return ChartLabelPosition.Hidden;
            }
            if (position == ChartLabelPosition.OtherSide)
            {
                xml.Unsupported("The chart axis-label-position near-axis-other-side has no native mapping. Labels use near-axis.");
                return ChartLabelPosition.NearAxis;
            }
            return position;
        }

        ChartTicks AxisTicks(ChartStyle? style, bool numeric, bool automaticMinorFifths)
        {
            var ticks = style?.Ticks ?? default;
            // The native default can show cross marks for both intervals.
            var marks = new ChartTicks(ticks.Major ?? ChartTickMark.Outside, ticks.Minor ?? ChartTickMark.None, null, null);
            if (style is null) { return marks; }
            if ((marks.Major != ChartTickMark.None || marks.Minor != ChartTickMark.None)
                && (ticks.MarksAtLabels ?? (style.Crossing.Kind != ChartCrossingKind.Automatic))
                && style.LabelPosition is ChartLabelPosition.OutsideStart or ChartLabelPosition.OutsideEnd)
            { context.Unsupported("Chart tick marks at detached labels have no native mapping. Marks use the axis line."); }
            if (ticks.MajorInterval is null && ticks.MinorDivisor is null) { return marks; }
            if (!numeric || style.Scale.Logarithmic)
            {
                context.Unsupported("Fixed chart intervals require a linear numeric axis. Automatic spacing is used.");
                return marks;
            }
            if (ticks.MinorDivisor is not { } divisor) { return marks with { MajorUnit = ticks.MajorInterval }; }
            if (ticks.MajorInterval is not { } interval)
            {
                context.Unsupported(automaticMinorFifths
                    ? "The authored minor divisor of five is omitted. The target uses automatic minor spacing."
                    : "A chart minor interval divisor requires a fixed major interval. Automatic spacing is used.");
                return marks;
            }
            var minor = interval / divisor;
            if (minor == 0)
            {
                context.Unsupported("The chart minor interval is below the native positive range. Automatic minor spacing is used.");
                return marks with { MajorUnit = interval };
            }
            return marks with { MajorUnit = interval, MinorUnit = minor };
        }

        string? AxisFormat(ChartStyle? style, string? defaultCode)
        {
            if (style is null || style.DataStyle is null && !style.LinkNumberFormat.HasValue) { return defaultCode; }
            var fixedFormat = style.LinkNumberFormat == false;
            if (style.DataStyle is not { } name) { return fixedFormat ? "General" : null; }
            if (numberFormats?.FindDefinition(new(false, name)) is not { } format)
            {
                xml.Unsupported("A chart axis data style requires a chart-local automatic number style.");
                return fixedFormat ? "General" : null;
            }
            if (!fixedFormat)
            {
                if (format.Picture.StandardCode != "General")
                { xml.Unsupported("A source-linked chart axis cannot retain its alternate fixed number format. The source link is used."); }
                // An absent native number format lets both Excel and Calc use the source linkage.
                return null;
            }
            if (format.Kind is not (NumberFormatKind.Number or NumberFormatKind.Percentage or NumberFormatKind.Currency))
            {
                xml.Unsupported("This chart axis number-format family is unsupported. The General format is used.");
                return "General";
            }
            return RetainNumberFormat(format.Picture);
        }

        string RetainNumberFormat(NumberFormatPicture picture)
        {
            if (picture.ExtendedCode is not null)
            { xml.Unsupported("Chart number formats require a fixed locale ID. The regional fallback is used."); }
            Admit(24 + picture.StandardCode.Length * 2L);
            return picture.StandardCode;
        }

        void CheckStyleUses()
        {
            if (styles is null) { return; }
            var unbound = false;
            var numericAxes = circular ? StyleUse.None : numericX ? StyleUse.Axes : StyleUse.YAxis | StyleUse.SecondaryYAxis;
            foreach (var style in styles.Values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (style.RowSeriesDiagnostic is { } diagnostic && !ReferenceEquals(style, rowSeriesStyle))
                { context.Unsupported(diagnostic); }
                var use = style.UsedBy;
                if (style.AutomaticLegend is { } unsupportedLegend && use != StyleUse.Legend)
                { context.Unsupported(unsupportedLegend.Diagnostic); }
                if (style.JapaneseCandlestick.HasValue && (!stock || use != StyleUse.Plot))
                { context.Unsupported("The Japanese candlestick flag requires a stock plot style."); }
                if (use == StyleUse.None) { unbound = true; continue; }
                if (style.HoleSize.HasValue && (!doughnut || !use.HasFlag(StyleUse.Plot)))
                { context.Unsupported("A doughnut hole size requires a doughnut plot style."); }
                if (style.AngleOffset.HasValue && (!circular || !use.HasFlag(StyleUse.Plot)))
                { context.Unsupported("A chart angle-offset requires a circular plot style."); }
                if (style.SliceOffset.HasValue && (!circular || (use & (StyleUse.Series | StyleUse.Point)) == 0))
                { context.Unsupported("A chart pie-offset requires a pie or doughnut series or data-point style."); }
                if ((style.Grouping.HasValue || style.Vertical.HasValue) && (!supportsGrouping || !use.HasFlag(StyleUse.Plot)))
                { context.Unsupported(area ? "Area chart grouping and orientation require a plot style."
                    : line ? "Line chart grouping and orientation require a plot style."
                    : "Bar and column grouping and orientation require a bar or column plot style."); }
                else if (area && style.Vertical == true)
                { context.Unsupported("A rotated area chart uses horizontal categories in XLSX."); }
                else if (line && style.Vertical == true)
                { context.Unsupported("A rotated line chart uses horizontal categories in XLSX."); }
                if (style.ShowLabels.HasValue && (circular || (use & StyleUse.Axes) == 0))
                { context.Unsupported(circular ? "Circular chart axis label visibility is omitted." : "Chart label visibility requires an axis style."); }
                if (style.Visible.HasValue && (circular || (use & ~StyleUse.Axes) != 0))
                { context.Unsupported("Chart axis visibility requires a Cartesian axis style."); }
                if (style.LabelPosition.HasValue && (circular || (use & StyleUse.Axes) == 0))
                { context.Unsupported("Chart axis-label-position requires a Cartesian axis style."); }
                if (style.LabelText != default && (circular || (use & DataLabelStyles) != 0))
                { context.Unsupported("Chart label rotation and stacking are supported on Cartesian axes only."); }
                if (style.Ticks != default && (circular || (use & StyleUse.Axes) == 0))
                { context.Unsupported("Chart tick marks and intervals require a Cartesian axis style."); }
                if (style.DataLabel != default && (use & ~DataLabelStyles) != 0)
                { context.Unsupported("Chart data-label settings require a plot, series, data point or data-label style."); }
                var markerRoles = supportsMarkers ? StyleUse.Plot | StyleUse.Series | StyleUse.Point
                    : lineSeriesStart.HasValue ? StyleUse.Plot | StyleUse.OverlaySeries | StyleUse.OverlayPoint : StyleUse.None;
                if (style.Marker != default && (use & ~markerRoles) != 0)
                { context.Unsupported("Chart markers require a line, scatter or unfilled radar plot, series or data-point style."); }
                var lineRoles = scatter ? StyleUse.Plot | StyleUse.Series : line ? StyleUse.Series : StyleUse.OverlaySeries;
                if (style.Lines.HasValue && (use & lineRoles) == 0)
                { context.Unsupported("The chart lines flag requires a scatter plot or a line or scatter series."); }
                if (style.Curve != default && (!(connected || lineSeriesStart.HasValue) || (use & StyleUse.Plot) == 0))
                { context.Unsupported("Chart interpolation requires a line or scatter plot style."); }
                if (style.Regression != default && (use & ~StyleUse.Trendline) != 0)
                { context.Unsupported("Chart regression settings require an explicit regression curve style. Other style roles are unsupported."); }
                if (style.ErrorBar != default && (use & ~StyleUse.ErrorBar) != 0)
                { context.Unsupported("Chart error settings require a local error indicator style. Plot and series error settings are unsupported."); }
                var pointMarkerColor = style.MarkerPointColorUsed && style.Graphic.Stroke with { Color = null } == default;
                var strokedShapes = StyleUse.Grid | StyleUse.Series | StyleUse.OverlaySeries | StyleUse.Trendline | StyleUse.ErrorBar
                    | StyleUse.ChartSpace | StyleUse.Legend | StyleUse.StockVolume
                    | StyleUse.StockBody | StyleUse.StockWick | (circular || pointMarkerColor ? StyleUse.Point : StyleUse.None)
                    | (pointMarkerColor ? StyleUse.OverlayPoint : StyleUse.None);
                if (style.Visible == false) { strokedShapes |= StyleUse.SecondaryXAxis; }
                if (style.Graphic.Stroke != default && (use & ~strokedShapes) != 0)
                { context.Unsupported("Chart stroke formatting requires gridlines or Cartesian series or circular series or data points."); }
                var filledShapes = circular ? StyleUse.Series | StyleUse.Point : supportsSeriesFill ? StyleUse.Series : StyleUse.None;
                if (style.Graphic.Fill != default && (use != StyleUse.Series || LocalRadarMarkerColor(style) is null)
                    && (use != StyleUse.OverlaySeries || !qualifiedLocalTable || LocalOverlayMarkerColor(style) is null)
                    && (use & ~(filledShapes | StyleUse.Wall | StyleUse.Legend | StyleUse.StockBody | StyleUse.StockVolume)) != 0)
                { context.Unsupported("Chart fill formatting requires a bar, column, area, filled radar, circular or bubble series or a circular data point."); }
                if ((style.DataStyle is not null || style.LinkNumberFormat.HasValue)
                    && !(use == StyleUse.StockVolume && style.LinkNumberFormat != false)
                    && !(dateCategoryFormat is not null && use == StyleUse.XAxis)
                    && ((use & (numericAxes | DataLabelStyles)) == 0 || !numericX && (use & StyleUse.XAxis) != 0))
                { context.Unsupported("Chart number formats require a numeric axis in a Cartesian chart."); }
                if (style.PercentageDataStyle is not null && (use & ~DataLabelStyles) != 0)
                { context.Unsupported("A chart percentage data style requires a data-label style."); }
                if (style.Reversed.HasValue && (use & StyleUse.Axes) == 0)
                { context.Unsupported(circular ? "Circular chart direction requires an axis style." : "Chart axis direction requires a Cartesian axis style."); }
                if (style.Crossing.Kind != ChartCrossingKind.Automatic && (circular || (use & StyleUse.Axes) == 0))
                { context.Unsupported("Chart axis-position requires a Cartesian axis style."); }
                if ((style.GapWidth.HasValue || style.Overlap.HasValue) && (!bars || !use.HasFlag(StyleUse.YAxis)))
                { context.Unsupported("Bar spacing requires a bar or column value-axis style."); }
                if ((style.IncludeHiddenCells.HasValue || style.BlankMode.HasValue) && !use.HasFlag(StyleUse.Plot))
                { context.Unsupported("Chart hidden-cell and blank-cell policies require a plot style."); }
                if ((style.Layout.AutomaticPosition.HasValue || style.Layout.AutomaticSize.HasValue) && !use.HasFlag(StyleUse.Plot)
                    && !(use == StyleUse.Legend && style.AutomaticLegend is not null))
                { context.Unsupported("Chart automatic plot position and size require a plot style."); }
                if (style.Scale != default && (use & numericAxes) == 0 && !(dateCategoryFormat is not null && use == StyleUse.XAxis))
                {
                    context.Unsupported(style.Scale.Logarithmic ? "Logarithmic scaling requires a numeric axis style."
                        : "Chart scale bounds require a numeric axis style.");
                }
            }
            if (unbound) { context.Unsupported("Unbound automatic chart styles are omitted."); }
        }

        PlotRectangle ReadPlotRectangle() => new(reader.GetAttribute("x", Svg), reader.GetAttribute("y", Svg),
            reader.GetAttribute("width", Svg), reader.GetAttribute("height", Svg));

        ChartManualLayout? ManualLayout(PlotRectangle rectangle, bool inner, bool position, bool size)
        {
            if (!position || !size)
            {
                if (position) { xml.Unsupported("Manual chart plot positioning requires a manual size. Automatic layout is used."); }
                if (size) { xml.Unsupported("Manual chart plot sizing requires a manual position. Automatic layout is used."); }
                return null;
            }
            if (Length(chartWidth, out var pageWidth) && Length(chartHeight, out var pageHeight)
                && Length(rectangle.X, out var x) && Length(rectangle.Y, out var y)
                && Length(rectangle.Width, out var width) && Length(rectangle.Height, out var height)
                && x >= 0 && y >= 0 && width > 0 && height > 0 && x + width <= pageWidth && y + height <= pageHeight)
            {
                return new(inner, (double)x / (double)pageWidth, (double)y / (double)pageHeight,
                    (double)width / (double)pageWidth, (double)height / (double)pageHeight);
            }
            xml.Unsupported("A manual chart plot requires a complete rectangle within the chart viewport. Automatic layout is used.");
            return null;

            bool Length(string? value, out decimal length)
                => OdfDrawingLength.TryReadValue(value, context, out length, "A chart layout length");
        }

        void BindWallPaint(ChartStyle style)
        {
            wallFill = style.NativeFill ??= ReadFill(style.Graphic.Fill);
            style.UsedBy |= StyleUse.Wall;
        }

        async Task PlotChildAsync()
        {
            if (stock && reader.NamespaceURI == Chart && reader.LocalName is
                "stock-gain-marker" or "stock-loss-marker" or "stock-range-line")
            {
                var wick = reader.LocalName == "stock-range-line";
                var gain = reader.LocalName == "stock-gain-marker";
                var style = BindStyle(wick ? StyleUse.StockWick : StyleUse.StockBody, "stock chart glyph");
                var paint = style?.Graphic ?? default;
                if (style?.IsGraphicOnly != true || (wick ? stockWick.HasValue : gain ? stockGain.HasValue : stockLoss.HasValue)
                    || paint.Stroke is not { Kind: null or "solid", Opacity: null } || paint.Stroke.Dash != default
                    || (wick ? paint.Fill != default || paint.Stroke.Color is null
                        : paint.Fill is not { Kind: null or "solid", Color: not null, Opacity: null })
                    || !xml.CheckAttributes((Chart, "style-name")))
                {
                    valid = false;
                    await OmitAsync(xml, "This stock chart glyph has no qualified native paint.").ConfigureAwait(false);
                    return;
                }
                var outline = ReadStroke(paint.Stroke, null, default);
                if (paint.Stroke.Width is not null && outline.Width is null) { valid = false; }
                if (wick) { stockWick = outline; }
                else
                {
                    var body = new ChartStockBody(ReadFill(paint.Fill), outline);
                    if (gain) { stockGain = body; }
                    else { stockLoss = body; }
                }
                await ChildrenAsync(xml, () =>
                {
                    valid = false;
                    return OmitAsync(xml, "This stock chart glyph property is omitted.");
                }).ConfigureAwait(false);
                return;
            }
            if (admitWall && xml.Is(Chart, "wall"))
            {
                const string unsupportedWall = "This plot-area element is omitted.";
                var name = reader.GetAttribute("style-name", Chart);
                var duplicate = wallSeen;
                wallSeen = true;
                if (duplicate && wallStyle is not null)
                {
                    wallStyle.UsedBy &= ~StyleUse.Wall;
                    wallStyle = null;
                    wallFill = default;
                    localLineWallDiagnostic = null;
                }
                if (duplicate || name is null || styles is null || !styles.TryGetValue(name, out var wall)
                    || !wall.IsSolidWallFillOnly || xml.FirstUnsupportedAttribute((Chart, "style-name")) is not null)
                {
                    await OmitAsync(xml, unsupportedWall).ConfigureAwait(false);
                    return;
                }
                var diagnostic = localLine ? xml.DescribeUnsupported(unsupportedWall) : null;
                var hasChildren = false;
                await ChildrenAsync(xml, () =>
                {
                    hasChildren = true;
                    return OmitAsync(xml, unsupportedWall);
                }).ConfigureAwait(false);
                if (!hasChildren)
                {
                    wallStyle = wall;
                    // A local line can still be omitted after its plot or literal table is read.
                    if (diagnostic is null) { BindWallPaint(wall); }
                    else { localLineWallDiagnostic = diagnostic; }
                }
                return;
            }
            if (xml.Is(Chart, "coordinate-region"))
            {
                if (coordinateRegion.HasValue) { context.Invalid("A chart element occurs more than once in its parent."); }
                xml.CheckAttributes((Svg, "x"), (Svg, "y"), (Svg, "width"), (Svg, "height"));
                coordinateRegion = ReadPlotRectangle();
                await xml.ConsumeEmptyAsync().ConfigureAwait(false);
                return;
            }
            if (xml.Is(Chart, "axis"))
            {
                var dimension = reader.GetAttribute("dimension", Chart);
                if (dimension is not ("x" or "y"))
                { valid = false; await OmitAsync(xml, "A non-Cartesian chart axis is unsupported.").ConfigureAwait(false); return; }
                var isX = dimension == "x";
                var primary = isX ? xAxis : yAxis;
                var name = reader.GetAttribute("name", Chart);
                var secondary = primary is not null;
                if (primary is not null)
                {
                    var other = isX ? secondaryXAxis : secondaryYAxis;
                    if (string.IsNullOrEmpty(name) || name == primary.Name || name == other?.Name)
                    { context.Invalid("A chart element occurs more than once in its parent."); }
                    var fixedStockAxis = stock && !isX && reader.GetAttribute("style-name", Chart) is { } styleName
                        && styles is not null && styles.TryGetValue(styleName, out var priceStyle)
                        && priceStyle.Scale is { Logarithmic: false, Minimum: not null, Maximum: not null }
                        && priceStyle is { Visible: not false, ShowLabels: not false, Reversed: not true,
                            Crossing.Kind: ChartCrossingKind.Automatic or ChartCrossingKind.Maximum };
                    var areaLineAxis = !isX && worksheetAreaLine && grouping == ChartGrouping.Standard
                        && SupportsAreaLineValueAxes(primary.Style, reader.GetAttribute("style-name", Chart));
                    if ((!bars || horizontalBars) && !fixedStockAxis && !worksheetSecondaryLine
                        && !(worksheetScatter && !isX) && !areaLineAxis || other is not null)
                    {
                        valid = false;
                        await OmitAsync(xml, "The chart has an unsupported additional axis.").ConfigureAwait(false);
                        return;
                    }
                    Admit(checked(256 + 2L * name.Length));
                }
                var axis = new ChartAxisSource(bars || radar || bubble || stock || worksheetSecondaryLine || worksheetScatter || worksheetAreaLine
                    ? name : null);
                if (secondary)
                {
                    if (isX) { secondaryXAxis = axis; } else { secondaryYAxis = axis; }
                }
                else if (isX) { xAxis = axis; }
                else { yAxis = axis; }
                var axisType = reader.GetAttribute("axis-type", Chart);
                if ((worksheetAreaLine || localAreaLine) && isX && reader.GetAttribute("axis-type", CalcChart) == "date")
                {
                    worksheetAreaLine = false;
                    localAreaLine = false;
                }
                var date = (stock || worksheetLine || worksheetDateColumn) && isX && !secondary && axisType is null or "auto"
                    && reader.GetAttribute("axis-type", CalcChart) == "date";
                if (date) { dateCategory = true; }
                if (axisType is not (null or "auto" or "text") || axisType == "text" && (numericX || !isX))
                {
                    if (!circular || isX) { valid = false; }
                    await OmitAsync(xml, "A non-category or nonnumeric chart axis is unsupported.").ConfigureAwait(false);
                    return;
                }
                var role = secondary ? isX ? StyleUse.SecondaryXAxis : StyleUse.SecondaryYAxis
                    : isX ? StyleUse.XAxis : StyleUse.YAxis;
                var style = BindStyle(role, "axis");
                if (circular)
                {
                    if (isX) { axis.Reversed = doughnut && style?.Reversed == true; }
                    else { clockwiseCircularSlices = style?.Reversed == true; }
                    if (!isX && !clockwiseCircularSlices && !chartLocal)
                    {
                        xml.Unsupported(style?.Reversed == false
                            ? "Counterclockwise circular slices have no native live mapping. Clockwise order is used."
                            : "A circular value axis requires an explicit clockwise direction.");
                    }
                }
                else
                {
                    axis.Style = style;
                    axis.Labels = AxisLabels(style);
                    axis.Reversed = style?.Reversed == true;
                }
                xml.CheckAttributes((Chart, "dimension"), (Chart, "name"), (Chart, "axis-type"), (Chart, "style-name"),
                    (CalcChart, date ? "axis-type" : ""));
                var dateScaleSeen = false;
                var axisTitleSeen = false;
                await ChildrenAsync(xml, async () =>
                {
                    if (!circular && xml.Is(Chart, "title"))
                    {
                        Once(ref axisTitleSeen);
                        if (radar) { await OmitAsync(xml, "Radar axis titles have no qualified mapping.").ConfigureAwait(false); }
                        else { axis.Title = await ReadTitleAsync(xml, sheet).ConfigureAwait(false); }
                    }
                    else if (isX && xml.Is(Chart, "categories"))
                    {
                        if (axis.CategoriesSeen) { context.Invalid("A chart element occurs more than once in its parent."); }
                        axis.CategoriesSeen = true;
                        if (scatter && !localScatter)
                        {
                            valid = false;
                            await OmitAsync(xml, "A scatter chart requires numeric X coordinates instead of categories.").ConfigureAwait(false);
                            return;
                        }
                        axis.Categories = Range(reader.GetAttribute("cell-range-address", Table), sheet, bars, requireDottedLocalRanges);
                        xml.CheckAttributes((Table, "cell-range-address"));
                        await ChildrenAsync(xml, () => OmitAsync(xml, "Chart categories must be a worksheet range.")).ConfigureAwait(false);
                    }
                    else if (date && xml.Is(CalcChart, "date-scale"))
                    {
                        Once(ref dateScaleSeen);
                        var unsupportedInterval = worksheetDateColumn
                            ? "A column date axis supports automatic spacing or positive whole-day, whole-month or whole-year intervals."
                            : "A line date axis supports automatic spacing or positive whole-day, whole-month or whole-year intervals.";
                        var baseTimeUnit = reader.GetAttribute("base-time-unit", Chart);
                        ChartDateIntervalUnit? baseUnit = baseTimeUnit switch
                        {
                            "days" => ChartDateIntervalUnit.Days,
                            "months" => ChartDateIntervalUnit.Months,
                            _ => null
                        };
                        if ((worksheetLine || worksheetDateColumn)
                            && TryReadDateInterval("major-interval-unit", "major-interval-value", out var major)
                            && TryReadDateInterval("minor-interval-unit", "minor-interval-value", out var minor)
                            && (major.HasValue || minor.HasValue)
                            && (baseTimeUnit is null || baseUnit is not null && worksheetCubicLine
                                && major?.Unit == baseUnit && minor is null
                                && blankMode == ChartBlankMode.Gap && axis.Style?.Scale is { Minimum: null, Maximum: null })
                            && xml.FirstUnsupportedAttribute((Chart, "major-interval-unit"), (Chart, "major-interval-value"),
                                (Chart, "minor-interval-unit"), (Chart, "minor-interval-value"), (Chart, "base-time-unit")) is null)
                        {
                            dateIntervals = new(major, minor, baseUnit);
                            await ChildrenAsync(xml, () =>
                            {
                                qualifiedDateIntervals = false;
                                return OmitAsync(xml, unsupportedInterval);
                            }).ConfigureAwait(false);
                        }
                        else if (!reader.IsEmptyElement || reader.HasAttributes)
                        {
                            qualifiedDateIntervals = false;
                            if (stock) { valid = false; }
                            await OmitAsync(xml, stock ? "A stock date axis requires automatic date intervals." : unsupportedInterval)
                                .ConfigureAwait(false);
                        }
                    }
                    else if (!circular && xml.Is(Chart, "grid") && reader.GetAttribute("class", Chart) is null or "major" or "minor")
                    {
                        var minor = reader.GetAttribute("class", Chart) == "minor";
                        var grids = axis.Gridlines;
                        if ((minor ? grids.Minor : grids.Major).HasValue) { context.Invalid("A chart grid is duplicated on one axis."); }
                        var style = BindStyle(StyleUse.Grid, "chart gridline");
                        var stroke = style is null ? default : style.NativeStroke ??= ReadStroke(style.Graphic.Stroke, null, default);
                        axis.Gridlines = minor ? grids with { Minor = stroke } : grids with { Major = stroke };
                        xml.CheckAttributes((Chart, "class"), (Chart, "style-name"));
                        await ChildrenAsync(xml, () => OmitAsync(xml, "Chart grid child content is unsupported.")).ConfigureAwait(false);
                    }
                    else { await OmitAsync(xml, "This chart axis setting is omitted.").ConfigureAwait(false); }
                }).ConfigureAwait(false);
                return;
            }
            if (!xml.Is(Chart, "series"))
            { await OmitAsync(xml, "This plot-area element is omitted.").ConfigureAwait(false); return; }
            var seriesClass = reader.GetAttribute("class", Chart);
            var seriesKind = seriesClass is null ? kind : Kind(reader, seriesClass);
            var overlay = seriesKind == SpreadsheetChartKind.Line && (bars || (worksheetAreaLine || localAreaLine) && series.Count > 0);
            if (bars && seriesKind != kind && !(overlay && localBars))
            {
                plainLegendPlot = false;
                CompleteLegendPaint(false);
            }
            var attachedAxis = reader.GetAttribute("attached-axis", Chart);
            var usesSecondaryAxis = attachedAxis is not null && attachedAxis == secondaryYAxis?.Name;
            var secondaryLine = worksheetSecondaryLine && secondaryYAxis is not null;
            var secondaryAreaLine = worksheetAreaLine && secondaryYAxis is not null;
            var secondaryScatter = worksheetScatter && secondaryYAxis is not null;
            var secondaryColumn = worksheetDateColumn && !horizontalBars && grouping == ChartGrouping.Standard
                && seriesKind == SpreadsheetChartKind.Bar && usesSecondaryAxis;
            var earlierSecondaryColumns = bars && secondarySeriesStart is not null && lineSeriesStart is null;
            var volume = stock && series.Count == 0 && seriesKind == SpreadsheetChartKind.Bar
                && secondaryYAxis is not null && attachedAxis is not null && attachedAxis == yAxis?.Name;
            var stockPrice = stock && hasStockVolume && seriesKind == kind && usesSecondaryAxis;
            // Calc writes circle series for ring charts. The enclosing plot makes them concentric rings.
            var compatibleSeries = volume || overlay || seriesKind == kind || (doughnut && seriesKind == SpreadsheetChartKind.Pie);
            if (!compatibleSeries || secondaryAreaLine && (series.Count == 0 ? attachedAxis != yAxis?.Name : !usesSecondaryAxis)
                || attachedAxis is not null && (!(bars || radar || bubble || stock || secondaryLine || secondaryScatter || secondaryAreaLine) ||
                attachedAxis == xAxis?.Name || attachedAxis == secondaryXAxis?.Name ||
                (usesSecondaryAxis ? !overlay && !stockPrice && !secondaryLine && !secondaryScatter && !secondaryColumn : attachedAxis != yAxis?.Name)))
            { valid = false; await OmitAsync(xml, "Mixed series and explicit alternate axes are unsupported.").ConfigureAwait(false); return; }
            if (secondaryColumn && series.Count == 0 || earlierSecondaryColumns && (overlay || !usesSecondaryAxis))
            {
                valid = false;
                await OmitAsync(xml, "Secondary-axis columns must follow the primary columns and use only column series.").ConfigureAwait(false);
                return;
            }
            if (overlay && (horizontalBars || grouping == ChartGrouping.PercentStacked || series.Count == 0)
                || !overlay && lineSeriesStart.HasValue)
            {
                valid = false;
                await OmitAsync(xml, area ? "An area and line chart requires the area before the line."
                    : "A column and line chart requires clustered or stacked columns followed by lines.").ConfigureAwait(false);
                return;
            }
            if (secondaryLine && usesSecondaryAxis && series.Count == 0)
            {
                valid = false;
                await OmitAsync(xml, "A secondary line axis requires at least one preceding primary series.").ConfigureAwait(false);
                return;
            }
            if ((overlay || secondaryLine) && !usesSecondaryAxis && secondarySeriesStart.HasValue)
            {
                valid = false;
                await OmitAsync(xml, "Secondary-axis lines must follow the primary-axis series.").ConfigureAwait(false);
                return;
            }
            if (stock && !volume && (series.Count == (hasStockVolume ? 5 : 4)
                || hasStockVolume && !stockPrice || reader.GetAttribute("style-name", Chart) is not null))
            {
                valid = false;
                await OmitAsync(xml, "This stock chart series is outside the four unstyled worksheet roles.").ConfigureAwait(false);
                return;
            }
            var seriesStyle = BindStyle(volume ? StyleUse.StockVolume : overlay ? StyleUse.OverlaySeries : StyleUse.Series, "chart series");
            if (volume)
            {
                hasStockVolume = true;
                var graphic = seriesStyle?.Graphic ?? default;
                if (seriesStyle is null || seriesStyle.LinkNumberFormat == false || seriesStyle.DataLabel != default
                    || seriesStyle.PercentageDataStyle is not null
                    || graphic.Stroke != new StrokeStyle("none", null, null, null)
                    || graphic.Fill is not { Kind: null or "solid", Color: not null, Opacity: null })
                { valid = false; xml.Unsupported("This stock chart's volume series requires an opaque column fill without an outline."); }
            }
            var dataLabel = volume ? plotLabel : BindDataLabel(seriesStyle).Inherit(plotLabel);
            var bubblePointCaption = false;
            // A series flag takes precedence over the legacy scatter plot default and graphic stroke visibility.
            var lineVisibility = connected || overlay ? seriesStyle?.Lines ?? (hideScatterLines ? false : null) : null;
            var dash = localLine && grouping == ChartGrouping.Standard || localBars && overlay && HasQualifiedLocalOverlayDash(seriesStyle)
                ? seriesStyle?.Graphic.Stroke.Dash ?? default : default;
            var markerStyle = (seriesStyle?.Marker ?? default).Inherit(plotMarker);
            var radarMarkerColor = seriesStyle?.Marker == markerStyle ? LocalRadarMarkerColor(seriesStyle) : null;
            var stroke = seriesStyle is null ? new ChartStroke(null, null, null, lineVisibility)
                : radarMarkerColor is not null && seriesStyle.Graphic.Stroke.Kind == "none"
                    ? ReadStroke(seriesStyle.Graphic.Stroke with { Color = null }, null, default)
                : lineVisibility.HasValue || dash != default ? ReadStroke(seriesStyle.Graphic.Stroke, lineVisibility, dash)
                : seriesStyle.NativeStroke ??= ReadStroke(seriesStyle.Graphic.Stroke, null, default);
            var fill = seriesStyle is null || overlay || !supportsSeriesFill && !volume ? default : seriesStyle.NativeFill ??= ReadFill(seriesStyle.Graphic.Fill);
            var supportsTrendlinesAndValueErrors = overlay || scatter || (line || bars) && grouping == ChartGrouping.Standard;
            if (localRadar && markerStyle.Kind is not (null or MarkerKind.None) && radarMarkerColor is null) { valid = false; }
            var seriesSupportsMarkers = supportsMarkers || overlay;
            var overlayMarkerColor = overlay && seriesStyle?.Marker == markerStyle ? LocalOverlayMarkerColor(seriesStyle) : null;
            var marker = seriesSupportsMarkers ? ResolveMarker(markerStyle, series.Count, radarMarkerColor ?? overlayMarkerColor ?? stroke.Color) : default;
            if (localBars && overlay && marker.Symbol is not null
                && (overlayMarkerColor is null || stroke is not { Width: > 0, Visible: not false }))
            { valid = false; }
            if (localScatter)
            {
                var graphic = seriesStyle?.Graphic ?? default;
                var supportsMarker = HasSupportedLocalMarker(markerStyle) && (markerStyle.Kind == MarkerKind.None
                    || graphic.Fill is { Kind: null or "solid", Opacity: null }
                    && (graphic.Fill.Color is null || OdfLexical.TryRgbColor(graphic.Fill.Color, out var fillColor)
                        && string.Equals(stroke.Color, fillColor, StringComparison.OrdinalIgnoreCase)));
                var supportsStroke = stroke is { Color: not null, Width: > 0, Opacity: null }
                    && (stroke.Visible == false ? markerStyle.Kind != MarkerKind.None && graphic.Stroke.Kind == "none"
                        : graphic.Stroke.Kind is null or "solid");
                if (!supportsMarker || !supportsStroke) { valid = false; }
            }
            if (localLine && (!HasSupportedLocalMarker(markerStyle) || stroke is not
                { Color: not null, Width: > 0, Opacity: null, Visible: not false }
                || dash == default && seriesStyle?.Graphic.Stroke.Kind is not (null or "solid")))
            { valid = false; }
            var values = Range(reader.GetAttribute("values-cell-range-address", Chart), sheet, false, requireDottedLocalRanges);
            var labelText = reader.GetAttribute("label-cell-address", Chart);
            var label = labelText is null ? null : Range(labelText, sheet);
            var domainCount = 0;
            var dataLabelSeen = false;
            var xErrorSeen = false;
            var yErrorSeen = false;
            ChartStyle? xError = null, yError = null;
            ChartRange? domain = null, bubbleY = null;
            List<ChartPointRun>? points = null;
            List<ChartTrendline>? trendlines = null;
            var pointIndex = 0;
            xml.CheckAttributes((Chart, "class"), (Chart, "values-cell-range-address"), (Chart, "label-cell-address"), (Chart, "style-name"),
                (Chart, "attached-axis"));
            await ChildrenAsync(xml, async () =>
            {
                if (xml.Is(Chart, "domain") && numericX)
                {
                    if (++domainCount > (bubble ? 2 : 1)) { context.Invalid("A chart element occurs more than once in its parent."); }
                    var source = Range(reader.GetAttribute("cell-range-address", Table), sheet, false, localScatter || localBubble);
                    // ODF puts the bubble Y domain before X and stores the sizes as series values.
                    if (bubble && domainCount == 1) { bubbleY = source; }
                    else { domain = source; }
                    xml.CheckAttributes((Table, "cell-range-address"));
                    await ChildrenAsync(xml, async () =>
                    {
                        valid = false;
                        await OmitAsync(xml, bubble ? "A bubble chart domain must be a worksheet range."
                            : "A scatter chart domain must be a worksheet range.").ConfigureAwait(false);
                    }).ConfigureAwait(false);
                }
                else if (xml.Is(Chart, "regression-curve"))
                {
                    var style = BindStyle(StyleUse.Trendline, "chart regression curve");
                    var trendline = await ReadTrendlineAsync(xml, style, supportsTrendlinesAndValueErrors, scatter, values?.Count ?? 0).ConfigureAwait(false);
                    if (trendline is not { } native) { return; }
                    if (trendlines?.Count == 32000)
                    { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A chart series exceeds the native 32000-trendline limit."); }
                    var line = style is null ? default : style.NativeStroke ??= ReadStroke(style.Graphic.Stroke, null, default);
                    if (style is { TrendlineNameRetained: false } && native.Name is { } name)
                    {
                        Admit(32 + name.Length * 2L);
                        style.TrendlineNameRetained = true;
                    }
                    AddRecord(ref trendlines, native with { Stroke = line }, 160);
                }
                else if (xml.Is(Chart, "error-indicator"))
                {
                    var axis = reader.GetAttribute("dimension", Chart)?.Trim();
                    var style = BindStyle(StyleUse.ErrorBar, "chart error indicator");
                    xml.CheckAttributes((Chart, "dimension"), (Chart, "style-name"));
                    if (axis is "x" or "y")
                    {
                        ref var seen = ref (axis == "x" ? ref xErrorSeen : ref yErrorSeen);
                        if (seen) { xml.Unsupported("Multiple chart error indicators specify the same axis. The first setting is used."); }
                        else if (axis == "x") { xError = style; }
                        else { yError = style; }
                        seen = true;
                    }
                    else if (axis == "z") { xml.Unsupported("Z-axis error indicators are omitted in a two-dimensional chart."); }
                    else { context.Invalid("A chart error indicator dimension must be x, y or z."); }
                    await xml.ConsumeEmptyAsync().ConfigureAwait(false);
                }
                else if (xml.Is(Chart, "data-point"))
                {
                    var count = OdsTextTokens.Repetitions(reader.GetAttribute("repeated", Chart), int.MaxValue, context);
                    var withinRange = Math.Min(count, (values?.Count ?? 0) - pointIndex);
                    var pointStyle = BindStyle(overlay ? StyleUse.OverlayPoint : StyleUse.Point, "chart data point");
                    var pointLabel = BindDataLabel(pointStyle);
                    var manualOffset = ReadLabelOffset();
                    xml.CheckAttributes((Chart, "repeated"), (Chart, "style-name"), (Loext, "custom-label-pos-x"), (Loext, "custom-label-pos-y"));
                    var pointLabelSeen = false;
                    await ChildrenAsync(xml, async () =>
                    {
                        if (!xml.Is(Chart, "data-label"))
                        { await OmitAsync(xml, "Chart data-point properties are omitted.").ConfigureAwait(false); return; }
                        Once(ref pointLabelSeen);
                        pointLabel = (await ReadDataLabelAsync(withinRange > 0).ConfigureAwait(false)).Inherit(pointLabel);
                    }).ConfigureAwait(false);
                    AddPointStyle(pointStyle, pointLabel with { ManualOffset = manualOffset }, count, withinRange);
                    pointIndex += withinRange;
                }
                else if (xml.Is(Chart, "data-label"))
                {
                    Once(ref dataLabelSeen);
                    dataLabel = (await ReadDataLabelAsync(true).ConfigureAwait(false)).Inherit(dataLabel);
                }
                else
                {
                    if (xml.Is(Chart, "domain")) { valid = false; }
                    await OmitAsync(xml, "This chart series feature is omitted.").ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
            // A series that omits a domain inherits the first definition for that dimension.
            var xCoordinates = domainCount >= (bubble ? 2 : 1) ? domain : sharedDomain;
            if (scatter && xCoordinates is null) { valid = false; return; }
            sharedDomain ??= domain;
            if (values is not { } range || labelText is not null && label is not { Count: 1 }) { valid = false; return; }
            ChartRange? bubbleSizes = null;
            if (bubble)
            {
                var yCoordinates = domainCount > 0 ? bubbleY : sharedBubbleY;
                if (yCoordinates is not { } y || xCoordinates is not { } x || y.Count != range.Count || x.Count != range.Count)
                {
                    valid = false;
                    return;
                }
                sharedBubbleY ??= bubbleY;
                bubbleSizes = range;
                range = y;
                var keepsSeriesName = (worksheetLinked || localBubble) && label.HasValue && !bubblePointCaption
                    && seriesStyle?.DataLabel.Fields == ChartLabelFields.Series
                    && dataLabel is { Fields: ChartLabelFields.Series, Text: null, Position: null or "t" or "ctr" };
                if (!keepsSeriesName)
                {
                    ReportBubbleLabelLoss(dataLabel);
                    dataLabel = default;
                }
                else if (localBubble && dataLabel.Position is null)
                { dataLabel = dataLabel with { Position = "t" }; }
            }
            if (stock && (dataLabel != default || points is not null)) { valid = false; }
            CheckLabelFormat(dataLabel);
            if (points is not null)
            {
                foreach (var point in points)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var labelOverride = point.DataLabel.Inherit(dataLabel);
                    if (labelOverride.Numbers != dataLabel.Numbers || labelOverride.Formats != dataLabel.Formats)
                    { CheckLabelFormat(labelOverride); }
                }
            }
            if (series.Count == 255)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A chart exceeds the native 255-series limit."); }
            var xBar = ErrorBar(xError, scatter, xCoordinates?.Count ?? 0);
            var yBar = ErrorBar(yError, supportsTrendlinesAndValueErrors, range.Count);
            Admit(512);
            if (overlay) { lineSeriesStart ??= series.Count; }
            if (usesSecondaryAxis) { secondarySeriesStart ??= series.Count; }
            series.Add(new(range, label, xCoordinates)
            {
                BubbleSizes = bubbleSizes, Stroke = stroke, Fill = fill, SliceOffset = circular ? seriesStyle?.SliceOffset : null, Points = points,
                DataLabel = dataLabel, Marker = marker, Trendlines = trendlines, XErrorBar = xBar, YErrorBar = yBar
            });

            ChartErrorBar? ErrorBar(ChartStyle? style, bool axisAllowed, int count)
            {
                var line = style is null ? default : style.NativeStroke ??= ReadStroke(style.Graphic.Stroke, null, default);
                return ResolveErrorBar(xml, style, sheet, axisAllowed, count, line);
            }

            void AddPointStyle(ChartStyle? style, ChartDataLabel pointLabel, int count, int withinRange)
            {
                if (bubble)
                {
                    bubblePointCaption |= withinRange > 0 && pointLabel.HasCaptionSettings;
                    ReportBubbleLabelLoss(pointLabel);
                    return;
                }
                var area = !circular || style is null ? default : style.NativeFill ??= ReadFill(style.Graphic.Fill);
                var outline = !circular || style is null ? default : style.NativeStroke ??= ReadStroke(style.Graphic.Stroke, null, default);
                var offset = circular ? style?.SliceOffset : null;
                var localOverlay = localBars && overlay;
                var inheritsMarkerPaint = pointLabel == default && style is { Graphic: var pointPaint, Marker.Kind: MarkerKind.Named }
                    && pointPaint == default && HasSupportedLocalMarker(style.Marker)
                    && ((localLine || localScatter) && (count == 1 || withinRange == count)
                        && style.Marker.Name is ("square" or "diamond" or "circle")
                        || localOverlay && count == 1 && withinRange == 1 && overlayMarkerColor is not null
                        && style.Marker.Name is ("square" or "diamond"));
                if (localOverlay && style is { Marker: var overlayPointMarker }
                    && overlayPointMarker != default && !inheritsMarkerPaint) { valid = false; }
                var pointMarker = seriesSupportsMarkers && style is not null ? ReadPointMarker(style, inheritsMarkerPaint) : null;
                if (area == default && outline == default && offset is null && pointLabel == default && pointMarker is null) { return; }
                if (withinRange < count) { xml.Unsupported("Chart point styles outside the worksheet value range are omitted."); }
                if (withinRange == 0) { return; }
                if (area.Visible is null && fill.Visible == false && (area.Color is not null || area.Opacity.HasValue))
                { xml.Unsupported("A chart point inheriting no fill cannot retain its own fill color or opacity."); }
                if (outline.Visible is null && stroke.Visible == false && (outline.Color is not null || outline.Opacity.HasValue))
                { xml.Unsupported("A chart point inheriting no stroke cannot retain its own stroke color or opacity."); }
                AddRecord(ref points, new ChartPointRun(pointIndex, withinRange, area, outline, offset)
                { DataLabel = pointLabel, Marker = pointMarker, MarkerInheritsSeriesPaint = inheritsMarkerPaint }, 256);
            }

            void ReportBubbleLabelLoss(ChartDataLabel caption)
            {
                if (caption.DisplayFields != ChartLabelFields.None || caption.Text is not null)
                { xml.Unsupported("Bubble chart data labels are omitted."); }
            }

            ChartMarker? ReadPointMarker(ChartStyle style, bool retainsExplicitGeometry)
            {
                var effectiveStyle = style.Marker.Inherit(markerStyle);
                var point = effectiveStyle == markerStyle ? marker : ResolveMarker(effectiveStyle, series.Count, stroke.Color);
                if (point.Symbol is not null && style.Graphic.Stroke.Color is { } sourceColor)
                {
                    if (!OdfLexical.TryRgbColor(sourceColor, out var color))
                    { context.Invalid("A chart marker color requires an RGB value."); }
                    style.MarkerPointColorUsed = true;
                    point = point with { Color = color };
                }
                return point == marker && !retainsExplicitGeometry ? null : point;
            }

            void CheckLabelFormat(ChartDataLabel caption)
            {
                if (caption.Numbers == (ChartLabelFields.Value | ChartLabelFields.Percent)
                    && (caption.Formats.Value is not null || caption.Formats.Percent is not null || caption.Formats.SourceLinked == false))
                { xml.Unsupported("A chart data label showing both value and percentage cannot preserve its number formatting. Both captions use default formats."); }
            }
        }
    }

    private ChartRange? Range(string? source, string sheet) => Range(source, sheet, false, false);

    private ChartRange? Range(string? source, string sheet, bool allowRectangle, bool requireDottedEnd)
    {
        if (string.IsNullOrWhiteSpace(source)) { return null; }
        Grow(checked(192 + source.Length * 8L));
        var text = source.AsSpan().Trim();
        var quote = false;
        var separator = -1;
        for (var i = 0; i < text.Length; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (text[i] == '\'') { quote = !quote; }
            else if (!quote && text[i] == ':')
            {
                if (separator >= 0) { return null; }
                separator = i;
            }
            else if (!quote && char.IsWhiteSpace(text[i])) { return null; }
        }
        // Calc can read a bare second endpoint as the entire local table and switch to row series.
        if (requireDottedEnd && separator >= 0 && !text[(separator + 1)..].StartsWith(".", StringComparison.Ordinal)) { return null; }
        var first = OdfCellAddress.ReadQualifiedReference(separator < 0 ? text : text[..separator], sheet, context, out var firstSheet);
        var lastSheet = firstSheet;
        var last = separator < 0 ? first : OdfCellAddress.ReadQualifiedReference(text[(separator + 1)..], firstSheet, context, out lastSheet);
        if (first is not { } a || last is not { } b || !string.Equals(firstSheet, lastSheet, StringComparison.OrdinalIgnoreCase)
            || a.Row > b.Row || a.Column > b.Column || !allowRectangle && a.Row != b.Row && a.Column != b.Column
            || firstSheet.Length > 31 || firstSheet.AsSpan().IndexOfAny("[]:*?/\\") >= 0)
        { return null; }
        Admit(checked(192 + firstSheet.Length * 8L));
        return new(firstSheet, a, b);
    }

    private async Task<ChartTitle?> ReadTitleAsync(XmlPart xml, string sheet)
    {
        var address = xml.Reader.GetAttribute("cell-range", Table);
        var source = Range(address, sheet);
        if (address is not null && source is not { Count: 1 })
        {
            await OmitAsync(xml, "A chart title binding requires a single worksheet cell. The title is omitted.").ConfigureAwait(false);
            return null;
        }
        xml.CheckAttributes((Table, "cell-range"));
        var text = await ReadChartParagraphAsync(xml, "title", true).ConfigureAwait(false);
        if (text is null && source is null) { return null; }
        Admit(128);
        return new(text, source);
    }

    private async Task<string?> ReadChartParagraphAsync(XmlPart xml, string role, bool retain)
    {
        long scratchBytes = 0;
        var text = await ReadChartParagraphAsync(xml, role, additional =>
        {
            scratchBytes = checked(scratchBytes + additional);
            Grow(scratchBytes);
        }).ConfigureAwait(false);
        if (retain && text is not null) { Admit(scratchBytes); }
        return text;
    }

    private async Task<string?> ReadChartParagraphAsync(XmlPart xml, string role, Action<long> admit)
    {
        string? text = null;
        await ChildrenAsync(xml, async () =>
        {
            if (!xml.Is(OdfPackage.Text, "p") || text is not null)
            { await OmitAsync(xml, "Only a single chart " + role + " paragraph is supported.").ConfigureAwait(false); return; }
            text = await ReadParagraphTextAsync(xml, role, admit).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return text;
    }

    private async Task<string> ReadParagraphTextAsync(XmlPart xml, string role, Action<long> admit)
    {
        xml.CheckAttributes();
        var output = new StringBuilder();
        if (!xml.Reader.IsEmptyElement)
        {
            var depth = xml.Reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(OdfPackage.Text, "span")) { xml.CheckAttributes(); }
                else if (xml.Is(OdfPackage.Text, "s"))
                {
                    var spaces = OdsTextTokens.Repetitions(xml.Reader.GetAttribute("c", OdfPackage.Text),
                        Array.MaxLength - output.Length, context);
                    xml.CheckAttributes((OdfPackage.Text, "c"));
                    await xml.ConsumeEmptyAsync().ConfigureAwait(false);
                    admit(spaces * 8L);
                    output.Append(' ', spaces);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { await OmitAsync(xml, "Rich chart " + role + " content is omitted.").ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        admit(count * 8L);
                        output.Append(xml.TextChunk(count));
                    }
                }
            }
        }
        return output.ToString();
    }

    private async Task ChildrenAsync(XmlPart xml, Func<Task> read)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element) { await read().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            { context.Invalid("Unexpected text within a chart element."); }
        }
    }

    private static SpreadsheetChartKind? Kind(XmlReader reader, string? value)
    {
        if (value is null) { return null; }
        var split = value.IndexOf(':');
        if (reader.LookupNamespace(split < 0 ? "" : value[..split]) != Chart) { return null; }
        return value.AsSpan(split + 1) switch
        {
            "bar" => SpreadsheetChartKind.Bar,
            "line" => SpreadsheetChartKind.Line,
            "area" => SpreadsheetChartKind.Area,
            "scatter" => SpreadsheetChartKind.Scatter,
            "bubble" => SpreadsheetChartKind.Bubble,
            "stock" => SpreadsheetChartKind.Stock,
            "radar" => SpreadsheetChartKind.Radar,
            "filled-radar" => SpreadsheetChartKind.FilledRadar,
            "circle" => SpreadsheetChartKind.Pie,
            "ring" => SpreadsheetChartKind.Doughnut,
            _ => null
        };
    }

    private static async Task OmitAsync(XmlPart xml, string message)
    {
        xml.Unsupported(message);
        await xml.SkipElementAsync().ConfigureAwait(false);
    }

    private void Once(ref bool seen)
    {
        if (seen) { context.Invalid("A chart element occurs more than once in its parent."); }
        seen = true;
    }

    private void Admit(long additional)
    {
        retainedBytes = checked(retainedBytes + additional);
        Grow(0);
    }

    private void AddRecord<T>(ref List<T>? items, T item, long slotBytes) where T : struct
    {
        items ??= [];
        if (items.Count == items.Capacity)
        {
            var previous = items.Capacity;
            var capacity = previous == 0 ? 4 : checked(previous * 2);
            // The existing array stays admitted while its replacement is allocated and copied.
            Grow(checked(capacity * slotBytes));
            items.Capacity = capacity;
            retainedBytes = checked(retainedBytes + (capacity - previous) * slotBytes);
        }
        items.Add(item);
    }

    private void Grow(long scratchBytes) => context.Grow(memory, checked(65536 + frameBytes + retainedBytes + scratchBytes));
}
