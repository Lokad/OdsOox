namespace Lokad.OdsOox;

internal sealed record SpreadsheetComment(string Author, string Text, IReadOnlyList<TextRun> Runs,
    bool Visible, decimal? X, decimal? Y, decimal Width, decimal Height, string Alignment)
{
    public FontPatch? ContinuationFont { get; init; }
    public string? Vertical { get; init; }
    public DrawingShadow? Shadow { get; init; }
    public bool StrokeDisabled { get; init; }
    public bool LongOutlineDash { get; init; }
    public long? StrokeWidth { get; init; }
    public string? StrokeColor { get; init; }
    public string? StrokeJoin { get; init; }
    public NoteStartMarker? StartMarker { get; init; }
    public string? FillColor { get; init; }
    public int? FillOpacity { get; init; }
}
internal readonly record struct CommentPlacement(int Column, int Row, int Author, SpreadsheetComment Comment);

// Actual note bodies are shared by repeated placements and stay owned through both part writes.
internal sealed class SheetComments(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly List<CommentPlacement> placements = [];
    private readonly List<string> authors = [];
    private readonly Dictionary<string, int> authorIds = new(StringComparer.Ordinal);
    private readonly HashSet<long> cells = [];
    private long retained;
    public IReadOnlyList<CommentPlacement> Placements => placements;
    public IReadOnlyList<string> Authors => authors;
    public bool Any => placements.Count != 0;

    public bool Add(SpreadsheetComment comment, int column, int row, int columns, int rows)
    {
        var owned = false;
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < columns; x++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var key = (row + (long)y - 1) * 16384 + column + x - 1;
                if (cells.Contains(key))
                { context.Unsupported("Multiple annotations on one cell have no Excel note mapping; the first note is retained."); continue; }
                if (!owned)
                {
                    retained = checked(retained + (comment.Author.Length + (long)comment.Text.Length) * 8 + comment.Runs.Count * 256L);
                    Admit(placements.Capacity); owned = true;
                }
                if (placements.Count == placements.Capacity)
                {
                    var capacity = placements.Capacity == 0 ? 4 : checked(placements.Capacity * 2);
                    Admit(capacity); placements.Capacity = capacity;
                    cells.EnsureCapacity(capacity); authors.Capacity = capacity; authorIds.EnsureCapacity(capacity);
                }
                if (!authorIds.TryGetValue(comment.Author, out var author))
                { author = authors.Count; authors.Add(comment.Author); authorIds.Add(comment.Author, author); }
                cells.Add(key); placements.Add(new(column + x, row + y, author, comment));
            }
        }
        return owned;
    }
    public void Sort() => placements.Sort((left, right) =>
    { var row = left.Row.CompareTo(right.Row); return row == 0 ? left.Column.CompareTo(right.Column) : row; });
    private void Admit(int capacity) => context.Grow(memory, checked(65536 + retained + capacity * 1024L));
    public void Dispose() => memory.Dispose();
}
