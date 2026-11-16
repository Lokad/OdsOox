using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileCriteria(MappedCall call)
    {
        if (call.Arguments.Count is < 2 or > 3 || call.Name == "COUNTIF" && call.Arguments.Count != 2) { Invalid(); }
        if (call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        var source = StaticArea(call.Arguments[0]);
        if (source is null) { return null; }
        var (reference, bounds) = source.Value;
        var sum = reference;
        if (call.Arguments.Count == 3)
        {
            var destination = StaticArea(call.Arguments[2]);
            if (destination is null) { return null; }
            (reference, sum) = AlignSumArea(bounds, destination.Value.Area);
        }
        var predicate = CriteriaPredicate(call.Arguments[1], reference, out var predicateDepth);
        if (predicate is null) { return null; }
        var depth = call.Name == "COUNTIF" ? predicateDepth + 1 : 4;
        if (functions + depth > 64) { Limit("A translated criteria formula exceeds the XLSX 64-function nesting bound."); }
        arrayFormula = true;
        return call.Name == "COUNTIF" ? "SUMPRODUCT(" + predicate + ")"
            : "SUMPRODUCT(IF(" + predicate + ",IF(ISTEXT(" + sum + "),0," + sum + "*1),0))";
    }

    private string? CriteriaPredicate((int Start, int End) argument, string range, out int nesting)
    {
        nesting = 2;
        var (start, end) = Unwrap(argument);
        if (start == end) { Invalid(); }
        var text = string.Concat(tokens.GetRange(start, end - start).Select(t => t.Text));
        if (text is "TRUE()" or "FALSE()") { return Numeric(text == "TRUE()" ? "1" : "0", "="); }
        if (FiniteNumber(text)) { return Numeric(text, "="); }
        if (end != start + 1 || text.Length < 2 || text[0] != '"' || text[^1] != '"')
        { return UnsupportedReference("Criteria expressions require a literal number, logical value or string; dynamic criteria are omitted."); }
        text = text[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
        var op = "=";
        if (text.Length != 0 && text[0] is '<' or '>' or '=')
        {
            var length = text.Length > 1 && (text[0] == '<' && text[1] is '=' or '>' || text[0] == '>' && text[1] == '=') ? 2 : 1;
            op = text[..length];
            text = text[length..];
        }
        string equal;
        if (text.Length == 0)
        {
            nesting = 1;
            if (op is not ("=" or "<>")) { return UnsupportedReference("An empty ordered criterion has no implemented mapping."); }
            equal = "IFERROR(--(" + range + "=\"\"),0)";
        }
        else if (FiniteNumber(text))
        {
            if (op is not ("=" or "<>")) { return Numeric(text, op); }
            equal = "(" + Numeric(text, "=") + "+" + TextPredicate(range, text) + ")";
        }
        else
        {
            if (op is not ("=" or "<>")) { return UnsupportedReference("Ordered text criteria have no implemented collation mapping."); }
            if (text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || text.Equals("FALSE", StringComparison.OrdinalIgnoreCase)
                || text.StartsWith('#') || char.IsAsciiDigit(text[0]) || text[0] is '+' or '-'
                || text.Any(char.IsDigit) && text.Any(c => char.IsWhiteSpace(c) || c is '/' or ':' or '-'))
            { return UnsupportedReference("This criterion can require locale-specific numeric, date or error coercion and is omitted."); }
            var literal = RegexLiteral(text);
            if (literal is null) { return null; }
            equal = TextPredicate(range, literal);
        }
        return op == "<>" ? "(1-(" + equal + "))" : equal;

        string Numeric(string value, string comparison) => NumericPredicate(range, value, comparison);
    }

    private (string Range, string Sum) AlignSumArea(FormulaArea criteria, FormulaArea sums)
    {
        var source = Bounds(criteria);
        var destination = Bounds(sums);
        var width = Math.Min(source.Right - source.Left + 1, 16384 - destination.Left + 1);
        var height = Math.Min(source.Bottom - source.Top + 1, 1_048_576 - destination.Top + 1);
        return (Area(criteria, source.Left, source.Top, width, height), Area(sums, destination.Left, destination.Top, width, height));

        static (int Left, int Top, int Right, int Bottom) Bounds(FormulaArea value)
            => (value.First.Shape == 2 ? 1 : Math.Min(value.First.Column, value.Last.Column),
                value.First.Shape == 1 ? 1 : Math.Min(value.First.Row, value.Last.Row),
                value.First.Shape == 2 ? 16384 : Math.Max(value.First.Column, value.Last.Column),
                value.First.Shape == 1 ? 1_048_576 : Math.Max(value.First.Row, value.Last.Row));

        static string Area(FormulaArea value, int left, int top, int width, int height)
        {
            var fixedColumn = value.First.Column <= value.Last.Column ? value.First.FixedColumn : value.Last.FixedColumn;
            var fixedRow = value.First.Row <= value.Last.Row ? value.First.FixedRow : value.Last.FixedRow;
            var sheet = value.First.Sheet is { } name ? QuoteSheet(name) + "!" : "";
            return sheet + Address(left, top) + ":" + Address(left + width - 1, top + height - 1);
            string Address(int column, int row) => (fixedColumn ? "$" : "") + XlsxWriter.ColumnName(column) + (fixedRow ? "$" : "") + row.ToString(CultureInfo.InvariantCulture);
        }
    }

}
