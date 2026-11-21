namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindDepreciation(LetScope scope, string cost, string salvage, string life, string? period)
    {
        var (basis, basisPower, _) = BindScaledFinanceDifference(scope, "basis", cost, salvage, minimumUnit: false);
        var (scaledLife, lifePower) = BindNormalizedFinanceNumber(scope, "life", life);
        if (period is null)
        {
            var straightLine = BindRestoredFinanceValue(scope, $"{basis}/{scaledLife}", $"{basisPower}-{lifePower}");
            return $"IF(SIGN({life})=0,#DIV/0!,IFERROR({straightLine},#NUM!))";
        }

        var next = scope.Bind("next", $"STANDARDIZE(1,-{life},1)");
        var (scaledNext, nextPower) = BindNormalizedFinanceNumber(scope, "next", next);
        var (tail, tailPower, tailScale) = BindScaledFinanceDifference(scope, "tail", life, period, minimumUnit: true);
        // Keep the error from subtracting the periods in case adding one cancels the leading difference.
        // Equal periods give a tail of exactly one even when its scaled value would be subnormal.
        var remainder = BindSumRemainder(scope, "tail", $"{life}/{tailScale}", $"-({period}/{tailScale})", tail);
        var equalPeriods = scope.Bind("equal", $"SIGN({tail})=0");
        var remaining = scope.Bind("remaining", $"IF({equalPeriods},1,STANDARDIZE(STANDARDIZE({tail},-1/{tailScale},1),-{remainder},1))");
        var (scaledRemaining, remainingPower) = BindNormalizedFinanceNumber(scope, "remaining", remaining);
        var exponent = $"{basisPower}+{remainingPower}+IF({equalPeriods},0,{tailPower})-{lifePower}-{nextPower}";
        var value = BindRestoredFinanceValue(scope, $"2*{basis}*{scaledRemaining}/{scaledLife}/{scaledNext}", exponent);
        return $"IF(OR(SIGN({life})=0,SIGN({next})=0),#NUM!,IFERROR({value},#NUM!))";
    }
}
