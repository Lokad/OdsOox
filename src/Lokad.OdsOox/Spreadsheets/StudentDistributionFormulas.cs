using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompileStudentDistribution(LetScope scope, string function, string value, string degrees,
        string selector, bool pointwise)
    {
        var count = BindApproximateNonnegativeFloor(scope, "degrees", degrees, Binary64IntegralLimit, pointwise);
        var magnitude = scope.Bind("magnitude", $"ABS({value})");
        // These corrections are below binary64 precision at the normal limit.
        var reciprocal = scope.Bind("reciprocal", $"IF({count}>1E24,0,1/{count})");
        var logNorm = BindStudentLogNormalization(scope, count, reciprocal);
        var (logDensity, scaled, logBase) = BindStudentLogDensity(scope, magnitude, count, reciprocal, logNorm);
        var invalid = $"(SIGN({degrees})<0)+({count}<1)";
        var legacy = function == "LEGACY.TDIST";
        var two = function == "COM.MICROSOFT.T.DIST.2T";
        var multiplier = two ? "1" : "0.5";
        if (legacy)
        {
            var mode = BindApproximateNonnegativeFloor(scope, "mode", selector, "4", pointwise);
            multiplier = scope.Bind("multiplier", $"{mode}/2");
            invalid += $"+(SIGN({selector})<0)+({mode}<1)+({mode}>2)";
        }
        if (legacy || two) { invalid += $"+(SIGN({value})<0)"; }

        var tail = scope.Bind("tail", Tail());
        var result = function switch
        {
            "COM.MICROSOFT.T.DIST" => $"IF(SIGN({selector})=0,IFERROR(EXP({logDensity}),0),IF(SIGN({value})<0,{tail},1-{tail}))",
            "COM.MICROSOFT.T.DIST.RT" => $"IF(SIGN({value})<0,1-{tail},{tail})",
            _ => tail
        };
        return $"IF({invalid},#NUM!,{result})";

        string Tail()
        {
            var cauchySlope = scope.Bind("cauchy", $"2*{multiplier}/PI()");
            var cauchy = $"IF({magnitude}>1E8,{cauchySlope}/{magnitude},IF({magnitude}>1,"
                + $"{cauchySlope}*ATAN(1/{magnitude}),{multiplier}-{cauchySlope}*ATAN({magnitude})))";
            var root = scope.Bind("twoRoot", $"SQRT(1+(2/{magnitude})/{magnitude})");
            var twoDegrees = $"IF({magnitude}>1,(2*{multiplier}/({root}*(1+{root})))/{magnitude}/{magnitude},"
                + $"{multiplier}*(1-{magnitude}/SQRT(2+{magnitude}^2)))";

            // For small u = d/(d+x²), expand I_u(d/2,1/2) without forming a squared wide input.
            var u = scope.Bind("u", $"EXP(-{logBase})");
            var series = StudentSmallBetaSeries(u, count);
            var beta = $"EXP({logNorm}-LN({count})/2-({count}/2)*{logBase}+LN({series})+LN(2*{multiplier}))";

            var inverse = scope.Bind("inverse", $"{reciprocal}/(1-{reciprocal})");
            var ratio = scope.Bind("ratio", $"1/(1-{reciprocal})");
            var integral = BindStudentTailIntegral(scope, magnitude, inverse, ratio, null);
            var logTail = $"{logDensity}+LN({ratio}/{magnitude}+{magnitude}*{inverse})+LN({integral})+LN(2*{multiplier})";
            var far = $"IFERROR(EXP({logTail}),0)";

            // Invert the first two corrections of the normal quantile expansion near the center.
            var square = scope.Bind("centerSquare", $"{magnitude}*{magnitude}");
            var correction = $"{magnitude}*(1+{reciprocal}*(-(1+{square})/4+{reciprocal}*((13*{square}+8)*{square}+3)/96))";
            var central = $"2*{multiplier}*IF({count}>=1E5,_xlfn.NORM.S.DIST(-({correction}),TRUE()),"
                + $"_xlfn.T.DIST.RT({magnitude},{count}))";
            return $"IF({count}=1,{cauchy},IF({count}=2,{twoDegrees},IF(({count}>=16)*({magnitude}>=4),{far},"
                + $"IF(({count}<16)*({scaled}>22),{beta},{central}))))";
        }
    }

    private static string BindStudentLogNormalization(LetScope scope, string count, string reciprocal)
    {
        var square = scope.Bind("reciprocalSquare", $"{reciprocal}*{reciprocal}");
        // The log gamma ratio expansion retains the normal limit at very large degrees.
        return scope.Bind("logNorm", $"IF({count}<16,_xlfn.GAMMALN.PRECISE(({count}+1)/2)"
            + $"-_xlfn.GAMMALN.PRECISE({count}/2)-(LN({count})+LN(PI()))/2,"
            + $"-LN(2*PI())/2+{reciprocal}*(-1/4+{square}*(1/24+{square}*(-1/20+{square}*17/112))))");
    }

    private static (string Density, string Scaled, string LogBase) BindStudentLogDensity(LetScope scope, string x,
        string count, string reciprocal, string logNorm)
    {
        var scaled = scope.Bind("scaled", $"{x}/SQRT({count})");
        var bounded = scope.Bind("bounded", $"IF({scaled}>1,1/{scaled},{scaled})");
        var square = scope.Bind("square", $"{bounded}*{bounded}");
        var series = LogOnePlusRatioSeries(square);
        var logarithm = scope.Bind("logBase", $"IF({scaled}>1,2*LN({scaled}),0)+"
            + $"IF({square}<1E-4,{square}*({series}),2*ATANH({square}/(2+{square})))");
        // Cancel d before squaring a small ratio so its normal-limit exponent survives underflow.
        var loss = $"IF({scaled}<0.01,({x}/2)*{x}*(1+{reciprocal})*({series}),({count}/2+0.5)*{logarithm})";
        return (scope.Bind("logDensity", $"{logNorm}-{loss}"), scaled, logarithm);
    }

    private static string StudentSmallBetaSeries(string u, string count)
        => $"1+{u}*{count}*(1/(2*({count}+2))+{u}*(3/(8*({count}+4))"
            + $"+{u}*(5/(16*({count}+6))+{u}*35/(128*({count}+8)))))";

    private static readonly (double Node, double Weight)[] StudentTailQuadrature =
    [
        (0.137793470540493, 0.308441115765017), (0.729454549503171, 0.401119929155276),
        (1.80834290174032, 0.21806828761181), (3.4014336978549, 0.0620874560986778),
        (5.5524961400638, 0.0095015169751811), (8.3301527467645, 0.000753008388587538),
        (11.8437858379001, 2.82592334959956e-5), (16.2792578313781, 4.2493139849627e-7),
        (21.9965858119808, 1.83956482397963e-9), (29.9206970122739, 9.91182721960906e-13)
    ];

    private static string StudentTailExponentialRatio(LetScope scope, string node, string inverse)
    {
        var step = scope.Bind("laguerre", $"{node}*{inverse}");
        // exp(t)*sinh(t)/t evaluates (exp(2t)-1)/(2t), with limit one at t=0.
        return $"IFERROR(EXP({step})*SINH({step})/{step},1)";
    }

    private static string BindStudentTailIntegral(LetScope scope, string x, string inverse, string ratio,
        IReadOnlyList<string>? adjustedNodes)
    {
        // Substituting z=(d-1)/2*ln((d+t²)/(d+x²)) factors out the boundary density.
        // Apply Gauss–Laguerre to the remaining e^-z weighted integral. Each node is
        // scalar so an authored range retains its own shape through the sum.
        var rule = StudentTailQuadrature;
        var scale = scope.Bind("kernel", $"2*({inverse}+({ratio}/{x})/{x})");
        var terms = new string[rule.Length];
        for (var i = 0; i < rule.Length; i++)
        {
            var weight = rule[i].Weight.ToString("G13", CultureInfo.InvariantCulture);
            var kernel = adjustedNodes is null ? Kernel(rule[i].Node) : $"{adjustedNodes[i]}*{scale}";
            terms[i] = $"{weight}/SQRT(1+{kernel})";
        }
        return scope.Bind("integral", string.Join('+', terms));

        string Kernel(double abscissa)
        {
            var node = abscissa.ToString("G13", CultureInfo.InvariantCulture);
            return $"{node}*{scale}*{StudentTailExponentialRatio(scope, node, inverse)}";
        }
    }
}
