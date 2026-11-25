namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindPeriodCount(LetScope scope, string rate, string payment, string present, string future, string advance)
    {
        var basis = scope.Bind("base", Add("1", rate));
        var rateScale = scope.Bind("rs", $"IF({rate}>=1,POWER(2,-{Binary64ScaleExponent(rate)}),1)");
        var scaledRate = scope.Bind("r", $"{rate}*{rateScale}");
        var (rateHigh, rateLow) = BindSignificandParts(scope, "r", scaledRate);

        // Growth is (payment + rate * (advancePayment - future)) /
        // (payment + rate * (advancePayment + present)). Use a separate power
        // of two on each side so a large balance doesn't erase the smaller side.
        var denominator = Compound("d", present);
        var numerator = Compound("n", "-" + future);
        var exponentDifference = scope.Bind("ed", $"{numerator.Exponent}-{denominator.Exponent}");
        var den = denominator.Value;
        var num = numerator.Value;
        var logRatio = scope.Bind("lr", $"IF(ABS({rate})<1E-4,{LogOnePlusRatioSeries(rate)},LN({basis})/{rate})");
        var log = scope.Bind("log", $"IF(ABS({rate})<1E-4,{rate}*{logRatio},LN({basis}))");

        var scaledTotal = scope.Bind("tot", Add($"{present}/{denominator.Scale}", $"{future}/{denominator.Scale}"));
        var step = scope.Bind("step", $"-{scaledTotal}/{den}");
        var increment = scope.Bind("inc", $"{scaledRate}*{step}");
        // Around growth = 1, use the change in the ratio directly. Cancel the
        // rate before forming a product that could round all the way to zero.
        var nearOne = $"{step}*({LogOnePlusRatioSeries(increment)})*IF({rate}>=1,{scaledRate}/{log},1/{logRatio})";
        var logGrowth = $"IFERROR(LN({num}/{den}),LN(ABS({num}))-LN(ABS({den})))+{exponentDifference}*LN(2)";
        var compound = $"IF(OR({num}=0,{den}=0,SIGN({num})<>SIGN({den})),#NUM!,"
            + $"IF(IFERROR(ABS({increment})<1E-4,FALSE()),{nearOne},({logGrowth})/{log}))";

        // Equal and opposite balances already meet the target at period zero.
        var balanced = $"IFERROR(SIGN({Add(present, future)})=0,FALSE())";
        var flatScale = scope.Bind("fs", $"MAX(ABS({present}),ABS({future}),ABS({payment}))");
        var flat = $"-({Add($"{present}/{flatScale}", $"{future}/{flatScale}")})/({payment}/{flatScale})";
        return $"IF({balanced},0,IF({rate}=0,{flat},IF({basis}<=0,#NUM!,{compound})))";

        (string Value, string Exponent, string Scale) Compound(string stem, string balance)
        {
            var magnitude = scope.Bind(stem + "mag", $"MAX(ABS({payment}),ABS({balance}))");
            var exponent = scope.Bind(stem + "e", $"IF({magnitude}=0,0,{Binary64ScaleExponent(magnitude)})");
            var scale = scope.Bind(stem + "s", $"POWER(2,{exponent})");
            var scaledPayment = scope.Bind(stem + "p", $"{payment}/{scale}");
            var scaledBalance = scope.Bind(stem + "b", $"{balance}/{scale}");
            var advancePayment = scope.Bind(stem + "a", $"IF({advance}=0,0,{scaledPayment})");

            // Retain the rounding remainder of the sum and of its product with
            // the scaled rate. The leading payment can cancel either product.
            var adjusted = scope.Bind(stem + "sum", Add(advancePayment, scaledBalance));
            var sumError = BindSumRemainder(scope, stem, advancePayment, scaledBalance, adjusted);
            var (high, low) = BindSignificandParts(scope, stem, adjusted);
            var product = scope.Bind(stem + "prod", $"{scaledRate}*{adjusted}");
            var cross = Add(Add(Subtract($"{rateHigh}*{high}", product), $"{rateHigh}*{low}"), $"{rateLow}*{high}");
            var productError = Add(cross, $"{rateLow}*{low}");
            var leading = Add($"{scaledPayment}*{rateScale}", product);
            var sum = Add(Add(leading, productError), $"{scaledRate}*{sumError}");
            return (scope.Bind(stem + "out", sum), exponent, scale);
        }

        static string Add(string x, string y) => Subtract(x, $"-({y})");
        static string Subtract(string x, string y) => $"STANDARDIZE({x},{y},1)";
    }

    private static string Binary64ScaleExponent(string positive) => $"MAX(-1022,MIN(1023,INT(LOG({positive},2))))";

    private static string BindSumRemainder(LetScope scope, string stem, string left, string right, string sum)
    {
        var virtualRight = scope.Bind(stem + "tmp", Difference(sum, left));
        var leftError = Difference(left, Difference(sum, virtualRight));
        var rightError = Difference(right, virtualRight);
        return scope.Bind(stem + "se", Difference(leftError, $"-({rightError})"));

        static string Difference(string x, string y) => $"STANDARDIZE({x},{y},1)";
    }

    private static (string High, string Low) BindSignificandParts(LetScope scope, string stem, string value)
        => BindSignificandParts(scope, stem, value, guarded: true);

    private static (string High, string Low) BindSignificandParts(LetScope scope, string stem, string value, bool guarded)
    {
        // 2^27+1 splits a binary64 significand for the product remainder.
        var expanded = scope.Bind(stem + "split", $"134217729*{value}");
        var high = scope.Bind(stem + "hi", guarded ? $"STANDARDIZE({expanded},STANDARDIZE({expanded},{value},1),1)"
            : $"{expanded}-({expanded}-{value})");
        return (high, scope.Bind(stem + "lo", $"STANDARDIZE({value},{high},1)"));
    }
}
