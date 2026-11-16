using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

// Owns one repeated source row/cell. Replay reparses markup through the ordinary document
// path, so list counters and nested table instances are freshly constructed for each copy.
internal sealed class OdtSourceSnapshot : IDisposable
{
    private readonly ConversionContext context;
    private readonly IMemoryBudget budget;
    private readonly IMemoryReservation memory;
    private readonly List<XmlSourcePosition> lists = [];
    private readonly List<XmlSourcePosition> notes = [];
    private readonly List<XmlSourcePosition> annotations = [];
    private readonly List<XmlSourcePosition> paragraphs = [];
    private readonly BufferStream bytes;
    public bool HasIdentities { get; private set; }
    public XmlSourcePositions Positions { get; }

    public OdtSourceSnapshot(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        this.budget = budget;
        memory = context.Reserve(budget, 192 * 1024);
        bytes = new(this);
        Positions = new(lists, notes, annotations, paragraphs);
    }

    public Stream Open() => bytes.Open();

    public Task CaptureAsync(XmlPart source) => CaptureAsync(source, null);

    // Deleted content needs one retained body, while its attribution is parsed once
    // from the live source rather than copied and reparsed with every body.
    public async Task CaptureAsync(XmlPart source, Func<XmlPart, Task>? attribution)
    {
        await using var writer = XmlWriter.Create(bytes, new XmlWriterSettings
        {
            Async = true, Encoding = new UTF8Encoding(false), CloseOutput = false,
            Indent = false, NewLineHandling = NewLineHandling.Entitize, OmitXmlDeclaration = true
        });
        try
        {
            var depth = source.Reader.Depth;
            while (true)
            {
                var reader = source.Reader;
                if (attribution is not null && source.Is(OdfPackage.Office, "change-info") && reader.Depth == depth + 1)
                { await attribution(source).ConfigureAwait(false); }
                else if (reader.NodeType == XmlNodeType.Element)
                {
                    if (reader.NamespaceURI == OdfPackage.Text && reader.LocalName is "bookmark" or "bookmark-start" or "section" or "table-of-content" or "index-title") { HasIdentities = true; }
                    if (source.Is(OdfPackage.Text, "sequence") && reader.GetAttribute("ref-name", OdfPackage.Text) is not null) { HasIdentities = true; }
                    if (source.Is(OdfPackage.Text, "list"))
                    { Add(lists, source.ListPosition); }
                    if (source.Is(OdfPackage.Text, "note"))
                    { Add(notes, source.NotePosition); }
                    if (reader.NamespaceURI == OdfPackage.Office && reader.LocalName is "annotation" or "annotation-end")
                    { Add(annotations, source.AnnotationPosition); }
                    if (reader.NamespaceURI == OdfPackage.Text && reader.LocalName is "p" or "h")
                    { Add(paragraphs, source.ParagraphPosition); }
                    await writer.WriteStartElementAsync(reader.Prefix, reader.LocalName, reader.NamespaceURI).ConfigureAwait(false);
                    if (reader.MoveToFirstAttribute())
                    {
                        do
                        {
                            if (reader.NamespaceURI == "http://www.w3.org/XML/1998/namespace" && reader.LocalName == "id") { HasIdentities = true; }
                            await writer.WriteAttributeStringAsync(reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value).ConfigureAwait(false);
                        } while (reader.MoveToNextAttribute());
                        reader.MoveToElement();
                    }
                    await WriteFormulaNamespaceAsync(reader, writer).ConfigureAwait(false);
                    if (reader.IsEmptyElement)
                    {
                        await writer.WriteEndElementAsync().ConfigureAwait(false);
                        if (reader.Depth == depth) { break; }
                    }
                }
                else if (reader.NodeType == XmlNodeType.EndElement)
                {
                    await writer.WriteFullEndElementAsync().ConfigureAwait(false);
                    if (reader.Depth == depth) { break; }
                }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await source.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        await writer.WriteStringAsync(new string(source.TextChunk(count))).ConfigureAwait(false);
                    }
                }
                if (!await source.ReadAsync().ConfigureAwait(false)) { context.Invalid("The repeated source element is incomplete."); }
            }
            await writer.FlushAsync().ConfigureAwait(false);
        }
        catch
        {
            // Discard buffered XmlWriter cleanup after failure; it must not admit
            // more storage or replace the original exception.
            bytes.Abort(); throw;
        }
    }

    private async Task WriteFormulaNamespaceAsync(XmlReader reader, XmlWriter writer)
    {
        // Formula prefixes occur in attribute values, so XmlWriter cannot infer
        // their bindings when the declaring ancestor lies outside this snapshot.
        var formula = reader.GetAttribute("formula", OdfPackage.Text);
        if (formula is null) { return; }
        var colon = formula.IndexOf(':'); if (colon <= 0) { return; }
        using var scratch = context.Reserve(budget, checked(65536 + formula.Length * 8L));
        var prefix = formula[..colon]; var ns = reader.LookupNamespace(prefix);
        if (ns is "http://openoffice.org/2004/writer" or "urn:oasis:names:tc:opendocument:xmlns:of:1.2"
            && reader.GetAttribute(prefix, "http://www.w3.org/2000/xmlns/") is null)
        { await writer.WriteAttributeStringAsync("xmlns", prefix, "http://www.w3.org/2000/xmlns/", ns).ConfigureAwait(false); }
    }

    private int PositionCapacity => checked(lists.Capacity + notes.Capacity + annotations.Capacity + paragraphs.Capacity);
    private void Admit(int capacity, int positionCapacity)
        => context.Grow(memory, checked(192 * 1024 + capacity * 4L + positionCapacity * 32L));
    private void Add(List<XmlSourcePosition> target, XmlSourcePosition position)
    {
        if (target.Count == target.Capacity)
        {
            var capacity = target.Capacity == 0 ? 4 : checked(target.Capacity * 2);
            Admit(bytes.Capacity, checked(PositionCapacity + capacity - target.Capacity));
            target.Capacity = capacity;
        }
        target.Add(position);
    }

    public void Dispose() => memory.Dispose();

    private sealed class BufferStream(OdtSourceSnapshot owner) : Stream
    {
        private byte[] buffer = [];
        private int length;
        private bool aborted;
        public int Capacity => buffer.Length;
        public void Abort() => aborted = true;
        public Stream Open() => new MemoryStream(buffer, 0, length, false, false);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> value, CancellationToken token)
        {
            if (aborted) { return ValueTask.CompletedTask; }
            owner.context.CancellationToken.ThrowIfCancellationRequested();
            if (value.Length > int.MaxValue - length)
            {
                owner.context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A repeated source row or cell exceeds managed buffer capacity.");
            }
            var needed = length + value.Length;
            if (needed > buffer.Length)
            {
                var capacity = (int)Math.Min(int.MaxValue, Math.Max(needed, Math.Max(4096L, buffer.Length * 2L)));
                owner.Admit(capacity, owner.PositionCapacity);
                var replacement = new byte[capacity];
                buffer.AsSpan(0, length).CopyTo(replacement);
                buffer = replacement;
            }
            value.Span.CopyTo(buffer.AsSpan(length));
            length = needed;
            return ValueTask.CompletedTask;
        }
        public override Task WriteAsync(byte[] value, int offset, int count, CancellationToken token) => WriteAsync(value.AsMemory(offset, count), token).AsTask();
        public override Task FlushAsync(CancellationToken token) { if (!aborted) { owner.context.CancellationToken.ThrowIfCancellationRequested(); } return Task.CompletedTask; }
        public override bool CanRead => false;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => length;
        public override long Position { get => length; set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override void Write(byte[] value, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] value, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
