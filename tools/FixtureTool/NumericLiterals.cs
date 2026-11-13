using System.Globalization;
using System.Numerics;

namespace Lokad.OdsOox.FixtureTool;

internal static class NumericLiterals
{
    public static string? Canonical(string source, bool formula)
    {
        var value = source.AsSpan().Trim();
        if (formula && value.StartsWith("=")) { value = value[1..].Trim(); }
        var e = value.IndexOfAny('e', 'E'); var exponent = BigInteger.Zero;
        if (e >= 0)
        {
            if (!BigInteger.TryParse(value[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent)) { return null; }
            value = value[..e];
        }
        var negative = value.StartsWith("-"); if (value.StartsWith("-") || value.StartsWith("+")) { value = value[1..]; }
        var dot = value.IndexOf('.');
        if (dot >= 0) { exponent -= value.Length - dot - 1; }
        var digits = value.ToString().Replace(".", "", StringComparison.Ordinal);
        if (digits.Length == 0 || digits.AsSpan().IndexOfAnyExceptInRange('0', '9') >= 0 || dot >= 0 && value[(dot + 1)..].Contains('.')) { return null; }
        digits = digits.TrimStart('0'); if (digits.Length == 0) { return "0"; }
        var trimmed = digits.TrimEnd('0'); exponent += digits.Length - trimmed.Length;
        return (negative ? "-" : "") + trimmed + "e" + exponent.ToString(CultureInfo.InvariantCulture);
    }
}
