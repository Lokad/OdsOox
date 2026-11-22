namespace Lokad.OdsOox;

internal enum OdfUnderlineWidth { Auto, Bold, Other }

// Share the ODF lexical forms. Spreadsheet underlines only admit native automatic
// sizing and a font-color binding.
internal static class OdfUnderlineDefaults
{
    public static void Read(XmlPart xml, ConversionContext context)
    {
        var value = xml.Reader.Value.AsSpan().Trim(" \t\r\n");
        if (xml.Reader.LocalName == "text-underline-color")
        {
            if (ReadColor(value, context) != "auto")
            { xml.Unsupported("Separate underline colors have no preservation mapping; the native line follows its text color."); }
            return;
        }
        if (ReadWidth(value, context) != OdfUnderlineWidth.Auto)
        { xml.Unsupported("Explicit underline thickness has no preservation mapping; the native line keeps automatic sizing."); }
    }

    public static string ReadColor(ReadOnlySpan<char> value, ConversionContext context)
    {
        if (value is "font-color") { return "auto"; }
        if (!OdfLexical.TryRgbColor(value, out var rgb)) { context.Invalid("The underline color is invalid."); }
        return rgb;
    }

    public static OdfUnderlineWidth ReadWidth(ReadOnlySpan<char> value, ConversionContext context)
    {
        if (value is "auto") { return OdfUnderlineWidth.Auto; }
        if (value is "bold") { return OdfUnderlineWidth.Bold; }
        if (!ValidWidth(value, context.CancellationToken)) { context.Invalid("The underline width is invalid."); }
        return OdfUnderlineWidth.Other;
    }

    private static bool ValidWidth(ReadOnlySpan<char> value, CancellationToken cancellationToken)
    {
        if (value is "normal" or "thin" or "medium" or "thick") { return true; }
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
