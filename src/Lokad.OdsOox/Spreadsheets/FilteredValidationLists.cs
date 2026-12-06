using System.Xml;

namespace Lokad.OdsOox;

internal enum FilteredValidationFallbackKind { Text, Number, Boolean }
internal readonly record struct FilteredValidationFallback(FilteredValidationFallbackKind Kind, string Value);
internal readonly record struct FilteredValidationInput(string Values, string Masks, int Entries, bool Horizontal,
    FilteredValidationFallback? Fallback);

internal sealed record FilteredValidationList(FilteredValidationInput Input) : ValidationOperand
{
    public int Entries => Input.Entries;
}

internal sealed partial class SpreadsheetValidations
{
    private Dictionary<FilteredValidationInput, FixedProjection>? filteredProjections;

    private FilteredValidationList? ReadFilteredValidationList(ReadOnlySpan<char> body, bool allowEmpty)
    {
        const string prefix = OpenFormula.Filter + "(";
        if (!body.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || body[^1] != ')') { return null; }
        Bound(body.Length, 8192, "A validation source reference exceeds the native formula bound.");
        var source = body[prefix.Length..^1].TrimStart();
        if (!ReadRange(ref source, out var valueRange, out var sheet) || !SpreadsheetConditionSyntax.Take(ref source, ";")
            || !ReadRange(ref source, out var maskRange, out var maskSheet)
            || valueRange is not { } values || maskRange is not { } mask
            || sheet is null || maskSheet is null || formulas.ValidationSourceSheet(sheet) is not { } originalSheet)
        { return null; }
        var horizontal = values.Rows == 1;
        if (horizontal
            ? values.Columns <= 1 || mask.Rows != 1 || values.Columns != mask.Columns || values.Left != mask.Left
            : values.Columns != 1 || mask.Columns != 1 || values.Rows != mask.Rows || values.Top != mask.Top)
        { return null; }
        var sameSheet = string.Equals(sheet, maskSheet, StringComparison.OrdinalIgnoreCase);
        var originalMaskSheet = sameSheet ? originalSheet : formulas.ValidationSourceSheet(maskSheet);
        if (originalMaskSheet is null) { return null; }
        scoped ReadOnlySpan<char> literal = default;
        var length = 0;
        var fallbackKind = FilteredValidationFallbackKind.Text;
        // Excel can bypass list membership when its entire source is empty and blanks are allowed.
        var hasFallback = !source.IsEmpty;
        if (hasFallback)
        {
            if (!SpreadsheetConditionSyntax.Take(ref source, ";")) { return null; }
            if (ReadEntry(ref source, out literal, out length))
            {
                if (allowEmpty && length == 0 || !source.IsEmpty) { return null; }
            }
            else
            {
                var scalar = source.TrimEnd();
                var isTrue = scalar.Equals("TRUE()", StringComparison.OrdinalIgnoreCase);
                if (TryNumber(scalar, out _))
                {
                    literal = scalar[0] == '+' ? scalar[1..] : scalar;
                    fallbackKind = FilteredValidationFallbackKind.Number;
                }
                else if (isTrue || scalar.Equals("FALSE()", StringComparison.OrdinalIgnoreCase))
                {
                    literal = isTrue ? "1" : "0";
                    fallbackKind = FilteredValidationFallbackKind.Boolean;
                }
                else { return null; }
                length = literal.Length;
            }
        }
        var qualifier = OpenFormula.QuoteSheet(originalSheet);
        var valueReference = SourceRange(values, qualifier);
        var maskReference = SourceRange(mask, sameSheet ? qualifier : OpenFormula.QuoteSheet(originalMaskSheet));
        Retain(128 + (long)length + valueReference.Length + maskReference.Length);
        FilteredValidationFallback? fallback = null;
        if (hasFallback)
        {
            var value = literal.ToString();
            fallback = new(fallbackKind, fallbackKind == FilteredValidationFallbackKind.Text
                ? value.Replace("\"\"", "\"", StringComparison.Ordinal) : value);
        }
        return new(new(valueReference, maskReference, horizontal ? values.Columns : values.Rows, horizontal, fallback));

        static string SourceRange(LookupRangeBounds area, string qualifier)
        {
            var left = XlsxWriter.ColumnName(area.Left);
            var right = area.Columns == 1 ? left : XlsxWriter.ColumnName(area.Left + area.Columns - 1);
            return $"{qualifier}!${left}${Invariant(area.Top)}:${right}${Invariant(area.Top + area.Rows - 1)}";
        }

        static bool ReadRange(ref ReadOnlySpan<char> rest, out LookupRangeBounds? bounds, out string? owner)
        {
            bounds = null;
            owner = null;
            if (rest.IsEmpty || rest[0] != '[') { return false; }
            var close = rest.IndexOf(']');
            if (close < 2) { return false; }
            bounds = OpenFormula.FixedLookupRange(rest[1..close].ToString(), out owner).Bounds;
            rest = rest[(close + 1)..].TrimStart();
            return bounds is not null;
        }
    }

    public BoundValidation? BindFilteredValidationList(ValidationRange binding, FilteredValidationList filter, bool automaticCalculation)
    {
        context.Cell = XlsxWriter.Address(binding.FirstColumn, binding.FirstRow);
        if (!automaticCalculation || filter.Entries > FixedProjectionReserve)
        {
            var reason = !automaticCalculation ? "requires automatic calculation" : $"exceeds the {FixedProjectionReserve}-entry admission limit";
            context.Unsupported($"This FILTER validation list {reason}; its binding is omitted.");
            return null;
        }
        if (filteredProjections is null || !filteredProjections.TryGetValue(filter.Input, out var projection))
        {
            var axis = filter.Input.Horizontal ? "columns" : "rows";
            context.Unsupported($"This FILTER validation list reserves {filter.Entries} results and {filter.Entries + 1} source {axis}. "
                + "If edits exceed either reserve, nonempty entries are treated as invalid.");
            projection = RegisterFixedProjection("", localBox: false, filter, emptyRecipient: null, stabilizeCalc: false, vector: false);
            (filteredProjections ??= []).Add(filter.Input, projection);
        }
        // A computed range name can make Excel skip membership checks when a
        // selected value is empty. Expose the physical slice in the rule itself.
        return new(binding, projection.Rule) { UsesExtendedList = true };
    }

    private static async Task WriteFilteredValidationRowAsync(XmlWriter writer, int firstColumn, int row, FilteredValidationList filter)
    {
        var spill = XlsxWriter.ColumnName(firstColumn);
        var mask = XlsxWriter.ColumnName(firstColumn + 1);
        var value = XlsxWriter.ColumnName(firstColumn + 2);
        var scalar = XlsxWriter.ColumnName(firstColumn + 3);
        var number = Invariant(row);
        var reserve = filter.Entries;
        var lastSource = Invariant(reserve + 1);
        var fallbackRow = Invariant(reserve + 2);
        var flags = $"${mask}$1:${mask}${lastSource}";
        var matches = $"COUNTIF({flags},TRUE)";

        if (row == 1)
        {
            // A physical range is needed for Excel list validation. The extra row
            // puts the all-false fallback in the same fixed array as normal results.
            var formula = $"{OpenFormula.NativeFilter}(${value}$1:${value}${fallbackRow},${mask}$1:${mask}${fallbackRow})";
            await WriteProjectedArrayAsync(writer, spill, reserve, formula, false).ConfigureAwait(false);
        }
        if (row <= reserve + 1)
        {
            var masks = filter.Input.Masks;
            var values = filter.Input.Values;
            var count = filter.Input.Horizontal ? "COLUMNS" : "ROWS";
            var position = filter.Input.Horizontal ? "1," + number : number;
            var bit = $"INDEX({masks},{position})";
            var item = $"INDEX({values},{position})";
            var selector = OpenFormula.FilterMaskAsLogical(bit, "NA()");
            await WriteFixedProjectionFormulaAsync(writer, mask + number, $"IF({number}>{count}({masks}),FALSE(),{selector})")
                .ConfigureAwait(false);
            await WriteFixedProjectionFormulaAsync(writer, value + number,
                $"IF({number}>{count}({values}),\"\",IF(ISBLANK({item}),\"\",{item}))").ConfigureAwait(false);
            if (row == 1)
            {
                // An omitted fallback makes a zero-match source empty. Use the same
                // physical error slot that already rejects nonempty entries on overflow.
                var noMatches = filter.Input.Fallback is null ? $",{matches}=0" : "";
                var invalid = $"OR({count}({masks})>{lastSource},{count}({masks})<>{count}({values}),{matches}>{Invariant(reserve)},SUMPRODUCT(--ISERROR({flags}))>0{noMatches})";
                await WriteFixedProjectionFormulaAsync(writer, scalar + "1", invalid).ConfigureAwait(false);
            }
            else if (row == 2) { await WriteProjectionErrorCellAsync(writer, scalar + "2").ConfigureAwait(false); }
            else if (row == 3)
            { await WriteFixedProjectionFormulaAsync(writer, scalar + "3", $"MAX(1,{matches})").ConfigureAwait(false); }
        }
        else
        {
            await WriteFixedProjectionFormulaAsync(writer, mask + number, matches + "=0").ConfigureAwait(false);
            if (filter.Input.Fallback is not { } fallback)
            { await WriteProjectionErrorCellAsync(writer, value + number).ConfigureAwait(false); }
            else if (fallback.Kind != FilteredValidationFallbackKind.Text)
            { await WriteProjectionValueCellAsync(writer, value + number, fallback.Value, fallback.Kind == FilteredValidationFallbackKind.Boolean ? "b" : null).ConfigureAwait(false); }
            else if (fallback.Value.Length == 0)
            { await WriteFixedProjectionFormulaAsync(writer, value + number, "\"\"").ConfigureAwait(false); }
            else { await WriteValidationListTextAsync(writer, value + number, fallback.Value).ConfigureAwait(false); }
        }
    }
}
