namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string CompileBinomial(LetScope scope, string successes, string trials, string probability, string cumulative, bool pointwise)
    {
        var successCount = BindApproximateNonnegativeFloor(scope, "successes", successes, Binary64IntegralLimit, pointwise);
        var count = BindApproximateNonnegativeFloor(scope, "trials", trials, Binary64IntegralLimit, pointwise);
        // STANDARDIZE keeps Excel's comparisons exact at adjacent binary64 values.
        var probabilityBound = scope.Bind("max", $"SIGN(STANDARDIZE({probability},1,1))");
        var compared = scope.Bind("compared", $"SIGN(STANDARDIZE({successCount},{count},1))");
        var invalid = $"(SIGN({successes})<0)+(SIGN({trials})<0)+({compared}>0)+(SIGN({probability})<0)+({probabilityBound}>0)";
        var certain = $"--({compared}=0)";
        var impossible = $"--((({successCount}=0)+({cumulative}<>0))>0)";
        var distribution = $"_xlfn.BINOM.DIST({successCount},{count},{probability},{cumulative}<>0)";
        return $"IF({invalid},#NUM!,IF(SIGN({probability})=0,{impossible},IF({probabilityBound}=0,{certain},IF({count}=0,1,{distribution}))))";
    }

    private static string CompileBinomialRange(LetScope scope, string trials, string probability, string lower, string? upper, bool pointwise)
    {
        var count = BindApproximateNonnegativeFloor(scope, "trials", trials, Binary64IntegralLimit, pointwise);
        var first = BindApproximateNonnegativeFloor(scope, "first", lower, Binary64IntegralLimit, pointwise);
        var last = upper is null ? first : BindApproximateNonnegativeFloor(scope, "last", upper, Binary64IntegralLimit, pointwise);
        var maximum = scope.Bind("max", $"SIGN(STANDARDIZE({probability},1,1))");
        var compared = scope.Bind("compared", $"SIGN(STANDARDIZE({last},{count},1))");
        var invalid = $"(SIGN({trials})<0)+(SIGN({lower})<0)+({compared}>0)+(SIGN({probability})<0)+({maximum}>0)";
        if (upper is not null) { invalid += $"+(SIGN({upper})<0)+(SIGN(STANDARDIZE({last},{first},1))<0)"; }
        // One point uses the mass function, so a small probability never comes from subtracting tails.
        var probabilityInRange = upper is null
            ? $"_xlfn.BINOM.DIST({first},{count},{probability},FALSE())"
            : $"_xlfn.BINOM.DIST.RANGE({count},{probability},{first},{last})";
        return $"IF({invalid},#NUM!,IF(SIGN({probability})=0,--({first}=0),IF({maximum}=0,--({compared}=0),IF({count}=0,1,{probabilityInRange}))))";
    }

    private static string CompileBinomialInverse(LetScope scope, string trials, string probability, string threshold, bool pointwise)
    {
        var count = BindApproximateNonnegativeFloor(scope, "trials", trials, Binary64IntegralLimit, pointwise);
        var probabilityBound = scope.Bind("maxp", $"SIGN(STANDARDIZE({probability},1,1))");
        var thresholdBound = scope.Bind("maxa", $"SIGN(STANDARDIZE({threshold},1,1))");
        var invalid = $"(SIGN({trials})<0)+(SIGN({probability})<0)+({probabilityBound}>0)+(SIGN({threshold})<0)+({thresholdBound}>0)";
        var zero = $"({count}=0)+(SIGN({probability})=0)+(SIGN({threshold})=0)";
        var certain = $"({probabilityBound}=0)+({thresholdBound}=0)";
        return $"IF({invalid},#NUM!,IF({zero},0,IF({certain},{count},_xlfn.BINOM.INV({count},{probability},{threshold}))))";
    }

    private static string CompileNegativeBinomial(LetScope scope, string failures, string successes, string probability,
        string? cumulative, bool pointwise)
    {
        var legacy = cumulative is null;
        var failed = legacy ? BindApproximateSignedFloor(scope, "fail", failures, pointwise)
            : BindApproximateNonnegativeFloor(scope, "fail", failures, Binary64IntegralLimit, pointwise);
        var passed = legacy ? BindApproximateSignedFloor(scope, "pass", successes, pointwise)
            : BindApproximateNonnegativeFloor(scope, "pass", successes, Binary64IntegralLimit, pointwise);
        var maximum = scope.Bind("max", $"SIGN(STANDARDIZE({probability},1,1))");
        var invalidCounts = legacy ? $"IF(({failed}>1)*({passed}>1),FALSE(),{failed}+{passed}<=1)"
            : $"(SIGN({failures})<0)+(SIGN({successes})<=0)+({passed}<1)";
        var invalid = $"({invalidCounts})+(SIGN({probability})<0)+({maximum}>0)";
        var accumulated = legacy ? "FALSE()" : $"{cumulative}<>0";
        var endpoint = $"--((({failed}=0)+({accumulated}))>0)";
        var distribution = $"IF(SIGN({probability})=0,0,IF({maximum}=0,{endpoint},_xlfn.NEGBINOM.DIST({failed},{passed},{probability},{accumulated})))";
        if (legacy)
        {
            // The legacy source recurrence has no steps for negative failures and a zero factor for nonpositive successes.
            distribution = $"IF({failed}<0,POWER({probability},{passed}),IF({passed}=0,0,IF({passed}<0,IF(SIGN({probability})=0,#NUM!,0*POWER({probability},{passed})),{distribution})))";
        }
        return $"IF({invalid},#NUM!,{distribution})";
    }
}
