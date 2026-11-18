using System.Xml;
using Grammar = Lokad.OdsOox.DocumentLinks.Grammar;

namespace Lokad.OdsOox;

internal readonly record struct WordTextBoxLink(ushort Story, ushort Sequence);

internal sealed class TextFrameBindings(ConversionContext context)
{
    private readonly Dictionary<string, Binding> frames = new(StringComparer.Ordinal);
    private int used;
    public void Add(string name, WordTextBoxLink link) => frames.Add(name, new(link));
    public bool Any => frames.Count != 0;
    public WordTextBoxLink? Find(string? name) => name is not null && frames.TryGetValue(name, out var binding) ? binding.Link : null;

    public void Use(string name)
    {
        var binding = frames[name];
        if (binding.Used) { context.Invalid("A planned linked text frame is emitted more than once."); }
        binding.Used = true;
        used++;
    }

    public void Verify()
    {
        if (used != frames.Count) { context.Invalid("A planned member of a linked text frame story is missing from the native story."); }
    }

    private sealed class Binding(WordTextBoxLink link)
    {
        public WordTextBoxLink Link { get; } = link;
        public bool Used { get; set; }
    }
}

internal sealed class LinkedTextFrames(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Draw = OdtGraphicStyleReader.Draw;
    private const string Svg = OdtGraphicStyleReader.Svg;
    private const string Text = OdfPackage.Text;
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<string, TextFrameBindings> stories = new(StringComparer.Ordinal);
    private int storyId;
    private long retained;

    public TextFrameBindings? At(string part) => stories.GetValueOrDefault(part);

    // Inspect one physical story before emitting any of its shapes. Scratch holds
    // names and graph edges, while only resolved bindings survive this scan.
    public async Task PlanAsync(XmlPart xml, string part, bool main, DocumentGraphicStyles styles)
    {
        var reader = xml.Reader;
        if (reader.IsEmptyElement) { return; }
        using var scratch = context.Reserve(budget, 65536);
        var rootDepth = reader.Depth;
        var parents = new List<ScanScope> { new(rootDepth, main ? Grammar.Body : Grammar.Block, !main, null, null) };
        var byName = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        var ordered = new List<Candidate>();
        var incoming = new Dictionary<string, int>(StringComparer.Ordinal);
        var bodyBlock = false;
        long storage = 65536;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (reader.Depth == rootDepth) { break; }
                if (reader.Depth == parents[^1].Depth)
                {
                    storage -= parents[^1].Frame?.TemporaryBytes ?? 0;
                    parents.RemoveAt(parents.Count - 1);
                }
                continue;
            }
            var parent = parents[^1];
            if (reader.NodeType != XmlNodeType.Element)
            {
                if (parent.TextBox is { HasContent: false } box && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        if (reader.XmlSpace != XmlSpace.Preserve && xml.TextChunk(count).IndexOfAnyExcept(" \t\r\n") < 0) { continue; }
                        box.HasContent = true;
                        break;
                    }
                }
                continue;
            }

            var grammar = DocumentLinks.Child(parent.Kind, reader.NamespaceURI, reader.LocalName);
            if (grammar is Grammar.Note or Grammar.Comment) { await xml.SkipElementAsync().ConfigureAwait(false); continue; }
            if (!parent.InCell && grammar is Grammar.Paragraph or Grammar.List or Grammar.Table) { bodyBlock = true; }

            Candidate? frame = null;
            var textBox = parent.TextBox;
            if (textBox is not null)
            {
                // Writer emits at most one empty paragraph as a continuation placeholder.
                if (!xml.Is(Text, "p") || ++textBox.Paragraphs > 1) { textBox.HasContent = true; }
            }
            if (xml.Is(Draw, "frame"))
            {
                var name = reader.GetAttribute("name", Draw);
                var paragraph = parent.Kind is Grammar.Paragraph or Grammar.Inline;
                var page = main && parent.Kind == Grammar.Block && !parent.InCell && !bodyBlock;
                var width = reader.GetAttribute("width", Svg);
                var height = reader.GetAttribute("height", Svg);
                var positionable = false;
                if (paragraph || page)
                {
                    var style = styles.Find(reader.GetAttribute("style-name", Draw), !main);
                    var anchor = reader.GetAttribute("anchor-type", Text) ?? style.Anchor ?? "paragraph";
                    var physicalPage = reader.GetAttribute("anchor-page-number", Text);
                    positionable = page ? anchor == "page" && physicalPage is not null && FirstPage(physicalPage)
                        : physicalPage is null && anchor is "paragraph" or "char" or "page";
                }
                var bytes = 832 + ((name?.Length ?? 0L) + (width?.Length ?? 0L) + (height?.Length ?? 0L)) * 8;
                Admit(bytes);
                frame = new(name, width, height, positionable);
                if (name is not null && byName.TryAdd(name, frame)) { ordered.Add(frame); }
                else
                {
                    frame.TemporaryBytes = bytes;
                    if (name is not null) { byName[name].Ambiguous = true; }
                }
            }
            else if (parent.Frame is { } owner && reader.NamespaceURI is Draw or OdfPackage.Table)
            {
                if (xml.Is(Draw, "text-box"))
                {
                    var next = reader.GetAttribute("chain-next-name", Draw);
                    if (next is not null)
                    {
                        if (!incoming.TryGetValue(next, out var count)) { Admit(192 + next.Length * 8L); }
                        incoming[next] = checked(count + 1);
                    }
                    if (!owner.Representation)
                    {
                        var bytes = (next?.Length ?? 0L) * 8;
                        Admit(bytes);
                        if (owner.TemporaryBytes > 0) { owner.TemporaryBytes += bytes; }
                        owner.Next = next;
                        owner.Qualified = owner.Positionable && owner.Name is { Length: > 0 }
                            && OdtTextBoxReader.HasFixedBounds(reader, owner.Width, owner.Height, context);
                        textBox = owner;
                    }
                    else { owner.Ambiguous = true; }
                }
                owner.Representation = true;
            }
            if (!reader.IsEmptyElement)
            {
                if (parents.Count == parents.Capacity)
                {
                    var capacity = checked(parents.Capacity * 2);
                    Admit((capacity - parents.Capacity) * 128L);
                    parents.Capacity = capacity;
                }
                parents.Add(new(reader.Depth, grammar, parent.InCell || grammar == Grammar.Cell, frame, textBox));
            }
            else { storage -= frame?.TemporaryBytes ?? 0; }
        }

        var bindings = new TextFrameBindings(context);
        var path = new List<string>();
        foreach (var head in ordered)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (head.Next is null || head.Name is not { } name || incoming.ContainsKey(name)) { continue; }
            path.Clear();
            var member = head;
            while (member.Qualified && !member.Ambiguous && member.Name is { } memberName)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (path.Count > ushort.MaxValue) { Limit(); }
                if (path.Count == path.Capacity) { Admit(Math.Max(4, path.Capacity) * 24L); }
                path.Add(memberName);
                if (member.Next is null)
                {
                    if (storyId == ushort.MaxValue) { Limit(); }
                    storyId++;
                    for (var index = 0; index < path.Count; index++)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        retained = checked(retained + 448 + path[index].Length * 8L);
                        context.Grow(memory, retained);
                        bindings.Add(path[index], new((ushort)storyId, (ushort)index));
                    }
                    break;
                }
                if (incoming[member.Next] != 1 || !byName.TryGetValue(member.Next, out var successor) || successor.HasContent) { break; }
                member = successor;
            }
        }
        if (bindings.Any) { stories.Add(part, bindings); }

        void Admit(long bytes)
        {
            storage = checked(storage + bytes);
            context.Grow(scratch, storage);
        }
    }

    private static bool FirstPage(string page)
    {
        var value = page.AsSpan().Trim();
        if (value.StartsWith("+", StringComparison.Ordinal)) { value = value[1..]; }
        return value.TrimStart('0').SequenceEqual("1");
    }

    private void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
        "Linked text box story identifiers and positions must fit the native unsigned short bounds.");

    public void Dispose() => memory.Dispose();

    private readonly record struct ScanScope(int Depth, Grammar Kind, bool InCell, Candidate? Frame, Candidate? TextBox);

    private sealed class Candidate(string? name, string? width, string? height, bool positionable)
    {
        public string? Name { get; } = name;
        public string? Width { get; } = width;
        public string? Height { get; } = height;
        public bool Positionable { get; } = positionable;
        public bool Representation { get; set; }
        public bool Qualified { get; set; }
        public bool Ambiguous { get; set; }
        public string? Next { get; set; }
        public int Paragraphs { get; set; }
        public bool HasContent { get; set; }
        public long TemporaryBytes { get; set; }
    }
}
