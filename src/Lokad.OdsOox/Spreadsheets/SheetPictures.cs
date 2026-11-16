namespace Lokad.OdsOox;

internal readonly record struct PictureMarker(int Column, int Row, long X, long Y)
{
    public bool AbsoluteColumn { get; init; }
    public bool AbsoluteRow { get; init; }
}
internal sealed record SpreadsheetPicture(ImageContent Image, string Name, string? Title, string? Description,
    PictureMarker? Start, PictureMarker? End, long X, long Y, long Width, long Height, uint ZOrder, bool FlipHorizontal, bool FlipVertical, int Opacity);
internal readonly record struct PicturePlacement(uint Id, SpreadsheetPicture Picture, PictureMarker? Start, PictureMarker? End);

// Retains actual drawing placements and shared source metadata, not ordinary worksheet rows.
internal sealed class SheetPictures(PackageImages images, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly List<PicturePlacement> pictures = [];
    private readonly HashSet<PackageImage> used = [];
    private readonly List<PackageImage> linked = [];
    private long characters;
    public IReadOnlyList<PicturePlacement> Placements => pictures;
    public IReadOnlyList<PackageImage> Images => linked;
    public bool Any => pictures.Count != 0;

    public void Add(SpreadsheetPicture picture, int columns, int rows)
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
                    Admit(pictures.Capacity); retained = true;
                }
                if (pictures.Count == pictures.Capacity)
                {
                    var capacity = pictures.Capacity == 0 ? 4 : checked(pictures.Capacity * 2);
                    Admit(capacity); pictures.Capacity = capacity;
                }
                pictures.Add(new(images.NextDrawingId(), picture, start, end));
                Link(picture.Image.Primary);
                if (picture.Image.Fallback is { } fallback) { Link(fallback); }
            }
        }
    }

    private void Link(PackageImage image) { if (used.Add(image)) { linked.Add(image); } }

    public void Sort() => pictures.Sort((left, right) =>
    {
        var order = left.Picture.ZOrder.CompareTo(right.Picture.ZOrder);
        return order != 0 ? order : left.Id.CompareTo(right.Id);
    });
    private PictureMarker? Shift(PictureMarker? marker, int columns, int rows)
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
