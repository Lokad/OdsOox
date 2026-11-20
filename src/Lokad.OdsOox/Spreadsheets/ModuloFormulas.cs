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
        var difference = Bind("x", $"STANDARDIZE({number},{multiple},1)");
        var remainder = ApproximateDifference();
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
        if (NeedsShapeGuard())
        {
            // Native arithmetic can truncate or pad unequal arrays. Use the input
            // extents to retain Calc MOD's #VALUE! at each missing operand position.
            var rowsPresent = Present("r", "ROWS");
            var columnsPresent = Present("c", "COLUMNS");
            result = $"IF(({rowsPresent})*({columnsPresent}),{result},#VALUE!)";
        }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        string ApproximateDifference()
        {
            var left = Bind("l", $"ABS({number})");
            var right = Bind("r", $"ABS({multiple})");
            var smaller = Bind("s", $"IF({Compare(left, right)}<0,{left},{right})");
            // Scale both tolerance terms before computing the decimal decade of a tiny value.
            var scaled = Bind("t", $"{smaller}<1E-294");
            var sample = Bind("h", $"IF({smaller}=0,1,IF({scaled},{smaller}*1E100,{smaller}))");
            var exponent = Bind("e", $"INT(LOG10({sample}))");
            var decade = Bind("k", $"POWER(10,{exponent}-({Compare(sample, $"POWER(10,{exponent})")}<0))");
            var binary = Bind("y", $"{sample}*POWER(2,-48)");
            var decimalTolerance = Bind("z", $"{decade}*5E-15");
            var tolerance = Bind("b", $"IF({binary}>{decimalTolerance},{binary},{decimalTolerance})/IF({scaled},1E100,1)");
            // Calc's approximate subtraction keeps distinct integers below 2^53 exact.
            var bothIntegers = $"({RepresentableInteger("l", left)})*({RepresentableInteger("r", right)})";
            var cancel = $"(SIGN({number})*SIGN({multiple})>0)*(ABS({difference})<{tolerance})*(({bothIntegers})=0)";
            return Bind("w", $"IF({cancel},0,{difference})");
        }

        string Floor(string stem, string value)
        {
            var bounded = BoundForFloor(stem, value);
            var truncated = BindNonnegativeFloor(scope, stem, bounded, pointwise: true);
            return Bind(stem + "i", $"IF({Compare(value, Binary64IntegralLimit)}>=0,{value},{truncated})");
        }

        string RepresentableInteger(string stem, string value)
        {
            var bounded = BoundForFloor(stem, value);
            return $"({Compare(value, "POWER(2,53)")}<0)*({Compare(bounded, $"INT({bounded})")}=0)";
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

        bool NeedsShapeGuard()
        {
            // Extent expressions force array evaluation. Retain implicit intersection
            // at scalar worksheet entry points.
            if (!InArrayCalculation()) { return false; }
            if (IsScalarTest(call.Arguments[0]) || IsScalarTest(call.Arguments[1])) { return false; }
            var numerator = StaticOperandExtent(call.Arguments[0]);
            var denominator = StaticOperandExtent(call.Arguments[1]);
            return numerator is not { } a || denominator is not { } b
                || !BroadcastCompatible(a.Rows, b.Rows) || !BroadcastCompatible(a.Columns, b.Columns);
        }

        string Present(string stem, string dimension)
        {
            var (left, right) = BindOperandExtents(scope, stem, dimension, number, divisor);
            var longer = $"MAX({left},{right})";
            var shorter = BroadcastOverlap(left, right);
            var size = stem == "r" ? longer + ",1" : "1," + longer;
            return $"_xlfn.SEQUENCE({size},1,1)<={shorter}";
        }

        string Bind(string name, string value)
        {
            scope.Bind(name, value);
            return scope.Prefix + name;
        }

        static string Compare(string left, string right) => $"SIGN(STANDARDIZE({left},{right},1))";
    }
}
