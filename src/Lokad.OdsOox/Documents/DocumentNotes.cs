using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record NoteSettings(string Format, int Start, string Restart, string? ReferenceStyle, string? CitationStyle, string? CreationParagraphStyle);
internal sealed record DocumentNote(int Id, bool Endnote, XmlSourcePosition Position, string? Mark, bool SuppressIdentities, bool Historical);

// Retains identities and numbering settings, never complete note bodies. Bodies are
// replayed from the borrowed package after the main document has been written.
[Flags]
internal enum HistoricalNoteKinds { None = 0, Automatic = 1, Custom = 2, List = 4 }

internal sealed class DocumentNotes(IMemoryBudget budget, ConversionContext context, string? generator) : IDisposable
{
    private static readonly NoteSettings DefaultFootnote = new("decimal", 1, "continuous", null, null, null);
    private static readonly NoteSettings DefaultEndnote = new("lowerRoman", 1, "continuous", null, null, null);
    public const string WriterHistoricalPlaceholder = "ftn0";
    private readonly bool writerOffsets = generator?.StartsWith("LibreOffice/", StringComparison.Ordinal) == true;
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<XmlSourcePosition, List<DocumentNote>> notes = [];
    private readonly Dictionary<string, XmlSourcePosition> identities = new(StringComparer.Ordinal);
    private readonly NoteSettings?[] settings = new NoteSettings?[2];
    private long bytes;
    private int count;
    private bool footnoteBodies;
    private bool authoredFutureEndnoteNumbering;
    public TextStyleDefinition? FootnoteCreation { get; private set; }
    public TextStyleDefinition? EndnoteCreation { get; private set; }
    public bool Footnotes => footnoteBodies || Separator is not null;
    public DocumentFootnoteSeparator? Separator { get; set; }
    public bool HasBodies(bool endnote) => endnote ? Endnotes : footnoteBodies;
    public bool Endnotes { get; private set; }
    public bool Any => Footnotes || Endnotes;
    public bool HasSectionProperties => Any || KeepsFutureEndnoteNumbering;
    private bool KeepsFutureEndnoteNumbering => authoredFutureEndnoteNumbering && !Endnotes;
    public NoteSettings Settings(bool endnote) => settings[endnote ? 1 : 0] ?? (endnote ? DefaultEndnote : DefaultFootnote);
    public IReadOnlyList<DocumentNote> At(XmlSourcePosition position) => notes.TryGetValue(position, out var found) ? found : [];
    public int Count => count;
    public IEnumerable<DocumentNote> ReferenceOrder(bool endnote)
        => notes.Values.SelectMany(static group => group).Where(note => note.Endnote == endnote).OrderBy(static note => note.Id);
    public void Observe(XmlPart xml)
    { if (Class(xml.Reader.GetAttribute("note-class", OdfPackage.Text))) { Endnotes = true; } else { footnoteBodies = true; } }

    public async Task WritePropertiesAsync(XmlWriter writer)
    {
        foreach (var endnote in new[] { false, true })
        {
            if (endnote ? !Endnotes && !KeepsFutureEndnoteNumbering : !Footnotes) { continue; }
            var config = Settings(endnote);
            await DocxWriter.Start(writer, endnote ? "endnotePr" : "footnotePr").ConfigureAwait(false);
            await DocxWriter.Value(writer, "pos", endnote ? "docEnd" : "pageBottom").ConfigureAwait(false);
            await DocxWriter.Value(writer, "numFmt", config.Format).ConfigureAwait(false);
            await DocxWriter.Value(writer, "numStart", config.Start.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await DocxWriter.Value(writer, "numRestart", config.Restart).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }
    public void Prepare(TextStyles styles)
    {
        FootnoteCreation = PrepareCreation(settings[0]);
        EndnoteCreation = PrepareCreation(settings[1]);
        if (KeepsFutureEndnoteNumbering)
        {
            context.Part = "styles.xml";
            context.Unsupported("Writer can discard the authored endnote numbering when saving a DOCX before inserting its first endnote. Lossy conversion keeps the policy for insertion before that save.");
        }

        TextStyleDefinition? PrepareCreation(NoteSettings? config)
        {
            if (config is null) { return null; }
            context.Part = "styles.xml";
            styles.FindNamed(false, config.ReferenceStyle);
            styles.FindNamed(false, config.CitationStyle);
            var creation = styles.FindNamed(true, config.CreationParagraphStyle);
            return creation is not null && styles.ParagraphFormat(creation) is
                { ControlsLayout: false, ListStyle: null, DefaultOutline: null }
                ? creation : null;
        }
    }

    public async Task ReadConfigurationAsync(XmlPart xml)
    {
        var r = xml.Reader;
        var endnote = Class(r.GetAttribute("note-class", OdfPackage.Text));
        var slot = endnote ? 1 : 0;
        if (settings[slot] is not null) { context.Invalid("A document note-class configuration is duplicated."); }
        var format = r.GetAttribute("num-format", OdtStyleReader.Style);
        var native = format switch { null => endnote ? "lowerRoman" : "decimal", "1" => "decimal", "i" => "lowerRoman", "I" => "upperRoman", "a" => "lowerLetter", "A" => "upperLetter", _ => null };
        if (native is null) { context.Unsupported("This note number format has no mapping; decimal numbering is used."); native = "decimal"; }
        var start = 1;
        var value = r.GetAttribute("start-value", OdfPackage.Text);
        if (value is not null && (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out start) || start < 0))
        { context.Invalid("The note numbering start must be a nonnegative native integer."); }
        var restart = r.GetAttribute("start-numbering-at", OdfPackage.Text);
        if (restart is not (null or "document" or "page" or "chapter")) { context.Invalid("The note numbering restart is invalid."); }
        // Writer stores a zero-based offset and ignores it for footnotes numbered per page.
        if (writerOffsets && value is not null)
        {
            if (!endnote && restart == "page") { start = 1; }
            else
            {
                if (start == int.MaxValue)
                { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The Writer note offset exceeds the native numbering start range."); }
                start++;
            }
        }
        if (endnote && (format is null or "1" or "i" or "I") && (restart is null or "document"))
        { authoredFutureEndnoteNumbering = start > 0 && (start != 1 || native != "lowerRoman"); }
        if (restart == "chapter" || endnote && restart == "page") { context.Unsupported("This note numbering restart has no qualified mapping; numbering remains continuous."); restart = "document"; }
        var position = r.GetAttribute("footnotes-position", OdfPackage.Text);
        if (position is not (null or "page" or "text" or "section" or "document")) { context.Invalid("The footnote position is invalid."); }
        if (!endnote && position is not (null or "page")) { context.Unsupported("Footnotes collected away from the page have no qualified mapping; page footnotes are retained."); }
        if (r.GetAttribute("master-page-name", OdfPackage.Text) is { Length: > 0 }) { context.Unsupported("Note master-page selection has no qualified mapping and is omitted."); }
        foreach (var name in new[] { "num-prefix", "num-suffix" })
        { if (r.GetAttribute(name, OdtStyleReader.Style) is { Length: > 0 }) { context.Unsupported("Note number prefixes/suffixes have no qualified mapping and are omitted."); } }
        if (r.GetAttribute("num-letter-sync", OdtStyleReader.Style) is { } sync)
        {
            if (sync is not ("false" or "0" or "true" or "1")) { context.Invalid("The note letter synchronization flag is invalid."); }
            if (sync is "true" or "1") { context.Unsupported("Synchronized note letter numbering has no qualified mapping and is omitted."); }
        }
        // "body" means the document text flow, not the note body (ODF 19.773/19.774).
        var reference = r.GetAttribute("citation-body-style-name", OdfPackage.Text);
        var citation = r.GetAttribute("citation-style-name", OdfPackage.Text);
        var paragraph = r.GetAttribute("default-style-name", OdfPackage.Text);
        Admit(8192 + (reference?.Length ?? 0) * 8L + (citation?.Length ?? 0) * 8L + (paragraph?.Length ?? 0) * 8L);
        settings[slot] = new(native, start, restart == "page" ? "eachPage" : "continuous", reference, citation, paragraph);
        xml.CheckAttributes((OdfPackage.Text, "note-class"), (OdfPackage.Text, "start-value"), (OdfPackage.Text, "start-numbering-at"), (OdfPackage.Text, "footnotes-position"),
            (OdfPackage.Text, "master-page-name"), (OdfPackage.Text, "citation-style-name"), (OdfPackage.Text, "citation-body-style-name"), (OdfPackage.Text, "default-style-name"),
            (OdtStyleReader.Style, "num-format"), (OdtStyleReader.Style, "num-prefix"), (OdtStyleReader.Style, "num-suffix"), (OdtStyleReader.Style, "num-letter-sync"));
        if (r.IsEmptyElement) { return; }
        var depth = r.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { return; }
            if (r.NodeType == XmlNodeType.Element) { context.Unsupported("Note continuation notices have no qualified mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in note configuration."); }
        }
    }

    public static bool IsSimpleHistoricalNoteReference(XmlPart xml)
        => xml.Is(OdfPackage.Text, "note-ref")
            && xml.Reader.GetAttribute("reference-format", OdfPackage.Text) == "text"
            && xml.Reader.GetAttribute("note-class", OdfPackage.Text) is "footnote" or "endnote"
            && xml.FirstUnsupportedAttribute((OdfPackage.Text, "ref-name"), (OdfPackage.Text, "reference-format"),
                (OdfPackage.Text, "note-class")) is null;

    public static async Task<HistoricalNoteKinds> ReadSimpleHistoryKindAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        if (reader.IsEmptyElement || reader.GetAttribute("note-class", OdfPackage.Text) is not ("footnote" or "endnote")
            || xml.FirstUnsupportedAttribute((OdfPackage.Text, "note-class"), (OdfPackage.Text, "id")) is not null)
        { return HistoricalNoteKinds.None; }
        var depth = reader.Depth;
        var kind = HistoricalNoteKinds.None;
        var body = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { return body ? kind : HistoricalNoteKinds.None; }
            if (reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace) { continue; }
            if (kind == HistoricalNoteKinds.None && xml.Is(OdfPackage.Text, "note-citation")
                && xml.FirstUnsupportedAttribute((OdfPackage.Text, "label")) is null
               )
            {
                var label = reader.GetAttribute("label", OdfPackage.Text);
                // Word reads at most ten UTF-16 units as one custom mark.
                if (label is not null && (label.Length is 0 or > 10 || label.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
                    || !await ReadTextAsync(false).ConfigureAwait(false))
                { return HistoricalNoteKinds.None; }
                kind = label is null ? HistoricalNoteKinds.Automatic : HistoricalNoteKinds.Custom;
            }
            else if (kind != HistoricalNoteKinds.None && !body && xml.Is(OdfPackage.Text, "note-body") && !reader.IsEmptyElement
                && xml.FirstUnsupportedAttribute() is null)
            {
                if (!await ReadBodyAsync().ConfigureAwait(false)) { return HistoricalNoteKinds.None; }
                body = true;
            }
            else { return HistoricalNoteKinds.None; }
        }
        return HistoricalNoteKinds.None;

        async Task<bool> ReadBodyAsync()
        {
            var bodyDepth = reader.Depth;
            var hasContent = false;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == bodyDepth) { return hasContent; }
                if (reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace) { continue; }
                if (xml.Is(OdfPackage.Text, "list"))
                {
                    if (!await ReadListAsync(0).ConfigureAwait(false)) { return false; }
                    kind |= HistoricalNoteKinds.List;
                }
                else if (xml.Is(OdfPackage.Table, "table"))
                {
                    if (!await ReadTableAsync().ConfigureAwait(false)) { return false; }
                }
                else if (!await ReadParagraphAsync().ConfigureAwait(false)) { return false; }
                hasContent = true;
            }
            return false;
        }

        async Task<bool> ReadTableAsync()
        {
            const string Table = OdfPackage.Table;
            if (reader.IsEmptyElement || xml.FirstUnsupportedAttribute((Table, "name"), (Table, "style-name")) is not null)
            { return false; }
            var tableDepth = reader.Depth;
            var hasColumn = false;
            var hasRow = false;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == tableDepth) { return hasRow; }
                if (reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace or XmlNodeType.EndElement) { continue; }
                if (reader.Depth != tableDepth + 1) { return false; }
                if (!hasRow && xml.Is(Table, "table-column")
                    && xml.FirstUnsupportedAttribute((Table, "style-name"), (Table, "default-cell-style-name"),
                        (Table, "number-columns-repeated")) is null)
                { hasColumn = true; }
                else if (hasColumn && xml.Is(Table, "table-row") && !reader.IsEmptyElement
                    && xml.FirstUnsupportedAttribute((Table, "style-name"), (Table, "default-cell-style-name"),
                        (Table, "number-rows-repeated")) is null && await ReadRowAsync().ConfigureAwait(false))
                { hasRow = true; }
                else { return false; }
            }
            return false;

            async Task<bool> ReadRowAsync()
            {
                var rowDepth = reader.Depth;
                var hasCell = false;
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == rowDepth) { return hasCell; }
                    if (reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace) { continue; }
                    if (!xml.Is(Table, "table-cell")
                        || xml.FirstUnsupportedAttribute((Table, "style-name"), (Table, "number-columns-repeated"),
                            (OdfPackage.Office, "value-type")) is not null)
                    { return false; }
                    hasCell = true;
                    if (reader.IsEmptyElement) { continue; }
                    var cellDepth = reader.Depth;
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == cellDepth) { break; }
                        if (reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace) { continue; }
                        if (!await ReadParagraphAsync().ConfigureAwait(false)) { return false; }
                    }
                }
                return false;
            }
        }

        async Task<bool> ReadListAsync(int level)
        {
            if (reader.IsEmptyElement || level >= OdtListReader.MaximumLevels) { return false; }
            if (level == 0)
            {
                if (reader.GetAttribute("style-name", OdfPackage.Text) is not { Length: > 0 }
                    || xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is not null) { return false; }
            }
            else if (xml.FirstUnsupportedAttribute() is not null) { return false; }
            var listDepth = reader.Depth;
            var hasItem = false;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == listDepth) { return hasItem; }
                if (reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace) { continue; }
                if (!xml.Is(OdfPackage.Text, "list-item") || reader.IsEmptyElement
                    || xml.FirstUnsupportedAttribute((OdfPackage.Text, "start-value")) is not null
                    || !await ReadItemAsync(level).ConfigureAwait(false)) { return false; }
                hasItem = true;
            }
            return false;
        }

        async Task<bool> ReadItemAsync(int level)
        {
            var itemDepth = reader.Depth;
            var hasParagraph = false;
            var hasSublist = false;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == itemDepth) { return hasParagraph; }
                if (reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace) { continue; }
                if (xml.Is(OdfPackage.Text, "p"))
                {
                    if (!await ReadParagraphAsync().ConfigureAwait(false)) { return false; }
                    hasParagraph = true;
                }
                else if (hasParagraph && !hasSublist && xml.Is(OdfPackage.Text, "list"))
                {
                    if (!await ReadListAsync(level + 1).ConfigureAwait(false)) { return false; }
                    hasSublist = true;
                }
                else { return false; }
            }
            return false;
        }

        async Task<bool> ReadParagraphAsync()
            => xml.Is(OdfPackage.Text, "p") && xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null
                && await ReadTextAsync(true).ConfigureAwait(false);

        async Task<bool> ReadTextAsync(bool allowInline)
        {
            if (reader.IsEmptyElement) { return true; }
            var textDepth = reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == textDepth) { return true; }
                if (reader.NodeType != XmlNodeType.Element) { continue; }
                if (!allowInline) { return false; }
                if (reader.Depth == textDepth + 1 && xml.Is(OdtFrameReader.Draw, "frame"))
                {
                    if (!await OdtFrameReader.ReadHistoricalPictureAsync(xml).ConfigureAwait(false)) { return false; }
                    continue;
                }
                if (reader.NamespaceURI != OdfPackage.Text) { return false; }
                switch (reader.LocalName)
                {
                    case "span" when reader.Depth <= textDepth + 2
                        && reader.GetAttribute("style-name", OdfPackage.Text) is not null
                        && xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null:
                        break;
                    case "a" when reader.Depth == textDepth + 1 && DocumentLinks.IsSimpleHistoryLink(xml):
                        break;
                    case "user-field-get" when reader.Depth == textDepth + 1
                        && reader.GetAttribute("display", OdfPackage.Text) is null or "value" or "formula"
                        && xml.FirstUnsupportedAttribute((OdfPackage.Text, "name"), (OdfPackage.Text, "display")) is null:
                    case "bookmark-ref" when reader.Depth == textDepth + 1
                        && reader.GetAttribute("reference-format", OdfPackage.Text) == "text"
                        && xml.FirstUnsupportedAttribute((OdfPackage.Text, "ref-name"), (OdfPackage.Text, "reference-format")) is null:
                    case "note-ref" when reader.Depth == textDepth + 1 && IsSimpleHistoricalNoteReference(xml):
                    case "page-count" when reader.Depth == textDepth + 1
                        && reader.GetAttribute("num-format", OdtStyleReader.Style) == "1"
                        && xml.FirstUnsupportedAttribute((OdtStyleReader.Style, "num-format")) is null:
                        if (!await ReadTextAsync(false).ConfigureAwait(false)) { return false; }
                        break;
                    case "s" when reader.IsEmptyElement && xml.FirstUnsupportedAttribute((OdfPackage.Text, "c")) is null:
                    case "tab" or "line-break" when reader.IsEmptyElement && xml.FirstUnsupportedAttribute() is null:
                        break;
                    default:
                        return false;
                }
            }
            return false;
        }
    }

    public async Task<DocumentNote> ReadAsync(XmlPart xml, bool suppress, bool historical)
    {
        var r = xml.Reader; var position = xml.NotePosition;
        var endnote = Class(r.GetAttribute("note-class", OdfPackage.Text));
        var identity = r.GetAttribute("id", OdfPackage.Text);
        // Writer reuses this placeholder for separate notes kept inside a deletion.
        // The source position still owns the body and its distinct native reference.
        var bindsIdentity = !(historical && writerOffsets && identity == WriterHistoricalPlaceholder);
        if (bindsIdentity && identity is not null && identities.TryGetValue(identity, out var prior) && prior != position) { context.Invalid("A source note identity is duplicated."); }
        xml.CheckAttributes((OdfPackage.Text, "note-class"), (OdfPackage.Text, "id"));
        var depth = r.Depth; var citation = false; var body = false; string? mark = null;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(OdfPackage.Text, "note-citation") && !citation && !body)
                {
                    citation = true; mark = r.GetAttribute("label", OdfPackage.Text);
                    xml.CheckAttributes((OdfPackage.Text, "label"));
                    if (!r.IsEmptyElement)
                    {
                        var citationDepth = r.Depth;
                        while (await xml.ReadAsync().ConfigureAwait(false))
                        {
                            if (r.NodeType == XmlNodeType.EndElement && r.Depth == citationDepth) { break; }
                            if (r.NodeType == XmlNodeType.Element) { context.Invalid("A note citation must contain character data only."); }
                        }
                    }
                }
                else if (xml.Is(OdfPackage.Text, "note-body") && citation && !body)
                { body = true; xml.CheckAttributes(); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType == XmlNodeType.Element || r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                { context.Invalid("A note requires one citation followed by one note body."); }
            }
        }
        if (!citation || !body) { context.Invalid("A note requires one citation followed by one note body."); }
        if (mark is "") { context.Unsupported("An empty custom note mark has no qualified mapping; automatic numbering is used."); mark = null; }
        Admit(8192 + (mark?.Length ?? 0) * 8L + (identity?.Length ?? 0) * 8L);
        if (count == int.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Native note identities are exhausted."); }
        var note = new DocumentNote(++count, endnote, position, mark, suppress, historical);
        if (!notes.TryGetValue(position, out var found)) { found = []; notes.Add(position, found); }
        found.Add(note);
        if (bindsIdentity && identity is not null) { identities.TryAdd(identity, position); }
        if (endnote) { Endnotes = true; } else { footnoteBodies = true; }
        return note;
    }

    private bool Class(string? value)
    { if (value is not ("footnote" or "endnote")) { context.Invalid("A note class must be footnote or endnote."); } return value == "endnote"; }
    private void Admit(long amount) { var next = checked(bytes + amount); context.Grow(memory, Math.Max(65536, next)); bytes = next; }
    public void Dispose() => memory.Dispose();
}
