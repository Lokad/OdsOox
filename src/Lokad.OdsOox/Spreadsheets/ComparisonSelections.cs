namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record ComparisonSelection(int End, bool IsIf, SelectionExpression Selector,
        IReadOnlyList<SelectionExpression> Choices, bool CanSelectReference);

    private sealed record SelectionExpression(IReadOnlyList<Token> Tokens, IReadOnlyList<ArithmeticStep> Steps, bool Empty)
    {
        public Token? Atom => Steps.Count == 1 ? Tokens[Steps[0].Token] : null;
        public bool CanSelectReference => Atom is { ScalarCell: true } or { ComparisonSelection.CanSelectReference: true };
    }

    private ComparisonSelection? ReadComparisonSelection(Frame frame)
    {
        if (frame.ComparisonSelectionArguments is not { Count: >= 2 } arguments || InArrayCalculation()) { return null; }
        var isIf = tokens[frame.Opening].Text == "IF(";
        if (isIf && arguments.Count > 3 || ReadExpression(arguments[0]) is not { } selector) { return null; }
        var choices = new SelectionExpression[isIf ? 2 : arguments.Count - 1];
        for (var index = 0; index < choices.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var position = index + 1;
            if (isIf && position == arguments.Count) { choices[index] = Literal("FALSE(", empty: false); continue; }
            if (isIf && arguments[position].Start == arguments[position].End) { choices[index] = Literal("0", empty: true); continue; }
            if (ReadExpression(arguments[position]) is not { } choice) { return null; }
            choices[index] = choice;
        }
        var end = frame.Mapped is null ? tokens.Count + 1 : frame.Opening + 1;
        return new(end, isIf, selector, choices, Array.Exists(choices, static choice => choice.CanSelectReference));

        static SelectionExpression Literal(string value, bool empty) => new([new(value, false, false, value == "0", 0, null)],
            [new('\0', 0, -1, -1, false)], empty);

        SelectionExpression? ReadExpression((int Start, int End) argument)
        {
            if (!IsScalarArithmetic(argument, allowSelection: true, allowComparison: true)) { return null; }
            var steps = ReadArithmeticSteps(argument.Start, argument.End, pointwise: false, includeSelections: true, out _);
            List<Token> leaves = [];
            for (var index = 0; index < steps.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var step = steps[index];
                if (step.Operator != '\0') { continue; }
                steps[index] = step with { Token = leaves.Count };
                leaves.Add(tokens[step.Token]);
            }
            return new(leaves, steps, false);
        }
    }
}
