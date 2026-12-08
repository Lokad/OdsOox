using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct TypedForeignValidationVector(ValidationListRange Source, string Recipient, int Count);

internal sealed partial class SpreadsheetValidations
{
    private const string ListCondition = "cell-content-is-in-list(";
    private const int SmallTypedVectorReserve = 48;
    private const int MediumTypedVectorReserve = 96;
    private const int LargeTypedVectorReserve = 256;
    private const int ExtendedTypedVectorReserve = 1_024;
    // A:F are used by the shared validation tracker and generated sheet indices.
    private const int TypedVectorFirstColumn = 7;
    private readonly Dictionary<ValidationListRange, TypedVectorProjection> typedVectorProjections = [];

    private int typedVectorRows;
    private int nextTypedVectorColumn = TypedVectorFirstColumn;

    public bool HasTypedForeignLists => typedVectorRows != 0;
    public bool HasTypedForeignSpills { get; private set; }

    internal static bool IsDirectTypedListCondition(string? condition)
    {
        var source = condition.AsSpan();
        var call = source.IndexOf(ListCondition, StringComparison.Ordinal);
        return call >= 0 && source[(call + ListCondition.Length)..].TrimStart().StartsWith("[", StringComparison.Ordinal);
    }

    private TypedForeignValidationVector? ReadTypedForeignVector(ValidationCondition? condition, string? basis)
    {
        if (basis is null || OpenFormula.ReadNameAliasBasis(basis) is not { } authoredRecipient
            || formulas.ValidationSourceSheet(authoredRecipient) is not { } recipient
            || condition is not { Type: "list", First: ReferencedValidationOperand { ResolvedSource: ReferencedValidationSource
                { Kind: ValidationFormulaKind.ListReference, Scoped: false, ListRange:
                    { IsVector: true, HasRelativeAxes: false, Sheet: { } sheet,
                        First: { Column: > 0, Row: > 0 } first, Last: var last } range } } }
            || formulas.ValidationSourceSheet(sheet) is not { } owner
            || string.Equals(owner, recipient, StringComparison.OrdinalIgnoreCase))
        { return null; }

        var count = last.Column - first.Column + last.Row - first.Row + 1;
        return count > 1 ? new(range with { Sheet = owner }, recipient, count) : null;
    }

    public BoundValidation? BindTypedForeignVector(ValidationRange binding, string recipient)
    {
        if (binding.Rule.TypedForeignVector is not { } vector || binding.Rule.ShowList
            || !string.Equals(vector.Recipient, recipient, StringComparison.OrdinalIgnoreCase))
        { return null; }

        if (!typedVectorProjections.TryGetValue(vector.Source, out var projection))
        {
            context.Cell = XlsxWriter.Address(binding.FirstColumn, binding.FirstRow);
            var spill = vector.Count > FixedVectorReserve;
            var columns = spill ? 3 : 2;
            if (nextTypedVectorColumn > SheetGeometry.MaxColumns - columns + 1)
            {
                context.Unsupported("The typed foreign list cannot fit on the validation helper sheet. The original list reference is retained.");
                return null;
            }
            var reserve = vector.Count switch
            {
                <= SmallTypedVectorReserve => SmallTypedVectorReserve,
                <= MediumTypedVectorReserve => MediumTypedVectorReserve,
                <= LargeTypedVectorReserve => LargeTypedVectorReserve,
                <= ExtendedTypedVectorReserve => ExtendedTypedVectorReserve,
                _ => FixedVectorReserve
            };
            if (spill)
            {
                context.Unsupported("This hidden foreign list needs dynamic arrays in Excel to keep its live typed membership. Other editors may evaluate the rule differently.");
            }
            else
            {
                context.Unsupported($"This hidden foreign list reserves {reserve} live entries. If its source grows beyond the reserve, the rule rejects nonempty entries.");
            }
            var box = vector.Source.Address(recipient, binding)!;
            Retain(768 + box.Length);
            var columnIndex = nextTypedVectorColumn;
            nextTypedVectorColumn += columns;
            var helper = temporalSheet ??= ReserveTemporalSheetName();
            var horizontal = vector.Source.First.Row == vector.Source.Last.Row;
            var tracksEmptyMembers = horizontal || reserve > ExtendedTypedVectorReserve;
            var rule = spill ? BuildTypedSpillRule(helper, columnIndex) : BuildTypedVectorRule(helper, columnIndex, reserve, tracksEmptyMembers);
            projection = new(box, columnIndex, spill ? vector.Count : reserve, horizontal, tracksEmptyMembers, spill, rule);
            typedVectorProjections.Add(vector.Source, projection);
            typedVectorRows = Math.Max(typedVectorRows, spill ? 1 : reserve + 1);
            HasTypedForeignSpills |= spill;
        }
        return new(binding, projection.Rule) { UsesExtendedList = true, UsesTypedMembership = true };
    }

    private static string BuildTypedVectorRule(string helper, int columnIndex, int reserve, bool tracksEmptyMembers)
    {
        var sheet = OpenFormula.QuoteSheet(helper);
        var textColumn = XlsxWriter.ColumnName(columnIndex);
        var numberColumn = XlsxWriter.ColumnName(columnIndex + 1);
        var last = Invariant(reserve);
        var overflow = $"{sheet}!${textColumn}${Invariant(reserve + 1)}";
        // A missing source still permits a physically empty cell. Qualified
        // shapes test formula-empty membership against the entire live source.
        var acceptsEmptyText = tracksEmptyMembers ? $"{sheet}!${numberColumn}${Invariant(reserve + 1)}" : $"NOT(ISERROR({overflow}))";
        return BuildTypedMembershipRule($"INDEX({sheet}!${textColumn}$1:${textColumn}${last},0,1)",
            $"INDEX({sheet}!${numberColumn}$1:${numberColumn}${last},0,1)", acceptsEmptyText, overflow);
    }

    private static string BuildTypedSpillRule(string helper, int columnIndex)
    {
        var sheet = OpenFormula.QuoteSheet(helper);
        var controlColumn = XlsxWriter.ColumnName(columnIndex + 2);
        return BuildTypedMembershipRule(SpilledRange(columnIndex), SpilledRange(columnIndex + 1),
            $"{sheet}!${controlColumn}$1", null);

        string SpilledRange(int column) => $"_xlfn.ANCHORARRAY({sheet}!${XlsxWriter.ColumnName(column)}$1)";
    }

    private static string BuildTypedMembershipRule(string textRange, string numberRange, string acceptsEmptyText, string? overflow)
    {
        const string cell = "INDEX($1:$1048576,ROW(),COLUMN())";
        var text = $"_xlfn.XMATCH({cell},{textRange},0)";
        var number = $"_xlfn.XMATCH(IFERROR({cell}+0,0),{numberRange},0)";
        var emptyText = $$"""IFERROR(AND(ISTEXT({{cell}}),{{cell}}=""),FALSE())""";
        var matches = $"ISNUMBER(IF(ISTEXT({cell}),{text},{number}))";
        if (overflow is not null) { matches = $"IF({overflow},FALSE(),{matches})"; }
        return $"IF(ISBLANK({cell}),TRUE(),IFERROR(IF({emptyText},{acceptsEmptyText},{matches}),FALSE()))";
    }

    private async Task WriteTypedVectorCellsAsync(XmlWriter writer, int row, string index)
    {
        foreach (var projection in typedVectorProjections.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (projection.Spill)
            {
                if (row == 1) { await WriteTypedVectorSpillsAsync(writer, projection).ConfigureAwait(false); }
                continue;
            }
            if (row > projection.Reserve + 1) { continue; }
            var text = XlsxWriter.ColumnName(projection.Column) + index;
            if (row > projection.Reserve)
            {
                var span = projection.Horizontal ? "COLUMNS" : "ROWS";
                await WriteFixedProjectionFormulaAsync(writer, text, $"{span}({projection.Box})>{Invariant(projection.Reserve)}").ConfigureAwait(false);
                if (projection.TracksEmptyMembers)
                {
                    var empty = XlsxWriter.ColumnName(projection.Column + 1) + index;
                    await WriteFixedProjectionFormulaAsync(writer, empty, $"COUNTBLANK({projection.Box})>0").ConfigureAwait(false);
                }
                continue;
            }

            var coordinates = projection.Horizontal ? $"1,{index}" : $"{index},1";
            var value = $"INDEX({projection.Box},{coordinates})";
            var numbers = XlsxWriter.ColumnName(projection.Column + 1) + index;
            await WriteFixedProjectionFormulaAsync(writer, text, TypedTextValues(value)).ConfigureAwait(false);
            await WriteFixedProjectionFormulaAsync(writer, numbers, TypedNumberValues(value, false)).ConfigureAwait(false);
        }
    }

    private static async Task WriteTypedVectorSpillsAsync(XmlWriter writer, TypedVectorProjection projection)
    {
        var text = XlsxWriter.ColumnName(projection.Column);
        var numbers = XlsxWriter.ColumnName(projection.Column + 1);
        var empty = XlsxWriter.ColumnName(projection.Column + 2);
        await WriteProjectedArrayAsync(writer, text, projection.Reserve, TypedTextValues(projection.Box), true).ConfigureAwait(false);
        await WriteProjectedArrayAsync(writer, numbers, projection.Reserve, TypedNumberValues(projection.Box, true), true).ConfigureAwait(false);
        await WriteFixedProjectionFormulaAsync(writer, empty + "1", $"COUNTBLANK({projection.Box})>0").ConfigureAwait(false);
    }

    // Keep the text and numeric searches separate. A numeric zero in
    // the text vector would match text "0" in Calc.
    private static string TypedTextValues(string value) => $$"""IFERROR(IF(ISTEXT({{value}}),{{value}},""),"")""";

    private static string TypedNumberValues(string value, bool array)
    {
        var numeric = array ? $"ISNUMBER({value})+ISLOGICAL({value})" : $"OR(ISNUMBER({value}),ISLOGICAL({value}))";
        return $$"""IFERROR(IF({{numeric}},{{value}}+0,""),"")""";
    }

    private sealed record TypedVectorProjection(string Box, int Column, int Reserve, bool Horizontal, bool TracksEmptyMembers, bool Spill, string Rule);
}
