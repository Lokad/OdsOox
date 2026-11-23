using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record DocumentFontDeclaration(bool Document, string Alias, string? Family, FontHints Hints);

internal sealed class DocumentFont(string source, int ordinal)
{
    public string Source { get; } = source;
    public string Relationship { get; } = "f" + ordinal.ToString(CultureInfo.InvariantCulture);
    public string Part => "fonts/font" + Relationship[1..] + (Metadata?.Cff == true ? ".otf" : ".ttf");
    public FontMetadata? Metadata { get; set; }
}

internal sealed class DocumentFonts : IDisposable
{
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Link = "http://www.w3.org/1999/xlink";
    private readonly OdfPackage package;
    private readonly TextStyles styles;
    private readonly IMemoryBudget budget;
    private readonly ConversionContext context;
    private readonly Dictionary<string, DocumentFont> assets = new(StringComparer.Ordinal);
    private readonly List<Source> sources = [];
    private readonly Dictionary<string, Family> families = new(StringComparer.OrdinalIgnoreCase);
    private IMemoryReservation? memory;
    private long retained;
    private sealed record Source(DocumentFont Asset, DocumentFontDeclaration Declaration, string? Weight, string? Style, string Part);
    private sealed class Family(byte charset)
    {
        public byte Charset { get; } = charset;
        public DocumentFont?[] Slots { get; } = new DocumentFont?[4];
    }

    public DocumentFonts(OdfPackage package, TextStyles styles, IMemoryBudget budget, ConversionContext context)
    {
        this.package = package; this.styles = styles; this.budget = budget; this.context = context;
        foreach (var name in package.Fonts)
        { Admit(1024 + name.Length * 4L); assets.Add(name, new(name, assets.Count)); }
    }

    public IEnumerable<DocumentFont> Parts => assets.Values.Where(x => x.Metadata is not null);
    public bool HasParts { get; private set; }
    public byte? Charset(string family) => families.TryGetValue(family, out var value) ? value.Charset : null;

    public async Task ReadSourcesAsync(XmlPart xml, DocumentFontDeclaration declaration)
    {
        var weight = xml.Reader.GetAttribute("font-weight", Svg) is { } w ? w.AsSpan().Trim(" \t\r\n").ToString() : null;
        var style = xml.Reader.GetAttribute("font-style", Svg) is { } s ? s.AsSpan().Trim(" \t\r\n").ToString() : null;
        if (weight is not (null or "normal" or "bold" or "100" or "200" or "300" or "400" or "500" or "600" or "700" or "800" or "900")
            || style is not (null or "normal" or "italic" or "oblique")) { context.Invalid("An embedded-font face descriptor is invalid."); }
        if (xml.Reader.IsEmptyElement)
        {
            ReportMissingSource();
            return;
        }
        var depth = xml.Reader.Depth; var seen = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth)
            {
                if (!seen) { ReportMissingSource(); }
                return;
            }
            if (xml.Is(Svg, "font-face-src"))
            {
                if (seen) { context.Invalid("A font-face source container is duplicated."); }
                seen = true; var sourceDepth = xml.Reader.Depth; xml.CheckAttributes();
                if (xml.Reader.GetAttribute("base", "http://www.w3.org/XML/1998/namespace") is not null)
                { await xml.SkipElementAsync().ConfigureAwait(false); continue; }
                if (xml.Reader.IsEmptyElement) { context.Invalid("A font-face source container is empty."); }
                var childSeen = false;
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == sourceDepth) { break; }
                    if (xml.Is(Svg, "font-face-uri"))
                    {
                        childSeen = true; var href = xml.Reader.GetAttribute("href", Link);
                        if (href is null) { context.Invalid("A font-face URI lacks its target."); }
                        var sourcePart = context.Part;
                        xml.CheckAttributes((Link, "href"), (Link, "type"));
                        var simple = xml.Reader.GetAttribute("type", Link);
                        if (simple is not (null or "simple")) { context.Invalid("An embedded-font reference is not a simple link."); }
                        var based = xml.Reader.GetAttribute("base", "http://www.w3.org/XML/1998/namespace") is not null;
                        var part = based ? null : OdfMemberReference.Resolve(package, href, "font", context);
                        var usable = await ReadFormatsAsync(xml).ConfigureAwait(false);
                        if (part is null || !usable) { continue; }
                        if (!assets.TryGetValue(part, out var asset))
                        { xml.Unsupported("This font source media type has no implemented native mapping; the source is omitted."); continue; }
                        Admit(1024 + (declaration.Family?.Length ?? declaration.Alias.Length) * 4L + (weight?.Length ?? 0) * 4L + (style?.Length ?? 0) * 4L);
                        sources.Add(new(asset, declaration, weight, style, sourcePart));
                    }
                    else if (xml.Reader.NodeType == XmlNodeType.Element)
                    {
                        childSeen = true; xml.Unsupported("This font source is not a supported package font; installed and external fonts are never resolved.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                    }
                    else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A font source contains unexpected text."); }
                }
                if (!childSeen) { context.Invalid("A font-face source container has no sources."); }
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { xml.Unsupported("This font-source declaration has no preservation mapping."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A font-face declaration contains unexpected text."); }
        }

        void ReportMissingSource()
        {
            if (declaration.Family is null)
            { xml.Unsupported("A font face has no named family or embedded source. Lossy conversion uses direct or inherited font selection."); }
            else if (weight is not null || style is not null)
            { xml.Unsupported("Font selection descriptors without an embedded source have no qualified mapping."); }
        }
    }

    private async Task<bool> ReadFormatsAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return true; }
        var depth = xml.Reader.Depth; var seen = false; var supported = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Is(Svg, "font-face-format"))
            {
                xml.CheckAttributes((Svg, "string")); var format = xml.Reader.GetAttribute("string", Svg);
                if (format is null) { context.Invalid("A font format hint lacks its value."); }
                seen = true; supported |= format.AsSpan().Trim(" \t\r\n") is "truetype" or "opentype";
                await xml.ConsumeEmptyAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { xml.Unsupported("This font format declaration has no mapping."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A font URI contains unexpected text."); }
        }
        if (seen && !supported) { xml.Unsupported("This font format hint has no qualified native mapping; the source is omitted."); }
        return !seen || supported;
    }

    // Called with all XML readers closed: font streams share the package input cursor.
    public async Task PrepareAsync()
    {
        foreach (var asset in assets.Values)
        {
            await using var source = await package.OpenPartAsync(asset.Source).ConfigureAwait(false);
            asset.Metadata = await FontContainer.ReadAsync(source, package.PartLength(asset.Source), budget, Admit, context).ConfigureAwait(false);
            HasParts |= asset.Metadata is not null;
        }
        var inferred = new Dictionary<(bool Document, string Alias), string>();
        foreach (var source in sources)
        {
            context.Part = source.Part;
            if (source.Asset.Metadata is not { } metadata) { continue; }
            var weight = source.Weight is null ? metadata.Weight : source.Weight switch { "normal" => 400, "bold" => 700, _ => int.Parse(source.Weight, CultureInfo.InvariantCulture) };
            var style = source.Style;
            var declaration = source.Declaration; var name = declaration.Family ?? metadata.Family;
            var actualStyle = metadata.Oblique ? "oblique" : (metadata.Variant & 2) != 0 ? "italic" : "normal";
            var linkedWeight = source.Weight switch { "normal" or "400" => false, "bold" or "700" => true, _ => (bool?)null };
            if (weight != metadata.Weight || linkedWeight is { } linked && linked != ((metadata.Variant & 1) != 0)
                || style is not null && style != actualStyle)
            { context.Unsupported("Font selection descriptors that disagree with the file's intrinsic style have no qualified native binding; the original font asset is retained without that binding."); continue; }
            if (declaration.Family is null)
            {
                var key = (declaration.Document, declaration.Alias);
                if (inferred.TryGetValue(key, out var previous) && !name.Equals(previous, StringComparison.OrdinalIgnoreCase))
                { context.Unsupported("An inferred font alias selects different families; the first family and all font files are retained."); continue; }
                inferred[key] = name; styles.SetEmbeddedFontFamily(declaration.Document, declaration.Alias, name, declaration.Hints);
            }
            Bind(name, source.Asset);
        }
    }

    private void Bind(string name, DocumentFont asset)
    {
        if (asset.Metadata is not { } metadata) { return; }
        if (!families.TryGetValue(name, out var family))
        { Admit(1024 + name.Length * 4L); family = new(metadata.Charset); families.Add(name, family); styles.EnsureFontFace(name); }
        var previous = family.Slots[metadata.Variant];
        if (family.Charset != metadata.Charset || previous is not null && previous.Metadata?.Sha256 != metadata.Sha256)
        { context.Unsupported("Different font assets compete for one native family/variant or character set; all files and the first binding are retained."); return; }
        family.Slots[metadata.Variant] ??= asset;
    }

    public async Task WritePartsAsync(StreamingZipWriter archive)
    {
        if (!HasParts) { return; }
        using var scratch = context.Reserve(budget, 320 * 1024); var buffer = new byte[65536];
        foreach (var font in Parts)
        {
            await using var source = await package.OpenPartAsync(font.Source).ConfigureAwait(false);
            await using var target = await archive.OpenPartAsync("word/" + font.Part).ConfigureAwait(false);
            int read;
            while ((read = await source.ReadAtLeastAsync(buffer, buffer.Length, false, context.CancellationToken).ConfigureAwait(false)) != 0)
            { await target.WriteAsync(buffer.AsMemory(0, read), context.CancellationToken).ConfigureAwait(false); }
        }
    }

    public async Task WriteBindingsAsync(XmlWriter writer, string name)
    {
        if (!families.TryGetValue(name, out var family)) { return; }
        for (var i = 0; i < family.Slots.Length; i++)
        {
            if (family.Slots[i] is not { } font) { continue; }
            await DocxWriter.Start(writer, i switch { 0 => "embedRegular", 1 => "embedBold", 2 => "embedItalic", _ => "embedBoldItalic" }).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("r", "id", DocxWriter.Relationships, font.Relationship).ConfigureAwait(false);
            await DocxWriter.Attribute(writer, "fontKey", "{00000000-0000-0000-0000-000000000000}").ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }

    private void Admit(long bytes)
    {
        retained = checked(retained + bytes);
        var required = checked((retained + 65535) / 65536 * 65536);
        memory ??= context.Reserve(budget, 0); context.Grow(memory, required);
    }
    public void Dispose() => memory?.Dispose();
}
