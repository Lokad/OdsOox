using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct FilteredValidationInput(string Values, string Masks, int Rows, string? Fallback);

internal sealed record FilteredValidationList(FilteredValidationInput Input) : ValidationOperand
{
    public int Rows => Input.Rows;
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
        if (!ReadRange(ref source, out var valueRange, out var sheet) || !Take(ref source, ";")
            || !ReadRange(ref source, out var maskRange, out var maskSheet)
            || valueRange is not { Columns: 1, Rows: > 1 } values || maskRange is not { Columns: 1 } mask
            || values.Top != mask.Top || values.Rows != mask.Rows
            || sheet is null || maskSheet is null || formulas.ValidationSourceSheet(sheet) is not { } originalSheet)
        { return null; }
        var sameSheet = string.Equals(sheet, maskSheet, StringComparison.OrdinalIgnoreCase);
        var originalMaskSheet = sameSheet ? originalSheet : formulas.ValidationSourceSheet(maskSheet);
        if (originalMaskSheet is null) { return null; }
        scoped ReadOnlySpan<char> literal = default;
        var length = 0;
        // Excel can bypass list membership when its entire source is empty and blanks are allowed.
        var hasFallback = !source.IsEmpty;
        if (hasFallback && (!Take(ref source, ";") || !ReadEntry(ref source, out literal, out length)
            || allowEmpty && length == 0 || !source.IsEmpty))
        { return null; }
        // Independent source sheets are qualified with a nonempty literal fallback.
        if (!sameSheet && length == 0) { return null; }
        var qualifier = OpenFormula.QuoteSheet(originalSheet);
        var valueReference = SourceRange(values, qualifier);
        var maskReference = SourceRange(mask, sameSheet ? qualifier : OpenFormula.QuoteSheet(originalMaskSheet));
        Retain(128 + (long)length + valueReference.Length + maskReference.Length);
        return new(new(valueReference, maskReference, values.Rows,
            hasFallback ? literal.ToString().Replace("\"\"", "\"", StringComparison.Ordinal) : null));

        static string SourceRange(LookupRangeBounds area, string qualifier)
        {
            var column = XlsxWriter.ColumnName(area.Left);
            return $"{qualifier}!${column}${Invariant(area.Top)}:${column}${Invariant(area.Top + area.Rows - 1)}";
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
        if (!automaticCalculation || filter.Rows > FixedProjectionReserve)
        {
            var reason = !automaticCalculation ? "requires automatic calculation" : $"exceeds the {FixedProjectionReserve}-entry admission limit";
            context.Unsupported($"This FILTER validation list {reason}; its binding is omitted.");
            return null;
        }
        if (filteredProjections is null || !filteredProjections.TryGetValue(filter.Input, out var projection))
        {
            context.Unsupported($"This FILTER validation list reserves {filter.Rows} results and {filter.Rows + 1} source rows. "
                + "If edits exceed either reserve, nonempty entries are treated as invalid.");
            projection = RegisterFixedProjection("", localBox: false, filter);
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
        var reserve = filter.Rows;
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
            var bit = $"INDEX({masks},{number})";
            var item = $"INDEX({values},{number})";
            var selector = OpenFormula.FilterMaskAsLogical(bit, "NA()");
            await WriteFixedProjectionFormulaAsync(writer, mask + number, $"IF({number}>ROWS({masks}),FALSE(),{selector})")
                .ConfigureAwait(false);
            await WriteFixedProjectionFormulaAsync(writer, value + number,
                $"IF({number}>ROWS({values}),\"\",IF(ISBLANK({item}),\"\",{item}))").ConfigureAwait(false);
            if (row == 1)
            {
                // An omitted fallback makes a zero-match source empty. Use the same
                // physical error slot that already rejects nonempty entries on overflow.
                var noMatches = filter.Input.Fallback is null ? $",{matches}=0" : "";
                var invalid = $"OR(ROWS({masks})>{lastSource},ROWS({masks})<>ROWS({values}),{matches}>{Invariant(reserve)},SUMPRODUCT(--ISERROR({flags}))>0{noMatches})";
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
            else if (fallback.Length == 0)
            { await WriteFixedProjectionFormulaAsync(writer, value + number, "\"\"").ConfigureAwait(false); }
            else { await WriteValidationListTextAsync(writer, value + number, fallback).ConfigureAwait(false); }
        }
    }
}
