using System.Xml;

namespace Lokad.OdsOox;

// Keep ODF components separate through inheritance and resolve them to a language tag.
internal readonly record struct TextLanguage(string? Code, string? Script, string? Country, string? Tag)
{
    private const string Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private const string Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    public string? Value { get; } = Tag ?? (Code is null ? null : Code + (Script is null ? "" : "-" + Script) + (Country is null ? "" : "-" + Country));
    public long Characters => (long)(Code?.Length ?? 0) + (Script?.Length ?? 0) + (Country?.Length ?? 0) + (Tag?.Length ?? 0);
    public TextLanguage Overlay(TextLanguage child)
    {
        var code = child.Code ?? Code; var script = child.Script ?? Script;
        var country = child.Country ?? Country; var tag = child.Tag ?? Tag;
        return code == Code && script == Script && country == Country && tag == Tag ? this : new(code, script, country, tag);
    }

    public void ValidateActive(ConversionContext context)
    {
        if (Value is null && (Script is not null || Country is not null))
        { context.Unsupported("A text language requires a language code or full tag after inheritance; unresolved country/script metadata is omitted."); }
    }

    internal enum NonePair { Invalid, Inherit, WarnAndInherit }

    public static TextLanguage Read(XmlReader reader, string suffix, NonePair nonePair, ConversionContext context)
    {
        var ns = suffix.Length == 0 ? Fo : Style;
        var code = Token(reader.GetAttribute("language" + suffix, ns));
        var country = Token(reader.GetAttribute("country" + suffix, ns));
        var script = Token(reader.GetAttribute("script" + suffix, ns));
        var tag = Token(reader.GetAttribute("rfc-language-tag" + suffix, Style));
        if (tag is not null)
        {
            if (!OdfLexical.IsLanguageTag(tag)) { context.Invalid("A text language tag is invalid."); }
            // ODF permits implementation-dependent legacy fallbacks beside an authoritative full tag.
            return new(code, script, country, tag);
        }
        // Paired none is a producer sentinel scoped to default graphic styles.
        if (nonePair != NonePair.Invalid && code == "none" && country == "none" && script is null)
        {
            if (nonePair == NonePair.WarnAndInherit)
            {
                var slot = suffix switch { "-asian" => "East Asian", "-complex" => "complex-script", _ => "Latin" };
                context.Unsupported($"The default graphic style's {slot} language and country are both none. Inherited language is used in the target.");
            }
            return default;
        }
        if (code is not null && (code.Length is < 2 or > 8 || !Letters(code))) { context.Invalid("A text language code is invalid."); }
        if (string.Equals(code, "none", StringComparison.OrdinalIgnoreCase) || string.Equals(code, "inherit", StringComparison.OrdinalIgnoreCase))
        { context.Invalid("ODF text language does not permit none or inherit."); }
        if (script is not null && (script.Length != 4 || !Letters(script) || string.Equals(script, "none", StringComparison.OrdinalIgnoreCase)))
        { context.Invalid("A text language script code is invalid."); }
        if (country is not null && !(country.Length == 2 && Letters(country) || country.Length == 3 && country.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0))
        { context.Invalid("A text language country code is invalid."); }
        return new(code, script, country, null);

        static bool Letters(string value) { foreach (var c in value) { if (!char.IsAsciiLetter(c)) { return false; } } return true; }
        static string? Token(string? value)
        {
            if (value is null) { return null; }
            var token = value.AsSpan().Trim(" \t\r\n");
            return token.Length == value.Length ? value : token.ToString();
        }
    }

    public static bool IsAttribute(string ns, string name) => ns == Fo && name is "language" or "country" or "script"
        || ns == Style && name is "rfc-language-tag" or "language-asian" or "country-asian" or "script-asian" or "rfc-language-tag-asian"
            or "language-complex" or "country-complex" or "script-complex" or "rfc-language-tag-complex";
}
