namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindCumulativePayment(LetScope scope, bool interest, string rate, string periods,
        string present, string first, string last, string advance)
    {
        var start = BindApproximateFloorOfMagnitude(scope, "start", first, Binary64IntegralLimit, pointwise: false);
        var end = BindApproximateFloorOfMagnitude(scope, "end", last, Binary64IntegralLimit, pointwise: false);
        var tail = scope.Bind("tail", $"STANDARDIZE(MAX(0,{periods}),{end},1)");
        var firstAdvance = $"AND({advance}=1,{start}=1)";
        var interval = $"1+STANDARDIZE({end},{start},1)";
        var length = scope.Bind("length", interest ? $"IF({firstAdvance},STANDARDIZE({end},1,1),{interval})" : interval);

        var baseExpression = $"STANDARDIZE(1,-{rate},1)";
        var basis = interest ? baseExpression : scope.Bind("base", baseExpression);
        var log = scope.Bind("log", $"LN({basis})");
        var smallRate = scope.Bind("small", $"{rate}<1E-4");
        var logRatio = scope.Bind("ratio", $"IF({smallRate},{LogOnePlusRatioSeries(rate)},{log}/{rate})");
        var logChange = scope.Bind("change", $"IF({smallRate},{rate}*{logRatio},{log})");
        var decay = $"(-{logChange})";
        var whole = scope.Bind("whole", AnnuityDecayTerm(periods, decay));
        var span = scope.Bind("span", AnnuityDecayTerm(length, decay));
        var smallWhole = scope.Bind("near", $"ABS({whole})<1E-4");
        var wholeSeries = $"({ExpMinusOneRatioSeries(whole)})";
        var spanFactor = interest ? scope.Bind("spanfactor", ExpMinusOneRatioCorrectionFactor(span))
            : $"({ExpMinusOneRatioCorrectionFactor(span)})";
        var spanCorrection = scope.Bind("spancorr", $"{span}*{spanFactor}");

        string result;
        if (interest)
        {
            // Interest uses the complement of the discounted principal factor.
            // Expand that complement into three terms to avoid subtracting two large sums.
            var tailTerm = scope.Bind("tailterm", AnnuityDecayTerm(tail, decay));
            var tailCorrection = scope.Bind("tailcorr", ExpMinusOneRatioCorrection(tailTerm));
            var tailGap = AnnuityGrowthGap(tailTerm, tailCorrection);
            var logFactor = scope.Bind("logfactor", $"-({LogOnePlusRatioCorrectionFactor(rate)})");
            // Double the corrections before multiplying by a tiny rate. Each
            // half may be subnormal even when their sum is a normal number.
            var doubledLogGap = scope.Bind("loggap", $"IF({smallRate},{rate}*(2*{logFactor}),2*(1-{logRatio}))");
            var doubledSpanGap = scope.Bind("spandiff", $"IF(ABS({span})<1E-4,-{span}*(2*{spanFactor}),2*(1-IFERROR((1-EXP({span}))/({length}*{logChange}),0)))");
            var correction = $"({doubledLogGap}+{logRatio}*({doubledSpanGap}+(2-{doubledSpanGap})*{tailGap}))/2";

            // Factor out the rate and normalize by the period count while the
            // horizon is near zero. The individual corrections can underflow.
            var near = $"{logFactor}/{periods}+{logRatio}*{logRatio}*"
                + $"(({length}/{periods})*{spanFactor}+(1+{spanCorrection})*({tail}/{periods})*(1+{tailCorrection}))";
            var cash = scope.Bind("cash", $"{present}*IF({smallWhole},{near},{correction})");
            var numerator = scope.Bind("num", $"IF({smallWhole},{length}*{rate},{length})");
            var denominator = scope.Bind("den", $"IF({smallWhole},{logRatio}*{wholeSeries},1-EXP({whole}))");
            var exponent = scope.Bind("exp", $"IF({smallWhole},0,LN({rate}))-{advance}*{logChange}");
            var part = BindScaledAnnuityGrowth(scope, "interest", cash, numerator, denominator, exponent);
            result = $"IF({length}=0,0,-({part}))";
        }
        else
        {
            // Sum the geometric principal payments directly. The first payment in
            // advance is entirely principal and contributes its extra rate term.
            var spanGap = AnnuityGrowthGap(span, spanCorrection);
            var numerator = scope.Bind("num", $"IF({smallWhole},{length}*(1+{spanCorrection}),{spanGap})");
            var denominator = scope.Bind("den", $"IF({smallWhole},{periods}*{wholeSeries},1-EXP({whole}))");
            var exponent = scope.Bind("exp", AnnuityDecayTerm($"{tail}+{advance}", decay));
            var part = BindScaledAnnuityGrowth(scope, "principal", present, numerator, denominator, exponent);
            result = $"-({part})-IF({firstAdvance},{present}*({rate}/{basis}),0)";
        }

        var invalidTiming = $"AND(SIGN({advance})<>0,SIGN(STANDARDIZE({advance},1,1))<>0)";
        var invalid = $"OR({rate}<=0,{present}<=0,{first}<0,{last}<0,{start}<1,{end}<{start},SIGN({tail})<0,{invalidTiming})";
        return $"IF({invalid},#VALUE!,IFERROR({result},#NUM!))";
    }
}
