namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private enum ComparisonSelectionKind { If, Choose, IfError, IfNa }

    private sealed record ComparisonSelection(int End, ComparisonSelectionKind Kind, SelectionExpression Selector,
        IReadOnlyList<SelectionExpression> Choices, bool CanSelectReference)
    {
        public bool IsIf => Kind == ComparisonSelectionKind.If;
        public string? ErrorTest => Kind switch
        {
            ComparisonSelectionKind.IfError => "ISERROR",
            ComparisonSelectionKind.IfNa => "ISNA",
            _ => null
        };
    }

    private sealed record SelectionExpression(IReadOnlyList<Token> Tokens, IReadOnlyList<ArithmeticStep> Steps, bool Empty)
    {
        public Token? Atom => Steps.Count == 1 ? Tokens[Steps[0].Token] : null;
        public bool CanSelectReference => Atom is { ScalarCell: true } or { ComparisonSelection.CanSelectReference: true }
            or { ComparisonIndex: not null };
    }

    private sealed record ComparisonIndex(int End, string Range, bool Qualified, bool TwoArguments,
        SelectionExpression Row, SelectionExpression Column)
    {
        public ComparisonIndexProjection? Projection { get; init; }
        public bool HasNestedSelection => Row.Tokens.Any(static token => token.ComparisonSelectionEnd > 0)
            || Column.Tokens.Any(static token => token.ComparisonSelectionEnd > 0);
    }

    private sealed record ComparisonIndexProjection(LetProgram Program, string Reference, string Failure);

    private ComparisonIndex? ReadComparisonIndex(Frame frame)
    {
        if (frame.ComparisonSelectionArguments is not { Count: >= 1 and <= 3 } arguments
            || !IsWorksheetIndexSource(arguments[0], allowSingleCell: true) || InArrayCalculation()) { return null; }
        var (start, _) = Unwrap(arguments[0]);
        var source = tokens[start];
        var row = Position(1);
        var column = Position(2);
        if (row is null || column is null) { return null; }
        return new(frame.Mapped is null ? tokens.Count + 1 : frame.Opening + 1,
            source.Text, source.Area!.First.Sheet is not null, arguments.Count == 2, row, column);

        SelectionExpression? Position(int ordinal) => ordinal >= arguments.Count || arguments[ordinal].Start == arguments[ordinal].End
            ? SelectionLiteral("0", empty: false) : ReadSelectionExpression(arguments[ordinal]);
    }

    private ComparisonSelection? ReadComparisonSelection(Frame frame)
    {
        if (frame.ComparisonSelectionArguments is not { Count: >= 2 } arguments || InArrayCalculation()) { return null; }
        var kind = tokens[frame.Opening].Text switch
        {
            "IF(" => ComparisonSelectionKind.If,
            "IFERROR(" => ComparisonSelectionKind.IfError,
            "IFNA(" => ComparisonSelectionKind.IfNa,
            _ => ComparisonSelectionKind.Choose
        };
        var isIf = kind == ComparisonSelectionKind.If;
        var fallback = kind is ComparisonSelectionKind.IfError or ComparisonSelectionKind.IfNa;
        if (isIf && arguments.Count > 3 || fallback && arguments.Count != 2
            || ReadSelectionExpression(arguments[0]) is not { } selector) { return null; }
        var choices = new SelectionExpression[isIf ? 2 : arguments.Count - 1];
        for (var index = 0; index < choices.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var position = index + 1;
            if (isIf && position == arguments.Count) { choices[index] = SelectionLiteral("FALSE(", empty: false); continue; }
            if (isIf && arguments[position].Start == arguments[position].End)
            { choices[index] = SelectionLiteral("0", empty: true); continue; }
            if (ReadSelectionExpression(arguments[position]) is not { } choice) { return null; }
            choices[index] = choice;
        }
        var end = frame.Mapped is null ? tokens.Count + 1 : frame.Opening + 1;
        var reference = fallback && selector.CanSelectReference || Array.Exists(choices, static choice => choice.CanSelectReference);
        return new(end, kind, selector, choices, reference);
    }

    private static SelectionExpression SelectionLiteral(string value, bool empty) => new([new(value, false, false, value == "0", 0, null)],
        [new('\0', 0, -1, -1, false)], empty);

    private SelectionExpression? ReadSelectionExpression((int Start, int End) argument)
    {
        if (!IsScalarArithmetic(argument, allowSelection: true, allowComparison: true)) { return null; }
        return CaptureSelectionExpression(ReadArithmeticSteps(argument.Start, argument.End, pointwise: false, includeSelections: true, out _));
    }

    private SelectionExpression CaptureSelectionExpression(List<ArithmeticStep> steps)
    {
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
