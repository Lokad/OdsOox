namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindBetaInverseTail(LetScope scope, string a, string b, string logP, string logMode, bool pointwise)
    {
        string? columns = null;
        if (pointwise)
        {
            // All operands already have the shape of the shared solve-tail mask.
            columns = $"COLUMNS({logP})";
            a = Flatten(a);
            b = Flatten(b);
            logP = Flatten(logP);
            logMode = Flatten(logMode);
            string Flatten(string operand) => scope.Bind("column", $"_xlfn.TOCOL({operand})");
        }

        var total = scope.Bind("total", $"{a}+{b}");
        var reversed = scope.Bind("reversed", $"{a}>{b}");
        var smaller = scope.Bind("smaller", $"IF({reversed},{b},{a})");
        var share = scope.Bind("share", $"{smaller}/{total}");
        var series = BindBetaDevianceCoefficients(scope, share, 5);
        var seedProbability = scope.Bind("devianceProbability", $"{logP}-IF({b}<0.25,LN({b}),0)");
        var (start, _) = BindBetaDevianceSeed(scope, a, b, total, reversed, seedProbability, stableExponent: true);
        var y = scope.Bind("start", start);
        var positions = scope.Bind("positions", $"_xlfn.SEQUENCE(1,IF(MIN({logP})<-11,129,1))");
        // Center a narrower log-odds grid on the seed for tiny second shapes.
        var width = $"IF(({b}<0.25)*({y}>10),10,{y})";
        y = scope.Bind("samples", $"{y}+({positions}-65)*{width}/320");

        var even = BindBetaFractionCoefficients(scope, a, b, compact: true);
        var (u, boundary, curvature, drop) = EvaluateSamples(y);
        var scale = BindBetaFractionSlope(scope, a, total, u, boundary, even, even.Length, compact: true);
        var residual = scope.Bind("residual", $"{logMode}-{drop}-LN({scale})-{logP}");
        var change = scope.Bind("probabilityStep", $"{residual}/{scale}");

        // One fifth-order Householder correction after selecting the sample below the root.
        var w = scope.Bind("normalizedSecond", $"{scale}-{boundary}");
        var k = scope.Bind("curvature", curvature);
        var d = scope.Bind("curvatureDifference", $"{scale}*{w}-{k}");
        var z = scope.Bind("scaledSecond", $"{change}*{w}");
        var third = scope.Bind("scaledThird", $"{change}*{change}*({w}*{w}+{d})");
        var fourth = $"({w}+{scale})*{w}*{w}+(3*{w}+{scale})*{d}+{k}*(1-2*{u})";
        var corrected = $"{y}+{change}*(1+{z}+{third}/6)"
            + $"/(1+1.5*{z}+{z}*{z}/4+{third}/3+{change}*{change}*{change}*({fourth})/24)";
        var ones = pointwise ? scope.Bind("ones", $"TRANSPOSE(1+0*{positions})") : null;
        var count = scope.Bind("below", Sum($"--({residual}>0)"));
        var picked = Sum($"IF({positions}={count}+({count}=0),{corrected},0)");
        return columns is null ? picked : $"_xlfn.WRAPROWS({picked},{columns})";

        string Sum(string data) => ones is null ? $"SUM({data})" : $"MMULT({data},{ones})";

        (string U, string Slope, string Curvature, string Loss) EvaluateSamples(string position)
        {
            var near = scope.Bind("nearMode", $"{position}<0.004");
            var exponential = scope.Bind("exponential", $"EXP(-{position})");
            var gap = scope.Bind("oddsGap", $"IF({near},2*EXP(-{position}/2)*SINH({position}/2),1-{exponential})");
            var difference = scope.Bind("relativeShift", $"IF({reversed},{gap}/{exponential},-{gap})");
            var mass = scope.Bind("mass", $"{share}*{difference}");
            var local = $"{smaller}*(1-{share})*{difference}*{difference}*({RenderBetaDevianceSeries(series, difference)})";
            var ordinary = $"{total}*({FLogOnePlus(mass)})+IF({reversed},-1,1)*{smaller}*{position}";
            var loss = $"IF({near},{local},{ordinary})";
            var odds = scope.Bind("oddsOfU", $"({a}/{b})*{exponential}");
            var divisor = scope.Bind("onePlusOdds", $"1+{odds}");
            var location = scope.Bind("u", $"{odds}/{divisor}");
            return (location, $"({a}*{gap})/{divisor}", $"{total}*{location}/{divisor}", loss);
        }
    }

    private static (string Position, string Deviance) BindBetaDevianceSeed(LetScope scope, string a, string b,
        string total, string reversed, string logProbability, bool stableExponent = false)
    {
        var deviance = scope.Bind("deviance", $"-{logProbability}-LN(-4*PI()*{logProbability})/2");
        var radius = scope.Bind("radius", $"SQRT(2*{deviance}*{total}/({a}*{b}))");
        var exponent = scope.Bind("startExponent", $"({deviance}+{b}*{radius})/{total}");
        // A small exponential difference still contributes after scaling by the shape ratio.
        var complement = stableExponent ? $"2*EXP({exponent}/2)*SINH({exponent}/2)"
            : $"EXP({exponent})-1";
        var start = $"IF({reversed},IF({exponent}>32,{exponent}+LN({total}/{b}),LN(1+({total}/{b})*({complement}))),"
            + $"{deviance}/{a}+LN(1+{radius}))";
        return (start, deviance);
    }

    private static string[] BindBetaFractionCoefficients(LetScope scope, string a, string b, bool compact)
    {
        var even = new string[9];
        for (var j = 1; j < even.Length; j++)
        {
            var m = Dimension(j);
            var below = Dimension(2 * j - 1);
            var above = Dimension(2 * j + 1);
            var factor = compact ? $"{m}*({b}-{m})*(1+2/({a}+{below}))"
                : $"{m}*({b}-{m})*({a}+{above})/({a}+{below})";
            even[j] = scope.Bind("even", factor);
        }
        return even;
    }

    private static string BindBetaFractionSlope(LetScope scope, string a, string total, string u, string boundary,
        string[] even, int depth, bool compact)
    {
        var leading = scope.Bind("leading", $"{a}*({boundary}+1)");
        var linear = scope.Bind("linear", $"4*{a}-({a}+{total})*{u}+2");
        var square = scope.Bind("square", $"4-{u}");
        var u2 = scope.Bind("uSquared", $"{u}*{u}");
        var fraction = "0";
        // Contract pairs of incomplete-beta coefficients (DLMF 8.17.22).
        // Separate the boundary slope before rounding a coefficient near one.
        for (var j = depth - 1; j >= 1; j--)
        {
            var index = Dimension(j);
            var offset = Dimension(j - 1);
            var pair = j == 1 ? $"{a}*{total}" : $"({a}+{offset})*({total}+{offset})";
            var offsetTerms = compact && j == 1 ? $"{linear}+{square}" : $"{index}*({linear}+{index}*{square})";
            fraction = $"{pair}*{u2}*{even[j]}/({leading}+{offsetTerms}+{even[j]}*{u}+{fraction})";
        }
        return scope.Bind("slopeLogProbability", $"({leading}+{fraction})/({a}+1)");
    }
}
