namespace Lokad.OdsOox;

internal readonly record struct MergeRange(int FirstColumn, int FirstRow, int LastColumn, int LastRow);

internal sealed class SheetGeometry : IDisposable
{
    public const int MaxColumns = 16384;
    public const int MaxRows = 1048576;
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    private readonly List<MergeRange> merges = [];
    private readonly List<ColumnFormat> columns = [];
    private readonly List<StyleColumn> styledColumns = [];
    private readonly List<int> rowBreaks = [];
    private readonly List<int> columnBreaks = [];
    private RowCoverage? coverage;
    private RowCoverage? matrixCoverage;
    private long coverageBytes;
    private long breakBytes;
    public IReadOnlyList<MergeRange> Merges => merges;
    public IReadOnlyList<ColumnFormat> Columns => columns;
    public IReadOnlyList<StyleColumn> StyledColumns => styledColumns;
    public IReadOnlyList<int> RowBreaks => rowBreaks;
    public IReadOnlyList<int> ColumnBreaks => columnBreaks;

    public SheetGeometry(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        reservation = context.Reserve(budget, 8192);
    }

    public void AddColumns(ColumnFormat column, bool styled)
    {
        if (styled && column.Style is { } style)
        {
            if (styledColumns.Count != 0 && styledColumns[^1].Last + 1 == column.First && styledColumns[^1].Style == style)
            { styledColumns[^1] = styledColumns[^1] with { Last = column.Last }; }
            else
            {
                if (styledColumns.Count == styledColumns.Capacity)
                {
                    var capacity = Math.Max(4, checked(styledColumns.Capacity * 2));
                    Admit(merges.Capacity, Math.Max(columns.Capacity, capacity)); styledColumns.Capacity = capacity;
                }
                styledColumns.Add(new(column.First, column.Last, style));
            }
        }
        if (columns.Count != 0 && columns[^1].Last + 1 == column.First
            && columns[^1] with { First = column.First, Last = column.Last } == column)
        {
            columns[^1] = columns[^1] with { Last = column.Last };
            return;
        }
        if (columns.Count == columns.Capacity)
        {
            var capacity = columns.Capacity == 0 ? 4 : checked(columns.Capacity * 2);
            Admit(merges.Capacity, capacity);
            columns.Capacity = capacity;
        }
        columns.Add(column);
    }

    public CellStyleReference? ColumnStyle(int column)
    {
        var left = 0;
        var right = columns.Count - 1;
        while (left <= right)
        {
            var middle = left + (right - left) / 2;
            var range = columns[middle];
            if (column < range.First) { right = middle - 1; }
            else if (column > range.Last) { left = middle + 1; }
            else { return range.Style; }
        }
        return null;
    }

    public void AddBreaks(int first, int repeat, StylePatch layout, bool row)
    {
        if (layout.BreakBefore != true && layout.BreakAfter != true) { return; }
        var breaks = row ? rowBreaks : columnBreaks;
        // Store interior boundaries, measured as the number of preceding rows/columns.
        // Before/after declarations on adjacent occurrences share one native break.
        var start = first - (layout.BreakBefore == true ? 1 : 0);
        var end = first + repeat - (layout.BreakAfter == true ? 1 : 2);
        start = Math.Max(Math.Max(1, start), breaks.Count == 0 ? 1 : breaks[^1] + 1);
        end = Math.Min(end, (row ? MaxRows : MaxColumns) - 1);
        if (start > end) { return; }
        var count = checked(breaks.Count + end - start + 1);
        if (count > 1024)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                "A worksheet exceeds the XLSX bound of 1,024 manual page breaks on one axis.");
        }
        if (count > breaks.Capacity)
        {
            var capacity = Math.Max(count, Math.Max(4, checked(breaks.Capacity * 2)));
            breakBytes = checked((capacity + (row ? columnBreaks.Capacity : rowBreaks.Capacity)) * 8L);
            Admit(merges.Capacity, columns.Capacity);
            breaks.Capacity = capacity;
        }
        for (var position = start; position <= end; position++)
        { context.CancellationToken.ThrowIfCancellationRequested(); breaks.Add(position); }
    }

    public IEnumerable<(int First, int Last, CellStyleReference? Style)> StyleSpans(int first, int last)
    {
        var low = 0; var high = styledColumns.Count;
        while (low < high)
        { var middle = low + (high - low) / 2; if (styledColumns[middle].Last < first) { low = middle + 1; } else { high = middle; } }
        var next = first;
        for (var index = low; index < styledColumns.Count && styledColumns[index].First <= last; index++)
        {
            var column = styledColumns[index];
            if (next < column.First) { yield return (next, column.First - 1, null); }
            var end = Math.Min(last, column.Last); yield return (Math.Max(next, column.First), end, column.Style); next = end + 1;
        }
        if (next <= last) { yield return (next, last, null); }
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
                if (placement.Matrix is { } matrix)
                { AddMatrix(placement, matrix, end, firstRow, lastRow); }
                else if ((placement.HasFormula || placement.Covered) && IntersectsMatrix(placement.Column, end, firstRow))
                { Invalid("An array result cell cannot contain another formula or belong to a merge."); }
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
                        if (IntersectsMatrix(column, lastColumn, firstRow)) { Invalid("A merge overlaps an array formula's result range."); }
                        coverage ??= CreateCoverage();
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

        void AddMatrix(CellPlacement placement, MatrixExtent matrix, int end, int firstRow, int lastRow)
        {
            if (placement.Repeat > 1 && matrix.Columns > 1 || repeat > 1 && matrix.Rows > 1)
            { Invalid("Repeated array anchors overlap their own result ranges."); }
            if (matrix.Columns > MaxColumns - end + 1 || matrix.Rows > MaxRows - lastRow + 1)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    "An array formula's result range exceeds the XLSX coordinate bounds.");
            }
            var lastColumn = end + matrix.Columns - 1;
            if (IntersectsMatrix(placement.Column, lastColumn, firstRow)) { Invalid("Array formula result ranges overlap."); }
            if (Query(placement.Column, lastColumn).Maximum >= firstRow) { Invalid("An array formula's result range overlaps a merge."); }
            if (!matrix.SpansCells) { return; }
            matrixCoverage ??= CreateCoverage();
            matrixCoverage.Assign(placement.Column, lastColumn, lastRow + matrix.Rows - 1);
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
            Admit(capacity, columns.Capacity);
            merges.Capacity = capacity;
        }
        merges.Add(merge);
    }

    private void Admit(int mergeCapacity, int columnCapacity) => context.Grow(reservation,
        checked(8192 + coverageBytes + breakBytes + mergeCapacity * 64L + Math.Max(columnCapacity, styledColumns.Capacity) * 192L));

    private (int Minimum, int Maximum) Query(int first, int last) => coverage?.Query(first, last) ?? (0, 0);

    private bool IntersectsMatrix(int first, int last, int row) => matrixCoverage?.Query(first, last).Maximum >= row;

    private RowCoverage CreateCoverage()
    {
        coverageBytes += MaxColumns * 4L * sizeof(int);
        Admit(merges.Capacity, columns.Capacity);
        return new RowCoverage();
    }

    private void Invalid(string message) => context.Invalid(message);
    public void Dispose() => reservation.Dispose();

    // Min/max row expiry intervals avoid storage per covered cell or per spanned row.
    private sealed class RowCoverage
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
