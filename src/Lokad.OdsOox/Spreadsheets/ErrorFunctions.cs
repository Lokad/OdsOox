namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string ErrorFunctionBindingPrefix = "_xlpm.ef.";

    private static bool IsErrorFunction(string name)
        => name is "ERF" or "ERFC" or "COM.MICROSOFT.ERF.PRECISE" or "COM.MICROSOFT.ERFC.PRECISE";

    private static string ErrorFunction(string value)
        => $"IF(ABS({value})>8,SIGN({value}),_xlfn.ERF.PRECISE({value}))";

    private static string ComplementaryErrorFunction(string value)
        => $"IF(ABS({value})>28,IF(SIGN({value})<0,2,0),_xlfn.ERFC.PRECISE({value}))";

    private static string CompileErrorFunctionInterval(LetScope scope, string start, string end)
    {
        var difference = scope.Bind("d", $"STANDARDIZE(ABS({end}),ABS({start}),1)");
        var width = scope.Bind("w", $"ABS({difference})");
        var lower = scope.Bind("lo", $"IF(SIGN({difference})<0,ABS({end}),ABS({start}))");
        var upper = scope.Bind("hi", $"IF(SIGN({difference})<0,ABS({start}),ABS({end}))");
        var narrow = scope.Bind("near", $"{width}<0.25/(1+{lower})");

        var factor = scope.Bind("f", $"IF({narrow},2/SQRT(PI())*{ErrorIntervalQuadrature(width, lower, vectorized: false)},1)");
        var near = $"IF({lower}>24,EXP(LN({width})-{lower}*{lower}+LN({factor})),{width}*{factor}*EXP(-({lower}*{lower})))";
        var tail = $"STANDARDIZE({ComplementaryErrorFunction(lower)},{ComplementaryErrorFunction(upper)},1)";
        var sameSign = $"IF((SIGN({width})=0)+({lower}>28),0,SIGN({start})*SIGN({difference})*IF({narrow},{near},{tail}))";
        var across = $"STANDARDIZE({ErrorFunction(end)},{ErrorFunction(start)},1)";

        return ErrorIntervalCases(start, end, across, sameSign);
    }

    private static string CalcNormalOrErrorSelector(string function, string[] operands)
    {
        var first = operands[0];
        var value = $"({first})";
        return function switch
        {
            "PHI" => StandardNormalDensity(value),
            "GAUSS" => CenteredNormalProbability(value),
            "ERFC" or "COM.MICROSOFT.ERFC.PRECISE" => ComplementaryErrorFunction(value),
            "ERF" when operands.Length == 2 && operands[1].Length != 0 => CalcErrorInterval(first, operands[1]),
            _ => first.Length == 0 ? "SQRT(-1)" : ErrorFunction(value)
        };
    }

    private static string CalcErrorInterval(string start, string end)
    {
        var upperOperand = $"(({end})*1)";
        if (start.Length == 0) { return $"IF(ISERROR({upperOperand}),{upperOperand},SQRT(-1))"; }
        var lowerOperand = $"(({start})*1)";
        var absStart = $"ABS({lowerOperand})";
        var absEnd = $"ABS({upperOperand})";
        var lower = $"MIN({absStart},{absEnd})";
        var upper = $"MAX({absStart},{absEnd})";
        var difference = $"STANDARDIZE({absEnd},{absStart},1)";
        var width = $"ABS({difference})";
        var factor = ErrorIntervalQuadrature(width, lower, vectorized: true);
        var near = $"EXP(LN({width})-{lower}^2+LN(2/SQRT(PI())*{factor}))";
        var tail = $"STANDARDIZE(_xlfn.ERFC.PRECISE({lower}),_xlfn.ERFC.PRECISE(MIN(28,{upper})),1)";
        var sameSign = $"IF((SIGN({width})=0)+({lower}>28),0,SIGN({lowerOperand})*SIGN({difference})*IF({width}<0.25/(1+{lower}),{near},{tail}))";
        var across = $"STANDARDIZE({ErrorFunction(upperOperand)},{ErrorFunction(lowerOperand)},1)";
        var result = ErrorIntervalCases(lowerOperand, upperOperand, across, sameSign);
        // Calc reads the upper endpoint before the lower one.
        return $"IF(ISERROR({upperOperand}),{upperOperand},{result})";
    }

    private static string ErrorIntervalCases(string start, string end, string across, string sameSign)
    {
        // For tiny endpoints the integral is linear to binary64 precision. Subtract after scaling
        // so the final multiplication is the first operation that can produce a subnormal value.
        var tiny = $"STANDARDIZE({end}*2^512,{start}*2^512,1)*(2/SQRT(PI()))*2^-512";
        return $"IF((ABS({start})<1E-100)*(ABS({end})<1E-100),{tiny},IF(SIGN({start})*SIGN({end})<=0,{across},{sameSign}))";
    }

    private static string ErrorIntervalQuadrature(string width, string lower, bool vectorized)
    {
        // Six-point Gauss–Legendre quadrature on [0, 1], after factoring out exp(-lower^2).
        const string firstWeight = "0.08566224618958517", firstLeft = "0.03376524289842399", firstRight = "0.966234757101576";
        const string secondWeight = "0.1803807865240693", secondLeft = "0.1693953067668677", secondRight = "0.8306046932331323";
        const string thirdWeight = "0.2339569672863455", thirdLeft = "0.3806904069584015", thirdRight = "0.6193095930415985";
        if (vectorized)
        {
            // A compact array term keeps the repeated expressions out of Calc's defined name.
            var weights = $"{{{firstWeight},{firstWeight},{secondWeight},{secondWeight},{thirdWeight},{thirdWeight}}}";
            var nodes = $"{{{firstLeft},{firstRight},{secondLeft},{secondRight},{thirdLeft},{thirdRight}}}";
            return $"SUMPRODUCT({weights},{At(nodes)})";
        }
        return $"({Pair(firstWeight, firstLeft, firstRight)}+{Pair(secondWeight, secondLeft, secondRight)}+{Pair(thirdWeight, thirdLeft, thirdRight)})";

        string Pair(string weight, string left, string right) => $"{weight}*({At(left)}+{At(right)})";
        string At(string node) => $"EXP(-{width}*{node}*(2*{lower}+{width}*{node}))";
    }
}
