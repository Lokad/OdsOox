namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindInvestmentGrowth(LetScope scope, bool solveRate, string first, string present, string future)
    {
        var current = scope.Bind("current", $"ABS({present})");
        var target = scope.Bind("target", $"ABS({future})");
        // A binary scale keeps the difference of nearby normal inputs from becoming subnormal.
        var scale = scope.Bind("scale", $"IF(MAX({current},{target})<1E-280,POWER(2,512),1)");
        var relative = scope.Bind("relative", $"STANDARDIZE({target}*{scale},{current}*{scale},{current}*{scale})");
        var nearby = $"IFERROR(AND({relative}>=-0.5,{relative}<=1),FALSE())";
        // The relative difference avoids cancellation. Separate logarithms avoid overflow from distant ratios.
        var growth = scope.Bind("growth", $"IF({nearby},{LogOnePlus(relative)},STANDARDIZE(LN({target}),LN({current}),1))");

        if (!solveRate)
        {
            var periodGrowth = scope.Bind("periodgrowth", LogOnePlus(first));
            var invalid = $"OR(SIGN({first})<=0,SIGN({present})<=0,SIGN({future})<=0)";
            return $"IF({invalid},#VALUE!,IFERROR({growth}/{periodGrowth},#NUM!))";
        }

        var power = BindRoundedReciprocal(scope, first);
        // Every representable integer at or above 2^53 is even. Below it the
        // residual distinguishes exact odd and even exponents from fractions.
        var parityOperand = scope.Bind("parityoperand", $"IF(SIGN(STANDARDIZE({power},POWER(2,53),1))<0,{power},0)");
        var residual = scope.Bind("residual", ParityResidual(parityOperand));
        // Below exp(-40) either signed magnitude rounds to the same result after subtracting one.
        var exponent = scope.Bind("exponent", $"IF(-{growth}/40>{first},-40,{growth}/{first})");
        var change = scope.Bind("change", $"IF(ABS({exponent})<1E-4,{exponent}*({ExpMinusOneRatioSeries(exponent)}),"
            + $"STANDARDIZE(EXP({exponent}),1,1))");
        var signed = $"IF(SIGN({residual})=0,{change},IF(SIGN(STANDARDIZE(ABS({residual}),1,1))=0,-EXP({exponent})-1,#NUM!))";
        var result = $"IF(SIGN({present})=SIGN({future}),{change},{signed})";
        return $"IF(OR(SIGN({first})<=0,SIGN({present})=0),#VALUE!,IF(SIGN({future})=0,-1,IFERROR({result},#NUM!)))";

        static string LogOnePlus(string value) => $"IF(ABS({value})<1E-4,{value}*({LogOnePlusRatioSeries(value)}),LN(STANDARDIZE(1,-{value},1)))";
    }

    private static string BindRoundedReciprocal(LetScope scope, string periods)
    {
        var approximation = scope.Bind("reciprocal", $"1/{periods}");
        // Correct division near an integer where a one-ULP error changes the domain or sign.
        // Outside this interval the reciprocal is fractional or beyond the last odd integer.
        var needsCorrection = scope.Bind("correct", $"AND({approximation}>=0.5,{approximation}<POWER(2,54))");
        var estimate = scope.Bind("estimate", $"IF({needsCorrection},{approximation},1)");
        var divisor = scope.Bind("divisor", $"IF({needsCorrection},{periods},1)");
        var (estimateHigh, estimateLow) = BindSignificandParts(scope, "reciprocal", estimate);
        var (divisorHigh, divisorLow) = BindSignificandParts(scope, "divisor", divisor);
        var product = scope.Bind("product", $"{estimate}*{divisor}");
        var cross = Difference(Difference(Difference(product, $"{estimateHigh}*{divisorHigh}"),
            $"{estimateLow}*{divisorHigh}"), $"{estimateHigh}*{divisorLow}");
        var remainder = scope.Bind("producterror", Difference($"{estimateLow}*{divisorLow}", cross));
        var leading = scope.Bind("leading", Difference("1", product));
        var direction = scope.Bind("direction", $"SIGN({Difference(leading, remainder)})");

        var binaryScale = scope.Bind("scaleguess", $"POWER(2,INT(LOG({estimate},2)))");
        var scale = scope.Bind("powerscale", $"IF(SIGN({Difference(estimate, binaryScale)})<0,{binaryScale}/2,"
            + $"IF(SIGN({Difference(estimate, $"2*{binaryScale}")})>=0,2*{binaryScale},{binaryScale}))");
        // The distance to the next smaller double is halved at a power of two.
        var step = scope.Bind("step", $"{scale}*POWER(2,IF(AND({direction}<0,SIGN({Difference(estimate, scale)})=0),-53,-52))");
        var midpoint = $"{direction}*{divisor}*{step}/2";
        var comparison = scope.Bind("midpoint", $"SIGN({Difference(Difference(leading, midpoint), remainder)})*{direction}");
        var odd = $"ABS({ParityResidual($"{estimate}/{step}")})=1";
        var adjust = $"IF(OR({comparison}>0,AND({comparison}=0,{odd})),{direction}*{step},0)";
        return scope.Bind("power", $"IF({needsCorrection},{Difference(estimate, $"-({adjust})")},{approximation})");

        static string Difference(string left, string right) => $"STANDARDIZE({left},{right},1)";
    }
}
