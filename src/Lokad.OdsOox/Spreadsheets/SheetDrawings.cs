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
internal sealed record SpreadsheetImageContent(ImageContent Image, int Opacity, ImageCrop? Crop, int Rotation) : SpreadsheetDrawingContent;
internal sealed record SpreadsheetGroupContent(IReadOnlyList<SpreadsheetDrawing> Members, uint Count, long MemberMemory) : SpreadsheetDrawingContent;
internal sealed record SpreadsheetDrawing(SpreadsheetDrawingContent Content, string Name, string? Title, string? Description,
    DrawingMarker? Start, DrawingMarker? End, long X, long Y, long Width, long Height, uint ZOrder, bool FlipHorizontal, bool FlipVertical)
{
    public string? SourceId { get; init; }

    public long RetainedMemory()
    {
        long characters = Name.Length + (Title?.Length ?? 0L) + (Description?.Length ?? 0L) + (SourceId?.Length ?? 0L);
        if (Content is SpreadsheetShapeContent shape)
        {
            if (shape.Path is { } path) { characters = checked(characters + 64L + path.Commands.Count + path.Points.Count * 2L); }
            foreach (var paragraph in shape.Paragraphs)
            { characters = checked(characters + paragraph.Text.Length + 512L + paragraph.Runs.Count * 256L); }
        }
        var payload = Content switch
        {
            SpreadsheetGroupContent group => group.MemberMemory,
            SpreadsheetChartContent chart => chart.RetainedBytes,
            SpreadsheetConnectorContent connector => 8L * ((connector.StartSite?.Shape.Length ?? 0) + (long)(connector.EndSite?.Shape.Length ?? 0)),
            _ => 0
        };
        return checked(characters * 8L + payload);
    }
}
internal readonly record struct DrawingPlacement(uint Id, SpreadsheetDrawing Picture, DrawingMarker? Start, DrawingMarker? End)
{
    public NativeConnectorSite? StartSite { get; init; }
    public NativeConnectorSite? EndSite { get; init; }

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
    private bool hasConnectors;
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
                hasConnectors |= picture.Content is SpreadsheetConnectorContent;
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

    public void ResolveConnectors()
    {
        if (!hasConnectors) { return; }
        // Excel reserves identity 1 for the drawing root when resolving connections.
        var shift = pictures[0].Id == 1;
        if (shift) { images.NextDrawingId(1); }
        var count = 0;
        for (var index = 0; index < pictures.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var placement = pictures[index];
            if (shift) { pictures[index] = placement with { Id = placement.Id + 1 }; }
            if (placement.Picture.SourceId is not null) { count++; }
        }
        using var bindingMemory = context.Reserve(budget, checked(4096 + count * 256L));
        var identities = new Dictionary<string, DrawingPlacement>(count, StringComparer.Ordinal);
        foreach (var placement in pictures)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (placement.Picture.SourceId is { } identity && !identities.TryAdd(identity, placement))
            { context.Invalid("A connection shape identifier is duplicated on its worksheet."); }
        }
        for (var index = 0; index < pictures.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var placement = pictures[index];
            if (placement.Picture.Content is SpreadsheetConnectorContent connector)
            {
                pictures[index] = placement with { StartSite = Resolve(connector.StartSite, connector.Route.Start),
                    EndSite = Resolve(connector.EndSite, connector.Route.End) };
            }
        }

        NativeConnectorSite? Resolve(SpreadsheetConnectorSite? source, DrawingPathPoint point)
        {
            if (source is not { } site) { return null; }
            if (identities.TryGetValue(site.Shape, out var target)
                && target.Picture.Content is SpreadsheetShapeContent { Preset: "rect" }
                && target.Picture.Width > 0 && target.Picture.Height > 0)
            {
                var rect = target.Picture;
                var match = -1;
                for (var i = 0; i < 4; i++)
                {
                    if (site.GluePoint is { } requested && requested != (uint)i) { continue; }
                    var anchor = i switch
                    {
                        0 => new DrawingPathPoint(rect.X + rect.Width / 2, rect.Y),
                        1 => new DrawingPathPoint(rect.X + rect.Width, rect.Y + rect.Height / 2),
                        2 => new DrawingPathPoint(rect.X + rect.Width / 2, rect.Y + rect.Height),
                        _ => new DrawingPathPoint(rect.X, rect.Y + rect.Height / 2)
                    };
                    if (!SpreadsheetConnectorRoute.Near(anchor, point)) { continue; }
                    if (match >= 0) { match = -1; break; }
                    match = i;
                }
                if (match >= 0) { return new(target.Id, (uint)((4 - match) % 4)); }
            }
            context.Unsupported("A connector endpoint cannot bind to a matching rectangle connection site; the saved route is retained without that attachment.");
            return null;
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
