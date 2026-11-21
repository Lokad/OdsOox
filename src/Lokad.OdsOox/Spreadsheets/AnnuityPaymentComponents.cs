namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindPaymentComponent(LetScope scope, bool interest, string rate, string period, string periods,
        string present, string future, string advance)
    {
        var basis = scope.Bind("base", $"STANDARDIZE(1,-{rate},1)");
        var due = scope.Bind("due", $"--({advance}<>0)");
        var elapsed = scope.Bind("elapsed", $"STANDARDIZE({period},1,1)");
        var left = scope.Bind("left", $"STANDARDIZE({periods},{period},1)");
        var first = scope.Bind("first", $"SIGN({elapsed})=0");
        var invalid = $"OR(SIGN({elapsed})<0,SIGN({left})<0)";
        var remaining = scope.Bind("remaining", $"1+{left}");

        // Use decaying exponentials on both sides of the zero-rate limit.
        var growing = scope.Bind("growing", $"{rate}>0");
        var small = scope.Bind("small", $"ABS({rate})<1E-4");
        var logarithm = scope.Bind("log", $"LN({basis})");
        var logRatio = scope.Bind("logratio", $"IF({small},{LogOnePlusRatioSeries(rate)},{logarithm}/{rate})");
        var logChange = scope.Bind("change", $"IF({small},{rate}*{logRatio},{logarithm})");
        var log = scope.Bind("decay", $"-ABS({logChange})");
        var whole = scope.Bind("whole", DecayTerm(periods));
        var smallWhole = scope.Bind("near", $"ABS({whole})<1E-4");

        string result;
        if (interest)
        {
            // Weight each balance by its share of the annuity factor. Computing the
            // weights directly preserves interest at small rates and long terms.
            var elapsedTerm = scope.Bind("past", DecayTerm(elapsed));
            var remainingTerm = scope.Bind("rest", DecayTerm(remaining));
            var elapsedCorrection = scope.Bind("et", ExpMinusOneRatioCorrection(elapsedTerm));
            var remainingCorrection = scope.Bind("rt", ExpMinusOneRatioCorrection(remainingTerm));
            var denominator = scope.Bind("den", $"1-EXP({whole})");
            var presentWeight = scope.Bind("pw", AnnuityGrowthGap(remainingTerm, remainingCorrection));
            var futureWeight = scope.Bind("fw", AnnuityGrowthGap(elapsedTerm, elapsedCorrection));
            var presentDecay = scope.Bind("pd", $"IF({growing},0,{elapsedTerm})");
            var futureDecay = scope.Bind("fd", $"IF({growing},{remainingTerm},0)");
            var presentShare = scope.Bind("ps", ApplyGrowth("pv", present, presentWeight, denominator, presentDecay));
            var futureShare = scope.Bind("fs", ApplyGrowth("fv", future, futureWeight, denominator, futureDecay));

            // Keep the first correction to the linear weights separate so it
            // survives when the two uncorrected balances cancel exactly.
            var presentLinear = scope.Bind("pl", $"{present}*({remaining}/{periods})");
            var futureLinear = scope.Bind("fl", $"{future}*({elapsed}/{periods})");
            var linear = scope.Bind("lin", $"STANDARDIZE({presentLinear},{futureLinear},1)");
            var cross = scope.Bind("cross", $"(1+{elapsedCorrection})*(1+{remainingCorrection})");
            var presentCorrection = $"{presentLinear}*({remainingCorrection}+{presentDecay}*{cross})";
            var futureCorrection = $"{futureLinear}*({elapsedCorrection}+{futureDecay}*{cross})";
            var correction = scope.Bind("corr", $"STANDARDIZE({presentCorrection},{futureCorrection},1)");
            var near = $"STANDARDIZE({linear},-{correction},1)/({ExpMinusOneRatioSeries(whole)})";
            var outstanding = scope.Bind("balance", $"IF({smallWhole},{near},STANDARDIZE({presentShare},{futureShare},1))");
            var part = $"(-{rate}/IF({due}=0,1,{basis}))*{outstanding}";
            var later = $"IF({basis}>0,{part},IF(AND({basis}=0,{due}=0),-{future},#NUM!))";
            result = $"IF({first},IF({due}=0,-{rate}*{present},0),{later})";
        }
        else
        {
            // Principal is proportional to the sum of the two balances. Taking
            // payment minus interest loses small principal at long horizons.
            var firstAdvance = scope.Bind("firstdue", $"AND({first},{due}<>0)");
            var discountDirectly = scope.Bind("direct", $"AND({firstAdvance},NOT({smallWhole}))");
            var discounted = scope.Bind("secondary", $"IF({growing},{future},{present})");
            var discountedBalance = ApplyGrowth("df", discounted, "1", "1", whole);
            var firstBalance = scope.Bind("bal1", $"IF(AND({discountDirectly},NOT({growing})),{future},{present})");
            var secondBalance = scope.Bind("bal2", $"IF({discountDirectly},{discountedBalance},{future})");
            var total = scope.Bind("sum", $"STANDARDIZE({firstBalance},-{secondBalance},1)");
            var cashScale = scope.Bind("scale", $"IF(ISERROR({total}),2,1)");
            var sum = scope.Bind("scaled", $"IFERROR({total},STANDARDIZE({firstBalance}/2,-{secondBalance}/2,1))");
            var series = scope.Bind("series", ExpMinusOneRatioSeries(whole));
            var cash = scope.Bind("cash", $"IF(AND({firstAdvance},{smallWhole}),STANDARDIZE({sum},-(({discounted}/{cashScale})*{whole}*{series}),1),{sum})");
            var numerator = scope.Bind("num", $"IF({smallWhole},1,ABS({rate}))");
            var denominator = scope.Bind("den", $"IF({smallWhole},{periods}*{logRatio}*{series},1-EXP({whole}))");
            var exponent = scope.Bind("exp", $"IF({firstAdvance},-{logChange},{DecayTerm($"IF({growing},{remaining}+{due},{elapsed}-{due})")})");
            var part = ApplyGrowth("principal", cash, numerator, denominator, exponent);
            var positiveBase = $"-({part})*{cashScale}";
            var zeroBase = $"IF({due}=0,IF({first},STANDARDIZE(-{future},{present},1),0),#NUM!)";
            result = $"IF({basis}>0,{positiveBase},IF({basis}=0,{zeroBase},#NUM!))";
        }

        return $"IF({invalid},#VALUE!,IFERROR({result},#NUM!))";

        string DecayTerm(string count) => AnnuityDecayTerm(count, log);

        string ApplyGrowth(string stem, string value, string numerator, string denominator, string exponent)
            => BindScaledAnnuityGrowth(scope, stem, value, numerator, denominator, exponent);
    }

    // Beyond this decay even the product of two finite binary64 values underflows.
    private static string AnnuityDecayTerm(string count, string log) => $"IFERROR(MAX(-4096,({count})*{log}),-4096)";

    private static string AnnuityGrowthGap(string term, string correction) => $"IF(ABS({term})<1E-4,-{term}*(1+{correction}),1-EXP({term}))";

    private static string BindScaledAnnuityGrowth(LetScope scope, string stem, string value, string numerator,
        string denominator, string exponent)
    {
        // Recover representable results when an intermediate ratio or
        // exponential overflows or underflows on its own.
        var product = scope.Bind(stem, $"{value}*EXP({exponent})*({numerator}/{denominator})");
        var scaled = $"SIGN({value})*EXP(LN(ABS({value}))+LN({numerator})-LN({denominator})+({exponent}))";
        return $"IF(OR({value}=0,{numerator}=0),0,IF(IFERROR({product}<>0,FALSE()),{product},{scaled}))";
    }
}
