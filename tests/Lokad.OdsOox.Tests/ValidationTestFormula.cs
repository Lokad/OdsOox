namespace Lokad.OdsOox.Tests;

// Select mutation targets through policy wrappers; semantic readers verify the policy.
internal static class ValidationTestFormula
{
    public static string Body(string formula)
    {
        if (!formula.StartsWith("IF(ISBLANK(", StringComparison.Ordinal)) { return formula; }
        var condition = formula.IndexOf("),", StringComparison.Ordinal);
        var separator = condition < 0 ? -1 : formula.IndexOf(',', condition + 2);
        return separator < 0 ? formula : formula[(separator + 1)..^1];
    }

    public static string WithBody(string formula, string value)
    {
        var body = Body(formula);
        return body == formula ? value : formula[..^(body.Length + 1)] + value + ")";
    }

    public static string Name(string formula)
    { var target = Body(formula); return target[(target.LastIndexOf('!') + 1)..]; }
}
