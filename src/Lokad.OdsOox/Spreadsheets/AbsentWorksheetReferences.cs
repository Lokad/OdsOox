namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record AbsentWorksheetResult(AbsentWorksheetChoice? Choice, bool Unqualified);
    private sealed record AbsentWorksheetChoice(bool IsIf, string Selector, AbsentWorksheetResult?[] Missing, string[] Values);
    private static readonly AbsentWorksheetResult MissingCell = new(null, false);
    private static readonly AbsentWorksheetResult UnqualifiedMissingCellSelection = new(null, true);

    private bool FinishReferenceTerm(ref Frame frame, int absentWorksheetReferences)
    {
        if (!frame.HasReferenceTermOperator) { return true; }
        frame = frame with { HasReferenceTermOperator = false };
        if (absentWorksheetReferences == frame.AbsentAtOpen) { return true; }
        var start = frame.ReferenceTermStart < 0 ? frame.Start : frame.ReferenceTermStart;
        if (tokens.FindIndex(start, tokens.Count - start, static token => token.ContainsAbsentWorksheet) < 0)
        { return true; }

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
        return new(new(isIf, TokenText(arguments[0]), missing, values), false);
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
