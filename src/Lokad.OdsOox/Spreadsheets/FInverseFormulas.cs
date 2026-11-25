namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompileFInverse(LetScope scope, string probability, string numerator, string denominator,
        bool right, bool pointwise)
    {
        var (_, first, second, invalidDegrees) = BindFShapes(scope, numerator, denominator, pointwise);
        var complement = scope.Bind("complement", $"STANDARDIZE(1,{probability},1)");
        var reverseProbability = scope.Bind("reverseProbability", $"{probability}>0.5");
        var reflect = right ? $"NOT({reverseProbability})" : reverseProbability;
        var tail = scope.Bind("tail", $"IF({reverseProbability},{complement},{probability})");
        var a = scope.Bind("leftShape", $"IF({reflect},{second},{first})");
        var b = scope.Bind("rightShape", $"IF({reflect},{first},{second})");
        var total = scope.Bind("total", $"{a}+{b}");
        var reversed = scope.Bind("reverseShape", $"{a}>{b}");
        var smaller = scope.Bind("smaller", $"IF({reversed},{b},{a})");
        var larger = scope.Bind("larger", $"IF({reversed},{a},{b})");
        var lowerProbability = scope.Bind("betaProbability", $"IF({reversed},STANDARDIZE(1,{tail},1),{tail})");

        var beta = scope.Bind("beta", $"_xlfn.BETA.INV({lowerProbability},{smaller},{larger})");
        var betaOdds = $"LN({beta}/STANDARDIZE(1,{beta},1))";
        var betaCoordinate = $"LN({b}/{a})+(1-2*{reversed})*{betaOdds}";
        var gamma = scope.Bind("gamma", $"_xlfn.GAMMA.INV({lowerProbability},{smaller},1)");
        // First correction to the gamma limit of the beta quantile in odds coordinates.
        var gammaCoordinate = $"LN(({gamma}/{smaller})*(1+({gamma}-{smaller}+1)/(2*{larger})))";
        var ordinary = $"IF({larger}>=8E6*({smaller}+4),(1-2*{reversed})*{gammaCoordinate},{betaCoordinate})";

        var logP = scope.Bind("logTail", $"LN({tail})");
        var cauchy = $"2*IF({tail}<1E-8,{logP}+LN(PI()/2),LN(TAN((PI()/2)*{tail})))";
        var distance = RefineFarTail();
        var coordinate = scope.Bind("logQuantile", $"IF(({a}={b})*(SIGN(STANDARDIZE({tail},0.5,1))=0),0,"
            + $"IF(({a}=0.5)*({b}=0.5),{cauchy},IF({tail}<=1E-5,-{distance},{ordinary})))");
        var quantile = $"EXP(IF({reflect},-{coordinate},{coordinate}))";
        var invalidProbability = right ? $"(SIGN({probability})<=0)+(SIGN({complement})<0)"
            : $"(SIGN({probability})<0)+(SIGN({complement})<=0)";
        var zero = right ? complement : probability;
        return $"IF({invalidDegrees}+{invalidProbability},#NUM!,IF(SIGN({zero})=0,0,IFERROR({quantile},#NUM!)))";

        string RefineFarTail()
        {
            var atMode = BindBetaLogDensityAtMode(scope, a, b, total);
            var share = scope.Bind("share", $"{smaller}/{total}");
            var logShare = scope.Bind("logShare", $"2*ATANH(-{share}/(2-{share}))");
            var odds = scope.Bind("odds", $"LN({share})-{logShare}");
            // At this cutoff the omitted deviance terms have negligible effect on the quantile.
            var series = BindBetaDevianceCoefficients(scope, share, 5);
            var deviance = scope.Bind("deviance", $"-{logP}-LN(-4*PI()*{logP})/2");
            var radius = scope.Bind("radius", $"SQRT(2*{deviance}*{total}/({a}*{b}))");
            var v = scope.Bind("startExponent", $"({deviance}+{b}*{radius})/{total}");
            var y = scope.Bind("start", $"IF({reversed},IF({v}>32,{v}+LN({total}/{b}),LN(1+({total}/{b})*(EXP({v})-1))),"
                + $"{deviance}/{a}+LN(1+{radius}))");

            var (_, slope, curvature, loss) = Evaluate(y, seed: true);
            var initial = scope.Bind("devianceStep", $"({loss}-{deviance})/{slope}");
            y = scope.Bind("estimate", $"{y}-{initial}/(1-{initial}*{curvature}/(2*{slope}))");

            const int levels = 9;
            var even = new string[levels];
            for (var j = 1; j < levels; j++)
            {
                var m = Dimension(j);
                var below = Dimension(2 * j - 1);
                var above = Dimension(2 * j + 1);
                var factor = $"{m}*({b}-{m})*({a}+{above})/({a}+{below})";
                even[j] = scope.Bind("even", factor);
            }
            for (var step = 0; step < 2; step++)
            {
                var (u, boundary, _, drop) = Evaluate(y, seed: false);
                var leading = scope.Bind("leading", $"{a}*({boundary}+1)");
                var linear = scope.Bind("linear", $"4*{a}-({a}+{total})*{u}+2");
                var square = scope.Bind("square", $"4-{u}");
                var u2 = scope.Bind("uSquared", $"{u}*{u}");
                var fraction = "0";
                // Contract pairs of coefficients in the incomplete-beta fraction (DLMF 8.17.22).
                // Separate the small boundary slope before rounding a coefficient near one.
                for (var j = (step == 0 ? 2 : levels) - 1; j >= 1; j--)
                {
                    var index = Dimension(j);
                    var offset = Dimension(j - 1);
                    var pair = j == 1 ? $"{a}*{total}" : $"({a}+{offset})*({total}+{offset})";
                    fraction = $"{pair}*{u2}*{even[j]}/({leading}+{index}*({linear}+{index}*{square})+{even[j]}*{u}+{fraction})";
                }
                var scale = scope.Bind("slopeLogProbability", $"({leading}+{fraction})/({a}+1)");
                var change = scope.Bind("probabilityStep", $"({atMode}-{drop}-LN({scale})-{logP})/{scale}");
                y = scope.Bind("estimate", $"{y}+{change}/(1+{change}*({scale}-{boundary})/2)");
            }
            return y;

            (string U, string Slope, string Curvature, string Loss) Evaluate(string position, bool seed)
            {
                var signed = scope.Bind("shift", $"IF({reversed},{position},-{position})");
                var near = scope.Bind("nearMode", $"{position}<0.004");
                var difference = scope.Bind("difference", $"IF({near},2*EXP({signed}/2)*SINH({signed}/2),0)");
                var oddsAtDistance = scope.Bind("logOdds", $"{signed}+{odds}");
                var small = scope.Bind("oddsExp", $"EXP(-ABS({oddsAtDistance}))");
                var mass = $"{logShare}+IF({oddsAtDistance}>0,{oddsAtDistance},0)+2*ATANH({small}/(2+{small}))";
                var polynomial = seed ? "0.5" : $"({RenderBetaDevianceSeries(series, difference)})";
                var local = $"{smaller}*(1-{share})*{difference}^2*{polynomial}";
                var drop = scope.Bind("loss", $"IF({near},{local},{total}*({mass})-{smaller}*{signed})");
                var ratio = scope.Bind("oddsOfU", $"({a}/{b})*EXP(-{position})");
                var location = seed ? "0" : scope.Bind("u", $"{ratio}/(1+{ratio})");
                var boundary = scope.Bind("slope", $"{a}/(1+{ratio})*IF({near},2*EXP(-{position}/2)*SINH({position}/2),1-EXP(-{position}))");
                return (location, boundary, $"{total}*{ratio}/(1+{ratio})^2", drop);
            }
        }
    }
}
