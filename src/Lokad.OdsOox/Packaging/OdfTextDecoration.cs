namespace Lokad.OdsOox;

internal enum OdfLinePattern { None, Solid, Dotted, Dash, LongDash, DotDash, DotDotDash, Wave }
internal enum OdfLineType { None, Single, Double }
internal enum OdfLineWidth { Auto, Bold, Other }

internal static class OdfTextDecoration
{
    public static void ReadSpreadsheetUnderline(XmlPart xml, ConversionContext context)
    {
        var value = xml.Reader.Value.AsSpan().Trim(" \t\r\n");
        if (xml.Reader.LocalName == "text-underline-color")
        {
            if (ReadColor(value, "underline", context) != "auto")
            { xml.Unsupported("Separate underline colors have no preservation mapping; the native line follows its text color."); }
            return;
        }
        if (ReadWidth(value, "underline", context) != OdfLineWidth.Auto)
        { xml.Unsupported("Explicit underline thickness has no preservation mapping; the native line keeps automatic sizing."); }
    }

    public static OdfLinePattern ReadPattern(ReadOnlySpan<char> token, string decoration, ConversionContext context)
    {
        OdfLinePattern? pattern = token switch
        {
            "none" => OdfLinePattern.None, "solid" => OdfLinePattern.Solid,
            "dotted" => OdfLinePattern.Dotted, "dash" => OdfLinePattern.Dash,
            "long-dash" => OdfLinePattern.LongDash, "dot-dash" => OdfLinePattern.DotDash,
            "dot-dot-dash" => OdfLinePattern.DotDotDash, "wave" => OdfLinePattern.Wave, _ => null
        };
        if (pattern is null) { context.Invalid($"The text {decoration} style is invalid."); }
        return pattern.Value;
    }

    public static OdfLineType ReadType(ReadOnlySpan<char> token, string decoration, ConversionContext context)
    {
        OdfLineType? type = token switch
        {
            "none" => OdfLineType.None, "single" => OdfLineType.Single, "double" => OdfLineType.Double, _ => null
        };
        if (type is null) { context.Invalid($"The text {decoration} type is invalid."); }
        return type.Value;
    }

    public static bool ReadWordsOnly(ReadOnlySpan<char> token, string decoration, ConversionContext context)
    {
        if (token is not ("continuous" or "skip-white-space")) { context.Invalid($"The text {decoration} mode is invalid."); }
        return token is "skip-white-space";
    }

    public static string ReadColor(ReadOnlySpan<char> value, string decoration, ConversionContext context)
    {
        if (value is "font-color") { return "auto"; }
        if (!OdfLexical.TryRgbColor(value, out var rgb)) { context.Invalid($"The {decoration} color is invalid."); }
        return rgb;
    }

    public static OdfLineWidth ReadWidth(ReadOnlySpan<char> value, string decoration, ConversionContext context)
    {
        if (value is "auto") { return OdfLineWidth.Auto; }
        if (value is "bold") { return OdfLineWidth.Bold; }
        if (!ValidWidth(value, context.CancellationToken)) { context.Invalid($"The {decoration} width is invalid."); }
        return OdfLineWidth.Other;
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
