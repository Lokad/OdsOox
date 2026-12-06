namespace Lokad.OdsOox;

internal static class SpreadsheetConditionSyntax
{
    public static string? ReadOperator(ref ReadOnlySpan<char> source, string stem)
    {
        if (!source.StartsWith(stem, StringComparison.Ordinal)) { return null; }
        var tail = source[stem.Length..];
        string? operation;
        if (Take(ref tail, "-is-not-between(")) { operation = "notBetween"; }
        else if (Take(ref tail, "-is-between(")) { operation = "between"; }
        else if (Take(ref tail, "()")) { operation = ReadComparison(ref tail); }
        else { return null; }

        if (operation is not null) { source = tail; }
        return operation;
    }

    public static bool Take(ref ReadOnlySpan<char> source, string token)
    {
        if (!source.StartsWith(token, StringComparison.Ordinal)) { return false; }
        source = source[token.Length..].TrimStart();
        return true;
    }

    private static string? ReadComparison(ref ReadOnlySpan<char> source)
    {
        if (Take(ref source, ">=")) { return "greaterThanOrEqual"; }
        if (Take(ref source, "<=")) { return "lessThanOrEqual"; }
        if (Take(ref source, "!=")) { return "notEqual"; }
        if (Take(ref source, ">")) { return "greaterThan"; }
        if (Take(ref source, "<")) { return "lessThan"; }
        if (Take(ref source, "=")) { return "equal"; }
        return null;
    }
}
