using System.Xml;

namespace Lokad.OdsOox;

internal sealed class DocumentIndex(string name)
{
    public string Name { get; } = name;
    public WordField? Field { get; set; }
    public XmlSourcePosition? First { get; set; }
    public XmlSourcePosition? Last { get; set; }
    public bool Mapped { get; set; } = true;
    public bool Entries { get; set; }
    public int Sources { get; set; }
    public int Bodies { get; set; }
}

// Retain generation settings and two cache endpoints, never the saved entry text.
internal sealed class DocumentIndexes(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Text = OdfPackage.Text;
    private readonly IMemoryReservation retained = context.Reserve(budget, 0);
    private readonly Dictionary<string, DocumentIndex> indexes = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, DocumentIndex> starts = [];
    private readonly Dictionary<XmlSourcePosition, WordField> ends = [];
    private long characters;
    private sealed record Frame(int Depth, Kind Kind, bool Native, DocumentIndex? Index);
    private enum Kind { Block, Index, Body, Title, List, Item, Table, Row, Cell, Paragraph, Inline, Note, Omitted }

    public async Task PlanAsync(XmlPart xml, bool story)
    {
        using var scratch = context.Reserve(budget, 65536);
        var frames = new List<Frame>(); var root = story ? xml.Reader.Depth : -1;
        if (story && !xml.Reader.IsEmptyElement) { frames.Add(new(root, Kind.Block, false, null)); }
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
                if (xml.Is(OdfPackage.Office, "text") && r.Depth == 2) { Push(Kind.Block, true, null); }
                else if (r.Depth == 1 && !xml.Is(OdfPackage.Office, "body")) { await xml.SkipElementAsync().ConfigureAwait(false); }
                continue;
            }
            var parent = frames[^1]; var kind = Child(parent.Kind, r.NamespaceURI, r.LocalName);
            var current = parent.Index; var native = parent.Native;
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
                current.Field = await new OdtIndexSourceReader(budget, context).ReadAsync(xml).ConfigureAwait(false);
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
            if (kind is Kind.Cell or Kind.Note or Kind.Title) { native = false; }
            if (kind == Kind.Paragraph)
            {
                // Paragraph contents are still traversed: notes can contain an index.
                Push(kind, native, current);
            }
            else if (kind != Kind.Omitted) { Push(kind, native, current); }
            else { await xml.SkipElementAsync().ConfigureAwait(false); }
        }

        void Push(Kind kind, bool native, DocumentIndex? index)
        {
            if (xml.Reader.IsEmptyElement)
            { if (kind == Kind.Index && index is not null) { Complete(index); } return; }
            if (frames.Count == frames.Capacity)
            { var capacity = Math.Max(8, checked(frames.Capacity * 2)); context.Grow(scratch, checked(65536 + capacity * 512L)); frames.Capacity = capacity; }
            frames.Add(new(xml.Reader.Depth, kind, native, index));
        }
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
        Kind.Block or Kind.Cell or Kind.Body or Kind.Title or Kind.Item when ns == Text && name is "p" or "h" => Kind.Paragraph,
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
