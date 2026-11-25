namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static (string Endpoint, string AtMode) BindBetaQuantileNormalization(LetScope scope, string smaller,
        string larger, string ratio, string logRatio, string logOnePlusRatio, bool pointwise)
    {
        var halfMass = scope.Bind("halfLogMode", $"(LN({smaller})-{logOnePlusRatio})/2");
        var shapeMass = scope.Bind("shapeMass", $"{logRatio}-(1+{ratio})"
            + $"*IF({ratio}<1E-6,1-{ratio}/2,{logOnePlusRatio}/{ratio})");
        var inverseSmall = scope.Bind("inverseSmallShape", $"1/IF({smaller}<32,32,{smaller})");
        var inverseLarge = scope.Bind("inverseLargeShape", $"{inverseSmall}*{ratio}");
        var inverseTotal = scope.Bind("inverseShapeSum", $"{inverseLarge}/(1+{ratio})");
        var stirling = scope.Bind("stirlingBalance", $"{halfMass}+0.9189385332046727"
            + $"+{Remainder(inverseSmall)}+{Remainder(inverseLarge)}-{Remainder(inverseTotal)}");

        // One divided difference of Spouge's approximation for ln Γ(1+x).
        // Evaluate the native log gamma at 1 + s away from its root at one.
        var small = scope.Bind("smallStep", $"IF({smaller}<32,{smaller},1)");
        var gamma = $"IF({small}<0.005,-0.5772156649015329+{small}*(0.8224670334241132"
            + $"-{small}*(0.4006856343865314-{small}*(0.2705808084277845-{small}*0.207385551028674))),"
            + $"_xlfn.GAMMALN.PRECISE(1+{small})/{small})";
        var difference = BindLogGammaDifference(scope, small, larger, pointwise);
        var endpoint = scope.Bind("normalization", $"IF({smaller}<32,({gamma})-({difference}),{shapeMass}+{stirling}/{smaller})");
        var mode = $"2*{halfMass}+IF({smaller}<32,{smaller}*({shapeMass}-{endpoint}),-{stirling})";
        return (endpoint, mode);

        static string Remainder(string inverse)
            => $"{inverse}*(1/12+{inverse}*{inverse}*(-1/360+{inverse}*{inverse}/1260))";
    }

    private static string BindLogGammaDifference(LetScope scope, string smaller, string larger, bool pointwise)
    {
        var orders = scope.Bind("orders", "{1,2,3,4,5,6,7,8,9}");
        const string coefficients = "{24309.251782726151,-67451.379426221014,71084.756108390429,-35575.008897738517,8642.237304918046,-931.80842723232831,35.224035078864972,-0.26538929138395834,6.7417704078845365E-05}";
        const string ones = "TRANSPOSE({1,1,1,1,1,1,1,1,1})";
        string? columns = null;
        if (pointwise)
        {
            var grid = scope.Bind("grid", $"0*{smaller}+0*{larger}");
            columns = $"COLUMNS({grid})";
            smaller = scope.Bind("stepColumn", $"_xlfn.TOCOL({smaller}+{grid})");
            larger = scope.Bind("shapeColumn", $"_xlfn.TOCOL({larger}+{grid})");
        }

        var reciprocals = scope.Bind("reciprocals", $"{coefficients}/({larger}+{orders})");
        var total = $"(2.5066282746310007+{Sum(reciprocals)})";
        var derivation = Sum($"{reciprocals}/({larger}+{smaller}+{orders})");
        var slope = scope.Bind("coefficientSlope", $"IF({larger}>1E150,0,-{derivation}/{total})");
        var weighted = scope.Bind("weightedSlope", $"{smaller}*{slope}");
        var scale = scope.Bind("scale", $"{larger}+10");
        var step = scope.Bind("step", $"{smaller}/{scale}");
        var result = $"LN({scale})+(1+({smaller}-9.5)/{scale})*{LogOnePlusRatio(step, step)}"
            + $"-1+{slope}*{LogOnePlusRatio(weighted, $"ABS({weighted})")}";
        return columns is null ? result : $"_xlfn.WRAPROWS({result},{columns})";

        string Sum(string values) => pointwise ? $"MMULT({values},{ones})" : $"SUMPRODUCT({values})";

        // The argument is a bounded shape step or a ratio of two positive Spouge sums minus one.
        static string LogOnePlusRatio(string value, string magnitude)
            => $"IF({magnitude}<1E-6,1-{value}/2,2*ATANH({value}/(2+{value}))/{value})";
    }

    private static string BindBetaEndpointLogSeed(LetScope scope, string shape, string smaller, string logShapeSum,
        string shapeAdjustment, string logProbability, string normalizer)
    {
        var scaledProbability = scope.Bind("scaledProbability", $"{logProbability}+{logShapeSum}-{shapeAdjustment}");
        return scope.Bind("endpointSeed", $"IFERROR({scaledProbability}/{shape},4096*SIGN({scaledProbability}))"
            + $"+({smaller}/{shape})*{normalizer}");
    }

    private static string BindBetaEndpointLogQuantile(LetScope scope, string shape, string other, string seed)
    {
        var x = scope.Bind("quantile", $"EXP({seed})");
        var v = scope.Bind("firstTerm", $"IF({seed}<-708,{x}-EXP(LN({other})+{seed}),(1-{other})*{x})");
        var second = scope.Bind("secondTerm", $"{v}*({v}+{x})/2");
        var a = scope.Bind("firstRatio", $"{v}/({shape}+1)");
        var b = scope.Bind("secondRatio", $"{second}/({shape}+2)");
        var c = scope.Bind("thirdRatio", $"{second}*({v}+2*{x})/3/({shape}+3)");
        var correction = scope.Bind("endpointSeries", $"{a}+{b}+{c}");
        var weighted = scope.Bind("weightedSeries", $"{shape}*{correction}");
        var value = scope.Bind("seriesMass", $"1+{weighted}");
        // One Halley step on the logarithm of the normalized series. The first
        // series term gives the curvature to the order needed at this cutoff.
        var slope = scope.Bind("seriesSlope", $"{value}+{a}+2*{b}+3*{c}");
        var step = scope.Bind("seriesStep", $"{correction}*(1-{weighted}*(0.5-{weighted}*(1/3-{weighted}/4)))*{value}");
        return $"{seed}-{step}/({slope}-{step}*{a}/(2*{slope}))";
    }
}
