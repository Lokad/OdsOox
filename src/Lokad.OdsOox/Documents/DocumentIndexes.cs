using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct DocumentIndexEntryStyle(TextStyleDefinition? Base, WordParagraphFormat? Paragraph)
{
    public WordStyleFormat Inherited(TextStyles styles) => Base is { } definition ? styles.ParagraphFormat(definition) : styles.Default;

    public WordStyleFormat Apply(WordStyleFormat inherited) => Paragraph is null ? inherited
        : inherited with { Paragraph = inherited.Paragraph.Overlay(Paragraph) };
}

internal sealed record DocumentIndexEntry(DocumentIndexEntryStyle? Style, bool PageNumbers, bool ChapterNumbers, string? AttributeError);

internal sealed class DocumentIndex
{
    public WordField? Field { get; set; }
    public IReadOnlyDictionary<TextStyleDefinition, int>? NamedSources { get; set; }
    public int HeadingDepth { get; set; }
    public int EntryLevels { get; set; }
    public int EntryTemplateLevels { get; set; }
    public DocumentIndexEntry?[]? EntryTemplates { get; set; }
    public bool EmptyTitleTemplate { get; set; }
    public bool UnqualifiedFirstEntryTabs { get; set; }
    public XmlSourcePosition? First { get; set; }
    public XmlSourcePosition? Last { get; set; }
    public bool Mapped { get; set; } = true;
    public bool Entries { get; set; }
    public int Sources { get; set; }
    public int Bodies { get; set; }
}

// Retain generation settings and two cache endpoints, never the saved entry text.
internal sealed class DocumentIndexes(TextStyles styles, TextNumbering numbering, string? generator, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Text = OdfPackage.Text;
    private const int MaximumStyleArgumentLength = 255;
    private const int BodyOutlineLevel = 9;
    private readonly IMemoryReservation retained = context.Reserve(budget, 0);
    private readonly Dictionary<string, DocumentIndex> indexes = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, DocumentIndex> starts = [];
    private readonly Dictionary<XmlSourcePosition, WordField> ends = [];
    private readonly HashSet<TextStyleDefinition> secondaryStyles = [];
    private readonly HashSet<TextStyleDefinition> numberedStyles = [];
    private readonly DocumentIndexEntryStyle?[] entryStyles = new DocumentIndexEntryStyle?[9];
    private long characters;
    private int firstIncompatibleOutline = BodyOutlineLevel;
    private int incompatibleChapterLevels;
    private readonly record struct NativeStyle(string Name, int OutlineLevel);
    private sealed record Frame(int Depth, Kind Kind, bool Native, bool OtherStory, bool InCell, bool InList, DocumentIndex? Index);
    private enum Kind { Block, Index, Body, Title, List, Item, Table, Row, Cell, Paragraph, Inline, Note, Drawing, Omitted }

    public IReadOnlyList<DocumentIndexEntryStyle?> EntryStyles => entryStyles;

    public async Task PlanAsync(XmlPart xml, bool story, bool observeNamedStyles, bool observeMixedOutline, bool observeTemplates)
    {
        using var scratch = context.Reserve(budget, 65536);
        var frames = new List<Frame>(); var root = story ? xml.Reader.Depth : -1;
        if (story && !xml.Reader.IsEmptyElement) { frames.Add(new(root, Kind.Block, false, true, false, false, null)); }
        if (story && xml.Reader.IsEmptyElement) { return; }
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var r = xml.Reader;
            if (r.NodeType == XmlNodeType.EndElement)
            {
                if (frames.Count != 0 && frames[^1].Depth == r.Depth)
                {
                    var frame = frames[^1]; frames.RemoveAt(frames.Count - 1);
                    if (frame.Kind == Kind.Index && frame.Index is { } index) { Complete(index); }
                }
                if (r.Depth == root) { break; }
                continue;
            }
            if (r.NodeType != XmlNodeType.Element) { continue; }
            if (frames.Count == 0)
            {
                if (xml.Is(OdfPackage.Office, "text") && r.Depth == 2) { Push(Kind.Block, true, false, false, false, null); }
                else if (r.Depth == 1 && !xml.Is(OdfPackage.Office, "body")) { await xml.SkipElementAsync().ConfigureAwait(false); }
                continue;
            }
            var parent = frames[^1]; var kind = Child(parent.Kind, r.NamespaceURI, r.LocalName);
            if ((observeNamedStyles || observeTemplates) && kind == Kind.Omitted && r.NamespaceURI == OdtGraphicStyleReader.Draw
                && parent.Kind is Kind.Block or Kind.Body or Kind.Cell or Kind.Paragraph or Kind.Inline or Kind.Drawing)
            {
                kind = r.LocalName switch
                {
                    "frame" or "g" or "custom-shape" => Kind.Drawing,
                    "text-box" when parent.Kind == Kind.Drawing => Kind.Block,
                    _ => kind
                };
            }
            var current = parent.Index; var native = parent.Native;
            var otherStory = parent.OtherStory || kind is Kind.Note or Kind.Drawing;
            var inCell = parent.InCell || kind == Kind.Cell;
            var inList = parent.InList || kind == Kind.List;
            if (kind == Kind.Index)
            {
                if (parent.Kind == Kind.Body && parent.Index is { } enclosing)
                { context.Unsupported("Nested index generation has no qualified outer TOC range; all saved content is retained."); enclosing.Mapped = false; native = false; }
                var name = r.GetAttribute("name", Text); if (name is null) { context.Invalid("A table of contents requires a name."); }
                characters = checked(characters + name.Length); Admit();
                current = new() { Mapped = native };
                if (!indexes.TryAdd(name, current)) { context.Invalid("A table-of-contents name is duplicated."); }
                if (!native) { context.Unsupported("Table-of-contents generation in a cell, note or header/footer has no qualified mapping; its saved content is retained."); }
            }
            else if (parent.Kind == Kind.Index && xml.Is(Text, "table-of-content-source"))
            {
                if (current is null) { context.Invalid("An index source has no containing index."); }
                if (++current.Sources != 1 || current.Bodies != 0) { context.Invalid("A table of contents requires one source before its body."); }
                await new OdtIndexSourceReader(styles, generator, budget, context).ReadAsync(xml, current).ConfigureAwait(false);
                if (current.EntryTemplates is { } templates)
                {
                    foreach (var template in templates)
                    { characters = checked(characters + (template?.AttributeError?.Length ?? 0)); }
                    Admit();
                }
                if (current.NamedSources is { } named)
                {
                    characters = checked(characters + named.Count * 16L);
                    Admit();
                }
                continue;
            }
            else if (kind == Kind.Body && current is not null)
            {
                if (++current.Bodies != 1 || current.Sources != 1) { context.Invalid("A table of contents requires one body after its source."); }
                xml.CheckAttributes();
            }
            else if (parent.Kind == Kind.Body && current is not null)
            {
                if (kind == Kind.Paragraph)
                {
                    if (current.First is null)
                    {
                        current.First = xml.Position;
                        if (current.EntryTemplates is not null)
                        {
                            var style = r.GetAttribute("style-name", Text) is { } name ? styles.LookupParagraph(name, story) : null;
                            var format = style is null ? styles.Default : styles.ParagraphFormat(style);
                            current.UnqualifiedFirstEntryTabs = format.Paragraph.Tabs is { Count: > 0 } tabs
                                && (tabs.Count != 1 || tabs[0] is not { Alignment: "right", Leader: "dot" });
                        }
                    }
                    current.Last = xml.Position;
                    current.Entries = true;
                }
                else if (kind == Kind.Title && !current.Entries)
                {
                    if (current.EmptyTitleTemplate)
                    { context.Unsupported("The empty index creation title differs from its saved title. Lossy conversion retains the saved title separately from its TOC field."); }
                }
                else
                {
                    if (current.Mapped) { context.Unsupported("This index cache structure has no qualified native TOC field range; its complete saved content is retained without generation."); }
                    current.Mapped = false;
                }
            }
            if (kind is Kind.Cell or Kind.Note or Kind.Title or Kind.Drawing) { native = false; }
            if (kind == Kind.Paragraph)
            {
                var heading = observeTemplates && xml.Is(Text, "h");
                if ((observeNamedStyles && otherStory) || observeMixedOutline || heading || (observeTemplates && observeNamedStyles))
                {
                    var sourceStyle = r.GetAttribute("style-name", Text) is { } name ? styles.LookupParagraph(name, story) : null;
                    if (otherStory && styles.CommonParagraphStyle(sourceStyle) is { } named && !secondaryStyles.Contains(named))
                    {
                        characters = checked(characters + 16);
                        Admit();
                        secondaryStyles.Add(named);
                    }
                    if (observeMixedOutline) { ObserveMixedOutline(xml, sourceStyle, otherStory, inCell); }
                    if (observeTemplates) { ObserveChapterNumbers(xml, sourceStyle, heading, inList, otherStory, observeNamedStyles); }
                }
                // Paragraph contents are still traversed: notes can contain an index.
                Push(kind, native, otherStory, inCell, inList, current);
            }
            else if (kind != Kind.Omitted) { Push(kind, native, otherStory, inCell, inList, current); }
            else { await xml.SkipElementAsync().ConfigureAwait(false); }
        }

        void Push(Kind kind, bool native, bool otherStory, bool inCell, bool inList, DocumentIndex? index)
        {
            if (xml.Reader.IsEmptyElement)
            { if (kind == Kind.Index && index is not null) { Complete(index); } return; }
            if (frames.Count == frames.Capacity)
            { var capacity = Math.Max(8, checked(frames.Capacity * 2)); context.Grow(scratch, checked(65536 + capacity * 512L)); frames.Capacity = capacity; }
            frames.Add(new(xml.Reader.Depth, kind, native, otherStory, inCell, inList, index));
        }
    }

    private void ObserveChapterNumbers(XmlPart xml, TextStyleDefinition? definition, bool heading, bool inList, bool otherStory, bool observeNamedStyles)
    {
        var format = definition is null ? styles.Default : styles.ParagraphFormat(definition);
        var customNumber = inList || format.ListStyle is { Name.Length: > 0 };
        if (heading)
        {
            var level = DocumentHeadings.ReadLevel(xml, context);
            var numbered = HasChapterNumbers(level);
            if (customNumber || otherStory || numbered && format.DefaultOutline != level + 1)
            { incompatibleChapterLevels |= 1 << level; }
            customNumber |= numbered;
        }
        if (observeNamedStyles && customNumber && styles.CommonParagraphStyle(definition) is { } named && !numberedStyles.Contains(named))
        {
            characters = checked(characters + 16);
            Admit();
            numberedStyles.Add(named);
        }
    }

    private bool HasChapterNumbers(int level) => numbering.Outline?.Levels[level] is { } format
        && (format.Format != "none" || format.LabelFormat is not null);

    private int NativeOutline(TextStyleDefinition? style)
        => style is null ? BodyOutlineLevel : styles.ParagraphFormat(style).NativeOutlineLevel ?? BodyOutlineLevel;

    private void ObserveMixedOutline(XmlPart xml, TextStyleDefinition? definition, bool otherStory, bool inCell)
    {
        var source = xml.Is(Text, "h") ? DocumentHeadings.ReadLevel(xml, context) : BodyOutlineLevel;
        var direct = NativeOutline(definition);
        var common = styles.CommonParagraphStyle(definition);
        var contextual = common == definition ? direct : NativeOutline(common);
        var spacing = definition is null ? null : styles.Format(definition).Paragraph.ContextualSpacing;
        var native = (spacing ?? styles.Default.Paragraph.ContextualSpacing) == true ? contextual : direct;
        // Word's outline TOC reads the paragraph style, including inherited outline levels.
        // The applied paragraph outline can differ, even on ordinary text with a heading style.
        if (otherStory || source != native) { Exclude(native); }
        if (inCell && !spacing.HasValue && direct != contextual)
        {
            Exclude(direct);
            Exclude(contextual);
        }

        void Exclude(int level) => firstIncompatibleOutline = Math.Min(firstIncompatibleOutline, Math.Min(source, level));
    }

    public void PrepareFields()
    {
        var part = context.Part;
        context.Part = "content.xml";
        try
        {
            PrepareNamedSources();
            PrepareEntryStyles();
            foreach (var index in indexes.Values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (index.Field is not null && index.First is { } first && index.Last is { } last)
                { Admit(); starts.Add(first, index); ends.Add(last, index.Field); }
            }
        }
        finally { context.Part = part; }
    }

    private void PrepareNamedSources()
    {
        if (!indexes.Values.Any(index => index.Mapped && index.NamedSources is not null)) { return; }
        using var scratch = context.Reserve(budget, 65536);
        var priorPart = context.Part;
        context.Part = "content.xml";
        try
        {
            var nativeNameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var nativeNames = new Dictionary<TextStyleDefinition, List<NativeStyle>>();
            var hasMixed = indexes.Values.Any(index => index.Mapped && index.NamedSources is not null && index.HeadingDepth != 0);
            long catalogBytes = 65536;
            if (styles.HasContextualSpacing) { Count(styles.WordContextualName(null)); }
            foreach (var style in styles.Definitions)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!style.Key.Paragraph) { continue; }
                var nativeName = styles.WordName(style);
                Count(nativeName);
                var source = styles.CommonParagraphStyle(style);
                var outline = hasMixed ? NativeOutline(style) : BodyOutlineLevel;
                if (source is not null && style.Key.Scope != TextStyleScope.StylesAutomatic)
                { Add(source, new(nativeName, outline)); }
                if (styles.HasContextualVariant(style))
                {
                    var contextual = styles.WordContextualName(style);
                    Count(contextual);
                    Add(style, new(contextual, outline));
                }
            }

            foreach (var index in indexes.Values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!index.Mapped || index.NamedSources is not { } named) { continue; }
                if (firstIncompatibleOutline < index.HeadingDepth)
                {
                    context.Unsupported("A mixed table of contents needs the same heading levels on paragraphs and their native styles. Lossy conversion keeps the saved entries.");
                    continue;
                }
                if (named.Keys.Any(secondaryStyles.Contains))
                {
                    context.Unsupported("A selected index style occurs in a secondary story where Word cannot regenerate the same entry and page number. Lossy conversion keeps the saved entries.");
                    continue;
                }
                var argument = new StringBuilder();
                string? failure = null;
                foreach (var (source, level) in named)
                {
                    foreach (var (name, outline) in nativeNames[source])
                    {
                        // The outline switch provides this entry. Listing the same
                        // style again would duplicate it in Writer.
                        if (outline < index.HeadingDepth) { continue; }
                        if (string.Equals(name, "Normal", StringComparison.OrdinalIgnoreCase))
                        {
                            failure = "A selected index style uses Word's default paragraph name, which also selects unstyled paragraphs. Lossy conversion keeps the saved entries.";
                            break;
                        }
                        if (nativeNameCounts[name] != 1 || name.Length == 0 || name.AsSpan().Trim().Length != name.Length
                            || name.AsSpan().ContainsAny(",\"\\\t\r\n"))
                        {
                            failure = "A selected index style has an ambiguous native name or a name that cannot be expressed in a Word contents field. Lossy conversion keeps the saved entries.";
                            break;
                        }
                        var length = argument.Length + name.Length + (argument.Length == 0 ? 2L : 3L);
                        if (length > MaximumStyleArgumentLength)
                        {
                            failure = "The style selection exceeds Word's 255-character contents field argument. Lossy conversion keeps the saved entries.";
                            break;
                        }
                        if (argument.Length != 0) { argument.Append(','); }
                        argument.Append(name).Append(',').Append((char)('0' + level));
                        index.EntryLevels |= 1 << (level - 1);
                    }
                    if (failure is not null) { break; }
                }
                if (failure is not null) { context.Unsupported(failure); continue; }
                var heading = index.HeadingDepth == 0 ? "" : " \\o \"1-" + index.HeadingDepth.ToString(CultureInfo.InvariantCulture) + "\"";
                var selection = argument.Length == 0 ? "" : " \\t \"" + argument + "\"";
                var instruction = "TOC" + heading + selection + " \\h";
                characters = checked(characters + argument.Length + heading.Length + 16);
                Admit();
                index.Field = new(instruction, false) { Dirty = false };
            }

            void Count(string name)
            {
                catalogBytes = checked(catalogBytes + name.Length * 4L + 384);
                context.Grow(scratch, catalogBytes);
                nativeNameCounts[name] = nativeNameCounts.GetValueOrDefault(name) + 1;
            }

            void Add(TextStyleDefinition source, NativeStyle name)
            {
                if (!nativeNames.TryGetValue(source, out var names)) { nativeNames.Add(source, names = []); }
                names.Add(name);
            }
        }
        finally { context.Part = priorPart; }
    }

    private void PrepareEntryStyles()
    {
        if (!indexes.Values.Any(index => index.Field is not null && index.EntryTemplates is not null)) { return; }
        var claims = new DocumentIndexEntryStyle?[9];
        var claimed = 0;
        var builtIn = 0;
        var conflicts = 0;
        foreach (var index in indexes.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (index.Field is null) { continue; }
            index.EntryLevels |= (1 << index.HeadingDepth) - 1;
            var selected = index.EntryLevels & index.EntryTemplateLevels;
            if (selected != 0 && !PrepareEntryTemplate(index, selected)) { index.Field = null; continue; }
            for (var level = 0; level < claims.Length; level++)
            {
                var bit = 1 << level;
                if ((index.EntryLevels & bit) == 0) { continue; }
                if (index.EntryTemplates?[level]?.Style is not { } style) { builtIn |= bit; }
                else if (claims[level] is { } existing && existing != style) { conflicts |= bit; }
                else { claims[level] = style; claimed |= bit; }
            }
        }
        conflicts |= builtIn & claimed;
        foreach (var definition in styles.Definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!definition.Key.Paragraph) { continue; }
            var name = styles.WordName(definition);
            if (name.Length == 5 && name.AsSpan(0, 4).Equals("toc ", StringComparison.OrdinalIgnoreCase) && name[4] is >= '1' and <= '9')
            { conflicts |= 1 << (name[4] - '1'); }
        }
        foreach (var index in indexes.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (index.Field is null) { continue; }
            var selected = index.EntryLevels & index.EntryTemplateLevels;
            if (selected == 0) { continue; }
            if ((selected & conflicts) != 0)
            {
                context.Unsupported("Tables of contents share Word's entry styles by level. Conflicting styles require loss permission; the saved entries are retained.");
                index.Field = null;
                continue;
            }
            for (var level = 0; level < claims.Length; level++)
            { if ((selected & (1 << level)) != 0) { entryStyles[level] = claims[level]; } }
        }
    }

    private bool PrepareEntryTemplate(DocumentIndex index, int selected)
    {
        var templates = index.EntryTemplates ?? throw new InvalidOperationException();
        var headingLevels = (1 << index.HeadingDepth) - 1;
        if ((headingLevels & incompatibleChapterLevels) != 0 || index.NamedSources?.Keys.Any(numberedStyles.Contains) == true)
        { return Unsupported("This index entry template selects headings or styles with different native chapter numbering."); }
        var withoutPages = 0;
        for (var level = 0; level < templates.Length; level++)
        {
            var bit = 1 << level;
            if ((selected & bit) == 0 || templates[level] is not { } entry) { continue; }
            if (entry.Style is not { } style)
            {
                context.Unsupported(entry.AttributeError ?? OdtIndexSourceReader.UnsupportedEntryTemplate);
                return false;
            }
            if ((headingLevels & bit) != 0 && HasChapterNumbers(level)
                && (!entry.ChapterNumbers || numbering.Outline?.Levels[level] is not { Format: "decimal", Layout.Suffix: "space", LabelFormat: null }))
            { return Unsupported("This index entry template has no equivalent native chapter number and separator."); }
            if (!CanBind(style))
            { return Unsupported("This index entry paragraph style requires formatting that Word cannot inherit in a generated entry."); }
            if (!entry.PageNumbers) { withoutPages |= bit; }
        }
        if (index.UnqualifiedFirstEntryTabs && withoutPages != index.EntryLevels)
        { return Unsupported("The first saved entry's tab stops have no qualified mapping to generated dotted page tabs in Word."); }
        if (withoutPages == 0) { return true; }
        var first = BitOperations.TrailingZeroCount((uint)withoutPages);
        var last = BitOperations.Log2((uint)withoutPages);
        var range = ((1 << (last - first + 1)) - 1) << first;
        if ((range & index.EntryLevels) != withoutPages)
        { return Unsupported("Word's contents field can omit page numbers in only one range of levels."); }
        var field = index.Field ?? throw new InvalidOperationException();
        var argument = withoutPages == index.EntryLevels ? "" : $" \"{(char)('1' + first)}-{(char)('1' + last)}\"";
        index.Field = field with { Instruction = field.Instruction + " \\n" + argument };
        return true;

        bool Unsupported(string message)
        {
            context.Unsupported(message + " Lossy conversion retains the saved entries without generation.");
            return false;
        }
    }

    private bool CanBind(DocumentIndexEntryStyle style)
    {
        var format = style.Apply(style.Inherited(styles));
        var paragraph = format.Paragraph;
        var run = format.Run;
        return styles.Default.Paragraph.Tabs is not { Count: > 0 } && style.Base?.UsesDirectMargins != true
            && !format.ControlsLayout && format.NativeOutlineLevel is not (< BodyOutlineLevel)
            && format.ListStyle is not { Name.Length: > 0 } && paragraph.Direction is not ParagraphDirection.RightToLeft
            && paragraph.Right.GetValueOrDefault() == 0 && paragraph.Borders is null && paragraph.ContextualSpacing != true
            && !run.NeedsAsianFormatting && !run.NeedsComplexPosition && run.TextTransform is null or OdtTextTransform.None
            && run.Outline != true && run.Relief is null or WordFontRelief.None && run.Shadow is not { Active: true }
            && run.Combination.Active.Mode is null && (!styles.HasDoubleStrikethrough || run.Strike == default);
    }

    public static string EntryStyleName(int level) => "toc " + (char)('1' + level);

    private void Complete(DocumentIndex index)
    {
        if (index.Sources != 1 || index.Bodies != 1) { context.Invalid("A table of contents requires exactly one generation source and one saved body."); }
        if (!index.Mapped) { index.Field = null; }
    }

    public DocumentIndex Find(XmlPart xml)
    {
        var name = xml.Reader.GetAttribute("name", Text);
        if (name is null) { context.Invalid("A table of contents requires a name."); }
        if (!indexes.TryGetValue(name, out var index)) { context.Invalid("A table of contents was not indexed from the source."); }
        return index;
    }
    public WordField? Start(XmlSourcePosition position) => starts.TryGetValue(position, out var index) ? index.Field : null;
    public WordField? End(XmlSourcePosition position) => ends.TryGetValue(position, out var field) ? field : null;
    private void Admit() => context.Grow(retained, checked(65536 + characters * 16 + (indexes.Count + starts.Count + 2L) * 8192));
    public void Dispose() => retained.Dispose();

    private static Kind Child(Kind parent, string ns, string name) => parent switch
    {
        Kind.Block or Kind.Cell or Kind.Body or Kind.Title when ns == Text && name == "table-of-content" => Kind.Index,
        Kind.Index when ns == Text && name == "index-body" => Kind.Body,
        Kind.Body or Kind.Title or Kind.Block or Kind.Cell when ns == Text && name == "index-title" => Kind.Title,
        Kind.Block or Kind.Cell or Kind.Body or Kind.Title when ns == Text && name == "section" => Kind.Block,
        Kind.Block or Kind.Cell or Kind.Body or Kind.Title or Kind.Item or Kind.Drawing when ns == Text && name is "p" or "h" => Kind.Paragraph,
        Kind.Block or Kind.Cell or Kind.Body or Kind.Title or Kind.Item when ns == Text && name == "list" => Kind.List,
        Kind.List when ns == Text && name is "list-header" or "list-item" => Kind.Item,
        Kind.Block or Kind.Cell or Kind.Body or Kind.Title or Kind.Item when ns == OdfPackage.Table && name == "table" => Kind.Table,
        Kind.Table when ns == OdfPackage.Table && name is "table-row-group" or "table-header-rows" or "table-rows" => Kind.Table,
        Kind.Table when ns == OdfPackage.Table && name == "table-row" => Kind.Row,
        Kind.Row when ns == OdfPackage.Table && name == "table-cell" => Kind.Cell,
        Kind.Paragraph or Kind.Inline when ns == Text && name is "a" or "span" => Kind.Inline,
        Kind.Paragraph or Kind.Inline when ns == Text && name == "note" => Kind.Note,
        Kind.Note when ns == Text && name == "note-body" => Kind.Block,
        _ => Kind.Omitted
    };
}
