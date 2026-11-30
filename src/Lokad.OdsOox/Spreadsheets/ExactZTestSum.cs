namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindExactZTestStatistic(LetScope scope, IReadOnlyList<string> samples, string count,
        string mean, string sigma, string enabled)
    {
        // With one array column of observations, each signed bin fits in 45 bits.
        // Include the weighted hypothesized mean in those same bins before rounding.
        const int width = 24;
        const string radix = "16777216";
        const string lowestExponent = "-1074";
        var members = samples.Select(sample =>
            $"IF(COUNT({sample})=0,0,_xlfn.TOCOL(IF(ISNUMBER({sample}),{sample},NA()),2,TRUE()))");
        // Calc reads the calculation in the outer LET. Use a minimal working
        // shape when the precision-sensitive branch is inactive.
        var bins = scope.Bind("bins", $"IF({enabled},90,2)");
        var values = scope.Bind("values", $"IF({enabled},{NativeCall("_xlfn.VSTACK", members.Append(mean))},0)");
        var observations = scope.Bind("observations", $"IF({enabled},{count},1)");
        var deviation = scope.Bind("deviation", $"IF({enabled},{sigma},1)");
        var length = scope.Bind("length", $"ROWS({values})");
        var weights = scope.Bind("weights", $"IF(_xlfn.SEQUENCE({length})={length},-{observations},1)");
        var ids = scope.Bind("ids", $"_xlfn.SEQUENCE({bins})");
        var triangle = scope.Bind("triangle", $"--({ids}>=TRANSPOSE({ids}))");
        var magnitude = scope.Bind("magnitude", $"ABS({values})");
        var approximateExponent = scope.Bind("approximateExponent", $"LOG(IF({magnitude}=0,1,{magnitude}),2)-({lowestExponent})");

        // Select only bins that can contain an input bit. The extra bit at each
        // end covers logarithm rounding at an exact power of two.
        var low = scope.Bind("firstBin", $"IF({magnitude}=0,{bins}+1,INT(({approximateExponent}-53)/{width})+1)");
        var high = scope.Bind("lastBin", $"IF({magnitude}=0,{bins}+1,INT(({approximateExponent}+1)/{width})+1)");
        var starts = scope.Bind("starts", $"_xlfn.TAKE(FREQUENCY({low},{ids}),{bins})");
        var ends = scope.Bind("ends", $"_xlfn.TAKE(FREQUENCY({high},{ids}),{bins})");
        var active = scope.Bind("activeBins",
            $"_xlfn._xlws.FILTER({ids},MMULT({triangle},{starts}-{Previous(ends)})>0,1)");
        var exponents = scope.Bind("binExponents", $"TRANSPOSE({Exponent(active)})");
        var scale = scope.Bind("scale", ClampPower(exponents));
        var ceiling = scope.Bind("extractionCeiling", $"{exponents}+{width + 52}");
        var allowed = scope.Bind("fitsSignificand",
            $"IF({ceiling}>1023,TRUE(),SIGN(STANDARDIZE({magnitude},POWER(2,IF({ceiling}>1023,1023,{ceiling})),1))<0)");
        var scaled = scope.Bind("scaledMagnitude",
            $"IF({allowed},{magnitude},0)/POWER(2,{scale})*POWER(2,{scale}-{exponents})");
        var quotient = Floor(scope.Bind("binQuotient", $"{scaled}/{radix}"));
        var digits = Floor(scope.Bind("binRemainder", $"STANDARDIZE({scaled},{quotient}*{radix},1)"));
        var used = scope.Bind("usedCoefficients", $"MMULT(TRANSPOSE({digits}*SIGN({values})),{weights})");
        var coefficients = scope.Bind("coefficients", $"MMULT(--({ids}=TRANSPOSE({active})),{used})");

        // Bias each input bin by a multiple of the radix so one unsigned carry
        // pass suffices. That bias has a simple canonical vector starting at bin two.
        var bias = scope.Bind("bias", $"2*{observations}");
        var nonnegative = scope.Bind("biasedCoefficients", $"{coefficients}+({ids}<{bins})*{bias}*{radix}");
        var upper = scope.Bind("upperDigit", $"TRUNC({nonnegative}/{radix})");
        var merged = scope.Bind("mergeDigits", $"{nonnegative}-{upper}*{radix}+{Previous(upper)}");
        var carry = scope.Bind("carry", $"TRUNC({merged}/{radix})");
        var pending = scope.Bind("pendingDigit", $"{merged}-{carry}*{radix}+{Previous(carry)}");
        var bit = Propagate($"{pending}>={radix}", $"{pending}<>16777215");
        var difference = scope.Bind("difference", $"MOD({pending}+{Previous(bit)},{radix})-({ids}>1)*{bias}");
        var highest = scope.Bind("highestBin", $"MAX(IF({difference}<>0,{ids},1))");
        var sign = scope.Bind("sign", $"SIGN(INDEX({difference},{highest},1))");
        var signedDigits = scope.Bind("signedDifference", $"{difference}*{sign}");
        var borrow = Propagate($"{signedDigits}<0", $"{signedDigits}<>0");
        var absoluteDigits = scope.Bind("absoluteDifference", $"MOD({signedDigits}-{Previous(borrow)},{radix})");

        var outputScale = scope.Bind("outputScale", $"MAX(-1022,MIN(1023,MAX({Exponent(highest)},INT(LOG({deviation},2)))))");
        var offsets = scope.Bind("outputOffsets", $"{Exponent(ids)}-{outputScale}");
        var units = scope.Bind("outputUnits", $"IF({offsets}<-1022,0,POWER(2,{ClampPower(offsets)}))");
        var total = scope.Bind("total", $"SUMPRODUCT({absoluteDigits}*{units})");
        return $"IF({sign}=0,0,{sign}*IFERROR(({total}/SQRT({observations}))/({deviation}/POWER(2,{outputScale})),40))";

        static string Exponent(string position) => $"{lowestExponent}+{width}*({position}-1)";
        string Previous(string vector) => $"_xlfn.VSTACK(0,_xlfn.TAKE({vector},{bins}-1))";
        static string ClampPower(string exponent) => $"IF({exponent}<-1022,-1022,IF({exponent}>1023,1023,{exponent}))";

        string Floor(string value)
        {
            var rounded = scope.Bind("rounded", $"STANDARDIZE({value}+{Binary64IntegralLimit},{Binary64IntegralLimit},1)");
            return scope.Bind("integerPart", $"IF({value}>={Binary64IntegralLimit},{value},{rounded}-(SIGN(STANDARDIZE({rounded},{value},1))>0))");
        }

        // Each block starts at the most recent bin that resolves the carry or
        // borrow. The remaining bins in that block copy the same bit.
        string Propagate(string bit, string changes)
        {
            var blocks = scope.Bind("blocks", $"MMULT({triangle},--({changes}))");
            return scope.Bind("propagatedBits", $"MMULT(--({blocks}=TRANSPOSE({blocks})),({changes})*({bit}))");
        }
    }
}
