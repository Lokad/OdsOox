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
internal sealed record SpreadsheetDrawing(SpreadsheetDrawingContent Content, string Name, string? Title, string? Description,
    DrawingMarker? Start, DrawingMarker? End, long X, long Y, long Width, long Height, uint ZOrder, bool FlipHorizontal, bool FlipVertical);
internal readonly record struct DrawingPlacement(uint Id, SpreadsheetDrawing Picture, DrawingMarker? Start, DrawingMarker? End);

// Retains actual drawing placements and shared source metadata, not ordinary worksheet rows.
internal sealed class SheetDrawings(PackageImages images, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly List<DrawingPlacement> pictures = [];
    private readonly HashSet<PackageImage> used = [];
    private readonly List<PackageImage> linked = [];
    private long characters;
    public IReadOnlyList<DrawingPlacement> Placements => pictures;
    public IReadOnlyList<PackageImage> Images => linked;
    public int ChartCount { get; private set; }
    public bool Any => pictures.Count != 0;

    public void Add(SpreadsheetDrawing picture, int columns, int rows)
    {
        var retained = false;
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
                    characters = checked(characters + picture.Name.Length + (picture.Title?.Length ?? 0) + (picture.Description?.Length ?? 0));
                    if (picture.Content is SpreadsheetShapeContent shape)
                    {
                        if (shape.Path is { } path) { characters = checked(characters + 64L + path.Commands.Count + path.Points.Count * 2L); }
                        foreach (var paragraph in shape.Paragraphs)
                        { characters = checked(characters + paragraph.Text.Length + 512L + paragraph.Runs.Count * 256L); }
                    }
                    else if (picture.Content is SpreadsheetChartContent chart)
                    {
                        characters = checked(characters + 128L + (chart.Title?.Length ?? 0)
                            + (chart.Categories?.Sheet.Length ?? 0) + chart.Series.Count * 128L);
                        if (chart.Kind == SpreadsheetChartKind.Scatter) { characters = checked(characters + chart.Series.Count * 32L); }
                    }
                    Admit(pictures.Capacity); retained = true;
                }
                if (pictures.Count == pictures.Capacity)
                {
                    var capacity = pictures.Capacity == 0 ? 4 : checked(pictures.Capacity * 2);
                    Admit(capacity); pictures.Capacity = capacity;
                }
                pictures.Add(new(images.NextDrawingId(), picture, start, end));
                if (picture.Content is SpreadsheetImageContent image)
                {
                    Link(image.Image.Primary);
                    if (image.Image.Fallback is { } fallback) { Link(fallback); }
                }
                else if (picture.Content is SpreadsheetChartContent) { ChartCount = checked(ChartCount + 1); }
            }
        }
    }

    private void Link(PackageImage image) { if (used.Add(image)) { linked.Add(image); } }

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
    private void Admit(int capacity) => context.Grow(memory, checked(65536 + characters * 8L + capacity * 1024L));
    public void Dispose() => memory.Dispose();
}
