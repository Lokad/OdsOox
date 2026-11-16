using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record CommentMetadata(string Author, string? Initials, string? Date);
internal sealed record DocumentComment(int Id, XmlSourcePosition Position, CommentMetadata Metadata, bool Range, bool SuppressIdentities);

// Indexes source ranges and native occurrences. Bodies are replayed through the ordinary
// document writer; repeated occurrences share metadata, never retained body markup.
internal sealed class DocumentComments(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    public const string Dc = "http://purl.org/dc/elements/1.1/";
    public const string Meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<XmlSourcePosition, Source> sources = [];
    private readonly Dictionary<XmlSourcePosition, Source> ends = [];
    private readonly Dictionary<string, Source> names = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, List<DocumentComment>> occurrences = [];
    private readonly Dictionary<Source, DocumentComment> open = [];
    private long bytes;
    private int count;
    public bool Any => count != 0;
    public IReadOnlyList<DocumentComment> At(XmlSourcePosition position) => occurrences.TryGetValue(position, out var value) ? value : [];

    public void Observe(XmlPart xml, int story, bool eligible)
    {
        if (xml.Is(OdfPackage.Office, "annotation"))
        {
            var name = xml.Reader.GetAttribute("name", OdfPackage.Office);
            Admit(4096 + (name?.Length ?? 0) * 8L);
            var source = new Source(xml.AnnotationPosition, story, eligible);
            sources.Add(source.Position, source);
            if (name is not null)
            {
                if (names.TryGetValue(name, out var prior))
                {
                    if (prior.Range) { context.Invalid("A paired annotation name is duplicated."); }
                    prior.DuplicateName = true;
                }
                else { names.Add(name, source); }
            }
        }
        else if (xml.Is(OdfPackage.Office, "annotation-end"))
        {
            var name = xml.Reader.GetAttribute("name", OdfPackage.Office);
            if (name is null) { context.Invalid("An annotation end requires a name."); }
            // ODF 14.2 explicitly ignores an end without a preceding matching annotation.
            if (!names.TryGetValue(name, out var source)) { return; }
            if (source.Range || source.DuplicateName) { context.Invalid("An annotation range name is not unique to one start/end pair."); }
            if (source.Story != story) { context.Invalid("An annotation range crosses independent text stories."); }
            source.Range = true;
            source.Eligible &= eligible;
            Admit(2048);
            ends.Add(xml.AnnotationPosition, source);
        }
    }

    public async Task<DocumentComment?> ReadAsync(XmlPart xml, bool suppress)
    {
        if (!sources.TryGetValue(xml.AnnotationPosition, out var source)) { context.Invalid("A source annotation identity was not indexed."); }
        if (!source.Eligible)
        {
            context.Unsupported("Annotations outside the main text story have no qualified native comment anchor; the annotation is omitted.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return null;
        }
        var metadata = source.Metadata;
        if (metadata is null) { metadata = await ReadMetadataAsync(xml).ConfigureAwait(false); source.Metadata = metadata; }
        else { await xml.SkipElementAsync().ConfigureAwait(false); }
        var range = source.Range;
        if (range && open.ContainsKey(source))
        {
            context.Unsupported("A repeated annotation range crosses its repeated source boundary; additional copies retain point comments.");
            range = false;
        }
        if (count == int.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Native comment identities are exhausted."); }
        Admit(8192);
        var comment = new DocumentComment(count++, source.Position, metadata, range, suppress);
        if (!occurrences.TryGetValue(source.Position, out var found)) { found = []; occurrences.Add(source.Position, found); }
        found.Add(comment);
        if (range) { open.Add(source, comment); }
        return comment;
    }

    public DocumentComment? End(XmlPart xml)
    {
        if (!ends.TryGetValue(xml.AnnotationPosition, out var source) || !source.Eligible) { return null; }
        if (open.Remove(source, out var comment)) { return comment; }
        context.Unsupported("A repeated annotation end has no expanded start; the first completed range is retained.");
        return null;
    }

    public void FinishBody()
    { if (open.Count != 0) { context.Invalid("A converted annotation range has no matching end in its text story."); } }

    public static bool IsMetadata(XmlPart xml)
        => xml.Reader.NamespaceURI == Dc && xml.Reader.LocalName is "creator" or "date"
            || xml.Reader.NamespaceURI == Meta && xml.Reader.LocalName is "creator-initials" or "date-string";

    private async Task<CommentMetadata> ReadMetadataAsync(XmlPart xml)
    {
        xml.CheckAttributes((OdfPackage.Office, "name"), (OdfPackage.Office, "display"));
        if (xml.Reader.GetAttribute("display", OdfPackage.Office) is { } display)
        {
            if (!OdfLexical.TryBoolean(display.AsSpan().Trim(" \t\r\n"), out var visible)) { context.Invalid("The annotation visibility flag is not an ODF boolean."); }
            if (visible) { context.Unsupported("An annotation's initially open box has no per-comment native view flag; the comment content is retained."); }
        }
        string? author = null, initials = null, date = null;
        var dateCaption = false;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (IsMetadata(xml))
                {
                    var name = xml.Reader.LocalName;
                    var limit = name == "creator" ? 255 : name == "creator-initials" ? 9 : 0;
                    var value = await TextAsync(xml, name == "date", name != "date-string", limit).ConfigureAwait(false);
                    if (name == "creator") { if (author is not null) { Duplicate(); } author = value; }
                    else if (name == "creator-initials") { if (initials is not null) { Duplicate(); } initials = value; }
                    else if (name == "date")
                    {
                        if (date is not null) { Duplicate(); }
                        date = value;
                        if (date.IndexOf('T') < 0 || !TemporalFieldValues.Valid(date, false)) { context.Invalid("An annotation date is not an XML date-time."); }
                        if (date.IndexOf('T') != 10)
                        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An annotation date exceeds the native four-digit calendar domain."); }
                        if (date.AsSpan(11, 2).SequenceEqual("24"))
                        {
                            // XML Schema permits end-of-day midnight. Emit its equivalent
                            // next-day spelling for readers that reject hour 24.
                            var day = DateOnly.ParseExact(date.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                            if (day == DateOnly.MaxValue)
                            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The annotation's end-of-day midnight exceeds the native calendar domain."); }
                            date = day.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00" + date[13..];
                        }
                    }
                    else
                    {
                        if (dateCaption) { Duplicate(); }
                        dateCaption = true;
                        context.Unsupported("An annotation's authored date display string has no native comment field and is omitted; its typed date is retained.");
                    }
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element) { await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Annotation text requires a paragraph or list."); }
            }
        }
        return new(author ?? "", initials, date);
        void Duplicate() => context.Invalid("Annotation metadata is duplicated.");
    }

    private async Task<string> TextAsync(XmlPart xml, bool trim, bool retain, int limit)
    {
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return ""; }
        var depth = xml.Reader.Depth;
        using var temporary = context.Reserve(budget, 4096);
        var text = new StringBuilder();
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("Annotation metadata must contain character data only."); }
            if (xml.Reader.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)) { continue; }
            int size;
            while ((size = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
            {
                if (!retain) { continue; }
                if (limit != 0 && text.Length + (long)size > limit)
                { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Annotation attribution exceeds the native Word author/initials domain; it is not truncated."); }
                context.Grow(temporary, checked(4096 + (text.Length + (long)size) * 8));
                text.Append(xml.TextChunk(size));
            }
        }
        if (!retain) { return ""; }
        var start = 0; var end = text.Length;
        if (trim)
        {
            while (start < end && text[start] is ' ' or '\t' or '\r' or '\n') { start++; }
            while (end > start && text[end - 1] is ' ' or '\t' or '\r' or '\n') { end--; }
        }
        Admit(4096 + (end - start) * 8L);
        return text.ToString(start, end - start);
    }

    private void Admit(long amount) { var next = checked(bytes + amount); context.Grow(memory, next); bytes = next; }
    public void Dispose() => memory.Dispose();

    private sealed class Source(XmlSourcePosition position, int story, bool eligible)
    {
        public XmlSourcePosition Position { get; } = position;
        public int Story { get; } = story;
        public bool Eligible { get; set; } = eligible;
        public bool DuplicateName { get; set; }
        public bool Range { get; set; }
        public CommentMetadata? Metadata { get; set; }
    }
}
