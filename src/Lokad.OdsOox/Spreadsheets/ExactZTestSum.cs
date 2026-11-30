namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindExactZTestStatistic(LetScope scope, IReadOnlyList<string> samples, string count,
        string mean, string sigma, string enabled)
    {
        // Include the weighted hypothesized mean in the signed bins before rounding.
        var members = samples.Select(sample =>
            $"IF(COUNT({sample})=0,0,_xlfn.TOCOL(IF(ISNUMBER({sample}),{sample},NA()),2,TRUE()))");
        // Calc reads the calculation in the outer LET. Use a minimal working
        // shape when the precision-sensitive branch is inactive.
        var bins = scope.Bind("bins", $"IF({enabled},{FullSignedBinCount},2)");
        var values = scope.Bind("values", $"IF({enabled},{NativeCall("_xlfn.VSTACK", members.Append(mean))},0)");
        var observations = scope.Bind("observations", $"IF({enabled},{count},1)");
        var deviation = scope.Bind("deviation", $"IF({enabled},{sigma},1)");
        var length = scope.Bind("length", $"ROWS({values})");
        var weights = scope.Bind("weights", $"IF(_xlfn.SEQUENCE({length})={length},-{observations},1)");
        var (ids, highest, sign, absoluteDigits) = BindExactSignedBins(scope, bins, values, observations, weights);
        var outputScale = scope.Bind("outputScale", $"MAX(-1022,MIN(1023,MAX({SignedBinExponent(highest)},INT(LOG({deviation},2)))))");
        var total = BindScaledBinTotal(scope, ids, absoluteDigits, outputScale);
        return $"IF({sign}=0,0,{sign}*IFERROR(({total}/SQRT({observations}))/({deviation}/POWER(2,{outputScale})),40))";
    }
}
