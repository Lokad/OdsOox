namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string InvalidIndexAreaFormula = "INDEX(0,-1,1)";

    private string? FailedIndexSource((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start] is { ResolvedReferenceError: true }
            or { AbsentWorksheetError: true, Text: "#NAME?" } ? tokens[start].Text : null;
    }

    private Frame CaptureFailedIndexArguments(Frame frame)
    {
        if (frame.Mapped is not null || frame.ComparisonSelectionArguments is not null || !frame.Function
            || frame.Separators != 0 || tokens[frame.Opening].Text != "INDEX("
            || FailedIndexSource((frame.Start, tokens.Count)) is null)
        { return frame; }
        return frame with { ComparisonSelectionArguments = [] };
    }

    private int FailedIndexChoicePosition(string function)
    {
        if (function != "IF") { return 0; }
        var index = frames.FindLastIndex(static frame => frame.Function);
        if (index < 0) { return 0; }
        var parent = frames[index];
        var arguments = parent.Mapped?.Arguments ?? parent.ComparisonSelectionArguments;
        return parent.Separators is >= 1 and <= 3 && tokens[parent.Opening].Text == "INDEX("
            && arguments is { Count: > 0 } && FailedIndexSource(arguments[0]) is not null ? parent.Separators : 0;
    }

    private bool QualifiesFailedIndexChoice(Frame frame)
    {
        var index = frame.FailedIndexChoicePosition;
        if (index == 0 || (frame.Mapped?.Arguments ?? frame.ComparisonSelectionArguments)
            is not [var condition, var whenTrue, var whenFalse]) { return false; }
        return condition.Start != condition.End && !HasCalcArrayArgument(condition)
            && IsQualifiedBranch(whenTrue) && IsQualifiedBranch(whenFalse);

        bool IsQualifiedBranch((int Start, int End) argument) => ReferencePositionError(Unwrap(argument)) is not null
            || TryIndexPosition(argument, index, out var ordinal) && (index != 3 || ordinal >= 1);
    }

    private string? CompileFailedIndex(IReadOnlyList<(int Start, int End)> arguments, string sourceError)
    {
        if (arguments.Count is < 1 or > 4) { Invalid(); }
        LetScope? scope = null;
        var inspect = InspectsReferenceOperandError(out var nestedErrorType);
        var error = sourceError;
        // Position expressions are evaluated before the failed reference.
        // Validate the area before using the one remaining error operand.
        for (var index = arguments.Count - 1; index > 0; index--)
        {
            var argument = Unwrap(arguments[index]);
            var area = index == 3;
            if (argument.Start == argument.End)
            {
                if (area) { error = InvalidIndexAreaFormula; }
                continue;
            }
            if (TryIndexPosition(argument, index, out var ordinal))
            {
                if (area) { error = ordinal < 1 ? InvalidIndexAreaFormula : ordinal > 1 ? ReferenceErrorFormula : error; }
                continue;
            }
            if (ReferencePositionError(argument) is { } positionError) { error = positionError; continue; }
            if (tokens[argument.Start].QualifiedIndexChoiceEnd != argument.End)
            { return UnsupportedReference("INDEX on a failed reference requires scalar positions with qualified numeric or error results."); }
            if (!inspect) { continue; }
            scope ??= new("", true, NextCompactDistributionBinding);
            var selector = scope.Bind("position", Argument(argument));
            if (area) { error = $"IF({selector}>1,{ReferenceErrorFormula},{error})"; }
            error = $"IF(ISERROR({selector}),{selector},{error})";
        }
        if (!inspect) { return sourceError; }
        if (nestedErrorType && error.Contains(InvalidIndexAreaFormula, StringComparison.Ordinal))
        { return UnsupportedReference("ERROR.TYPE requires a direct INDEX argument when the failed reference has an illegal area ordinal."); }
        return scope is null ? error : scope.Finish(error, logical: false, out _);
    }

    private bool TryIndexPosition((int Start, int End) argument, int index, out double ordinal)
    {
        var bound = index == 1 ? int.MaxValue : short.MaxValue;
        return TrySignedNumericLiteral(argument, out ordinal)
            && ordinal == Math.Truncate(ordinal) && ordinal >= -bound && ordinal <= bound;
    }

}
