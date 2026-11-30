namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindDatabaseReduction(LetScope scope, string name, string selected, string column, string blanks)
    {
        var candidates = scope.Bind("candidates", $"IF({selected},IF(ISTEXT({column})+{blanks},\"\",{column}*1),\"\")");
        var firstError = scope.Bind("selectedError", $"SUMPRODUCT(IF(ISERROR({candidates}),{candidates},0))");
        var values = scope.Bind("numericValues", $"IFERROR({candidates},\"\")");
        var result = name switch
        {
            "DAVERAGE" => BindDatabaseMean(scope, values),
            "DPRODUCT" => BindDatabaseProduct(scope, values),
            "DMAX" => $"MAX({values})",
            "DMIN" => $"MIN({values})",
            "DVAR" or "DVARP" or "DSTDEV" or "DSTDEVP" => BindDatabaseDispersion(scope, name, values),
            _ => throw new InvalidOperationException("Unknown database reduction.")
        };
        return $"IF(ISERROR({firstError}),{firstError},{result})";
    }

    private static string BindDatabaseDispersion(LetScope scope, string name, string values)
    {
        var count = scope.Bind("count", $"COUNT({values})");
        var minimum = scope.Bind("minimum", $"MIN({values})");
        var maximum = scope.Bind("maximum", $"MAX({values})");
        var anchor = scope.Bind("anchor", $"IF(ABS({minimum})>ABS({maximum}),{minimum},{maximum})");
        var scale = BindBinaryScale(scope, "scale", $"ABS({anchor})");
        var centered = scope.Bind("centeredAnchor", $"{anchor}/{scale}");
        var shifted = BindShiftedNumbers(scope, values, scale, centered);
        var mean = scope.Bind("shiftedMean", $"SUMPRODUCT({shifted})/MAX(1,{count})");
        var divisor = name is "DVARP" or "DSTDEVP" ? count : scope.Bind("divisor", $"{count}-1");
        var variance = scope.Bind("variance", $"{ShiftedSumSquares(shifted, values, mean)}/MAX(1,{divisor})");
        // Take the root before restoring the exponent so a finite deviation
        // survives when the corresponding variance overflows or underflows.
        var result = name is "DSTDEV" or "DSTDEVP" ? $"SQRT({variance})*{scale}" : $"({variance}*{scale})*{scale}";
        return $"IF({divisor}<1,#DIV/0!,IFERROR({result},#NUM!))";
    }

    private static string BindDatabaseMean(LetScope scope, string values)
    {
        var numbers = scope.Bind("numbers", $"IF(ISNUMBER({values}),{values},0)");
        var count = scope.Bind("count", $"COUNT({values})");
        var magnitude = scope.Bind("maxMagnitude", $"MAX(ABS({numbers}))");
        var fractions = scope.Bind("scaledNumbers", $"{numbers}/IF({magnitude}=0,1,{magnitude})");
        var sum = scope.Bind("scaledSum", $"SUMPRODUCT({fractions})");
        var enabled = scope.Bind("exactMean", $"ABS({sum})<0.5*SUMPRODUCT(ABS({fractions}))");

        // Normalize before adding to avoid an overflowing numerator. Recover the
        // low bits from signed bins when cancellation makes that sum ill-conditioned.
        var bins = scope.Bind("bins", $"IF({enabled},{FullSignedBinCount},2)");
        var packed = scope.Bind("packedValues", $"IF({enabled},_xlfn.TOCOL(IF(ISNUMBER({values}),{values},NA()),2,TRUE()),0)");
        var observations = scope.Bind("observations", $"IF({enabled},{count},1)");
        var (ids, highest, sign, absoluteDigits) = BindExactSignedBins(scope, bins, packed, observations, $"(1+0*{packed})");
        var outputScale = scope.Bind("outputScale", $"MAX(-1022,MIN(1023,{SignedBinExponent(highest)}))");
        var total = BindScaledBinTotal(scope, ids, absoluteDigits, outputScale);
        var exact = $"{sign}*({total}/{observations})*POWER(2,{outputScale})";
        return $"IF({count}=0,#DIV/0!,IF({enabled},{exact},MAX(-1,MIN(1,{sum}/{count}))*{magnitude}))";
    }

    private static string BindDatabaseProduct(LetScope scope, string values)
    {
        var numeric = scope.Bind("isNumeric", $"ISNUMBER({values})");
        var magnitudes = scope.Bind("magnitudes", $"ABS(IF({numeric},{values},1))");
        var zero = scope.Bind("zeroFactor", $"SUMPRODUCT(--({magnitudes}=0))>0");
        var count = scope.Bind("count", $"COUNT({values})");
        var product = scope.Bind("product", $"PRODUCT({values})");
        var smallest = scope.Bind("smallestPartialProduct", $"PRODUCT(IF({magnitudes}<1,{magnitudes},1))");
        var enabled = scope.Bind("scaleProduct", $"AND(NOT({zero}),{count}>0,OR(IFERROR({product}=0,TRUE()),{smallest}/POWER(2,-1022)<1))");

        // Partial products below the normal range can lose precision even when
        // a later factor brings the result back into range. Multiply bounded
        // significands separately and use logs if that product also overflows.
        var factors = scope.Bind("factors", $"IF({enabled},{magnitudes},1)");
        var exponents = scope.Bind("factorExponents", $"INT(LOG({factors},2))");
        var scale = scope.Bind("factorScale", ClampBinaryPower(exponents));
        var significands = scope.Bind("significands", $"{factors}/POWER(2,{scale})");
        var direct = scope.Bind("significandProduct", $"PRODUCT({significands})");
        var useDirect = scope.Bind("useDirect", $"IFERROR({direct}>=POWER(2,-1022),FALSE())");
        var safe = scope.Bind("directProduct", $"IF({useDirect},{direct},1)");
        var logs = scope.Bind("logSignificands", $"IF({useDirect},0,LOG({significands},2))");
        // A sheet's worth of these quantized logarithms sums exactly in binary64.
        const string units = "67108864";
        var coarseLogs = scope.Bind("coarseLogs", $"ROUND({logs}*{units},0)");
        var coarse = scope.Bind("coarseSum", $"SUMPRODUCT({coarseLogs})/{units}");
        var residual = scope.Bind("residualSum", $"SUMPRODUCT(STANDARDIZE({logs},{coarseLogs}/{units},1))");
        var correction = scope.Bind("correction", $"IF({useDirect},{ClampBinaryPower($"INT(LOG({safe},2))")},INT({coarse}+{residual}))");
        var mantissa = scope.Bind("mantissa", $"IF({useDirect},{safe}/POWER(2,{correction}),POWER(2,STANDARDIZE({coarse},{correction},1)+{residual}))");
        var exponent = scope.Bind("productExponent", $"SUMPRODUCT({scale})+{correction}");
        var bounded = scope.Bind("boundedExponent", ClampBinaryPower(exponent));
        var sign = $"IF(MOD(SUMPRODUCT(--{numeric}*--({values}<0)),2),-1,1)";
        var scaled = $"IF({exponent}>1024,#NUM!,IF({exponent}<-1076,0,{sign}*{mantissa}*POWER(2,{exponent}-{bounded})*POWER(2,{bounded})))";
        return $"IF({zero}+({count}=0),0,IF({enabled},{scaled},{product}))";
    }
}
