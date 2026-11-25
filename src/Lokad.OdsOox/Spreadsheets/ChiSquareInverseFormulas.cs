using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompileChiSquareInverse(LetScope scope, string probability, string degrees, bool upper, bool pointwise)
    {
        var count = BindApproximateNonnegativeFloor(scope, "degrees", degrees, Binary64IntegralLimit, pointwise);
        var shape = scope.Bind("shape", $"{count}/2");
        var lowerEnd = scope.Bind("lo", $"SIGN({probability})");
        var upperEnd = scope.Bind("hi", $"SIGN(STANDARDIZE({probability},1,1))");
        var complement = scope.Bind("reverse", $"{probability}>0.5");
        var tail = scope.Bind("tail", $"IF({complement},STANDARDIZE(1,{probability},1),{probability})");
        var left = $"_xlfn.CHISQ.INV({tail},{count})";
        var right = $"_xlfn.CHISQ.INV.RT({tail},{count})";
        var native = upper ? $"IF({complement},{left},{right})" : $"IF({complement},{right},{left})";

        var approximate = BindLargeChiSquareQuantile(scope, count, shape, tail, complement, upper);
        var tiny = scope.Bind("tiny", $"{probability}<1E-280");
        var logP = scope.Bind("logp", $"LN({probability})");
        var logGamma = scope.Bind("lg", $"_xlfn.GAMMALN.PRECISE({shape}{(upper ? "" : "+1")})");
        var (useRefinement, refined) = upper ? RefineUpperTail() : RefineLowerTail();
        var interior = $"IF({count}>=16384,{approximate},IF(IFERROR({useRefinement},FALSE()),{refined},{native}))";
        var invalidProbability = upper ? $"({lowerEnd}<=0)+({upperEnd}>0)" : $"({lowerEnd}<0)+({upperEnd}>=0)";
        var zero = upper ? $"{upperEnd}=0" : $"{lowerEnd}=0";
        return $"IF((SIGN({degrees})<0)+({count}<1)+{invalidProbability},#NUM!,IF({zero},0,{interior}))";

        (string Condition, string Result) RefineLowerTail()
        {
            var leading = scope.Bind("lead", $"({logP}+{logGamma})/{shape}");
            var condition = $"{tiny}+({probability}<1E-28)*({leading}-LN({shape})<-1.27)";
            var logY = scope.Bind("start", $"IF({tiny}*({count}>=1024),LN({approximate}/2),{leading}-LN(1-EXP({leading})/{shape}))");
            for (var step = 0; step < 4; step++)
            {
                var y = scope.Bind("y", $"EXP({logY})");
                // DLMF 8.9.1. This factor normalizes the CDF and gives its slope in log coordinates.
                var fraction = "0";
                for (var level = 8; level >= 2; level--)
                {
                    var numerator = $"{LowerGammaFractionCoefficient(shape, level)}*{y}";
                    fraction = $"{numerator}/({shape}+{level.ToString(CultureInfo.InvariantCulture)}+{fraction})";
                }
                var factor = scope.Bind("factor", $"1/(1-{y}/({shape}+1+{fraction}))");
                var residual = $"({shape}*{logY}-{y}-{logGamma}-{logP}+LN({factor}))";
                logY = scope.Bind("next", $"{logY}-{residual}*{factor}/{shape}");
            }
            return (condition, $"EXP({logY}+LN(2))");
        }

        (string Condition, string Result) RefineUpperTail()
        {
            var leading = scope.Bind("lead", $"-{logP}+({shape}-1)*LN(-{logP})-{logGamma}");
            var condition = $"{tiny}+({probability}<1E-24)*({leading}>=64)*({shape}/{leading}<=0.1)";
            var y = scope.Bind("start", $"IF({count}>=1024,{approximate}/2,{leading})");
            for (var step = 0; step < 4; step++)
            {
                // Pair the levels of DLMF 8.9.2. The resulting factor also gives the Newton slope.
                var offset = scope.Bind("offset", $"STANDARDIZE({y},{shape},1)+1");
                var fraction = "0";
                for (var level = 6; level >= 1; level--)
                {
                    var numerator = UpperGammaFractionCoefficient(shape, level);
                    var twice = (2 * level).ToString(CultureInfo.InvariantCulture);
                    fraction = $"{numerator}/({offset}+{twice}+{fraction})";
                }
                var factor = scope.Bind("factor", $"{y}/({offset}+{fraction})");
                var residual = $"(({shape}-1)*LN({y})-{y}-{logGamma}-{logP}+LN({factor}))";
                y = scope.Bind("next", $"{y}+{residual}*{factor}");
            }
            return (condition, $"2*{y}");
        }
    }

    private static string BindLargeChiSquareQuantile(LetScope scope, string count, string shape, string tail, string reverse, bool upper)
    {
        var root = scope.Bind("root", $"SQRT({shape})");
        var z = scope.Bind("z", $"{(upper ? "-" : "")}IF({reverse},-1,1)*_xlfn.NORM.S.INV({tail})");
        var correction = BuildGammaQuantileCorrection(scope, root, z);
        return scope.Bind("estimate", $"{count}+2*({root}*{z}+{correction})");
    }

    private static string LowerGammaFractionCoefficient(string shape, int level)
    {
        if (level == 1) { return "-1"; }
        var half = (level / 2).ToString(CultureInfo.InvariantCulture);
        return level % 2 == 0 ? half : $"-({shape}+{half})";
    }

    private static string UpperGammaFractionCoefficient(string shape, int level)
    {
        var n = level.ToString(CultureInfo.InvariantCulture);
        return $"{n}*({shape}-{n})";
    }

    private static string BuildGammaQuantileCorrection(LetScope scope, string root, string z)
    {
        var square = scope.Bind("z2", $"{z}^2");
        var inverse = scope.Bind("t", $"1/{root}");

        // Invert the standardized gamma density about the normal quantile.
        var first = $"({square}-1)/3";
        var second = $"{z}*({square}-7)/36";
        var third = $"(16-{square}*(3*{square}+7))/810";
        var fourth = $"{z}*(({square}/4320+8/1215)*{square}-433/38880)";
        var fifth = $"(({square}/17010-1/840)*{square}-923/204120)*{square}+184/25515";
        var sixth = $"{z}*(((-139/5443200*{square}-1451/48988800)*{square}+289517/146966400)*{square}+289717/146966400)";
        var seventh = $"(((1/204120*{square}+769/9185400)*{square}-151/874800)*{square}-104989/55112400)*{square}+2248/3444525";
        return $"{first}+{inverse}*({second}+{inverse}*({third}+{inverse}*({fourth}"
            + $"+{inverse}*({fifth}+{inverse}*({sixth}+{inverse}*({seventh}))))))";
    }
}
