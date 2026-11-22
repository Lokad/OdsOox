namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private int deferredIndexCharacters;

    private sealed record IndexComparison(SelectionExpression Left, SelectionExpression Right, string Operator, int Length);
    private readonly record struct ComparisonOrdinal(string Text, int Limit)
    {
        public string? Literal => LiteralComparisonOrdinal(Text, Limit);
    }
    private sealed record IndexBooleanTerm(string Text, IReadOnlyList<IndexBooleanTerm> Arguments, IndexComparison? Comparison, bool ReadsError)
    {
        public bool IsIf => Text == "IF(" && Arguments.Count != 0;
    }

    private static string? LiteralComparisonOrdinal(string raw, int limit)
        => TryFiniteNumber(raw, out var value) && value >= 0 && value <= limit && value == Math.Truncate(value)
            ? Dimension((int)value) : null;

    private string? ComposeIndexComparisons(out bool usesArray)
    {
        usesArray = false;
        var tree = ReadTerm(0, tokens.Count);
        if (tree is null || ReadScalarResult(0, tokens.Count) != ScalarResult.Logical) { return null; }
        var packed = false;
        var scope = new LetScope("", nested: false, NextComparisonBinding);
        var body = RenderRegion(tree, null, [], handlerAfter: false);
        if (body is null || scope.Count > MaxLetBindings) { return null; }
        var expression = scope.Count == 0 ? body : scope.Finish(body, logical: true, out _);
        if (expression.Length > MaxFormulaLength) { return null; }
        CheckNesting(expression, "Shared INDEX comparisons");
        usesArray = packed;
        return expression;

        IndexBooleanTerm? ReadTerm(int first, int last)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            (first, last) = Unwrap((first, last));
            if (first == last) { return null; }
            var token = tokens[first];
            if (last == first + 1 && token.IndexComparison is { } comparison)
            {
                var readsError = false;
                if (!TrackErrorHandlers(comparison.Left, true, ref readsError)
                    || !TrackErrorHandlers(comparison.Right, true, ref readsError)) { return null; }
                return new("", [], comparison, readsError);
            }
            if (token.NativeScalarEnd != last || !CanShareComparisonArguments(token.Text))
            {
                if (last == first + 1 && token.DeferredComparison is { } direct)
                {
                    var operands = direct.Operands;
                    return new("", [], new(SimpleOperand(operands.Left), SimpleOperand(operands.Right), direct.Operator, 0), false);
                }
                // Preserve native scalar arguments that need no separate LET.
                if (token.GeneratedLet is not null || ReadScalarResult(first, last) == ScalarResult.Unknown) { return null; }
                return new(TokenText((first, last)), [], null, false);
            }
            List<IndexBooleanTerm> arguments = [];
            foreach (var (begin, end) in ScalarArgumentRanges(first, last))
            {
                if (ReadTerm(begin, end) is not { } argument) { return null; }
                arguments.Add(argument);
            }
            if (token.Text == "IF(" && arguments.Skip(1).Any(static arg => arg.ReadsError)) { return null; }
            return new(token.Text, arguments, null, arguments.Exists(static arg => arg.ReadsError));

            static SelectionExpression SimpleOperand(ComparisonOperand operand) => new(
                [new(operand.Raw, false, false, !operand.Cell, 0, null) { ScalarCell = operand.Cell }],
                [new('\0', 0, -1, -1, false)], false);
        }

        string? RenderRegion(IndexBooleanTerm term, string? condition, Dictionary<ComparisonOrdinal, string> known, bool handlerAfter)
        {
            if (term.IsIf)
            {
                if (RenderRegion(term.Arguments[0], condition, known, handlerAfter) is not { } test) { return null; }
                var predicate = scope.Bind("", test);
                var branches = new string[term.Arguments.Count];
                branches[0] = predicate;
                for (var index = 1; index < branches.Length; index++)
                {
                    var arm = term.Arguments[index];
                    if (arm.Comparison is null && arm.Arguments.Count == 0) { branches[index] = arm.Text; continue; }
                    var check = index == 1 ? predicate : $"NOT({predicate})";
                    if (condition is not null) { check = $"IF({condition},{check},0)"; }
                    var active = scope.Bind("", $"IFERROR({check},0)");
                    // Inputs read by the predicate are available in either arm.
                    // Decoders in one arm cannot supply values to its sibling.
                    if (RenderRegion(arm, active, new(known), handlerAfter) is not { } branch) { return null; }
                    branches[index] = branch;
                }
                return NativeCall("IF", branches);
            }

            List<IndexComparison> comparisons = [];
            Collect(term);
            var positions = BindPackedComparisonPositions(scope, comparisons, condition, known, out var packsPositions);
            if (condition is not null && comparisons.Any(comparison => !IsGuardedComparison(comparison, positions))) { return null; }
            packed |= packsPositions || comparisons.Count > 1;
            var binder = new ScalarArithmeticBindings(this, scope) { PackedPositions = positions, EvaluationGuard = condition };
            var inputs = comparisons.Select(comparison =>
                (Left: binder.Bind(comparison.Left.Tokens, comparison.Left.Steps),
                 Right: binder.Bind(comparison.Right.Tokens, comparison.Right.Steps))).ToArray();
            var results = BindPackedComparisonResults(scope, comparisons, inputs);
            var nextResult = 0;
            return Render(term, handlerAfter);

            void Collect(IndexBooleanTerm current)
            {
                if (current.Comparison is { } comparison) { comparisons.Add(comparison); }
                else if (!current.IsIf)
                {
                    foreach (var child in current.Arguments) { Collect(child); }
                }
            }

            string? Render(IndexBooleanTerm current, bool handlerFollows)
            {
                if (current.Comparison is not null) { return results[nextResult++]; }
                if (current.IsIf) { return RenderRegion(current, condition, known, handlerFollows); }
                if (current.Arguments.Count == 0) { return current.Text; }
                var arguments = new string[current.Arguments.Count];
                // Calc isolates evaluated errors while a later function can
                // consume them. Once the last handler runs, evaluation stops
                // at the first new error. AND and OR read isolated errors in reverse.
                var split = arguments.Length;
                if (!handlerFollows)
                {
                    split--;
                    while (split > 0 && !current.Arguments[split].ReadsError) { split--; }
                }
                for (var i = 0; i < arguments.Length; i++)
                {
                    if (Render(current.Arguments[i], i < split) is not { } child) { return null; }
                    arguments[i] = child;
                }
                if (current.Text == "NOT(" || arguments.Length == 1)
                { return current.Text + string.Join(',', arguments) + ")"; }
                for (var i = 0; i < arguments.Length; i++) { arguments[i] = scope.Bind("", arguments[i]); }
                var error = scope.Bind("", FirstExpressionError([.. arguments.AsSpan(split), .. arguments.Take(split).Reverse()]));
                return $"IF(ISERROR({error}),{error},{current.Text}{string.Join(',', arguments)}))";
            }
        }

        bool TrackErrorHandlers(SelectionExpression expression, bool unconditional, ref bool readsError)
        {
            foreach (var token in expression.Tokens)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (token.ComparisonIndex is { } index && (!TrackErrorHandlers(index.Row, unconditional, ref readsError)
                    || !TrackErrorHandlers(index.Column, unconditional, ref readsError))) { return false; }
                if (token.ComparisonSelection is not { } selection) { continue; }
                if (selection.ErrorTest is not null)
                {
                    if (!unconditional) { return false; }
                    readsError = true;
                }
                if (!TrackErrorHandlers(selection.Selector, unconditional, ref readsError)) { return false; }
                foreach (var branch in selection.Choices)
                {
                    if (!TrackErrorHandlers(branch, false, ref readsError)) { return false; }
                }
            }
            return true;
        }

        string NextComparisonBinding()
        {
            var index = variableBalanceBindings;
            if (index >= CompactVariableBalanceLetters.Length) { return NextVariableBalanceBinding(); }
            variableBalanceBindings++;
            return LetParameterPrefix + CompactVariableBalanceLetters[index];
        }
    }

    private static bool IsGuardedComparison(IndexComparison comparison,
        IReadOnlyDictionary<ComparisonIndex, (string Row, string Column)> positions)
        => IsGuardedOperand(comparison.Left, positions) && IsGuardedOperand(comparison.Right, positions);

    // Guard the input and value reads for simple INDEX operands, leaving
    // the numeric calculations between them free of repeated IF wrappers.
    // Other operand expressions have their own evaluation rules.
    private static bool IsGuardedOperand(SelectionExpression expression,
        IReadOnlyDictionary<ComparisonIndex, (string Row, string Column)> positions)
        => expression.Atom is { } token && (token.ComparisonIndex is { } index ? positions.ContainsKey(index)
            : token.ScalarCell || token.NumericLiteral || token.Text.StartsWith('"') || IsError(token.Text) || IsArithmeticLiteralCall(token.Text));

    private Dictionary<ComparisonIndex, (string Row, string Column)> BindPackedComparisonPositions(LetScope scope,
        IReadOnlyList<IndexComparison> comparisons, string? condition, Dictionary<ComparisonOrdinal, string> known,
        out bool packsPositions)
    {
        var indexes = new Dictionary<ComparisonIndex, (ComparisonOrdinal Row, ComparisonOrdinal Column)>(
            ReferenceEqualityComparer.Instance);
        foreach (var comparison in comparisons)
        {
            FindIndexes(comparison.Left);
            FindIndexes(comparison.Right);
        }
        var dynamicInputs = new Dictionary<ComparisonOrdinal, int>();
        foreach (var (row, column) in indexes.Values)
        {
            Add(row);
            Add(column);
        }
        var inputs = dynamicInputs.Keys.Select(static item => item.Text).ToArray();
        var limits = dynamicInputs.Keys.Select(static item => Dimension(item.Limit) + ".5").ToArray();
        packsPositions = inputs.Length > 1;
        var decoded = inputs.Length == 0 ? "" : BindFinanceOrdinals(scope, BindComparisonVector(scope, inputs, condition),
            limits.Length == 1 ? limits[0] : "{" + string.Join(';', limits) + "}", precise: true);
        foreach (var (key, index) in dynamicInputs)
        { known.Add(key, inputs.Length == 1 ? decoded : scope.Bind("", $"INDEX({decoded},{Dimension(index)})")); }
        return indexes.ToDictionary(static entry => entry.Key, entry => (Read(entry.Value.Row), Read(entry.Value.Column)),
            (IEqualityComparer<ComparisonIndex>)ReferenceEqualityComparer.Instance);

        void FindIndexes(SelectionExpression expression)
        {
            foreach (var token in expression.Tokens)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (token.ComparisonIndex is { } index && ReadPosition(index.Row) is { } row && ReadPosition(index.Column) is { } column)
                { indexes.TryAdd(index, (new(row, int.MaxValue), new(column, short.MaxValue))); }
                // The selector or primary is read before a branch is chosen.
                if (token.ComparisonSelection is { } selection) { FindIndexes(selection.Selector); }
            }
        }

        static string? ReadPosition(SelectionExpression expression)
            => expression.Atom is { } token && (token.ScalarCell || token.NumericLiteral || token.Text.StartsWith('"') || IsError(token.Text))
                ? token.Text : null;

        void Add(ComparisonOrdinal input)
        {
            if (input.Literal is null && !known.ContainsKey(input)) { dynamicInputs.TryAdd(input, dynamicInputs.Count + 1); }
        }

        string Read(ComparisonOrdinal input) => input.Literal ?? known[input];
    }

    private string[] BindPackedComparisonResults(LetScope scope, IReadOnlyList<IndexComparison> comparisons,
        IReadOnlyList<(ScalarArithmeticOperand Left, ScalarArithmeticOperand Right)> inputs)
    {
        if (inputs.Count == 0) { return []; }
        if (inputs.Count == 1)
        {
            var (a, b) = inputs[0];
            return [BindComputedRelation(scope, a, b, comparisons[0].Operator)];
        }
        var left = new string[inputs.Count];
        var right = new string[inputs.Count];
        for (var index = 0; index < inputs.Count; index++)
        {
            var (a, b) = inputs[index];
            left[index] = BindComparable(scope, a, b);
            right[index] = BindComparable(scope, b, a);
        }
        var lhs = BindComparisonVector(scope, left);
        var rhs = BindComparisonVector(scope, right);
        var x = scope.Bind("", $"IFERROR(N({lhs}),0)");
        var y = scope.Bind("", $"IFERROR(N({rhs}),0)");
        var (available, difference) = BindComparisonDifference(scope, x, y);
        var order = scope.Bind("", $"IF({available},SIGN({difference}),({lhs}>{rhs})-({lhs}<{rhs}))");
        var results = new string[inputs.Count];
        for (var index = 0; index < results.Length; index++)
        {
            var (a, b) = inputs[index];
            var op = comparisons[index].Operator;
            var sign = $"INDEX({order},{Dimension(index + 1)})";
            var relation = $"{sign}{op}0";
            if (a.CanBeText && b.CanBeText && CaseSensitive != false && IsEquality(op))
            {
                var equality = $"EXACT({a.Raw},{b.Raw})";
                if (op == "<>") { equality = $"NOT({equality})"; }
                relation = $"IF({IsTextPair(a.Raw, b.Raw)},{equality},{relation})";
            }
            results[index] = GuardErrors(relation, a, b, a.Raw, b.Raw);
        }
        return results;
    }

    private static string BindComparisonVector(LetScope scope, IReadOnlyList<string> values)
        => BindComparisonVector(scope, values, null);

    private static string BindComparisonVector(LetScope scope, IReadOnlyList<string> values, string? condition)
    {
        if (values.Count == 1) { return condition is null ? values[0] : scope.Bind("", $"IF({condition},{values[0]},0)"); }
        // Small CHOOSE columns work in both readers, including error entries.
        var columns = values.Chunk(24).Select(chunk =>
            $"CHOOSE({{{string.Join(';', Enumerable.Range(1, chunk.Length).Select(Dimension))}}},{string.Join(',', chunk)})").ToArray();
        var valuesExpression = columns.Length == 1 ? columns[0] : $"_xlfn.VSTACK({string.Join(',', columns)})";
        return scope.Bind("", condition is null ? valuesExpression : $"IF({condition},{valuesExpression},0)");
    }
}
