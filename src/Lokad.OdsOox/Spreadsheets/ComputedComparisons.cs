namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private CancellationToken FormulaCancellationToken => context.CancellationToken;

    private bool IsScalarArithmetic((int Start, int End) argument)
        => IsScalarArithmetic(argument, allowSelection: false, allowComparison: false);

    private bool IsScalarArithmetic((int Start, int End) argument, bool allowSelection, bool allowComparison)
    {
        var (start, end) = argument;
        if (start == end) { return false; }
        for (var index = start; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.Before || token.After) { return false; }
            if (allowSelection && token.ComparisonSelection is { } selection)
            {
                if (selection.End > end) { return false; }
                index = selection.End - 1;
                continue;
            }
            if (allowComparison && token.ScalarComparison) { continue; }
            if (token.ScalarCell || token.NumericLiteral || token.ScalarPower || token.Text.StartsWith('"') || IsError(token.Text)
                || token.Text is "(" or ")" or "+" or "-" or "*" or "/" or "%" or "&") { continue; }
            if (!IsArithmeticLiteralCall(token.Text) || index + 1 >= end || tokens[index + 1].Text != ")") { return false; }
            index++;
        }
        return true;
    }

    private bool TryReduceComputedComparison(int start, (int Start, int End) left, (int Start, int End) right, string op)
    {
        if (!IsScalarArithmetic(left, allowSelection: true, allowComparison: false)
            || !IsScalarArithmetic(right, allowSelection: true, allowComparison: false)) { return false; }
        var lhs = ReadArithmeticSteps(left.Start, left.End, pointwise: false, includeSelections: true, out _);
        var rhs = ReadArithmeticSteps(right.Start, right.End, pointwise: false, includeSelections: true, out _);
        if (!Computed(lhs) && !Computed(rhs)) { return false; }

        var prefix = ScalarComparisonBindingPrefix + Dimension(scalarComparisonBindings++) + ".";
        var scope = CreateScalarArithmeticScope(prefix);
        var arithmetic = new ScalarArithmeticBindings(this, scope);
        var a = arithmetic.Bind(tokens, lhs);
        var b = arithmetic.Bind(tokens, rhs);
        var av = Comparable(a, b);
        var bv = Comparable(b, a);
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
        var result = scope.Finish(GuardErrors(relation, a, b, a.Raw, b.Raw), logical: true, out var program);
        CheckNesting(result, "Computed comparison");
        if (deferredScalarComparisons != 0)
        {
            for (var index = start; index < tokens.Count; index++)
            { if (tokens[index].DeferredComparison is not null) { deferredScalarComparisons--; } }
        }
        ReplaceTail(start, result, numeric: false);
        tokens[^1] = tokens[^1] with { ScalarComparison = true, GeneratedLet = program };
        return true;

        bool Computed(IReadOnlyList<ArithmeticStep> steps) => steps.Count > 1
            || tokens[steps[0].Token] is { ScalarPower: true } or { ComparisonSelection: not null };

        string Comparable(ScalarArithmeticOperand operand, ScalarArithmeticOperand other)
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

        string NumberOrZero(ScalarArithmeticOperand operand) => scope.Bind("", $"IFERROR(N({operand.Raw}),0)");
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

    private sealed class ScalarArithmeticBindings(OpenFormula formula, LetScope scope)
    {
        private readonly Dictionary<string, string> references = new(StringComparer.Ordinal);
        private readonly Dictionary<ScalarArithmeticOperand, string> numbers = [];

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
            if (token.ScalarComparison)
            {
                var program = token.GeneratedLet;
                if (token.DeferredComparison is { } deferred)
                { text = formula.RenderScalarComparison(deferred.Operands, deferred.Operator, text, out program); }
                return new(scope.Bind("", Flatten(program, text)), ScalarOperandType.Number, null, true);
            }
            if (token.ScalarCell)
            {
                if (!references.TryGetValue(text, out var raw)) { references.Add(text, raw = scope.Bind("", text)); }
                return new(raw, ScalarOperandType.Cell, text, false);
            }
            if (token is { ScalarPower: true, GeneratedLet: { } power })
            {
                return new(scope.Bind("", Flatten(power, text)), ScalarOperandType.Number, null, true);
            }
            if (text.StartsWith('"')) { return new(text, ScalarOperandType.Text, null, false); }
            if (IsError(text) || text == "NA(") { return new(text == "NA(" ? "#N/A" : text, ScalarOperandType.Error, null, true); }
            return new(text switch { "TRUE(" => "1", "FALSE(" => "0", _ => text }, ScalarOperandType.Number, null, false);
        }

        private string Flatten(LetProgram? program, string expression)
        {
            if (program is null) { return expression; }
            foreach (var declaration in program.Declarations) { scope.BindName(declaration.Name, declaration.Value); }
            return program.Result;
        }

        private ScalarArithmeticOperand BindSelection(ComparisonSelection selection)
        {
            var operand = Bind(selection.Selector.Tokens, selection.Selector.Steps);
            var input = operand.Raw;
            if (operand.CanBeText)
            {
                var text = scope.Bind("", $"IF(ISTEXT({input}),TRIM({input}),{input})");
                input = $"IF(ISTEXT({text}),IF({text}=\"TRUE\",1,IF({text}=\"FALSE\",0,VALUE({text}))),{text})";
            }
            var isIf = selection.IsIf;
            var selector = scope.Bind("", isIf ? $"IF({input},1,0)" : $"TRUNC({input})");
            var values = new string[selection.Choices.Count];
            var states = new string[values.Length];
            for (var index = 0; index < values.Length; index++)
            {
                formula.FormulaCancellationToken.ThrowIfCancellationRequested();
                var expression = selection.Choices[index];
                if (expression.Empty)
                {
                    values[index] = "0";
                    states[index] = "2";
                    continue;
                }
                if (expression.Atom is { ScalarCell: true } cell)
                {
                    values[index] = cell.Text;
                    states[index] = $"IF(ISBLANK({cell.Text}),2,1)";
                    continue;
                }
                var first = scope.Count;
                var bindings = new ScalarArithmeticBindings(formula, scope);
                var branch = bindings.Bind(expression.Tokens, expression.Steps);
                var position = Dimension(isIf ? 1 - index : index + 1);
                scope.GuardTail(first, $"IFERROR({selector}={position},0)");
                values[index] = branch.Raw;
                states[index] = branch.SelectionStatus ?? (branch.Blank is { } blank ? $"IF({blank},2,1)" : "0");
            }
            var raw = scope.Bind("", Select(values));
            // Zero marks an evaluated value, one a reference and two a blank or omitted argument.
            // A selector error belongs to the evaluated expression, before either cell is read.
            var status = scope.Bind("", $"IFERROR({Select(states)},0)");
            return new(raw, ScalarOperandType.Selection, null, false) { SelectionStatus = status };

            string Select(string[] branches) => $"{(isIf ? "IF" : "CHOOSE")}({selector},{string.Join(',', branches)})";
        }

        public string Number(ScalarArithmeticOperand operand)
        {
            if (!operand.CanBeText) { return operand.Raw; }
            if (!numbers.TryGetValue(operand, out var value))
            {
                value = operand.Cell is { } cell ? BindCalcNumberWithBlankCells(scope, "", operand.Raw, cell)
                    : ComputedNumber(operand);
                numbers.Add(operand, value);
            }
            return value;

            string ComputedNumber(ScalarArithmeticOperand input)
            {
                var number = BindCalcScalarCoercion(scope, "", input.Raw);
                return scope.Bind("", input.Blank is { } blank ? $"IF({blank},0,{number})" : number);
            }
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
        public string? Blank => Cell is { } cell ? $"ISBLANK({cell})" : SelectionStatus is { } selected ? $"{selected}=2" : null;
        public bool CanBeText => Type is ScalarOperandType.Text or ScalarOperandType.Cell or ScalarOperandType.Selection;
        public bool CanBeNumber => Type is ScalarOperandType.Number or ScalarOperandType.Cell or ScalarOperandType.Selection;
    }
}
