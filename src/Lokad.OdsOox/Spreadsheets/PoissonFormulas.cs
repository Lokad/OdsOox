namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompilePoisson(LetScope scope, string count, string mean, string cumulative, bool pointwise)
    {
        var k = BindApproximateNonnegativeFloor(scope, "count", count, Binary64IntegralLimit, pointwise);
        var offset = cumulative is "0" or "1" ? cumulative : scope.Bind("offset", $"--({cumulative}<>0)");
        var shape = scope.Bind("shape", $"({k}+{offset})");
        // Keep the unit offset in the cumulative shape even when k + 1 rounds to k.
        var gap = scope.Bind("gap", $"STANDARDIZE(STANDARDIZE({mean},{k},1),{offset},1)");

        // The deviance is at least gap^2 / (2 max(shape, mean)). At this distance,
        // a mass or lower tail rounds to zero even where subnormal values survive.
        var distant = scope.Bind("far", $"ABS({gap})/SQRT(IF({shape}>{mean},{shape},{mean}))>40");
        var useProbability = scope.Bind("valid", $"({k}>0)*({mean}>0)*(1-{distant})");
        var a = scope.Bind("a", $"IF({useProbability},{shape},1)");
        var b = scope.Bind("b", $"IF({useProbability},{mean},1)");
        var delta = scope.Bind("delta", $"IF({useProbability},{gap},0)");
        var u = scope.Bind("u", $"IF(ABS({delta})<1E-16*{a},0,{delta}/{a})");
        var scaled = scope.Bind("scaled", $"{delta}/SQRT({a})");
        var small = scope.Bind("small", $"ABS({u})<0.125");

        var factor = BindGammaDevianceFactor(scope, u, small);
        var logRatio = $"IF(ABS({u})<0.5,LN({b}/{a}),LN({b})-LN({a}))";
        var regular = $"{delta}-{a}*{logRatio}";
        var nearby = $"IF(ABS({scaled})<1E-150,0,({scaled}/2)*{scaled}*{factor})";
        var deviance = scope.Bind("dev", $"IF({small},{nearby},{regular})");
        var logScale = scope.Bind("logscale", $"LN(2*PI())/2+LN({a})/2");
        var inverse = scope.Bind("inv", $"IF({a}>=1E15,0,1/{a})");

        var probability = cumulative switch
        {
            "0" => Mass(),
            "1" => Cumulative(),
            _ => $"IF({offset},{Cumulative()},{Mass()})"
        };
        var rounded = $"--({offset}*(SIGN({gap})<0))";
        return $"IF((SIGN({count})<0)+(SIGN({mean})<=0),#NUM!,IF({k}=0,EXP(-{mean}),"
            + $"IF({distant},{rounded},{probability})))";

        string Mass()
        {
            var stirling = BindGammaStirlingCorrection(scope, inverse);
            return $"IF({k}<32,EXP({k}*LN({mean})-{mean}-GAMMALN({k}+1)),EXP(-{deviance}-{logScale}-{stirling}))";
        }

        string Cumulative()
        {
            var tail = BindAsymptoticGammaTail(scope, a, u, scaled, small, factor, deviance, logScale, inverse, false);
            return $"IF({shape}<1024,_xlfn.CHISQ.DIST.RT(2*{mean},2*{shape}),{tail})";
        }
    }
}
