namespace Lokad.OdsOox;

internal readonly record struct MergeRange(int FirstColumn, int FirstRow, int LastColumn, int LastRow);

internal sealed class SheetGeometry : IDisposable
{
    public const int MaxColumns = 16384;
    public const int MaxRows = 1048576;
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    private readonly List<MergeRange> merges = [];
    private readonly List<IndexRange> hiddenColumns = [];
    private MergeCoverage? coverage;
    private long coverageBytes;
    public IReadOnlyList<MergeRange> Merges => merges;
    public IReadOnlyList<IndexRange> HiddenColumns => hiddenColumns;

    public SheetGeometry(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        reservation = context.Reserve(budget, 8192);
    }

    public void HideColumns(int first, int last)
    {
        if (hiddenColumns.Count != 0 && hiddenColumns[^1].Last + 1 == first)
        {
            hiddenColumns[^1] = hiddenColumns[^1] with { Last = last };
            return;
        }
        if (hiddenColumns.Count == hiddenColumns.Capacity)
        {
            var capacity = hiddenColumns.Capacity == 0 ? 4 : checked(hiddenColumns.Capacity * 2);
            Admit(merges.Capacity, capacity);
            hiddenColumns.Capacity = capacity;
        }
        hiddenColumns.Add(new(first, last));
    }

    public void ValidateRow(RowBuffer row, int number, int repeat)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var hasAnchors = row.Placements.Any(p => p.Columns > 1 || p.Rows > 1);
        if (!hasAnchors)
        {
            Validate(number, number + repeat - 1);
            return;
        }
        // A vertically spanning anchor repeated on consecutive rows overlaps itself.
        if (repeat > 1 && row.Placements.Any(p => p.Rows > 1)) { Invalid("Repeated merge anchors overlap vertically."); }
        for (var index = 0; index < repeat; index++) { Validate(number + index, number + index); }

        void Validate(int firstRow, int lastRow)
        {
            foreach (var placement in row.Placements)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                context.Cell = XlsxWriter.Address(placement.Column, firstRow);
                var end = placement.Column + placement.Repeat - 1;
                if (placement.Covered)
                {
                    if (Query(placement.Column, end).Minimum < lastRow) { Invalid("A covered cell has no spanning merge anchor."); }
                }
                else if (placement.Columns > 1 || placement.Rows > 1)
                {
                    for (var column = placement.Column; column <= end; column++)
                    {
                        if (placement.Columns > MaxColumns - column + 1 || placement.Rows > MaxRows - firstRow + 1)
                        {
                            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                                "A merge exceeds the XLSX coordinate bounds.");
                        }
                        var lastColumn = column + placement.Columns - 1;
                        var mergeLastRow = firstRow + placement.Rows - 1;
                        if (Query(column, lastColumn).Maximum >= firstRow) { Invalid("Spanning cells overlap another merge."); }
                        if (coverage is null)
                        {
                            coverageBytes = MaxColumns * 4L * sizeof(int);
                            Admit(merges.Capacity, hiddenColumns.Capacity);
                            coverage = new MergeCoverage();
                        }
                        AddMerge(new(column, firstRow, lastColumn, mergeLastRow));
                        coverage.Assign(column, lastColumn, mergeLastRow);
                    }
                }
                else if (Query(placement.Column, end).Maximum >= firstRow)
                {
                    Invalid("A merge's covered position must use a covered-cell element.");
                }
            }
            context.Cell = null;
            if (row.NextColumn <= MaxColumns && Query(row.NextColumn, MaxColumns).Maximum >= firstRow)
            {
                Invalid("A row omits covered cells required by a spanning merge.");
            }
        }
    }

    public void Complete(int lastRow)
    {
        if ((coverage?.LastCoveredRow ?? 0) > lastRow) { Invalid("The sheet ends before a spanning merge's covered rows."); }
    }

    private void AddMerge(MergeRange merge)
    {
        if (merges.Count == merges.Capacity)
        {
            var capacity = merges.Capacity == 0 ? 4 : checked(merges.Capacity * 2);
            Admit(capacity, hiddenColumns.Capacity);
            merges.Capacity = capacity;
        }
        merges.Add(merge);
    }

    private void Admit(int mergeCapacity, int columnCapacity) => context.Grow(reservation,
        checked(8192 + coverageBytes + mergeCapacity * 64L + columnCapacity * 32L));

    private (int Minimum, int Maximum) Query(int first, int last) => coverage?.Query(first, last) ?? (0, 0);

    private void Invalid(string message) => context.Invalid(message);
    public void Dispose() => reservation.Dispose();

    // Created only for actual merges. Fixed-width min/max expiry intervals avoid an object per
    // covered cell or expansion over the merge's height. Range operations are O(log C).
    private sealed class MergeCoverage
    {
        private readonly int[] minimum = new int[MaxColumns * 2];
        private readonly int[] maximum = new int[MaxColumns * 2];
        public int LastCoveredRow => maximum[1];
        public (int Minimum, int Maximum) Query(int first, int last) => QueryRange(1, 1, MaxColumns, first, last);
        public void Assign(int first, int last, int value) => Assign(1, 1, MaxColumns, first, last, value);

        private (int Minimum, int Maximum) QueryRange(int node, int left, int right, int first, int last)
        {
            if (first <= left && right <= last || minimum[node] == maximum[node]) { return (minimum[node], maximum[node]); }
            var middle = (left + right) / 2;
            if (last <= middle) { return QueryRange(node * 2, left, middle, first, last); }
            if (first > middle) { return QueryRange(node * 2 + 1, middle + 1, right, first, last); }
            var a = QueryRange(node * 2, left, middle, first, last);
            var b = QueryRange(node * 2 + 1, middle + 1, right, first, last);
            return (Math.Min(a.Minimum, b.Minimum), Math.Max(a.Maximum, b.Maximum));
        }

        // Recursion depth is fixed by the file-format column bound (14), not input nesting.
        private void Assign(int node, int left, int right, int first, int last, int value)
        {
            if (first <= left && right <= last) { minimum[node] = maximum[node] = value; return; }
            if (minimum[node] == maximum[node])
            {
                minimum[node * 2] = maximum[node * 2] = minimum[node * 2 + 1] = maximum[node * 2 + 1] = minimum[node];
            }
            var middle = (left + right) / 2;
            if (first <= middle) { Assign(node * 2, left, middle, first, last, value); }
            if (last > middle) { Assign(node * 2 + 1, middle + 1, right, first, last, value); }
            minimum[node] = Math.Min(minimum[node * 2], minimum[node * 2 + 1]);
            maximum[node] = Math.Max(maximum[node * 2], maximum[node * 2 + 1]);
        }
    }
}
