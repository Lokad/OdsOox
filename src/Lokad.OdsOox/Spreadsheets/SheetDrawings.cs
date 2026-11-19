namespace Lokad.OdsOox;

internal readonly record struct DrawingMarker(int Column, int Row, long X, long Y)
{
    public bool AbsoluteColumn { get; init; }
    public bool AbsoluteRow { get; init; }
}
internal abstract record SpreadsheetDrawingContent
{
    public DrawingShadow? Shadow { get; init; }
}
internal sealed record SpreadsheetImageContent(ImageContent Image, int Opacity) : SpreadsheetDrawingContent;
internal sealed record SpreadsheetGroupContent(IReadOnlyList<SpreadsheetDrawing> Members, uint Count, long MemberMemory) : SpreadsheetDrawingContent;
internal sealed record SpreadsheetDrawing(SpreadsheetDrawingContent Content, string Name, string? Title, string? Description,
    DrawingMarker? Start, DrawingMarker? End, long X, long Y, long Width, long Height, uint ZOrder, bool FlipHorizontal, bool FlipVertical)
{
    public long RetainedMemory()
    {
        long characters = Name.Length + (Title?.Length ?? 0L) + (Description?.Length ?? 0L);
        if (Content is SpreadsheetShapeContent shape)
        {
            if (shape.Path is { } path) { characters = checked(characters + 64L + path.Commands.Count + path.Points.Count * 2L); }
            foreach (var paragraph in shape.Paragraphs)
            { characters = checked(characters + paragraph.Text.Length + 512L + paragraph.Runs.Count * 256L); }
        }
        else if (Content is SpreadsheetChartContent chart)
        {
            characters = checked(characters + 128L + TitleSize(chart.Title) + TitleSize(chart.XAxis.Title) + TitleSize(chart.YAxis.Title)
                + (chart.Categories?.Sheet.Length ?? 0) + chart.Series.Count * 128L);
            if (chart.Kind == SpreadsheetChartKind.Scatter) { characters = checked(characters + chart.Series.Count * 32L); }
            foreach (var series in chart.Series)
            { characters = checked(characters + ErrorBarSize(series.XErrorBar) + ErrorBarSize(series.YErrorBar)); }
        }
        return checked(characters * 8L + (Content is SpreadsheetGroupContent group ? group.MemberMemory : 0));

        static long TitleSize(ChartTitle? title) => title is null ? 0 : 16L + (title.Text?.Length ?? 0) + (title.Source?.Sheet.Length ?? 0);
        static long ErrorBarSize(ChartErrorBar? errorBar) => errorBar is null ? 0 : 24L
            + (errorBar.Plus?.Sheet.Length ?? 0) + (errorBar.Minus?.Sheet.Length ?? 0) + (errorBar.Stroke.Color?.Length ?? 0);
    }
}
internal readonly record struct DrawingPlacement(uint Id, SpreadsheetDrawing Picture, DrawingMarker? Start, DrawingMarker? End)
{
    public IEnumerable<(DrawingPlacement Placement, int Depth)> Members()
    {
        if (Picture.Content is not SpreadsheetGroupContent group) { yield break; }
        var parents = new Stack<(IReadOnlyList<SpreadsheetDrawing> Members, int Next)>();
        parents.Push((group.Members, 0));
        var id = Id;
        while (parents.TryPop(out var parent))
        {
            if (parent.Next == parent.Members.Count) { continue; }
            var member = parent.Members[parent.Next];
            parents.Push((parent.Members, parent.Next + 1));
            yield return (new(++id, member, null, null), parents.Count);
            if (member.Content is SpreadsheetGroupContent nested) { parents.Push((nested.Members, 0)); }
        }
    }
}

// Retains actual drawing placements and shared source metadata, not ordinary worksheet rows.
internal sealed class SheetDrawings(PackageImages images, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly List<DrawingPlacement> pictures = [];
    private readonly HashSet<PackageImage> used = [];
    private readonly List<PackageImage> linked = [];
    private long drawingMemory;
    public IReadOnlyList<DrawingPlacement> Placements => pictures;
    public IReadOnlyList<PackageImage> Images => linked;
    public int ChartCount { get; private set; }
    public bool Any => pictures.Count != 0;

    public void Add(SpreadsheetDrawing picture, int columns, int rows)
    {
        var retained = false;
        var chartCount = 0;
        var objectCount = picture.Content is SpreadsheetGroupContent group ? group.Count : 1;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var start = Shift(picture.Start, column, row); var end = Shift(picture.End, column, row);
                if (start is { } from && end is { } to && (to.Column < from.Column || to.Row < from.Row
                    || to.Column == from.Column && to.X < from.X || to.Row == from.Row && to.Y < from.Y))
                { context.Unsupported("A repeated image endpoint crosses its starting cell; this placement is omitted."); continue; }
                if (!retained)
                {
                    drawingMemory = checked(drawingMemory + picture.RetainedMemory());
                    Admit(pictures.Capacity);
                    RetainContent(picture.Content);
                    if (picture.Content is SpreadsheetGroupContent)
                    {
                        foreach (var (member, _) in new DrawingPlacement(0, picture, null, null).Members())
                        { context.CancellationToken.ThrowIfCancellationRequested(); RetainContent(member.Picture.Content); }
                    }
                    retained = true;
                }
                if (pictures.Count == pictures.Capacity)
                {
                    var capacity = pictures.Capacity == 0 ? 4 : checked(pictures.Capacity * 2);
                    Admit(capacity); pictures.Capacity = capacity;
                }
                pictures.Add(new(images.NextDrawingId(objectCount), picture, start, end));
                ChartCount = checked(ChartCount + chartCount);
            }
        }

        void RetainContent(SpreadsheetDrawingContent content)
        {
            if (content is SpreadsheetImageContent image)
            {
                Link(image.Image.Primary);
                if (image.Image.Fallback is { } fallback) { Link(fallback); }
            }
            else if (content is SpreadsheetChartContent) { chartCount = checked(chartCount + 1); }
        }
    }

    private void Link(PackageImage image) { if (used.Add(image)) { linked.Add(image); } }

    public IEnumerable<DrawingPlacement> Charts()
    {
        foreach (var placement in pictures)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (placement.Picture.Content is SpreadsheetChartContent) { yield return placement; }
            else if (placement.Picture.Content is SpreadsheetGroupContent)
            {
                foreach (var (member, _) in placement.Members())
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (member.Picture.Content is SpreadsheetChartContent) { yield return member; }
                }
            }
        }
    }

    public void Sort() => pictures.Sort((left, right) =>
    {
        var order = left.Picture.ZOrder.CompareTo(right.Picture.ZOrder);
        return order != 0 ? order : left.Id.CompareTo(right.Id);
    });
    private DrawingMarker? Shift(DrawingMarker? marker, int columns, int rows)
    {
        if (marker is not { } point) { return null; }
        if (point.AbsoluteColumn) { columns = 0; } if (point.AbsoluteRow) { rows = 0; }
        if (point.Column > 16383 - columns || point.Row > 1048575 - rows)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A repeated image anchor exceeds the native worksheet bounds."); }
        return point with { Column = point.Column + columns, Row = point.Row + rows };
    }
    private void Admit(int capacity) => context.Grow(memory, checked(65536 + drawingMemory + capacity * 1024L));
    public void Dispose() => memory.Dispose();
}
