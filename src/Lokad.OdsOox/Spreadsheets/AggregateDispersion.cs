namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string CompileAggregateDispersion(string code, string reference, bool population, bool deviation)
    {
        var scope = new LetScope("_xlpm.aggm.", nested: false);
        var mask = scope.Bind("mask", $"({AggregateNumericEligibility(reference)})>0");
        var sample = scope.Bind("nums", $"IF({mask},{reference}*1,0)");
        var count = scope.Bind("count", $"SUMPRODUCT(--{mask})");
        var mean = scope.Bind("mean", AggregateAverageExcel(reference, AggregateAveragePrefix));
        var difference = BindCalcApproximateDifference(scope, sample, mean, approximate: null);
        var residual = scope.Bind("residual", $"IF({mask},{difference},0)");
        var divisor = scope.Bind("divisor", population ? count : $"{count}-1");
        var denominator = $"MAX(1,{divisor})";

        // Small residuals can have subnormal squares even when the final deviation or variance is normal.
        // At this cutoff the sum of scaled squares fits easily in binary64 for the full worksheet vector.
        var small = scope.Bind("small", $"MAX(ABS({residual}))<POWER(2,-450)");
        var unit = scope.Bind("unit", $"POWER(2,{Dimension(HalfSubnormalUnitExponent)})");
        var integral = scope.Bind("i52", Binary64IntegralLimit);
        var scaled = scope.Bind("scaled", $"IF({small},{residual}*{unit},0)");
        var squares = scope.Bind("squares", $"{scaled}*{scaled}");
        var fractionUnits = $"(SUMPRODUCT({RoundBinary64Units(squares, integral)})/{denominator})";
        var units = scope.Bind("units", RoundBinary64Units(fractionUnits, integral));
        var fraction = scope.Bind("fraction", $"SUMPRODUCT({residual}*{residual})/{denominator}");
        var tiny = deviation ? $"SQRT({units})/{unit}" : $"{units}/{unit}/{unit}";
        var ordinary = deviation ? $"SQRT({fraction})" : fraction;
        var result = scope.Finish($"IF({divisor}<1,#DIV/0!,IFERROR(IF({small},{tiny},{ordinary}),#NUM!))",
            logical: false, out _);

        var calc = $"IF(ISREF({reference}),_xlfn.AGGREGATE({code},6,{AggregateCalcArea(reference)}),{MissingAreaReferenceError})";
        var excel = $"IF(ISREF({reference}),{result},{MissingAreaReferenceError})";
        return RenderAggregateArray(calc, excel);
    }
}
