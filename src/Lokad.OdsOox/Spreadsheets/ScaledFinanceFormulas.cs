namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static (string Value, string Power) BindNormalizedFinanceNumber(LetScope scope, string stem, string value)
    {
        var power = BindFinanceScalePower(scope, stem, value);
        return (scope.Bind(stem + "scaled", $"{value}/POWER(2,{power})"), power);
    }

    private static (string Value, string Power, string Scale) BindScaledFinanceDifference(
        LetScope scope, string stem, string left, string right, bool minimumUnit)
    {
        var minimum = minimumUnit ? ",1" : "";
        var magnitude = scope.Bind(stem + "larger", $"MAX(ABS({left}),ABS({right}){minimum})");
        var power = BindFinanceScalePower(scope, stem, magnitude);
        var scale = scope.Bind(stem + "scale", $"POWER(2,{power})");
        return (scope.Bind(stem, $"STANDARDIZE({left}/{scale},{right}/{scale},1)"), power, scale);
    }

    private static string BindFinanceScalePower(LetScope scope, string stem, string value)
        => scope.Bind(stem + "power", $"IF(SIGN({value})=0,0,{Binary64ScaleExponent($"ABS({value})")})");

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
