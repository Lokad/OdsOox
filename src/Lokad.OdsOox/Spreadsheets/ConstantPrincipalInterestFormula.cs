namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindConstantPrincipalInterest(LetScope scope, string rate, string period, string total, string principal)
    {
        var (scaledRate, ratePower) = Normalize("rate", rate);
        var (scaledPrincipal, principalPower) = Normalize("principal", principal);
        var (scaledTotal, totalPower) = Normalize("total", total);

        // Share a binary scale before subtracting the periods so nearby values
        // retain their difference and opposite-sign values cannot overflow.
        var largerPeriod = scope.Bind("larger", $"MAX(ABS({period}),ABS({total}))");
        var differencePower = Exponent("difference", largerPeriod);
        var common = scope.Bind("scale", $"POWER(2,{differencePower})");
        var difference = scope.Bind("difference", $"STANDARDIZE({period}/{common},{total}/{common},1)");

        var significand = scope.Bind("significand", $"{scaledPrincipal}*{scaledRate}*{difference}/{scaledTotal}");
        var exponent = scope.Bind("exponent", $"{principalPower}+{ratePower}+{differencePower}-{totalPower}");
        var half = scope.Bind("half", $"QUOTIENT({exponent},2)");
        // Keep both powers normal. Beyond these bounds the binary64 result
        // necessarily overflows or rounds to zero even after scaling the significand.
        var restored = $"{significand}*POWER(2,{half})*POWER(2,{exponent}-{half})";
        var value = $"IF(SIGN({significand})=0,0,IF({exponent}>1200,#NUM!,IF({exponent}<-1200,0,{restored})))";
        return $"IF(SIGN({total})=0,#NUM!,IFERROR({value},#NUM!))";

        (string Value, string Power) Normalize(string stem, string value)
        {
            var power = Exponent(stem, value);
            return (scope.Bind(stem + "scaled", $"{value}/POWER(2,{power})"), power);
        }

        string Exponent(string stem, string value)
            => scope.Bind(stem + "power", $"IF(SIGN({value})=0,0,{Binary64ScaleExponent($"ABS({value})")})");
    }
}
