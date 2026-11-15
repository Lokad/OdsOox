using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class ImageOpacity
{
    public static int Read(string value, ConversionContext context)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        if (text.IsEmpty || text[^1] != '%') { context.Invalid("An image opacity requires a percentage from zero to one hundred."); }
        var number = text[..^1];
        if (OdfLexical.SignedDecimal(number, context.CancellationToken) != DecimalSyntax.Valid)
        { context.Invalid("The image opacity percentage is malformed."); }
        var point = number.IndexOf('.');
        var whole = point < 0 ? number : number[..point];
        var fraction = point < 0 ? ReadOnlySpan<char>.Empty : number[(point + 1)..];
        if (whole.IndexOfAnyExceptInRange('0', '9') >= 0 || whole.Length > 2 && !whole.SequenceEqual("100"))
        { context.Invalid("An image opacity must be an unsigned percentage from zero to one hundred."); }
        var integral = whole.IsEmpty ? 0 : int.Parse(whole, CultureInfo.InvariantCulture);
        fraction = fraction.TrimEnd('0');
        if (integral == 100 && !fraction.IsEmpty) { context.Invalid("An image opacity cannot exceed one hundred percent."); }
        // Check the original digits before any numeric conversion can round a tiny value to zero.
        if (fraction.Length > 3)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Image opacity precision exceeds the native one-thousandth of a percent."); }
        var fractional = 0;
        foreach (var digit in fraction) { fractional = fractional * 10 + digit - '0'; }
        for (var i = fraction.Length; i < 3; i++) { fractional *= 10; }
        return integral * 1000 + fractional;
    }

    public static async Task WriteAsync(XmlWriter writer, int opacity)
    {
        if (opacity == 100000) { return; }
        await writer.WriteStartElementAsync("a", "alphaModFix", "http://schemas.openxmlformats.org/drawingml/2006/main").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "amt", null, opacity.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
