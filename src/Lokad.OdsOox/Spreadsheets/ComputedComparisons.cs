namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private bool IsScalarArithmetic((int Start, int End) argument)
    {
        var (start, end) = argument;
        if (start == end) { return false; }
        for (var index = start; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.Before || token.After) { return false; }
            if (token.ScalarCell || token.NumericLiteral || token.ScalarPower || token.Text.StartsWith('"') || IsError(token.Text)
                || token.Text is "(" or ")" or "+" or "-" or "*" or "/" or "%" or "&") { continue; }
            if (!IsArithmeticLiteralCall(token.Text) || index + 1 >= end || tokens[index + 1].Text != ")") { return false; }
            index++;
        }
        return true;
    }

    private bool TryReduceComputedComparison(int start, (int Start, int End) left, (int Start, int End) right, string op)
    {
        if (!IsScalarArithmetic(left) || !IsScalarArithmetic(right)) { return false; }
        var lhs = ReadArithmeticSteps(left.Start, left.End, pointwise: false, out _);
        var rhs = ReadArithmeticSteps(right.Start, right.End, pointwise: false, out _);
        if (!Computed(lhs) && !Computed(rhs)) { return false; }

        var prefix = ScalarComparisonBindingPrefix + Dimension(scalarComparisonBindings++) + ".";
        var scope = CreateScalarArithmeticScope(prefix);
        var arithmetic = new ScalarArithmeticBindings(tokens, scope, context.CancellationToken);
        var a = arithmetic.Bind(lhs);
        var b = arithmetic.Bind(rhs);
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
        ReplaceTail(start, result, numeric: false);
        tokens[^1] = tokens[^1] with { ScalarComparison = true, GeneratedLet = program };
        return true;

        bool Computed(IReadOnlyList<ArithmeticStep> steps) => steps.Count > 1 || tokens[steps[0].Token].ScalarPower;

        string Comparable(ScalarArithmeticOperand operand, ScalarArithmeticOperand other)
        {
            if (operand.Cell is not { } cell) { return operand.Raw; }
            var blankValue = other.Type switch
            {
                ScalarOperandType.Text => "\"\"",
                ScalarOperandType.Cell => $"IF(ISTEXT({other.Raw}),\"\",0)",
                _ => "0"
            };
            return scope.Bind("", $"IF(ISBLANK({cell}),{blankValue},{NormalizeLogical(operand.Raw)})");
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

    private sealed class ScalarArithmeticBindings(IReadOnlyList<Token> tokens, LetScope scope, CancellationToken cancellationToken)
    {
        private readonly Dictionary<string, string> references = new(StringComparer.Ordinal);
        private readonly Dictionary<ScalarArithmeticOperand, string> numbers = [];

        public ScalarArithmeticOperand Bind(IReadOnlyList<ArithmeticStep> steps)
        {
            var values = new ScalarArithmeticOperand[steps.Count];
            for (var index = 0; index < steps.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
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
                {
                    var from = step.Operator == '-' ? y : scope.Bind("", $"-({y})");
                    expression = BindCalcApproximateDifference(scope, x, from, null);
                }
                expression = GuardErrors(expression, prior, next, x, y);
                values[index] = new(scope.Bind("", expression), text ? ScalarOperandType.Text : ScalarOperandType.Number, null, true);
            }
            return values[^1];
        }

        private ScalarArithmeticOperand Leaf(Token token)
        {
            var text = token.Text;
            if (token.ScalarCell)
            {
                if (!references.TryGetValue(text, out var raw)) { references.Add(text, raw = scope.Bind("", text)); }
                return new(raw, ScalarOperandType.Cell, text, false);
            }
            if (token is { ScalarPower: true, GeneratedLet: { } power })
            {
                foreach (var declaration in power.Declarations) { scope.BindName(declaration.Name, declaration.Value); }
                return new(scope.Bind("", power.Result), ScalarOperandType.Number, null, true);
            }
            if (text.StartsWith('"')) { return new(text, ScalarOperandType.Text, null, false); }
            if (IsError(text) || text == "NA(") { return new(text == "NA(" ? "#N/A" : text, ScalarOperandType.Error, null, true); }
            return new(text switch { "TRUE(" => "1", "FALSE(" => "0", _ => text }, ScalarOperandType.Number, null, false);
        }

        public string Number(ScalarArithmeticOperand operand)
        {
            if (!operand.CanBeText) { return operand.Raw; }
            if (!numbers.TryGetValue(operand, out var value))
            {
                value = operand.Cell is { } cell ? BindCalcNumberWithBlankCells(scope, "", operand.Raw, cell)
                    : scope.Bind("", BindCalcScalarCoercion(scope, "", operand.Raw));
                numbers.Add(operand, value);
            }
            return value;
        }

        private string Concatenated(ScalarArithmeticOperand operand) => operand.Cell is { } cell
            ? scope.Bind("", $"IF(ISBLANK({cell}),\"\",{NormalizeLogical(operand.Raw)})") : operand.Raw;
    }

    private static string NormalizeLogical(string raw) => $"IF(ISLOGICAL({raw}),N({raw}),{raw})";

    private static string GuardErrors(string expression, ScalarArithmeticOperand left, ScalarArithmeticOperand right,
        string a, string b)
    {
        // An evaluated subexpression fails before either operand is read. Otherwise the right operand is read first.
        if (!left.Eager || a != left.Raw) { expression = Guard(a, expression); }
        if (!right.Eager || b != right.Raw) { expression = Guard(b, expression); }
        if (right.Eager) { expression = Guard(right.Raw, expression); }
        if (left.Eager) { expression = Guard(left.Raw, expression); }
        return expression;

        static string Guard(string value, string fallback) => value.StartsWith('"') || TryFiniteNumber(value, out _)
            ? fallback : $"IF(ISERROR({value}),{value},{fallback})";
    }

    private enum ScalarOperandType { Number, Text, Cell, Error }
    private readonly record struct ScalarArithmeticOperand(string Raw, ScalarOperandType Type, string? Cell, bool Eager)
    {
        public bool CanBeText => Type is ScalarOperandType.Text or ScalarOperandType.Cell;
        public bool CanBeNumber => Type is ScalarOperandType.Number or ScalarOperandType.Cell;
    }
}
