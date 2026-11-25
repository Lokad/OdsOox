namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string CompileBetaDistribution(LetScope scope, string value, string alpha, string beta, string lower,
        string upper, string cumulative, bool modern, bool pointwise)
    {
        var (factor, span) = BindBetaInterval(scope, lower, upper);
        var before = scope.Bind("before", $"STANDARDIZE({value}*{factor},{lower}*{factor},1)");
        var after = scope.Bind("after", $"STANDARDIZE({upper}*{factor},{value}*{factor},1)");
        var start = scope.Bind("start", $"IFERROR(SIGN({before}),SIGN({value}))");
        var end = scope.Bind("end", $"IFERROR(SIGN({after}),-SIGN({value}))");
        var interior = scope.Bind("interior", $"({start}>0)*({end}>0)");
        var left = scope.Bind("left", $"IF({interior},{before},1)");
        var right = scope.Bind("right", $"IF({interior},{after},1)");
        var leftLog = scope.Bind("leftLog", $"LN({left})");
        var rightLog = scope.Bind("rightLog", $"LN({right})");
        var a = scope.Bind("alpha", $"IFERROR(IF(SIGN({alpha})>0,{alpha},1),1)");
        var b = scope.Bind("beta", $"IFERROR(IF(SIGN({beta})>0,{beta},1),1)");
        var reversed = scope.Bind("reversed", $"{a}>{b}");
        var smallShape = scope.Bind("smallShape", $"IF({reversed},{b},{a})");
        var largeShape = scope.Bind("largeShape", $"IF({reversed},{a},{b})");
        var shapeRatio = scope.Bind("shapeRatio", $"{smallShape}/{largeShape}");
        var logShapeSum = scope.Bind("logShapeSum", FLogOnePlus(shapeRatio));
        var smallLog = scope.Bind("smallLog", $"LN({smallShape})");
        var largeLog = scope.Bind("largeLog", $"LN({largeShape})");
        var logTotal = scope.Bind("logTotal", $"{largeLog}+{logShapeSum}");

        // Use both distances to keep the coordinate at either end of a wide interval.
        var direct = scope.Bind("direct", $"{left}<{right}");
        var distanceRatio = scope.Bind("distanceRatio", $"IF({direct},{left}/{right},{right}/{left})");
        var logOdds = scope.Bind("logOdds", $"IF({distanceRatio}<2^-1022,{leftLog}-{rightLog},IF({direct},1,-1)*LN({distanceRatio}))");
        var oddsShift = scope.Bind("oddsShift", $"IF({reversed},-{logOdds},{logOdds})");
        var center = $"IF(SIGN({shapeRatio})=0,{smallLog}-{largeLog},LN({shapeRatio}))";
        var relativeLog = scope.Bind("relativeLog", $"STANDARDIZE({oddsShift},{center},1)");
        var major = scope.Bind("majorShare", $"1/(1+{distanceRatio})");
        var minor = scope.Bind("minorShare", $"{distanceRatio}*{major}");
        var z = scope.Bind("position", $"IF({direct},{minor},{major})");
        var q = scope.Bind("complement", $"IF({direct},{major},{minor})");

        var near = scope.Bind("near", $"ABS({relativeLog})<0.08");
        var relative = RelativeOdds();
        var delta = scope.Bind("delta", $"IF({near},IFERROR({relative},2*EXP({relativeLog}/2)*SINH({relativeLog}/2)),0)");
        var share = scope.Bind("share", $"{shapeRatio}/(1+{shapeRatio})");
        var localLoss = LocalLoss();

        var edgeOscillation = scope.Bind("logOddsExp", $"EXP(-ABS({oddsShift}))");
        var softplus = $"IF({oddsShift}>0,{oddsShift},0)+2*ATANH({edgeOscillation}/(2+{edgeOscillation}))";
        var weightedOdds = $"IF({oddsShift}<-36,EXP({logTotal}+{oddsShift}),({largeShape}*({softplus}))*(1+{shapeRatio}))";
        var startMass = $"{smallShape}*((1+{shapeRatio})*IF({shapeRatio}<1E-4,{LogOnePlusRatioSeries(shapeRatio)},{logShapeSum}/{shapeRatio}))";
        var loss = scope.Bind("loss", $"IFERROR(IF({near},{localLoss},"
            + $"STANDARDIZE({weightedOdds},{startMass},1)-{smallShape}*{relativeLog}),4096)");

        var normal = scope.Bind("normal", "LN(2*PI())/2");
        var remainderA = BindBetaStirlingRemainder(scope, smallShape, normal, true);
        var remainderB = BindBetaStirlingRemainder(scope, largeShape, normal, true);
        var total = scope.Bind("total", $"IFERROR({a}+{b},{largeShape})");
        var remainderSum = BindBetaStirlingRemainder(scope, total, normal, true);
        var peak = scope.Bind("logDensity", $"({smallLog}-{logShapeSum})/2-{normal}+{remainderSum}-{remainderA}-{remainderB}-{loss}");
        var density = $"EXP({peak}+LN({span})+LN({factor})-{leftLog}-{rightLog})";
        var cdf = cumulative == "0" ? "0" : Probability();
        var result = Select(cdf, density);
        var outside = modern ? "#NUM!" : Select($"--({end}<0)", "0");
        var lowerPoint = Select("0", Boundary(a, b));
        var upperPoint = Select("1", Boundary(b, a));
        return $"IF((SIGN({span})<=0)+(SIGN({alpha})<=0)+(SIGN({beta})<=0),#NUM!,"
            + $"IF(({start}<0)+({end}<0),{outside},IF({start}=0,{lowerPoint},IF({end}=0,{upperPoint},{result}))))";

        string Select(string probability, string pdf) => cumulative switch
        {
            "1" => probability,
            "0" => pdf,
            _ => $"IF(SIGN({cumulative})<>0,{probability},{pdf})"
        };

        string Boundary(string first, string second)
            => $"IF({first}<1,#NUM!,IF({first}=1,{second}*{factor}/{span},0))";

        string LocalLoss()
        {
            // Factor the difference of the two atanh series before scaling by the shapes.
            var unscaled = scope.Bind("unscaled", $"2+{delta}");
            var scaled = scope.Bind("scaled", $"2+{share}*{delta}");
            var x = scope.Bind("localX", $"{delta}/{unscaled}");
            var y = scope.Bind("localY", $"{share}*{delta}/{scaled}");
            var x2 = scope.Bind("localX2", $"{x}*{x}");
            var y2 = scope.Bind("localY2", $"{y}*{y}");
            var distance = scope.Bind("distance", $"{delta}*SQRT({smallShape})");
            return $"2*({distance}*{distance})*((1-{share})/({scaled}*{unscaled})"
                + $"+{delta}*(({share}*{share})*({OddTerms(y2)})/{scaled}^3-({OddTerms(x2)})/{unscaled}^3))";

            static string OddTerms(string square) => $"1/3+{square}*(0.2+{square}*(1/7+{square}*(1/9+{square}/11)))";
        }

        string RelativeOdds()
        {
            // The distances and products can cancel to many bits near the mode.
            // Power-of-two scaling leaves room for the product remainder.
            var shapeScale = scope.Bind("shapeScale", Scale(largeShape));
            var positionScale = scope.Bind("positionScale", Scale(span));
            var aScaled = scope.Bind("alphaScaled", $"{a}*{shapeScale}");
            var bScaled = scope.Bind("betaScaled", $"{b}*{shapeScale}");
            var leftScaled = scope.Bind("leftScaled", $"{left}*{positionScale}");
            var rightScaled = scope.Bind("rightScaled", $"{right}*{positionScale}");
            var roundedLeft = scope.Bind("roundedLeft", $"{bScaled}*{leftScaled}");
            var roundedRight = scope.Bind("roundedRight", $"{aScaled}*{rightScaled}");
            var leftRoundoff = ProductRemainder(bScaled, leftScaled, roundedLeft);
            var rightRoundoff = ProductRemainder(aScaled, rightScaled, roundedRight);
            var fromLower = BindSumRemainder(scope, "leftDistance", $"{value}*{factor}", $"-{lower}*{factor}", left);
            var fromUpper = BindSumRemainder(scope, "rightDistance", $"{upper}*{factor}", $"-{value}*{factor}", right);
            var difference = scope.Bind("difference", $"STANDARDIZE({roundedLeft},{roundedRight},1)"
                + $"+STANDARDIZE({leftRoundoff},{rightRoundoff},1)"
                + $"+STANDARDIZE({bScaled}*({fromLower}*{positionScale}),{aScaled}*({fromUpper}*{positionScale}),1)");
            return $"IF({reversed},-{difference}/{roundedLeft},{difference}/{roundedRight})";

            static string Scale(string x) => $"IF({x}>1E140,2^-600,IF({x}<1E-140,2^600,1))";

            string ProductRemainder(string first, string second, string rounded)
            {
                var (fh, fl) = BindSignificandParts(scope, "first", first, guarded: false);
                var (sh, sl) = BindSignificandParts(scope, "second", second, guarded: false);
                return $"((STANDARDIZE({fh}*{sh},{rounded},1)+{fh}*{sl})+{fl}*{sh})+{fl}*{sl}";
            }
        }

        string Probability()
        {
            requiresSingleCellArray = true;
            var halfTotal = scope.Bind("halfTotal", $"{a}/2+{b}/2");
            var direction = scope.Bind("direction", $"IF({near},SIGN({delta}),SIGN({relativeLog}))*IF({reversed},-1,1)");
            var above = scope.Bind("above", $"{direction}>0");
            var distance = scope.Bind("slope", $"IF({near},{smallShape}*ABS({delta})*IF({reversed},{z},{q}),"
                + $"ABS(STANDARDIZE({a}*{q},{b}*{z},1)))");
            var width = scope.Bind("width", $"1/({distance}+SQRT((({halfTotal}*{minor})*2)*{major}))");
            var tail = BindBetaTailIntegral(scope, left, a, b, halfTotal, peak, minor, width, distance,
                $"IF({above}={direct},1,-1)", pointwise, true);
            var native = $"IF({z}=1,STANDARDIZE(1,_xlfn.BETA.DIST({q},{b},{a},1),1),_xlfn.BETA.DIST({left}/{span},{a},{b},1))";
            // In the strongly unequal limit B*Z has a gamma distribution. Scale before rounding Z.
            var logGammaInput = scope.Bind("logGammaInput", $"{largeLog}+{leftLog}-LN({span})");
            var gamma = $"IF({logGammaInput}>8.32,1,IF({logGammaInput}<-28,EXP({smallShape}*{logGammaInput}"
                + $"-_xlfn.GAMMALN.PRECISE(1+{smallShape})),_xlfn.GAMMA.DIST(EXP({logGammaInput}),{smallShape},1,1)))";
            var logRightShare = scope.Bind("logRightShare", $"{rightLog}-LN({span})");
            var logWeighted = scope.Bind("logWeighted", $"{logRightShare}+LN({a})");
            var smallUpper = $"({b}<1E-10)*({logRightShare}<-7)*({logWeighted}<-7)";
            return $"IF(({a}={b})*({direction}=0),0.5,IF(({largeShape}>1E25)*({a}<=256),{gamma},"
                + $"IF({smallUpper},{SmallUpper(logRightShare, logWeighted)},IF({smallShape}<0.25,{native},IF({loss}>800,--{above},"
                + $"IF({above},1-{tail},{tail}))))))";
        }

        string SmallUpper(string logRightShare, string logWeighted)
        {
            // Expand the logarithm of the incomplete-beta complement in the small shape.
            // Keep the b/a term exact even when the two shapes are similarly small.
            var anchor = $"{a}+1+4*({a}<4)";
            var inverse = scope.Bind("inverse", $"1/({anchor})");
            var square = scope.Bind("square", $"{inverse}*{inverse}");
            var psi = $"LN({anchor})-{inverse}/2+{square}*(-1/12+{square}*(1/120+{square}*(-1/252+{square}*(1/240-{square}/132))))";
            var shift = string.Join('+', Enumerable.Range(1, 4).Select(i => $"1/({a}+{Dimension(i)})"));
            var u = scope.Bind("upperSeries", $"{q}-EXP({logWeighted})");
            var correction = $"{u}*(1+({u}+{q})*(0.25+({u}+2*{q})/18))";
            var ratio = scope.Bind("ratio", $"{b}/{a}");
            var power = scope.Bind("power", $"{FLogOnePlus(ratio)}-{b}*({logRightShare}+0.5772156649015329"
                + $"+{psi}-IF({a}<4,{shift},0)+{correction})");
            return $"IF({power}<1E-5,{power}*(1-{power}/2*(1-{power}/3)),1-EXP(-{power}))";
        }
    }

    private static (string Factor, string Span) BindBetaInterval(LetScope scope, string lower, string upper,
        bool scaleLargeBounds = false)
    {
        var scale = scaleLargeBounds ? $"(ABS({lower})>8E307)+(ABS({upper})>8E307)"
            : $"({lower}<0)*({upper}>0)*(({lower}<-8E307)+({upper}>8E307))";
        var factor = scope.Bind("factor", $"IF({scale},0.5,1)");
        var span = scope.Bind("span", $"STANDARDIZE({upper}*{factor},{lower}*{factor},1)");
        return (factor, span);
    }
}
