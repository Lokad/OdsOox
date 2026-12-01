namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private CancellationToken FormulaCancellationToken => context.CancellationToken;

    private bool IsScalarArithmetic((int Start, int End) argument)
        => IsScalarArithmetic(argument, allowSelection: false, allowComparison: false);

    private bool IsScalarArithmetic((int Start, int End) argument, bool allowSelection, bool allowComparison, bool allowNamedNumbers = false)
    {
        var (start, end) = argument;
        if (start == end) { return false; }
        for (var index = start; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.Before || token.After) { return false; }
            if (allowSelection && token.ComparisonSelectionEnd is > 0 and var selectionEnd)
            {
                if (selectionEnd > end) { return false; }
                index = selectionEnd - 1;
                continue;
            }
            if (allowComparison && token.ScalarComparison) { continue; }
            if (allowNamedNumbers && IsNamedComparisonNumber(token)) { continue; }
            if (token.ScalarCell || token.NumericLiteral || token.ScalarPower || token.Text.StartsWith('"') || IsError(token.Text)
                || token.Text is "(" or ")" or "+" or "-" or "*" or "/" or "%" or "&") { continue; }
            if (!IsArithmeticLiteralCall(token.Text) || index + 1 >= end || tokens[index + 1].Text != ")") { return false; }
            index++;
        }
        return true;
    }

    private bool TryReduceComputedComparison(int start, (int Start, int End) left, (int Start, int End) right, string op, bool wholeFormula)
    {
        var namedOrdinal = ReferenceOrdinalContext();
        if (!IsScalarArithmetic(left, allowSelection: true, allowComparison: false, allowNamedNumbers: namedOrdinal)
            || !IsScalarArithmetic(right, allowSelection: true, allowComparison: false, allowNamedNumbers: namedOrdinal)) { return false; }
        var lhs = ReadArithmeticSteps(left.Start, left.End, pointwise: false, includeSelections: true, out _);
        var rhs = ReadArithmeticSteps(right.Start, right.End, pointwise: false, includeSelections: true, out _);
        var namedNumber = namedOrdinal && (ReadsNamedNumber(lhs) || ReadsNamedNumber(rhs));
        if (!namedNumber && !Computed(lhs) && !Computed(rhs)) { return false; }
        string? calcSelector = null;
        if (namedNumber)
        {
            if (lhs.Any(static step => step.Operator == '&') || rhs.Any(static step => step.Operator == '&')
                || CalcSelectorArgument(left) is not { } nativeLeft || CalcSelectorArgument(right) is not { } nativeRight)
            { return false; }
            calcSelector = $"({nativeLeft}){op}({nativeRight})";
        }

        var prefix = ScalarComparisonBindingPrefix + Dimension(scalarComparisonBindings++) + ".";
        var nextBinding = scalarComparisonBindings;
        var (result, program, _, usesIndex) = Compile(packSelectors: false, compactNames: false);
        var lengthLimit = MaxFormulaLength - 2 * start;
        var compactNames = usesIndex && result.Length > lengthLimit;
        if (compactNames)
        {
            scalarComparisonBindings = nextBinding;
            (result, program, _, _) = Compile(packSelectors: false, compactNames: true);
        }
        // A single-cell array can pack direct tests at the worksheet formula boundary.
        if (wholeFormula && result.Length > lengthLimit && (HasSelector(lhs) || HasSelector(rhs)))
        {
            scalarComparisonBindings = nextBinding;
            var packed = Compile(packSelectors: true, compactNames);
            if (packed.UsesArray && packed.Expression.Length <= lengthLimit)
            {
                (result, program) = (packed.Expression, packed.Program);
                arrayFormula = true;
            }
        }
        CheckNesting(result, "Computed comparison");
        if (deferredScalarComparisons != 0)
        {
            for (var index = start; index < tokens.Count; index++)
            { if (tokens[index].DeferredComparison is not null) { deferredScalarComparisons--; } }
        }
        var indexComparison = usesIndex && InBooleanComposition()
            ? new IndexComparison(CaptureSelectionExpression(lhs), CaptureSelectionExpression(rhs), op, result.Length) : null;
        ReplaceTail(start, result, numeric: false, indexComparison);
        tokens[^1] = tokens[^1] with { ScalarComparison = true, GeneratedLet = tokens[^1].Text.Length == 0 ? null : program, CalcSelector = calcSelector };
        return true;

        bool Computed(IReadOnlyList<ArithmeticStep> steps) => steps.Count > 1
            || tokens[steps[0].Token] is { ScalarPower: true } or { ComparisonSelection.CanSelectReference: true } or { ComparisonIndex: not null };

        bool ReadsNamedNumber(IReadOnlyList<ArithmeticStep> steps)
            => steps.Any(step => step.Operator == '\0' && IsNamedComparisonNumber(tokens[step.Token]));

        bool HasSelector(IReadOnlyList<ArithmeticStep> steps) => steps.Any(step => step.Operator == '\0'
            && tokens[step.Token].ComparisonSelection is { IsIf: true, Selector.Atom: { ScalarCell: true } });

        (string Expression, LetProgram? Program, bool UsesArray, bool UsesIndex) Compile(bool packSelectors, bool compactNames)
        {
            var scope = compactNames ? new LetScope(prefix, true, NextVariableBalanceBinding) : CreateScalarArithmeticScope(prefix);
            var arithmetic = new ScalarArithmeticBindings(this, scope, packSelectors, preciseNumericText: false)
            { AllowNamedNumbers = namedNumber };
            var a = arithmetic.Bind(tokens, lhs);
            var b = arithmetic.Bind(tokens, rhs);
            var relation = BindComputedRelation(scope, a, b, op);
            var expression = scope.Finish(relation, logical: true, out var compiled);
            return (expression, compiled, arithmetic.UsesArray, arithmetic.UsesIndex);
        }
    }

    private static bool IsNamedComparisonNumber(Token token) => token is
        { Numeric: true, Area: null, ReturnsText: false, ReturnsLogical: false, MayReturnArray: false, MayReturnReference: false,
          GeneratedLet.LogicalResult: false, CalcSelector: not null };

    private string BindComputedRelation(LetScope scope, ScalarArithmeticOperand a, ScalarArithmeticOperand b, string op)
    {
        var av = BindComparable(scope, a, b);
        var bv = BindComparable(scope, b, a);
        var relation = $"{av}{op}{bv}";
        if (a.CanBeNumber && b.CanBeNumber && a.Raw != "0" && b.Raw != "0")
        {
            var (available, difference) = BindComparisonDifference(scope, NumberOrZero(a), NumberOrZero(b));
            relation = $"IF({available},{difference}{op}0,{relation})";
        }
        if (a.CanBeText && b.CanBeText && CaseSensitive != false)
        {
            if (IsEquality(op))
            {
                var exact = $"EXACT({a.Raw},{b.Raw})";
                if (op == "<>") { exact = $"NOT({exact})"; }
                relation = a.Type == ScalarOperandType.Text && b.Type == ScalarOperandType.Text ? exact
                    : $"IF({IsTextPair(a.Raw, b.Raw)},{exact},{relation})";
            }
            else { unqualifiedCaseComparison |= CaseSensitive == true; }
        }
        return GuardErrors(relation, a, b, a.Raw, b.Raw);

        string NumberOrZero(ScalarArithmeticOperand operand) => scope.Bind("", $"IFERROR(N({operand.Raw}),0)");
    }

    private static string BindComparable(LetScope scope, ScalarArithmeticOperand operand, ScalarArithmeticOperand other)
    {
        if (operand.Blank is not { } blank) { return operand.Raw; }
        var blankValue = other.Type switch
        {
            ScalarOperandType.Text => "\"\"",
            ScalarOperandType.Cell or ScalarOperandType.Selection => $"IF(ISTEXT({other.Raw}),\"\",0)",
            _ => "0"
        };
        return scope.Bind("", $"IF({blank},{blankValue},{NormalizeLogical(operand.Raw)})");
    }

    private LetScope CreateScalarArithmeticScope(string prefix)
    {
        var binding = 0;
        var minimumLength = 0;
        return new(prefix, nested: true, NextBinding);

        string NextBinding()
        {
            var name = prefix + "v" + Dimension(++binding);
            minimumLength += name.Length + 3;
            if (minimumLength >= MaxFormulaLength) { Limit("Computed comparison exceeds the XLSX 8192-character bound."); }
            return name;
        }
    }

    private sealed class ScalarArithmeticBindings(OpenFormula formula, LetScope scope, bool packSelectors, bool preciseNumericText)
    {
        // Short CHOOSE lists also work in Calc when the source uses a long IF chain.
        private const int ChoiceGroupSize = 16;
        private readonly Dictionary<string, string> references = new(StringComparer.Ordinal);
        private readonly Dictionary<ScalarArithmeticOperand, string> numbers = [];

        public ScalarArithmeticBindings(OpenFormula formula, LetScope scope) : this(formula, scope, false, false) { }
        public IReadOnlyDictionary<ComparisonIndex, (string Row, string Column)>? PackedPositions { get; init; }
        public string? EvaluationGuard { get; init; }
        public bool AllowNamedNumbers { get; init; }
        public bool TrackFallbackHandlers { get; init; }
        public bool CompactFallbacks { get; init; }
        public bool UsesArray { get; private set; }
        public bool UsesIndex { get; private set; }

        public ScalarArithmeticOperand Bind(IReadOnlyList<Token> tokens, IReadOnlyList<ArithmeticStep> steps)
        {
            var values = new ScalarArithmeticOperand[steps.Count];
            for (var index = 0; index < steps.Count; index++)
            {
                formula.FormulaCancellationToken.ThrowIfCancellationRequested();
                var step = steps[index];
                if (step.Operator == '\0')
                {
                    values[index] = Leaf(tokens[step.Token]);
                    continue;
                }
                var next = values[step.Right];
                if (step.Operator == 'p') { values[index] = next; continue; }
                if (step.Left < 0)
                {
                    var value = Number(next);
                    var unary = step.Operator == 'n' ? $"-({value})" : $"({value})%";
                    values[index] = new(scope.Bind("", unary), ScalarOperandType.Number, null, true);
                    continue;
                }
                var prior = values[step.Left];
                var text = step.Operator == '&';
                var x = text ? Concatenated(prior) : Number(prior);
                var y = text ? Concatenated(next) : Number(next);
                var expression = $"({x}){step.Operator}({y})";
                if (step.Operator is '+' or '-' && y == "0") { expression = x; }
                else if (step.Operator is '+' or '-' && x == "0")
                { expression = step.Operator == '+' ? y : $"-({y})"; }
                else if (step.Operator is '+' or '-')
                { expression = BindCalcScalarDifference(scope, x, y, subtract: step.Operator == '-'); }
                expression = GuardErrors(expression, prior, next, x, y);
                values[index] = new(scope.Bind("", expression), text ? ScalarOperandType.Text : ScalarOperandType.Number, null, true);
            }
            return values[^1];
        }

        private ScalarArithmeticOperand Leaf(Token token)
        {
            var text = token.Text;
            if (token.ComparisonSelection is { } selection) { return BindSelection(selection); }
            if (token.ComparisonIndex is { } index) { return BindIndex(index); }
            if (token.ScalarComparison)
            {
                if (text.Length == 0) { formula.Limit("A formula exceeds the XLSX 8192-character bound."); }
                var program = token.GeneratedLet;
                if (token.DeferredComparison is { } deferred)
                { text = formula.RenderScalarComparison(deferred.Operands, deferred.Operator, text, out program); }
                return new(scope.Bind("", Flatten(program, text)), ScalarOperandType.Number, null, true);
            }
            if (token.ScalarCell)
            {
                if (!references.TryGetValue(text, out var raw)) { references.Add(text, raw = scope.Bind("", ReadReference(text))); }
                if (EvaluationGuard is not null) { return BindSelectionStatus(raw, ReadReference($"IF(ISBLANK({text}),2,1)")); }
                return new(raw, ScalarOperandType.Cell, text, false);
            }
            if (AllowNamedNumbers && IsNamedComparisonNumber(token))
            {
                // A one-cell array must become a scalar before it can select a reference.
                return new(scope.Bind("", $"SUM({Flatten(token.GeneratedLet, text)})"), ScalarOperandType.Number, null, true);
            }
            if (token is { ScalarPower: true, GeneratedLet: { } power })
            {
                return new(scope.Bind("", Flatten(power, text)), ScalarOperandType.Number, null, true);
            }
            if (text.StartsWith('"')) { return new(text, ScalarOperandType.Text, null, false); }
            if (IsError(text) || text == "NA(") { return new(text == "NA(" ? "#N/A" : text, ScalarOperandType.Error, null, true); }
            return new(text switch { "TRUE(" => "1", "FALSE(" => "0", _ => text }, ScalarOperandType.Number, null, false);
        }

        private string ReadReference(string expression) => EvaluationGuard is { } guard ? $"IF({guard},{expression},0)" : expression;

        private string Flatten(LetProgram? program, string expression)
        {
            if (program is null) { return expression; }
            foreach (var declaration in program.Declarations) { scope.BindName(declaration.Name, declaration.Value); }
            return program.Result;
        }

        private ScalarArithmeticOperand BindIndex(ComparisonIndex index)
        {
            UsesIndex = true;
            var packed = (Row: "", Column: "");
            var shared = PackedPositions?.TryGetValue(index, out packed) == true;
            if (!shared && index.Projection is { } projected)
            {
                var projectedValue = Flatten(projected.Program, projected.Reference);
                return SelectedIndex(projectedValue, projected.Reference, projected.Failure);
            }

            var range = index.Range;
            var (rowInput, columnInput) = shared
                ? (new ScalarArithmeticOperand(packed.Row, ScalarOperandType.Number, null, false),
                    new ScalarArithmeticOperand(packed.Column, ScalarOperandType.Number, null, false))
                : BindInputs();
            // The decoder only reads the guarded inputs. The selected range
            // below remains guarded so an inactive branch does not read it.
            var (row, column) = shared ? packed : scope.WithoutGuard(BindPositions);
            var selector = shared
                ? scope.Bind("", $"IF(ISERROR({column}),{column},{row})")
                : scope.Bind("", GuardErrors($"0*{column}+{row}", rowInput, columnInput, row, column));
            var height = scope.Bind("", $"ROWS({range})");
            var width = scope.Bind("", $"COLUMNS({range})");
            if (index.TwoArguments)
            {
                column = scope.Bind("", $"IF({height}=1,{row},0)");
                row = scope.Bind("", $"IF({height}=1,0,{row})");
            }
            var failure = scope.Bind("", $"IFERROR(({row}>{height})+({column}>{width})+(MIN({row},{column})<0)+ISERROR({selector}),1)");
            var (selectRow, selectColumn, misses) = BindWorksheetIntersection(scope, "", range, height, width, row, column, index.Qualified, named: false);
            var reference = BindWorksheetIndexReference(scope, range, height, row, column, selector, failure, selectRow, selectColumn,
                shared ? scope.Bind("", misses) : misses, bindCoordinates: true);
            return SelectedIndex(scope.Bind("", ReadReference(reference)), reference, failure);

            ScalarArithmeticOperand SelectedIndex(string value, string reference, string failure)
                => BindSelectionStatus(value, ReadReference($"IF({failure},0,IF(ISBLANK({reference}),2,1))"));

            (ScalarArithmeticOperand Row, ScalarArithmeticOperand Column) BindInputs()
            {
                if (HasIndexArithmetic(index.Row) && HasIndexArithmetic(index.Column))
                {
                    formula.requiresSingleCellArray = true;
                    var (a, b) = formula.BindIndexExpressions(scope, (index.Row.Tokens, index.Row.Steps, ""),
                        (index.Column.Tokens, index.Column.Steps, ""), preciseOrdinals: true);
                    return (new(a, ScalarOperandType.Number, null, true), new(b, ScalarOperandType.Number, null, true));
                }
                var selectors = new ScalarArithmeticBindings(formula, scope, packSelectors: false, preciseNumericText: true);
                return (selectors.Bind(index.Row.Tokens, index.Row.Steps), selectors.Bind(index.Column.Tokens, index.Column.Steps));
            }

            (string Row, string Column) BindPositions()
            {
                var rowLiteral = LiteralComparisonOrdinal(rowInput.Raw, int.MaxValue);
                var columnLiteral = LiteralComparisonOrdinal(columnInput.Raw, short.MaxValue);
                if (rowLiteral is null && columnLiteral is null && rowInput.CanBeText && columnInput.CanBeText)
                {
                    formula.requiresSingleCellArray = true;
                    return BindFinanceIndexPositions(scope, rowInput.Raw, columnInput.Raw, preciseOrdinals: true, out _);
                }
                return (rowLiteral ?? Ordinal(rowInput, "2147483647.5"), columnLiteral ?? Ordinal(columnInput, "32767.5"));
            }

            string Ordinal(ScalarArithmeticOperand operand, string limit) => operand.CanBeText
                ? BindFinanceOrdinals(scope, operand.Raw, limit, precise: true)
                : BindSignedIndexOrdinal(scope, BindPreciseOrdinal(scope, operand.Raw), limit);

            static bool HasIndexArithmetic(SelectionExpression expression) => expression.Steps.Count > 1
                && expression.Tokens.Any(IsIndexArithmeticData) && expression.Steps.All(static step => step.Operator != '&')
                && expression.Tokens.All(static token => IsIndexArithmeticData(token) || token.NumericLiteral || IsError(token.Text));
        }

        private ScalarArithmeticOperand BindSelection(ComparisonSelection selection)
        {
            if (selection.ErrorTest is { } test)
            { return (!TrackFallbackHandlers ? TryBindFallbackChain(selection) : null) ?? BindFallback(selection, test); }
            if (EvaluationGuard is { } guard) { return BindGuarded(guard, branch => branch.BindSelection(selection)); }
            if (selection.IsIf && TryBindIfChain(selection) is { } chain) { return chain; }
            var operand = Bind(selection.Selector.Tokens, selection.Selector.Steps);
            var input = operand.CanBeText ? SelectionInput(operand.Raw) : operand.Raw;
            var isIf = selection.IsIf;
            var selector = scope.Bind("", isIf ? $"IF({input},1,0)" : $"TRUNC({input})");
            var result = BindChoices(selector, selection.Choices, isIf, grouped: selection.Choices.Count > ChoiceGroupSize);
            return result with
            {
                HandlesError = operand.HandlesError || result.HandlesError,
                SkippedHandler = CombineSkipped(operand.SkippedHandler, result.SkippedHandler)
            };
        }

        private ScalarArithmeticOperand BindFallback(ComparisonSelection selection, string test)
        {
            var primary = Bind(selection.Selector.Tokens, selection.Selector.Steps);
            var statusTest = $"{test}({primary.Raw})";
            var failed = scope.Bind("", primary.Type == ScalarOperandType.Error ? ReadReference(statusTest) : statusTest);
            var branch = BindBranch(selection.Choices[0], failed, position: null, grouped: false);
            var raw = scope.Bind("", $"IF({failed},{branch.Raw},{primary.Raw})");
            var selected = BindSelectionStatus(raw, $"IF({failed},{branch.State},{SelectionState(primary)})");
            if (!TrackFallbackHandlers) { return selected; }
            // Calc counts a handler in the alternate even if the primary succeeds.
            var skipped = !branch.HandlesError ? null : branch.SkippedHandler is { } nested
                ? $"IF({failed},{nested},1)" : $"NOT({failed})";
            return selected with { HandlesError = true, SkippedHandler = CombineSkipped(primary.SkippedHandler, skipped) };
        }

        private ScalarArithmeticOperand? TryBindFallbackChain(ComparisonSelection selection)
        {
            var current = selection;
            if (current.Selector.Atom is not { ScalarCell: true } || NextFallback(current) is null) { return null; }
            List<string> failures = [];
            List<SelectionExpression> choices = [];
            while (current is { Selector.Atom: { ScalarCell: true } cell, ErrorTest: { } test })
            {
                formula.FormulaCancellationToken.ThrowIfCancellationRequested();
                failures.Add($"{test}({cell.Text})");
                choices.Add(current.Selector);
                if (NextFallback(current) is { } next) { current = next; continue; }
                choices.Add(current.Choices[0]);
                break;
            }
            if (failures.Count < 4) { return null; }
            var selected = BindBranchOrdinal(failures.Count, choices.Count,
                (index, remainder) => $"IF({failures[index]},{remainder},{Dimension(index + 1)})");
            return BindChoices(selected, choices, isIf: false, grouped: true);

            static ComparisonSelection? NextFallback(ComparisonSelection node)
                => node.Choices[0].Atom?.ComparisonSelection is { Selector.Atom: { ScalarCell: true }, ErrorTest: not null } next ? next : null;
        }

        private ScalarArithmeticOperand? TryBindIfChain(ComparisonSelection selection)
        {
            const int minimumChain = 4;
            if (ConditionalCell(selection) is null) { return null; }
            List<(string Cell, bool SelectWhenTrue)> tests = [];
            List<SelectionExpression> choices = [];
            var current = selection;
            while (ConditionalCell(current) is { } cell)
            {
                formula.FormulaCancellationToken.ThrowIfCancellationRequested();
                var first = current.Choices[0];
                var second = current.Choices[1];
                var otherwise = ConditionalCell(second.Atom?.ComparisonSelection) is not null;
                var continuation = otherwise ? second.Atom?.ComparisonSelection : first.Atom?.ComparisonSelection;
                if (continuation is null || ConditionalCell(continuation) is null)
                {
                    tests.Add((cell, true));
                    choices.Add(first);
                    choices.Add(second);
                    break;
                }
                tests.Add((cell, otherwise));
                choices.Add(otherwise ? first : second);
                current = continuation;
            }
            if (tests.Count < minimumChain) { return null; }
            if (packSelectors)
            {
                UsesArray = true;
                return BindChoices(PackIfTests(tests, choices.Count), choices, isIf: false, grouped: true);
            }

            var selected = BindBranchOrdinal(tests.Count, choices.Count, (index, remainder) =>
            {
                var (cell, selectWhenTrue) = tests[index];
                var value = Dimension(index + 1);
                var input = $"IFERROR(VALUE({cell}),IF(TRIM({cell})=\"TRUE\",1,IF(TRIM({cell})=\"FALSE\",0,{cell})))";
                return selectWhenTrue ? $"IF({input},{value},{remainder})" : $"IF({input},{remainder},{value})";
            });
            return BindChoices(selected, choices, isIf: false, grouped: true);

            static string? ConditionalCell(ComparisonSelection? conditional)
                => conditional is { IsIf: true, Selector.Atom: { ScalarCell: true } input } ? input.Text : null;
        }

        private string BindBranchOrdinal(int testCount, int fallback, Func<int, string, string> choose)
        {
            // Resolve a branch before reading its value. Short blocks bound
            // native function nesting and keep subsequent tests lazy.
            const int testsPerBlock = 12;
            var selected = "0";
            for (var start = 0; start < testCount; start += testsPerBlock)
            {
                var end = Math.Min(start + testsPerBlock, testCount);
                var block = end == testCount ? Dimension(fallback) : "0";
                for (var index = end - 1; index >= start; index--)
                {
                    formula.FormulaCancellationToken.ThrowIfCancellationRequested();
                    block = choose(index, block);
                }
                selected = scope.Bind("", start == 0 ? block : $"IF({selected}=0,{block},{selected})");
            }
            return selected;
        }

        private string PackIfTests(List<(string Cell, bool SelectWhenTrue)> tests, int fallback)
        {
            // Only direct cell tests enter this vector. An error counts as a
            // stopping point, and later values cannot change the chosen slot.
            var chunks = tests.Chunk(ChoiceGroupSize).Select(chunk =>
                $"CHOOSE({{{string.Join(';', Enumerable.Range(1, chunk.Length).Select(Dimension))}}},{string.Join(',', chunk.Select(test => test.Cell))})");
            var flags = scope.Bind("", $"_xlfn.VSTACK({string.Join(',', chunks)})");
            var input = scope.Bind("", $"IF({SelectionInput(flags)},1,0)");
            var senses = $"{{{string.Join(';', tests.Select(test => test.SelectWhenTrue ? "1" : "0"))}}}";
            var position = scope.Bind("", $"_xlfn.IFNA(MATCH(1,IFERROR(({input}={senses})*1,1),0),{Dimension(fallback)})");
            var fault = scope.Bind("", $"IF({position}={Dimension(fallback)},0,INDEX({input},{position},1))");
            return scope.Bind("", $"IF(ISERROR({fault}),{fault},{position})");
        }

        private string SelectionInput(string raw)
        {
            var text = scope.Bind("", $"IF(ISTEXT({raw}),TRIM({raw}),{raw})");
            return $"IF(ISTEXT({text}),IF({text}=\"TRUE\",1,IF({text}=\"FALSE\",0,VALUE({text}))),{text})";
        }

        private ScalarArithmeticOperand BindChoices(string selector, IReadOnlyList<SelectionExpression> choices, bool isIf, bool grouped)
        {
            var values = new string[choices.Count];
            var states = new string[choices.Count];
            var branchesWithHandlers = 0;
            var handlerPosition = 0;
            string? skippedInBranch = null;
            for (var index = 0; index < values.Length; index++)
            {
                formula.FormulaCancellationToken.ThrowIfCancellationRequested();
                var position = isIf ? 1 - index : index + 1;
                var branch = BindBranch(choices[index], selector, position, grouped);
                values[index] = branch.Raw;
                states[index] = branch.State;
                if (!branch.HandlesError) { continue; }
                branchesWithHandlers++;
                handlerPosition = position;
                skippedInBranch = branch.SkippedHandler;
            }
            var group = selector;
            var offset = selector;
            if (grouped && values.Length > ChoiceGroupSize)
            {
                group = scope.Bind("", $"1+INT(({selector}-1)/{ChoiceGroupSize})");
                offset = scope.Bind("", $"{selector}-({group}-1)*{ChoiceGroupSize}");
            }
            var raw = scope.Bind("", Select(values));
            // Zero marks an evaluated value, one a reference and two a blank or omitted argument.
            // A selector error belongs to the evaluated expression, before either cell is read.
            string selectedState;
            if (!grouped) { selectedState = Select(states); }
            else
            {
                var blankReference = $"IF(ISBLANK({raw}),2,1)";
                if (Array.TrueForAll(states, static state => state == "1"))
                { selectedState = $"IF(({selector}>=1)*({selector}<={Dimension(values.Length)}),{blankReference},0)"; }
                else
                {
                    var state = scope.Bind("", Select(states));
                    selectedState = $"IF({state}=1,{blankReference},{state})";
                }
            }
            var result = BindSelectionStatus(raw, selectedState);
            if (branchesWithHandlers == 0) { return result; }
            // Selecting one of two handler branches always skips the other.
            var skipped = branchesWithHandlers > 1 || skippedInBranch == "1" ? "1"
                : $"IFERROR(IF({selector}={Dimension(handlerPosition)},{skippedInBranch ?? "0"},1),1)";
            return result with { HandlesError = true, SkippedHandler = skipped };

            string Select(string[] branches)
            {
                if (isIf) { return $"IF({selector},{string.Join(',', branches)})"; }
                if (group == selector) { return Choose(selector, branches); }
                return $"CHOOSE({group},{string.Join(',', branches.Chunk(ChoiceGroupSize).Select(chunk => Choose(offset, chunk)))})";
            }

            static string Choose(string index, string[] entries) => $"CHOOSE({index},{string.Join(',', entries)})";
        }

        private readonly record struct BranchBinding(string Raw, string State, bool HandlesError, string? SkippedHandler);

        private BranchBinding BindBranch(SelectionExpression expression, string selector, int? position, bool grouped)
        {
            if (expression.Empty) { return new("0", "2", false, null); }
            if (expression.Atom is { ScalarCell: true } cell)
            { return new(cell.Text, grouped ? "1" : $"IF(ISBLANK({cell.Text}),2,1)", false, null); }
            if (expression.Atom is { ScalarPower: false, ScalarComparison: false, ComparisonSelectionEnd: 0 } atom)
            { return new(Leaf(atom).Raw, "0", false, null); }
            if (CompactFallbacks && position is null
                && expression.Atom?.ComparisonSelection is { ErrorTest: { } test, Selector.Atom: { ScalarCell: true } primary } fallback
                && fallback.Choices[0].Atom is { ScalarPower: false, ScalarComparison: false, ComparisonSelectionEnd: 0 })
            {
                var failed = scope.Bind("", $"IF({selector},{test}({primary.Text}),0)");
                var alternate = BindBranch(fallback.Choices[0], failed, position: null, grouped: false);
                // The parent IF guards both of these expressions.
                return new($"IF({failed},{alternate.Raw},{primary.Text})",
                    $"IF({failed},{alternate.State},IF(ISBLANK({primary.Text}),2,1))", true, null);
            }
            var guard = position is { } index ? $"IFERROR({selector}={Dimension(index)},0)" : selector;
            var branch = BindGuarded(guard, binder => binder.Bind(expression.Tokens, expression.Steps));
            return new(branch.Raw, SelectionState(branch), branch.HandlesError, branch.SkippedHandler);
        }

        private ScalarArithmeticOperand BindGuarded(string guard, Func<ScalarArithmeticBindings, ScalarArithmeticOperand> bind)
        {
            var bindings = new ScalarArithmeticBindings(formula, scope, packSelectors: false, preciseNumericText)
            { TrackFallbackHandlers = TrackFallbackHandlers, CompactFallbacks = CompactFallbacks, PackedPositions = PackedPositions };
            var branch = scope.WithGuard(guard, () => bind(bindings));
            UsesIndex |= bindings.UsesIndex;
            return branch;
        }

        private static string SelectionState(ScalarArithmeticOperand operand)
            => operand.SelectionStatus ?? (operand.Blank is { } blank ? $"IF({blank},2,1)" : "0");

        private ScalarArithmeticOperand BindSelectionStatus(string raw, string selectedState)
        {
            var status = scope.Bind("", $"IFERROR({selectedState},0)");
            return new(raw, ScalarOperandType.Selection, null, false) { SelectionStatus = status };
        }

        public string Number(ScalarArithmeticOperand operand)
        {
            if (!operand.CanBeText) { return operand.Raw; }
            if (!numbers.TryGetValue(operand, out var value))
            {
                value = preciseNumericText ? WithBlank(operand,
                    scope.WithoutGuard(() => BindIndexNumbers(scope, operand.Raw, IndexNumberUse.Arithmetic, precise: true)))
                    : operand.Cell is { } cell ? BindCalcNumberWithBlankCells(scope, "", operand.Raw, cell)
                    : WithBlank(operand, BindCalcScalarCoercion(scope, "", operand.Raw));
                numbers.Add(operand, value);
            }
            return value;

            string WithBlank(ScalarArithmeticOperand input, string number)
                => scope.Bind("", input.Blank is { } blank ? $"IF({blank},0,{number})" : number);
        }

        private string Concatenated(ScalarArithmeticOperand operand) => operand.Blank is { } blank
            ? scope.Bind("", $"IF({blank},\"\",{NormalizeLogical(operand.Raw)})") : operand.Raw;
    }

    private static string NormalizeLogical(string raw) => $"IF(ISLOGICAL({raw}),N({raw}),{raw})";

    private static string GuardErrors(string expression, ScalarArithmeticOperand left, ScalarArithmeticOperand right,
        string a, string b)
    {
        // An evaluated subexpression fails before either operand is read. Otherwise the right operand is read first.
        if (!left.Eager || a != left.Raw) { expression = Guard(a, expression); }
        if (!right.Eager || b != right.Raw) { expression = Guard(b, expression); }
        expression = GuardEager(right, expression);
        expression = GuardEager(left, expression);
        return expression;

        static string Guard(string value, string fallback) => value.StartsWith('"') || TryFiniteNumber(value, out _)
            ? fallback : $"IF(ISERROR({value}),{value},{fallback})";

        static string GuardEager(ScalarArithmeticOperand operand, string fallback) => operand.SelectionStatus is { } selected
            ? $"IF(ISERROR({operand.Raw})*({selected}=0),{operand.Raw},{fallback})"
            : operand.Eager ? Guard(operand.Raw, fallback) : fallback;
    }

    private enum ScalarOperandType { Number, Text, Cell, Error, Selection }
    private readonly record struct ScalarArithmeticOperand(string Raw, ScalarOperandType Type, string? Cell, bool Eager)
    {
        public string? SelectionStatus { get; init; }
        public bool HandlesError { get; init; }
        public string? SkippedHandler { get; init; }
        public string? Blank => Cell is { } cell ? $"ISBLANK({cell})" : SelectionStatus is { } selected ? $"{selected}=2" : null;
        public bool CanBeText => Type is ScalarOperandType.Text or ScalarOperandType.Cell or ScalarOperandType.Selection;
        public bool CanBeNumber => Type is ScalarOperandType.Number or ScalarOperandType.Cell or ScalarOperandType.Selection;
    }
}
