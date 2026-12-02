namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record AbsentWorksheetResult(AbsentWorksheetChoice? Choice, bool Unqualified);
    private sealed record AbsentWorksheetChoice(bool IsIf, string Selector, AbsentWorksheetResult?[] Missing, string[] Values)
    {
        public bool QualifiedUnionChoice { get; init; }
    }
    private static readonly AbsentWorksheetResult MissingCell = new(null, false);
    private static readonly AbsentWorksheetResult UnqualifiedMissingCellSelection = new(null, true);

    private sealed record ConditionalSumChoice(int End, string Selector, string WhenTrue, string WhenFalse);
    private sealed record ConditionalSumUnion(string Selector, bool MissingWhenTrue, IReadOnlyList<string> Cells)
    {
        public ConditionalSumChoice? LiveChoice { get; init; }
        public int ChoiceIndex { get; init; }
        public int End { get; init; }
    }

    private ConditionalSumChoice? ReadLiveConditionalSumChoice(Frame frame)
    {
        if (!frame.Function || tokens[frame.Opening].Text != "IF("
            || (frame.Mapped?.Arguments ?? frame.ComparisonSelectionArguments) is not [var condition, var whenTrue, var whenFalse]
            || !IsQualifiedLiveSumCondition(condition) || !IsLiveAuthoredCell(whenTrue) || !IsLiveAuthoredCell(whenFalse))
        { return null; }

        return new(tokens.Count + 1, TokenText(condition), Argument(whenTrue), Argument(whenFalse));
    }

    private bool IsQualifiedLiveSumCondition((int Start, int End) argument)
    {
        if (IsQualifiedReferenceChoiceCondition(argument)) { return true; }
        var (start, end) = Unwrap(argument);
        return end >= start + 3 && tokens[start].Text is ("ISBLANK(" or "ISTEXT(" or "ISERROR(" or "ISNA(")
            && tokens[end - 1].Text == ")" && IsLiveAuthoredCell((start + 1, end - 1));
    }

    private bool TryDeferConditionalSumUnion(ref Frame frame, int start, ReadOnlySpan<char> remaining, bool containsAbsence)
    {
        if (start != frame.Start || namedDefinition || validationScalar || validationRange
            || !IsCompleteSumArgument(remaining) || InArrayCalculation())
        { return false; }
        if (!containsAbsence && tokens.FindIndex(start, tokens.Count - start,
                static token => token.ConditionalSumChoice is not null) < 0)
        { return false; }

        AbsentWorksheetChoice? choice = null;
        ConditionalSumChoice? liveChoice = null;
        var choiceIndex = -1;
        List<string> cells = [];
        var end = tokens.Count;
        var index = start;
        while (index < end)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            var next = Math.Max(index + 1, Math.Max(token.GroupEnd + 1, token.AbsentWorksheetSelectionEnd));
            next = Math.Max(next, token.ConditionalSumChoice?.End ?? 0);
            var argument = (index, next);
            if (IsLiveAuthoredCell(argument)) { cells.Add(Argument(argument)); }
            else if (containsAbsence && choice is null && ReadAbsentWorksheetCell(argument)?.Choice is { QualifiedUnionChoice: true } selection)
            {
                choice = selection;
                cells.Add(selection.Values[selection.Missing[0] is null ? 0 : 1]);
            }
            else if (!containsAbsence && liveChoice is null
                && tokens[Unwrap(argument).Start].ConditionalSumChoice is { } live)
            {
                liveChoice = live;
                choiceIndex = cells.Count;
                cells.Add(live.WhenTrue);
            }
            else { return false; }

            index = next;
            if (index == end) { break; }
            if (!tokens[index++].UnionOperator) { return false; }
        }
        if (cells.Count < 2) { return false; }
        if (liveChoice is not null)
        {
            // Keep the original argument available if another SUM argument prevents lowering.
            tokens[start] = tokens[start] with
            {
                ConditionalSumUnion = new(liveChoice.Selector, false, cells)
                { LiveChoice = liveChoice, ChoiceIndex = choiceIndex, End = end }
            };
            return true;
        }

        if (choice is null) { return false; }
        ReplaceTail(start, string.Join(',', cells), numeric: false);
        tokens[^1] = tokens[^1] with
        {
            ContainsAbsentWorksheet = true,
            ConditionalSumUnion = new(choice.Selector, choice.Missing[0] is not null, cells)
        };
        TrackReferenceOperators(InnermostMappedCall(), true, 1 - cells.Count);
        frame = frame with { UnionCount = 0 };
        return true;
    }

    private bool IsCompleteSumArgument(ReadOnlySpan<char> remaining)
        => CompleteArgumentFrame(frames[^1].Start, remaining) is { } frame && tokens[frame.Opening].Text == "SUM(";

    private Frame? CompleteArgumentFrame(int start, ReadOnlySpan<char> remaining)
        => CompleteArgumentFrame(start, remaining, out _);

    private Frame? CompleteArgumentFrame(int start, ReadOnlySpan<char> remaining, out int frameIndex)
    {
        frameIndex = -1;
        for (var index = frames.Count - 1; index > 0; index--)
        {
            var frame = frames[index];
            if (remaining.IsEmpty || start != frame.Start) { return null; }
            if (frame.Function)
            {
                if (remaining[0] is not (')' or ';')) { return null; }
                frameIndex = index;
                return frame;
            }
            if (remaining[0] != ')') { return null; }
            start = frame.Start - 1;
            remaining = remaining[1..].TrimStart();
        }
        return null;
    }

    private bool TryCompileConditionalReferenceSum(Frame frame, out string? expression)
    {
        expression = null;
        if (!frame.Function || tokens[frame.Opening].Text != "SUM("
            || (frame.Mapped?.Arguments ?? frame.ComparisonSelectionArguments) is not { } arguments)
        { return false; }

        ConditionalSumUnion? union = null;
        var unionIndex = -1;
        var multiple = false;
        var hasMissing = false;
        for (var index = 0; index < arguments.Count; index++)
        {
            if (ReadUnion(arguments[index]) is not { } candidate) { continue; }
            hasMissing |= candidate.LiveChoice is null;
            if (union is not null) { multiple = true; continue; }
            union = candidate;
            unionIndex = index;
        }
        if (union is null) { return false; }
        if (multiple || arguments.Count + union.Cells.Count - 1 > 255) { return hasMissing; }
        var orderedArguments = new string[arguments.Count];
        var numericArguments = new string[arguments.Count];
        for (var index = 0; index < arguments.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (index == unionIndex)
            {
                continue;
            }

            // Other arguments must be free of evaluation errors. Their error
            // precedence against the selected branch is otherwise significant.
            if (!TryNumericLiteral(arguments[index], out _)) { return hasMissing; }
            orderedArguments[index] = numericArguments[index] = Argument(arguments[index]);
        }

        var sum = RenderBranch(union.Cells);
        var alternate = ReferenceErrorFormula;
        if (union.LiveChoice is { } live)
        {
            var cells = union.Cells.ToArray();
            cells[union.ChoiceIndex] = live.WhenFalse;
            alternate = RenderBranch(cells);
        }
        expression = union.MissingWhenTrue ? $"IF({union.Selector},{alternate},{sum})"
            : $"IF({union.Selector},{sum},{alternate})";
        return true;

        string RenderBranch(IReadOnlyList<string> cells)
        {
            // N counts logicals as numbers and ignores cell text. If that sum
            // fails, the reference list returns the first cell error in both editors.
            orderedArguments[unionIndex] = $"({string.Join(',', cells)})";
            numericArguments[unionIndex] = string.Join(',', cells.Select(static cell => $"N({cell})"));
            return $"IFERROR(SUM({string.Join(',', numericArguments)}),SUM({string.Join(',', orderedArguments)}))";
        }

        ConditionalSumUnion? ReadUnion((int Start, int End) argument)
        {
            var (first, last) = Unwrap(argument);
            if (first == last) { return null; }
            var candidate = tokens[first].ConditionalSumUnion;
            return candidate is not null && last == (candidate.LiveChoice is null ? first + 1 : candidate.End)
                ? candidate : null;
        }
    }

    private bool FinishReferenceTerm(ref Frame frame, int absentWorksheetReferences, ReadOnlySpan<char> remaining)
    {
        if (!frame.HasReferenceTermOperator) { return true; }
        frame = frame with { HasReferenceTermOperator = false };
        var start = frame.ReferenceTermStart < 0 ? frame.Start : frame.ReferenceTermStart;
        if (absentWorksheetReferences == frame.AbsentAtOpen)
        {
            if (frame.Union && !remaining.IsEmpty)
            { _ = TryDeferConditionalSumUnion(ref frame, start, remaining, containsAbsence: false); }
            return true;
        }
        if (tokens.FindIndex(start, tokens.Count - start, static token => token.ContainsAbsentWorksheet) < 0)
        { return true; }

        if (!remaining.IsEmpty && TryDeferConditionalSumUnion(ref frame, start, remaining, containsAbsence: true)) { return true; }

        // Check already-resolved operand errors in expression order before
        // dereferencing an absent cell in a concatenation.
        string? error = null;
        var missingArea = false;
        var geometry = 0;
        var unions = 0;
        var commas = 0;
        var index = start;
        while (index < tokens.Count)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var end = Math.Max(index, tokens[index].GroupEnd) + 1;
            if (end < tokens.Count && tokens[index].Text == "NA(" && tokens[end].Text == ")") { end++; }
            var (first, last) = Unwrap((index, end));
            var token = tokens[first];
            var na = last == first + 2 && token.Text == "NA(" && tokens[first + 1].Text == ")"
                || last == first + 1 && token.Text == "#N/A";
            if (na) { error ??= "#N/A"; }
            else if (last != first + 1 || !token.AuthoredReference && !token.ResolvedReferenceError) { return false; }
            else if (token.ContainsAbsentWorksheet && token.Text == "#NAME?")
            {
                missingArea = true;
                error ??= token.Text;
            }
            else if (token.ResolvedReferenceError) { error ??= token.Text; }
            else if (token.Text == "#REF!") { error ??= ReferenceErrorFormula; }

            index = end;
            if (index == tokens.Count) { break; }
            var operation = tokens[index++];
            if (operation.UnionOperator)
            {
                unions++;
                if (operation.Text == ",") { commas++; }
            }
            else if (operation.Text is ":" or " ") { geometry++; }
            else { return false; }
        }
        if (geometry != 0 && !missingArea || ReferenceQueryConsumer(throughIndex: true, includeFrequency: true)?.Name == "FREQUENCY")
        { return false; }

        ReplaceTail(start, error ?? ReferenceErrorFormula, numeric: false);
        tokens[^1] = tokens[^1] with { ContainsAbsentWorksheet = true, ResolvedReferenceError = true };
        var consumer = InnermostMappedCall();
        TrackReferenceOperators(consumer, true, -unions);
        TrackReferenceOperators(consumer, false, -geometry);
        frame = frame with { UnionCount = frame.UnionCount - commas };
        return true;
    }

    private string? ResolvedReferenceError((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start].ResolvedReferenceError ? tokens[start].Text : null;
    }

    private string? ReferencePositionError((int Start, int End) argument)
    {
        var (first, last) = argument;
        if (last == first + 2 && tokens[first].Text == "NA(" && tokens[first + 1].Text == ")") { return "NA()"; }
        return last == first + 1 && (IsError(tokens[first].Text) || tokens[first].ResolvedReferenceError)
            ? tokens[first].Text : null;
    }

    private bool InspectsReferenceOperandError(out bool nestedErrorType)
    {
        var inspect = false;
        var nested = false;
        nestedErrorType = false;
        for (var index = frames.Count - 1; index > 0; index--)
        {
            var frame = frames[index];
            if (!frame.Function) { continue; }
            if (frame.Separators == 0)
            {
                var name = tokens[frame.Opening].Text;
                if (name is "ISNA(" or "ISERR(") { return true; }
                if (name == "ERROR.TYPE(")
                {
                    nestedErrorType = nested;
                    return true;
                }
                inspect |= name == "IFNA(";
            }
            nested = true;
        }
        return inspect;
    }

    private AbsentWorksheetResult? ReadAbsentWorksheetCell((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (start == end) { return null; }
        var token = tokens[start];
        return end == start + 1 || end == token.AbsentWorksheetSelectionEnd ? token.AbsentWorksheetCell : null;
    }

    private bool IsAbsentWorksheetNameError((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start] is { ContainsAbsentWorksheet: true, Text: "#NAME?" };
    }

    private AbsentWorksheetResult? ReadAbsentWorksheetResult(Frame frame)
    {
        if (!frame.Function || tokens[frame.Opening].Text is not ("IF(" or "CHOOSE(" or "IFERROR(" or "IFNA(")
            || (frame.Mapped?.Arguments ?? frame.ComparisonSelectionArguments) is not { Count: >= 2 } arguments)
        { return null; }
        var function = tokens[frame.Opening].Text;
        if (function is "IFERROR(" or "IFNA(")
        {
            var primary = ReadAbsentWorksheetCell(arguments[0]);
            if (primary == MissingCell) { return MissingCell; }
            return primary is not null || ReadAbsentWorksheetCell(arguments[1]) is not null
                ? UnqualifiedMissingCellSelection : null;
        }
        var isIf = function == "IF(";
        if (isIf && arguments.Count > 3) { return null; }
        var count = isIf ? 2 : arguments.Count - 1;
        AbsentWorksheetResult?[]? missing = null;
        for (var index = 1; index < arguments.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (ReadAbsentWorksheetCell(arguments[index]) is not { } result) { continue; }
            missing ??= new AbsentWorksheetResult?[count];
            missing[index - 1] = result;
        }
        if (missing is null) { return null; }
        var values = new string[count];
        for (var index = 0; index < count; index++)
        {
            values[index] = index + 1 == arguments.Count ? "FALSE()" : TokenText(arguments[index + 1]);
        }
        var qualifiedUnionChoice = isIf && arguments.Count == 3 && IsQualifiedReferenceChoiceCondition(arguments[0])
            && (missing[0] == MissingCell && IsLiveAuthoredCell(arguments[2])
                || missing[1] == MissingCell && IsLiveAuthoredCell(arguments[1]));
        return new(new(isIf, TokenText(arguments[0]), missing, values) { QualifiedUnionChoice = qualifiedUnionChoice }, false);
    }

    private bool IsQualifiedReferenceChoiceCondition((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start].ScalarComparison
            || end == start + 2 && tokens[start].Text is ("TRUE(" or "FALSE(" or "NA(") && tokens[start + 1].Text == ")";
    }

    private bool IsLiveAuthoredCell((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start] is { AuthoredReference: true, ScalarCell: true, ContainsAbsentWorksheet: false };
    }

    private string? CatchValueError(AbsentWorksheetResult result, string fallback)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (result.Unqualified || result.Choice is not null && InArrayCalculation())
        { return UnsupportedReference("IFERROR has no qualified mapping for this computed selection of an absent worksheet cell."); }
        if (result.Choice is not { } choice) { return ReferenceErrorFormula; }
        var length = choice.Selector.Length + fallback.Length;
        var branches = new string[choice.Values.Length];
        for (var index = 0; index < branches.Length; index++)
        {
            var value = choice.Values[index];
            var branch = choice.Missing[index] is { } missing ? CatchValueError(missing, fallback)
                : value.Length == 0 ? "0" : $"IFERROR({value},{fallback})";
            if (branch is null) { return null; }
            branches[index] = branch;
            length += branch.Length;
            if (length > MaxFormulaLength) { Limit("A translated IFERROR selection exceeds the XLSX formula-length bound."); }
        }
        // Route an error in the selector to the fallback. The selected branch
        // still distinguishes a broken reference from a calculated error value.
        if (choice.IsIf)
        { return $"CHOOSE(IFERROR(IF({choice.Selector},2,3),1),{fallback},{branches[0]},{branches[1]})"; }
        var ordinals = Enumerable.Range(1, branches.Length).Select(Dimension);
        var ordinal = $"IFERROR(CHOOSE({choice.Selector},{string.Join(',', ordinals)}),0)";
        var scope = new LetScope("", true, NextCompactDistributionBinding);
        var position = scope.Bind("missingChoice", ordinal);
        return scope.Finish($"IF({position}=0,{fallback},CHOOSE({position},{string.Join(',', branches)}))", logical: false, out _);
    }
}
