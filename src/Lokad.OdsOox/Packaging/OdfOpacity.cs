using System.Globalization;

namespace Lokad.OdsOox;

internal static class OdfOpacity
{
    public static int Read(string value, ConversionContext context)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        if (text.IsEmpty || text[^1] != '%') { context.Invalid("An opacity requires a percentage from zero to one hundred."); }
        var number = text[..^1];
        if (OdfLexical.SignedDecimal(number, context.CancellationToken) != DecimalSyntax.Valid || number[0] == '+')
        { context.Invalid("The opacity percentage is malformed."); }
        var negative = number[0] == '-';
        if (negative) { number = number[1..]; }
        var point = number.IndexOf('.');
        var whole = (point < 0 ? number : number[..point]).TrimStart('0');
        var fraction = (point < 0 ? ReadOnlySpan<char>.Empty : number[(point + 1)..]).TrimEnd('0');
        if (whole.Length > 2 && !whole.SequenceEqual("100"))
        { context.Invalid("An opacity must be a percentage from zero to one hundred."); }
        var integral = whole.IsEmpty ? 0 : int.Parse(whole, CultureInfo.InvariantCulture);
        if (negative && (integral != 0 || !fraction.IsEmpty) || integral == 100 && !fraction.IsEmpty)
        { context.Invalid("An opacity must be a percentage from zero to one hundred."); }
        // Check the original digits before any numeric conversion can round a tiny value to zero.
        if (fraction.Length > 3)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Opacity precision exceeds the native one-thousandth of a percent."); }
        var fractional = 0;
        foreach (var digit in fraction) { fractional = fractional * 10 + digit - '0'; }
        for (var index = fraction.Length; index < 3; index++) { fractional *= 10; }
        return integral * 1000 + fractional;
    }
}
