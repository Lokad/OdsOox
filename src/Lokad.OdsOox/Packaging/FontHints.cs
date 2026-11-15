namespace Lokad.OdsOox;

internal enum FontFamilyKind { None = 0, Roman = 1, Swiss = 2, Modern = 3, Script = 4, Decorative = 5 }

internal readonly record struct FontHints(FontFamilyKind? Family, string? Pitch)
{
    public bool Any => Family is not null || Pitch is not null;
    public string? WordFamily => Family switch
    {
        FontFamilyKind.Roman => "roman", FontFamilyKind.Swiss => "swiss", FontFamilyKind.Modern => "modern",
        FontFamilyKind.Script => "script", FontFamilyKind.Decorative => "decorative", _ => null
    };

    public static FontHints Read(XmlPart xml, bool document, ConversionContext context)
    {
        const string style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        const string svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        xml.CheckAttributes((style, "name"), (svg, "font-family"), (style, "font-family-generic"), (style, "font-pitch"));
        var generic = xml.Reader.GetAttribute("font-family-generic", style);
        var genericToken = generic.AsSpan().Trim(" \t\r\n");
        FontFamilyKind? family = genericToken switch
        {
            "roman" => FontFamilyKind.Roman, "swiss" => FontFamilyKind.Swiss, "modern" => FontFamilyKind.Modern,
            "script" => FontFamilyKind.Script, "decorative" => FontFamilyKind.Decorative, _ => null
        };
        if (genericToken.SequenceEqual("system")) { context.Unsupported("System generic font selection has no native family mapping; the explicit font name is retained."); }
        else if (generic is not null && family is null) { context.Invalid("A generic font family is invalid."); }
        var declaredPitch = xml.Reader.GetAttribute("font-pitch", style);
        var pitch = declaredPitch.AsSpan().Trim(" \t\r\n") switch { "fixed" => "fixed", "variable" => "variable", _ => null };
        if (declaredPitch is not null && pitch is null) { context.Invalid("A font pitch is invalid."); }
        if (!document && pitch is not null)
        {
            context.Unsupported("Spreadsheet fonts have no native pitch field; the explicit font name and supported family are retained.");
            pitch = null;
        }
        return new(family, pitch);
    }
}

internal readonly record struct FontFace(string Name, FontHints Hints);
