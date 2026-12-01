namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private bool IsFailedOffsetAnchor((int Start, int End) argument)
        => FailedReferenceSourceError(argument) is ReferenceErrorFormula or "#NAME?"
            || IsDirectAbsentOffsetCell(argument) || IsSavedReferenceError(argument);

    private bool IsDirectAbsentOffsetCell((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start] is { AuthoredReference: true, AbsentWorksheetError: true, Text: ReferenceErrorFormula };
    }

    private bool IsFailedOffsetChoiceBranch((int Start, int End) argument, int slot)
    {
        var (start, end) = Unwrap(argument);
        return TryOffsetChoiceLiteral((start, end), slot, out _) || ReferencePositionError((start, end)) is not null
            || IsLiteralOneDividedByZero(start, end);
    }

    private bool IsLiteralOneDividedByZero(int start, int end)
        => end == start + 3 && tokens[start + 1].Text == "/"
            && tokens[start].TryNumericLiteral(out var numerator) && numerator == 1
            && tokens[start + 2].TryNumericLiteral(out var denominator) && denominator == 0;

    private string? CompileClassifyingOffsetIfNa(MappedCall call, ReadOnlySpan<char> remaining)
    {
        if (CompleteArgumentFrame(call.Opening, remaining) is not { Separators: 0, Mapped.Name: "ERROR.TYPE" })
        { return UnsupportedReference("ERROR.TYPE of IFNA on a failed OFFSET requires a complete IFNA argument."); }

        var expression = CompileNativeScalar(call, 2, "_xlfn.IFNA");
        if (expression is null) { return null; }
        var (start, end) = Unwrap(call.Arguments[1]);
        if (TrySignedNumericLiteral((start, end), out _) || IsLiteralOneDividedByZero(start, end)
            || end == start + 1 && !tokens[start].ContainsAbsentWorksheet
                && (IsError(tokens[start].Text) || (tokens[start].AuthoredLiteral ?? tokens[start].Text).StartsWith('"'))
            || end == start + 2 && tokens[start].Text is ("TRUE(" or "FALSE(" or "NA(") && tokens[start + 1].Text == ")")
        { return expression; }
        return UnsupportedReference("ERROR.TYPE of IFNA on a failed OFFSET requires a literal or a qualified explicit error fallback.");
    }

    private bool TryOffsetChoiceLiteral((int Start, int End) argument, int slot, out double value)
    {
        var bound = slot is 1 or 3 ? 1048576 : 16384;
        return TrySignedNumericLiteral(argument, out value) && value == Math.Truncate(value) && value >= -bound && value <= bound;
    }

    private bool TryCompileFailedOffsetChoice(MappedCall call, ReadOnlySpan<char> remaining,
        string? sourceError, bool missingCell, out string? result)
    {
        result = null;
        if (namedDefinition || validationScalar || validationRange || InArrayCalculation()) { return false; }
        var arguments = call.Arguments;
        if (!arguments.Skip(1).Any(IsQualifiedChoice)) { return false; }

        var inspect = InspectsReferenceOperandError(out var nestedErrorType);
        var scope = CalendarScope(call, "Offset");
        var positions = new string?[arguments.Count];
        var invalidDimension = false;
        string? deferredPositionError = null;
        for (var slot = 1; slot < arguments.Count; slot++)
        {
            var argument = Unwrap(arguments[slot]);
            if (argument.Start == argument.End) { continue; }
            if (TryOffsetChoiceLiteral(argument, slot, out var literal))
            {
                invalidDimension |= slot >= 3 && literal < 1;
                continue;
            }
            var qualified = IsQualifiedChoice(argument);
            if (!qualified && ReferencePositionError(argument) is null) { return false; }
            // A plain OFFSET reads literal errors after evaluating position expressions.
            // Inspectors retain the authored position order for the same operands.
            if (!inspect && !qualified && !tokens[argument.Start].ResolvedReferenceError && IsLiteralOperandError(argument))
            {
                deferredPositionError ??= tokens[argument.Start].Text;
                continue;
            }
            positions[slot] = Argument(argument);
        }

        if (!inspect && sourceError is not null)
        {
            result = sourceError;
            return true;
        }
        var consumerFrame = CompleteArgumentFrame(call.Opening, remaining);
        var consumer = consumerFrame is { Separators: 0 } frame ? tokens[frame.Opening].Text : null;
        var classifyingIfNa = nestedErrorType && consumer == "IFNA(" ? consumerFrame?.Mapped : null;
        if (inspect && (consumer is not ("ERROR.TYPE(" or "ISNA(" or "ISERR(" or "IFNA(" or "IFERROR(")
            || nestedErrorType && consumer == "IFNA(" && classifyingIfNa is null))
        {
            result = UnsupportedReference("An inspector of OFFSET on a failed reference requires a complete OFFSET argument.");
            return true;
        }

        for (var slot = 1; slot < positions.Length; slot++)
        {
            if (positions[slot] is { } position) { positions[slot] = scope.Bind(Dimension(slot), position); }
        }
        // A non-error value passes through IFNA like either illegal-argument error.
        // It also lets the complete native ERROR.TYPE return #N/A.
        if (classifyingIfNa is not null) { classifyingIfNa.ClassifiesFailedOffset = true; }
        var classify = consumer == "ERROR.TYPE(" || classifyingIfNa is not null;
        var invalid = classify ? "0" : InvalidIndexAreaFormula;
        var failure = deferredPositionError ?? (invalidDimension ? invalid : missingCell ? ReferenceErrorFormula
            : classify ? "0" : InvalidReferenceArgumentFormula);
        for (var slot = positions.Length - 1; slot >= 3 && !invalidDimension && deferredPositionError is null; slot--)
        {
            if (positions[slot] is { } position && failure != invalid)
            { failure = $"IF({position}<1,{invalid},{failure})"; }
        }
        // Calc evaluates the position expressions before validating dimensions.
        // The first evaluated error wins over the later geometry failure.
        for (var slot = positions.Length - 1; slot > 0; slot--)
        {
            if (positions[slot] is { } position) { failure = $"IF(ISERROR({position}),{position},{failure})"; }
        }
        result = scope.Finish(failure, logical: false, out _);
        CheckNesting(result, call.Name);
        return true;

        bool IsQualifiedChoice((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            return end > start && tokens[start].QualifiedFailedReferenceChoiceEnd == end;
        }
    }
}
