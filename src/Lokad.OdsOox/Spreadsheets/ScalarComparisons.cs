namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private void ReduceScalarComparison(Frame frame)
    {
        if (frame.Comparison < 0 || frame.Union || namedDefinition || validationScalar || validationRange || InArrayCalculation()) { return; }
        var left = ReadOperand((frame.Start, frame.Comparison));
        var right = ReadOperand((frame.Comparison + 1, tokens.Count));
        if (left is not { } a || right is not { } b || !(a.Cell || b.Cell || a.Logical != b.Logical)) { return; }

        var comparison = a.Value + tokens[frame.Comparison].Text + b.Value;
        if (a.Cell && b.Cell) { comparison = PreserveScalarArithmeticErrors(comparison, a.Raw, b.Raw, skipLiteralErrors: false); }
        CheckNesting(comparison, "Scalar comparison");
        ReplaceTail(frame.Start, comparison, numeric: false);
        tokens[^1] = tokens[^1] with { ScalarComparison = true };

        (string Raw, string Value, bool Cell, bool Logical)? ReadOperand((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            if (end == start + 1 && tokens[start].ScalarCell)
            {
                var cell = tokens[start].Text;
                return (cell, $"IF(ISLOGICAL({cell}),N({cell}),{cell})", true, false);
            }
            if (NumericLogicalLiteral(start, end) is { } logical) { return (logical, logical, false, true); }
            if (TrySignedNumericLiteral(argument, out _) || end == start + 1 && tokens[start].Text.StartsWith('"'))
            {
                var literal = Argument(argument);
                return (literal, literal, false, false);
            }
            return null;
        }
    }
}
