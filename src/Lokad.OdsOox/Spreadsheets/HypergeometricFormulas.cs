using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string HypergeometricProductLimit = "512";

    private string CompileHypergeometric(MappedCall call, LetScope scope, string successes, string sample, string marked,
        string population, string cumulative, bool pointwise)
    {
        // The finite-product path binds rows and columns before the matrix multiplication.
        requiresSingleCellArray = true;
        var x = BindApproximateNonnegativeFloor(scope, "xcount", successes, Binary64IntegralLimit, pointwise);
        var n = BindApproximateNonnegativeFloor(scope, "draw", sample, Binary64IntegralLimit, pointwise);
        var m = BindApproximateNonnegativeFloor(scope, "good", marked, Binary64IntegralLimit, pointwise);
        var total = BindApproximateNonnegativeFloor(scope, "total", population, Binary64IntegralLimit, pointwise);
        var accumulation = scope.Bind("acc", $"SIGN({cumulative})<>0");
        var sampleDifference = scope.Bind("sd", $"SIGN(STANDARDIZE({total},{n},1))");
        var markedDifference = scope.Bind("md", $"STANDARDIZE({total},{m},1)");
        var drawSlack = scope.Bind("xd", $"STANDARDIZE({n},{x},1)");
        var invalid = scope.Bind("invalid", $"(SIGN({successes})<0)+(SIGN({sample})<0)+(SIGN({marked})<0)+(SIGN({population})<0)"
            + $"+(SIGN({drawSlack})<0)+({sampleDifference}<0)+(SIGN({markedDifference})<0)");
        var below = scope.Bind("below", $"SIGN(STANDARDIZE({drawSlack},{markedDifference},1))>0");
        var markedSlack = scope.Bind("ms", $"SIGN(STANDARDIZE({m},{x},1))");
        var above = scope.Bind("above", $"{markedSlack}<0");
        var endpoint = scope.Bind("end", $"({n}=0)+({m}=0)+({sampleDifference}=0)+(SIGN({markedDifference})=0)"
            + $"+{accumulation}*((SIGN({drawSlack})=0)+({markedSlack}=0))");
        var native = scope.Bind("prob", $"IF({invalid}+{below}+{above}+{endpoint},0,_xlfn.HYPGEOM.DIST({x},{n},{m},{total},{accumulation}))");
        var small = scope.Bind("small", $"(({n}<={HypergeometricProductLimit})+({m}<={HypergeometricProductLimit})"
            + $"+(STANDARDIZE({total},{n},1)<={HypergeometricProductLimit})+({markedDifference}<={HypergeometricProductLimit}))>0");
        var useProduct = scope.Bind("exact", $"ISERROR({native})*{small}");
        var fallback = CompileHypergeometricProduct(call, scope, x, n, m, total, accumulation, useProduct, pointwise);
        var probability = $"IF({useProduct},{fallback},{native})";
        return $"IF({invalid},#NUM!,IF({below},0,IF({above},--{accumulation},IF({endpoint},1,{probability}))))";
    }

    private static string CompileHypergeometricProduct(MappedCall call, LetScope outer, string x, string n, string m, string total,
        string cumulative, string active, bool pointwise)
    {
        if (!pointwise) { return BindHypergeometricProduct(outer, x, n, m, total, cumulative, active); }

        // LAMBDA parameter names use underscores rather than periods.
        var prefix = "_xlpm.hg" + call.Sequence.ToString(CultureInfo.InvariantCulture) + "_";
        string[] arguments = [x, n, m, total, cumulative, active];
        string[] parameters = [prefix + "xx", prefix + "nn", prefix + "mm", prefix + "tt", prefix + "cc", prefix + "ee"];
        var scope = new LetScope(prefix, false);
        var value = BindHypergeometricProduct(scope, parameters[0], parameters[1], parameters[2], parameters[3], parameters[4], parameters[5]);
        var body = scope.Finish(call, value);
        var shape = outer.Bind("grid", string.Join("+", arguments.Select(argument => $"0*IFERROR({argument},0)")));
        var expanded = string.Join(",", arguments.Select(argument => $"({argument}+{shape})"));
        return $"_xlfn.MAP({expanded},_xlfn.LAMBDA({string.Join(",", parameters)},{body}))";
    }

    private static string BindHypergeometricProduct(LetScope scope, string x, string n, string m, string total, string cumulative, string active)
    {
        // Swapping sample and successes preserves the mass. Taking the complement reverses the tail.
        var low = scope.Bind("lo", $"MIN({n},{m})");
        var high = scope.Bind("hi", $"MAX({n},{m})");
        var complement = scope.Bind("co", $"STANDARDIZE({total},{high},1)");
        var reverse = scope.Bind("rev", $"SIGN(STANDARDIZE({complement},{low},1))<0");
        var draws = scope.Bind("d", $"IF({reverse},{complement},{low})");
        var marked = scope.Bind("g", $"IF({reverse},{low},{high})");
        var value = scope.Bind("v", $"IF({reverse},STANDARDIZE({low},{x},1),{x})");
        var others = scope.Bind("oth", $"STANDARDIZE({total},{marked},1)");
        var lower = scope.Bind("a", $"IF({cumulative}*NOT({reverse}),MAX(0,STANDARDIZE({draws},{others},1)),{value})");
        var upper = scope.Bind("b", $"IF({cumulative}*{reverse},MIN({draws},{marked}),{value})");
        // Bound eagerly evaluated LET arrays even when the native probability succeeded.
        var width = scope.Bind("w", $"IF({active},{draws},1)");
        var rows = scope.Bind("r", $"IF({active},{upper}-{lower}+1,1)");

        // One row per probability mass and one column per draw. Sum the log factors before exponentiating.
        var k = scope.Bind("k", $"_xlfn.SEQUENCE({rows},1,IF({active},{lower},0))");
        var j = scope.Bind("j", $"_xlfn.SEQUENCE(1,{width},0)");
        var selected = scope.Bind("s", $"{j}<{k}");
        var numerator = scope.Bind("num", $"IF({active},IF({selected},{marked}-{j},{others}-({j}-{k})),1)");
        var denominator = scope.Bind("den", $"IF({active},{total}-{j},1)");
        var ratio = $"IFERROR(LN({numerator}/{denominator}),LN({numerator})-LN({denominator}))";
        var choose = $"LN(IF({selected},({draws}-{j})/({j}+1),1))";
        var ones = $"_xlfn.SEQUENCE({width},1,1,0)";
        // Rounding in the sum can move a probability just above one.
        return $"MIN(1,SUMPRODUCT(EXP(MMULT({ratio}+{choose},{ones}))))";
    }
}
