namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CalcNumberPredicate(string cell) => $"(ISNUMBER({cell})+ISLOGICAL({cell})>0)";

    private string? TryCompileWorksheetScalarFunction(Frame frame, ReadOnlySpan<char> remaining,
        WorksheetCountPredicate? worksheetCount, WorksheetCountUnionOperands worksheetCountUnions,
        WorksheetCountLogicalArgument? firstCountLogical, WorksheetCountLogicalCondition? countLogicalCondition)
    {
        if (IsWorksheetCountArithmetic(frame, remaining))
        {
            var count = CompileWorksheetCount(frame);
            if (count is not null) { CheckNesting(count, "COUNT"); }
            return count;
        }

        if (firstCountLogical is { } first && frame.Separators == 1 && IsWorksheetCountLogical(frame)
            && frame.Start == first.End + 1 && remaining.TrimStart().IsEmpty)
        {
            var expression = TryCompileWorksheetCountLogical(frame, first, worksheetCountUnions, out var overlength);
            if (expression is not null) { CheckNesting(expression, "COUNT"); }
            return overlength ? OverlengthWorksheetCount() : expression;
        }

        if (frame is { Opening: 0, Separators: 0 } && tokens[0].Text is ("NOT(" or "N(") && remaining.TrimStart().IsEmpty
            && CompileWorksheetCountUnionComparison((frame.Start, tokens.Count), worksheetCountUnions) is { } predicate)
        {
            var expression = tokens[0].Text + predicate + ")";
            if (expression.Length > MaxFormulaLength) { return OverlengthWorksheetCount(); }
            CheckNesting(expression, "COUNT");
            return expression;
        }

        if (frame.Opening != 0 || frame.Mapped is not null || tokens[0].Text is not ("ISNUMBER(" or "IF(" or "COUNT(")
            || !remaining.TrimStart().IsEmpty || !IsCalcWorksheetFormula())
        { return null; }

        if (tokens[0].Text == "ISNUMBER(" && frame.Separators == 0
            && IsLiveAuthoredCell((frame.Start, tokens.Count)))
        { return CalcNumberPredicate(Argument((frame.Start, tokens.Count))); }

        if (tokens[0].Text == "COUNT(")
        {
            var count = CompileWorksheetCount(frame);
            if (count is not null) { CheckNesting(count, "COUNT"); }
            return count;
        }

        if (tokens[0].Text != "IF("
            || frame.ComparisonSelectionArguments is not [var condition, var whenTrue, var whenFalse])
        { return null; }

        if (countLogicalCondition is { } logicalCondition && MatchesWorksheetCountLogicalCondition(condition, logicalCondition)
            && CompileWorksheetCountLogicalArms(whenTrue, whenFalse, logicalCondition.LiveNumber) is { } arms)
        {
            if (logicalCondition.Expression is not { } expression) { return OverlengthWorksheetCount(); }
            var argument = ParenthesizeWorksheetCount(expression, logicalCondition.Start - condition.Start);
            var conditional = NativeCall("IF", [argument, arms.True, arms.False]);
            if (conditional.Length > MaxFormulaLength) { return OverlengthWorksheetCount(); }
            CheckNesting(conditional, "COUNT");
            return conditional;
        }

        // A mixed text/logical IF can keep the selected value but change Calc's result type after edits.
        if (ReadWorksheetCountStatusArm(whenTrue) is { } status && status == ReadWorksheetCountStatusArm(whenFalse)
            && CompileWorksheetCountUnionComparison(condition, worksheetCountUnions) is { } unionComparison)
        {
            var conditional = NativeCall("IF", [unionComparison, TokenText(whenTrue), TokenText(whenFalse)]);
            if (conditional.Length > MaxFormulaLength) { return OverlengthWorksheetCount(); }
            CheckNesting(conditional, "COUNT");
            return conditional;
        }
        if (worksheetCount is { } countOperand
            && CompileWorksheetCountConditional(condition, whenTrue, whenFalse, countOperand) is { } countConditional)
        { return countConditional; }

        var (start, end) = Unwrap(condition);
        if (end < start + 3 || tokens[start].Text != "ISNUMBER(" || tokens[end - 1].Text != ")"
            || !IsLiveAuthoredCell((start + 1, end - 1)))
        { return null; }

        var cell = Argument((start + 1, end - 1));
        return QualifiedArm(whenTrue) && QualifiedArm(whenFalse)
            ? NativeCall("IF", [CalcNumberPredicate(cell), TokenText(whenTrue), TokenText(whenFalse)])
            : null;

        bool QualifiedArm((int Start, int End) argument)
        {
            if (IsQualifiedClassifierScalar(argument)) { return true; }
            var (first, last) = Unwrap(argument);
            if (last == first + 2 && tokens[first].Text == "-" && IsLiveAuthoredCell((first + 1, last)))
            { return true; }
            return last == first + 3 && tokens[first + 1].Text == "*"
                && IsLiveAuthoredCell((first, first + 1)) && tokens[first].Text == cell
                && tokens[first + 2].NumericLiteral;
        }
    }

    private enum WorksheetCountShape { SingleReference, SeparateReferences, ReferenceUnion }

    private readonly record struct WorksheetCountPredicate(string Carrier, string? Term, WorksheetCountShape Shape);

    private WorksheetCountPredicate? ReadWorksheetCountPredicate(MappedCall call, string carrier)
    {
        if (call.Name != "COUNT" || call.Arguments.Count == 0 || !IsCalcWorksheetFormula()) { return null; }
        var ifCondition = call.Opening is 1 or 3 && frames.Count == 2
            && frames[1] is { Opening: 0, Separators: 0, ComparisonSelectionArguments: not null }
            && tokens[0].Text == "IF(";
        var wholeComparison = call.Opening - (frames.Count - 1) is 0 or 2
            && !frames.Exists(static frame => frame.Function);
        if (!ifCondition && !wholeComparison) { return null; }

        var shape = call.Arguments.Count > 1 ? WorksheetCountShape.SeparateReferences : WorksheetCountShape.SingleReference;
        var term = CompileWorksheetCountArguments(call.Arguments, out var overlength);
        if (term is null && shape == WorksheetCountShape.SingleReference)
        {
            term = CompileWorksheetCountUnion(call.Arguments[0], out overlength);
            shape = WorksheetCountShape.ReferenceUnion;
        }
        return term is not null || overlength ? new(carrier, term, shape) : null;
    }

    private readonly record struct WorksheetCountUnionOperands(WorksheetCountPredicate? First, WorksheetCountPredicate? Second);

    private readonly record struct WorksheetCountLogicalArgument(int End, WorksheetCountUnionOperands Operands);

    private bool IsWorksheetCountLogical(Frame frame)
        => frame.Opening == 0 && tokens[0].Text is "AND(" or "OR(";

    private readonly record struct WorksheetCountLogicalCondition(int Start, int End, string? Expression,
        WorksheetCountLogicalNumber? LiveNumber);

    private readonly record struct WorksheetCountLogicalNumber(string Carrier, string Reference);

    private WorksheetCountLogicalNumber? ReadWorksheetCountLogicalNumber(MappedCall call, string carrier)
    {
        if (call.Name != "N" || frames.Count != 2 || frames[1] is not { Opening: 0, Separators: 1 or 2 } owner
            || tokens[0].Text != "IF(" || call.Opening != owner.Start || call.Arguments is not [var argument]
            || argument.End != argument.Start + 1 || !IsLiveAuthoredCell(argument)
            || ReadWorksheetCountReference(argument) is not { } reference)
        { return null; }
        return new(carrier, reference);
    }

    private (string True, string False)? CompileWorksheetCountLogicalArms((int Start, int End) whenTrue,
        (int Start, int End) whenFalse, WorksheetCountLogicalNumber? liveNumber)
    {
        if (HasQualifiedWorksheetCountLogicalArms(whenTrue, whenFalse))
        { return (TokenText(whenTrue), TokenText(whenFalse)); }
        if (liveNumber is not { } number) { return null; }

        if (IsCompleteNumber(whenTrue, number) && TrySignedNumericLiteral(whenFalse, out _))
        { return (PreserveScalarReference(number.Reference, number.Carrier), TokenText(whenFalse)); }
        if (IsCompleteNumber(whenFalse, number) && TrySignedNumericLiteral(whenTrue, out _))
        { return (TokenText(whenTrue), PreserveScalarReference(number.Reference, number.Carrier)); }
        return null;

        bool IsCompleteNumber((int Start, int End) arm, WorksheetCountLogicalNumber candidate)
            => arm.End == arm.Start + 1 && ReferenceEquals(tokens[arm.Start].Text, candidate.Carrier);
    }

    private bool IsWorksheetCountLogicalCondition(Frame frame, int frameIndex)
    {
        if (frameIndex < 2 || frame.Opening != frameIndex - 1 || tokens[frame.Opening].Text is not ("AND(" or "OR(")
            || frames[1] is not { Opening: 0, Separators: 0 } || tokens[0].Text != "IF(")
        { return false; }
        for (var index = 2; index < frameIndex; index++)
        {
            if (frames[index].Function) { return false; }
        }
        return true;
    }

    private WorksheetCountLogicalCondition? ReadWorksheetCountLogicalCondition(Frame frame,
        WorksheetCountLogicalArgument first, WorksheetCountUnionOperands second)
    {
        if (frame.Separators != 1 || frame.Start != first.End + 1 || !IsWorksheetCountLogicalCondition(frame, frames.Count))
        { return null; }

        var expression = TryCompileWorksheetCountLogical(frame, first, second, out var overlength);
        if (expression is null && !overlength) { return null; }
        var end = frame.Mapped is null ? tokens.Count + 1 : frame.Opening + 1;
        return new(frame.Opening, end, expression, null);
    }

    private bool MatchesWorksheetCountLogicalCondition((int Start, int End) argument, WorksheetCountLogicalCondition condition)
        => Unwrap(argument) == (condition.Start, condition.End);

    private bool HasQualifiedWorksheetCountLogicalArms((int Start, int End) whenTrue, (int Start, int End) whenFalse)
    {
        var first = ReadWorksheetCountStatusArm(whenTrue);
        var second = ReadWorksheetCountStatusArm(whenFalse);
        if (first is not null && first == second) { return true; }
        if (TrySignedNumericLiteral(whenTrue, out _) && TrySignedNumericLiteral(whenFalse, out _)) { return true; }

        // A logical arm paired with an error can change Calc's observable result type.
        return (first == WorksheetCountStatusArm.Text || IsQualifiedError(whenTrue))
            && (second == WorksheetCountStatusArm.Text || IsQualifiedError(whenFalse));

        bool IsQualifiedError((int Start, int End) arm)
        {
            var (start, end) = Unwrap(arm);
            return IsLiteralOneDividedByZero(start, end)
                || end == start + 2 && tokens[start].Text == "NA(" && tokens[start + 1].Text == ")";
        }
    }

    private string? TryCompileWorksheetCountLogical(Frame frame, WorksheetCountLogicalArgument first,
        WorksheetCountUnionOperands second, out bool overlength)
    {
        overlength = false;
        // Diagnose a size limit only after confirming both arguments are complete comparisons.
        var left = TryCompileWorksheetCountUnionComparison((frame.Opening + 1, first.End), first.Operands, out var leftOverlength);
        if (left is null && !leftOverlength) { return null; }
        var right = TryCompileWorksheetCountUnionComparison((frame.Start, tokens.Count), second, out var rightOverlength);
        if (right is null && !rightOverlength) { return null; }

        var opening = tokens[frame.Opening].Text;
        if (left is null || right is null || opening.Length + left.Length + right.Length + 2 > MaxFormulaLength)
        {
            overlength = true;
            return null;
        }
        return opening + left + "," + right + ")";
    }

    private WorksheetCountPredicate? ReadWorksheetCountUnionOperand(MappedCall call, string carrier,
        WorksheetCountPredicate? count)
    {
        if (call.Name != "COUNT" || call.Arguments.Count != 1 || !IsCalcWorksheetFormula()) { return null; }

        var function = frames.FindLastIndex(static frame => frame.Function);
        if (function >= 0)
        {
            var owner = frames[function];
            if (!(function == 1 && owner is { Opening: 0, Separators: 0 } && tokens[0].Text is ("IF(" or "NOT(" or "N("))
                && !(owner.Separators < 2 && (IsWorksheetCountLogical(owner) || IsWorksheetCountLogicalCondition(owner, function))))
            { return null; }
        }

        if (count is { Shape: WorksheetCountShape.ReferenceUnion }) { return count; }
        var term = CompileWorksheetCountUnion(call.Arguments[0], out var overlength);
        return term is not null || overlength ? new(carrier, term, WorksheetCountShape.ReferenceUnion) : null;
    }

    private string? CompileWorksheetCountConditional((int Start, int End) condition,
        (int Start, int End) whenTrue, (int Start, int End) whenFalse, WorksheetCountPredicate count)
    {
        // A partial deletion can leave a Boolean format over a selected number after Calc reopens the ODS.
        if (count.Shape == WorksheetCountShape.SeparateReferences
                ? !IsWorksheetCountStatusArm(whenTrue) || !IsWorksheetCountStatusArm(whenFalse)
                : !IsQualifiedClassifierScalar(whenTrue) || !IsQualifiedClassifierScalar(whenFalse))
        { return null; }

        if (CompileWorksheetCountComparison(condition, count) is not { } comparison) { return null; }
        var conditional = NativeCall("IF", [comparison, TokenText(whenTrue), TokenText(whenFalse)]);
        if (count.Shape != WorksheetCountShape.SingleReference && conditional.Length > MaxFormulaLength) { return OverlengthWorksheetCount(); }
        CheckNesting(conditional, "COUNT");
        return conditional;
    }

    private string? CompileWorksheetCountComparison((int Start, int End) condition, WorksheetCountPredicate count)
    {
        var (start, end) = condition;
        if (end != start + 3) { return null; }
        var countFirst = ReferenceEquals(tokens[start].Text, count.Carrier);
        var operation = tokens[start + 1].Text;
        var threshold = tokens[countFirst ? end - 1 : start];
        if ((!countFirst && !ReferenceEquals(tokens[end - 1].Text, count.Carrier)) || !IsWorksheetCountComparison(operation)
            || !threshold.TryNumericLiteral(out var value) || value != Math.Truncate(value)
            || value is < 0 or > (1L << 53))
        { return null; }

        if (count.Term is not { } term) { return OverlengthWorksheetCount(); }
        return countFirst ? term + operation + threshold.Text : threshold.Text + operation + term;
    }

    private string? CompileWorksheetCountUnionComparison((int Start, int End) argument, WorksheetCountUnionOperands operands)
    {
        var comparison = TryCompileWorksheetCountUnionComparison(argument, operands, out var overlength);
        return overlength ? OverlengthWorksheetCount() : comparison;
    }

    private string? TryCompileWorksheetCountUnionComparison((int Start, int End) argument,
        WorksheetCountUnionOperands operands, out bool overlength)
    {
        overlength = false;
        if (operands is not { First: { } left, Second: { } right }) { return null; }
        var (start, end) = Unwrap(argument);
        if (end - start < 3) { return null; }
        var operationIndex = Math.Max(start, tokens[start].GroupEnd) + 1;
        if (operationIndex >= end - 1 || !IsWorksheetCountComparison(tokens[operationIndex].Text)) { return null; }

        var (leftStart, leftEnd) = Unwrap((start, operationIndex));
        var (rightStart, rightEnd) = Unwrap((operationIndex + 1, end));
        if (leftEnd != leftStart + 1 || rightEnd != rightStart + 1
            || !ReferenceEquals(tokens[leftStart].Text, left.Carrier) || !ReferenceEquals(tokens[rightStart].Text, right.Carrier))
        { return null; }

        var operation = tokens[operationIndex].Text;
        var leftGroups = leftStart - start;
        var rightGroups = rightStart - operationIndex - 1;
        var outerGroups = start - argument.Start;
        if (left.Term is not { } first || right.Term is not { } second
            || first.Length + operation.Length + second.Length + 2 * (leftGroups + rightGroups + outerGroups) > MaxFormulaLength)
        {
            overlength = true;
            return null;
        }
        return ParenthesizeWorksheetCount(ParenthesizeWorksheetCount(first, leftGroups) + operation
            + ParenthesizeWorksheetCount(second, rightGroups), outerGroups);
    }

    private static string ParenthesizeWorksheetCount(string expression, int groups)
        => groups == 0 ? expression : new string('(', groups) + expression + new string(')', groups);

    private enum WorksheetCountStatusArm { Text, Logical }

    private bool IsWorksheetCountStatusArm((int Start, int End) argument)
        => ReadWorksheetCountStatusArm(argument) is not null;

    private WorksheetCountStatusArm? ReadWorksheetCountStatusArm((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end == start + 1 && (tokens[start].AuthoredLiteral ?? tokens[start].Text).StartsWith('"'))
        { return WorksheetCountStatusArm.Text; }
        return NumericLogicalLiteral(start, end) is not null ? WorksheetCountStatusArm.Logical : null;
    }

    private static bool IsWorksheetCountComparison(string operation) => operation is "=" or "<>" or "<" or "<=" or ">" or ">=";

    private readonly record struct WorksheetCountFallback(int End, string? Term);

    private bool InWorksheetCountFallbackPrimary()
        => frames.Count >= 2 && frames[1] is { Opening: 0, Separators: 0 } && tokens[0].Text == "IFERROR(";

    private WorksheetCountFallback? TryReadWorksheetCountFallback(Frame frame)
    {
        if (frames.Count != 2 || !InWorksheetCountFallbackPrimary() || !IsCalcWorksheetFormula()
            || tokens[frame.Opening].Text != "COUNT("
            || (frame.Mapped?.Arguments ?? frame.ComparisonSelectionArguments) is not { Count: > 1 } arguments)
        { return null; }

        var term = CompileWorksheetCountArguments(arguments, out var overlength);
        if (term is null && !overlength) { return null; }
        // An ordinary COUNT finishes with a closing token. The mapped COUNT is a single token.
        return new(frame.Mapped is null ? tokens.Count + 1 : frame.Opening + 1, term);
    }

    private string? CompileWorksheetCountFallback(Frame frame, ReadOnlySpan<char> remaining, WorksheetCountFallback count)
    {
        if (frame is not { Opening: 0, Separators: 1 } || tokens[0].Text != "IFERROR("
            || frame.Start != count.End + 1 || !remaining.TrimStart().IsEmpty)
        { return null; }

        var fallback = (frame.Start, tokens.Count);
        var (first, last) = Unwrap(fallback);
        if (!(last == first + 1 && (tokens[first].AuthoredLiteral ?? tokens[first].Text).StartsWith('"'))
            && !TrySignedNumericLiteral(fallback, out _))
        { return null; }
        if (count.Term is not { } term) { return OverlengthWorksheetCount(); }
        var expression = NativeCall("IFERROR", [term, TokenText(fallback)]);
        if (expression.Length > MaxFormulaLength) { return OverlengthWorksheetCount(); }

        context.Unsupported("Excel may return the remaining COUNT immediately after deleting a referenced cell or range. Calc can select the IFERROR fallback until the workbook is reopened.");
        CheckNesting(expression, "COUNT");
        return expression;
    }

    private bool CanNormalizeWorksheetCount(Frame frame)
        => frame is { Opening: 0, Mapped: null } && tokens[0].Text == "COUNT("
            && (frame.Separators == 0 || frame.ComparisonSelectionArguments is not null) && IsCalcWorksheetFormula();

    private (int Start, int End)? ReadLeftWorksheetCountUnion(Frame frame, ReadOnlySpan<char> remaining)
    {
        if (frame is not { Opening: 0, Separators: 0, Mapped: null } || tokens[0].Text != "COUNT("
            || !IsCalcWorksheetFormula())
        { return null; }

        remaining = remaining.TrimStart();
        return remaining.Length > 1 && IsCountArithmeticOperator(remaining[..1])
            && remaining[1..].TrimStart().StartsWith("COUNT(", StringComparison.OrdinalIgnoreCase)
            ? (frame.Start, tokens.Count) : null;
    }

    private bool IsRightWorksheetCountUnion(Frame frame, int leftEnd)
        => frame.Opening == leftEnd + 2 && frame.Separators == 0 && frame.Mapped is null
            && tokens[frame.Opening].Text == "COUNT(" && IsCountArithmeticOperator(tokens[leftEnd + 1].Text);

    private string? CompileWorksheetCountUnionArithmetic(Frame frame, (int Start, int End) left, ReadOnlySpan<char> remaining)
    {
        if (frames.Count != 1 || !remaining.TrimStart().IsEmpty || !IsRightWorksheetCountUnion(frame, left.End))
        { return null; }

        var first = CompileWorksheetCountUnion(left, out var firstOverlength);
        if (first is null && !firstOverlength) { return null; }
        var second = CompileWorksheetCountUnion((frame.Start, tokens.Count), out var secondOverlength);
        if (second is null && !secondOverlength) { return null; }
        if (first is null || second is null || first.Length + 1 + second.Length > MaxFormulaLength)
        { return OverlengthWorksheetCount(); }

        var expression = first + tokens[left.End + 1].Text + second;
        CheckNesting(expression, "COUNT");
        return expression;
    }

    private bool RetainWorksheetCountReference(bool containsUnion, int? leftCountUnionEnd)
    {
        if (frames.Count == 1) { return false; }
        if (CanNormalizeWorksheetCount(frames[1])) { return true; }
        if (leftCountUnionEnd is { } leftEnd && IsRightWorksheetCountUnion(frames[1], leftEnd)) { return true; }
        if (frames.Count == 3 && frames[2] is { Opening: 1 } && tokens[1].Text == "COUNT("
            && InWorksheetCountFallbackPrimary() && IsCalcWorksheetFormula())
        { return true; }
        var enclosing = frames.Count - 1;
        if (containsUnion && !frames[enclosing].Function)
        {
            // A parenthesized union is parsed in a group inside its COUNT.
            enclosing = frames.FindLastIndex(static frame => frame.Function);
        }
        return enclosing >= 1 && WorksheetCountArithmeticPrefix(frames[enclosing], enclosing) >= 0;
    }

    // Retain reference geometry before the closing parenthesis confirms the entire arithmetic expression.
    private int WorksheetCountArithmeticPrefix(Frame frame, int enclosingFrameCount)
    {
        if (frame.Opening < 0 || tokens[frame.Opening].Text != "COUNT(" || frame.Mapped is not null
            || frame.Separators != 0 || !IsCalcWorksheetFormula()) { return -1; }

        var groups = enclosingFrameCount - 1;
        var prefix = frame.Opening - groups;
        if (prefix is < 0 or > 2
            || prefix == 1 && tokens[0].Text != "-"
            || prefix == 2 && (!tokens[0].NumericLiteral || !IsCountArithmeticOperator(tokens[1].Text)))
        { return -1; }

        for (var index = 0; index < groups; index++)
        {
            if (frames[index + 1].Function || tokens[prefix + index].Text != "(") { return -1; }
        }
        return prefix;
    }

    private bool IsWorksheetCountArithmetic(Frame frame, ReadOnlySpan<char> remaining)
    {
        var prefix = WorksheetCountArithmeticPrefix(frame, frames.Count);
        if (prefix < 0) { return false; }
        remaining = remaining.TrimStart();
        for (var index = 1; index < frames.Count; index++)
        {
            if (remaining.IsEmpty || remaining[0] != ')') { return false; }
            remaining = remaining[1..].TrimStart();
        }
        return prefix != 0 ? remaining.IsEmpty
            : remaining.Length > 1 && IsCountArithmeticOperator(remaining[..1])
                && TryFiniteNumber(remaining[1..].Trim(), out _);
    }

    private static bool IsCountArithmeticOperator(ReadOnlySpan<char> operation) => operation is "+" or "-" or "*" or "/";

    private bool IsCalcWorksheetFormula()
        => calcProducer && !namedDefinition && !validationScalar && !validationRange && !InArrayCalculation();

    private string? CompileWorksheetCount(Frame frame)
    {
        if (frame.Separators == 0)
        {
            var argument = (frame.Start, tokens.Count);
            if (CompileWorksheetCountTerm(argument) is { } term) { return term; }
            var union = CompileWorksheetCountUnion(argument, out var unionOverlength);
            return unionOverlength ? OverlengthWorksheetCount() : union;
        }
        if (frame.ComparisonSelectionArguments is not { Count: > 1 } arguments) { return null; }
        var expression = CompileWorksheetCountArguments(arguments, out var overlength);
        return overlength ? OverlengthWorksheetCount() : expression;
    }

    private string? CompileWorksheetCountArguments(IReadOnlyList<(int Start, int End)> arguments, out bool overlength)
    {
        overlength = false;
        if (arguments.Count == 1) { return CompileWorksheetCountTerm(arguments[0]); }
        var terms = new string[arguments.Count];
        for (var index = 0; index < terms.Length; index++)
        {
            if (CompileWorksheetCountTerm(arguments[index]) is not { } term) { return null; }
            terms[index] = term;
        }
        overlength = 4 + terms.Length + terms.Sum(term => term.Length) > MaxFormulaLength;
        return overlength ? null : NativeCall("SUM", terms);
    }

    private string? OverlengthWorksheetCount()
    {
        context.Unsupported("Preserving Calc COUNT logical inputs exceeds the XLSX 8192-character bound. Lossy conversion retains native COUNT.");
        return null;
    }

    private string? CompileWorksheetCountUnion((int Start, int End) argument, out bool overlength)
    {
        overlength = false;
        var (start, end) = Unwrap(argument);
        var length = end - start;
        if (length < 3 || length % 2 == 0 || !tokens[start + 1].UnionOperator) { return null; }

        var references = new string[(length + 1) / 2];
        for (var index = start; index < end; index += 2)
        {
            if (index != start && !tokens[index - 1].UnionOperator
                || ReadWorksheetCountReference((index, index + 1)) is not { } reference) { return null; }
            references[(index - start) / 2] = reference;
        }

        // A broken member invalidates the entire Calc union. COUNT returns zero even if other members survive.
        var tests = string.Join(',', references.Select(static reference => $"ISREF({reference})"));
        var masks = string.Join(',', references.Select(WorksheetCountMask));
        var expression = $"IF(IFERROR(AND({tests}),FALSE()),SUM({masks}),0)";
        overlength = expression.Length > MaxFormulaLength;
        return overlength ? null : expression;
    }

    private string? CompileWorksheetCountTerm((int Start, int End) argument)
    {
        if (ReadWorksheetCountReference(argument) is not { } reference) { return null; }
        // Separate COUNT arguments retain the editor's treatment of a reference broken by deletion.
        return $"IF(IFERROR(ISREF({reference}),FALSE()),{WorksheetCountMask(reference)},COUNT({reference}))";
    }

    private static string WorksheetCountMask(string reference) => $"SUMPRODUCT(--{CalcNumberPredicate(reference)})";

    private string? ReadWorksheetCountReference((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        if (last != first + 1 || tokens[first] is not
            { AuthoredReference: true, ContainsAbsentWorksheet: false, Area: { } area } token
            || area.First is not { Shape: 0, Sheet: null } || area.Last is not { Shape: 0, Sheet: null }
            || area.First.Row > area.Last.Row || area.First.Column > area.Last.Column)
        { return null; }
        return token.Text;
    }

    private string? CompileType(MappedCall call)
    {
        RequireArguments(call, 1);
        if (LookupQuery(call) is { } lookup) { return lookup; }
        var argument = call.Arguments[0];
        var (first, last) = Unwrap(argument);
        var token = tokens[first];
        if (last == first + 1 && token.DefinedName && lookupNames.IsScalarDatabaseResult(token.Text, context.Sheet))
        { return $"TYPE({token.Text})"; }
        var area = last == first + 1 ? token.Area : null;
        if (area is not null && !SameWorksheet(area))
        { return UnsupportedReference("TYPE cannot dereference an area across multiple worksheets."); }
        if (last == first + 1 && token.ConditionalType is { } conditional
            && RenderCombinedScope(conditional, call.PrefixLength, call.Name) is { } typedConditional)
        {
            call.GeneratedLet = conditional;
            return typedConditional;
        }

        var scope = CalendarScope(call, "Type");
        var operand = Argument(argument);
        if ((GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument)) is { } generated)
        {
            foreach (var binding in generated.Program.Declarations) { scope.BindName(binding.Name, binding.Value); }
            operand = generated.Result;
        }

        if (last == first + 1 && token.MatrixValue == MatrixValueKind.Inverse)
        {
            // A legacy Excel formula can reduce a LET result before TYPE sees it.
            // A successful inverse has numeric entries, including for a 1-by-1 matrix.
            var matrixType = scope.Finish(call, $"IF(ISERROR(INDEX({operand},1,1)),16,64)");
            CheckNesting(matrixType, call.Name);
            return matrixType;
        }

        var logical = IsLogicalTypeOperand(first, last);
        if (area is null && !token.MayReturnReference && (logical || ArrayOperandProducesValues(argument)))
        {
            var valueClassification = ClassifyTypeValue(scope, operand, logical);
            var valueType = scope.Count == 0 ? valueClassification : scope.Finish(call, valueClassification);
            CheckNesting(valueType, call.Name);
            return valueType;
        }

        var scalarType = ScalarType(operand);
        var classification = $"TYPE({operand})";
        var multipleCells = area is not null && !IsSingleCell(area);
        var referenceNeedsIntersection = token.MayReturnReference && (last != first + 1 || token.ComputedExtent != (1, 1));
        if (!InArrayCalculation() && (multipleCells || referenceNeedsIntersection))
        {
            var reference = multipleCells ? null : scope.Bind("reference", $"IFERROR({ReferenceSelectionTest(argument, includeAreas: true)},FALSE())");
            var height = BindExtent("height", "ROWS");
            var width = BindExtent("width", "COLUMNS");
            var (row, column, misses) = BindWorksheetIntersection(scope, "", operand, height, width, "0", "0",
                area?.First.Sheet is not null, named: reference is not null);
            var selected = $"INDEX({operand},{row},{column})";
            var selectedType = $"IF({misses},#VALUE!,TYPE({selected}))";
            var selectedScalarType = ScalarType(selected);
            if (reference is null) { scalarType = selectedScalarType; classification = selectedType; }
            else
            {
                scalarType = $"IF({reference},{selectedScalarType},{scalarType})";
                classification = $"IF({reference},{selectedType},{classification})";
            }

            string BindExtent(string name, string function)
            {
                var dimension = $"{function}({operand})";
                return scope.Bind(name, reference is null ? dimension : $"IF({reference},{dimension},1)");
            }
        }

        // Calc returns 8 for a reference to a formula cell. That reference
        // still supplies its evaluated value to the ordinary type predicates.
        // Inspect the reference directly so Calc retains its logical type.
        var formula = scope.Finish(call, ClassifyTypeReference(scope, classification, scalarType));
        CheckNesting(formula, call.Name);
        return formula;
    }

    private static string ScalarType(string value) => $"IF(ISLOGICAL({value}),4,IF(ISTEXT({value}),2,1))";

    private static string ClassifyTypeReference(LetScope scope, string classification, string asScalar)
    {
        var kind = scope.Bind("kind", classification);
        return $"IF({kind}=8,{asScalar},{kind})";
    }

    private static string ClassifyTypeValue(LetScope scope, string operand, bool logical)
    {
        var type = $"TYPE({operand})";
        if (!logical) { return type; }
        // Calc can classify a computed logical as numeric. Keep the
        // OpenFormula type while retaining the native array and error codes.
        var kind = scope.Bind("kind", type);
        return $"IF({kind}=1,4,{kind})";
    }

    private LetProgram? ClassifyConditionalType(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count != 3 || arguments.Any(argument => argument.Start == argument.End)
            || !IsCalcScalarArgument(arguments[0])) { return null; }
        var yes = ReadArm(arguments[1], "yes");
        var no = ReadArm(arguments[2], "no");
        if (yes is null || no is null) { return null; }
        var predicate = GeneratedLetOperand(arguments[0]) ?? GeneratedLetArithmetic(arguments[0]);
        return ComposeConditional(call, predicate, yes, no, classifyType: true);

        LetOperand? ReadArm((int Start, int End) argument, string name)
        {
            var (first, last) = Unwrap(argument);
            if (last == first + 1 && tokens[first].ConditionalType is { } conditional) { return new(conditional, false); }
            var logical = IsLogicalTypeOperand(first, last);
            var cell = last == first + 1 && tokens[first].ScalarCell;
            if (!cell && !logical && !ArrayOperandProducesValues(argument)) { return null; }
            var scope = new LetScope(CalendarPrefix(call, "_xlpm.ct.", nested: true) + name + ".", nested: true);
            var value = Argument(argument);
            if (!cell && (GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument)) is { } generated)
            {
                foreach (var binding in generated.Program.Declarations) { scope.BindName(binding.Name, binding.Value); }
                value = generated.Result;
            }
            var classification = cell ? ClassifyTypeReference(scope, $"TYPE({value})", ScalarType(value))
                : ClassifyTypeValue(scope, value, logical);
            scope.Finish(classification, logical: false, out var program);
            return program is null ? null : new(program, false);
        }
    }

    private bool IsLogicalTypeOperand(int first, int last)
    {
        var token = tokens[first];
        if (token.Before || tokens[last - 1].After) { return false; }
        if (last == first + 1) { return token.ReturnsLogical || token.ScalarComparison; }
        if (ReadScalarResult(first, last) == ScalarResult.Logical) { return true; }
        var predicate = token.Text.EndsWith('(') && IsLogicalFunction(token.Text.AsSpan(0, token.Text.Length - 1));
        var depth = 0;
        for (var index = first; index < last; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var text = tokens[index].Text;
            if (text.EndsWith('(')) { depth++; }
            else if (text == ")") { depth--; }
            else if (depth == 0 && text is "=" or "<>" or "<" or "<=" or ">" or ">=") { return true; }
            if (predicate && depth == 0) { predicate = index == last - 1; }
        }
        return predicate;
    }

    private static bool IsLogicalFunction(ReadOnlySpan<char> name)
        => name is "TRUE" or "FALSE" or "AND" or "OR" or "NOT" or "XOR" or "EXACT" or "ISBLANK" or "ISERROR"
            or "ISERR" or "ISNA" or "ISNUMBER" or "ISTEXT" or "ISNONTEXT" or "ISLOGICAL" or "ISFORMULA" or "ISREF"
            or "ISEVEN" or "ISODD";
}
