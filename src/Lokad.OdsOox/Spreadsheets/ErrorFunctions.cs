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

        // Six-point Gauss–Legendre quadrature on [0, 1], after factoring out exp(-lower^2).
        // On the narrow branch the remaining exponent lies between -1/2 and zero.
        var first = Pair("0.08566224618958517", "0.03376524289842399", "0.966234757101576");
        var second = Pair("0.1803807865240693", "0.1693953067668677", "0.8306046932331323");
        var third = Pair("0.2339569672863455", "0.3806904069584015", "0.6193095930415985");
        var factor = scope.Bind("f", $"IF({narrow},2/SQRT(PI())*({first}+{second}+{third}),1)");
        var near = $"IF({lower}>24,EXP(LN({width})-{lower}*{lower}+LN({factor})),{width}*{factor}*EXP(-({lower}*{lower})))";
        var tail = $"STANDARDIZE({ComplementaryErrorFunction(lower)},{ComplementaryErrorFunction(upper)},1)";
        var sameSign = $"IF((SIGN({width})=0)+({lower}>28),0,SIGN({start})*SIGN({difference})*IF({narrow},{near},{tail}))";
        var across = $"STANDARDIZE({ErrorFunction(end)},{ErrorFunction(start)},1)";

        // For tiny endpoints the integral is linear to binary64 precision. Subtract after scaling
        // so the final multiplication is the first operation that can produce a subnormal value.
        var tiny = $"STANDARDIZE({end}*2^512,{start}*2^512,1)*(2/SQRT(PI()))*2^-512";
        return $"IF((ABS({start})<1E-100)*(ABS({end})<1E-100),{tiny},IF(SIGN({start})*SIGN({end})<=0,{across},{sameSign}))";

        string Pair(string weight, string left, string right) => $"{weight}*({At(left)}+{At(right)})";
        string At(string node) => $"EXP(-{width}*{node}*(2*{lower}+{width}*{node}))";
    }
}
