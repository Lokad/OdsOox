namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindFinanceLogRatio(LetScope scope, string current, string target)
    {
        // A binary scale keeps the difference of nearby normal inputs from becoming subnormal.
        var scale = scope.Bind("scale", $"IF(MAX({current},{target})<1E-280,POWER(2,512),1)");
        var relative = scope.Bind("relative", $"STANDARDIZE({target}*{scale},{current}*{scale},{current}*{scale})");
        var nearby = $"IFERROR(AND({relative}>=-0.5,{relative}<=1),FALSE())";
        // The relative difference avoids cancellation. Separate logarithms avoid overflow from distant ratios.
        return scope.Bind("growth", $"IF({nearby},{FinanceLogOnePlus(relative)},STANDARDIZE(LN({target}),LN({current}),1))");
    }

    private static string FinanceLogOnePlus(string value)
        => $"IF(ABS({value})<1E-4,{value}*({LogOnePlusRatioSeries(value)}),LN(STANDARDIZE(1,-{value},1)))";

    private static (string Value, string Power) BindNormalizedFinanceNumber(LetScope scope, string stem, string value, bool pointwise = false)
    {
        var power = BindFinanceScalePower(scope, stem, value, pointwise);
        return (scope.Bind(stem + "scaled", $"{value}/POWER(2,{power})"), power);
    }

    private static (string Value, string Power, string Scale) BindScaledFinanceDifference(
        LetScope scope, string stem, string left, string right, bool minimumUnit, bool pointwise = false)
    {
        var minimum = minimumUnit ? ",1" : "";
        var magnitude = pointwise ? PointwiseMagnitude() : scope.Bind(stem + "larger", $"MAX(ABS({left}),ABS({right}){minimum})");
        var power = BindFinanceScalePower(scope, stem, magnitude, pointwise);
        var scale = scope.Bind(stem + "scale", $"POWER(2,{power})");
        return (scope.Bind(stem, $"STANDARDIZE({left}/{scale},{right}/{scale},1)"), power, scale);

        string PointwiseMagnitude()
        {
            var a = scope.Bind(stem + "absLeft", $"ABS({left})");
            var b = scope.Bind(stem + "absRight", $"ABS({right})");
            var larger = scope.Bind(stem + "larger", $"IF({a}>{b},{a},{b})");
            return minimumUnit ? scope.Bind(stem + "unit", $"IF({larger}<1,1,{larger})") : larger;
        }
    }

    private static string BindFinanceScalePower(LetScope scope, string stem, string value, bool pointwise)
    {
        if (!pointwise) { return scope.Bind(stem + "power", $"IF(SIGN({value})=0,0,{Binary64ScaleExponent($"ABS({value})")})"); }
        var exponent = scope.Bind(stem + "exponent", $"IF(SIGN({value})=0,0,INT(LOG(ABS({value}),2)))");
        return scope.Bind(stem + "power", $"IF({exponent}<-1022,-1022,IF({exponent}>1023,1023,{exponent}))");
    }

    private static string BindRestoredFinanceValue(LetScope scope, string significandExpression, string exponentExpression)
    {
        var significand = scope.Bind("significand", significandExpression);
        var exponent = scope.Bind("exponent", exponentExpression);
        var half = scope.Bind("half", $"QUOTIENT({exponent},2)");
        // Keep both powers normal while restoring the scale, so only the final product can be subnormal.
        var restored = $"{significand}*POWER(2,{half})*POWER(2,{exponent}-{half})";
        return $"IF(SIGN({significand})=0,0,IF({exponent}>1200,#NUM!,IF({exponent}<-1200,0,{restored})))";
    }
}
