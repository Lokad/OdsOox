namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct SheetReference(string Formula, bool Direct, bool SingleSheet);

    private string? CompileSheetSpanQuery(MappedCall call, bool count)
    {
        RequireArguments(call, count ? call.Arguments.Count : 1);
        if (call.HasNestedReferenceOperator)
        { return UnsupportedReference(call.Name + " requires reference operators to occupy a complete reference argument."); }
        var scope = CalendarScope(call, "Span");
        var sequence = 0;
        var inspected = count && InspectsReferenceOperandError(out _);
        var failedArgument = !count ? -1 : inspected
            ? call.Arguments.FindLastIndex(argument => ResolvedReferenceError(argument) is not null)
            : call.Arguments.FindIndex(argument => ResolvedReferenceError(argument) is not null);
        var firstArgument = inspected ? failedArgument + 1 : 0;
        var endArgument = !inspected && failedArgument >= 0 ? failedArgument : call.Arguments.Count;
        List<string> counts = [], uncertainSizes = [];
        for (var index = firstArgument; index < endArgument; index++)
        {
            var argument = call.Arguments[index];
            var intersection = tokens.FindIndex(argument.Start, argument.End - argument.Start,
                static token => token.ReferenceIntersectionOperator) >= 0;
            var concatenation = tokens.FindIndex(argument.Start, argument.End - argument.Start, static token => token.Text == "~") >= 0;
            if (intersection || concatenation)
            {
                var result = CompileReferenceOperators(scope, argument, count ? ReferenceQuery.SheetCount : ReferenceQuery.SheetIndex,
                    intersection, concatenation, ref sequence);
                if (result is null)
                {
                    return UnsupportedReference(call.Name + (concatenation
                        ? " requires complete reference expressions with live grid bounds for intersections."
                        : " requires complete range and intersection expressions with live grid bounds."));
                }
                if (!count) { return Finish(result); }
                if (concatenation)
                {
                    result = scope.Bind("areas" + Dimension(++sequence), result);
                    uncertainSizes.Add(result);
                }
                counts.Add(result);
                continue;
            }
            var endpoints = SheetRangeEndpoints(argument);
            var range = endpoints.Count > 1;
            var uncertainRange = false;
            List<string> starts = [], ends = [];
            foreach (var (first, last) in endpoints)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (HasUnqualifiedSheetSelection(first, last)) { return UnqualifiedSheetSelection(call); }
                if (range && !IsSheetRangeEndpoint(first, last)
                    || tokens.FindIndex(first, last - first, static token => token.Text == ":") >= 0)
                { return UnsupportedReference(call.Name + " requires the range to occupy a complete reference argument."); }

                var reference = ReadSheetReference(scope, first, last);
                var stem = Dimension(++sequence);
                if (range)
                {
                    var position = NativeSheetQuery("SHEET", reference);
                    var size = reference.SingleSheet || reference.Direct && !count ? "1" : ReadSize(reference);
                    if (!reference.Direct)
                    {
                        uncertainRange = true;
                        if (count) { size = scope.Bind("n" + stem, size); }
                        position = $"IF({size}>0,{position},0)";
                    }
                    if (count)
                    {
                        position = scope.Bind("p" + stem, position);
                        ends.Add($"{position}+{size}");
                    }
                    starts.Add(position);
                }
                else
                {
                    if (!count)
                    { return UnsupportedReference(call.Name + " requires the range to occupy a complete reference argument."); }
                    var size = ReadSize(reference);
                    if (reference.SingleSheet) { counts.Add(size); }
                    else
                    {
                        size = scope.Bind("n" + stem, size);
                        if (!reference.Direct) { uncertainSizes.Add(size); }
                        counts.Add(AuthoredCount(scope, "p" + stem, reference.Formula, size, includeZero: !reference.Direct));
                    }
                }
            }
            if (!range) { continue; }

            // A range spans the outermost physical tabs of all its endpoints.
            // Remove helper tabs from that interval once, after measuring it.
            var start = scope.Bind("first" + Dimension(sequence), Extreme("MIN", starts));
            if (!count) { return Finish(ValidateRange(AuthoredIndex(start))); }
            var span = scope.Bind("size" + Dimension(sequence), $"{Extreme("MAX", ends)}-{start}");
            counts.Add(ValidateRange(AuthoredSpan(start, span)));

            string ValidateRange(string result) => uncertainRange ? $"IF({start}>0,{result},#VALUE!)" : result;
        }

        if (failedArgument >= 0)
        {
            var error = ResolvedReferenceError(call.Arguments[failedArgument])!;
            // A non-reference count of zero is a type failure only when no
            // operand supplies an error. Classifying the result observes
            // later argument errors before the first visible failure.
            if (!inspected) { counts.Reverse(); }
            foreach (var operand in counts)
            {
                var result = scope.Bind("e" + Dimension(++sequence), operand);
                error = $"IF(ISERROR({result}),{result},{error})";
            }
            return Finish(error);
        }

        var sum = counts.Count == 1 ? counts[0] : NativeCall("SUM", counts);
        if (uncertainSizes.Count == 0) { return Finish(sum); }
        // Calc evaluates argument errors before rejecting a non-reference
        // argument. A zero count carries the type failure until after summing.
        var total = scope.Bind("total", sum);
        return Finish($"IF(ISERROR({total}),{total},IF({Extreme("MIN", uncertainSizes)}>0,{total},#VALUE!))");

        static string ReadSize(SheetReference reference)
        {
            var size = NativeSheetQuery("SHEETS", reference);
            if (!reference.Direct)
            {
                // A sheet name is valid for SHEET but cannot be a range endpoint.
                // SHEETS checks reference identity before a position is used.
                size = $"IFERROR({size},{ReferenceError(reference.Formula, "0")})";
            }
            return size;
        }

        string Finish(string result)
        {
            var output = scope.Count == 0 ? result : scope.Finish(call, result);
            CheckNesting(output, call.Name);
            return output;
        }

        static string NativeSheetQuery(string name, SheetReference reference) => $"_xlfn.{name}({reference.Formula})";
    }

    private static string Extreme(string name, List<string> values)
        => values.Count <= 255 ? NativeCall(name, values)
            : NativeCall(name, values.Chunk(255).Select(chunk => NativeCall(name, chunk)));

    private SheetReference ReadSheetReference(LetScope scope, int first, int last)
    {
        var token = tokens[first];
        var direct = last == first + 1 && (token.Area is not null || token.ScalarCell);
        var single = direct && (token.Area is not { } area || SameWorksheet(area));
        var argument = (first, last);
        var reference = GeneratedSheetOperand(argument) is { } projected
            ? LiftSheetReference(scope, projected) : Argument(argument);
        return new(reference, direct, single);
    }

    private List<(int First, int Last)> SheetRangeEndpoints((int Start, int End) argument)
    {
        List<(int First, int Last)> endpoints = [];
        Stack<(int Start, int End)> pending = new();
        pending.Push(argument);
        while (pending.TryPop(out var part))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var (first, last) = Unwrap(part);
            var split = first;
            var depth = 0;
            for (; split < last; split++)
            {
                var token = tokens[split];
                if (token.GroupEnd > split) { split = token.GroupEnd; }
                else if (token.Text.EndsWith('(')) { depth++; }
                else if (token.Text == ")") { depth--; }
                else if (depth == 0 && token.Text == ":") { break; }
            }
            if (split == last) { endpoints.Add((first, last)); }
            else
            {
                pending.Push((split + 1, last));
                pending.Push((first, split));
            }
        }
        return endpoints;
    }

    private bool IsSheetRangeEndpoint(int first, int last)
    {
        if (last == first + 1) { return true; }
        if (!tokens[first].Text.EndsWith('(')) { return false; }
        var depth = 0;
        for (var index = first; index < last; index++)
        {
            var token = tokens[index];
            if (token.GroupEnd > index) { index = token.GroupEnd; }
            else if (token.Text.EndsWith('(')) { depth++; }
            else if (token.Text == ")" && --depth == 0) { return index == last - 1; }
        }
        return false;
    }
}
