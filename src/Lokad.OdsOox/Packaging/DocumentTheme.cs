using System.Xml;

namespace Lokad.OdsOox;

// The producer extension declares a palette, not font/effect definitions. Storage
// belongs to the containing style owner and is retained through the theme write.
internal sealed class DocumentTheme(string name, string schemeName, string[] colors)
{
    public const string SourceNamespace = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string ContentType = "application/vnd.openxmlformats-officedocument.theme+xml";
    private static readonly string[] SourceNames = ["dark1", "light1", "dark2", "light2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hyperlink", "followed-hyperlink"];
    private static readonly string[] NativeNames = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];

    public static async Task<DocumentTheme?> ReadAsync(XmlPart xml, Action<int> retain, ConversionContext context)
    {
        retain(0);
        var name = xml.Reader.GetAttribute("name", SourceNamespace) ?? "";
        retain(name.Length);
        xml.CheckAttributes((SourceNamespace, "name"));
        var colors = new string[12]; var schemeName = ""; var seen = false; var count = 0;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(SourceNamespace, "theme-colors"))
                {
                    if (seen) { context.Invalid("A theme color palette is duplicated."); }
                    seen = true; schemeName = xml.Reader.GetAttribute("name", SourceNamespace) ?? "";
                    retain(schemeName.Length); xml.CheckAttributes((SourceNamespace, "name"));
                    var paletteDepth = xml.Reader.Depth;
                    if (xml.Reader.IsEmptyElement) { continue; }
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == paletteDepth) { break; }
                        if (xml.Is(SourceNamespace, "color"))
                        {
                            var slot = xml.Reader.GetAttribute("name", SourceNamespace);
                            // The producer's optional color attribute defaults to black.
                            var value = xml.Reader.GetAttribute("color", SourceNamespace) ?? "#000000";
                            if (!OdfLexical.TryRgbColor(value, out var rgb)) { context.Invalid("A theme palette color requires an RGB value."); }
                            var index = Array.IndexOf(SourceNames, slot);
                            if (index < 0) { xml.Unsupported("This theme color slot has no native palette mapping and is omitted."); }
                            else
                            {
                                if (colors[index] is not null) { context.Invalid("A theme palette color slot is duplicated."); }
                                colors[index] = rgb; count++;
                            }
                            xml.CheckAttributes((SourceNamespace, "name"), (SourceNamespace, "color"));
                            await EmptyAsync().ConfigureAwait(false);
                        }
                        else { await UnknownAsync().ConfigureAwait(false); }
                    }
                }
                else { await UnknownAsync().ConfigureAwait(false); }
            }
        }
        if (count != 12) { context.Unsupported("A theme palette requires all twelve colors; the incomplete theme is omitted."); return null; }
        return new(name, schemeName, colors);

        async Task EmptyAsync()
        {
            if (xml.Reader.IsEmptyElement) { return; }
            var colorDepth = xml.Reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == colorDepth) { return; }
                await UnknownAsync().ConfigureAwait(false);
            }
        }
        async Task UnknownAsync()
        {
            if (xml.Reader.NodeType == XmlNodeType.Element)
            { xml.Unsupported("This theme component has no preservation mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A theme palette contains unexpected character data."); }
        }
    }

    public async Task WriteAsync(XmlWriter writer)
    {
        await Start("theme").ConfigureAwait(false); await Attr("name", name).ConfigureAwait(false);
        await Start("themeElements").ConfigureAwait(false);
        await Start("clrScheme").ConfigureAwait(false); await Attr("name", schemeName).ConfigureAwait(false);
        for (var i = 0; i < colors.Length; i++)
        {
            await Start(NativeNames[i]).ConfigureAwait(false); await Start("srgbClr").ConfigureAwait(false);
            await Attr("val", colors[i]).ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);
        // Native themes require these sections. Empty typefaces introduce no authored
        // font selection; the unbound style matrix uses simple placeholder-color paint.
        await Start("fontScheme").ConfigureAwait(false); await Attr("name", "").ConfigureAwait(false);
        foreach (var size in new[] { "majorFont", "minorFont" })
        {
            await Start(size).ConfigureAwait(false);
            foreach (var script in new[] { "latin", "ea", "cs" })
            { await Start(script).ConfigureAwait(false); await Attr("typeface", "").ConfigureAwait(false); await End().ConfigureAwait(false); }
            await End().ConfigureAwait(false);
        }
        await End().ConfigureAwait(false);
        await Start("fmtScheme").ConfigureAwait(false); await Attr("name", "").ConfigureAwait(false);
        foreach (var list in new[] { "fillStyleLst", "lnStyleLst", "effectStyleLst", "bgFillStyleLst" })
        {
            await Start(list).ConfigureAwait(false);
            for (var i = 0; i < 3; i++)
            {
                if (list == "effectStyleLst")
                { await Start("effectStyle").ConfigureAwait(false); await Start("effectLst").ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false); continue; }
                if (list == "lnStyleLst") { await Start("ln").ConfigureAwait(false); await Attr("w", "6350").ConfigureAwait(false); }
                await Start("solidFill").ConfigureAwait(false); await Start("schemeClr").ConfigureAwait(false); await Attr("val", "phClr").ConfigureAwait(false);
                await End().ConfigureAwait(false); await End().ConfigureAwait(false);
                if (list == "lnStyleLst") { await End().ConfigureAwait(false); }
            }
            await End().ConfigureAwait(false);
        }
        await End().ConfigureAwait(false); await End().ConfigureAwait(false); await End().ConfigureAwait(false);
        Task Start(string local) => writer.WriteStartElementAsync("a", local, A);
        Task Attr(string local, string value) => writer.WriteAttributeStringAsync(null, local, null, value);
        Task End() => writer.WriteEndElementAsync();
    }

    public static async Task WriteRelationshipAsync(XmlWriter writer)
    {
        await writer.WriteStartElementAsync(null, "Relationship", R).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Id", null, "rIdTheme").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Type", null, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "Target", null, "theme/theme1.xml").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
    public static async Task WriteContentTypeAsync(XmlWriter writer, string directory)
    {
        await writer.WriteStartElementAsync(null, "Override", "http://schemas.openxmlformats.org/package/2006/content-types").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "PartName", null, "/" + directory + "/theme/theme1.xml").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "ContentType", null, ContentType).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
