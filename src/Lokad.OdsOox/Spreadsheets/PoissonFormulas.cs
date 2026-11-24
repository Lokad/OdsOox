using System.Globalization;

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

        // Expand 2 (u - log(1 + u)) / u^2 to retain the deviance near the mean.
        Span<double> devianceTerms = stackalloc double[22];
        for (var i = 0; i < devianceTerms.Length; i++)
        { devianceTerms[i] = (i % 2 == 0 ? 2.0 : -2.0) / (i + 2); }
        var factor = scope.Bind("factor", $"IF({small},{Polynomial(u, devianceTerms)},0)");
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
            var square = scope.Bind("inv2", $"{inverse}^2");
            var stirling = $"{inverse}*(1/12+{square}*(-1/360+{square}*(1/1260+{square}*(-1/1680+{square}/1188))))";
            return $"IF({k}<32,EXP({k}*LN({mean})-{mean}-GAMMALN({k}+1)),EXP(-{deviance}-{logScale}-{stirling}))";
        }

        string Cumulative()
        {
            // The Poisson CDF is Q(k+1, mean). Expand its correction near the
            // removable singularity at u = 0 (DLMF 8.12.4 and 8.12.7–8.12.10).
            ReadOnlySpan<double> constantTerms =
            [
                -0.33333333333333331, 0.083333333333333329, -0.042592592592592592, 0.027237654320987653,
                -0.019477513227513229, 0.01489620076425632, -0.011915478640015678, 0.0098422305200372324,
                -0.0083280935121802322, 0.0071803483850698593, -0.0062844192721012142, 0.0055682526178851138,
                -0.0049844456844156584,
            ];
            ReadOnlySpan<double> linearTerms =
            [
                -0.0018518518518518519, -0.003472222222222222, 0.0038029100529100527, -0.003429049088771311,
                0.0029881319811875368, -0.0025972581998334313, 0.0022708655428187751, -0.002001612631813119,
                0.0017789427446165951, -0.0015934139242758903,
            ];
            ReadOnlySpan<double> quadraticTerms =
            [
                0.0041335978835978834, -0.0026813271604938273, 0.0016653806584362139, -0.0010337630744170097,
                0.00063890225774549335, -0.00038609516577918284,
            ];
            var eta = scope.Bind("eta", $"IF({small},{u}*SQRT({factor}),SIGN({u})*SQRT(2*{deviance}/{a}))");
            var z = scope.Bind("z", $"IF({small},{scaled}*SQRT({factor}),SIGN({u})*SQRT(2*{deviance}))");
            var c0 = scope.Bind("c00", $"IF({small},{Polynomial(u, constantTerms)},1/{u}-1/{eta})");
            var c1 = scope.Bind("c01", $"IF({small},{Polynomial(u, linearTerms)},1/{eta}^3-1/{u}^3-1/{u}^2-1/(12*{u}))");
            var farC2 = $"-3/{eta}^5+(1+{u})*(3/{u}^5+2/{u}^4+1/(12*{u}^3))+1/(288*{u})";
            var c2 = scope.Bind("c02", $"IF({small},{Polynomial(u, quadraticTerms)},{farC2})");
            var correction = $"EXP(-{deviance}-{logScale})*({c0}+{inverse}*({c1}+{inverse}*{c2}))";
            return $"IF({shape}<1024,_xlfn.CHISQ.DIST.RT(2*{mean},2*{shape}),_xlfn.ERFC.PRECISE({z}/SQRT(2))/2+{correction})";
        }

        static string Polynomial(string argument, ReadOnlySpan<double> terms)
        {
            var expression = terms[^1].ToString("R", CultureInfo.InvariantCulture);
            for (var i = terms.Length - 2; i >= 0; i--)
            {
                var term = terms[i].ToString("R", CultureInfo.InvariantCulture);
                var sign = terms[i] < 0 ? "" : "+";
                expression = $"({expression}*{argument}{sign}{term})";
            }
            return expression;
        }
    }
}
