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
    private readonly BufferStream bytes;
    public bool HasIdentities { get; private set; }
    public IReadOnlyList<XmlSourcePosition> ListPositions => lists;
    public IReadOnlyList<XmlSourcePosition> NotePositions => notes;
    public IReadOnlyList<XmlSourcePosition> AnnotationPositions => annotations;

    public OdtSourceSnapshot(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        this.budget = budget;
        memory = context.Reserve(budget, 192 * 1024);
        bytes = new(this);
    }

    public Stream Open() => bytes.Open();

    public async Task CaptureAsync(XmlPart source)
    {
        await using var writer = XmlWriter.Create(bytes, new XmlWriterSettings
        {
            Async = true, Encoding = new UTF8Encoding(false), CloseOutput = false,
            Indent = false, NewLineHandling = NewLineHandling.Entitize, OmitXmlDeclaration = true
        });
        var depth = source.Reader.Depth;
        while (true)
        {
            var reader = source.Reader;
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.NamespaceURI == OdfPackage.Text && reader.LocalName is "bookmark" or "bookmark-start" or "section" or "table-of-content" or "index-title") { HasIdentities = true; }
                if (source.Is(OdfPackage.Text, "sequence") && reader.GetAttribute("ref-name", OdfPackage.Text) is not null) { HasIdentities = true; }
                if (source.Is(OdfPackage.Text, "list"))
                {
                    if (lists.Count == lists.Capacity)
                    {
                        var capacity = lists.Capacity == 0 ? 4 : checked(lists.Capacity * 2);
                        Admit(bytes.Capacity, capacity);
                        lists.Capacity = capacity;
                    }
                    lists.Add(source.ListPosition);
                }
                if (source.Is(OdfPackage.Text, "note"))
                {
                    if (notes.Count == notes.Capacity)
                    {
                        var capacity = notes.Capacity == 0 ? 4 : checked(notes.Capacity * 2);
                        context.Grow(memory, checked(192 * 1024 + bytes.Capacity * 4L + lists.Capacity * 32L + capacity * 32L + annotations.Capacity * 32L));
                        notes.Capacity = capacity;
                    }
                    notes.Add(source.NotePosition);
                }
                if (reader.NamespaceURI == OdfPackage.Office && reader.LocalName is "annotation" or "annotation-end")
                {
                    if (annotations.Count == annotations.Capacity)
                    {
                        var capacity = annotations.Capacity == 0 ? 4 : checked(annotations.Capacity * 2);
                        context.Grow(memory, checked(192 * 1024 + bytes.Capacity * 4L + lists.Capacity * 32L + notes.Capacity * 32L + capacity * 32L));
                        annotations.Capacity = capacity;
                    }
                    annotations.Add(source.AnnotationPosition);
                }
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

    private void Admit(int capacity, int listCapacity)
        => context.Grow(memory, checked(192 * 1024 + capacity * 4L + listCapacity * 32L + notes.Capacity * 32L + annotations.Capacity * 32L));

    public void Dispose() => memory.Dispose();

    private sealed class BufferStream(OdtSourceSnapshot owner) : Stream
    {
        private byte[] buffer = [];
        private int length;
        public int Capacity => buffer.Length;
        public Stream Open() => new MemoryStream(buffer, 0, length, false, false);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> value, CancellationToken token)
        {
            owner.context.CancellationToken.ThrowIfCancellationRequested();
            if (value.Length > int.MaxValue - length)
            {
                owner.context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A repeated source row or cell exceeds managed buffer capacity.");
            }
            var needed = length + value.Length;
            if (needed > buffer.Length)
            {
                var capacity = (int)Math.Min(int.MaxValue, Math.Max(needed, Math.Max(4096L, buffer.Length * 2L)));
                owner.Admit(capacity, owner.lists.Capacity);
                var replacement = new byte[capacity];
                buffer.AsSpan(0, length).CopyTo(replacement);
                buffer = replacement;
            }
            value.Span.CopyTo(buffer.AsSpan(length));
            length = needed;
            return ValueTask.CompletedTask;
        }
        public override Task WriteAsync(byte[] value, int offset, int count, CancellationToken token) => WriteAsync(value.AsMemory(offset, count), token).AsTask();
        public override Task FlushAsync(CancellationToken token) { owner.context.CancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }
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
