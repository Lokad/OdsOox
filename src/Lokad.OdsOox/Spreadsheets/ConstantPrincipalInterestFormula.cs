namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string BindConstantPrincipalInterest(LetScope scope, string rate, string period, string total, string principal)
    {
        var (scaledRate, ratePower) = BindNormalizedFinanceNumber(scope, "rate", rate);
        var (scaledPrincipal, principalPower) = BindNormalizedFinanceNumber(scope, "principal", principal);
        var (scaledTotal, totalPower) = BindNormalizedFinanceNumber(scope, "total", total);

        // Share a binary scale before subtracting the periods so nearby values
        // retain their difference and opposite-sign values cannot overflow.
        var (difference, differencePower, _) = BindScaledFinanceDifference(scope, "difference", period, total, minimumUnit: false);

        var value = BindRestoredFinanceValue(scope, $"{scaledPrincipal}*{scaledRate}*{difference}/{scaledTotal}",
            $"{principalPower}+{ratePower}+{differencePower}-{totalPower}");
        return $"IF(SIGN({total})=0,#NUM!,IFERROR({value},#NUM!))";
    }
}
