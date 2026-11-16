using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record RevisionAttribution(string Author, string Date);
internal sealed class RevisionSource(string name, string kind, RevisionAttribution? attribution)
{
    public string Name { get; } = name;
    public string Kind { get; } = kind;
    public RevisionAttribution? Attribution { get; } = attribution;
    public bool Used { get; set; }
    public bool Produced { get; set; }
}

internal readonly record struct WordRevision(int Id, RevisionAttribution Attribution)
{
    public async Task StartAsync(XmlWriter writer)
    {
        await DocxWriter.Start(writer, "ins").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "id", Id.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "author", Attribution.Author).ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "date", Attribution.Date).ConfigureAwait(false);
    }
    public async Task EmptyAsync(XmlWriter writer)
    { await StartAsync(writer).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false); }
}

// Uses the existing identity pass to plan paragraph marks. Native run fragments receive
// fresh IDs; source definitions and active memberships retain their shared attribution.
internal sealed class DocumentRevisions(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Xml = "http://www.w3.org/XML/1998/namespace";
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<string, string> aliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RevisionSource> definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<int, SourceStory> sourceStories = [];
    private readonly Dictionary<XmlSourcePosition, string[]> paragraphMarks = [];
    private readonly LinkedList<RevisionSource> active = [];
    private readonly Dictionary<RevisionSource, LinkedListNode<RevisionSource>> activeNodes = [];
    private int activeCapacity;
    private readonly HashSet<string> structural = new(StringComparer.Ordinal);
    private long bytes;
    private int nextId;
    private bool observed;
    private bool contentSeen;
    private int declarationDepth;
    private bool read;
    public bool? TrackChanges { get; private set; }
    public bool HasDeclarations => read;
    public IEnumerable<RevisionSource> Active => active;
    public int ActiveCount => active.Count;
    public bool HasInsertions { get; private set; }

    public void Observe(XmlPart xml, int story, bool declarations, bool paragraph, bool marker)
    {
        var reader = xml.Reader;
        if (declarations)
        {
            if (observed || contentSeen) { context.Invalid("Tracked change definitions are duplicated or follow their text."); }
            observed = true; declarationDepth = reader.Depth;
        }
        if (paragraph) { contentSeen = true; }
        if (!observed) { return; }
        if (xml.Is(OdfPackage.Text, "changed-region") && reader.Depth == declarationDepth + 1)
        {
            var modern = reader.GetAttribute("id", Xml); var legacy = reader.GetAttribute("id", OdfPackage.Text);
            var name = Identity(modern ?? legacy);
            Admit(4096 + (name.Length + (long)(legacy?.Length ?? 0)) * 8);
            if (!aliases.TryAdd(name, name)) { context.Invalid("A changed-region identity is duplicated."); }
            if (legacy is not null && legacy != name && !aliases.TryAdd(Identity(legacy), name)) { context.Invalid("A legacy change identity is ambiguous."); }
        }
        if (paragraph)
        {
            var state = Story(story); state.Paragraph = xml.ParagraphPosition; state.Depth = reader.Depth;
            if (reader.IsEmptyElement) { EndParagraph(story, reader.Depth); }
        }
        if (!marker || reader.NamespaceURI != OdfPackage.Text || reader.LocalName is not ("change-start" or "change-end")) { return; }
        var id = ResolveName(reader.GetAttribute("change-id", OdfPackage.Text)); var current = Story(story);
        if (reader.LocalName == "change-start")
        {
            if (current.Open.ContainsKey(id)) { context.Invalid("A change range starts while the same source change is already open."); }
            if (current.Active.Count == current.Capacity)
            {
                var capacity = current.Capacity == 0 ? 4 : checked(current.Capacity * 2);
                Admit((capacity - current.Capacity) * 256L); current.Capacity = capacity;
            }
            current.Open.Add(id, current.Active.AddLast(id));
        }
        else if (current.Open.Remove(id, out var node)) { current.Active.Remove(node); }
        else { context.Invalid("A change range end has no start in its text story."); }
    }

    public void EndParagraph(int story, int depth)
    {
        if (!sourceStories.TryGetValue(story, out var state) || state.Depth != depth) { return; }
        if (state.Active.Count != 0)
        {
            Admit(2048 + state.Active.Count * 32L);
            paragraphMarks.Add(state.Paragraph, state.Active.ToArray());
        }
        state.Depth = -1;
    }

    public void Prepare()
    {
        foreach (var state in sourceStories.Values)
        { context.CancellationToken.ThrowIfCancellationRequested(); if (state.Active.Count != 0) { context.Invalid("A tracked range crosses independent text stories or has no end."); } }
    }

    public void ObserveStructure(int story)
    {
        if (!sourceStories.TryGetValue(story, out var state)) { return; }
        foreach (var name in state.Active)
        { context.CancellationToken.ThrowIfCancellationRequested(); if (structural.Add(name)) { Admit(2048); } }
    }

    public async Task ReadDefinitionsAsync(XmlPart xml)
    {
        if (!observed || read) { context.Invalid("Tracked definitions are not in their indexed document scope."); }
        read = true; var tracking = xml.Reader.GetAttribute("track-changes", OdfPackage.Text);
        var enabled = true;
        if (tracking is not null && !OdfLexical.TryBoolean(tracking.AsSpan().Trim(" \t\r\n"), out enabled)) { context.Invalid("The track-changes policy is not an ODF boolean."); }
        TrackChanges = enabled;
        xml.CheckAttributes((OdfPackage.Text, "track-changes"));
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Is(OdfPackage.Text, "changed-region")) { await RegionAsync(xml).ConfigureAwait(false); }
            else if (xml.Reader.NodeType == XmlNodeType.Element) { context.Unsupported("This tracked-change definition is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in tracked definitions."); }
        }
        foreach (var name in structural)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (definitions.TryGetValue(name, out var source) && source.Kind == "insertion")
            { context.Unsupported("Insertion tracking of table, cell or section structure has no qualified native mapping; text fragments alone are retained."); }
        }
    }

    private async Task RegionAsync(XmlPart xml)
    {
        var name = ResolveName(xml.Reader.GetAttribute("id", Xml) ?? xml.Reader.GetAttribute("id", OdfPackage.Text));
        xml.CheckAttributes((Xml, "id"), (OdfPackage.Text, "id"));
        RevisionSource? source = null; var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    if (source is not null) { context.Invalid("A changed region has multiple change definitions."); }
                    var kind = xml.Reader.NamespaceURI == OdfPackage.Text ? xml.Reader.LocalName : "unknown";
                    if (kind == "insertion") { source = new(name, kind, await InsertionAsync(xml).ConfigureAwait(false)); }
                    else
                    {
                        context.Unsupported("This deletion or formatting history has no qualified native revision mapping and is omitted.");
                        source = new(name, kind, null); await xml.SkipElementAsync().ConfigureAwait(false);
                    }
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a changed region."); }
            }
        }
        if (source is null || !definitions.TryAdd(name, source)) { context.Invalid("A changed region is empty or duplicated."); }
        HasInsertions |= source.Kind == "insertion";
    }

    private async Task<RevisionAttribution> InsertionAsync(XmlPart xml)
    {
        xml.CheckAttributes(); RevisionAttribution? result = null; var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(OdfPackage.Office, "change-info"))
                { if (result is not null) { context.Invalid("Change attribution is duplicated."); } result = await AttributionAsync(xml).ConfigureAwait(false); }
                else if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("An insertion definition contains unexpected content."); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Insertion text belongs at its change markers."); }
            }
        }
        if (result is null) { context.Invalid("A tracked insertion requires change attribution."); }
        return result;
    }

    private async Task<RevisionAttribution> AttributionAsync(XmlPart xml)
    {
        xml.CheckAttributes(); string? author = null, date = null; var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(DocumentAttribution.Dc, "creator"))
                { if (author is not null) { Duplicate(); } author = await DocumentAttribution.ReadTextAsync(xml, budget, context, false, true, 255, Admit).ConfigureAwait(false); }
                else if (xml.Is(DocumentAttribution.Dc, "date"))
                {
                    if (date is not null) { Duplicate(); }
                    date = DocumentAttribution.Date(await DocumentAttribution.ReadTextAsync(xml, budget, context, true, true, 0, Admit).ConfigureAwait(false), context);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { context.Unsupported("An authored comment on this change has no native revision-comment binding and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in change attribution."); }
            }
        }
        if (author is null || date is null) { context.Invalid("Change attribution requires its authored creator and date elements."); }
        return new(author, date);
        void Duplicate() => context.Invalid("Change attribution metadata is duplicated.");
    }

    public RevisionSource? Marker(XmlPart xml)
    {
        if (!read) { return null; } // ODF ignores every change mark when its scope has no declarations.
        var name = ResolveName(xml.Reader.GetAttribute("change-id", OdfPackage.Text));
        if (!definitions.TryGetValue(name, out var source)) { context.Invalid("A change marker references a missing definition."); }
        var kind = xml.Reader.LocalName;
        if (source.Kind == "deletion" && kind != "change" || source.Kind == "insertion" && kind == "change") { context.Invalid("A change marker and its definition have different change types."); }
        if (source.Kind != "insertion") { return null; }
        source.Used = true;
        if (kind == "change-start")
        {
            if (activeNodes.ContainsKey(source)) { context.Unsupported("A repeated insertion range crosses its repeated boundary; the first range is retained."); return null; }
            if (active.Count == activeCapacity)
            { var capacity = activeCapacity == 0 ? 4 : checked(activeCapacity * 2); Admit((capacity - activeCapacity) * 256L); activeCapacity = capacity; }
            activeNodes.Add(source, active.AddLast(source));
        }
        else if (activeNodes.Remove(source, out var node)) { active.Remove(node); }
        else { context.Unsupported("A repeated insertion end has no expanded start and is omitted."); return null; }
        return source;
    }

    public WordRevision Next(RevisionSource source)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (nextId == int.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Native revision identities are exhausted."); }
        source.Produced = true;
        return new(nextId++, source.Attribution ?? throw new InvalidOperationException("Only attributed insertions produce native revisions."));
    }

    public WordRevision? ParagraphMark(XmlSourcePosition position)
    {
        if (!paragraphMarks.TryGetValue(position, out var names)) { return null; }
        RevisionSource? selected = null;
        foreach (var name in names)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!definitions.TryGetValue(name, out var source)) { context.Invalid("Paragraph tracking references missing change metadata."); }
            if (source.Kind != "insertion") { continue; }
            if (selected is not null) { context.Unsupported("Overlapping insertions cannot share a single native paragraph-mark attribution; the innermost is retained."); }
            selected = source;
        }
        return selected is null ? null : Next(selected);
    }

    public void FinishStory()
    {
        if (active.Count != 0) { context.Unsupported("An insertion extends beyond the converted story; its emitted fragments are retained."); active.Clear(); activeNodes.Clear(); }
    }
    public void Finish()
    {
        foreach (var source in definitions.Values)
        { context.CancellationToken.ThrowIfCancellationRequested(); if (source.Kind == "insertion" && (!source.Used || !source.Produced)) { context.Unsupported("An insertion has no converted content attachment; its unattached history is omitted."); } }
    }
    private SourceStory Story(int story)
    {
        if (sourceStories.TryGetValue(story, out var result)) { return result; }
        Admit(4096); result = new(); sourceStories.Add(story, result); return result;
    }
    private string ResolveName(string? name)
    {
        if (name is null) { context.Invalid("A change identity is missing."); }
        if (!aliases.TryGetValue(name, out var value)) { context.Invalid("A change marker references an undeclared region identity."); }
        return value;
    }
    private string Identity(string? value)
    {
        if (string.IsNullOrEmpty(value)) { context.Invalid("A change identity is missing."); }
        var first = true;
        foreach (var rune in value.EnumerateRunes())
        {
            context.CancellationToken.ThrowIfCancellationRequested(); var c = rune.Value;
            var start = c == '_' || c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= 0xC0 and <= 0xD6 or >= 0xD8 and <= 0xF6 or >= 0xF8 and <= 0x2FF
                or >= 0x370 and <= 0x37D or >= 0x37F and <= 0x1FFF or >= 0x200C and <= 0x200D or >= 0x2070 and <= 0x218F or >= 0x2C00 and <= 0x2FEF
                or >= 0x3001 and <= 0xD7FF or >= 0xF900 and <= 0xFDCF or >= 0xFDF0 and <= 0xFFFD or >= 0x10000 and <= 0xEFFFF;
            if (!start && (first || !(c is '-' or '.' or >= '0' and <= '9' or 0xB7 or >= 0x300 and <= 0x36F or >= 0x203F and <= 0x2040))) { context.Invalid("A change identity is not an XML NCName."); }
            first = false;
        }
        return value;
    }
    private void Admit(long amount) { var next = checked(bytes + amount); context.Grow(memory, next); bytes = next; }
    public void Dispose() => memory.Dispose();
    private sealed class SourceStory
    {
        public LinkedList<string> Active { get; } = [];
        public Dictionary<string, LinkedListNode<string>> Open { get; } = new(StringComparer.Ordinal);
        public int Capacity { get; set; }
        public XmlSourcePosition Paragraph { get; set; }
        public int Depth { get; set; } = -1;
    }
}
