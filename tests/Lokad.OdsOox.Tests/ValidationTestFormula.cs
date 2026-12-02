namespace Lokad.OdsOox.Tests;

// Select mutation targets through policy wrappers; semantic readers verify the policy.
internal static class ValidationTestFormula
{
    private const string IfPrefix = "IF(";

    public static string Body(string formula) =>
        FindGuardSeparators(formula) is { } guard ? formula[(guard.WhenBlankEnd + 1)..^1] : formula;

    public static string WithBody(string formula, string value) =>
        FindGuardSeparators(formula) is { } guard ? formula[..(guard.WhenBlankEnd + 1)] + value + ")" : value;

    public static string InvertBlankGuard(string formula) =>
        FindGuardSeparators(formula) is { } guard
            ? $"IF(NOT({formula[IfPrefix.Length..guard.ConditionEnd]}),{formula[(guard.WhenBlankEnd + 1)..^1]},{formula[(guard.ConditionEnd + 1)..guard.WhenBlankEnd]})"
            : formula;

    public static string Name(string formula)
    { var target = Body(formula); return target[(target.LastIndexOf('!') + 1)..]; }

    private static (int ConditionEnd, int WhenBlankEnd)? FindGuardSeparators(string formula)
    {
        if (!formula.StartsWith(IfPrefix + "ISBLANK(", StringComparison.Ordinal)) { return null; }
        var depth = 1;
        var quote = '\0';
        var conditionEnd = -1;
        var whenBlankEnd = -1;
        for (var index = IfPrefix.Length; index < formula.Length; index++)
        {
            var token = formula[index];
            if (quote != '\0')
            {
                if (token != quote) { continue; }
                if (index + 1 < formula.Length && formula[index + 1] == quote) { index++; }
                else { quote = '\0'; }
                continue;
            }
            switch (token)
            {
                case '\'' or '"': quote = token; break;
                case '(' or '[' or '{': depth++; break;
                case ')' or ']' or '}': depth--; break;
                case ',' when depth == 1:
                    if (conditionEnd < 0) { conditionEnd = index; }
                    else if (whenBlankEnd < 0) { whenBlankEnd = index; }
                    else { return null; }
                    break;
            }
            if (depth == 0)
            {
                return token == ')' && index == formula.Length - 1 && whenBlankEnd >= 0
                    ? (conditionEnd, whenBlankEnd) : null;
            }
        }
        return null;
    }
}
