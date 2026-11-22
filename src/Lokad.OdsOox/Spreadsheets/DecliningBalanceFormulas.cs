namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DecliningBalanceBindingPrefix = "_xlpm.D";
    private int decliningBalanceBindings;

    private string NextDecliningBalanceBinding() => DecliningBalanceBindingPrefix + XlsxWriter.ColumnName(++decliningBalanceBindings);

    private static string BindFixedDecliningBalance(LetScope scope, string cost, string salvage, string life, string period, string? months)
    {
        var wholeMonths = months is null ? "12" : BindApproximateFloorOfBoundedMagnitude(scope, "months",
            scope.Bind("boundedmonths", $"MAX(0,MIN(13,{months}))"));
        var invalidSign = $"OR(SIGN({cost})<=0,SIGN({salvage})<0,SIGN({life})<=0,SIGN({period})<=0)";
        var invalidBounds = $"OR({CompareFinance(salvage, cost)}>0,{CompareFinance(life, "1200")}>0,"
            + $"{CompareFinance(period, $"{life}+1")}>0,{wholeMonths}<1,{wholeMonths}>12)";

        var logRatio = BindFinanceLogRatio(scope, cost, salvage);
        var term = scope.Bind("term", $"IFERROR(MAX(-4096,{logRatio}/{life}),-4096)");
        var rate = scope.Bind("rate", $"IF(SIGN({salvage})=0,1,IF(ABS({term})<1E-4,"
            + $"-{term}*({ExpMinusOneRatioSeries(term)}),STANDARDIZE(1,EXP({term}),1)))");
        var thousandths = scope.Bind("thousandths", $"{rate}*1000+0.5");
        var rounded = BindApproximateFloorOfBoundedMagnitude(scope, "rate", thousandths);
        var fixedRate = scope.Bind("fixedrate", $"{rounded}/1000");

        var fraction = scope.Bind("fraction", $"{wholeMonths}/12");
        var firstRate = scope.Bind("firstrate", $"{fixedRate}*{fraction}");
        var firstOpening = scope.Bind("firstopening", $"{cost}*STANDARDIZE(1,{firstRate},1)");
        var last = scope.Bind("last", $"{CompareFinance(period, life)}>0");
        var boundedPeriod = scope.Bind("boundedperiod", $"MAX(0,MIN(1202,{period}))");
        var completed = scope.Bind("completed", $"MAX(0,MIN({life},{period},1200))");
        var wholePeriod = BindApproximateFloorOfBoundedMagnitude(scope, "period", boundedPeriod);
        var wholeCompleted = BindApproximateFloorOfBoundedMagnitude(scope, "completed", completed);
        var elapsed = scope.Bind("elapsed", $"MAX(0,{wholeCompleted}-IF({last},1,2))");
        var retention = scope.Bind("retention", $"STANDARDIZE(1,{fixedRate},1)");
        var decay = scope.Bind("decay", AnnuityDecayTerm(elapsed, $"LN({retention})"));
        var opening = DecliningBookValue(firstOpening, decay, $"POWER({retention},{elapsed})");
        var book = scope.Bind("book", $"IF({elapsed}=0,{firstOpening},IF({fixedRate}=1,0,{opening}))");
        var annual = $"{book}*{fixedRate}*IF({last},(12-{wholeMonths})/12,1)";
        // Calc selects the first-period amount before testing for a final partial period.
        var result = $"IF({wholePeriod}=1,{cost}*{firstRate},IF(OR({wholeCompleted}>=2,{last}),{annual},0))";
        return $"IF(IF({invalidSign},TRUE(),{invalidBounds}),#VALUE!,IFERROR({result},#NUM!))";
    }

    private static string BindDecliningBalance(LetScope scope, string cost, string salvage, string life, string period, string factor)
    {
        var invalidSign = $"OR(SIGN({cost})<0,SIGN({salvage})<0,SIGN({life})<=0,SIGN({factor})<=0,{CompareFinance(period, "1")}<0)";
        var invalidBounds = $"OR({CompareFinance(salvage, cost)}>0,{CompareFinance(period, life)}>0)";
        var elapsed = scope.Bind("elapsed", $"STANDARDIZE({period},1,1)");
        var rate = scope.Bind("rate", $"{factor}/{life}");
        var small = scope.Bind("small", $"{rate}<1E-4");
        var retention = scope.Bind("retention", $"STANDARDIZE({life},{factor},{life})");
        // The product with elapsed periods can be normal even when the rate is subnormal.
        var weighted = scope.Bind("weighted", $"IF({rate}>=POWER(2,-1022),{elapsed}*{rate},({elapsed}/{life})*{factor})");
        // Correct the rounded retention before multiplying its logarithm by a long horizon.
        var remainder = scope.Bind("remainder", $"STANDARDIZE({rate},STANDARDIZE(1,{retention},1),1)");
        var adjust = scope.Bind("adjust", $"AND({rate}<0.5,SIGN({remainder})<>0)");
        var logarithm = scope.Bind("log", $"IF({adjust},STANDARDIZE(LN({retention}),{remainder}/{retention},1),LN({retention}))");
        var ordinaryDecay = AnnuityDecayTerm(elapsed, logarithm);
        var decay = scope.Bind("decay", $"IF({small},-{weighted}*({LogOnePlusRatioSeries($"(-{rate})")}),{ordinaryDecay})");
        var growth = $"IF(OR({small},AND({adjust},{elapsed}>128)),EXP({decay}),POWER({retention},{elapsed}))";
        var opening = scope.Bind("opening", DecliningBookValue(cost, decay, growth));
        var (bookValue, bookPower) = BindNormalizedFinanceNumber(scope, "book", opening, pointwise: false);
        var (factorValue, factorPower) = BindNormalizedFinanceNumber(scope, "factor", factor, pointwise: false);
        var (lifeValue, lifePower) = BindNormalizedFinanceNumber(scope, "life", life, pointwise: false);
        var amount = BindRestoredFinanceValue(scope, $"{bookValue}*{factorValue}/{lifeValue}", $"{bookPower}+{factorPower}-{lifePower}");
        var basis = scope.Bind("basis", $"STANDARDIZE({cost},{salvage},1)");
        var limited = $"MAX(0,MIN({amount},STANDARDIZE({opening},{salvage},1)))";
        var capped = $"{CompareFinance(factor, life)}>=0";
        var result = $"IF(SIGN({basis})=0,0,IF({capped},IF(SIGN({elapsed})=0,{basis},0),{limited}))";
        return $"IF(IF({invalidSign},TRUE(),{invalidBounds}),#VALUE!,IFERROR({result},#NUM!))";
    }

    private static string DecliningBookValue(string cost, string decay, string growth)
        => $"IF(SIGN({cost})=0,0,IF({decay}<-700,EXP(LN({cost})+{decay}),{cost}*({growth})))";

    private static string CompareFinance(string left, string right) => $"SIGN(STANDARDIZE({left},{right},1))";
}
