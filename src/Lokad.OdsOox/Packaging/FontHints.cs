using System.Xml;

namespace Lokad.OdsOox;

internal enum FontFamilyKind { None = 0, Roman = 1, Swiss = 2, Modern = 3, Script = 4, Decorative = 5 }
internal enum FontFamilySyntax { Valid, UnclosedQuote, MissingComma }

internal readonly record struct FontHints(FontFamilyKind? Family, string? Pitch)
{
    public bool Any => Family is not null || Pitch is not null;
    public string? WordFamily => Family switch
    {
        FontFamilyKind.Roman => "roman", FontFamilyKind.Swiss => "swiss", FontFamilyKind.Modern => "modern",
        FontFamilyKind.Script => "script", FontFamilyKind.Decorative => "decorative", _ => null
    };

    public static FontHints Read(XmlPart xml, bool document, bool namedFamily, bool reportUnmapped, ConversionContext context)
    {
        const string style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        const string svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        if (document) { xml.CheckAttributes((style, "name"), (svg, "font-family"), (style, "font-family-generic"), (style, "font-pitch"), (svg, "font-weight"), (svg, "font-style")); }
        else { xml.CheckAttributes((style, "name"), (svg, "font-family"), (style, "font-family-generic"), (style, "font-pitch")); }
        return ReadValues(xml.Reader.GetAttribute("font-family-generic", style), xml.Reader.GetAttribute("font-pitch", style), true, document, namedFamily, reportUnmapped, context);
    }

    public static bool IsTextAttribute(string ns, string name)
        => ns == "urn:oasis:names:tc:opendocument:xmlns:style:1.0" && name is "font-family-generic" or "font-pitch"
            or "font-family-generic-asian" or "font-pitch-asian" or "font-family-generic-complex" or "font-pitch-complex";

    // Null means no active direct hint group; a present group can have no supported mapped values.
    public static FontHints? ReadText(XmlPart xml, string suffix, bool document, bool reportUnmapped, ConversionContext context)
    {
        const string style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        const string fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        var generic = xml.Reader.GetAttribute("font-family-generic" + suffix, style);
        var pitch = xml.Reader.GetAttribute("font-pitch" + suffix, style);
        var active = xml.Reader.GetAttribute("font-family" + suffix, suffix.Length == 0 ? fo : style) is not null;
        var hints = ReadValues(generic, pitch, active, document, active, reportUnmapped, context);
        return active && (generic is not null || pitch is not null) ? hints : null;
    }

    public static bool MatchNames(string direct, string declared, ConversionContext context)
    {
        if (string.Equals(direct, declared, StringComparison.OrdinalIgnoreCase)) { return true; }
        context.Unsupported("Direct font hints combined with a different alias font have no qualified precedence; the alias and its declared hints are retained.");
        return false;
    }

    // The remaining text is empty or starts at the comma before the next family.
    public static FontFamilySyntax ReadFamily(ReadOnlySpan<char> value, out ReadOnlySpan<char> name, out ReadOnlySpan<char> remaining)
    {
        value = value.Trim();
        remaining = default;
        if (value.IsEmpty) { name = default; return FontFamilySyntax.Valid; }
        if (value[0] is '\'' or '"')
        {
            var closing = value[1..].IndexOf(value[0]);
            if (closing < 0) { name = default; return FontFamilySyntax.UnclosedQuote; }
            name = value.Slice(1, closing);
            remaining = value[(closing + 2)..].Trim();
            return remaining.IsEmpty || remaining[0] == ',' ? FontFamilySyntax.Valid : FontFamilySyntax.MissingComma;
        }
        var comma = value.IndexOf(',');
        if (comma < 0) { name = value; return FontFamilySyntax.Valid; }
        name = value[..comma].Trim();
        remaining = value[comma..];
        return FontFamilySyntax.Valid;
    }

    public static async Task ReadSourcesAsync(XmlPart xml, ConversionContext context)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                xml.Unsupported("Font-source declarations have no preservation mapping; the declared font face is retained without its source.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A font-face declaration contains unexpected text."); }
        }
    }

    private static FontHints ReadValues(string? generic, string? declaredPitch, bool active, bool document, bool namedFamily, bool reportUnmapped, ConversionContext context)
    {
        var genericToken = generic.AsSpan().Trim(" \t\r\n");
        FontFamilyKind? family = genericToken switch
        {
            "roman" => FontFamilyKind.Roman, "swiss" => FontFamilyKind.Swiss, "modern" => FontFamilyKind.Modern,
            "script" => FontFamilyKind.Script, "decorative" => FontFamilyKind.Decorative, _ => null
        };
        var system = genericToken.SequenceEqual("system");
        if (generic is not null && family is null && !system) { context.Invalid("A generic font family is invalid."); }
        var pitch = declaredPitch.AsSpan().Trim(" \t\r\n") switch { "fixed" => "fixed", "variable" => "variable", _ => null };
        if (declaredPitch is not null && pitch is null) { context.Invalid("A font pitch is invalid."); }
        // Direct hints belong to a face named on this same property element, not an inherited face.
        if (!active) { return default; }
        if (system && reportUnmapped)
        {
            context.Unsupported(namedFamily ? "System generic font selection has no native family mapping; the explicit font name is retained."
                : "System generic font selection has no native family mapping.");
        }
        if (!document && pitch is not null)
        {
            if (reportUnmapped) { context.Unsupported("Spreadsheet fonts have no native pitch field; the explicit font name and supported family are retained."); }
            pitch = null;
        }
        return new(family, pitch);
    }
}

internal readonly record struct FontFace(string Name, FontHints Hints);
