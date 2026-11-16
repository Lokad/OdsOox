namespace Lokad.OdsOox;

// Native underlines already follow text color and font size. Other source paints
// and thicknesses still need an explicit loss decision, even on unused styles.
internal static class OdfUnderlineDefaults
{
    public static void Read(XmlPart xml, ConversionContext context)
    {
        var value = xml.Reader.Value.AsSpan().Trim(" \t\r\n");
        if (xml.Reader.LocalName == "text-underline-color")
        {
            if (value is "font-color") { return; }
            if (value.Length != 7 || !OdfLexical.TryRgbColor(value.ToString(), out _))
            { context.Invalid("The underline color is invalid."); }
            xml.Unsupported("Separate underline colors have no preservation mapping; the native line follows its text color.");
            return;
        }
        if (value is "auto") { return; }
        if (!ValidWidth(value, context.CancellationToken)) { context.Invalid("The underline width is invalid."); }
        xml.Unsupported("Explicit underline thickness has no preservation mapping; the native line keeps automatic sizing.");
    }

    private static bool ValidWidth(ReadOnlySpan<char> value, CancellationToken cancellationToken)
    {
        if (value is "normal" or "bold" or "thin" or "medium" or "thick") { return true; }
        if (value.IsEmpty) { return false; }
        if (value[^1] == '%')
        {
            var number = value[..^1];
            return !number.IsEmpty && number[0] != '+' && OdfLexical.SignedDecimal(number, cancellationToken) == DecimalSyntax.Valid;
        }
        if (OdfLexical.LengthUnit(value) != OdfLengthUnit.Unknown || value.EndsWith("px"))
        {
            var number = value[..^2];
            return !number.IsEmpty && number[0] is not ('+' or '-')
                && OdfLexical.SignedDecimal(number, cancellationToken) == DecimalSyntax.Valid
                && number.IndexOfAnyInRange('1', '9') >= 0;
        }
        if (value[0] == '+') { value = value[1..]; }
        return !value.IsEmpty && value[0] is not ('+' or '-') && value.IndexOf('.') < 0
            && OdfLexical.SignedDecimal(value, cancellationToken) == DecimalSyntax.Valid
            && value.IndexOfAnyInRange('1', '9') >= 0;
    }
}
