namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DecimalApproximationLimit = "2199023255552"; // 2^41
    // Excel can truncate an exact 16-digit decimal formula literal at load time.
    private const string Binary64IntegralLimit = "POWER(2,52)";

    private static string BindNonnegativeFloor(LetScope scope, string stem, string magnitude)
    {
        var quotient = scope.Prefix + stem + "q";
        scope.Bind(stem + "q", $"QUOTIENT({magnitude},1)");
        // Use STANDARDIZE to recover a small signed difference when the consumer rounds a quotient upward.
        scope.Bind(stem + "floor", $"{quotient}+MIN(0,SIGN(STANDARDIZE({magnitude},{quotient},1)))");
        return scope.Prefix + stem + "floor";
    }

    private static string RoundAcrossInteger(string magnitude, string floor, string scale)
        => $"IF(SIGN(STANDARDIZE({magnitude}*{scale},({floor}+1)*{scale}-0.5,1))>=0,1,0)";

    private static string BindApproximateNonnegativeFloor(LetScope scope, string stem, string value, string boundary)
    {
        var prefix = scope.Prefix + stem;
        var magnitude = prefix + "arg";
        scope.Bind(stem + "arg", $"ABS({value})");
        var (bounded, floor, scale, skipApproximation) = BindIntegerApproximation(scope, stem, magnitude, boundary);
        var crossed = RoundAcrossInteger(bounded, floor, scale);
        var integral = $"SIGN(STANDARDIZE({magnitude},{boundary},1))>=0";
        scope.Bind(stem + "whole", $"IF({integral},{magnitude},{floor}+IF({skipApproximation},0,{crossed}))");
        return prefix + "whole";
    }

    private static (string Bounded, string Floor, string Scale, string Skip) BindIntegerApproximation(
        LetScope scope, string stem, string magnitude, string boundary)
    {
        var prefix = scope.Prefix + stem;
        var bounded = prefix + "b";
        var scale = prefix + "s";
        scope.Bind(stem + "b", $"MIN({magnitude},{boundary})");
        var floor = BindNonnegativeFloor(scope, stem, bounded);
        scope.Bind(stem + "s", $"POWER(10,14-INT(LOG10(MAX(0.1,{floor}))))");
        return (bounded, floor, scale, BindSkipDecimalApproximation(scope, stem, magnitude, bounded, floor));
    }

    private static string BindSkipDecimalApproximation(LetScope scope, string stem, string magnitude, string bounded, string floor)
    {
        // Calc skips decimal approximation above 2^41 and for fractions with at most eleven binary places.
        var fraction = scope.Prefix + stem + "frac";
        var dyadic = scope.Prefix + stem + "d";
        scope.Bind(stem + "frac", $"STANDARDIZE({bounded},{floor},1)*2048");
        scope.Bind(stem + "d", $"SIGN(STANDARDIZE({fraction},QUOTIENT({fraction},1),1))=0");
        var aboveApproximation = $"SIGN(STANDARDIZE({magnitude},{DecimalApproximationLimit},1))>0";
        return $"OR({aboveApproximation},{dyadic})";
    }
}
