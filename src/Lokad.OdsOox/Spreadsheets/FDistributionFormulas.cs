namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string CompileFDistribution(LetScope scope, string value, string numerator, string denominator,
        string? cumulative, bool openFormula, bool pointwise)
    {
        var (first, a, b, invalid) = BindFShapes(scope, numerator, denominator, pointwise);
        var x = scope.Bind("positive", $"IFERROR(IF(SIGN({value})>0,{value},1),1)");
        var total = scope.Bind("total", $"{a}+{b}");
        var delta = scope.Bind("delta", $"STANDARDIZE({x},1,1)");
        var logX = scope.Bind("logX", $"LN({x})");
        var atMode = BindBetaLogDensityAtMode(scope, a, b, total);
        var logDensity = BindFLogDensity(scope, x, delta, logX, a, b, total, atMode);
        var density = $"EXP({logDensity}-{logX})";
        var zeroDensity = $"IF({first}=1,#NUM!,--({first}=2))";
        string result;
        string zero;
        if (cumulative == "0")
        {
            result = density;
            zero = zeroDensity;
        }
        else
        {
            requiresSingleCellArray = true;
            var above = scope.Bind("above", $"SIGN({delta})>0");
            var tail = BindFSmallTail(scope, x, delta, logX, a, b, total, logDensity, above, pointwise);
            var probability = $"IF(({a}={b})*(SIGN({delta})=0),0.5,IF({above},{(cumulative is null ? tail : "1-" + tail)},"
                + $"{(cumulative is null ? "1-" + tail : tail)}))";
            result = cumulative is null or "1" ? probability : $"IF(SIGN({cumulative})<>0,{probability},{density})";
            zero = cumulative switch
            {
                null => "1",
                "1" => "0",
                _ => $"IF(SIGN({cumulative})<>0,0,{zeroDensity})"
            };
        }
        return $"IF({invalid},#NUM!,IF(SIGN({value})<0,{(openFormula ? "0" : "#NUM!")},IF(SIGN({value})=0,{zero},{result})))";
    }

    private static (string NumeratorDegrees, string NumeratorShape, string DenominatorShape, string Invalid) BindFShapes(
        LetScope scope, string numerator, string denominator, bool pointwise)
    {
        var first = BindApproximateNonnegativeFloor(scope, "numerator", numerator, Binary64IntegralLimit, pointwise);
        var second = BindApproximateNonnegativeFloor(scope, "denominator", denominator, Binary64IntegralLimit, pointwise);
        var invalid = scope.Bind("invalid", $"(SIGN({numerator})<0)+(SIGN({denominator})<0)+({first}<1)+({second}<1)"
            + $"+({first}>=1E10)+({second}>=1E10)");
        // Keep intermediate arithmetic numerical. Domain and operand errors belong to the result.
        var a = scope.Bind("numeratorShape", $"IFERROR(IF({invalid},1,{first}/2),1)");
        var b = scope.Bind("denominatorShape", $"IFERROR(IF({invalid},1,{second}/2),1)");
        return (first, a, b, invalid);
    }

    private static string BindBetaLogDensityAtMode(LetScope scope, string a, string b, string total)
    {
        // Density in log odds at its mode. Subtract the Stirling remainders separately.
        var constant = scope.Bind("normal", "LN(2*PI())/2");
        var first = BindBetaStirlingRemainder(scope, a, constant, false);
        var second = BindBetaStirlingRemainder(scope, b, constant, false);
        var sum = BindBetaStirlingRemainder(scope, total, constant, false);
        return scope.Bind("logMode", $"(LN({a})+LN({b})-LN({total}))/2-{constant}+{sum}-{first}-{second}");
    }

    private static string BindBetaStirlingRemainder(LetScope scope, string shape, string constant, bool wide)
    {
        var inverse = scope.Bind("reciprocal", wide ? $"IF({shape}<16,0,1/{shape})" : $"1/{shape}");
        var square = scope.Bind("reciprocalSquare", wide ? $"{inverse}*{inverse}" : $"{inverse}^2");
        var remainder = $"IF({shape}<16,_xlfn.GAMMALN.PRECISE({shape})-({shape}-0.5)*LN({shape})+{shape}-{constant},"
            + $"{inverse}*(1/12+{square}*(-1/360+{square}*(1/1260+{square}*(-1/1680+{square}/1188)))))";
        return wide ? remainder : scope.Bind("remainder", remainder);
    }

    private static string BindFLogDensity(LetScope scope, string x, string delta, string logX, string a, string b,
        string total, string atMode)
    {
        var reverse = scope.Bind("reverse", $"{a}>{b}");
        var smaller = scope.Bind("smaller", $"IF({reverse},{b},{a})");
        var proportion = scope.Bind("proportion", $"{smaller}/{total}");
        var logarithm = scope.Bind("logShift", $"IF({reverse},-{logX},{logX})");
        var local = scope.Bind("nearMode", $"ABS({delta})<0.09");
        var shift = scope.Bind("relative", $"IF({local},IF({reverse},-{delta}/{x},{delta}),0)");
        var fraction = BindBetaDevianceSeries(scope, proportion, shift, 16);
        var near = $"{smaller}*(1-{proportion})*{shift}^2*({fraction})";
        var mass = BindFLogMass(scope, proportion, logarithm);
        var far = $"{total}*{mass}-{smaller}*{logarithm}";
        return scope.Bind("logDensity", $"{atMode}-IF({local},{near},{far})");
    }

    private static string BindFSmallTail(LetScope scope, string x, string delta, string logX, string a, string b,
        string total, string logDensity, string above, bool pointwise)
    {
        var logOdds = scope.Bind("logOdds", $"LN({a})-LN({b})+{logX}");
        var odds = scope.Bind("odds", $"EXP(-ABS({logOdds}))");
        var small = scope.Bind("minorShare", $"{odds}/(1+{odds})");
        var large = scope.Bind("majorShare", $"1/(1+{odds})");
        var mirrored = scope.Bind("mirrorTail", $"IF({above},SIGN({logOdds})<0,SIGN({logOdds})>0)");
        var left = scope.Bind("leftShape", $"IF({above},{b},{a})");
        var distance = scope.Bind("relativeBound", $"IF({above},{delta}/{x},-{delta})");
        var slope = scope.Bind("slope", $"({left}*{distance})*IF({mirrored},{small},{large})");
        var variance = scope.Bind("variance", $"({total}*{small})*{large}");
        var width = scope.Bind("width", $"1/({slope}+SQRT({variance}))");
        var path = $"IF({mirrored},1,-1)";
        return BindBetaTailIntegral(scope, x, a, b, total, logDensity, small, width, slope, path, pointwise, false);
    }

    private static string BindBetaTailIntegral(LetScope scope, string x, string a, string b, string total,
        string logDensity, string small, string width, string slope, string path, bool pointwise, bool halfTotal)
    {
        string? columns = null;
        if (pointwise)
        {
            // Keep the quadrature axis separate from the authored row and column axes.
            var grid = scope.Bind("grid", $"0*{x}+0*{a}+0*{b}");
            columns = scope.Bind("columns", $"COLUMNS({grid})");
            width = Flatten(width);
            slope = Flatten(slope);
            small = Flatten(small);
            total = Flatten(total);
            path = Flatten(path);

            string Flatten(string operand) => scope.Bind("column", $"_xlfn.TOCOL(({operand})+{grid})");
        }

        var (nodes, weights) = BindFQuadrature(scope, pointwise);
        var offset = scope.Bind("offset", $"{width}*{nodes}");
        var signed = scope.Bind("shift", $"{path}*{offset}");
        var close = scope.Bind("nearBound", $"{offset}<{(halfTotal ? "0.0005" : "0.05")}");
        // The beta quadrature is selected from shape 1/4. The local slope plus
        // standard deviation is at least 1/4 and no offset exceeds 256.
        var change = halfTotal ? $"EXP({signed})-1" : $"IF({signed}<40,EXP({signed})-1,0)";
        var difference = scope.Bind("change", $"IF({close},2*EXP({signed}/2)*SINH({signed}/2),{change})");
        var fraction = BindBetaDevianceSeries(scope, small, difference, halfTotal ? 4 : 10);
        var nearby = $"{small}*(1-{small})*{difference}^2*({fraction})";
        var far = halfTotal ? null : BindFLogMass(scope, small, signed);
        var product = scope.Bind("relativeMass", $"{small}*{difference}");
        var logarithm = FLogOnePlus(product);
        var ordinary = $"{(far is null ? logarithm : $"IF({signed}<40,{logarithm},{far})")}-{small}*{signed}";
        var deviance = $"{total}*IF({close},{nearby},{ordinary})";
        if (halfTotal)
        {
            // Apply the two powers of a small displacement separately before rescaling.
            nearby = $"(({total}*{small})*{difference})*{difference}*(1-{small})*({fraction})";
            deviance = $"IF({close},{nearby},{total}*({ordinary}))*2";
        }
        var logRatio = scope.Bind("logRatio", $"-{slope}*{offset}-{deviance}");
        var sum = pointwise ? $"MMULT(EXP({logRatio}),TRANSPOSE({weights}))" : $"SUMPRODUCT(EXP({logRatio})*{weights})";
        var integral = scope.Bind("integral", $"{width}*{sum}");
        var shaped = columns is null ? integral : $"_xlfn.WRAPROWS({integral},{columns})";
        return scope.Bind("tail", $"EXP({logDensity}+LN({shaped}))");
    }

    private static (string Nodes, string Weights) BindFQuadrature(LetScope scope, bool pointwise)
    {
        // Twelve Gauss–Legendre points on each panel, with coordinates scaled by the local slope and variance.
        const string nodes = "{0.00921968287664038,0.0479413718147626,0.115048662902848,0.206341022856691,0.31608425050091,0.437383295744266,0.562616704255734,0.68391574949909,0.793658977143309,0.884951337097152,0.952058628185237,0.99078031712336}";
        const string weights = "{0.023587668193256,0.0534696629976592,0.0800391642716731,0.101583713361533,0.116746268269177,0.124573522906701,0.124573522906701,0.116746268269177,0.101583713361533,0.0800391642716731,0.0534696629976592,0.023587668193256}";
        const string starts = "{0;0.8;2;4;7;12;22;40}";
        var widths = scope.Bind("panelWidths", "{0.8;1.2;2;3;5;10;18;24}");
        return (scope.Bind("nodes", QuadratureAxis($"{starts}+{widths}*{nodes}")),
            scope.Bind("weights", QuadratureAxis($"{widths}*{weights}")));

        string QuadratureAxis(string expression) => pointwise ? $"_xlfn.TOROW({expression})" : expression;
    }

    private static string BindBetaDevianceSeries(LetScope scope, string p, string x, int terms)
        => RenderBetaDevianceSeries(BindBetaDevianceCoefficients(scope, p, terms), x);

    private static string[] BindBetaDevianceCoefficients(LetScope scope, string p, int terms)
    {
        var coefficients = new string[terms];
        coefficients[0] = "1";
        for (var i = 1; i < terms; i++)
        { coefficients[i] = scope.Bind("series", $"1+{p}*{coefficients[i - 1]}"); }
        return coefficients;
    }

    private static string RenderBetaDevianceSeries(ReadOnlySpan<string> coefficients, string x)
    {
        // [ln(1+p*x)-p*ln(1+x)] / [p*(1-p)*x²]. Factor before subtraction near zero.
        var series = $"{coefficients[^1]}/{Dimension(coefficients.Length + 1)}";
        for (var i = coefficients.Length - 2; i >= 0; i--)
        { series = $"{coefficients[i]}/{Dimension(i + 2)}-{x}*({series})"; }
        return series;
    }

    private static string BindFLogMass(LetScope scope, string p, string logX)
    {
        // ln(1-p+p*exp(logX)) without exponentiating a large positive logX.
        var complement = scope.Bind("logComplement", $"2*ATANH(-{p}/(2-{p}))");
        var odds = scope.Bind("logRatio", $"{logX}+LN({p})-{complement}");
        var smaller = scope.Bind("logOddsExp", $"EXP(-ABS({odds}))");
        return scope.Bind("mass", $"{complement}+IF(SIGN({odds})>0,{odds},0)+2*ATANH({smaller}/(2+{smaller}))");
    }

    private static string FLogOnePlus(string value)
        => $"IF(ABS({value})<0.125,2*ATANH({value}/(2+{value})),LN(1+{value}))";
}
