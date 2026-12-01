using System.Xml;

namespace Lokad.OdsOox;

internal static class OdfRasterColorDefaults
{
    private const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly string[] Companions = ["luminance", "contrast", "red", "green", "blue", "gamma", "color-inversion"];

    public static bool IsColorProperty(string name)
        => name is "color-mode" or "color-inversion" or "gamma" or "luminance" or "contrast" or "red" or "green" or "blue";

    public static bool HasNeutralWatermarkCompanions(XmlReader reader, CancellationToken token)
    {
        if (reader.GetAttribute("image-opacity", Draw) is { } opacity
            && !IsExactPercentage(opacity.AsSpan().Trim(" \t\r\n"), "100", token)) { return false; }
        foreach (var name in Companions)
        {
            if (reader.GetAttribute(name, Draw) is { } value && !IsNeutral(name, value, token)) { return false; }
        }
        return true;
    }

    public static bool IsNeutral(string name, string value, CancellationToken cancellationToken)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        return name switch
        {
            "color-mode" => text.SequenceEqual("standard"),
            "color-inversion" => OdfLexical.TryBoolean(text, out var inverted) && !inverted,
            "gamma" => IsExactPercentage(text, "100", cancellationToken),
            "luminance" or "contrast" or "red" or "green" or "blue" => IsExactPercentage(text, "", cancellationToken),
            _ => false
        };
    }

    private static bool IsExactPercentage(ReadOnlySpan<char> text, ReadOnlySpan<char> integer, CancellationToken cancellationToken)
    {
        if (text.Length < 2 || text[^1] != '%' || text[0] == '+'
            || OdfLexical.SignedDecimal(text[..^1], cancellationToken) != DecimalSyntax.Valid) { return false; }
        if (text[0] == '-' && !integer.IsEmpty) { return false; }
        var number = text[(text[0] == '-' ? 1 : 0)..^1];
        var point = number.IndexOf('.');
        var whole = (point < 0 ? number : number[..point]).TrimStart('0');
        // A nonzero fractional digit must stay visible to the unsupported-content policy.
        return whole.SequenceEqual(integer) && (point < 0 || number[(point + 1)..].TrimEnd('0').IsEmpty);
    }
}
