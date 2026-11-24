namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompileGammaDistribution(LetScope scope, string value, string shape, string scale, string cumulative,
        bool microsoft)
    {
        var quotient = scope.Bind("q", $"IFERROR({value}/{scale},1E100)");
        var logQuotient = scope.Bind("lq", $"IF({quotient}<2^-1022,LN({value})-LN({scale}),LN({quotient}))");
        var fromOne = scope.Bind("du", $"STANDARDIZE({shape},1,1)");
        // At tiny ratios the leading lower-gamma term avoids rounding the quotient to zero.
        var smallProbability = $"IF({quotient}>4096,1,IF({quotient}<1E-12,EXP({shape}*{logQuotient}"
            + $"-_xlfn.GAMMALN.PRECISE(1+{shape})),_xlfn.GAMMA.DIST({quotient},{shape},1,TRUE())))";
        var smallDensity = $"EXP({fromOne}*{logQuotient}-{quotient}-LN({scale})-_xlfn.GAMMALN.PRECISE({shape}))";
        var small = cumulative switch
        {
            "0" => smallDensity,
            "1" => smallProbability,
            _ => $"IF({cumulative}<>0,{smallProbability},{smallDensity})"
        };
        var threshold = cumulative switch
        {
            "0" => "32",
            "1" => "1024",
            _ => $"IF({cumulative}<>0,1024,32)"
        };
        var wide = CompileLargeGammaDistribution(scope, value, shape, scale, cumulative);
        var zero = $"IF({cumulative}<>0,0,IF(SIGN({fromOne})=0,1/{scale},IF(SIGN({fromOne})<0,#DIV/0!,0)))";
        var negative = microsoft ? "#NUM!" : "0";
        return $"IF((SIGN({shape})<=0)+(SIGN({scale})<=0),#NUM!,IF(SIGN({value})<0,{negative},"
            + $"IF(SIGN({value})=0,{zero},IF({shape}<{threshold},{small},{wide}))))";
    }

    private static string CompileLargeGammaDistribution(LetScope scope, string value, string shape, string scale, string cumulative)
    {
        var (ex, x) = Normalize("x", value);
        var (ea, a) = Normalize("a", shape);
        var (eb, b) = Normalize("b", scale);
        var power = scope.Bind("p", $"{ex}-{ea}-{eb}");
        var product = scope.Bind("ab", $"{a}*{b}");
        var logarithm = scope.Bind("l", $"LN({x}/{product})+{power}*LN(2)");
        var nearby = scope.Bind("n", $"ABS({logarithm})<0.69");

        // Split the binary mantissas to recover the rounding error in the product.
        // Scaling by powers of two keeps the split and the comparison in range.
        var (aHigh, aLow) = Split("a", a);
        var (bHigh, bLow) = Split("b", b);
        var error = scope.Bind("e", $"((STANDARDIZE({aHigh}*{bHigh},{product},1)+{aHigh}*{bLow})+{aLow}*{bHigh})+{aLow}*{bLow}");
        var difference = $"STANDARDIZE(STANDARDIZE({x}*2^{power},{product},1),{error},1)/{product}";
        var u = scope.Bind("u", $"IF({nearby},{difference},IF({logarithm}>64,1E40,IF({logarithm}<-64,-1,EXP({logarithm})-1)))");
        var scaled = scope.Bind("sc", $"{u}*SQRT({shape})");
        var small = scope.Bind("s", $"ABS({u})<0.125");
        var factor = BindGammaDevianceFactor(scope, u, small);
        var nearDeviance = $"IF(ABS({scaled})>100,4096,({scaled}/2)*{scaled}*{factor})";
        var farDeviance = $"IFERROR({shape}*STANDARDIZE({u},IF({nearby},LN(1+{u}),{logarithm}),1),4096)";
        var deviance = scope.Bind("d", $"IF({small},{nearDeviance},{farDeviance})");
        var logScale = scope.Bind("ls", $"LN(2*PI())/2+LN({shape})/2");
        var inverse = scope.Bind("i", $"IF({shape}>=1E15,0,1/{shape})");
        return cumulative switch
        {
            "0" => Density(),
            "1" => Probability(),
            _ => $"IF({cumulative}<>0,{Probability()},{Density()})"
        };

        (string Exponent, string Mantissa) Normalize(string name, string input)
        {
            var magnitude = scope.Bind(name + "m", $"INT(LOG({input},2))");
            var exponent = scope.Bind(name + "e", $"IF({magnitude}<-1022,-1022,IF({magnitude}>1023,1023,{magnitude}))");
            return (exponent, scope.Bind(name + "f", $"{input}/2^{exponent}"));
        }

        (string High, string Low) Split(string name, string mantissa)
        {
            var shifted = scope.Bind(name + "s", $"134217729*{mantissa}");
            var high = scope.Bind(name + "h", $"STANDARDIZE({shifted},STANDARDIZE({shifted},{mantissa},1),1)");
            return (high, scope.Bind(name + "l", $"STANDARDIZE({mantissa},{high},1)"));
        }

        string Probability()
        {
            var tail = BindAsymptoticGammaTail(scope, shape, u, scaled, small, factor, deviance, logScale, inverse, true);
            return $"IF({deviance}>800,--(SIGN({u})>0),{tail})";
        }

        string Density()
        {
            var stirling = BindGammaStirlingCorrection(scope, inverse);
            return $"IF({deviance}>2400,0,EXP(-{deviance}-{logScale}-{stirling}+LN({shape})-LN({value})))";
        }
    }
}
