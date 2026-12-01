using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class SpreadsheetValidations
{
    private const int FixedProjectionReserve = 256;
    private const int FixedProjectionColumns = 4;
    private const int FixedProjectionFirstColumn = 4;
    private const int FixedProjectionErrorOffset = 3;
    private readonly Dictionary<string, Dictionary<(Span Columns, Span Rows), FixedProjection>> fixedProjectionSources
        = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FixedProjection> fixedProjections = [];

    private BoundValidation BindFixedProjection(ValidationRange binding, string sheet, Span columns, Span rows)
    {
        if (!fixedProjectionSources.TryGetValue(sheet, out var sources))
        {
            Retain(128 + sheet.Length);
            sources = [];
            fixedProjectionSources.Add(sheet, sources);
        }

        if (!sources.TryGetValue((columns, rows), out var projection))
        {
            context.Cell = XlsxWriter.Address(binding.FirstColumn, binding.FirstRow);
            context.Unsupported($"This rectangular list reserves {FixedProjectionReserve} entries in Calc. If the source grows beyond the reserve, Calc treats nonempty entries as invalid.");
            // Charge the plan, lookup, named ranges, and transient formula text. The
            // reserve is an array extent, with one serialized formula.
            Retain(384 + sheet.Length);
            var name = "_OdsOox.ValidationFixed" + Invariant(fixedProjections.Count + 1);
            projection = new(sheet, columns, rows, name);
            sources.Add((columns, rows), projection);
            fixedProjections.Add(projection);
        }

        return new(binding, projection.Rule) { UsesExtendedList = true };
    }

    private void PlanFixedProjectionSheets(SheetNames workbook, ref int candidate)
    {
        const int perSheet = (SheetGeometry.MaxColumns - FixedProjectionFirstColumn + 1) / FixedProjectionColumns;
        for (var first = 0; first < fixedProjections.Count; first += perSheet)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var sheet = workbook.AddAuxiliary(SourceSheetPrefix, ref candidate);
            var last = first + Math.Min(perSheet, fixedProjections.Count - first) - 1;
            sourceSheets.Add(new(sheet, first, last, ValidationSourceKind.FixedProjection));
            for (var index = first; index <= last; index++)
            {
                var projection = fixedProjections[index];
                projection.Sheet = sheet;
                projection.Column = FixedProjectionFirstColumn + (index - first) * FixedProjectionColumns;
            }
        }
    }

    private IEnumerable<DefinedFormula> FixedProjectionNames(SheetNames workbook)
    {
        foreach (var projection in fixedProjections)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var sourceSheet = OpenFormula.QuoteSheet(projection.Source);
            var start = XlsxWriter.ColumnName(projection.Columns.First);
            var end = XlsxWriter.ColumnName(projection.Columns.Last);
            var auxiliary = OpenFormula.QuoteSheet(workbook.Names[projection.Sheet - 1]);
            var spill = XlsxWriter.ColumnName(projection.Column);
            var scalar = XlsxWriter.ColumnName(projection.Column + 2);
            yield return new(projection.Name + ".Box", null,
                $"{sourceSheet}!${start}${Invariant(projection.Rows.First)}:${end}${Invariant(projection.Rows.Last)}");
            yield return new(projection.Name + ".Slots", null, $"{auxiliary}!${spill}$1");
            yield return new(projection.Name + ".Count", null, $"{auxiliary}!${scalar}$1");
            yield return new(projection.Name + ".Overflow", null, $"{auxiliary}!${scalar}$2");
        }
    }

    private async Task<int> WriteFixedProjectionAsync(XmlWriter writer, ValidationSourceSheet source, GeneratedSheetIndices? indices)
    {
        for (var row = 1; row <= 3; row++)
        {
            await writer.WriteStartElementAsync(null, "row", SpreadsheetXml).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, Invariant(row)).ConfigureAwait(false);
            if (indices is not null) { await indices.WriteCellAsync(writer, row).ConfigureAwait(false); }
            for (var index = source.FirstList; index <= source.LastList; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var projection = fixedProjections[index];
                var scalar = XlsxWriter.ColumnName(projection.Column + 2);
                var box = projection.Name + ".Box";
                if (row == 1)
                {
                    await WriteProjectionCellAsync(writer, XlsxWriter.ColumnName(projection.Column), FixedProjectionReserve, box).ConfigureAwait(false);
                    await WriteFormulaAsync(scalar + "1", $"ROWS({box})*COLUMNS({box})").ConfigureAwait(false);
                    var error = XlsxWriter.ColumnName(projection.Column + FixedProjectionErrorOffset) + "1";
                    await WriteProjectionErrorCellAsync(writer, error).ConfigureAwait(false);
                }
                else if (row == 2)
                {
                    // The native row bound also applies to Excel's dynamic spill.
                    await WriteFormulaAsync(scalar + "2",
                        $"OR({scalar}1>{Invariant(SheetGeometry.MaxRows)},AND({scalar}3,{scalar}1>{Invariant(FixedProjectionReserve)}))").ConfigureAwait(false);
                }
                else
                {
                    await WriteFormulaAsync(scalar + "3", OpenFormula.CalcRegexAvailable).ConfigureAwait(false);
                }
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        return 3;

        async Task WriteFormulaAsync(string address, string formula)
        {
            await writer.WriteStartElementAsync(null, "c", SpreadsheetXml).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
            await writer.WriteElementStringAsync(null, "f", SpreadsheetXml, formula).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    private sealed class FixedProjection(string source, Span columns, Span rows, string name)
    {
        public string Source { get; } = source;
        public Span Columns { get; } = columns;
        public Span Rows { get; } = rows;
        public string Name { get; } = name;
        public string Rule { get; } = $"OFFSET({name}.Slots,0,IF({name}.Overflow,{FixedProjectionErrorOffset},0),"
            + $"IF({name}.Overflow,1,{name}.Count),1)";
        public int Sheet { get; set; }
        public int Column { get; set; }
    }
}
