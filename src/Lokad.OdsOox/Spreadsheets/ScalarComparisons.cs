using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string ScalarComparisonBindingPrefix = "_xlpm.sc.";
    private int scalarComparisonBindings;
    private int deferredScalarComparisons;
    private bool unqualifiedCaseComparison;

    private void ReduceScalarComparison(Frame frame, bool wholeFormula, WorksheetCountPredicate? worksheetCount,
        WorksheetCountUnionOperands worksheetCountUnions)
    {
        if (frame.Comparison == -1) { return; }
        if (frame.Comparison < 0) { unqualifiedCaseComparison |= CaseSensitive == true; return; }
        var supportedContext = !(frame.Union || namedDefinition && !InOffsetDefinition()
            || validationRange && !validationOffsetList || InArrayCalculation());
        if (!supportedContext && CaseSensitive != true) { return; }
        if (supportedContext && wholeFormula)
        {
            var argument = (frame.Start, tokens.Count);
            var predicate = CompileWorksheetCountUnionComparison(argument, worksheetCountUnions)
                ?? (worksheetCount is { } count ? CompileWorksheetCountComparison(argument, count) : null);
            if (predicate is not null)
            {
                // The whole-formula group leaves its opening and closing parentheses on the token stream.
                if (predicate.Length + 2 * (frames.Count - 1) > MaxFormulaLength) { OverlengthWorksheetCount(); }
                else
                {
                    CheckNesting(predicate, "COUNT");
                    ReplaceTail(frame.Start, predicate, numeric: false);
                    return;
                }
            }
        }
        var leftArgument = (frame.Start, frame.Comparison);
        var rightArgument = (frame.Comparison + 1, tokens.Count);
        var left = ReadOperand(leftArgument);
        var right = ReadOperand(rightArgument);
        var op = tokens[frame.Comparison].Text;
        if (left is not { } a || right is not { } b || !supportedContext)
        {
            if (supportedContext && TryReduceComputedComparison(frame.Start, leftArgument, rightArgument, op, wholeFormula)) { return; }
            if (CaseSensitive == true && (left is null || left.Value.Operand.CanBeText) && (right is null || right.Value.Operand.CanBeText))
            { unqualifiedCaseComparison = true; }
            return;
        }
        var operands = new ComparisonOperands(a.Operand, b.Operand);
        var matchText = MatchesText(operands, op);
        unqualifiedCaseComparison |= CaseSensitive == true && operands.CanCompareText && !matchText;
        if (!(a.Operand.Cell || b.Operand.Cell || a.Logical != b.Logical || matchText)) { return; }

        var comparison = a.Value + op + b.Value;
        if (a.Operand.Cell && b.Operand.Cell)
        { comparison = PreserveScalarArithmeticErrors(comparison, a.Operand.Raw, b.Operand.Raw, skipLiteralErrors: false); }
        LetProgram? program = null;
        DeferredComparison? deferred = null;
        if ((a.Operand.Cell || b.Operand.Cell) && a.NonzeroNumber && b.NonzeroNumber)
        {
            if (InBooleanComposition())
            {
                deferred = new(operands, op);
                deferredScalarComparisons++;
            }
            else { comparison = RenderScalarComparison(operands, op, comparison, out program); }
        }
        else if (matchText) { comparison = WithCaseSensitiveEquality(operands, op, comparison); }
        CheckNesting(comparison, "Scalar comparison");
        // Calc can use its native predicate while Excel evaluates the compiled comparison.
        string? calcSelector = null;
        if (program is not null && (!operands.CanCompareText || matchText) && ReferenceOrdinalContext())
        {
            var source = Argument(leftArgument) + op + Argument(rightArgument);
            calcSelector = matchText ? WithCaseSensitiveEquality(operands, op, source) : source;
        }
        ReplaceTail(frame.Start, comparison, numeric: false);
        tokens[^1] = tokens[^1] with
        {
            ScalarComparison = true, GeneratedLet = program, DeferredComparison = deferred, CalcSelector = calcSelector
        };

        (ComparisonOperand Operand, string Value, bool Logical, bool NonzeroNumber)? ReadOperand((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            if (end == start + 1 && tokens[start].ScalarCell)
            {
                var cell = tokens[start].Text;
                return (new(cell, true), NormalizeLogical(cell), false, true);
            }
            if (NumericLogicalLiteral(start, end) is { } logical) { return (new(logical, false), logical, true, logical != "0"); }
            var numeric = TrySignedNumericLiteral(argument, out var number);
            if (numeric || end == start + 1 && tokens[start].Text.StartsWith('"'))
            {
                var literal = Argument(argument);
                return (new(literal, false), literal, false, numeric && number != 0);
            }
            return null;
        }
    }

    private static bool IsEquality(string op) => op is "=" or "<>";

    private bool MatchesText(ComparisonOperands operands, string op)
        => CaseSensitive != false && operands.CanCompareText && IsEquality(op);

    private static string WithCaseSensitiveEquality(ComparisonOperands operands, string op, string fallback)
    {
        var (left, right) = operands;
        var equality = $"EXACT({left.Raw},{right.Raw})";
        if (op == "<>") { equality = $"NOT({equality})"; }
        if (!left.Cell && !right.Cell) { return equality; }
        var text = left.Cell && right.Cell ? IsTextPair(left.Raw, right.Raw) : $"ISTEXT({(left.Cell ? left.Raw : right.Raw)})";
        return $"IF({text},{equality},{fallback})";
    }

    private static string IsTextPair(string left, string right) => $"ISTEXT({left})*ISTEXT({right})";

    private bool InBooleanComposition()
    {
        var found = false;
        foreach (var frame in frames)
        {
            if (!frame.Function) { continue; }
            if (frame.Mapped is not null || !CanShareComparisonArguments(tokens[frame.Opening].Text)) { return false; }
            found = true;
        }
        return found;
    }

    private static bool CanShareComparisonArguments(string function)
        => function is "AND(" or "OR(" or "NOT(" or "IF(";

    private IEnumerable<(int Start, int End)> ScalarArgumentRanges(int first, int last)
    {
        var begin = first + 1;
        for (var index = begin; index < last - 1; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.GroupEnd > index) { index = token.GroupEnd; }
            else if (token.NativeScalarEnd > index) { index = token.NativeScalarEnd - 1; }
            else if (token.Text == ",")
            {
                yield return (begin, index);
                begin = index + 1;
            }
        }
        yield return (begin, last - 1);
    }

    private ScalarResult ReadScalarResult(int start, int end)
    {
        (start, end) = Unwrap((start, end));
        if (start == end) { return ScalarResult.Unknown; }
        var token = tokens[start];
        if (token.Before || tokens[end - 1].After) { return ScalarResult.Unknown; }
        if (end == start + 1)
        {
            if (token.ScalarComparison) { return ScalarResult.Logical; }
            if (IsError(token.Text)) { return ScalarResult.Error; }
            if (token.Text.StartsWith('"')) { return ScalarResult.Value; }
        }
        if (token.NativeScalarEnd == end && token.NativeScalarResult != ScalarResult.Unknown)
        { return token.NativeScalarResult; }
        return TrySignedNumericLiteral((start, end), out _) ? ScalarResult.Value : ScalarResult.Unknown;
    }

    private Frame RememberScalarArgument(Frame frame)
    {
        if (frame.Separators == 0 && tokens[frame.Opening].Text == "CHOOSE("
            && IsQualifiedClassifierScalar((frame.Start, tokens.Count)))
        { frame = frame with { QualifiedMathChooseSelector = true }; }
        if (frame.Mapped is not null || !CanShareComparisonArguments(tokens[frame.Opening].Text)) { return frame; }
        var result = ReadScalarResult(frame.Start, tokens.Count);
        return frame with
        {
            HasUnknownScalarArgument = frame.HasUnknownScalarArgument || result == ScalarResult.Unknown,
            IfConditionEnd = frame.Separators == 0 && result == ScalarResult.Logical && tokens[frame.Opening].Text == "IF("
                ? tokens.Count : frame.IfConditionEnd,
            ScalarThen = frame.Separators == 1 ? result : frame.ScalarThen
        };
    }

    private void RememberScalarResult(Frame frame)
    {
        if (!frame.Function || frame.Mapped is not null) { return; }
        var opening = tokens[frame.Opening];
        var mixedIfConditionEnd = 0;
        var result = opening.Text switch
        {
            "TRUE(" or "FALSE(" when frame.Start == tokens.Count && frame.Separators == 0 => ScalarResult.Logical,
            _ when frame.HasUnknownScalarArgument || !CanShareComparisonArguments(opening.Text) => ScalarResult.Unknown,
            _ => ReadResult()
        };
        if (result != ScalarResult.Unknown || mixedIfConditionEnd != 0)
        {
            tokens[frame.Opening] = opening with
            {
                NativeScalarEnd = tokens.Count + 1, NativeScalarResult = result, MixedIfConditionEnd = mixedIfConditionEnd
            };
        }

        ScalarResult ReadResult()
        {
            var last = ReadScalarResult(frame.Start, tokens.Count);
            if (last == ScalarResult.Unknown) { return last; }
            if (opening.Text != "IF(") { return ScalarResult.Logical; }
            if (frame.Separators == 1 && last == ScalarResult.Logical) { return last; }
            if (frame.Separators != 2) { return ScalarResult.Unknown; }
            if (frame.ScalarThen == ScalarResult.Error) { return last; }
            if (last == ScalarResult.Error || last == frame.ScalarThen) { return frame.ScalarThen; }
            mixedIfConditionEnd = frame.IfConditionEnd;
            return ScalarResult.Unknown;
        }
    }

    private string RenderScalarComparison(ComparisonOperands operands, string op, string fallback, out LetProgram? program)
    {
        if (MatchesText(operands, op)) { fallback = WithCaseSensitiveEquality(operands, op, fallback); }
        var prefix = ScalarComparisonBindingPrefix + (scalarComparisonBindings++).ToString(CultureInfo.InvariantCulture) + ".";
        var scope = new LetScope(prefix, nested: true);
        var lhs = scope.Bind("a", operands.Left.Number);
        var rhs = scope.Bind("b", operands.Right.Number);
        var (available, difference) = BindComparisonDifference(scope, lhs, rhs);
        var formula = scope.Finish($"IF({available},{difference}{op}0,{fallback})", logical: true, out program);
        if (program is not null && InnermostMappedCall() is ({ Name: "IF", Arguments.Count: 0 } or { Name: Ifs })
            && operands.Left.Cell != operands.Right.Cell
            && TryFiniteNumber(operands.Left.Cell ? operands.Right.Raw : operands.Left.Raw, out var literal)
            && Math.Abs(literal) >= 1E-280)
        { program = program with { LiteralComparison = new(operands, op, fallback) }; }
        return formula;
    }

    private static (string Available, string Difference) BindComparisonDifference(LetScope scope, string lhs, string rhs)
        => BindComparisonDifference(scope, lhs, rhs, unscaledComparison: false);

    private static (string Available, string Difference) BindComparisonDifference(LetScope scope, string lhs, string rhs, bool unscaledComparison)
        => BindComparisonDifference(scope, lhs, rhs, unscaledComparison, out _);

    private static (string Available, string Difference) BindComparisonDifference(LetScope scope, string lhs, string rhs,
        bool unscaledComparison, out string sign)
        => BindComparisonDifference(scope, lhs, rhs, unscaledComparison, sharedDifference: null, out sign);

    private static (string Available, string Difference) BindComparisonDifference(LetScope scope, string lhs, string rhs,
        bool unscaledComparison, string? sharedDifference, out string sign)
    {
        sign = scope.Bind("p", $"SIGN({lhs})");
        var magnitudeLeft = scope.Bind("m", $"ABS({lhs})");
        var magnitudeRight = scope.Bind("n", $"ABS({rhs})");
        // Comparing magnitudes avoids overflow for large operands of opposite signs.
        var difference = sharedDifference is null
            ? BindCalcApproximateDifference(scope, magnitudeLeft, magnitudeRight, null, comparison: true, unscaledComparison)
            : $"{sharedDifference}({magnitudeLeft},{magnitudeRight})";
        return ($"{sign}*SIGN({rhs})>0", $"{difference}*{sign}");
    }

    private static string BindLiteralComparison(LetScope scope, LiteralComparison comparison)
    {
        var left = scope.Bind("a", comparison.Operands.Left.Number);
        var right = scope.Bind("b", comparison.Operands.Right.Number);
        // One magnitude is at least 1E-280, so the scale in the comparison is always one.
        var (available, difference) = BindComparisonDifference(scope, left, right, unscaledComparison: true);
        return $"IF({available},{difference}{comparison.Operator}0,{comparison.Fallback})";
    }

    private string? InlineLiteralComparison(LiteralComparison comparison, int limit)
    {
        if (limit <= 0) { return null; }
        var scope = new LetScope(ScalarComparisonBindingPrefix, nested: true);
        _ = scope.Finish(BindLiteralComparison(scope, comparison), logical: true, out var scoped);
        if (scoped is null) { return null; }
        var substitutions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var declaration in scoped.Declarations)
        {
            var expanded = Expand(declaration.Value);
            if (expanded is null) { return null; }
            substitutions.Add(declaration.Name, "(" + expanded + ")");
        }
        return Expand(scoped.Result);

        string? Expand(string expression)
        {
            var output = new StringBuilder(expression.Length);
            var names = substitutions.GetAlternateLookup<ReadOnlySpan<char>>();
            for (var position = 0; position < expression.Length;)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var start = position;
                if (expression[position] is '"' or '\'')
                {
                    SkipQuoted(expression, ref position);
                    output.Append(expression.AsSpan(start, position - start));
                }
                else if (expression.AsSpan(position).StartsWith(ScalarComparisonBindingPrefix, StringComparison.Ordinal))
                {
                    while (position < expression.Length && IdentifierCharacter(expression[position])) { position++; }
                    if (!names.TryGetValue(expression.AsSpan(start, position - start), out var value)) { return null; }
                    output.Append(value);
                }
                else { output.Append(expression[position++]); }
                if (output.Length > limit) { return null; }
            }
            return output.ToString();
        }
    }

    private string? ShareScalarComparisons(out bool usesArray)
    {
        usesArray = false;
        if (deferredScalarComparisons == 0) { return null; }
        var (start, end) = (0, tokens.Count);
        var resultType = ReadScalarResult(start, end);
        var (opening, closing) = Unwrap((start, end));
        var body = tokens[opening];
        var conditionOnly = body.MixedIfConditionEnd != 0 && body.NativeScalarEnd == closing;
        if (deferredScalarComparisons == 1 || !conditionOnly && resultType is not (ScalarResult.Logical or ScalarResult.Value))
        {
            RenderDeferredComparisons(start: 0);
            return null;
        }
        // A scalar IF outside LET preserves the selected Boolean in Calc.
        if (conditionOnly) { (start, end) = (opening + 1, body.MixedIfConditionEnd); }

        var positions = new Dictionary<ComparisonOperands, int>();
        var inputs = new List<ComparisonOperands>();
        var textEquality = false;
        var computed = false;
        var comparisons = 0;
        for (var index = start; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.DeferredComparison is not { } comparison)
            {
                computed |= token is { ScalarComparison: true, GeneratedLet: not null };
                continue;
            }
            if (positions.TryAdd(comparison.Operands, inputs.Count + 1)) { inputs.Add(comparison.Operands); }
            textEquality |= comparison.Operands.CanCompareText && IsEquality(comparison.Operator);
            comparisons++;
        }
        if (conditionOnly && (inputs.Count != 1 || comparisons != deferredScalarComparisons))
        {
            RenderDeferredComparisons(start: 0);
            return null;
        }
        var pack = inputs.Count > 1;
        usesArray = pack;
        var scope = new LetScope("_xlpm.sc", nested: false);
        var (order, equality) = BindOrder();
        var formula = scope.Finish(Render(start, end), logical: conditionOnly || resultType == ScalarResult.Logical, out _);
        if (conditionOnly) { formula = TokenText((0, start)) + formula + TokenText((end, tokens.Count)); }
        if (formula.Length > MaxFormulaLength) { Limit("Shared scalar comparisons exceed the XLSX 8192-character bound."); }
        CheckNesting(formula, "Shared scalar comparisons");
        return formula;

        string RenderOrderedCall(int first, int last)
        {
            // Native AND/OR in a packed Calc formula can report a later argument's error.
            var args = new List<string>();
            foreach (var (start, end) in ScalarArgumentRanges(first, last))
            {
                args.Add(scope.Bind("arg" + Dimension(start), Render(start, end)));
            }
            var failure = scope.Bind("fault" + Dimension(first), FirstExpressionError(args));
            return $"IF(ISERROR({failure}),{failure},{tokens[first].Text}{string.Join(',', args)}))";
        }

        string Render(int first, int last)
        {
            var result = new StringBuilder();
            for (var index = first; index < last; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var token = tokens[index];
                if (computed && token.Text is ("AND(" or "OR(") && token.NativeScalarEnd > index + 1 && token.NativeScalarEnd <= last
                    && tokens.FindIndex(index + 1, token.NativeScalarEnd - index - 2,
                        static item => item is { ScalarComparison: true, GeneratedLet: not null }) >= 0)
                {
                    result.Append(RenderOrderedCall(index, token.NativeScalarEnd));
                    index = token.NativeScalarEnd - 1;
                    continue;
                }
                if (token.DeferredComparison is not { } comparison)
                {
                    if (token is { ScalarComparison: true, GeneratedLet: { } program })
                    {
                        foreach (var declaration in program.Declarations) { scope.BindName(declaration.Name, declaration.Value); }
                        result.Append(program.Result);
                    }
                    else { AppendToken(result, token); }
                    continue;
                }
                var value = equality is not null && IsEquality(comparison.Operator) ? equality : order;
                if (pack)
                {
                    result.Append("INDEX(").Append(value).Append(',').Append(Dimension(positions[comparison.Operands])).Append(')');
                }
                else { result.Append(value); }
                result.Append(comparison.Operator).Append('0');
            }
            return result.ToString();
        }

        (string Order, string? Equality) BindOrder()
        {
            // Calc needs short CHOOSE argument lists. Passing columns to VSTACK
            // retains individual errors, including errors in inactive IF branches.
            const int maxColumnSize = 24;
            var columns = (inputs.Count + maxColumnSize - 1) / maxColumnSize;
            var columnSize = (inputs.Count + columns - 1) / columns;
            var chunks = inputs.Chunk(columnSize).Select(chunk =>
                (Inputs: chunk, Indexes: string.Join(';', Enumerable.Range(1, chunk.Length).Select(Dimension)))).ToArray();
            var left = scope.Bind("l", Pack(true, static operand => operand.Raw));
            var right = scope.Bind("r", Pack(false, static operand => operand.Raw));
            var lhs = scope.Bind("a", $"IFERROR(N({left}),0)");
            var rhs = scope.Bind("b", $"IFERROR(N({right}),0)");
            var (available, difference) = BindComparisonDifference(scope, lhs, rhs);
            // Native array values can materialize blank references as zero. Carry blankness separately
            // so a blank still compares as an empty string against a text operand.
            var leftBlank = scope.Bind("lb0", Pack(true, Blank));
            var rightBlank = scope.Bind("rb0", Pack(false, Blank));
            var a = scope.Bind("ll", Normalize(left, lhs, leftBlank, right));
            var b = scope.Bind("rr", Normalize(right, rhs, rightBlank, left));
            var fallback = $"({a}>{b})-({a}<{b})";
            var order = scope.Bind("o", PreserveScalarArithmeticErrors($"IF({available},SIGN({difference}),{fallback})",
                left, right, skipLiteralErrors: false));
            // Keep equality independent from the locale-dependent ordering of text.
            var equality = textEquality ? scope.Bind("eq", $"IF({IsTextPair(left, right)},1-{TextEquals(left, right)},{order})") : null;
            return (order, equality);

            string TextEquals(string a, string b) => CaseSensitive == false ? $"({a}={b})" : $"EXACT({a},{b})";

            string Pack(bool first, Func<ComparisonOperand, string> render)
            {
                if (!pack) { return render(first ? inputs[0].Left : inputs[0].Right); }
                var joined = chunks.Select(chunk =>
                    $"CHOOSE({{{chunk.Indexes}}},{string.Join(',', chunk.Inputs.Select(input => render(first ? input.Left : input.Right)))})");
                return chunks.Length == 1 ? joined.Single() : $"_xlfn.VSTACK({string.Join(',', joined)})";
            }

            static string Blank(ComparisonOperand operand) => operand.Cell ? $"ISBLANK({operand.Raw})" : "FALSE()";
            static string Normalize(string raw, string number, string blank, string other)
                => $"IF({blank},IF(ISTEXT({other}),\"\",0),IF(ISLOGICAL({raw}),{number},{raw}))";
        }
    }

    private void RenderDeferredComparisons(int start)
    {
        if (deferredScalarComparisons == 0) { return; }
        for (var index = start; index < tokens.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.DeferredComparison is not { } comparison) { continue; }
            var text = RenderScalarComparison(comparison.Operands, comparison.Operator, token.Text, out var program);
            tokens[index] = token with { Text = text, GeneratedLet = program, DeferredComparison = null };
            deferredScalarComparisons--;
            characters += text.Length - token.Text.Length;
            CheckLength();
            CheckNesting(text, "Scalar comparison");
        }
    }

    private readonly record struct ComparisonOperand(string Raw, bool Cell)
    {
        public string Number => Cell ? $"IFERROR(N({Raw}),0)" : Raw;
        public bool CanBeText => Cell || Raw.StartsWith('"');
    }
    private readonly record struct ComparisonOperands(ComparisonOperand Left, ComparisonOperand Right)
    {
        public bool CanCompareText => Left.CanBeText && Right.CanBeText;
    }
    private sealed record DeferredComparison(ComparisonOperands Operands, string Operator);
    private sealed record LiteralComparison(ComparisonOperands Operands, string Operator, string Fallback);
    private enum ScalarResult { Unknown, Logical, Value, Error }
}
