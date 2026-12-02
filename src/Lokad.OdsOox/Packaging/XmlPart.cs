using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct XmlSourcePosition(int Line, int Column)
{
    public string? Part { get; init; }
}

internal sealed record XmlSourcePositions(IReadOnlyList<XmlSourcePosition> Lists, IReadOnlyList<XmlSourcePosition> Notes,
    IReadOnlyList<XmlSourcePosition> Annotations, IReadOnlyList<XmlSourcePosition> Paragraphs);

internal sealed class XmlPart : IAsyncDisposable
{
    private readonly IMemoryScope scope;
    private readonly XmlInputStream input;
    private readonly ConversionContext context;
    private readonly char[] chunk;
    private readonly IReadOnlyList<XmlSourcePosition>? listPositions;
    private int listIndex;
    private readonly IReadOnlyList<XmlSourcePosition>? notePositions;
    private int noteIndex;
    private readonly IReadOnlyList<XmlSourcePosition>? annotationPositions;
    private int annotationIndex;
    private readonly IReadOnlyList<XmlSourcePosition>? paragraphPositions;
    private int paragraphIndex;
    private readonly string sourcePart;
    private Predicate<XmlReader>? stopObservingElements;
    private Action<XmlReader>? observeNextText;
    public XmlReader Reader { get; }
    public XmlSourcePosition ListPosition { get; private set; }
    public XmlSourcePosition NotePosition { get; private set; }
    public XmlSourcePosition AnnotationPosition { get; private set; }
    public XmlSourcePosition ParagraphPosition { get; private set; }
    public XmlSourcePosition Position => Reader is IXmlLineInfo location ? new(location.LineNumber, location.LinePosition) { Part = sourcePart } : default;

    public XmlPart(Stream stream, IMemoryBudget budget, ConversionContext context)
        : this(stream, budget, context, null) { }

    public XmlPart(Stream stream, IMemoryBudget budget, ConversionContext context, XmlSourcePositions? positions)
    {
        this.context = context;
        sourcePart = context.Part;
        listPositions = positions?.Lists;
        notePositions = positions?.Notes;
        annotationPositions = positions?.Annotations;
        paragraphPositions = positions?.Paragraphs;
        scope = budget.CreateScope();
        try
        {
            var scratch = context.Reserve(scope, 128 * 1024);
            input = new XmlInputStream(stream, context, scratch);
            var names = new AccountedNameTable(context, context.Reserve(scope, 4096));
            chunk = new char[4096];
            Reader = XmlReader.Create(input, new XmlReaderSettings
            {
                Async = true, CloseInput = false, DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null, IgnoreWhitespace = false, NameTable = names
            });
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    // An existing planning pass can observe elements even inside skipped subtrees.
    public void ObserveElementsUntil(Predicate<XmlReader> stop) => stopObservingElements = stop;
    public void ObserveNextText(Action<XmlReader> observe) => observeNextText = observe;

    public async ValueTask<bool> ReadAsync()
    {
        // Drain text in chunks before advancing, rather than asking XmlReader to accumulate
        // a skipped text token. Large attributes/comments instead grow admitted lookahead.
        if (Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
        {
            while (await ReadTextChunkAsync().ConfigureAwait(false) != 0) { }
        }
        input.BeginOperation();
        context.CancellationToken.ThrowIfCancellationRequested();
        try
        {
            var result = await Reader.ReadAsync().ConfigureAwait(false);
            if (stopObservingElements is { } stop && result && Reader.NodeType == XmlNodeType.Element && stop(Reader))
            { stopObservingElements = null; }
            if (observeNextText is { } observe && result && Reader.NodeType == XmlNodeType.Text)
            {
                observeNextText = null;
                observe(Reader);
            }
            if (result && Is(OdfPackage.Text, "list"))
            {
                if (listPositions is not null) { ListPosition = listPositions[listIndex++]; }
                else { ListPosition = Position; }
            }
            if (result && Is(OdfPackage.Text, "note")) { NotePosition = notePositions is null ? Position : notePositions[noteIndex++]; }
            if (result && Reader.NodeType == XmlNodeType.Element && Reader.NamespaceURI == OdfPackage.Office && Reader.LocalName is "annotation" or "annotation-end")
            { AnnotationPosition = annotationPositions is null ? Position : annotationPositions[annotationIndex++]; }
            if (result && Reader.NodeType == XmlNodeType.Element && Reader.NamespaceURI == OdfPackage.Text && Reader.LocalName is "p" or "h")
            { ParagraphPosition = paragraphPositions is null ? Position : paragraphPositions[paragraphIndex++]; }
            return result;
        }
        catch (XmlException) { context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidXml, "The XML part is malformed or contains a prohibited DTD."); throw; }
    }

    public async ValueTask<int> ReadTextChunkAsync()
    {
        input.BeginOperation();
        context.CancellationToken.ThrowIfCancellationRequested();
        try { return await Reader.ReadValueChunkAsync(chunk, 0, chunk.Length).ConfigureAwait(false); }
        catch (XmlException) { context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidXml, "The XML text is malformed."); throw; }
    }

    public ReadOnlySpan<char> TextChunk(int count) => chunk.AsSpan(0, count);

    public async ValueTask SkipElementAsync()
    {
        if (Reader.IsEmptyElement) { return; }
        var depth = Reader.Depth;
        while (await ReadAsync().ConfigureAwait(false))
        {
            if (Reader.NodeType == XmlNodeType.EndElement && Reader.Depth == depth) { return; }
        }
    }

    public bool CheckAttributes(params ReadOnlySpan<(string Namespace, string Name)> allowed)
        => CheckAttributes(allowed, false, out _);

    public string? FirstUnsupportedAttribute(params ReadOnlySpan<(string Namespace, string Name)> allowed)
    {
        CheckAttributes(allowed, true, out var diagnostic);
        return diagnostic;
    }

    private bool CheckAttributes(ReadOnlySpan<(string Namespace, string Name)> allowed, bool defer, out string? diagnostic)
    {
        diagnostic = null;
        if (!Reader.MoveToFirstAttribute()) { return true; }
        var mapped = true;
        do
        {
            if (Reader.NamespaceURI == "http://www.w3.org/2000/xmlns/") { continue; }
            var accepted = false;
            foreach (var (ns, name) in allowed)
            {
                if (Reader.NamespaceURI == ns && Reader.LocalName == name) { accepted = true; break; }
            }
            if (!accepted)
            {
                if (defer)
                {
                    diagnostic = DescribeUnsupported("Unsupported XML attribute.");
                    Reader.MoveToElement();
                    return false;
                }
                mapped = false;
                Unsupported("Unsupported XML attribute.");
            }
        } while (Reader.MoveToNextAttribute());
        Reader.MoveToElement();
        return mapped;
    }

    public void Unsupported(string message) => context.Unsupported(DescribeUnsupported(message));

    public string DescribeUnsupported(string message)
    {
        var name = Reader.LocalName;
        var ns = Reader.NamespaceURI;
        var source = ExpandedName(ns, name);
        var attribute = Reader.NodeType == XmlNodeType.Attribute;
        if (attribute) { Reader.MoveToElement(); }
        var identity = Reader.NamespaceURI == OdfSettings.Config ? Reader.GetAttribute("name", OdfSettings.Config) : null;
        if (attribute)
        {
            // Capture the owner while preserving the caller's attribute iteration.
            source = "attribute " + source + " on element " + ExpandedName(Reader.NamespaceURI, Reader.LocalName);
            Reader.MoveToAttribute(name, ns);
        }
        else { source = "element " + source; }
        if (identity is not null) { source += " with config:name \"" + Bound(identity, 128) + "\""; }
        return message + " Source " + source + ".";

        static string ExpandedName(string ns, string name) => "{" + Bound(ns, 128) + "}" + Bound(name, 64);
        static string Bound(string value, int maximum)
        {
            var length = Math.Min(value.Length, maximum);
            if (length < value.Length && char.IsHighSurrogate(value[length - 1]) && char.IsLowSurrogate(value[length])) { length--; }
            var text = value[..length].Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);
            return length < value.Length ? text + "…" : text;
        }
    }

    public bool Is(string ns, string name) => Reader.NodeType == XmlNodeType.Element && Reader.NamespaceURI == ns && Reader.LocalName == name;

    public async Task ConsumeEmptyAsync()
    {
        if (Reader.IsEmptyElement) { return; }
        var depth = Reader.Depth;
        while (await ReadAsync().ConfigureAwait(false))
        {
            if (Reader.NodeType == XmlNodeType.EndElement && Reader.Depth == depth) { return; }
            if (Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA)
            { context.Invalid("An empty document token contains content."); }
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { Reader.Dispose(); await input.DisposeAsync().ConfigureAwait(false); }
        finally { scope.Dispose(); }
    }

    private sealed class AccountedNameTable(ConversionContext context, IMemoryReservation reservation) : XmlNameTable
    {
        private readonly NameTable table = new();
        private long bytes;
        public override string? Get(string value) => table.Get(value);
        public override string? Get(char[] array, int offset, int length) => table.Get(array, offset, length);
        public override string Add(string value)
        {
            var found = table.Get(value);
            if (found is not null) { return found; }
            Admit(value.Length);
            return table.Add(value);
        }
        public override string Add(char[] array, int offset, int length)
        {
            var found = table.Get(array, offset, length);
            if (found is not null) { return found; }
            Admit(length);
            return table.Add(array, offset, length);
        }
        private void Admit(int characters)
        {
            bytes = checked(bytes + 256 + characters * 4L);
            context.Grow(reservation, bytes);
        }
    }

    private sealed class XmlInputStream(Stream inner, ConversionContext context, IMemoryReservation reservation) : Stream
    {
        private long operationBytes;
        public void BeginOperation() => operationBytes = 0;
        private int Admit(int requested)
        {
            var count = Math.Min(requested, 4096);
            // Headroom covers the reader's byte/character buffers, growth overlap and attribute
            // strings before supplying more input. Keep the high-water charge until disposal:
            // XmlReader retains grown buffer capacity even after advancing to a smaller node.
            // Only completed bytes advance lookahead; short reads do not consume whole windows.
            context.Grow(reservation, checked(128 * 1024 + 8 * (operationBytes + count)));
            return count;
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, Admit(count));
            operationBytes = checked(operationBytes + read); return read;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
        {
            var read = await inner.ReadAsync(buffer[..Admit(buffer.Length)], context.CancellationToken).ConfigureAwait(false);
            operationBytes = checked(operationBytes + read); return read;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
