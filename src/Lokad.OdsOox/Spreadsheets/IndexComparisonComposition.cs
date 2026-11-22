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
    private readonly record struct IndexBooleanResult(string Expression, string? SkippedHandler);
    private readonly record struct IndexConditionalResults(string Predicate, int Then, int Else);
    private readonly record struct IndexConditionalGuards(string Predicate, string? Then, string? Else);

    private static string? LiteralComparisonOrdinal(string raw, int limit)
        => TryFiniteNumber(raw, out var value) && value >= 0 && value <= limit && value == Math.Truncate(value)
            ? Dimension((int)value) : null;

    private string? ComposeIndexComparisons(out bool usesArray)
    {
        usesArray = false;
        var tree = ReadTerm(0, tokens.Count);
        if (tree is null || ReadScalarResult(0, tokens.Count) != ScalarResult.Logical) { return null; }
        var packed = false;
        var shareWithArms = false;
        var firstBinding = variableBalanceBindings;
        var scope = new LetScope("", nested: false, NextComparisonBinding);
        var expression = RenderFormula(out var exceedsBounds);
        if (exceedsBounds && tree.Text is ("AND(" or "OR(") && tree.Arguments.Any(CanShareConditional))
        {
            // A predicate with no comparison bindings can select its operands
            // before the surrounding call computes the shared comparison vector.
            shareWithArms = true;
            packed = false;
            variableBalanceBindings = firstBinding;
            scope = new LetScope("", nested: false, NextComparisonBinding);
            expression = RenderFormula(out _);
        }
        if (expression is null) { return null; }
        CheckNesting(expression, "Shared INDEX comparisons");
        usesArray = packed;
        return expression;

        string? RenderFormula(out bool exceedsBounds)
        {
            exceedsBounds = false;
            if (RenderRegion(tree, null, [], handlerAfter: false, skippedBefore: null) is not { } body) { return null; }
            exceedsBounds = scope.Count > MaxLetBindings;
            if (exceedsBounds) { return null; }
            var candidate = scope.Count == 0 ? body.Expression : scope.Finish(body.Expression, logical: true, out _);
            exceedsBounds = candidate.Length > MaxFormulaLength;
            return exceedsBounds ? null : candidate;
        }

        IndexBooleanTerm? ReadTerm(int first, int last)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            (first, last) = Unwrap((first, last));
            if (first == last) { return null; }
            var token = tokens[first];
            if (last == first + 1 && token.IndexComparison is { } comparison)
            {
                var readsError = false;
                if (!TrackErrorHandlers(comparison.Left, unconditional: true, trackAlternates: true, ref readsError)
                    || !TrackErrorHandlers(comparison.Right, unconditional: true, trackAlternates: true, ref readsError)) { return null; }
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
            if (token.Text == "IF(" && arguments.Count is < 2 or > 3) { return null; }
            return new(token.Text, arguments, null, arguments.Exists(static arg => arg.ReadsError));

            static SelectionExpression SimpleOperand(ComparisonOperand operand) => new(
                [new(operand.Raw, false, false, !operand.Cell, 0, null) { ScalarCell = operand.Cell }],
                [new('\0', 0, -1, -1, false)], false);
        }

        IndexBooleanResult? RenderRegion(IndexBooleanTerm term, string? condition, Dictionary<ComparisonOrdinal, string> known,
            bool handlerAfter, string? skippedBefore)
        {
            if (term.IsIf)
            {
                // Calc counts handlers in both arms before evaluating the predicate.
                // A handler in an unselected arm never consumes that count.
                var thenReadsError = term.Arguments[1].ReadsError;
                var elseReadsError = term.Arguments.Count == 3 && term.Arguments[2].ReadsError;
                var armsReadError = thenReadsError || elseReadsError;
                if (RenderRegion(term.Arguments[0], condition, known, handlerAfter || armsReadError, skippedBefore) is not { } test)
                { return null; }
                var predicate = scope.Bind("", test.Expression);
                var branches = new string[term.Arguments.Count];
                branches[0] = predicate;
                var skippedByArm = new string?[3];
                skippedByArm[1] = elseReadsError ? "1" : null;
                skippedByArm[2] = thenReadsError ? "1" : null;
                var beforeArm = CombineSkipped(skippedBefore, test.SkippedHandler);
                var thenKnown = new Dictionary<ComparisonOrdinal, string>(known);
                var elseKnown = new Dictionary<ComparisonOrdinal, string>(known);
                IndexComparison[]? pair = null;
                (ScalarArithmeticOperand Left, ScalarArithmeticOperand Right)[]? pairedInputs = null;
                if (branches.Length == 3)
                {
                    packed |= BindConditionalPositions(scope, predicate, condition,
                        (EagerComparisons(term.Arguments[1]), thenKnown), (EagerComparisons(term.Arguments[2]), elseKnown));
                    if (term.Arguments[1].Comparison is { } yes && term.Arguments[2].Comparison is { } no)
                    {
                        pair = [yes, no];
                        pairedInputs = new (ScalarArithmeticOperand, ScalarArithmeticOperand)[2];
                    }
                }
                for (var index = 1; index < branches.Length; index++)
                {
                    var arm = term.Arguments[index];
                    if (arm.Comparison is null && arm.Arguments.Count == 0) { branches[index] = arm.Text; continue; }
                    var active = ActivateArm(predicate, condition, thenArm: index == 1);
                    // Inputs read by the predicate are available in either arm.
                    // Other inputs are available only in their own arm.
                    var armKnown = index == 1 ? thenKnown : elseKnown;
                    if (pair is not null && pairedInputs is not null)
                    {
                        if (BindInputs([pair[index - 1]], active, armKnown) is not { } operands) { return null; }
                        pairedInputs[index - 1] = operands[0];
                        continue;
                    }
                    var skipsSibling = skippedByArm[index] is not null;
                    if (RenderRegion(arm, active, armKnown, handlerAfter || skipsSibling, beforeArm) is not { } branch)
                    { return null; }
                    branches[index] = branch.Expression;
                    skippedByArm[index] ??= branch.SkippedHandler;
                }
                if (pair is not null && pairedInputs is not null)
                {
                    packed = true;
                    var outcomes = BindPackedComparisonResults(scope, pair, pairedInputs);
                    branches[1] = outcomes[0];
                    branches[2] = outcomes[1];
                    skippedByArm[1] ??= SkippedComparisonHandler(pairedInputs[0]);
                    skippedByArm[2] ??= SkippedComparisonHandler(pairedInputs[1]);
                }
                var skipped = SkippedBySelection(predicate, skippedByArm[1], skippedByArm[2], armsReadError);
                return new(NativeCall("IF", branches), CombineSkipped(test.SkippedHandler, skipped));
            }

            var comparisons = EagerComparisons(term);
            var staged = shareWithArms && ReferenceEquals(term, tree) && comparisons.Count > 0;
            var prepared = staged ? PrepareOrdinals(term, comparisons, known) : null;
            if (BindInputs(comparisons, condition, known) is not { } inputs) { return null; }
            Dictionary<IndexBooleanTerm, IndexConditionalResults>? shared = null;
            if (staged)
            {
                shared = new(ReferenceEqualityComparer.Instance);
                List<(ScalarArithmeticOperand Left, ScalarArithmeticOperand Right)> combined = [.. inputs];
                foreach (var child in term.Arguments)
                {
                    if (!CanShareConditional(child)) { continue; }
                    var guards = prepared is null ? (IndexConditionalGuards?)null : prepared[child];
                    if (ShareConditionalInputs(child, known, comparisons, combined, guards) is not { } conditional) { return null; }
                    shared.Add(child, conditional);
                }
                inputs = combined.ToArray();
                packed = true;
            }
            var results = BindPackedComparisonResults(scope, comparisons, inputs);
            var nextResult = 0;
            return Render(term, handlerAfter, skippedBefore);

            IndexBooleanResult? Render(IndexBooleanTerm current, bool handlerFollows, string? skippedEarlier)
            {
                if (current.Comparison is not null) { return ResultAt(nextResult++); }
                if (shared is not null && shared.TryGetValue(current, out var conditional))
                {
                    var (predicate, then, otherwise) = conditional;
                    var yes = current.Arguments[1];
                    var no = current.Arguments[2];
                    var thenResult = then < 0 ? new IndexBooleanResult(yes.Text, null) : ResultAt(then);
                    var elseResult = otherwise < 0 ? new IndexBooleanResult(no.Text, null) : ResultAt(otherwise);
                    var skippedByArm = SkippedBySelection(predicate,
                        no.ReadsError ? "1" : thenResult.SkippedHandler, yes.ReadsError ? "1" : elseResult.SkippedHandler,
                        yes.ReadsError || no.ReadsError);
                    return new($"IF({predicate},{thenResult.Expression},{elseResult.Expression})", skippedByArm);
                }
                if (current.IsIf) { return RenderRegion(current, condition, known, handlerFollows, skippedEarlier); }
                if (current.Arguments.Count == 0) { return new(current.Text, null); }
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
                string? skipped = null;
                string?[]? pending = null;
                for (var i = 0; i < arguments.Length; i++)
                {
                    if (Render(current.Arguments[i], i < split, CombineSkipped(skippedEarlier, skipped)) is not { } child)
                    { return null; }
                    arguments[i] = child.Expression;
                    skipped = CombineSkipped(skipped, child.SkippedHandler);
                    if (i >= split && CombineSkipped(skippedEarlier, skipped) is { } flag)
                    {
                        pending ??= new string?[arguments.Length];
                        pending[i] = flag;
                    }
                }
                if (current.Text == "NOT(" || arguments.Length == 1)
                { return new(current.Text + string.Join(',', arguments) + ")", skipped); }
                for (var i = 0; i < arguments.Length; i++) { arguments[i] = scope.Bind("", arguments[i]); }
                var error = scope.Bind("", FirstExpressionError(ErrorOrder(arguments, split, pending)));
                return new($"IF(ISERROR({error}),{error},{current.Text}{string.Join(',', arguments)}))", skipped);
            }

            IndexBooleanResult ResultAt(int index) => new(results[index], SkippedComparisonHandler(inputs[index]));
        }

        Dictionary<IndexBooleanTerm, IndexConditionalGuards>? PrepareOrdinals(IndexBooleanTerm term,
            IReadOnlyList<IndexComparison> comparisons, Dictionary<ComparisonOrdinal, string> known)
        {
            var eager = UnboundOrdinals(ReadComparisonIndexes(comparisons).Values, known);
            var eagerSet = eager.ToHashSet();
            Dictionary<IndexBooleanTerm, (ComparisonOrdinal[] Then, ComparisonOrdinal[] Else)> inputs = new(ReferenceEqualityComparer.Instance);
            foreach (var child in term.Arguments)
            {
                if (CanShareConditional(child))
                { inputs.Add(child, (ArmOrdinals(child.Arguments[1]), ArmOrdinals(child.Arguments[2]))); }
            }
            if (!inputs.Values.Any(static item => item.Then.Length != 0 || item.Else.Length != 0)) { return null; }

            Dictionary<IndexBooleanTerm, IndexConditionalGuards> regions = new(ReferenceEqualityComparer.Instance);
            Dictionary<ComparisonOrdinal, List<string>> guards = [];
            foreach (var (child, (then, otherwise)) in inputs)
            {
                var predicate = scope.Bind("", child.Arguments[0].Text);
                var thenGuard = child.Arguments[1].Comparison is null ? null : ActivateArm(predicate, null, thenArm: true);
                var elseGuard = child.Arguments[2].Comparison is null ? null : ActivateArm(predicate, null, thenArm: false);
                if (thenGuard is not null) { Add(then, thenGuard); }
                if (elseGuard is not null) { Add(otherwise, elseGuard); }
                regions.Add(child, new(predicate, thenGuard, elseGuard));
            }
            // Eager positions are always read. A position used only in IF arms
            // is read when at least one of its consuming arms is active.
            var combined = eager.Concat(guards.Keys).ToArray();
            var raw = combined.Select(SelectRawOrdinal).ToArray();
            var positions = DecodeComparisonPositions(scope, BindComparisonVector(scope, raw), combined.Select(static input => input.Limit).ToArray());
            for (var index = 0; index < combined.Length; index++)
            { known.Add(combined[index], BindDecodedPosition(scope, positions, index, combined.Length)); }
            return regions;

            ComparisonOrdinal[] ArmOrdinals(IndexBooleanTerm arm) => arm.Comparison is { } comp
                ? UnboundOrdinals(ReadComparisonIndexes([comp]).Values, known).Where(input => !eagerSet.Contains(input)).ToArray()
                : [];

            string SelectRawOrdinal(ComparisonOrdinal ordinal)
            {
                if (!guards.TryGetValue(ordinal, out var active)) { return ordinal.Text; }
                var guard = active.Count == 1 ? active[0] : $"OR({string.Join(',', active)})";
                return $"IF({guard},{ordinal.Text},0)";
            }

            void Add(ComparisonOrdinal[] ordinals, string active)
            {
                foreach (var ordinal in ordinals)
                {
                    if (!guards.TryGetValue(ordinal, out var list)) { guards.Add(ordinal, list = []); }
                    list.Add(active);
                }
            }
        }

        static bool CanShareConditional(IndexBooleanTerm term)
            => term.IsIf && term.Arguments.Count == 3
                && term.Arguments[0] is { Comparison: null, Arguments.Count: 0, ReadsError: false }
                && term.Arguments[1].Arguments.Count == 0 && term.Arguments[2].Arguments.Count == 0
                && (term.Arguments[1].Comparison is not null || term.Arguments[2].Comparison is not null);

        IndexConditionalResults? ShareConditionalInputs(IndexBooleanTerm term, Dictionary<ComparisonOrdinal, string> known,
            List<IndexComparison> comparisons, List<(ScalarArithmeticOperand Left, ScalarArithmeticOperand Right)> inputs,
            IndexConditionalGuards? prepared)
        {
            var predicate = prepared?.Predicate ?? scope.Bind("", term.Arguments[0].Text);
            var yes = term.Arguments[1].Comparison;
            var no = term.Arguments[2].Comparison;
            var thenKnown = new Dictionary<ComparisonOrdinal, string>(known);
            var elseKnown = new Dictionary<ComparisonOrdinal, string>(known);
            if (prepared is null && yes is not null && no is not null)
            { BindConditionalPositions(scope, predicate, null, ([yes], thenKnown), ([no], elseKnown)); }
            if (!Append(yes, thenKnown, thenArm: true, out var then) || !Append(no, elseKnown, thenArm: false, out var otherwise))
            { return null; }
            return new(predicate, then, otherwise);

            bool Append(IndexComparison? comparison, Dictionary<ComparisonOrdinal, string> armKnown, bool thenArm, out int index)
            {
                index = -1;
                if (comparison is null) { return true; }
                var active = (thenArm ? prepared?.Then : prepared?.Else) ?? ActivateArm(predicate, null, thenArm);
                if (BindInputs([comparison], active, armKnown) is not { } operands) { return false; }
                index = comparisons.Count;
                comparisons.Add(comparison);
                inputs.Add(operands[0]);
                return true;
            }
        }

        string ActivateArm(string predicate, string? condition, bool thenArm)
        {
            var active = thenArm ? predicate : $"NOT({predicate})";
            if (condition is not null) { active = $"IF({condition},{active},0)"; }
            return scope.Bind("", $"IFERROR({active},0)");
        }

        static string? SkippedBySelection(string predicate, string? then, string? otherwise, bool hasHandlers)
            => then == otherwise && then is null or "1" ? then
                : $"IFERROR(IF({predicate},{then ?? "0"},{otherwise ?? "0"}),{(hasHandlers ? "1" : "0")})";

        (ScalarArithmeticOperand Left, ScalarArithmeticOperand Right)[]? BindInputs(IReadOnlyList<IndexComparison> comparisons,
            string? condition, Dictionary<ComparisonOrdinal, string> known)
        {
            var positions = BindPackedComparisonPositions(scope, comparisons, condition, known, out var packsPositions);
            if (condition is not null && comparisons.Any(comparison => !IsGuardedComparison(comparison, positions))) { return null; }
            packed |= packsPositions || comparisons.Count > 1;
            var binder = new ScalarArithmeticBindings(this, scope)
            { PackedPositions = positions, EvaluationGuard = condition, TrackFallbackHandlers = true };
            return comparisons.Select(comparison =>
                (Left: binder.Bind(comparison.Left.Tokens, comparison.Left.Steps),
                 Right: binder.Bind(comparison.Right.Tokens, comparison.Right.Steps))).ToArray();
        }

        List<IndexComparison> EagerComparisons(IndexBooleanTerm term)
        {
            List<IndexComparison> comparisons = [];
            Collect(term);
            return comparisons;

            void Collect(IndexBooleanTerm current)
            {
                if (current.Comparison is { } comparison) { comparisons.Add(comparison); }
                else if (!current.IsIf)
                {
                    foreach (var child in current.Arguments) { Collect(child); }
                }
            }
        }

        string[] ErrorOrder(string[] arguments, int split, string?[]? pending)
        {
            if (pending is null)
            { return [.. arguments.AsSpan(split), .. arguments.Take(split).Reverse()]; }
            List<string> order = [];
            for (var index = split; index < arguments.Length; index++)
            {
                if (pending[index] == "1") { continue; }
                order.Add(pending[index] is { } guard ? scope.Bind("", $"IF({guard},0,{arguments[index]})") : arguments[index]);
            }
            // A skipped handler leaves Calc reading the isolated errors from
            // the argument stack even after the last reachable handler.
            order.AddRange(arguments.Reverse());
            return order.ToArray();
        }

        bool TrackErrorHandlers(SelectionExpression expression, bool unconditional, bool trackAlternates, ref bool readsError)
        {
            // Direct fallback operands report which of their handlers run.
            var trackFallback = trackAlternates && expression.Atom is not null;
            foreach (var token in expression.Tokens)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (token.ComparisonIndex is { } index && (!TrackErrorHandlers(index.Row, unconditional, trackAlternates: false, ref readsError)
                    || !TrackErrorHandlers(index.Column, unconditional, trackAlternates: false, ref readsError))) { return false; }
                if (token.ComparisonSelection is not { } selection) { continue; }
                var handlesError = selection.ErrorTest is not null;
                if (handlesError)
                {
                    if (!unconditional && !trackFallback) { return false; }
                    readsError = true;
                }
                var tracksBranch = trackFallback && handlesError;
                if (!TrackErrorHandlers(selection.Selector, unconditional, tracksBranch, ref readsError)) { return false; }
                foreach (var branch in selection.Choices)
                {
                    if (!TrackErrorHandlers(branch, unconditional: false, tracksBranch, ref readsError)) { return false; }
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

    private static string? SkippedComparisonHandler((ScalarArithmeticOperand Left, ScalarArithmeticOperand Right) inputs)
        => CombineSkipped(inputs.Left.SkippedHandler, inputs.Right.SkippedHandler);

    private static string? CombineSkipped(string? first, string? second)
    {
        if (first is null || first == second) { return second; }
        if (second is null) { return first; }
        return first == "1" || second == "1" ? "1" : $"OR({first},{second})";
    }

    private static bool IsGuardedComparison(IndexComparison comparison,
        IReadOnlyDictionary<ComparisonIndex, (string Row, string Column)> positions)
        => IsGuardedOperand(comparison.Left, positions) && IsGuardedOperand(comparison.Right, positions);

    // Guard the input and value reads for simple INDEX operands, leaving
    // the numeric calculations between them free of repeated IF wrappers.
    // Other operand expressions have their own evaluation rules.
    private static bool IsGuardedOperand(SelectionExpression expression,
        IReadOnlyDictionary<ComparisonIndex, (string Row, string Column)> positions)
    {
        if (expression.Atom is not { } token) { return false; }
        if (token.ComparisonIndex is { } index) { return positions.ContainsKey(index); }
        if (token.ComparisonSelection is { ErrorTest: not null } fallback)
        { return IsGuardedOperand(fallback.Selector, positions) && IsGuardedOperand(fallback.Choices[0], positions); }
        return token.ScalarCell || token.NumericLiteral || token.Text.StartsWith('"') || IsError(token.Text) || IsArithmeticLiteralCall(token.Text);
    }

    private Dictionary<ComparisonIndex, (string Row, string Column)> BindPackedComparisonPositions(LetScope scope,
        IReadOnlyList<IndexComparison> comparisons, string? condition, Dictionary<ComparisonOrdinal, string> known,
        out bool packsPositions)
    {
        var indexes = ReadComparisonIndexes(comparisons, collectAlternates: true, out var alternates);
        var dynamicInputs = UnboundOrdinals(indexes.Values, known);
        var inputs = dynamicInputs.Select(static item => item.Text).ToArray();
        packsPositions = inputs.Length > 1;
        if (inputs.Length > 0)
        {
            var decoded = DecodeComparisonPositions(scope, BindComparisonVector(scope, inputs, condition),
                dynamicInputs.Select(static key => key.Limit).ToArray());
            for (var index = 0; index < dynamicInputs.Length; index++)
            { known.Add(dynamicInputs[index], BindDecodedPosition(scope, decoded, index, inputs.Length)); }
        }
        // An alternate may reuse a decoded position without moving an
        // otherwise conditional worksheet read outside its fallback guard.
        if (alternates is not null)
        {
            foreach (var (index, (row, column)) in alternates)
            {
                if (Available(row) && Available(column)) { indexes.TryAdd(index, (row, column)); }
            }
        }
        return indexes.ToDictionary(static entry => entry.Key, entry => (Read(entry.Value.Row), Read(entry.Value.Column)),
            (IEqualityComparer<ComparisonIndex>)ReferenceEqualityComparer.Instance);

        bool Available(ComparisonOrdinal input) => input.Literal is not null || known.ContainsKey(input);
        string Read(ComparisonOrdinal input) => input.Literal ?? known[input];
    }

    private bool BindConditionalPositions(LetScope scope, string predicate, string? condition,
        (IReadOnlyList<IndexComparison> Comparisons, Dictionary<ComparisonOrdinal, string> Known) thenArm,
        (IReadOnlyList<IndexComparison> Comparisons, Dictionary<ComparisonOrdinal, string> Known) elseArm)
    {
        if (thenArm.Comparisons.Count == 0 || elseArm.Comparisons.Count == 0) { return false; }
        var thenInputs = UnboundOrdinals(ReadComparisonIndexes(thenArm.Comparisons).Values, thenArm.Known);
        var elseInputs = UnboundOrdinals(ReadComparisonIndexes(elseArm.Comparisons).Values, elseArm.Known);
        if (thenInputs.Length == 0 || elseInputs.Length == 0) { return false; }

        // Both arms use the same decoder after IF selects one vector of raw
        // inputs. A failed predicate and an inactive outer arm read neither vector.
        List<(ComparisonOrdinal? Then, ComparisonOrdinal? Else, int Limit)> slots = [];
        Pair(int.MaxValue);
        Pair(short.MaxValue);
        var thenVector = ComparisonVector(slots.Select(static slot => slot.Then?.Text ?? "0").ToArray());
        var elseVector = ComparisonVector(slots.Select(static slot => slot.Else?.Text ?? "0").ToArray());
        var selected = $"IF({predicate},{thenVector},{elseVector})";
        var raw = scope.Bind("", condition is null ? selected : $"IF({condition},{selected},0)");
        var decoded = DecodeComparisonPositions(scope, raw, slots.Select(static slot => slot.Limit).ToArray());
        for (var index = 0; index < slots.Count; index++)
        {
            var (then, otherwise, _) = slots[index];
            var position = BindDecodedPosition(scope, decoded, index, slots.Count);
            if (then is { } yes) { thenArm.Known.Add(yes, position); }
            if (otherwise is { } no) { elseArm.Known.Add(no, position); }
        }
        return slots.Count > 1;

        void Pair(int limit)
        {
            var then = thenInputs.Where(input => input.Limit == limit).ToArray();
            var otherwise = elseInputs.Where(input => input.Limit == limit).ToArray();
            for (var index = 0; index < Math.Max(then.Length, otherwise.Length); index++)
            { slots.Add((index < then.Length ? then[index] : null, index < otherwise.Length ? otherwise[index] : null, limit)); }
        }
    }

    private Dictionary<ComparisonIndex, (ComparisonOrdinal Row, ComparisonOrdinal Column)> ReadComparisonIndexes(
        IReadOnlyList<IndexComparison> comparisons)
        => ReadComparisonIndexes(comparisons, collectAlternates: false, out _);

    private Dictionary<ComparisonIndex, (ComparisonOrdinal Row, ComparisonOrdinal Column)> ReadComparisonIndexes(
        IReadOnlyList<IndexComparison> comparisons, bool collectAlternates,
        out Dictionary<ComparisonIndex, (ComparisonOrdinal Row, ComparisonOrdinal Column)>? alternates)
    {
        var indexes = new Dictionary<ComparisonIndex, (ComparisonOrdinal Row, ComparisonOrdinal Column)>(
            ReferenceEqualityComparer.Instance);
        Dictionary<ComparisonIndex, (ComparisonOrdinal Row, ComparisonOrdinal Column)>? alternateIndexes = null;
        foreach (var comparison in comparisons)
        {
            FindIndexes(comparison.Left, inAlternate: false);
            FindIndexes(comparison.Right, inAlternate: false);
        }
        alternates = alternateIndexes;
        return indexes;

        void FindIndexes(SelectionExpression expression, bool inAlternate)
        {
            foreach (var token in expression.Tokens)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (token.ComparisonIndex is { } index && ReadPosition(index.Row) is { } row && ReadPosition(index.Column) is { } column)
                {
                    var positions = (new ComparisonOrdinal(row, int.MaxValue), new ComparisonOrdinal(column, short.MaxValue));
                    if (inAlternate) { (alternateIndexes ??= new(ReferenceEqualityComparer.Instance)).TryAdd(index, positions); }
                    else { indexes.TryAdd(index, positions); }
                }
                // The selector or primary is read before a branch is chosen.
                if (token.ComparisonSelection is not { } selection) { continue; }
                FindIndexes(selection.Selector, inAlternate);
                if (collectAlternates && selection.ErrorTest is not null
                    && (inAlternate || selection.Choices[0].Atom?.ComparisonSelection?.ErrorTest is not null))
                { FindIndexes(selection.Choices[0], inAlternate: true); }
            }
        }

        static string? ReadPosition(SelectionExpression expression)
            => expression.Atom is { } token && (token.ScalarCell || token.NumericLiteral || token.Text.StartsWith('"') || IsError(token.Text))
                ? token.Text : null;
    }

    private static ComparisonOrdinal[] UnboundOrdinals(IEnumerable<(ComparisonOrdinal Row, ComparisonOrdinal Column)> indexes,
        IReadOnlyDictionary<ComparisonOrdinal, string> known)
        => indexes.SelectMany(static item => new[] { item.Row, item.Column })
            .Where(input => input.Literal is null && !known.ContainsKey(input)).Distinct().ToArray();

    private static string DecodeComparisonPositions(LetScope scope, string inputs, IReadOnlyList<int> limits)
    {
        var bound = limits.Count == 1 ? Dimension(limits[0]) + ".5"
            : "{" + string.Join(';', limits.Select(static limit => Dimension(limit) + ".5")) + "}";
        return BindFinanceOrdinals(scope, inputs, bound, precise: true);
    }

    private static string BindDecodedPosition(LetScope scope, string decoded, int index, int count)
        => count == 1 ? decoded : scope.Bind("", $"INDEX({decoded},{Dimension(index + 1)})");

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
        if (values.Count == 1 && condition is null) { return values[0]; }
        var vector = ComparisonVector(values);
        return scope.Bind("", condition is null ? vector : $"IF({condition},{vector},0)");
    }

    private static string ComparisonVector(IReadOnlyList<string> values)
    {
        if (values.Count == 1) { return values[0]; }
        // Small CHOOSE columns work in both readers, including error entries.
        var columns = values.Chunk(24).Select(chunk =>
            $"CHOOSE({{{string.Join(';', Enumerable.Range(1, chunk.Length).Select(Dimension))}}},{string.Join(',', chunk)})").ToArray();
        return columns.Length == 1 ? columns[0] : $"_xlfn.VSTACK({string.Join(',', columns)})";
    }
}
