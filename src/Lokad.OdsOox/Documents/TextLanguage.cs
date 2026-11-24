using System.Xml;

namespace Lokad.OdsOox;

// Keep ODF components separate through inheritance; DOCX stores their resolved tag.
internal readonly record struct TextLanguage(string? Code, string? Script, string? Country, string? Tag)
{
    public string? Value { get; } = Tag ?? (Code is null ? null : Code + (Script is null ? "" : "-" + Script) + (Country is null ? "" : "-" + Country));
    public long Characters => (long)(Code?.Length ?? 0) + (Script?.Length ?? 0) + (Country?.Length ?? 0) + (Tag?.Length ?? 0);
    public int AutomaticIndentCharacters
    {
        get
        {
            var code = Value.AsSpan();
            var separator = code.IndexOf('-');
            if (separator >= 0) { code = code[..separator]; }
            return code.Equals("ja", StringComparison.OrdinalIgnoreCase) || code.Equals("ko", StringComparison.OrdinalIgnoreCase) ? 100 : 200;
        }
    }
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

    public static TextLanguage Read(XmlReader reader, string suffix, bool defaultGraphic, ConversionContext context)
    {
        var ns = suffix.Length == 0 ? OdtStyleReader.Fo : OdtStyleReader.Style;
        var code = Token(reader.GetAttribute("language" + suffix, ns));
        var country = Token(reader.GetAttribute("country" + suffix, ns));
        var script = Token(reader.GetAttribute("script" + suffix, ns));
        var tag = Token(reader.GetAttribute("rfc-language-tag" + suffix, OdtStyleReader.Style));
        if (tag is not null)
        {
            if (!OdfLexical.IsLanguageTag(tag)) { context.Invalid("A text language tag is invalid."); }
            // ODF permits implementation-dependent legacy fallbacks beside an authoritative full tag.
            return new(code, script, country, tag);
        }
        // Writer can save paired none values on the default graphic style.
        if (defaultGraphic && code == "none" && country == "none" && script is null)
        {
            var slot = suffix switch { "-asian" => "East Asian", "-complex" => "complex-script", _ => "Latin" };
            context.Unsupported($"The default graphic style's {slot} language and country are both none. Inherited language is used in the target.");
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

    public static bool IsAttribute(string ns, string name) => ns == OdtStyleReader.Fo && name is "language" or "country" or "script"
        || ns == OdtStyleReader.Style && name is "rfc-language-tag" or "language-asian" or "country-asian" or "script-asian" or "rfc-language-tag-asian"
            or "language-complex" or "country-complex" or "script-complex" or "rfc-language-tag-complex";
}
