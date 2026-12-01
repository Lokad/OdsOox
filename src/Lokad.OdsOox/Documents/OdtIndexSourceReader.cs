using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtIndexSourceReader(TextStyles styles, string? generator, IMemoryBudget budget, ConversionContext context)
{
    private const string Text = OdfPackage.Text;
    private const string Style = OdtStyleReader.Style;
    internal const string UnsupportedEntryTemplate = "This index entry template has no qualified native regeneration mapping; its saved content is retained without generation. Source element {" + Text + "}table-of-content-entry-template.";
    private readonly bool writer = generator?.StartsWith("LibreOffice/", StringComparison.Ordinal) == true;

    public async Task ReadAsync(XmlPart xml, DocumentIndex index)
    {
        using var scratch = context.Reserve(budget, 65536);
        var r = xml.Reader;
        var level = Level(r.GetAttribute("outline-level", Text));
        var headings = Boolean(r.GetAttribute("use-outline-level", Text), true);
        var marks = Boolean(r.GetAttribute("use-index-marks", Text), false);
        var byStyle = Boolean(r.GetAttribute("use-index-source-styles", Text), false);
        var scope = r.GetAttribute("index-scope", Text)?.Trim() ?? "document";
        if (scope is not ("document" or "chapter")) { context.Invalid("The table-of-contents scope is invalid."); }
        var relative = Boolean(r.GetAttribute("relative-tab-stop-position", Text), true);
        var mapped = (headings || byStyle) && !marks && scope == "document";
        var named = mapped && byStyle;
        if (!mapped)
        { context.Unsupported("This index source uses marks, source styles, chapter scope or disabled headings; its saved content is retained without a weakened native generation instruction."); }
        if (!relative)
        { context.Unsupported("Index tab positions relative to the margin have no qualified native mapping; saved content is retained without generation."); mapped = false; }
        mapped &= xml.CheckAttributes((Text, "outline-level"), (Text, "use-outline-level"), (Text, "use-index-marks"),
            (Text, "use-index-source-styles"), (Text, "index-scope"), (Text, "relative-tab-stop-position"));
        Dictionary<TextStyleDefinition, int>? namedSources = named ? [] : null;
        var sourceLevels = 0;
        var templateLevels = 0;
        var titleSeen = false;
        var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (r.NodeType == XmlNodeType.Element)
                {
                    if (xml.Is(Text, "index-title-template"))
                    {
                        if (titleSeen) { context.Invalid("A table of contents contains multiple title templates."); }
                        titleSeen = true;
                        index.EmptyTitleTemplate = await IsEmptyTitleTemplateAsync(xml).ConfigureAwait(false);
                        if (!index.EmptyTitleTemplate)
                        { context.Unsupported("The index title creation template has no native mapping; the complete saved title is retained separately from its TOC field."); }
                        continue;
                    }
                    else if (xml.Is(Text, "table-of-content-entry-template"))
                    {
                        var entryLevel = ReadLevel(r.GetAttribute("outline-level", Text));
                        var bit = 1 << (entryLevel - 1);
                        if (entryLevel <= 9)
                        {
                            if ((templateLevels & bit) != 0) { context.Invalid("A table-of-contents entry template level is duplicated."); }
                            templateLevels |= bit;
                        }
                        if (mapped && entryLevel <= level)
                        {
                            (index.EntryTemplates ??= new DocumentIndexEntry?[9])[entryLevel - 1] = await ReadEntryTemplateAsync(xml).ConfigureAwait(false);
                            continue;
                        }
                    }
                    else if ((!byStyle || namedSources is not null) && xml.Is(Text, "index-source-styles"))
                    {
                        var sourceLevel = ReadLevel(r.GetAttribute("outline-level", Text));
                        if (namedSources is not null)
                        {
                            if (sourceLevel > level)
                            {
                                xml.Unsupported("This index style level exceeds the declared or native contents depth. Lossy conversion keeps the saved entries.");
                                mapped = false;
                                await xml.SkipElementAsync().ConfigureAwait(false);
                                continue;
                            }
                            var bit = 1 << (sourceLevel - 1);
                            if ((sourceLevels & bit) != 0) { context.Invalid("An index source style level is duplicated."); }
                            sourceLevels |= bit;
                        }
                        mapped &= await ReadNamedSourcesAsync(xml, namedSources, sourceLevel, scratch).ConfigureAwait(false);
                        continue;
                    }
                    else
                    {
                        context.Unsupported("This index entry/source template has no qualified native regeneration mapping; its saved content is retained without generation.");
                        mapped = false;
                    }
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("An index source requires template elements."); }
            }
        }
        if (!mapped) { return; }
        index.EntryTemplateLevels = templateLevels & ((1 << level) - 1);
        index.HeadingDepth = headings ? level : 0;
        if (namedSources is null)
        { index.Field = new("TOC \\o \"1-" + level.ToString(CultureInfo.InvariantCulture) + "\" \\u \\h", false) { Dirty = false }; }
        else if (namedSources.Count != 0) { index.NamedSources = namedSources; }
        else { context.Unsupported("A table of contents driven by source styles requires a named paragraph style selection. Lossy conversion keeps the saved entries."); }
    }

    private static async Task<bool> IsEmptyTitleTemplateAsync(XmlPart xml)
    {
        var r = xml.Reader;
        var empty = xml.CheckAttributes((Text, "style-name"));
        if (r.IsEmptyElement) { return empty; }
        var depth = r.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
            if (r.NodeType == XmlNodeType.Element) { empty = false; await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            { empty &= r.Value.Length == 0; }
        }
        return empty;
    }

    private enum EntryToken { Unknown, LinkStart, Chapter, Text, Tab, Page, LinkEnd }

    private async Task<DocumentIndexEntry> ReadEntryTemplateAsync(XmlPart xml)
    {
        var r = xml.Reader;
        var name = r.GetAttribute("style-name", Text);
        if (string.IsNullOrEmpty(name)) { context.Invalid("An index entry template requires a paragraph style name."); }
        var style = EntryStyle(name);
        // Named selectors can follow the recipes and may leave this level unused.
        var attributeError = xml.FirstUnsupportedAttribute((Text, "outline-level"), (Text, "style-name"));
        var mapped = true;
        var seen = 0;
        var prior = EntryToken.Unknown;
        var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("An index entry template requires entry tokens."); }
                if (r.NodeType != XmlNodeType.Element) { continue; }
                var token = r.NamespaceURI == Text ? r.LocalName switch
                {
                    "index-entry-link-start" => EntryToken.LinkStart,
                    "index-entry-chapter" => EntryToken.Chapter,
                    "index-entry-text" => EntryToken.Text,
                    "index-entry-tab-stop" => EntryToken.Tab,
                    "index-entry-page-number" => EntryToken.Page,
                    "index-entry-link-end" => EntryToken.LinkEnd,
                    _ => EntryToken.Unknown
                } : EntryToken.Unknown;
                if (token <= prior) { mapped = false; }
                prior = token;
                seen |= 1 << (int)token;
                if (token == EntryToken.Unknown) { await xml.SkipElementAsync().ConfigureAwait(false); continue; }
                if (token == EntryToken.LinkStart && !IsPlainLink()
                    || token == EntryToken.Tab && (r.GetAttribute("type", Style) != "right" || r.GetAttribute("leader-char", Style) != "."))
                { mapped = false; }
                else
                {
                    attributeError ??= token switch
                    {
                        EntryToken.LinkStart => xml.FirstUnsupportedAttribute((Text, "style-name")),
                        EntryToken.Tab => xml.FirstUnsupportedAttribute((Style, "type"), (Style, "leader-char")),
                        _ => xml.FirstUnsupportedAttribute()
                    };
                }
                await xml.ConsumeEmptyAsync().ConfigureAwait(false);
            }
        }
        var pages = Has(EntryToken.Page);
        mapped &= attributeError is null && Has(EntryToken.LinkStart) && Has(EntryToken.Text) && Has(EntryToken.LinkEnd) && Has(EntryToken.Tab) == pages;
        return new(mapped ? style : null, pages, Has(EntryToken.Chapter), attributeError);

        bool Has(EntryToken token) => (seen & (1 << (int)token)) != 0;

        bool IsPlainLink()
        {
            if (r.GetAttribute("style-name", Text) is not { } link) { return true; }
            if (styles.LookupNamed(false, link) is { } definition) { return styles.Format(definition).Run == WordStyleFormat.Empty.Run; }
            return writer && link == "Index_20_Link";
        }
    }

    private DocumentIndexEntryStyle? EntryStyle(string name)
    {
        if (styles.LookupNamed(true, name) is { } declared) { return new(declared, null); }
        const string prefix = "Contents_20_";
        if (!writer || !name.StartsWith(prefix, StringComparison.Ordinal)) { return null; }
        var suffix = name.AsSpan(prefix.Length);
        var level = suffix switch { [>= '1' and <= '9'] => suffix[0] - '1', ['1', '0'] => 9, _ => -1 };
        if (level < 0) { return null; }
        // Writer creates missing contents styles from Index with a 5 mm step. An
        // implicit Index inherits Standard and excludes its entries from line numbering.
        var index = styles.LookupNamed(true, "Index");
        var basis = index ?? styles.LookupNamed(true, "Standard");
        var left = (int)decimal.Round(level * 5 * 1440m / 25.4m, 0, MidpointRounding.AwayFromZero);
        return new(basis, new() { Left = left, FirstLine = 0, AutomaticFirstLineIndent = false, SuppressLineNumbers = index is null ? true : null });
    }

    private async Task<bool> ReadNamedSourcesAsync(XmlPart xml, Dictionary<TextStyleDefinition, int>? selected,
        int level, IMemoryReservation memory)
    {
        var r = xml.Reader;
        var mapped = xml.CheckAttributes((Text, "outline-level"));
        if (r.IsEmptyElement) { return mapped; }
        var depth = r.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
            if (r.NodeType == XmlNodeType.Element)
            {
                if (!xml.Is(Text, "index-source-style"))
                {
                    xml.Unsupported("This table-of-contents source uses an unsupported style selector.");
                    mapped = false;
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    continue;
                }
                var name = r.GetAttribute("style-name", Text);
                if (string.IsNullOrEmpty(name)) { context.Invalid("An index source style requires a name."); }
                mapped &= xml.CheckAttributes((Text, "style-name"));
                if (selected is null)
                {
                    await xml.ConsumeEmptyAsync().ConfigureAwait(false);
                    continue;
                }
                if (styles.LookupNamed(true, name) is not { } source)
                {
                    xml.Unsupported("An index source names a style class or a style without a native paragraph binding. Lossy conversion keeps the saved entries.");
                    mapped = false;
                }
                else if (selected.TryGetValue(source, out var priorLevel))
                {
                    if (priorLevel != level)
                    {
                        xml.Unsupported("An index source style selects multiple levels. Lossy conversion keeps the saved entries.");
                        mapped = false;
                    }
                }
                else
                {
                    context.Grow(memory, checked(65536 + (selected.Count + 1L) * 256));
                    selected.Add(source, level);
                }
                await xml.ConsumeEmptyAsync().ConfigureAwait(false);
            }
            else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("An index source style list requires style elements."); }
        }
        return mapped;
    }

    private bool Boolean(string? value, bool fallback) => value is null ? fallback : DocumentTemporalStyles.Boolean(value, context);
    private int Level(string? source) => source is null ? 9 : Math.Min(ReadLevel(source), 9);

    private int ReadLevel(string? source)
    {
        var digits = source.AsSpan().Trim(); if (!digits.IsEmpty && digits[0] == '+') { digits = digits[1..]; }
        if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0) { context.Invalid("A table-of-contents outline level must be a positive integer."); }
        digits = digits.TrimStart('0'); if (digits.IsEmpty) { context.Invalid("A table-of-contents outline level must be positive."); }
        return digits.Length > 1 ? 10 : digits[0] - '0';
    }
}
