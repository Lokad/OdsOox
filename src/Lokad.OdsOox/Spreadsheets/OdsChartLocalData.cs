using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct ChartLocalCell(string? Text, bool Numeric);

internal sealed record ChartLocalData(string TableName, IReadOnlyList<ChartLocalCell> Cells, int Rows, int Columns)
{
    public bool SeriesByRows { get; set; }
    public int PointCount => (SeriesByRows ? Columns : Rows) - 1;
    public int SeriesCount => (SeriesByRows ? Rows : Columns) - 1;

    // Index 1 is the header in each logical dimension.
    public ChartLocalCell SeriesCell(int point, int series)
    {
        var (row, column) = SeriesByRows ? (series, point) : (point, series);
        return Cells[(row - 1) * Columns + column - 1];
    }

    public bool MatchesRange(ChartRange cells, int seriesIndex, int first, int last) =>
        string.Equals(cells.Sheet, TableName, StringComparison.Ordinal)
        && (SeriesByRows
            ? cells.First.Row == seriesIndex && cells.Last.Row == seriesIndex && cells.First.Column == first && cells.Last.Column == last
            : cells.First.Column == seriesIndex && cells.Last.Column == seriesIndex && cells.First.Row == first && cells.Last.Row == last);
}

internal sealed partial class OdsChartReader
{
    private async Task<ChartLocalData?> ReadLocalDataAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        var name = reader.GetAttribute("name", Table);
        var valid = !string.IsNullOrEmpty(name) && xml.FirstUnsupportedAttribute((Table, "name")) is null;
        List<ChartLocalCell>? cells = null;
        int rows = 0, columns = 0, declarations = 0;
        await ChildrenAsync(xml, async () =>
        {
            if (xml.Is(Table, "table-column")) { await ColumnAsync().ConfigureAwait(false); }
            else if (xml.Is(Table, "table-row")) { await RowAsync().ConfigureAwait(false); }
            else if (xml.Is(Table, "table-header-columns") || xml.Is(Table, "table-columns"))
            {
                if (xml.FirstUnsupportedAttribute() is not null) { valid = false; }
                await ChildrenAsync(xml, ColumnAsync).ConfigureAwait(false);
            }
            else if (xml.Is(Table, "table-header-rows") || xml.Is(Table, "table-rows"))
            {
                if (xml.FirstUnsupportedAttribute() is not null) { valid = false; }
                await ChildrenAsync(xml, RowAsync).ConfigureAwait(false);
            }
            else { await RejectAsync().ConfigureAwait(false); }
        }).ConfigureAwait(false);
        if (!valid || name is null || cells is null || rows < 2 || columns < 2 || declarations != 0 && declarations != columns)
        { return null; }
        Admit(128 + name.Length * 2L);
        return new(name, cells, rows, columns);

        async Task ColumnAsync()
        {
            if (!xml.Is(Table, "table-column") || rows != 0
                || xml.FirstUnsupportedAttribute((Table, "number-columns-repeated")) is not null)
            { await RejectAsync().ConfigureAwait(false); return; }
            declarations += OdsTextTokens.Repetitions(reader.GetAttribute("number-columns-repeated", Table), SheetGeometry.MaxColumns, context);
            if (declarations > SheetGeometry.MaxColumns) { Limit(); }
            await ChildrenAsync(xml, RejectAsync).ConfigureAwait(false);
        }

        async Task RowAsync()
        {
            if (!xml.Is(Table, "table-row") || xml.FirstUnsupportedAttribute() is not null)
            { await RejectAsync().ConfigureAwait(false); return; }
            if (++rows > SheetGeometry.MaxRows) { Limit(); }
            var width = 0;
            await ChildrenAsync(xml, async () =>
            {
                if (!valid || !xml.Is(Table, "table-cell"))
                { await RejectAsync().ConfigureAwait(false); return; }
                if (++width > SheetGeometry.MaxColumns) { Limit(); }
                var cell = await ReadCellAsync().ConfigureAwait(false);
                if (cell is { } value) { AddRecord(ref cells, value, 24); }
                else { valid = false; }
            }).ConfigureAwait(false);
            if (rows == 1) { columns = width; }
            else if (columns != width) { valid = false; }
        }

        async Task<ChartLocalCell?> ReadCellAsync()
        {
            var type = reader.GetAttribute("value-type", Office);
            var number = reader.GetAttribute("value", Office);
            var explicitText = reader.GetAttribute("string-value", Office);
            if (type is not (null or "string" or "float")
                || xml.FirstUnsupportedAttribute((Office, "value-type"), (Office, "value"), (Office, "string-value")) is not null)
            { await RejectAsync().ConfigureAwait(false); return null; }
            string? text = null;
            await ChildrenAsync(xml, async () =>
            {
                if (!xml.Is(OdfPackage.Text, "p") || text is not null || xml.FirstUnsupportedAttribute() is not null)
                { await RejectAsync().ConfigureAwait(false); return; }
                text = await PlainParagraphAsync().ConfigureAwait(false);
            }).ConfigureAwait(false);
            if (!valid) { return null; }
            if (type == "float")
            {
                if (number == "NaN" && explicitText is null && text == "NaN")
                {
                    // Calc serializes an empty numeric chart slot as NaN.
                    Admit(32);
                    return new(null, true);
                }
                if (number is null || explicitText is not null || text is not null && text != number
                    || number.AsSpan().IndexOfAnyExcept("0123456789+-.eE") >= 0
                    || !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                { return null; }
                Admit(32 + number.Length * 2L);
                return new(number, true);
            }
            if (number is not null || explicitText is not null && text is not null && explicitText != text) { return null; }
            text ??= explicitText;
            if (type is null && !string.IsNullOrEmpty(text) || text is not null && !KeepsLiteralText(text.AsSpan())) { return null; }
            Admit(32 + (text?.Length ?? 0) * 2L);
            return new(string.IsNullOrEmpty(text) ? null : text, false);
        }

        async Task<string> PlainParagraphAsync()
        {
            if (reader.IsEmptyElement) { return ""; }
            var depth = reader.Depth;
            var output = new StringBuilder();
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                if (reader.NodeType == XmlNodeType.Element) { await RejectAsync().ConfigureAwait(false); }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        if (count > 32_767 - output.Length) { Limit(); }
                        Grow(128 + (output.Length + count) * 8L);
                        output.Append(xml.TextChunk(count));
                    }
                }
            }
            var text = output.ToString();
            if (text.AsSpan().IndexOfAny('\t', '\r', '\n') >= 0 || text.Length != text.Trim(' ').Length
                || text.Contains("  ", StringComparison.Ordinal))
            { valid = false; }
            return text;
        }

        async Task RejectAsync()
        {
            valid = false;
            await xml.SkipElementAsync().ConfigureAwait(false);
        }

        void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
            "The chart-local table exceeds native cell bounds.");

        static bool KeepsLiteralText(ReadOnlySpan<char> text)
        {
            if (text.Length > 32_767 || text.IndexOfAny('\t', '\r', '\n') >= 0) { return false; }
            // Calc displays chart ST_Xstring escapes literally.
            for (var index = text.IndexOf('_'); index >= 0; index = text.IndexOf('_'))
            {
                if (XlsxWriter.LooksLikeTextEscape(text[index..])) { return false; }
                text = text[(index + 1)..];
            }
            return true;
        }
    }

    private enum LocalGapPolicy { None, SingleInterior, AnywhereWithAtMostTwoEmptySeries, Anywhere }

    private bool MatchesLocalData(ChartLocalData data, ChartRange? categories, IReadOnlyList<ChartSeries> series,
        bool nonnegativeValues, LocalGapPolicy gaps, int? onlyInteriorGapSeries)
    {
        var lastPoint = data.PointCount + 1;
        if (series.Count != data.SeriesCount || data.SeriesCell(1, 1) != default || categories is not { } range
            || !data.MatchesRange(range, 1, 2, lastPoint)) { return false; }
        for (var point = 2; point <= lastPoint; point++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (data.SeriesCell(point, 1) is not { Text: not null, Numeric: false }) { return false; }
        }
        var interiorGapSeen = false;
        var emptySeriesCount = 0;
        for (var i = 0; i < series.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var value = series[i];
            var seriesIndex = i + 2;
            if (value.Label is not { } label || !data.MatchesRange(label, seriesIndex, 1, 1) || !data.MatchesRange(value.Values, seriesIndex, 2, lastPoint)
                || data.SeriesCell(1, seriesIndex) is not { Text: not null, Numeric: false } || value.XCoordinates is not null
                || value.BubbleSizes is not null || value.DataLabel.HasCaptionSettings || value.XErrorBar is not null
                || value.YErrorBar is not null || value.Trendlines is not null)
            { return false; }
            foreach (var point in value.Points ?? [])
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (point.DataLabel.HasCaptionSettings) { return false; }
            }
            var hasValue = false;
            for (var point = 2; point <= lastPoint; point++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var cell = data.SeriesCell(point, seriesIndex);
                if (!cell.Numeric || nonnegativeValues && cell.Text is { } number && number.StartsWith('-')) { return false; }
                if (cell.Text is not null)
                {
                    hasValue = true;
                    continue;
                }
                if (gaps is LocalGapPolicy.Anywhere or LocalGapPolicy.AnywhereWithAtMostTwoEmptySeries) { continue; }
                if (gaps == LocalGapPolicy.None || interiorGapSeen
                    || point == 2 || point == lastPoint
                    || onlyInteriorGapSeries.HasValue && onlyInteriorGapSeries.Value != i) { return false; }
                interiorGapSeen = true;
            }
            if (gaps == LocalGapPolicy.AnywhereWithAtMostTwoEmptySeries && !hasValue)
            {
                emptySeriesCount++;
                if (emptySeriesCount > 2 || emptySeriesCount == series.Count) { return false; }
            }
        }
        return true;
    }

    private bool MatchesLocalScatterData(ChartLocalData data, ChartRange? categories, IReadOnlyList<ChartSeries> series,
        ChartBlankMode? explicitBlankMode)
    {
        var lastPoint = data.PointCount + 1;
        if (data.SeriesCount != 2 * series.Count || data.SeriesCell(1, 1) != default
            || categories is not { } labels || !data.MatchesRange(labels, 1, 2, lastPoint)) { return false; }
        // Calc writes generated point numbers and X headings that scatter plots do not display.
        for (var point = 2; point <= lastPoint; point++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var cell = data.SeriesCell(point, 1);
            if (cell.Numeric || !IsGeneratedLocalIndex(cell.Text, point - 1)) { return false; }
        }
        var allowMissingPoints = explicitBlankMode.HasValue;
        for (var i = 0; i < series.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var value = series[i];
            var xIndex = 2 * i + 2;
            var yIndex = xIndex + 1;
            if (value.XCoordinates is not { } x || !data.MatchesRange(x, xIndex, 2, lastPoint)
                || !data.MatchesRange(value.Values, yIndex, 2, lastPoint)
                || value.Label is not { } label || !data.MatchesRange(label, yIndex, 1, 1)
                || data.SeriesCell(1, yIndex) is not { Text: not null, Numeric: false }
                || data.SeriesCell(1, xIndex) is not { Text: { } heading, Numeric: false }
                || !heading.StartsWith("Series", StringComparison.Ordinal) || !IsGeneratedLocalIndex(heading.AsSpan(6), xIndex - 1)
                || value.DataLabel.HasCaptionSettings
                || value.Points?.Any(point => !point.MarkerInheritsSeriesPaint) == true
                || value.XErrorBar is not null || value.YErrorBar is not null || value.Trendlines is not null)
            { return false; }
            var hasCompletePoint = false;
            for (var point = 2; point <= lastPoint; point++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var xCell = data.SeriesCell(point, xIndex);
                var yCell = data.SeriesCell(point, yIndex);
                var complete = xCell.Text is not null && yCell.Text is not null;
                if (!xCell.Numeric || !yCell.Numeric || !complete && !allowMissingPoints) { return false; }
                hasCompletePoint |= complete;
            }
            if (!hasCompletePoint) { return false; }
        }
        return true;
    }

    private bool MatchesLocalBubbleData(ChartLocalData data, ChartRange? categories, IReadOnlyList<ChartSeries> series)
    {
        var lastPoint = data.PointCount + 1;
        if (data.SeriesByRows || data.SeriesCount != 3 * series.Count || data.SeriesCell(1, 1) != default
            || categories is { } labels && !data.MatchesRange(labels, 1, 2, lastPoint)) { return false; }
        var emptyYSeries = -1;
        // Calc generates the row numbers and separate X and Y headings. The size column supplies the series title.
        for (var point = 2; point <= lastPoint; point++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var cell = data.SeriesCell(point, 1);
            if (cell.Numeric || !IsGeneratedLocalIndex(cell.Text, point - 1)) { return false; }
        }
        for (var i = 0; i < series.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var value = series[i];
            var xIndex = 3 * i + 2;
            var yIndex = xIndex + 1;
            var sizeIndex = xIndex + 2;
            if (value.XCoordinates is not { } x || !data.MatchesRange(x, xIndex, 2, lastPoint)
                || !data.MatchesRange(value.Values, yIndex, 2, lastPoint)
                || value.BubbleSizes is not { } size || !data.MatchesRange(size, sizeIndex, 2, lastPoint)
                || value.Label is not { } label || !data.MatchesRange(label, sizeIndex, 1, 1)
                || data.SeriesCell(1, sizeIndex) is not { Text: not null, Numeric: false }
                || !IsGeneratedHeading(data.SeriesCell(1, xIndex), xIndex - 1)
                || !IsGeneratedHeading(data.SeriesCell(1, yIndex), yIndex - 1))
            { return false; }
            var hasX = false;
            var hasY = false;
            var hasSize = false;
            var completeXAndSize = true;
            for (var point = 2; point <= lastPoint; point++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var xCell = data.SeriesCell(point, xIndex);
                var yCell = data.SeriesCell(point, yIndex);
                var sizeCell = data.SeriesCell(point, sizeIndex);
                if (!xCell.Numeric || !yCell.Numeric || !sizeCell.Numeric) { return false; }
                hasX |= xCell.Text is not null;
                hasY |= yCell.Text is not null;
                hasSize |= sizeCell.Text is not null;
                completeXAndSize &= xCell.Text is not null && sizeCell.Text is not null;
            }
            if (!hasX || !hasSize) { return false; }
            if (!hasY)
            {
                if (series.Count != 2 || emptyYSeries >= 0 || !completeXAndSize) { return false; }
                emptyYSeries = i;
            }
        }
        if (emptyYSeries < 0) { return true; }

        // Only one empty Y role is qualified, with a drawable point in the other series.
        var otherX = 3 * (1 - emptyYSeries) + 2;
        for (var point = 2; point <= lastPoint; point++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (data.SeriesCell(point, otherX).Text is not null && data.SeriesCell(point, otherX + 1).Text is not null
                && data.SeriesCell(point, otherX + 2).Text is { } size
                && double.TryParse(size, NumberStyles.Float, CultureInfo.InvariantCulture, out var area) && area > 0)
            { return true; }
        }
        return false;

        static bool IsGeneratedHeading(ChartLocalCell cell, int index) => cell is { Numeric: false, Text: { } text }
            && text.StartsWith("Series", StringComparison.Ordinal) && IsGeneratedLocalIndex(text.AsSpan(6), index);
    }

    private static bool IsGeneratedLocalIndex(ReadOnlySpan<char> text, int expected) => text.Length <= 7 && !text.IsEmpty && text[0] != '0'
        && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var actual) && actual == expected;
}
