using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class SpreadsheetValidations
{
    private const int FixedProjectionReserve = 256;
    private const int FixedVectorReserve = 16_384;
    private const int FixedProjectionColumns = 4;
    private const int FixedProjectionFirstColumn = 4;
    private const int FixedProjectionEmptyOffset = 1;
    private const int FixedProjectionErrorOffset = 3;
    private readonly Dictionary<string, Dictionary<(Span Columns, Span Rows, bool MatchEmpty), FixedProjection>> fixedProjectionSources
        = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FixedProjection> fixedProjections = [];
    private Dictionary<(string? Scope, string Name, bool MatchEmpty), FixedProjection>? namedFixedProjections;

    private BoundValidation BindFixedProjection(ValidationRange binding, string sheet, Span columns, Span rows)
    {
        if (!fixedProjectionSources.TryGetValue(sheet, out var sources))
        {
            Retain(128 + sheet.Length);
            sources = [];
            fixedProjectionSources.Add(sheet, sources);
        }

        var matchEmpty = binding.Rule.RequiresFixedProjection && binding.Rule.AllowEmpty;
        var key = (columns, rows, matchEmpty);
        if (!sources.TryGetValue(key, out var projection))
        {
            context.Cell = XlsxWriter.Address(binding.FirstColumn, binding.FirstRow);
            context.Unsupported($"This rectangular list reserves {FixedProjectionReserve} entries in Calc. If the source grows beyond the reserve, Calc treats nonempty entries as invalid.");
            var sourceSheet = OpenFormula.QuoteSheet(sheet);
            var start = XlsxWriter.ColumnName(columns.First);
            var end = XlsxWriter.ColumnName(columns.Last);
            var box = $"{sourceSheet}!${start}${Invariant(rows.First)}:${end}${Invariant(rows.Last)}";
            projection = RegisterFixedProjection(box, localBox: false, filter: null,
                emptyRecipient: matchEmpty ? CurrentValidationCell : null, stabilizeCalc: false, vector: false);
            sources.Add(key, projection);
        }

        return new(binding, projection.Rule) { UsesExtendedList = true };
    }

    public BoundValidation? BindNamedFixedProjection(ValidationRange binding, NamedValidationRange source, bool automaticCalculation)
    {
        var reserve = source.Vector ? FixedVectorReserve : FixedProjectionReserve;
        if (!automaticCalculation || source.Cells > reserve)
        {
            context.Cell = XlsxWriter.Address(binding.FirstColumn, binding.FirstRow);
            var reason = !automaticCalculation ? "requires automatic calculation"
                : $"exceeds the {reserve}-entry initial Calc reserve";
            var shape = source.Vector ? "vector" : "rectangular";
            context.Unsupported($"The named {shape} validation list '{DisplayName()}' {reason}; its binding is omitted.");
            return null;
        }
        // The case-insensitive name resolver supplies the authored spelling of both key parts.
        var matchEmpty = binding.Rule.RequiresFixedProjection && binding.Rule.AllowEmpty;
        var stabilizeCalc = matchEmpty && source.ChainedWorkbookAlias;
        var key = (source.Scope, source.Name, matchEmpty);
        if (namedFixedProjections is null || !namedFixedProjections.TryGetValue(key, out var projection))
        {
            context.Cell = XlsxWriter.Address(binding.FirstColumn, binding.FirstRow);
            var editorDifferences = stabilizeCalc
                ? " Excel can make different membership decisions for Boolean values, the numbers zero and one, and stored errors."
                : source.ChainedWorkbookAlias
                    ? " After retargeting to a larger rectangle, newly addressed entries may require saving and reopening in Calc."
                        + " Excel can accept physically blank cells and can make different membership decisions for Boolean values,"
                        + " the numbers zero and one, and stored errors."
                    : "";
            if (source.Vector)
            {
                var scopedEdits = source.Scope is null ? "" : " Excel validation for copied or edited worksheet-local names in this profile has not been qualified.";
                context.Unsupported($"The named vector validation list '{DisplayName()}' reserves {FixedVectorReserve} entries. Excel can reject eligible Boolean values, zero, one, and error values entered in a validated cell. Growth beyond the reserve invalidates nonempty entries.{scopedEdits}");
            }
            else
            {
                context.Unsupported($"The named rectangular validation list '{DisplayName()}' requires a {FixedProjectionReserve}-entry Calc reserve for native membership. If the source grows beyond the reserve, Calc treats nonempty entries as invalid.{editorDifferences}");
            }
            if (matchEmpty && source.WorksheetAlias)
            {
                context.Unsupported($"Excel can make different membership decisions for Boolean values, the numbers zero and one, and stored errors in the named rectangular validation list '{DisplayName()}'.");
            }
            var box = source.Scope is { } owner ? $"{OpenFormula.QuoteSheet(owner)}!{source.Name}" : source.Name;
            projection = RegisterFixedProjection(box, source.LocalProjectionBox, filter: null,
                emptyRecipient: matchEmpty ? CurrentValidationCell : null, stabilizeCalc, source.Vector);
            formulas.UseFixedValidationAlias(source);
            (namedFixedProjections ??= []).Add(key, projection);
        }
        return new(binding, projection.Rule) { UsesExtendedList = true };

        string DisplayName() => source.Scope is { } scope ? $"{scope}!{source.Name}" : source.Name;
    }

    private FixedProjection RegisterFixedProjection(string box, bool localBox, FilteredValidationList? filter,
        string? emptyRecipient, bool stabilizeCalc, bool vector)
    {
        // Charge the plan, lookup, named ranges, and transient formula text. The
        // reserve is an array extent, with one serialized formula.
        Retain(384 + box.Length + (emptyRecipient is null ? 0 : 256 + emptyRecipient.Length));
        var name = "_OdsOox.ValidationFixed" + Invariant(fixedProjections.Count + 1);
        var projection = new FixedProjection(box, name, localBox, filter, emptyRecipient, stabilizeCalc, vector);
        fixedProjections.Add(projection);
        return projection;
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
            var auxiliary = OpenFormula.QuoteSheet(workbook.Names[projection.Sheet - 1]);
            var spill = XlsxWriter.ColumnName(projection.Column);
            var filtered = projection.Filter is not null;
            var scalar = XlsxWriter.ColumnName(projection.Column + (filtered ? 3 : 2));
            if (!filtered)
            {
                // Only formulas on the projection sheet use Box. Its local scope
                // prevents Calc from resolving a shadow on the first authored sheet.
                yield return new(projection.Name + ".Box", projection.LocalBox ? projection.Sheet - 1 : null, projection.Box);
            }
            yield return new(projection.Name + ".Slots", null, $"{auxiliary}!${spill}$1");
            yield return new(projection.Name + ".Count", null, $"{auxiliary}!${scalar}{(filtered ? "$3" : "$1")}");
            yield return new(projection.Name + ".Overflow", null, $"{auxiliary}!${scalar}{(filtered ? "$1" : "$2")}");
        }
    }

    private async Task<int> WriteFixedProjectionAsync(XmlWriter writer, ValidationSourceSheet source, GeneratedSheetIndices? indices)
    {
        var lastRow = 3;
        for (var index = source.FirstList; index <= source.LastList; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (fixedProjections[index].Filter is { } filter) { lastRow = Math.Max(lastRow, filter.Entries + 2); }
        }
        for (var row = 1; row <= lastRow; row++)
        {
            await writer.WriteStartElementAsync(null, "row", SpreadsheetXml).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync(null, "r", null, Invariant(row)).ConfigureAwait(false);
            if (indices is not null) { await indices.WriteCellAsync(writer, row).ConfigureAwait(false); }
            for (var index = source.FirstList; index <= source.LastList; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var projection = fixedProjections[index];
                if (projection.Filter is { } filter)
                {
                    if (row <= filter.Entries + 2)
                    { await WriteFilteredValidationRowAsync(writer, projection.Column, row, filter).ConfigureAwait(false); }
                    continue;
                }
                var scalar = XlsxWriter.ColumnName(projection.Column + 2);
                var box = projection.Name + ".Box";
                if (row == 1)
                {
                    var column = XlsxWriter.ColumnName(projection.Column);
                    if (projection.MatchEmpty)
                    {
                        // An empty slot in the whole source can bypass Excel's membership check.
                        // Expose the original empty slots only to recipients that evaluate to empty.
                        var masked = $"_xlfn.TOCOL(IF(IFERROR({box}=\"\",FALSE()),NA(),{box}))";
                        var unmasked = XlsxWriter.ColumnName(projection.Column + FixedProjectionEmptyOffset);
                        if (projection.Vector)
                        {
                            await WriteProjectedArrayAsync(writer, column, FixedVectorReserve,
                                PadVectorInCalc(masked, box), true).ConfigureAwait(false);
                            await WriteProjectedArrayAsync(writer, unmasked, FixedVectorReserve,
                                PadVectorInCalc(ProjectedListFormula(box), box), true).ConfigureAwait(false);
                        }
                        else if (projection.StabilizeCalc)
                        {
                            // Keep the Calc array at its reserved height through name edits.
                            // Excel keeps the original unpadded spills and rule.
                            var original = ProjectedListFormula(box);
                            await WriteProjectedArrayAsync(writer, column, FixedProjectionReserve,
                                StableCalcSpill(masked, scalar), true).ConfigureAwait(false);
                            await WriteProjectedArrayAsync(writer, unmasked, FixedProjectionReserve,
                                StableCalcSpill(original, scalar), true).ConfigureAwait(false);
                        }
                        else
                        {
                            await WriteProjectedArrayAsync(writer, column, FixedProjectionReserve, masked, true).ConfigureAwait(false);
                            await WriteProjectionCellAsync(writer, unmasked, FixedProjectionReserve, box).ConfigureAwait(false);
                        }
                    }
                    else { await WriteProjectionCellAsync(writer, column, FixedProjectionReserve, box).ConfigureAwait(false); }
                    await WriteFixedProjectionFormulaAsync(writer, scalar + "1", $"ROWS({box})*COLUMNS({box})").ConfigureAwait(false);
                    var error = XlsxWriter.ColumnName(projection.Column + FixedProjectionErrorOffset) + "1";
                    await WriteProjectionErrorCellAsync(writer, error).ConfigureAwait(false);
                }
                else if (row == 2)
                {
                    // The native row bound also applies to Excel's dynamic spill.
                    var overflow = projection.Vector ? $"{scalar}1>{Invariant(FixedVectorReserve)}"
                        : $"OR({scalar}1>{Invariant(SheetGeometry.MaxRows)},AND({scalar}3,{scalar}1>{Invariant(FixedProjectionReserve)}))";
                    await WriteFixedProjectionFormulaAsync(writer, scalar + "2", overflow).ConfigureAwait(false);
                }
                else if (!projection.Vector)
                {
                    await WriteFixedProjectionFormulaAsync(writer, scalar + "3", OpenFormula.CalcRegexAvailable).ConfigureAwait(false);
                }
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        return lastRow;
    }

    private static string PadVectorInCalc(string spill, string box)
        => $"_xlfn.EXPAND({spill},MAX(ROWS({box})*COLUMNS({box}),IF({OpenFormula.CalcRegexAvailable},{Invariant(FixedVectorReserve)},0)),1,\"\")";

    private static string StableCalcSpill(string spill, string scalar)
        => $"IF({scalar}3,_xlfn.VSTACK({spill},IF(_xlfn.SEQUENCE(MAX(1,{Invariant(FixedProjectionReserve)}-{scalar}1))>0,\"\",\"\")),{spill})";

    private static async Task WriteFixedProjectionFormulaAsync(XmlWriter writer, string address, string formula)
    {
        await writer.WriteStartElementAsync(null, "c", SpreadsheetXml).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "r", null, address).ConfigureAwait(false);
        await writer.WriteElementStringAsync(null, "f", SpreadsheetXml, formula).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private sealed class FixedProjection(string box, string name, bool localBox, FilteredValidationList? filter,
        string? emptyRecipient, bool stabilizeCalc, bool vector)
    {
        public string Box { get; } = box;
        public bool StabilizeCalc { get; } = stabilizeCalc;
        public bool Vector { get; } = vector;
        public bool LocalBox { get; } = localBox;
        public string Name { get; } = name;
        public FilteredValidationList? Filter { get; } = filter;
        public bool MatchEmpty { get; } = emptyRecipient is not null;
        public string Rule { get; } = BuildRule(name, filter, emptyRecipient);

        private static string BuildRule(string name, FilteredValidationList? filter, string? emptyRecipient)
        {
            var row = filter is null ? "0" : $"IF({name}.Overflow,1,0)";
            var column = emptyRecipient is null ? "0" : $"IF(IFERROR({emptyRecipient}=\"\",FALSE()),{FixedProjectionEmptyOffset},0)";
            return $"OFFSET({name}.Slots,{row},IF({name}.Overflow,{FixedProjectionErrorOffset},{column}),"
                + $"IF({name}.Overflow,1,{name}.Count),1)";
        }
        public int Sheet { get; set; }
        public int Column { get; set; }
    }
}
