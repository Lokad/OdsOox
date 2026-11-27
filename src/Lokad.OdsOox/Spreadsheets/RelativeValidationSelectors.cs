namespace Lokad.OdsOox;

internal sealed partial class SpreadsheetValidations
{
    private readonly Dictionary<RelativeSelectorKey, RelativeSelectorName> relativeProjectionNames = new(new RelativeSelectorComparer());

    public IEnumerable<BoundValidation> BindRelativeSelector(ReferencedValidationSource source, IReadOnlyList<ValidationListRange> ranges,
        ValidationRange binding, string sheet, bool automaticCalculation)
    {
        var scope = workbook.IndexOfSheet(sheet);
        if (scope < 0) { context.Invalid("A validation binding's worksheet does not exist."); }
        using var scratch = context.Reserve(budget, checked(65536 + 128L * ranges.Count));
        var arms = new RelativeProjectionArm[ranges.Count];
        var windows = new ProjectionWindow[ranges.Count];
        var bands = new ProjectionBand?[ranges.Count];
        var empty = new Span(1, 0);
        for (var index = 0; index < ranges.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var range = ranges[index];
            var columns = ListAxis.Columns(range);
            var rows = ListAxis.Rows(range);
            var callerRows = rows.WithinGrid(binding.FirstRow, binding.LastRow, SheetGeometry.MaxRows);
            var callerColumns = callerRows.Empty ? empty : columns.WithinGrid(binding.FirstColumn, binding.LastColumn, SheetGeometry.MaxColumns);
            arms[index] = new(range.Sheet ?? sheet, columns, rows, callerColumns, callerRows);
        }
        for (var column = binding.FirstColumn; column <= binding.LastColumn;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var lastColumn = binding.LastColumn;
            for (var index = 0; index < arms.Length; index++)
            {
                var arm = arms[index];
                var validColumn = arm.CallerColumns.Contains(column);
                if (validColumn && arm.Columns.Relative) { lastColumn = column; }
                if (!arm.CallerColumns.Empty && column < arm.CallerColumns.First)
                { lastColumn = Math.Min(lastColumn, arm.CallerColumns.First - 1); }
                windows[index] = PlanProjectionWindow(arm.Sheet, arm.Columns.At(column), arm.Rows, validColumn ? arm.CallerRows : empty);
            }
            for (var row = binding.FirstRow; row <= binding.LastRow;)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var lastRow = binding.LastRow;
                var needsCalculation = false;
                var oversized = false;
                foreach (var window in windows)
                {
                    if (window.ValidRows.Empty || row > window.ValidRows.Last) { continue; }
                    if (row < window.ValidRows.First)
                    {
                        lastRow = Math.Min(lastRow, window.ValidRows.First - 1);
                        continue;
                    }
                    needsCalculation = true;
                    if (!window.Fits(row))
                    {
                        oversized = true;
                        var end = window.FittingRows.Empty || row > window.FittingRows.Last
                            ? window.ValidRows.Last : window.FittingRows.First - 1;
                        lastRow = Math.Min(lastRow, end);
                        continue;
                    }
                    lastRow = Math.Min(lastRow, window.LastRowAt(row));
                }
                if (needsCalculation && !automaticCalculation || oversized)
                {
                    context.Cell = XlsxWriter.Address(column, row);
                    context.Unsupported(automaticCalculation
                        ? "A rectangular validation list branch exceeds the XLSX column height; its binding is omitted."
                        : "A rectangular validation list requires automatic calculation; its binding is omitted.");
                }
                else
                {
                    for (var index = 0; index < windows.Length; index++)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        var window = windows[index];
                        bands[index] = window.Fits(row) ? RegisterProjection(window.Sheet, window.Columns, window.SourceRows(row, lastRow)) : null;
                    }
                    var name = RelativeSelectorFormulaName(source, scope, sheet, bands);
                    yield return new(binding with { FirstColumn = column, LastColumn = lastColumn, FirstRow = row, LastRow = lastRow }, name);
                }
                row = lastRow + 1;
            }
            column = lastColumn + 1;
        }
    }

    private string RelativeSelectorFormulaName(ReferencedValidationSource source, int scope, string sheet, ProjectionBand?[] bands)
    {
        var key = new RelativeSelectorKey(source, scope, bands);
        if (!relativeProjectionNames.TryGetValue(key, out var definition))
        {
            Retain(128 + sheet.Length + source.Name.Length + 16L * bands.Length);
            var name = source.Name + ".Binding" + Invariant(relativeProjectionNames.Count + 1);
            var snapshot = (ProjectionBand?[])bands.Clone();
            definition = new(source, scope, name, OpenFormula.QuoteSheet(sheet) + "!" + name, snapshot);
            relativeProjectionNames.Add(key with { Bands = snapshot }, definition);
            source.Used = true;
            TrackOffsetScope(source, scope);
        }
        return definition.Qualified;
    }

    private readonly record struct RelativeProjectionArm(string Sheet, ListAxis Columns, ListAxis Rows, Span CallerColumns, Span CallerRows);

    private readonly record struct RelativeSelectorKey(ReferencedValidationSource Source, int Scope, ProjectionBand?[] Bands);

    private sealed record RelativeSelectorName(ReferencedValidationSource Source, int Scope, string Name, string Qualified, ProjectionBand?[] Bands);

    private sealed class RelativeSelectorComparer : IEqualityComparer<RelativeSelectorKey>
    {
        public bool Equals(RelativeSelectorKey x, RelativeSelectorKey y)
            => x.Source == y.Source && x.Scope == y.Scope && x.Bands.AsSpan().SequenceEqual(y.Bands);

        public int GetHashCode(RelativeSelectorKey key)
        {
            var hash = new HashCode();
            hash.Add(key.Source);
            hash.Add(key.Scope);
            foreach (var band in key.Bands) { hash.Add(band); }
            return hash.ToHashCode();
        }
    }
}
