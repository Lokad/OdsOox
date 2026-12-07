using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct BoundValidation(ValidationRange Range, string? SourceFormula)
{
    public bool UsesExtendedList { get; init; }
    public bool UsesTypedMembership { get; init; }
}

internal sealed partial class SpreadsheetValidations
{
    private readonly Dictionary<string, Dictionary<Span, SortedSet<(int Row, int Index)>>> projectionColumns =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ProjectionBand> projectionBands = [];
    private readonly Dictionary<(int Scope, ProjectionBand? Band, ValidationListRange Range), ProjectionName> projectedNames = [];
    private readonly Dictionary<(ReferencedValidationSource Source, int Scope), ProjectionBand[]> projectedSelectors = [];

    public bool HasRectangularProjections => projectionBands.Count != 0 || fixedProjections.Count != 0;

    public static ReferencedValidationSource? ProjectedList(ValidationCondition condition)
        => condition.First is ReferencedValidationOperand { ResolvedSource: ReferencedValidationSource source }
            && (source.RectangularList is not null || source.FixedNamedRange is not null || source.ProjectedListRanges is not null)
            ? source : null;

    public bool PrepareProjectedSelector(ReferencedValidationSource source, IReadOnlyList<ValidationListRange> ranges,
        ValidationRange binding, string sheet, bool automaticCalculation)
    {
        var scope = workbook.IndexOfSheet(sheet);
        if (scope < 0) { context.Invalid("A validation binding's worksheet does not exist."); }
        var key = (source, scope);
        if (projectedSelectors.ContainsKey(key)) { return true; }
        if (!automaticCalculation) { return Omit("A rectangular validation list requires automatic calculation; its binding is omitted."); }
        foreach (var range in ranges)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if ((long)ListAxis.Columns(range).At(1).Length * ListAxis.Rows(range).At(1).Length > SheetGeometry.MaxRows)
            { return Omit("A rectangular validation list branch exceeds the XLSX column height; its binding is omitted."); }
        }
        Retain(128 + 16L * ranges.Count);
        var bands = new ProjectionBand[ranges.Count];
        for (var index = 0; index < ranges.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var range = ranges[index];
            bands[index] = RegisterProjection(range.Sheet ?? sheet, ListAxis.Columns(range).At(1), ListAxis.Rows(range).At(1));
        }
        projectedSelectors.Add(key, bands);
        return true;

        bool Omit(string message)
        {
            context.Cell = XlsxWriter.Address(binding.FirstColumn, binding.FirstRow);
            context.Unsupported(message);
            return false;
        }
    }

    private static string ProjectedPositionName(ReferencedValidationSource source, int index)
        => source.Name + ".Position" + Invariant(index + 1);

    private string ProjectedSelectorFormula(ReferencedValidationSource source, string expression, IReadOnlyList<ValidationListRange> ranges,
        IReadOnlyList<ProjectionBand?> bands, int scope, SheetNames workbook)
    {
        var sheet = workbook.Names[scope];
        var qualifier = OpenFormula.QuoteSheet(sheet);
        return formulas.BindProjectedListSelector(expression, index =>
        {
            // Calc can reject a selected range when the selector reads a
            // fixed local reference without an explicit binding sheet.
            if (index == OpenFormula.ValidationCallerSheetSlot) { return qualifier; }
            if (index < 0)
            {
                var slot = ~index - 1;
                var item = slot / 2;
                return slot % 2 == 0 ? ProjectionReferenceForCopy(bands[item], ranges[item], scope, workbook)
                    : qualifier + "!" + ProjectedPositionName(source, item);
            }
            if (source.OffsetRanges is not { } references) { throw new InvalidOperationException("A projected list selector has an unresolved reference."); }
            var reference = references[index];
            // Excel can reject reference branches when a named selector reads a
            // relative R1C1 address. Resolve it through the binding worksheet.
            return OpenFormula.RangeWithExplicitCaller(reference, reference.Sheet ?? sheet);
        });
    }

    private static bool FitsFixedProjection(int columns, int rows)
        => (long)columns * rows <= FixedProjectionReserve;

    public IEnumerable<BoundValidation> BindRectangularList(ValidationRange binding, ValidationListRange source, string sheet,
        bool automaticCalculation, bool fixedRectangle)
    {
        var scope = workbook.IndexOfSheet(sheet);
        if (scope < 0) { context.Invalid("A validation binding's worksheet does not exist."); }
        var columns = ListAxis.Columns(source);
        var rows = ListAxis.Rows(source);
        var sheetName = source.Sheet ?? sheet;
        var validColumns = columns.WithinGrid(binding.FirstColumn, binding.LastColumn, SheetGeometry.MaxColumns);
        var validRows = rows.WithinGrid(binding.FirstRow, binding.LastRow, SheetGeometry.MaxRows);
        if (validColumns.Empty || validRows.Empty)
        {
            yield return InvalidReference(binding);
            yield break;
        }
        if (!automaticCalculation)
        {
            context.Cell = XlsxWriter.Address(validColumns.First, validRows.First);
            context.Unsupported("A rectangular validation list requires automatic calculation; its binding is omitted.");
            yield break;
        }
        if (fixedRectangle && (context.AllowsLossy || binding.Rule.RequiresFixedProjection)
            && FitsFixedProjection(columns.At(1).Length, rows.At(1).Length))
        {
            yield return BindFixedProjection(binding, sheetName, columns.At(1), rows.At(1));
            yield break;
        }
        if (binding.FirstColumn < validColumns.First)
        { yield return InvalidReference(binding with { LastColumn = validColumns.First - 1 }); }
        if (validColumns.Last < binding.LastColumn)
        { yield return InvalidReference(binding with { FirstColumn = validColumns.Last + 1 }); }

        for (var column = validColumns.First; column <= validColumns.Last;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var lastColumn = columns.Relative ? column : validColumns.Last;
            var part = binding with { FirstColumn = column, LastColumn = lastColumn };
            column = lastColumn + 1;
            if (binding.FirstRow < validRows.First)
            { yield return InvalidReference(part with { LastRow = validRows.First - 1 }); }
            if (validRows.Last < binding.LastRow)
            { yield return InvalidReference(part with { FirstRow = validRows.Last + 1 }); }

            var window = PlanProjectionWindow(sheetName, columns.At(part.FirstColumn), rows, validRows);
            var fittingRows = window.FittingRows;
            if (fittingRows != validRows)
            {
                context.Cell = XlsxWriter.Address(part.FirstColumn,
                    fittingRows.Empty || fittingRows.First > validRows.First ? validRows.First : fittingRows.Last + 1);
                context.Unsupported("A rectangular validation list exceeds the XLSX column height for this binding.");
            }
            for (var row = fittingRows.First; row <= fittingRows.Last;)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                // Finish the longest run whose source rows fit one helper column.
                // Consecutive runs may overlap in the source without cutting a list.
                var lastRow = window.LastRowAt(row);
                var band = RegisterProjection(window.Sheet, window.Columns, window.SourceRows(row, lastRow));
                yield return Bind(part with { FirstRow = row, LastRow = lastRow }, band);
                row = lastRow + 1;
            }
        }

        BoundValidation InvalidReference(ValidationRange range) => Bind(range, null);

        BoundValidation Bind(ValidationRange range, ProjectionBand? band)
        {
            if (source.Sheet is not null) { return new(range, RegisterProjectionName(scope, sheet, band, source)); }
            hasExtendedProjection = true;
            return new(range, null) { UsesExtendedList = true };
        }
    }

    private static ProjectionWindow PlanProjectionWindow(string sheet, Span columns, ListAxis rows, Span validRows)
    {
        var heightLimit = validRows.Empty ? 0 : SheetGeometry.MaxRows / columns.Length;
        var fittingRows = validRows.Empty ? validRows : rows.WithinLength(validRows, heightLimit);
        return new(sheet, columns, rows, validRows, fittingRows, heightLimit);
    }

    private readonly record struct ProjectionWindow(string Sheet, Span Columns, ListAxis Rows, Span ValidRows,
        Span FittingRows, int HeightLimit)
    {
        public bool Fits(int row) => FittingRows.Contains(row);
        public int LastRowAt(int row) => Math.Min(FittingRows.Last, Rows.LastCallerAt(Rows.At(row).First + HeightLimit - 1));
        public Span SourceRows(int first, int last) => new(Rows.At(first).First, Rows.At(last).Last);
    }

    private ProjectionBand RegisterProjection(string sheet, Span columns, Span rows)
    {
        if (!projectionColumns.TryGetValue(sheet, out var sheetColumns))
        {
            Retain(128 + sheet.Length);
            sheetColumns = [];
            projectionColumns.Add(sheet, sheetColumns);
        }
        if (!sheetColumns.TryGetValue(columns, out var starts))
        {
            Retain(128);
            starts = [];
            sheetColumns.Add(columns, starts);
        }
        // Bands are keyed by start row. Only an adjacent band can cover
        // this window without duplicating rows outside that neighborhood.
        var before = starts.GetViewBetween((0, 0), (rows.First, int.MaxValue)).Max;
        if (Attach(before) is { } left) { return left; }
        var after = starts.GetViewBetween((rows.First + 1, 0), (SheetGeometry.MaxRows + 1, int.MaxValue)).Min;
        if (Attach(after) is { } right) { return right; }
        Retain(128);
        var band = new ProjectionBand(sheet, columns, rows);
        starts.Add((rows.First, projectionBands.Count));
        projectionBands.Add(band);
        return band;

        ProjectionBand? Attach((int Row, int Index) position)
        {
            if (position.Row == 0) { return null; }
            var candidate = projectionBands[position.Index];
            var span = candidate.Rows;
            if (rows.First > span.Last + 1 || span.First > rows.Last + 1) { return null; }
            var union = new Span(Math.Min(rows.First, span.First), Math.Max(rows.Last, span.Last));
            if ((long)union.Length * columns.Length > SheetGeometry.MaxRows) { return null; }
            if (union.First != span.First)
            {
                starts.Remove(position);
                starts.Add((union.First, position.Index));
            }
            candidate.Rows = union;
            return candidate;
        }
    }

    private string RegisterProjectionName(int scope, string sheet, ProjectionBand? band, ValidationListRange range)
    {
        var key = (scope, band, range);
        if (!projectedNames.TryGetValue(key, out var definition))
        {
            Retain(128 + sheet.Length);
            var name = "_OdsOox.ValidationProjection" + Invariant(projectedNames.Count + 1);
            definition = new(name, OpenFormula.QuoteSheet(sheet) + "!" + name, scope, band, range);
            projectedNames.Add(key, definition);
        }
        return definition.Qualified;
    }

    private void PlanProjectionSheets(SheetNames workbook, ref int candidate)
    {
        var sheet = 0;
        var column = 1;
        for (var i = 0; i < projectionBands.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (sheet == 0 || column > SheetGeometry.MaxColumns
                || hasExtendedProjection && projectionErrorCell.Sheet == 0 && column == SheetGeometry.MaxColumns)
            {
                if (sheet != 0) { FinishSheet(i - 1); }
                sheet = workbook.AddAuxiliary(SourceSheetPrefix, ref candidate);
                column = 1;
                sourceSheets.Add(new(sheet, i, -1, ValidationSourceKind.Projected));
            }
            projectionBands[i].Sheet = sheet;
            projectionBands[i].Column = column;
            column += column == 1 ? 2 : 1; // Column B belongs to the generated sheet-index list.
        }
        if (sheet != 0) { FinishSheet(projectionBands.Count - 1); }

        void FinishSheet(int lastBand)
        {
            if (hasExtendedProjection && projectionErrorCell.Sheet == 0) { projectionErrorCell = (sheet, column); }
            sourceSheets[^1] = sourceSheets[^1] with { LastList = lastBand };
        }
    }

    private static string ProjectionReference(ProjectionBand? band, ListAxis rows, SheetNames workbook)
    {
        if (band is null) { return "#REF!"; }
        var column = XlsxWriter.ColumnName(band.Column);
        var sheet = OpenFormula.QuoteSheet(workbook.Names[band.Sheet - 1]);
        var start = sheet + "!$" + column + "$1";
        var width = band.Columns.Length;
        if (!rows.Relative)
        {
            var source = rows.At(1);
            var low = (source.First - band.Rows.First) * width + 1;
            var high = (source.Last - band.Rows.First + 1) * width;
            return sheet + "!$" + column + "$" + Invariant(low) + ":$" + column + "$" + Invariant(high);
        }
        var (first, last, count) = rows.CallerFormula("ROW(INDIRECT(\"RC\",FALSE()))");
        var outside = $"OR({first}<{Invariant(band.Rows.First)},{last}>{Invariant(band.Rows.Last)})";
        var offset = $"IF({outside},-1,({first}-{Invariant(band.Rows.First)})*{Invariant(width)})";
        return $"OFFSET({start},{offset},0,{count}*{Invariant(width)},1)";
    }

    private async Task WriteProjectionRowAsync(XmlWriter writer, ValidationSourceSheet source, GeneratedSheetIndices? indices)
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        await writer.WriteStartElementAsync(null, "row", main).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "r", null, "1").ConfigureAwait(false);
        for (var i = source.FirstList; i <= source.LastList; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var band = projectionBands[i];
            var left = XlsxWriter.ColumnName(band.Columns.First);
            var right = XlsxWriter.ColumnName(band.Columns.Last);
            var range = $"{OpenFormula.QuoteSheet(band.Source)}!${left}${Invariant(band.Rows.First)}:${right}${Invariant(band.Rows.Last)}";
            var column = XlsxWriter.ColumnName(band.Column);
            await WriteProjectionCellAsync(writer, column, band.Rows.Length * band.Columns.Length, range).ConfigureAwait(false);
            if (band.Column == 1 && indices is not null) { await indices.WriteCellAsync(writer, 1).ConfigureAwait(false); }
        }
        if (source.Index == projectionErrorCell.Sheet)
        { await WriteProjectionErrorCellAsync(writer, XlsxWriter.ColumnName(projectionErrorCell.Column) + "1").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static Task WriteProjectionCellAsync(XmlWriter writer, string column, int height, string range)
        => WriteProjectedArrayAsync(writer, column, height, ProjectedListFormula(range), true);

    private static string ProjectedListFormula(string range) => $"_xlfn.TOCOL(IF(ISBLANK({range}),\"\",{range}))";

    private static async Task WriteProjectedArrayAsync(XmlWriter writer, string column, int height, string formula, bool dynamic)
    {
        await writer.WriteStartElementAsync(null, "c", SpreadsheetXml).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "r", null, column + "1").ConfigureAwait(false);
        if (dynamic) { await writer.WriteAttributeStringAsync(null, "cm", null, "1").ConfigureAwait(false); }
        await writer.WriteStartElementAsync(null, "f", SpreadsheetXml).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "t", null, "array").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "ref", null, column + "1:" + column + Invariant(height)).ConfigureAwait(false);
        await XlsxWriter.WriteTextAsync(writer, formula).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public static async Task WriteProjectionMetadataAsync(XmlWriter writer)
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string dynamicArray = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray";
        // Keep the full extent for fixed-array readers. Excel's dynamic-array
        // marker avoids materializing the entire empty array while opening.
        await writer.WriteStartElementAsync(null, "metadata", main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "metadataTypes", main).ConfigureAwait(false);
        await Attribute("count", "1").ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "metadataType", main).ConfigureAwait(false);
        await Attribute("name", "XLDAPR").ConfigureAwait(false);
        await Attribute("minSupportedVersion", "120000").ConfigureAwait(false);
        foreach (var flag in new[] { "copy", "pasteAll", "pasteValues", "merge", "splitFirst", "rowColShift",
            "clearFormats", "clearComments", "assign", "coerce", "cellMeta" })
        { await Attribute(flag, "1").ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false); // metadataType
        await writer.WriteEndElementAsync().ConfigureAwait(false); // metadataTypes
        await writer.WriteStartElementAsync(null, "futureMetadata", main).ConfigureAwait(false);
        await Attribute("name", "XLDAPR").ConfigureAwait(false);
        await Attribute("count", "1").ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "bk", main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "extLst", main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "ext", main).ConfigureAwait(false);
        await Attribute("uri", "{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}").ConfigureAwait(false);
        await writer.WriteStartElementAsync("xda", "dynamicArrayProperties", dynamicArray).ConfigureAwait(false);
        await Attribute("fDynamic", "1").ConfigureAwait(false);
        await Attribute("fCollapsed", "0").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false); // dynamicArrayProperties
        await writer.WriteEndElementAsync().ConfigureAwait(false); // ext
        await writer.WriteEndElementAsync().ConfigureAwait(false); // extLst
        await writer.WriteEndElementAsync().ConfigureAwait(false); // bk
        await writer.WriteEndElementAsync().ConfigureAwait(false); // futureMetadata
        await writer.WriteStartElementAsync(null, "cellMetadata", main).ConfigureAwait(false);
        await Attribute("count", "1").ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "bk", main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "rc", main).ConfigureAwait(false);
        await Attribute("t", "1").ConfigureAwait(false);
        await Attribute("v", "0").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false); // rc
        await writer.WriteEndElementAsync().ConfigureAwait(false); // bk
        await writer.WriteEndElementAsync().ConfigureAwait(false); // cellMetadata
        await writer.WriteEndElementAsync().ConfigureAwait(false); // metadata

        Task Attribute(string key, string value) => writer.WriteAttributeStringAsync(null, key, null, value);
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

    private readonly record struct Span(int First, int Last)
    {
        public bool Contains(int coordinate) => coordinate >= First && coordinate <= Last;
        public bool Empty => Last < First;
        public int Length => Last - First + 1;
        public Span Intersect(int first, int last) => new(Math.Max(first, First), Math.Min(last, Last));
    }

    private sealed class ProjectionBand(string source, Span columns, Span rows)
    {
        public string Source { get; } = source;
        public Span Columns { get; } = columns;
        public Span Rows { get; set; } = rows;
        public int Sheet { get; set; }
        public int Column { get; set; }
    }

    private sealed record ProjectionName(string Name, string Qualified, int Scope, ProjectionBand? Band, ValidationListRange Range);

    private readonly record struct ListAxis(int First, int Last, bool FirstFixed, bool LastFixed)
    {
        public bool Relative => !FirstFixed || !LastFixed;

        public static ListAxis Rows(ValidationListRange source)
            => Create(source.First.Row, source.Last.Row, source.First.FixedRow, source.Last.FixedRow, SheetGeometry.MaxRows);

        public static ListAxis Columns(ValidationListRange source)
            => Create(source.First.Column, source.Last.Column, source.First.FixedColumn, source.Last.FixedColumn, SheetGeometry.MaxColumns);

        private static ListAxis Create(int first, int last, bool firstFixed, bool lastFixed, int max)
        {
            if (firstFixed && first == 0) { return new(1, max, true, true); }
            return !firstFixed && lastFixed || firstFixed == lastFixed && first > last
                ? new(last, first, lastFixed, firstFixed) : new(first, last, firstFixed, lastFixed);
        }

        public Span At(int caller)
        {
            var a = FirstFixed ? First : caller + First;
            var b = LastFixed ? Last : caller + Last;
            return new(Math.Min(a, b), Math.Max(a, b));
        }

        public Span WithinGrid(int firstCaller, int lastCaller, int max)
        {
            var callers = new Span(firstCaller, lastCaller);
            if (!FirstFixed) { callers = callers.Intersect(1 - First, max - First); }
            if (!LastFixed) { callers = callers.Intersect(1 - Last, max - Last); }
            return callers;
        }

        public Span WithinLength(Span callers, int max)
        {
            if (FirstFixed == LastFixed) { return Last - First < max ? callers : new(1, 0); }
            return callers.Intersect(First - Last - max + 1, First - Last + max - 1);
        }

        public int LastCallerAt(int endpoint)
            => LastFixed ? int.MaxValue : endpoint - Last;

        public (string First, string Last, string Count) CallerFormula(string caller)
        {
            if (!Relative) { return (Invariant(First), Invariant(Last), Invariant(Last - First + 1)); }
            var first = FirstFixed ? Invariant(First) : Shift(First);
            var last = Shift(Last);
            return FirstFixed ? ($"MIN({first},{last})", $"MAX({first},{last})", $"(ABS({last}-{first})+1)")
                : (first, last, Invariant(Last - First + 1));

            string Shift(int offset) => offset == 0 ? caller : caller + (offset > 0 ? "+" : "") + Invariant(offset);
        }
    }
}
