using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class DocumentIndex(string name)
{
    public string Name { get; } = name;
    public WordField? Field { get; set; }
    public IReadOnlyDictionary<TextStyleDefinition, int>? NamedSources { get; set; }
    public XmlSourcePosition? First { get; set; }
    public XmlSourcePosition? Last { get; set; }
    public bool Mapped { get; set; } = true;
    public bool Entries { get; set; }
    public int Sources { get; set; }
    public int Bodies { get; set; }
}

// Retain generation settings and two cache endpoints, never the saved entry text.
internal sealed class DocumentIndexes(TextStyles styles, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Text = OdfPackage.Text;
    private const int MaximumStyleArgumentLength = 255;
    private readonly IMemoryReservation retained = context.Reserve(budget, 0);
    private readonly Dictionary<string, DocumentIndex> indexes = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, DocumentIndex> starts = [];
    private readonly Dictionary<XmlSourcePosition, WordField> ends = [];
    private readonly HashSet<TextStyleDefinition> secondaryStyles = [];
    private long characters;
    private sealed record Frame(int Depth, Kind Kind, bool Native, bool OtherStory, DocumentIndex? Index);
    private enum Kind { Block, Index, Body, Title, List, Item, Table, Row, Cell, Paragraph, Inline, Note, Drawing, Omitted }

    public async Task PlanAsync(XmlPart xml, bool story, bool observeNamedStyles)
    {
        using var scratch = context.Reserve(budget, 65536);
        var frames = new List<Frame>(); var root = story ? xml.Reader.Depth : -1;
        if (story && !xml.Reader.IsEmptyElement) { frames.Add(new(root, Kind.Block, false, true, null)); }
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
                if (xml.Is(OdfPackage.Office, "text") && r.Depth == 2) { Push(Kind.Block, true, false, null); }
                else if (r.Depth == 1 && !xml.Is(OdfPackage.Office, "body")) { await xml.SkipElementAsync().ConfigureAwait(false); }
                continue;
            }
            var parent = frames[^1]; var kind = Child(parent.Kind, r.NamespaceURI, r.LocalName);
            if (observeNamedStyles && kind == Kind.Omitted && r.NamespaceURI == OdtGraphicStyleReader.Draw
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
            if (kind == Kind.Index)
            {
                if (parent.Kind == Kind.Body && parent.Index is { } enclosing)
                { context.Unsupported("Nested index generation has no qualified outer TOC range; all saved content is retained."); enclosing.Mapped = false; native = false; }
                var name = r.GetAttribute("name", Text); if (name is null) { context.Invalid("A table of contents requires a name."); }
                characters = checked(characters + name.Length); Admit();
                current = new(name) { Mapped = native };
                if (!indexes.TryAdd(name, current)) { context.Invalid("A table-of-contents name is duplicated."); }
                if (!native) { context.Unsupported("Table-of-contents generation in a cell, note or header/footer has no qualified mapping; its saved content is retained."); }
            }
            else if (parent.Kind == Kind.Index && xml.Is(Text, "table-of-content-source"))
            {
                if (current is null) { context.Invalid("An index source has no containing index."); }
                if (++current.Sources != 1 || current.Bodies != 0) { context.Invalid("A table of contents requires one source before its body."); }
                var source = await new OdtIndexSourceReader(styles, budget, context).ReadAsync(xml).ConfigureAwait(false);
                current.Field = source.Field;
                if (source.NamedSources is { } named)
                {
                    characters = checked(characters + named.Count * 16L);
                    Admit();
                    current.NamedSources = named;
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
                { current.First ??= xml.Position; current.Last = xml.Position; current.Entries = true; }
                else if (kind == Kind.Title && !current.Entries) { }
                else
                {
                    if (current.Mapped) { context.Unsupported("This index cache structure has no qualified native TOC field range; its complete saved content is retained without generation."); }
                    current.Mapped = false;
                }
            }
            if (kind is Kind.Cell or Kind.Note or Kind.Title or Kind.Drawing) { native = false; }
            if (kind == Kind.Paragraph)
            {
                if (observeNamedStyles && otherStory && r.GetAttribute("style-name", Text) is { } name
                    && styles.LookupParagraph(name, story) is { } sourceStyle
                    && styles.CommonParagraphStyle(sourceStyle) is { } named && !secondaryStyles.Contains(named))
                {
                    characters = checked(characters + 16);
                    Admit();
                    secondaryStyles.Add(named);
                }
                // Paragraph contents are still traversed: notes can contain an index.
                Push(kind, native, otherStory, current);
            }
            else if (kind != Kind.Omitted) { Push(kind, native, otherStory, current); }
            else { await xml.SkipElementAsync().ConfigureAwait(false); }
        }

        void Push(Kind kind, bool native, bool otherStory, DocumentIndex? index)
        {
            if (xml.Reader.IsEmptyElement)
            { if (kind == Kind.Index && index is not null) { Complete(index); } return; }
            if (frames.Count == frames.Capacity)
            { var capacity = Math.Max(8, checked(frames.Capacity * 2)); context.Grow(scratch, checked(65536 + capacity * 512L)); frames.Capacity = capacity; }
            frames.Add(new(xml.Reader.Depth, kind, native, otherStory, index));
        }
    }

    public void PrepareNamedSources()
    {
        if (!indexes.Values.Any(index => index.Mapped && index.NamedSources is not null)) { return; }
        using var scratch = context.Reserve(budget, 65536);
        var priorPart = context.Part;
        context.Part = "content.xml";
        try
        {
            var nativeNameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var nativeNames = new Dictionary<TextStyleDefinition, List<string>>();
            long catalogBytes = 65536;
            if (styles.HasContextualSpacing) { Count(DocxWriter.ContextualStyleName(null)); }
            foreach (var style in styles.Definitions)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!style.Key.Paragraph) { continue; }
                Count(style.DisplayName);
                var source = styles.CommonParagraphStyle(style);
                if (source is not null && style.Key.Scope != TextStyleScope.StylesAutomatic)
                { Add(source, style.DisplayName); }
                if (styles.HasContextualSpacing && style.Key.Scope == TextStyleScope.Named)
                {
                    var contextual = DocxWriter.ContextualStyleName(style.DisplayName);
                    Count(contextual);
                    Add(style, contextual);
                }
            }

            foreach (var index in indexes.Values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!index.Mapped || index.NamedSources is not { } named) { continue; }
                if (named.Keys.Any(secondaryStyles.Contains))
                {
                    context.Unsupported("A selected index style occurs in a secondary story where Word cannot regenerate the same entry and page number. Lossy conversion keeps the saved entries.");
                    continue;
                }
                var argument = new StringBuilder();
                string? failure = null;
                foreach (var (source, level) in named)
                {
                    foreach (var name in nativeNames[source])
                    {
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
                    }
                    if (failure is not null) { break; }
                }
                if (failure is not null) { context.Unsupported(failure); continue; }
                characters = checked(characters + argument.Length + 16);
                Admit();
                index.Field = new("TOC \\t \"" + argument + "\" \\h", false) { Dirty = false };
                Complete(index);
            }

            void Count(string name)
            {
                catalogBytes = checked(catalogBytes + name.Length * 4L + 384);
                context.Grow(scratch, catalogBytes);
                nativeNameCounts[name] = nativeNameCounts.GetValueOrDefault(name) + 1;
            }

            void Add(TextStyleDefinition source, string name)
            {
                if (!nativeNames.TryGetValue(source, out var names)) { nativeNames.Add(source, names = []); }
                names.Add(name);
            }
        }
        finally { context.Part = priorPart; }
    }

    private void Complete(DocumentIndex index)
    {
        if (index.Sources != 1 || index.Bodies != 1) { context.Invalid("A table of contents requires exactly one generation source and one saved body."); }
        if (!index.Mapped) { index.Field = null; }
        if (index.Field is not null && index.First is { } first && index.Last is { } last)
        { Admit(); starts.Add(first, index); ends.Add(last, index.Field); }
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
