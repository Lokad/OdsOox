namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string CompileModulo(MappedCall call)
    {
        if (call.Arguments.Count != 2) { Invalid(); }
        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, nested ? "_xlpm.m" : "_xlpm.m.", nested), nested);
        var (raw, number) = Operand(0, "n");
        var (_, divisor) = Operand(1, "d");
        var ratio = Bind("q", $"{number}/{divisor}");
        var absolute = Bind("u", $"ABS({ratio})");
        var approximated = BindRoundingApproximation(scope, "a", absolute, pointwise: true);
        // For small magnitudes, the decimal approximation cannot cross a nonzero integer.
        var magnitude = Bind("v", $"IF({absolute}<0.1,{absolute},{approximated})");
        var floor = Floor("f", magnitude);
        var units = Bind("j", $"IF({ratio}<0,-{floor}-({Compare(magnitude, floor)}>0),{floor})");
        var multiple = Bind("p", $"{units}*{divisor}");
        var remainder = BindCalcApproximateDifference(scope, number, multiple, null);
        var sign = Bind("g", $"SIGN({divisor})");
        var inRange = $"(SIGN({remainder})*{sign}>=0)*({Compare(remainder, divisor)}*{sign}<0)";
        var arithmetic = $"IFERROR(IF({inRange},{remainder},#VALUE!),#VALUE!)";
        // The divisor is coerced first. A zero divisor takes precedence over a numerator
        // cell error. Use both operands in the mask to retain broadcast shape.
        var numberShape = $"(1+ISERROR({number}))";
        var divisorShape = $"(1+ISERROR({divisor}))";
        var result = $"IF(ISERROR({divisor})*{numberShape},{divisor},IF(({divisor}=0)*{numberShape},#DIV/0!,"
            + $"IF(ISERROR({number})*{divisorShape},{number},{arithmetic})))";
        var (first, last) = Unwrap(call.Arguments[0]);
        if (raw is not null && (last != first + 1 || tokens[first].Area is null))
        {
            result = PreserveEagerOperandError(call.Arguments[0], raw, result, $"({number}+{divisor})");
        }
        if (InArrayCalculation()) { result = GuardMissingArrayOperands(scope, call, number, divisor, result); }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        string Floor(string stem, string value)
        {
            var bounded = BoundForFloor(stem, value);
            var truncated = BindNonnegativeFloor(scope, stem, bounded, pointwise: true);
            return Bind(stem + "i", $"IF({Compare(value, Binary64IntegralLimit)}>=0,{value},{truncated})");
        }

        string BoundForFloor(string stem, string value)
            => Bind(stem + "b", $"IF({Compare(value, Binary64IntegralLimit)}<0,{value},{Binary64IntegralLimit})");

        (string? Raw, string Number) Operand(int index, string stem)
        {
            var argument = call.Arguments[index];
            if (argument.Start == argument.End) { return (null, "0"); }
            var operand = BindCalcScalarOperand(scope, stem, argument);
            return (operand, BindCalcNumberWithBlankCells(scope, stem, operand));
        }

        string Bind(string name, string value)
        {
            scope.Bind(name, value);
            return scope.Prefix + name;
        }
    }

    private static string BindCalcApproximateDifference(LetScope scope, string minuend, string subtrahend, string? approximate)
    {
        var difference = scope.Bind("x", $"STANDARDIZE({minuend},{subtrahend},1)");
        var left = scope.Bind("l", $"ABS({minuend})");
        int? literalMagnitude = approximate is not null && TryFiniteNumber(subtrahend, out var literal)
            && literal == Math.Truncate(literal) && Math.Abs(literal) <= int.MaxValue ? (int)Math.Abs(literal) : null;
        var right = literalMagnitude is { } magnitude ? Dimension(magnitude) : scope.Bind("r", $"ABS({subtrahend})");
        var smaller = scope.Bind("s", $"IF({Compare(left, right)}<0,{left},{right})");
        // Scale both tolerance terms before computing the decimal decade of a tiny value.
        var scale = scope.Bind("t", $"IF({smaller}<1E-294,1E100,1)");
        var sample = scope.Bind("h", $"IF({smaller}=0,1,{smaller}*{scale})");
        var exponent = scope.Bind("e", $"INT(LOG10({sample}))");
        var decade = scope.Bind("k", $"POWER(10,{exponent}-({Compare(sample, $"POWER(10,{exponent})")}<0))");
        var absolute = $"ABS({difference})";
        var close = $"(({absolute}<{sample}*POWER(2,-48)/{scale})+({absolute}<{decade}*5E-15/{scale}))";
        // Calc's approximate subtraction keeps distinct integers below 2^53 exact.
        var leftIntegral = RepresentableInteger("l", left);
        var bothIntegers = literalMagnitude.HasValue ? leftIntegral : $"({leftIntegral})*({RepresentableInteger("r", right)})";
        var cancel = $"(SIGN({minuend})*SIGN({subtrahend})>0)*{close}*(({bothIntegers})=0)";
        if (approximate is not null) { cancel = $"({approximate})*{cancel}"; }
        return scope.Bind("w", $"IF({cancel},0,{difference})");

        string RepresentableInteger(string stem, string value)
        {
            var bounded = scope.Bind(stem + "b", $"IF({Compare(value, Binary64IntegralLimit)}<0,{value},{Binary64IntegralLimit})");
            return $"({Compare(value, "POWER(2,53)")}<0)*({Compare(bounded, $"INT({bounded})")}=0)";
        }
    }

    private static string Compare(string left, string right) => $"SIGN(STANDARDIZE({left},{right},1))";
}
