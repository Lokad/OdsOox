namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DecimalApproximationLimit = "2199023255552"; // 2^41
    // Excel can truncate an exact 16-digit decimal formula literal at load time.
    private const string Binary64IntegralLimit = "POWER(2,52)";

    private static string ParityResidual(string value) => $"STANDARDIZE({value},2*QUOTIENT({value}/2,1),1)";

    private static string BindNonnegativeFloor(LetScope scope, string stem, string magnitude)
        => BindNonnegativeFloor(scope, stem, magnitude, pointwise: false);

    private static string BindNonnegativeFloor(LetScope scope, string stem, string magnitude, bool pointwise)
    {
        var quotient = scope.Bind(stem + "q", $"QUOTIENT({magnitude},1)");
        // Use STANDARDIZE to recover a small signed difference when the consumer rounds a quotient upward.
        var difference = $"SIGN(STANDARDIZE({magnitude},{quotient},1))";
        var floor = stem + (pointwise ? "f" : "floor");
        return scope.Bind(floor, pointwise ? $"{quotient}-({difference}<0)" : $"{quotient}+MIN(0,{difference})");
    }

    private static string RoundAcrossInteger(string magnitude, string floor, string scale)
        => $"IF(SIGN(STANDARDIZE({magnitude}*{scale},({floor}+1)*{scale}-0.5,1))>=0,1,0)";

    private static string BindApproximateNonnegativeFloor(LetScope scope, string stem, string value, string boundary)
        => BindApproximateNonnegativeFloor(scope, stem, value, boundary, pointwise: false);

    private static string BindApproximateNonnegativeFloor(LetScope scope, string stem, string value, string boundary, bool pointwise)
    {
        var magnitude = scope.Bind(stem + "arg", $"ABS({value})");
        return BindApproximateFloorOfMagnitude(scope, stem, magnitude, boundary, pointwise);
    }

    private static string BindApproximateFloorOfMagnitude(LetScope scope, string stem, string magnitude, string boundary, bool pointwise)
    {
        var (bounded, floor, scale, skipApproximation) = BindIntegerApproximation(scope, stem, magnitude, boundary, pointwise);
        var crossed = RoundAcrossInteger(bounded, floor, scale);
        var integral = $"SIGN(STANDARDIZE({magnitude},{boundary},1))>=0";
        return scope.Bind(stem + "whole", $"IF({integral},{magnitude},{floor}+IF({skipApproximation},0,{crossed}))");
    }

    // The caller has already bounded the magnitude below the decimal approximation limit.
    private static string BindApproximateFloorOfBoundedMagnitude(LetScope scope, string stem, string magnitude)
        => BindApproximateFloorOfBoundedMagnitude(scope, stem, magnitude, BindNonnegativeFloor(scope, stem, magnitude));

    private static string BindApproximateFloorOfBoundedMagnitude(LetScope scope, string stem, string magnitude, string floor)
    {
        var scale = BindIntegerScale(scope, stem, floor, pointwise: false);
        var dyadic = BindDyadicFraction(scope, stem, magnitude, floor, pointwise: false);
        return scope.Bind(stem + "whole", $"{floor}+IF({dyadic},0,{RoundAcrossInteger(magnitude, floor, scale)})");
    }

    private static string BindApproximateSignedFloor(LetScope scope, string stem, string value, bool pointwise)
    {
        var magnitude = scope.Bind(stem + "arg", $"ABS({value})");
        var (bounded, floor, scale, skip) = BindIntegerApproximation(scope, stem, magnitude, Binary64IntegralLimit, pointwise);
        var upward = RoundAcrossInteger(bounded, floor, scale);
        // A negative operand floors toward the negative of the magnitude's ceiling.
        var fractional = $"SIGN(STANDARDIZE({bounded},{floor},1))";
        var ceilingStep = $"IF(({skip})+({floor}=0),{fractional},--(SIGN(STANDARDIZE({bounded}*{scale},{floor}*{scale}+0.5,1))>=0))";
        var rounded = $"IF(SIGN({value})<0,-({floor}+{ceilingStep}),{floor}+IF({skip},0,{upward}))";
        return scope.Bind(stem + "whole", $"IF(SIGN(STANDARDIZE({magnitude},{Binary64IntegralLimit},1))>=0,{value},{rounded})");
    }

    private static (string Bounded, string Floor, string Scale, string Skip) BindIntegerApproximation(
        LetScope scope, string stem, string magnitude, string boundary, bool pointwise)
    {
        var bounded = scope.Bind(stem + "b", pointwise
            ? $"IF(SIGN(STANDARDIZE({magnitude},{boundary},1))<0,{magnitude},{boundary})"
            : $"MIN({magnitude},{boundary})");
        var floor = BindNonnegativeFloor(scope, stem, bounded, pointwise);
        var scale = BindIntegerScale(scope, stem, floor, pointwise);
        return (bounded, floor, scale, BindSkipDecimalApproximation(scope, stem, magnitude, bounded, floor, pointwise));
    }

    private static string BindIntegerScale(LetScope scope, string stem, string floor, bool pointwise)
    {
        var positive = pointwise ? $"IF({floor}<0.1,0.1,{floor})" : $"MAX(0.1,{floor})";
        return scope.Bind(stem + "s", $"POWER(10,14-INT(LOG10({positive})))");
    }

    private static string BindSkipDecimalApproximation(LetScope scope, string stem, string magnitude, string bounded, string floor,
        bool pointwise)
    {
        // Calc skips decimal approximation above 2^41 and for fractions with at most eleven binary places.
        var dyadic = BindDyadicFraction(scope, stem, bounded, floor, pointwise);
        var aboveApproximation = $"SIGN(STANDARDIZE({magnitude},{DecimalApproximationLimit},1))>0";
        return pointwise ? $"({aboveApproximation})+{dyadic}" : $"OR({aboveApproximation},{dyadic})";
    }

    private static string BindDyadicFraction(LetScope scope, string stem, string bounded, string floor, bool pointwise)
    {
        var fractionName = stem + (pointwise ? "c" : "frac");
        var fraction = scope.Bind(fractionName, $"STANDARDIZE({bounded},{floor},1)*2048");
        return scope.Bind(stem + "d", $"SIGN(STANDARDIZE({fraction},QUOTIENT({fraction},1),1))=0");
    }
}
