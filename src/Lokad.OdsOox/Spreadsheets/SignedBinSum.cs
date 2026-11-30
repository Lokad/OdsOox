namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const int FullSignedBinCount = 90;
    private const int SignedBinWidth = 24;
    private const string SignedBinLowestExponent = "-1074";

    private static string SignedBinExponent(string position) => $"{SignedBinLowestExponent}+{SignedBinWidth}*({position}-1)";

    private static string ClampBinaryPower(string exponent) => $"IF({exponent}<-1022,-1022,IF({exponent}>1023,1023,{exponent}))";

    private static string BindScaledBinTotal(LetScope scope, string ids, string absoluteDigits, string outputScale)
    {
        var offsets = scope.Bind("outputOffsets", $"{SignedBinExponent(ids)}-{outputScale}");
        var units = scope.Bind("outputUnits", $"IF({offsets}<-1022,0,POWER(2,{ClampBinaryPower(offsets)}))");
        return scope.Bind("total", $"SUMPRODUCT({absoluteDigits}*{units})");
    }

    private static (string Ids, string Highest, string Sign, string AbsoluteDigits) BindExactSignedBins(
        LetScope scope, string bins, string values, string observations, string weights)
    {
        // With one array column of observations, each signed bin fits in 45 bits.
        const string radix = "16777216";
        var ids = scope.Bind("ids", $"_xlfn.SEQUENCE({bins})");
        var triangle = scope.Bind("triangle", $"--({ids}>=TRANSPOSE({ids}))");
        var magnitude = scope.Bind("magnitude", $"ABS({values})");
        var approximateExponent = scope.Bind("approximateExponent", $"LOG(IF({magnitude}=0,1,{magnitude}),2)-({SignedBinLowestExponent})");

        // Select only bins that can contain an input bit. The extra bit at each
        // end covers logarithm rounding at an exact power of two.
        var low = scope.Bind("firstBin", $"IF({magnitude}=0,{bins}+1,INT(({approximateExponent}-53)/{SignedBinWidth})+1)");
        var high = scope.Bind("lastBin", $"IF({magnitude}=0,{bins}+1,INT(({approximateExponent}+1)/{SignedBinWidth})+1)");
        var starts = scope.Bind("starts", $"_xlfn.TAKE(FREQUENCY({low},{ids}),{bins})");
        var ends = scope.Bind("ends", $"_xlfn.TAKE(FREQUENCY({high},{ids}),{bins})");
        var active = scope.Bind("activeBins",
            $"_xlfn._xlws.FILTER({ids},MMULT({triangle},{starts}-{Previous(ends)})>0,1)");
        var exponents = scope.Bind("binExponents", $"TRANSPOSE({SignedBinExponent(active)})");
        var scale = scope.Bind("scale", ClampBinaryPower(exponents));
        var ceiling = scope.Bind("extractionCeiling", $"{exponents}+{SignedBinWidth + 52}");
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

        return (ids, highest, sign, absoluteDigits);

        string Previous(string vector) => $"_xlfn.VSTACK(0,_xlfn.TAKE({vector},{bins}-1))";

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
