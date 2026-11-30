namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindBinaryScale(LetScope scope, string stem, string magnitude)
        => scope.Bind(stem, $"POWER(2,IF(SIGN({magnitude})=0,0,MAX(-1022,MIN(1023,INT(LOG({magnitude},2))))))");

    private static string BindShiftedNumbers(LetScope scope, string data, string scale, string centeredAnchor)
        => scope.Bind("shifted", $"IF(ISNUMBER({data}),STANDARDIZE({data}/{scale},{centeredAnchor},1),0)");

    private static string ShiftedSumSquares(string shifted, string data, string mean)
        => $"SUMSQ(IF(ISNUMBER({data}),STANDARDIZE({shifted},{mean},1),0))";
}
