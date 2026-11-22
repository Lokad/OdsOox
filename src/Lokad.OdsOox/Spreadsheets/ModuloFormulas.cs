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
        => BindCalcApproximateDifference(scope, minuend, subtrahend, approximate, comparison: false);

    private static string BindCalcApproximateDifference(LetScope scope, string minuend, string subtrahend, string? approximate,
        bool comparison)
    {
        const string scaleForComparison = "POWER(2,128)";
        // A comparison uses only the sign. Scale tiny positive magnitudes by an
        // exact power of two so the residual does not underflow in Excel.
        var comparisonScale = comparison ? scope.Bind("g", $"IF(({minuend}<1E-280)*({subtrahend}<1E-280),{scaleForComparison},1)") : null;
        var difference = scope.Bind("x", comparisonScale is null ? $"STANDARDIZE({minuend},{subtrahend},1)"
            : $"STANDARDIZE({minuend}*{comparisonScale},{subtrahend}*{comparisonScale},1)");
        var left = comparison ? minuend : scope.Bind("l", $"ABS({minuend})");
        int? literalMagnitude = approximate is not null && TryFiniteNumber(subtrahend, out var literal)
            && literal == Math.Truncate(literal) && Math.Abs(literal) <= int.MaxValue ? (int)Math.Abs(literal) : null;
        var right = comparison ? subtrahend
            : literalMagnitude is { } magnitude ? Dimension(magnitude) : scope.Bind("r", $"ABS({subtrahend})");
        var order = comparisonScale is null ? Compare(left, right) : $"SIGN({difference})";
        var smaller = scope.Bind("s", $"IF({order}<0,{left},{right})");
        var absolute = $"ABS({difference})";
        string close;
        if (comparisonScale is null)
        {
            // Scale both tolerance terms before computing the decimal decade of a tiny value.
            var scale = scope.Bind("t", $"IF({smaller}<1E-294,1E100,1)");
            var sample = scope.Bind("h", $"IF({smaller}=0,1,{smaller}*{scale})");
            var exponent = scope.Bind("e", $"INT(LOG10({sample}))");
            var decade = scope.Bind("k", $"POWER(10,{exponent}-({Compare(sample, $"POWER(10,{exponent})")}<0))");
            close = $"(({absolute}<{sample}*POWER(2,-48)/{scale})+({absolute}<{decade}*5E-15/{scale}))";
        }
        else
        {
            // An unscaled difference with an extremely tiny peer is already outside
            // either tolerance. Avoid computing that peer's subnormal decimal decade.
            var separated = scope.Bind("j", $"({comparisonScale}=1)*({smaller}<1E-294)");
            var sample = scope.Bind("h", $"IF(({smaller}=0)+{separated},1,{smaller})");
            // Calc floors the binary64 logarithm without applying spreadsheet INT's
            // tolerance around integer values.
            var log = scope.Bind("v", $"LOG10({sample})");
            var nearest = scope.Bind("u", $"ROUND({log},0)");
            var exponent = scope.Bind("e", $"{nearest}-({Compare(log, nearest)}<0)");
            var shift = scope.Bind("t", $"IF({comparisonScale}=1,0,38)");
            var decade = scope.Bind("k", $"POWER(10,{exponent}+{shift})*5E-15*({comparisonScale}/POWER(10,{shift}))");
            close = $"(1-{separated})*(({absolute}<({sample}*{comparisonScale})*POWER(2,-48))+({absolute}<{decade}))";
        }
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
