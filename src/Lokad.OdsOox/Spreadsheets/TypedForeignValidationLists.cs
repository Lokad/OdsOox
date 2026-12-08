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

    public bool HasTypedForeignLists => typedVectorRows != 0;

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
        return count is > 1 and <= FixedVectorReserve ? new(range with { Sheet = owner }, recipient, count) : null;
    }

    public BoundValidation? BindTypedForeignVector(ValidationRange binding, string recipient)
    {
        if (binding.Rule.TypedForeignVector is not { } vector || binding.Rule.ShowList
            || !string.Equals(vector.Recipient, recipient, StringComparison.OrdinalIgnoreCase))
        { return null; }

        if (!typedVectorProjections.TryGetValue(vector.Source, out var projection))
        {
            context.Cell = XlsxWriter.Address(binding.FirstColumn, binding.FirstRow);
            if (typedVectorProjections.Count >= (SheetGeometry.MaxColumns - TypedVectorFirstColumn + 1) / 2)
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
            context.Unsupported($"This hidden foreign list reserves {reserve} live entries. If its source grows beyond the reserve, the rule rejects nonempty entries.");
            var box = vector.Source.Address(recipient, binding)!;
            Retain(768 + box.Length);
            var columnIndex = TypedVectorFirstColumn + typedVectorProjections.Count * 2;
            var helper = temporalSheet ??= ReserveTemporalSheetName();
            var horizontal = vector.Source.First.Row == vector.Source.Last.Row;
            var tracksEmptyMembers = horizontal || reserve > ExtendedTypedVectorReserve;
            projection = new(box, columnIndex, reserve, horizontal, tracksEmptyMembers,
                BuildTypedVectorRule(helper, columnIndex, reserve, tracksEmptyMembers));
            typedVectorProjections.Add(vector.Source, projection);
            typedVectorRows = Math.Max(typedVectorRows, reserve + 1);
        }
        return new(binding, projection.Rule) { UsesExtendedList = true, UsesTypedMembership = true };
    }

    private static string BuildTypedVectorRule(string helper, int columnIndex, int reserve, bool tracksEmptyMembers)
    {
        const string cell = "INDEX($1:$1048576,ROW(),COLUMN())";
        var sheet = OpenFormula.QuoteSheet(helper);
        var textColumn = XlsxWriter.ColumnName(columnIndex);
        var numberColumn = XlsxWriter.ColumnName(columnIndex + 1);
        var last = Invariant(reserve);
        var overflow = $"{sheet}!${textColumn}${Invariant(reserve + 1)}";
        var text = $"_xlfn.XMATCH({cell},INDEX({sheet}!${textColumn}$1:${textColumn}${last},0,1),0)";
        var number = $"_xlfn.XMATCH(IFERROR({cell}+0,0),INDEX({sheet}!${numberColumn}$1:${numberColumn}${last},0,1),0)";
        var emptyText = $$"""IFERROR(AND(ISTEXT({{cell}}),{{cell}}=""),FALSE())""";
        var matches = $"ISNUMBER(IF(ISTEXT({cell}),{text},{number}))";
        // A missing source still permits a physically empty cell. Qualified
        // shapes test formula-empty membership against the entire live source.
        var acceptsEmptyText = tracksEmptyMembers ? $"{sheet}!${numberColumn}${Invariant(reserve + 1)}" : $"NOT(ISERROR({overflow}))";
        return $"IF(ISBLANK({cell}),TRUE(),IFERROR(IF({emptyText},{acceptsEmptyText},IF({overflow},FALSE(),{matches})),FALSE()))";
    }

    private async Task WriteTypedVectorCellsAsync(XmlWriter writer, int row, string index)
    {
        foreach (var projection in typedVectorProjections.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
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
            // Keep the text and numeric searches separate. A numeric zero in
            // the text vector would match text "0" in Calc.
            await WriteFixedProjectionFormulaAsync(writer, text, $$"""IFERROR(IF(ISTEXT({{value}}),{{value}},""),"")""").ConfigureAwait(false);
            await WriteFixedProjectionFormulaAsync(writer, numbers,
                $$"""IFERROR(IF(OR(ISNUMBER({{value}}),ISLOGICAL({{value}})),{{value}}+0,""),"")""").ConfigureAwait(false);
        }
    }

    private sealed record TypedVectorProjection(string Box, int Column, int Reserve, bool Horizontal, bool TracksEmptyMembers, string Rule);
}
