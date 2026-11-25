using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompileGammaInverse(LetScope scope, string probability, string shape, string scale)
    {
        var q = scope.Bind("complement", $"STANDARDIZE(1,{probability},1)");
        var upper = scope.Bind("upper", $"{probability}>0.5");
        var tail = scope.Bind("tail", $"IF({upper},{q},{probability})");
        var logTail = scope.Bind("logTail", $"LN({tail})");
        var logP = scope.Bind("logP", $"IF({probability}>0.875,-2*ATANH({q}/(2-{q})),LN({probability}))");
        var logScale = scope.Bind("logScale", $"LN({scale})");

        // Expand log Gamma(1+a)/a about a = 0. Adding a to one can lose a.
        var norm = scope.Bind("norm", $"IF({shape}<0.001,{Polynomial(shape,
            [-0.5772156649015329, 0.8224670334241132, -0.4006856343865314, 0.2705808084277845,
                -0.207385551028674, 0.1695571769974082])},_xlfn.GAMMALN.PRECISE(1+{shape})/{shape})");
        var logPOverShape = scope.Bind("scaledP", $"IFERROR({logP}/{shape},-1E100)");
        var leading = scope.Bind("leading", $"{logPOverShape}+{norm}");
        var root = scope.Bind("root", $"SQRT({shape})");
        var z = scope.Bind("z", $"IF({upper},-1,1)*_xlfn.NORM.S.INV({tail})");
        var correction = BuildGammaQuantileCorrection(scope, root, z);
        var estimate = scope.Bind("estimate", $"{shape}+{root}*{z}+{correction}");

        var smallRatio = scope.Bind("ratio", $"IFERROR({q}/{shape},1E100)");
        var logRatio = scope.Bind("logRatio", $"LN({shape})-LN({q})");
        var rightSeed = scope.Bind("rightSeed", $"{logRatio}-LN(IF({logRatio}>1,{logRatio},1))");
        // At small shapes this ratio selects roots near zero, where the upper fraction
        // converges slowly and the lower series needs only a few terms.
        var origin = $"({upper})*({shape}<0.01)*({smallRatio}>=0.0045)";
        var refine = $"IF({upper},{q}<1E-8,({probability}<1E-280)+({probability}<1E-12)*({leading}-LN({shape})<-1.27))";

        var originQuantile = QuantileNearOrigin();
        var tailQuantile = RefineTail();
        var resolvedLog = scope.Bind("resolved", $"IF({leading}<-28,{leading},IF({origin},{originQuantile},{tailQuantile}))");
        var native = $"IFERROR(_xlfn.GAMMA.INV({probability},{shape},{scale}),_xlfn.GAMMA.INV({probability},{shape},1)*{scale})";
        var interior = $"IF({shape}>=8192,{estimate}*{scale},"
            + $"IF(IFERROR(({leading}<-28)+({origin})+({refine}),FALSE()),{Rescale(resolvedLog)},{native}))";
        var exponential = $"IF({probability}<0.001,{probability}*(1+{probability}*(1/2+{probability}*(1/3+{probability}*(1/4+{probability}/5)))),"
            + $"IF({probability}<0.125,2*ATANH({probability}/(2-{probability})),-LN({q})))*{scale}";
        var invalid = $"(SIGN({probability})<0)+(SIGN({q})<=0)+(SIGN({shape})<=0)+(SIGN({scale})<=0)";
        return $"IF({invalid},#NUM!,IF(SIGN({probability})=0,0,"
            + $"IFERROR(IF(SIGN(STANDARDIZE({shape},1,1))=0,{exponential},{interior}),#NUM!)))";

        string Rescale(string logY)
        {
            // Delay exponentiation when the unit-scale quantile could underflow.
            return $"IF({logY}<-690,EXP({logY}+{logScale}),EXP({logY})*{scale})";
        }

        string RefineTail()
        {
            const int levels = 12;
            var coefficients = new string[levels];
            for (var level = 1; level <= levels; level++)
            {
                coefficients[level - 1] = scope.Bind("numerator",
                    $"IF({upper},{UpperGammaFractionCoefficient(shape, level)},{LowerGammaFractionCoefficient(shape, level)})");
            }
            var gammaLog = scope.Bind("lg", $"IF({upper},_xlfn.GAMMALN.PRECISE({shape}),{shape}*{norm})");
            var spacing = scope.Bind("spacing", $"1+{upper}");
            var logY = scope.Bind("start", $"IF({shape}>=IF({upper},32,512),LN({estimate}),"
                + $"IF({upper},LN(IF({shape}<0.01,{rightSeed},-{logTail}+({shape}-1)*LN(-{logTail})-{gammaLog})),"
                + $"{leading}-LN(1-EXP({leading})/{shape})))");

            for (var step = 0; step < 3; step++)
            {
                var y = scope.Bind("y", $"EXP({logY})");
                var divisor = scope.Bind("divisor", $"IF({upper},1,SQRT({y}))");
                var offset = scope.Bind("offset", $"IF({upper},STANDARDIZE({y},{shape},1)+1,{shape}/{divisor})");
                var stride = scope.Bind("stride", $"{spacing}/{divisor}");
                // DLMF 8.9.1 and the paired levels of 8.9.2. Shorter fractions bring the
                // seed close enough for the final refinement within the worksheet length limit.
                var depth = step switch { 0 => 6, 1 => 8, _ => levels };
                var fraction = "0";
                for (var level = depth; level >= 1; level--)
                {
                    var index = level.ToString(CultureInfo.InvariantCulture);
                    fraction = $"{coefficients[level - 1]}/({offset}+{index}*{stride}+{fraction})";
                }
                var factor = scope.Bind("factor", $"IF({upper},{y},1)/(IF({upper},{offset},1)+{divisor}*({fraction}))");
                var residual = $"(({shape}-{upper})*{logY}-{y}-{gammaLog}-{logTail}+LN({factor}))";
                var slope = scope.Bind("slope", $"IF({upper},-{y},{shape})/{factor}");
                var delta = scope.Bind("step", $"{residual}/{slope}");
                logY = scope.Bind("next", $"{logY}-{delta}/(1-{delta}*({shape}-{y}-{slope})/2)");
            }
            return logY;
        }

        string QuantileNearOrigin()
        {
            const int terms = 24;
            var coefficients = new string[terms];
            for (var term = 1; term <= terms; term++)
            {
                var index = term.ToString(CultureInfo.InvariantCulture);
                var coefficient = $"1/FACT({index})/({shape}+{index})";
                coefficients[term - 1] = term <= 12 ? scope.Bind("coefficient", coefficient) : coefficient;
            }

            var logY = scope.Bind("start", $"IF({rightSeed}>EXP({leading}),LN({rightSeed}),{leading})");
            for (var step = 0; step < 3; step++)
            {
                var y = scope.Bind("y", $"EXP({logY})");
                var count = step switch { 0 => 8, 1 => 16, _ => terms };
                var series = coefficients[count - 1];
                for (var term = count - 2; term >= 0; term--)
                { series = $"({coefficients[term]}-{y}*{series})"; }

                // Retain the small difference from one in the normalized lower gamma series.
                var delta = scope.Bind("delta", $"-{shape}*{y}*{series}");
                var logarithm = scope.Bind("logarithm", $"2*ATANH({delta}/(2+{delta}))");
                var slope = scope.Bind("inverseSlope", $"EXP({y}+{logarithm})");
                var increment = scope.Bind("step", $"({logY}-{leading}+{logarithm}/{shape})*{slope}");
                var update = $"{logY}-{increment}/(1-{increment}*({shape}-{y}-{shape}/{slope})/2)";
                logY = scope.Bind("next", step == 0 ? $"IF({y}<1.4,{update},{logY})" : update);
            }
            return logY;
        }
    }
}
