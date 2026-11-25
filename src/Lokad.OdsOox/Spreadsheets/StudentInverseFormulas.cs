using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompileStudentInverse(LetScope scope, string probability, string degrees, bool oneTail, bool pointwise)
    {
        var count = BindApproximateNonnegativeFloor(scope, "degrees", degrees, Binary64IntegralLimit, pointwise);
        var complement = scope.Bind("complement", $"STANDARDIZE(1,{probability},1)");
        var center = oneTail ? scope.Bind("center", $"STANDARDIZE({probability},0.5,1)") : complement;
        var rawTail = oneTail ? scope.Bind("tail", $"IF(SIGN({center})>0,{complement},{probability})") : probability;
        var twoTail = oneTail ? scope.Bind("twoTail", $"2*{rawTail}") : probability;
        var gap = oneTail ? scope.Bind("gap", $"2*ABS({center})") : complement;

        var result = CompileUnsignedStudentQuantile(scope, count, rawTail, twoTail, gap, oneTail);
        if (oneTail) { result = $"SIGN({center})*({result})"; }
        var invalid = $"(SIGN({degrees})<0)+({count}<1)+(SIGN({probability})<=0)+(SIGN({complement}){(oneTail ? "<=" : "<")}0)";
        return $"IF({invalid},#NUM!,IF(SIGN({gap})=0,0,IFERROR({result},#NUM!)))";
    }

    private static string CompileUnsignedStudentQuantile(LetScope scope, string count, string rawTail,
        string twoTail, string gap, bool oneTail)
    {
        var reciprocal = scope.Bind("reciprocal", $"IF({count}>1E24,0,1/{count})");
        var logNorm = BindStudentLogNormalization(scope, count, reciprocal);
        var cauchy = $"IF({twoTail}<1E-8,(2/PI())/{twoTail},IF({twoTail}>0.5,"
            + $"TAN((PI()/2)*{gap}),1/TAN((PI()/2)*{twoTail})))";
        var twoDegrees = $"(SQRT(2)*{gap})/SQRT({twoTail})/SQRT(2-{twoTail})";
        var tangent = scope.Bind("tangent", $"({gap}/2)*EXP(-{logNorm})");
        var central = $"{tangent}*(1+(1+{reciprocal})*{tangent}^2/6)";

        var normal = scope.Bind("normal", $"-_xlfn.NORM.S.INV({rawTail}{(oneTail ? "" : "/2")})");
        var square = scope.Bind("normalSquare", $"{normal}^2");
        var largeDegrees = $"{normal}*(1+{reciprocal}*((1+{square})/4"
            + $"+{reciprocal}*((5*{square}+16)*{square}+3)/96))";
        var ordinary = $"IF({count}>=1E5,{largeDegrees},_xlfn.T.INV.2T({twoTail},{count}))";

        var leading = scope.Bind("leading", $"(LN({twoTail})-{logNorm}+LN({count})/2-LN(2))*(2/{count})");
        var smallDegrees = RefineSmallBeta();
        var distant = RefineTail();
        return $"IF({count}=1,{cauchy},IF({count}=2,{twoDegrees},IF({gap}<1E-5,{central},"
            + $"IF(({count}<16)*({leading}<-6.16),{smallDegrees},"
            + $"IF(({count}>=16)*({twoTail}<0.0002),{distant},{ordinary})))))";

        string RefineSmallBeta()
        {
            // Solve I_u(d/2,1/2) = twoTail in log u. The derivative reuses the beta series.
            var logU = leading;
            for (var step = 0; step < 2; step++)
            {
                var u = scope.Bind("u", $"EXP({logU})");
                var series = scope.Bind("series", StudentSmallBetaSeries(u, count));
                var error = $"{logU}-{leading}+(2/{count})*LN({series})";
                logU = scope.Bind("logU", $"{logU}-({error})*SQRT(1-{u})*{series}");
            }
            return $"SQRT({count})*EXP(-{logU}/2)*SQRT(1-EXP({logU}))";
        }

        string RefineTail()
        {
            var inverse = scope.Bind("inverse", $"{reciprocal}/(1-{reciprocal})");
            var ratio = scope.Bind("ratio", $"1/(1-{reciprocal})");
            var rule = StudentTailQuadrature;
            var nodes = new string[rule.Length];
            for (var i = 0; i < rule.Length; i++)
            {
                var node = rule[i].Node.ToString("G13", CultureInfo.InvariantCulture);
                nodes[i] = scope.Bind("weightedNode", $"{node}*{StudentTailExponentialRatio(scope, node, inverse)}");
            }

            // In the two-tailed case, take the half in log space. The unhalved p
            // supplies a normal seed even when p/2 is below the normal range.
            var target = scope.Bind("target", $"LN({rawTail}){(oneTail ? "" : "-LN(2)")}");
            var normalSeed = scope.Bind("seed", $"_xlfn.NORM.S.INV({rawTail})");
            var deviance = scope.Bind("deviance", $"{normalSeed}^2/{count}");
            var expMinusOne = $"IF({deviance}<0.001,{deviance}*(1+{deviance}*(1/2+{deviance}*(1/6"
                + $"+{deviance}/24))),EXP({deviance})-1)";
            var logX = scope.Bind("start", $"LN({count}*({expMinusOne}))/2");
            for (var step = 0; step < 2; step++)
            {
                var x = scope.Bind("x", $"EXP({logX})");
                var (logDensity, scaled, _) = BindStudentLogDensity(scope, x, count, reciprocal, logNorm);
                var integral = BindStudentTailIntegral(scope, x, inverse, ratio, nodes);
                var fraction = scope.Bind("fraction", $"{x}^2/(1+{scaled}^2)");
                var slope = scope.Bind("slope", $"-(1-{reciprocal})*{fraction}/{integral}");
                var error = $"{logDensity}+LN({ratio}/{x}+{x}*{inverse})+LN({integral})-{target}";
                var change = scope.Bind("change", $"({error})/{slope}");
                logX = scope.Bind("logX", $"{logX}-{change}/(1-{change}*(1-(1+{reciprocal})*{fraction}-{slope})/2)");
            }
            return $"EXP({logX})";
        }
    }
}
