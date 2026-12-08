using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record WordHyperlink(string? Relationship, string? Anchor, string? Tooltip, string? Frame)
{
    public bool Emitted { get; set; }
    public WordField? HistoricalField { get; init; }
    public TextStyleDefinition? PaintStyle { get; set; }
}

internal sealed record DocumentBookmark(string Name, int Id, bool Range)
{
    public int SourceStory { get; init; }
    public XmlSourcePosition? DeletedParagraph { get; init; }
    public int DeletedParentId { get; init; } = -1;
    public int DeletedChildRanges { get; set; }
    public string NativeName { get; set; } = "";
    public bool Eligible { get; set; }
    public bool Closed { get; set; }
}

internal sealed class DocumentLinks : IDisposable
{
    public const string Xlink = "http://www.w3.org/1999/xlink";
    private readonly ConversionContext context;
    private readonly IMemoryBudget budget;
    private readonly IMemoryReservation retained;
    private readonly IMemoryReservation scratch;
    private readonly Dictionary<string, DocumentBookmark> bookmarks = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, bool> deletedBookmarkParagraphs = [];
    private Dictionary<XmlSourcePosition, WriterCrossingHelpers>? crossingHelperParagraphs;
    private readonly Dictionary<string, DocumentBookmark> sections = new(StringComparer.Ordinal);
    private readonly List<DocumentBookmark> ordered = [];
    private HashSet<string>? writerHelperUses;
    private readonly Dictionary<string, NoteTarget> noteTargets = new(StringComparer.Ordinal);
    private readonly HashSet<string> noteUses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> relationships = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, string>> storyRelationships = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<PackageImage>> storyImages = new(StringComparer.Ordinal);
    private string part = "document";
    public void SelectPart(string name) => part = name;
    public IEnumerable<PackageImage> Images => storyImages.TryGetValue(part, out var found) ? found : [];
    public void UseImage(ImageContent image)
    {
        if (part == "document") { return; }
        if (!storyImages.TryGetValue(part, out var found)) { Admit(4096); found = []; storyImages.Add(part, found); }
        Retain(image.Primary);
        if (image.Fallback is { } fallback) { Retain(fallback); }
        void Retain(PackageImage item) { if (!found.Contains(item)) { Admit(1024); found.Add(item); } }
    }
    private Dictionary<string, string> CurrentRelationships
    {
        get
        {
            if (part == "document") { return relationships; }
            if (!storyRelationships.TryGetValue(part, out var found)) { Admit(4096); found = new(StringComparer.Ordinal); storyRelationships.Add(part, found); }
            return found;
        }
    }
    private long bytes;
    private DocumentBookmark? top;
    private int nextStory;
    private int bodyStory;
    private readonly HashSet<string> fieldNames = new(StringComparer.OrdinalIgnoreCase);
    private long nextFieldName;
    private int nextFieldBookmark;
    public IEnumerable<KeyValuePair<string, string>> Relationships => CurrentRelationships;
    public bool HasIndexes { get; private set; }

    public DocumentLinks(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        this.budget = budget;
        retained = context.Reserve(budget, 0);
        scratch = context.Reserve(budget, 0);
    }

    // This shares the existing content/style pass. Unknown subtrees are scanned for
    // source identity/balance, but only the production block/inline grammar is eligible.
    public async Task ReadBookmarksAsync(XmlPart xml, DocumentStory? pageStory, Action<XmlPart, bool, bool> observe, Action<XmlPart> observeNote,
        DocumentComments comments, DocumentRevisions revisions, DocumentTableStyles? tables, bool writer)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var story = pageStory is not null;
        var first = ordered.Count;
        using var memory = context.Reserve(budget, 64 * 1024);
        using var rows = tables is { HasTrackedRows: true } ? revisions.ScanRows(tables) : null;
        var rootStory = ++nextStory;
        if (!story) { bodyStory = rootStory; }
        var frames = new List<(int Depth, Grammar Kind, DocumentBookmark? Section, int Story, bool DrawingGroup, bool PageStoryFlow)>
            { (xml.Reader.Depth, story ? Grammar.Block : Grammar.Body, null, rootStory, false, pageStory?.Display == true) };
        var depth = xml.Reader.Depth;
        var replyScan = new DocumentComments.CoextensiveReplyScan();
        var directRow = false;
        var directCell = false;
        var plainPage = pageStory is { Display: true };
        var pageMarker = false;
        var declarationsDepth = -1;
        XmlSourcePosition deletedParagraph = default;
        var openDeletedRanges = 0;
        DocumentBookmark? activeDeletedRange = null;
        var deletedBookmarks = 0;
        var hasDeletedGetters = false;
        var plainDeletion = false;
        var plainCommentDeletion = false;
        var plainMixedCrossing = false;
        XmlSourcePosition? deletedAnnotation = null;
        XmlSourcePosition? deletedAnnotationEnd = null;
        XmlSourcePosition? secondDeletedAnchor = null;
        string? deletedAnnotationHelper = null;
        XmlSourcePosition? helperOwner = null;
        string? secondDeletedHelper = null;
        var textAfterDeletedHelper = false;
        var deletedText = false;
        var textAfterDeletedAnnotation = false;
        var deletedRangeText = false;
        var styledDeletedComment = default(StyledDeletedCommentScan);
        var styledDeletedBookmark = default(StyledDeletedBookmarkScan);
        var formattedCrossingElements = -1;
        var formattedSpanDepth = -1;
        var formattedSpanHasText = false;
        string? formattedCrossingHelper = null;
        var wrappedDeletion = default(WrappedDeletionScan);
        LiveCrossing? liveCrossing = null;
        LiveCrossing? firstCrossing = null;
        LiveCrossingSpan? liveSpan = null;
        var liveChangeMarks = 0;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (wrappedDeletion.Active && wrappedDeletion.Observe(xml))
            { revisions.CompleteWrappedDeletion(wrappedDeletion.Change!, wrappedDeletion.Position, wrappedDeletion.Link, wrappedDeletion.Interior); }
            if (styledDeletedComment.Active) { styledDeletedComment.Observe(xml); }
            if (styledDeletedBookmark.Active) { styledDeletedBookmark.Observe(xml); }
            if (!story)
            {
                if (reader.NodeType != XmlNodeType.Element) { replyScan.Observe(xml, comments); }
                revisions.ObserveAdjacentFormatting(xml, reader.Depth == depth + 3 && frames[^1].Kind == Grammar.Paragraph
                    && frames.Count == 3 && frames[^1].Story == rootStory);
            }
            if (rows is not null) { await rows.ObserveAsync(xml).ConfigureAwait(false); }
            if (!story)
            {
                revisions.ObserveNumberedPoint(xml, reader.Depth == depth + 4 && frames[^1].Kind == Grammar.Item
                    && xml.Is(OdfPackage.Text, "p"));
                revisions.ObserveNumberedRestartScope(xml, depth + 2,
                    xml.Is(OdfPackage.Text, "list") && Child(frames[^1].Kind, OdfPackage.Text, "list") == Grammar.List);
            }
            if (liveSpan is { } span)
            {
                if (reader.Depth == depth + 3 && reader.NodeType == XmlNodeType.EndElement)
                {
                    if (liveCrossing is { } pending)
                    {
                        liveCrossing = span.Kind switch
                        {
                            LiveSpanKind.Start when span.Annotation is { } start => pending with { Start = start, Wrapped = true },
                            LiveSpanKind.Tail when span.HasText => pending with { HasText = true, Wrapped = true, AdjacentStart = false },
                            LiveSpanKind.Gap when span.HasText => pending with { HasTrailingText = true },
                            LiveSpanKind.Gap => pending,
                            _ => null
                        };
                    }
                    liveSpan = null;
                }
                else if (reader.Depth == depth + 4)
                {
                    liveSpan = span.Observe(xml);
                    if (liveSpan is null && span.Kind != LiveSpanKind.Gap) { liveCrossing = null; }
                }
            }
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (pageStory?.Revisions is { } pageHistory) { pageHistory.EndParagraph(rootStory, reader.Depth); }
                if (reader.Depth == declarationsDepth) { declarationsDepth = -1; }
                if (!story)
                {
                    revisions.EndParagraph(frames[^1].Story, reader.Depth);
                    if (reader.NamespaceURI == OdfPackage.Table && reader.LocalName is "table-cell" or "covered-table-cell"
                        || reader.NamespaceURI == OdfPackage.Text && reader.LocalName == "section") { revisions.ObserveStructure(frames[^1].Story); }
                }
                if (reader.Depth == depth) { break; }
                if (reader.Depth == formattedSpanDepth)
                {
                    if (!formattedSpanHasText) { formattedCrossingElements = -1; }
                    formattedSpanDepth = -1;
                }
                if (frames[^1].Depth == reader.Depth)
                {
                    if (reader.Depth == depth + 2 && frames[^1].Kind == Grammar.Paragraph)
                    {
                        if (liveCrossing is { Start: { } start, End: { } end } crossing)
                        {
                            if (liveChangeMarks == 1)
                            { comments.PlanCrossingStarts(crossing.Change, start, end, crossing.SecondStart, crossing.SecondEnd, false, crossing.Wrapped); }
                            else if (firstCrossing is { Start: { } priorStart, End: { } priorEnd } prior
                                && crossing.SecondStart is null && prior.Wrapped == crossing.Wrapped)
                            {
                                comments.PlanCrossingStarts(prior.Change, priorStart, priorEnd, null, null, true, prior.Wrapped);
                                comments.PlanCrossingStarts(crossing.Change, start, end, null, null, true, crossing.Wrapped);
                            }
                        }
                        liveCrossing = firstCrossing = null;
                        liveChangeMarks = 0;
                    }
                    if (frames[^1].Section is { } region) { region.Closed = true; }
                    if (frames[^1].Kind == Grammar.DeletedParagraph && deletedBookmarks != 0 && openDeletedRanges == 0
                        && (plainDeletion && deletedText || styledDeletedBookmark.HasStyledText))
                    {
                        Admit(256);
                        deletedBookmarkParagraphs.Add(deletedParagraph, hasDeletedGetters);
                        if (plainDeletion && !hasDeletedGetters && textAfterDeletedHelper && deletedAnnotationHelper is { } helper
                            && deletedBookmarks == (secondDeletedHelper is null ? 1 : 2))
                        {
                            Admit(secondDeletedHelper is null ? 256 : 512);
                            (crossingHelperParagraphs ??= []).Add(deletedParagraph, new(helper, secondDeletedHelper, default));
                        }
                    }
                    if (frames[^1].Kind == Grammar.DeletedParagraph && formattedCrossingElements == 3 && formattedCrossingHelper is { } styledHelper)
                    {
                        Admit(256);
                        (crossingHelperParagraphs ??= []).Add(deletedParagraph, new(styledHelper, null, default) { Styled = true });
                    }
                    if (frames[^1].Kind == Grammar.DeletedParagraph)
                    {
                        if (styledDeletedComment.Range is { } styledRange)
                        {
                            comments.PlanHistoricalAnchor(deletedParagraph, styledRange.Start, styledRange.End,
                                null, styledRange.Helper, styledRange.Start, false, DocumentComments.HistoricalStyle.StyledRange);
                        }
                        else if (styledDeletedComment.Point is { } styledPoint)
                        { comments.PlanStyledHistoricalPoint(deletedParagraph, styledPoint); }
                        styledDeletedComment = default;
                        styledDeletedBookmark = default;
                    }
                    if (frames[^1].Kind == Grammar.DeletedParagraph && textAfterDeletedAnnotation && deletedAnnotation is { } annotation)
                    {
                        if (plainCommentDeletion && (!hasDeletedGetters
                            || deletedAnnotationEnd is null && secondDeletedAnchor is null && deletedAnnotationHelper is null))
                        {
                            comments.PlanHistoricalAnchor(deletedParagraph, annotation, deletedAnnotationEnd,
                                secondDeletedAnchor, deletedAnnotationHelper, helperOwner, hasDeletedGetters, DocumentComments.HistoricalStyle.Plain);
                        }
                        else if (plainMixedCrossing && deletedAnnotationHelper is { } crossingHelper)
                        {
                            Admit(256);
                            (crossingHelperParagraphs ??= []).Add(deletedParagraph, new(crossingHelper, null, new(annotation, secondDeletedAnchor)));
                        }
                    }
                    frames.RemoveAt(frames.Count - 1);
                }
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                if (writer) { ObserveWriterHelperUse(xml); }
                if (plainPage && pageStory is not null)
                {
                    if (pageStory.Revisions is not { } history)
                    {
                        if (reader.Depth == depth + 1 && xml.Is(OdfPackage.Text, "tracked-changes") && !reader.IsEmptyElement)
                        {
                            history = new DocumentRevisions(budget, context, revisions);
                            pageStory.Revisions = history;
                            history.Observe(xml, rootStory, true, false, false, DocumentRevisions.PointScope.None, false);
                            declarationsDepth = reader.Depth;
                        }
                        else { plainPage = false; }
                    }
                    else if (declarationsDepth >= 0)
                    {
                        if (IsOrdinaryPageDefinition(xml, reader.Depth - declarationsDepth))
                        { history.Observe(xml, rootStory, false, false, false, DocumentRevisions.PointScope.None, false); }
                        else { DropPageHistory(); }
                    }
                    else if (reader.Depth == depth + 1 && xml.Is(OdfPackage.Text, "p"))
                    { history.Observe(xml, rootStory, false, true, false, DocumentRevisions.PointScope.None, false); }
                    else if (reader.Depth == depth + 2 && reader.NamespaceURI == OdfPackage.Text
                        && reader.LocalName is "change" or "change-start" or "change-end" or "s" or "tab" or "line-break")
                    {
                        pageMarker |= reader.LocalName is "change" or "change-start" or "change-end";
                        history.Observe(xml, rootStory, false, false, true, DocumentRevisions.PointScope.None, false);
                    }
                    else { DropPageHistory(); }
                }
                var parent = frames[^1].Kind;
                var bodyInline = !story && frames[^1].Story == rootStory && parent is Grammar.Paragraph or Grammar.Inline;
                var groupMember = frames[^1].DrawingGroup;
                observe(xml, bodyInline, groupMember);
                comments.Observe(xml, frames[^1].Story, bodyInline);
                var directCellParagraph = false;
                if (!story)
                {
                    // Direct tables are children of office:text, with rows and cells one level below each other.
                    if (reader.Depth == depth + 3)
                    {
                        directRow = parent == Grammar.Table && xml.Is(OdfPackage.Table, "table-row")
                            && OdtTableReader.HasSingleExtent(reader, "number-rows-repeated");
                    }
                    if (reader.Depth == depth + 4)
                    {
                        directCell = directRow && parent == Grammar.Row && xml.Is(OdfPackage.Table, "table-cell")
                            && OdtTableReader.HasSingleExtent(reader, "number-columns-repeated")
                            && OdtTableReader.HasSingleExtent(reader, "number-columns-spanned")
                            && OdtTableReader.HasSingleExtent(reader, "number-rows-spanned");
                    }
                    var bodyParagraph = reader.Depth == depth + 2 && parent == Grammar.Block;
                    directCellParagraph = reader.Depth == depth + 5 && directCell && parent == Grammar.Cell
                        && xml.Is(OdfPackage.Text, "p");
                    if (directCellParagraph || bodyParagraph && xml.Is(OdfPackage.Text, "p"))
                    { replyScan.BeginParagraph(reader.Depth, directCellParagraph); }
                    else { replyScan.Observe(xml, comments); }
                }
                if (writer && !story && crossingHelperParagraphs is not null && parent == Grammar.Paragraph && reader.Depth == depth + 3)
                {
                    if (reader.NamespaceURI == OdfPackage.Text && reader.LocalName is "change" or "change-start" or "change-end")
                    {
                        firstCrossing = liveChangeMarks == 1 && liveCrossing is { End: not null, SecondStart: null, HasTrailingText: true }
                            ? liveCrossing : null;
                        liveChangeMarks++;
                        liveCrossing = (liveChangeMarks == 1 || firstCrossing.HasValue) && reader.LocalName == "change" && reader.IsEmptyElement
                            ? new LiveCrossing(xml.Position) : null;
                    }
                    else if (liveCrossing is { End: null } crossing)
                    {
                        if (xml.Is(OdfPackage.Office, "annotation") && crossing.Start is null)
                        { liveCrossing = crossing with { Start = xml.AnnotationPosition, AdjacentStart = true }; }
                        else if (xml.Is(OdfPackage.Office, "annotation") && crossing.AdjacentStart)
                        { liveCrossing = crossing with { SecondStart = xml.AnnotationPosition, AdjacentStart = false }; }
                        else if (crossing.Start is not null && crossing.HasText && xml.Is(OdfPackage.Office, "annotation-end"))
                        {
                            liveCrossing = crossing.SecondStart.HasValue && !crossing.SecondEnd.HasValue
                                ? crossing with { SecondEnd = xml.AnnotationPosition, HasText = false }
                                : crossing with { End = xml.AnnotationPosition };
                        }
                        else if (!crossing.Wrapped && crossing.Start is not null && xml.Is(OdfPackage.Text, "s"))
                        { liveCrossing = crossing with { AdjacentStart = false }; }
                        else if ((crossing.Start is null || crossing.Wrapped && !crossing.HasText || crossing.AdjacentStart) && DocumentRevisions.IsNamedTextSpan(xml))
                        { liveSpan = new(crossing.Start is null ? LiveSpanKind.Start : LiveSpanKind.Tail); }
                        else { liveCrossing = null; }
                    }
                    else if (liveChangeMarks == 1 && liveCrossing is { Wrapped: true, HasTrailingText: false } && DocumentRevisions.IsNamedTextSpan(xml))
                    { liveSpan = new(LiveSpanKind.Gap); }
                }
                var kind = Child(parent, reader.NamespaceURI, reader.LocalName);
                // Bookmark markers in one plain, deleted body paragraph can be retained as history.
                if (!story && reader.NamespaceURI == OdfPackage.Text)
                {
                    kind = parent switch
                    {
                        Grammar.Block when reader.Depth == depth + 2 && reader.LocalName == "tracked-changes" => Grammar.History,
                        Grammar.History when reader.LocalName == "changed-region" => Grammar.HistoricalRegion,
                        Grammar.HistoricalRegion when reader.LocalName == "deletion" => Grammar.HistoricalDeletion,
                        Grammar.HistoricalDeletion when reader.LocalName == "p" => Grammar.DeletedParagraph,
                        Grammar.DeletedParagraph when DocumentRevisions.IsNamedTextSpan(xml) => Grammar.HistoricalNoteSpan,
                        Grammar.DeletedParagraph or Grammar.HistoricalNoteSpan when reader.LocalName == "note" => Grammar.HistoricalNote,
                        Grammar.HistoricalNote when reader.LocalName == "note-body" => Grammar.HistoricalNoteBody,
                        Grammar.HistoricalNoteBody or Grammar.HistoricalNoteListItem when reader.LocalName == "list" => Grammar.HistoricalNoteList,
                        Grammar.HistoricalNoteList when reader.LocalName == "list-item" => Grammar.HistoricalNoteListItem,
                        Grammar.HistoricalNoteBody or Grammar.HistoricalNoteListItem when reader.LocalName == "p" => Grammar.HistoricalNoteParagraph,
                        _ => kind
                    };
                    if (kind == Grammar.DeletedParagraph)
                    {
                        deletedParagraph = xml.ParagraphPosition;
                        openDeletedRanges = 0;
                        activeDeletedRange = null;
                        deletedBookmarks = 0;
                        hasDeletedGetters = false;
                        plainDeletion = true;
                        plainCommentDeletion = true;
                        plainMixedCrossing = false;
                        deletedAnnotation = null;
                        deletedAnnotationEnd = null;
                        secondDeletedAnchor = null;
                        deletedAnnotationHelper = null;
                        helperOwner = null;
                        secondDeletedHelper = null;
                        textAfterDeletedHelper = false;
                        deletedText = false;
                        textAfterDeletedAnnotation = false;
                        deletedRangeText = false;
                        styledDeletedComment = writer && !reader.IsEmptyElement ? new(reader.Depth) : default;
                        styledDeletedBookmark = reader.IsEmptyElement ? default : new(reader.Depth);
                        formattedCrossingElements = writer ? 0 : -1;
                        formattedCrossingHelper = null;
                    }
                }
                // Only the outer flow counts. A last table ends it without selecting a paragraph in a cell.
                var pageStoryFlow = frames[^1].PageStoryFlow;
                if (pageStoryFlow && pageStory is not null && kind is Grammar.Paragraph or Grammar.Table or Grammar.Index)
                { pageStory.FinalParagraph = kind == Grammar.Paragraph ? xml.ParagraphPosition : null; }
                if (kind == Grammar.Index) { HasIndexes = true; }
                if (kind == Grammar.Note && (story || frames[^1].Story != rootStory)) { kind = Grammar.Omitted; }
                if (kind == Grammar.Note) { observeNote(xml); }
                if (xml.Is(OdfPackage.Text, "note") && reader.GetAttribute("id", OdfPackage.Text) is { } noteId)
                {
                    var placeholder = writer && !story && kind == Grammar.HistoricalNote
                        && noteId == DocumentNotes.WriterHistoricalPlaceholder;
                    if (noteTargets.TryGetValue(noteId, out var prior))
                    {
                        if (!placeholder || !prior.HistoricalPlaceholder) { context.Invalid("A source note identity is duplicated."); }
                        prior.AmbiguousHistoricalPlaceholder = true;
                    }
                    else
                    {
                        Admit(2048 + noteId.Length * 8L);
                        noteTargets.Add(noteId, new(reader.GetAttribute("note-class", OdfPackage.Text) ?? "", kind == Grammar.Note, placeholder));
                    }
                }
                if (xml.Is(OdfPackage.Text, "note-ref") && reader.GetAttribute("ref-name", OdfPackage.Text) is { } noteName
                    && (parent is Grammar.Paragraph or Grammar.Inline
                        || parent == Grammar.HistoricalNoteParagraph && DocumentNotes.IsSimpleHistoricalNoteReference(xml)))
                {
                    if (!noteUses.Contains(noteName)) { Admit(2048 + noteName.Length * 8L); noteUses.Add(noteName); }
                }
                var sourceStory = kind is Grammar.Note or Grammar.Comment ? ++nextStory : frames[^1].Story;
                if (rows is not null && kind == Grammar.Row && sourceStory == rootStory && !frames.Any(frame => frame.Kind == Grammar.Cell))
                { rows.Begin(xml, sourceStory); }
                if (!story)
                {
                    if (sourceStory != frames[^1].Story) { revisions.ObserveFormattingBoundary(frames[^1].Story); }
                    var paragraphScope = DocumentRevisions.PointScope.None;
                    if (directCellParagraph) { paragraphScope = DocumentRevisions.PointScope.CellParagraph; }
                    else if (parent == Grammar.Block && kind == Grammar.Paragraph && xml.Is(OdfPackage.Text, "p"))
                    {
                        if (reader.Depth == depth + 2) { paragraphScope = DocumentRevisions.PointScope.StyledParagraph; }
                        else if (frames.Count >= 2 && frames[^2].Kind == Grammar.Note)
                        { paragraphScope = DocumentRevisions.PointScope.StyledNoteParagraph; }
                    }
                    if (writer && parent == Grammar.Paragraph && !reader.IsEmptyElement && IsSimpleHistoryLink(xml))
                    { wrappedDeletion = new(reader.Depth, xml.Position, HistoryLink.From(xml)); }
                    revisions.Observe(xml, sourceStory, xml.Is(OdfPackage.Text, "tracked-changes") && reader.Depth == depth + 2,
                        kind == Grammar.Paragraph, parent is Grammar.Paragraph or Grammar.Inline or Grammar.Block or Grammar.Cell,
                        paragraphScope, wrappedDeletion.IsPoint(xml));
                    if (xml.Is(OdfPackage.Table, "table") || xml.Is(OdfPackage.Text, "section")) { revisions.ObserveStructure(sourceStory); }
                }
                DocumentBookmark? section = null;
                if (reader.NamespaceURI == OdfPackage.Text && reader.LocalName is "section" or "table-of-content" or "index-title")
                {
                    var name = Name(xml);
                    Admit(1024 + name.Length * 12L);
                    section = new(name, ordered.Count, true) { Eligible = kind is Grammar.Block or Grammar.Index, Closed = reader.IsEmptyElement };
                    if (!sections.TryAdd(name, section)) { context.Invalid("A named text section identity is duplicated."); }
                    ordered.Add(section);
                }
                var bookmarkToken = IsBookmarkToken(xml);
                var deletedGetter = parent == Grammar.DeletedParagraph && DocumentVariables.IsOrdinaryUserGetter(xml);
                // A styled crossing has one direct text-only span on each side of its helper.
                // Keep the ordinary deleted-bookmark grammar independent of these spans.
                if (formattedSpanDepth >= 0) { formattedCrossingElements = -1; }
                else if (parent == Grammar.DeletedParagraph && formattedCrossingElements >= 0)
                {
                    if (formattedCrossingElements is 0 or 2 && DocumentRevisions.IsNamedTextSpan(xml))
                    {
                        formattedCrossingElements++;
                        formattedSpanDepth = reader.Depth;
                        formattedSpanHasText = false;
                    }
                    else if (formattedCrossingElements == 1 && ReadWriterHelper(xml) is { } styledHelper)
                    {
                        formattedCrossingHelper = styledHelper;
                        formattedCrossingElements++;
                    }
                    else { formattedCrossingElements = -1; }
                }
                // Two crossing helpers need distinct offsets in the same plain deleted text.
                if (parent == Grammar.DeletedParagraph && plainDeletion && writer
                    && deletedAnnotationHelper is not null && secondDeletedHelper is null && textAfterDeletedHelper
                    && ReadWriterHelper(xml) is { } nextHelper)
                {
                    secondDeletedHelper = nextHelper;
                    textAfterDeletedHelper = false;
                }
                // Distinct anchors need intervening text. A stale helper must directly precede the range.
                if (parent == Grammar.DeletedParagraph && writer && deletedRangeText && secondDeletedAnchor is null
                    && (plainMixedCrossing || plainCommentDeletion && (deletedAnnotationHelper is null
                        ? deletedAnnotationEnd is null : helperOwner is null || deletedAnnotationEnd.HasValue))
                    && xml.Is(OdfPackage.Office, "annotation"))
                {
                    secondDeletedAnchor = xml.AnnotationPosition;
                    if (plainCommentDeletion && deletedAnnotationHelper is not null) { helperOwner ??= secondDeletedAnchor; }
                    textAfterDeletedAnnotation = false;
                    deletedRangeText = false;
                }
                else if (parent == Grammar.DeletedParagraph && plainCommentDeletion)
                {
                    if (deletedText && deletedAnnotation is null && xml.Is(OdfPackage.Office, "annotation"))
                    {
                        deletedAnnotation = xml.AnnotationPosition;
                        if (deletedAnnotationHelper is not null) { helperOwner = deletedAnnotation; }
                    }
                    else if (deletedRangeText && deletedAnnotationEnd is null
                        && (secondDeletedAnchor is null || secondDeletedAnchor == helperOwner) && xml.Is(OdfPackage.Office, "annotation-end"))
                    {
                        deletedAnnotationEnd = xml.AnnotationPosition;
                        textAfterDeletedAnnotation = false;
                        deletedRangeText = false;
                    }
                    else if (writer && deletedText && secondDeletedAnchor is null && deletedAnnotationEnd is null
                        && deletedAnnotationHelper is null && (deletedAnnotation is null || deletedRangeText)
                        && ReadWriterHelper(xml) is { } helper)
                    { deletedAnnotationHelper = helper; }
                    else if (!(deletedGetter && !hasDeletedGetters)
                        && (!xml.Is(OdfPackage.Text, "s") || deletedAnnotationHelper is not null && helperOwner is null))
                    { plainCommentDeletion = false; }
                }
                else if (parent == Grammar.DeletedParagraph)
                {
                    if (plainMixedCrossing)
                    { plainMixedCrossing = xml.Is(OdfPackage.Text, "s"); }
                    else if (plainDeletion && !hasDeletedGetters && deletedBookmarks == 1 && openDeletedRanges == 0
                        && deletedAnnotationHelper is not null && secondDeletedHelper is null && textAfterDeletedHelper
                        && deletedAnnotation is null && xml.Is(OdfPackage.Office, "annotation"))
                    {
                        // This shape is eligible only if the earlier helper binds the live range.
                        plainMixedCrossing = true;
                        deletedAnnotation = xml.AnnotationPosition;
                    }
                }
                if (parent == Grammar.DeletedParagraph && !bookmarkToken && !xml.Is(OdfPackage.Text, "s"))
                {
                    if (deletedGetter) { hasDeletedGetters = true; }
                    else { plainDeletion = false; }
                }
                if (bookmarkToken)
                {
                    var name = Name(xml);
                    var eligible = parent is Grammar.Paragraph or Grammar.Inline;
                    if (styledDeletedBookmark.Active && DocumentComments.IsWriterHelperName(name)) { styledDeletedBookmark = default; }
                    var historical = parent == Grammar.DeletedParagraph && (plainDeletion || styledDeletedBookmark.Active);
                    if (historical && xml.FirstUnsupportedAttribute((OdfPackage.Text, "name")) is not null)
                    { historical = false; plainDeletion = false; styledDeletedBookmark = default; }
                    if (reader.LocalName == "bookmark-end")
                    {
                        if (!bookmarks.TryGetValue(name, out var entry) || !entry.Range || entry.Closed) { context.Invalid("A bookmark range end has no open start."); }
                        if (entry.SourceStory != sourceStory) { context.Invalid("A bookmark range crosses a note/body/header/footer story boundary."); }
                        entry.Closed = true;
                        entry.Eligible &= eligible;
                        if (historical)
                        {
                            if (entry.DeletedParagraph == deletedParagraph)
                            {
                                openDeletedRanges--;
                                // Other historical grammars can consume crossing ranges. Record only the intact ancestry here.
                                activeDeletedRange = ReferenceEquals(entry, activeDeletedRange) ? DeletedBookmarkParent(entry) : null;
                            }
                            else { plainDeletion = false; styledDeletedBookmark = default; }
                        }
                    }
                    else
                    {
                        Admit(1024 + name.Length * 12L);
                        var range = reader.LocalName == "bookmark-start";
                        var entry = new DocumentBookmark(name, ordered.Count, range)
                        {
                            Eligible = eligible, Closed = !range, SourceStory = sourceStory,
                            DeletedParagraph = historical ? deletedParagraph : null,
                            DeletedParentId = historical && range && activeDeletedRange is not null ? activeDeletedRange.Id : -1
                        };
                        if (!bookmarks.TryAdd(name, entry)) { context.Invalid("A source bookmark name is duplicated."); }
                        ordered.Add(entry);
                        if (historical)
                        {
                            deletedBookmarks++;
                            if (range)
                            {
                                openDeletedRanges++;
                                if (activeDeletedRange is not null) { activeDeletedRange.DeletedChildRanges++; }
                                activeDeletedRange = entry;
                            }
                        }
                    }
                }
                if (kind == Grammar.Inline && xml.Is(OdfPackage.Text, "a") && reader.GetAttribute("href", Xlink) is "" or "#" && top is null)
                {
                    Admit(1024);
                    top = new("", 0, false) { Eligible = true, Closed = true };
                }
                if (!reader.IsEmptyElement)
                {
                    if (frames.Count == frames.Capacity)
                    {
                        var capacity = checked(frames.Capacity * 2);
                        context.Grow(memory, checked(64 * 1024 + capacity * 256L));
                        frames.Capacity = capacity;
                    }
                    var drawingGroup = reader.NamespaceURI == OdtGraphicStyleReader.Draw && (reader.LocalName == "g" || groupMember && reader.LocalName == "a");
                    frames.Add((reader.Depth, kind, section, sourceStory, drawingGroup,
                        pageStoryFlow && kind is Grammar.Block or Grammar.Index or Grammar.List or Grammar.Item));
                }
            }
            else if (formattedSpanDepth >= 0)
            {
                if (reader.NodeType == XmlNodeType.Text) { formattedSpanHasText = true; }
                else if (reader.NodeType == XmlNodeType.CDATA) { formattedCrossingElements = -1; }
            }
            else if (frames[^1].Kind == Grammar.DeletedParagraph)
            {
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { formattedCrossingElements = -1; }
                if (deletedAnnotationHelper is not null && helperOwner is null
                    && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                { plainCommentDeletion = false; }
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                {
                    deletedText = true;
                    textAfterDeletedHelper |= deletedAnnotationHelper is not null && reader.NodeType == XmlNodeType.Text;
                    textAfterDeletedAnnotation |= deletedAnnotation is not null;
                    deletedRangeText |= deletedAnnotation is not null && reader.NodeType == XmlNodeType.Text;
                }
            }
            else if (liveCrossing is { } crossing && frames[^1].Kind == Grammar.Paragraph && reader.Depth == depth + 3
                && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                if (crossing.End.HasValue)
                {
                    if (!crossing.Wrapped && reader.NodeType == XmlNodeType.Text) { liveCrossing = crossing with { HasTrailingText = true }; }
                }
                else if (crossing.Start is null || crossing.Wrapped) { liveCrossing = null; }
                else
                {
                    liveCrossing = crossing with { HasText = crossing.HasText || reader.NodeType == XmlNodeType.Text, AdjacentStart = false };
                }
            }
        }
        if (pageStory?.Revisions is { } planned)
        {
            if (pageMarker) { planned.Prepare(); }
            else { DropPageHistory(); }
        }

        void DropPageHistory()
        {
            plainPage = false;
            if (pageStory is null) { return; }
            pageStory.Revisions?.Dispose();
            pageStory.Revisions = null;
        }
        for (var i = first; i < ordered.Count; i++)
        { if (!ordered[i].Closed) { context.Invalid("A bookmark range crosses its body/header/footer story boundary or has no end."); } }
    }

    private struct WrappedDeletionScan(int depth, XmlSourcePosition position, HistoryLink link)
    {
        private int markers;
        private bool leadingSpan;
        private bool trailingSpan;
        private bool insideSpan;
        private bool spanHasText;
        public bool Active { get; private set; } = true;
        public string? Change { get; private set; }
        public readonly XmlSourcePosition Position => position;
        public readonly HistoryLink Link => link;
        public readonly bool Interior => leadingSpan;

        public readonly bool IsPoint(XmlPart xml) => Active && markers == 2 && xml.Is(OdfPackage.Text, "change");

        public bool Observe(XmlPart xml)
        {
            var reader = xml.Reader;
            if (insideSpan)
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth + 1)
                {
                    insideSpan = false;
                    Active = spanHasText;
                }
                else if (reader.Depth == depth + 2 && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                { spanHasText = true; }
                else if (!(reader.Depth == depth + 2 && DocumentRevisions.IsInlineSpace(xml)))
                { Active = false; }
                return false;
            }
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                Active = false;
                return markers == 3 && leadingSpan == trailingSpan && Change is not null;
            }
            if (reader.Depth == depth + 1 && (markers == 0 && !leadingSpan || markers == 3 && leadingSpan && !trailingSpan)
                && DocumentRevisions.IsNamedTextSpan(xml))
            {
                leadingSpan |= markers == 0;
                trailingSpan |= markers == 3;
                insideSpan = true;
                spanHasText = false;
                return false;
            }
            var expected = markers switch { 0 => "change-end", 1 => "change", 2 => "change-start", _ => null };
            if (expected is null || reader.Depth != depth + 1 || !reader.IsEmptyElement || !xml.Is(OdfPackage.Text, expected)
                || xml.FirstUnsupportedAttribute((OdfPackage.Text, "change-id")) is not null)
            { Active = false; return false; }
            if (++markers == 2) { Change = reader.GetAttribute("change-id", OdfPackage.Text); }
            return false;
        }
    }

    private struct StyledDeletedBookmarkScan(int paragraphDepth)
    {
        private bool valid = true;
        private bool span;
        private bool spanHasText;
        private bool styledText;

        public readonly bool Active => valid;
        public readonly bool HasStyledText => valid && styledText;

        public void Observe(XmlPart xml)
        {
            var reader = xml.Reader;
            if (reader.Depth <= paragraphDepth) { return; }
            var direct = reader.Depth == paragraphDepth + 1;
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (direct && DocumentRevisions.IsNamedTextSpan(xml))
                { span = true; spanHasText = false; }
                else if (!(direct && IsBookmarkToken(xml) && reader.IsEmptyElement)
                    && !DocumentRevisions.IsInlineSpace(xml))
                { valid = false; }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && direct && span)
            {
                valid = spanHasText;
                styledText |= spanHasText;
                span = false;
            }
            else if (span && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            { spanHasText = true; }
        }
    }

    private struct StyledDeletedCommentScan(int paragraphDepth)
    {
        private bool valid = true;
        private int annotationDepth = -1;
        private enum SpanContent { Outside, Empty, Text, Annotation }
        private SpanContent span;
        private int spanCount;
        private bool styledText;
        private bool textBefore;
        private bool textAfterStart;
        private bool textAfterEnd;
        private XmlSourcePosition? start;
        private XmlSourcePosition? end;
        private string? helper;

        public readonly bool Active => valid;
        public readonly XmlSourcePosition? Point => valid && styledText && textAfterStart && helper is null ? start : null;
        public readonly (XmlSourcePosition Start, XmlSourcePosition End, string Helper)? Range
            => valid && styledText && textAfterEnd && start is { } first && end is { } last && helper is not null
                ? (first, last, helper) : null;

        public void Observe(XmlPart xml)
        {
            var reader = xml.Reader;
            if (annotationDepth >= 0)
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == annotationDepth) { annotationDepth = -1; }
                return;
            }
            if (reader.Depth <= paragraphDepth)
            {
                // Leave the result available until the paragraph's end is processed.
                if (reader.NodeType != XmlNodeType.EndElement || reader.Depth != paragraphDepth) { valid = false; }
                return;
            }
            var direct = reader.Depth == paragraphDepth + 1;
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (direct && span == SpanContent.Outside && spanCount < 4 && DocumentRevisions.IsNamedTextSpan(xml))
                {
                    spanCount++;
                    span = SpanContent.Empty;
                }
                else if (textBefore && start is null && xml.Is(OdfPackage.Office, "annotation")
                    && (direct ? span == SpanContent.Outside : reader.Depth == paragraphDepth + 2 && span == SpanContent.Empty))
                {
                    start = xml.AnnotationPosition;
                    if (!direct) { span = SpanContent.Annotation; }
                    if (!reader.IsEmptyElement) { annotationDepth = reader.Depth; }
                }
                else if (direct && textBefore && start is null && helper is null && ReadWriterHelper(xml) is { } bookmark)
                { helper = bookmark; }
                else if (direct && textAfterStart && helper is not null && end is null && reader.IsEmptyElement
                    && xml.Is(OdfPackage.Office, "annotation-end"))
                { end = xml.AnnotationPosition; }
                else { valid = false; }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && direct && span != SpanContent.Outside)
            {
                if (span == SpanContent.Empty) { valid = false; }
                span = SpanContent.Outside;
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            {
                if (span == SpanContent.Annotation || helper is not null && start is null)
                { valid = false; return; }
                if (!direct)
                {
                    span = SpanContent.Text;
                    styledText = true;
                }
                if (start is null) { textBefore = true; }
                else if (end is null) { textAfterStart = true; }
                else { textAfterEnd = true; }
            }
        }
    }

    private readonly record struct LiveCrossing(XmlSourcePosition Change)
    {
        public XmlSourcePosition? Start { get; init; }
        public XmlSourcePosition? End { get; init; }
        public XmlSourcePosition? SecondStart { get; init; }
        public XmlSourcePosition? SecondEnd { get; init; }
        public bool AdjacentStart { get; init; }
        public bool HasText { get; init; }
        public bool HasTrailingText { get; init; }
        public bool Wrapped { get; init; }
    }

    private enum LiveSpanKind { Start, Tail, Gap }

    // Writer puts a live start in an annotation-only span and the selected
    // text (possibly with a leading text:s) in the following span.
    private readonly record struct LiveCrossingSpan(LiveSpanKind Kind)
    {
        public XmlSourcePosition? Annotation { get; init; }
        public bool HasText { get; init; }
        private bool HasSpace { get; init; }

        public LiveCrossingSpan? Observe(XmlPart xml)
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (Kind == LiveSpanKind.Start && Annotation is null && xml.Is(OdfPackage.Office, "annotation"))
                { return this with { Annotation = xml.AnnotationPosition }; }
                if (Kind == LiveSpanKind.Tail && !HasText && !HasSpace && reader.IsEmptyElement && xml.Is(OdfPackage.Text, "s")
                    && xml.FirstUnsupportedAttribute() is null)
                { return this with { HasSpace = true }; }
                return null;
            }
            if (reader.NodeType == XmlNodeType.Text)
            { return Kind == LiveSpanKind.Start ? null : this with { HasText = true }; }
            return reader.NodeType is XmlNodeType.EndElement or XmlNodeType.Comment or XmlNodeType.ProcessingInstruction ? this : null;
        }
    }

    private static string? ReadWriterHelper(XmlPart xml)
        => xml.Is(OdfPackage.Text, "bookmark") && xml.Reader.IsEmptyElement
            && xml.FirstUnsupportedAttribute((OdfPackage.Text, "name")) is null
            && xml.Reader.GetAttribute("name", OdfPackage.Text) is { } helper && DocumentComments.IsWriterHelperName(helper) ? helper : null;

    private void ObserveWriterHelperUse(XmlPart xml)
    {
        var reader = xml.Reader;
        // The shared story scan sees targets before and after the deleted declaration.
        if (xml.Is(OdfPackage.Text, "bookmark-ref"))
        {
            Retain(reader.GetAttribute("ref-name", OdfPackage.Text).AsSpan());
            return;
        }
        if (reader.LocalName != "a" || reader.NamespaceURI is not (OdfPackage.Text or OdtGraphicStyleReader.Draw)
            || reader.GetAttribute("href", Xlink) is not { Length: > 1 and <= 3 * DocumentComments.MaximumWriterHelperNameLength + 1 } href
            || href[0] != '#' || href[1] is not ('_' or '%')) { return; }
        if (!href.Contains('%'))
        {
            Retain(href.AsSpan(1));
            return;
        }

        // A helper name is ASCII. Leave general IRI parsing and diagnostics to the writer.
        Span<char> decoded = stackalloc char[DocumentComments.MaximumWriterHelperNameLength];
        var length = 0;
        for (var index = 1; index < href.Length; index++)
        {
            var character = href[index];
            if (character == '%')
            {
                if (index + 2 >= href.Length || !byte.TryParse(href.AsSpan(index + 1, 2),
                    NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)) { return; }
                character = (char)value;
                index += 2;
            }
            if (length == decoded.Length || !char.IsAscii(character)) { return; }
            decoded[length++] = character;
        }
        Retain(decoded[..length]);

        void Retain(ReadOnlySpan<char> name)
        {
            if (!DocumentComments.IsWriterHelperName(name)
                || writerHelperUses is { } known && known.GetAlternateLookup<ReadOnlySpan<char>>().Contains(name)) { return; }
            Admit(256 + name.Length * 8L);
            (writerHelperUses ??= new(StringComparer.Ordinal)).Add(name.ToString());
        }
    }

    public bool HasWriterHelperUse(string name) => writerHelperUses?.Contains(name) == true;

    private static bool IsOrdinaryPageDefinition(XmlPart xml, int depth) => depth switch
    {
        1 => xml.Is(OdfPackage.Text, "changed-region"),
        2 => xml.Is(OdfPackage.Text, "insertion") || xml.Is(OdfPackage.Text, "deletion"),
        3 => xml.Is(OdfPackage.Office, "change-info") || xml.Is(OdfPackage.Text, "p"),
        4 => xml.Reader.NamespaceURI == DocumentAttribution.Dc && xml.Reader.LocalName is "creator" or "date"
            || xml.Reader.NamespaceURI == OdfPackage.Text && xml.Reader.LocalName is "s" or "tab" or "line-break",
        _ => false
    };

    public void Prepare()
    {
        context.Grow(scratch, checked(64 * 1024 + ordered.Count * 256L + noteUses.Count * 512L));
        foreach (var name in noteUses.Order(StringComparer.Ordinal))
        {
            if (!noteTargets.TryGetValue(name, out var target) || !target.Eligible) { continue; }
            Admit(2048);
            target.Bookmark = new("", ordered.Count, true) { Eligible = true, Closed = true };
            ordered.Add(target.Bookmark);
        }
        context.Grow(scratch, checked(64 * 1024 + ordered.Count * 256L));
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bookmark in ordered)
        {
            if (!bookmark.Closed) { context.Invalid("A bookmark range has no end."); }
            if (NativeName(bookmark.Name) && used.Add(bookmark.Name)) { bookmark.NativeName = bookmark.Name; }
        }
        var number = 0L;
        foreach (var bookmark in ordered)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (bookmark.NativeName.Length == 0) { bookmark.NativeName = Generated(); }
        }
        if (top is not null) { top = top with { Id = ordered.Count, NativeName = Generated() }; }
        Admit(ordered.Count * 256L + used.Count * 128L);
        foreach (var name in used) { fieldNames.Add(name); }
        nextFieldBookmark = ordered.Count + (top is null ? 0 : 1);
        scratch.TryResize(0);

        string Generated()
        {
            string name;
            do { name = "OdsOox" + (++number).ToString(CultureInfo.InvariantCulture); } while (!used.Add(name));
            return name;
        }
    }

    public void ReserveFieldName(string name)
    { if (!fieldNames.Contains(name)) { Admit(512 + name.Length * 4L); fieldNames.Add(name); } }
    public string NextFieldName()
    {
        string name;
        do { context.CancellationToken.ThrowIfCancellationRequested(); name = "OdsField" + checked(++nextFieldName).ToString(CultureInfo.InvariantCulture); } while (fieldNames.Contains(name));
        return name;
    }
    public DocumentBookmark FieldBookmark()
    { Admit(1024); return new("", checked(nextFieldBookmark++), true) { NativeName = NextFieldName(), Eligible = true, Closed = true }; }

    public DocumentBookmark? Bookmark(XmlPart xml, bool suppress)
    {
        var name = Name(xml);
        if (!bookmarks.TryGetValue(name, out var bookmark)) { context.Invalid("A bookmark was not indexed from the source."); }
        return suppress || !bookmark.Eligible ? null : bookmark;
    }

    public static bool IsBookmarkToken(XmlPart xml) => xml.Reader.NamespaceURI == OdfPackage.Text
        && xml.Reader.LocalName is "bookmark" or "bookmark-start" or "bookmark-end";

    public bool HasDeletedBookmarks(XmlSourcePosition paragraph, out bool needsGetters)
        => deletedBookmarkParagraphs.TryGetValue(paragraph, out needsGetters);

    public WriterCrossingHelpers? CrossingHelpers(XmlSourcePosition paragraph)
        => crossingHelperParagraphs is not null && crossingHelperParagraphs.TryGetValue(paragraph, out var helpers)
            && !HasWriterHelperUse(helpers.First) && (helpers.Second is not { } second || !HasWriterHelperUse(second)) ? helpers : null;

    public DocumentBookmark? DeletedBookmark(XmlPart xml)
        => deletedBookmarkParagraphs.ContainsKey(xml.ParagraphPosition) && bookmarks.TryGetValue(Name(xml), out var bookmark)
            && bookmark.DeletedParagraph == xml.ParagraphPosition ? bookmark : null;

    public DocumentBookmark? DeletedBookmarkParent(DocumentBookmark bookmark)
        => bookmark.DeletedParentId >= 0 ? ordered[bookmark.DeletedParentId] : null;

    public DocumentBookmark? Section(XmlPart xml, bool suppress)
    {
        if (!sections.TryGetValue(Name(xml), out var section)) { context.Invalid("A named section was not indexed from the source."); }
        return suppress || !section.Eligible ? null : section;
    }

    public DocumentBookmark? NoteBookmark(XmlPart xml, bool suppress)
    {
        var name = xml.Reader.GetAttribute("id", OdfPackage.Text);
        if (name is null || !noteTargets.TryGetValue(name, out var target) || target.Bookmark is not { } bookmark) { return null; }
        if (!suppress) { return bookmark; }
        if (!target.Repeated)
        { context.Unsupported("A referenced repeated note identity resolves to its first expanded copy; all note bodies are retained."); target.Repeated = true; }
        return null;
    }

    public string? FieldTarget(string? name, string? noteClass, bool historicalNote)
    {
        if (name is not null)
        {
            if (noteClass is null && bookmarks.TryGetValue(name, out var bookmark) && bookmark.Eligible
                && (!historicalNote || bookmark is { Range: true, DeletedParagraph: null } && bookmark.SourceStory == bodyStory))
            { return bookmark.NativeName; }
            if (noteClass is not null && noteTargets.TryGetValue(name, out var note) && !note.AmbiguousHistoricalPlaceholder
                && (!historicalNote || !note.HistoricalPlaceholder))
            {
                if (note.Class != noteClass) { context.Invalid("A note reference class differs from its source note."); }
                if (note.Bookmark is { } target) { return target.NativeName; }
            }
        }
        context.Unsupported(historicalNote && noteClass is null
            ? "This historical note cross-reference has no preserved live body bookmark range; its cached display is retained."
            : "This cross-reference has no preserved target; its cached display is retained.");
        return null;
    }

    internal readonly record struct HistoryLink(string? Href, string? Style, string? VisitedStyle)
    {
        public static HistoryLink From(XmlPart xml)
            => new(xml.Reader.GetAttribute("href", Xlink), xml.Reader.GetAttribute("style-name", OdfPackage.Text),
                xml.Reader.GetAttribute("visited-style-name", OdfPackage.Text));
    }

    public static bool IsSimpleHistoryLink(XmlPart xml)
        => xml.Is(OdfPackage.Text, "a")
            && xml.Reader.GetAttribute("type", Xlink) is null or "simple"
            && xml.Reader.GetAttribute("actuate", Xlink) is null or "onRequest"
            && xml.Reader.GetAttribute("href", Xlink) is { } href
            && (href.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || href.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || href.Length > 1 && href[0] == '#')
            && xml.FirstUnsupportedAttribute((Xlink, "href"), (Xlink, "type"), (Xlink, "actuate"),
                (OdfPackage.Text, "style-name"), (OdfPackage.Text, "visited-style-name")) is null;

    public bool IsStackedHistoryLink(XmlPart xml)
    {
        if (!IsSimpleHistoryLink(xml) || xml.Reader.GetAttribute("href", Xlink) is not { } href) { return false; }
        context.Grow(scratch, checked(65536 + href.Length * 8L));
        if (href[0] == '#')
        {
            return bookmarks.TryGetValue(OdfHyperlinkTarget.DecodeFragment(href), out var bookmark) && bookmark.Eligible;
        }
        // Quoted field operands cannot contain a literal quote or a field escape.
        return href.AsSpan().IndexOfAny('"', '\\') < 0 && Uri.TryCreate(href, UriKind.Absolute, out var uri)
            && uri.Host.Length != 0;
    }

    public WordHyperlink? ReadHyperlink(XmlPart xml, bool historicalField)
    {
        var relationships = CurrentRelationships;
        var href = xml.Reader.GetAttribute("href", Xlink);
        if (href is null) { context.Invalid("A hyperlink requires a target IRI."); }
        var tooltip = xml.Reader.GetAttribute("title", OdfPackage.Office);
        var frame = xml.Reader.GetAttribute("target-frame-name", OdfPackage.Office);
        context.Grow(scratch, checked(65536 + (href.Length + (long)(tooltip?.Length ?? 0) + (frame?.Length ?? 0)) * 8));
        if (xml.Reader.GetAttribute("type", Xlink) is not (null or "simple") || xml.Reader.GetAttribute("actuate", Xlink) is not (null or "onRequest"))
        { context.Unsupported("Only simple, on-request hyperlinks are mapped; link text and formatting are retained."); return null; }
        var show = xml.Reader.GetAttribute("show", Xlink);
        if (show is not (null or "new" or "replace")) { context.Unsupported("This hyperlink display behavior is omitted; link text and formatting are retained."); }
        if (show == "new" && frame is null) { frame = "_blank"; }
        if (show == "replace" && frame is null) { frame = "_self"; }
        if (show == "new" && frame != "_blank" || show == "replace" && frame == "_blank") { context.Unsupported("Conflicting hyperlink frame/display behavior uses the explicit target frame."); }
        if (tooltip is { Length: > 260 }) { context.Unsupported("The hyperlink tooltip exceeds Word's 260-character limit and is omitted."); tooltip = null; }
        if (frame is { Length: > 255 }) { context.Unsupported("The hyperlink frame exceeds Word's 255-character limit and is omitted."); frame = null; }
        string? anchor = null;
        string? relationship = null;
        if (href is "" or "#") { anchor = top?.NativeName; }
        else
        {
            var target = OdfHyperlinkTarget.Parse(href, context);
            if (target is null) { return null; }
            if (target.Value.Fragment is { } fragment)
            {
                if (!bookmarks.TryGetValue(fragment, out var bookmark))
                {
                    if (fragment.EndsWith("|region", StringComparison.Ordinal)) { sections.TryGetValue(fragment[..^7], out bookmark); }
                    else { sections.TryGetValue(fragment, out bookmark); }
                }
                if (bookmark is null || !bookmark.Eligible)
                { context.Unsupported("The internal hyperlink has no preserved bookmark target; link text and formatting are retained without the destination."); return null; }
                anchor = bookmark.NativeName;
            }
            else if (target.Value.External is { } external)
            {
                if (historicalField) { return FieldLink($"HYPERLINK \"{external}\""); }
                if (!relationships.TryGetValue(external, out relationship))
                {
                    Admit(1024 + external.Length * 8L);
                    relationship = "h" + relationships.Count.ToString(CultureInfo.InvariantCulture);
                    relationships.Add(external, relationship);
                }
            }
        }
        return historicalField && anchor is not null ? FieldLink($"HYPERLINK \\l \"{anchor}\"")
            : new(relationship, anchor, tooltip, frame);

        static WordHyperlink FieldLink(string instruction)
            => new(null, null, null, null) { HistoricalField = new(instruction, false) };
    }

    public string? DrawingRelationship(WordHyperlink? link)
    {
        var relationships = CurrentRelationships;
        if (link?.Relationship is { } existing) { return existing; }
        if (link?.Anchor is not { } anchor) { return null; }
        var target = "#" + anchor;
        if (relationships.TryGetValue(target, out var known)) { return known; }
        Admit(1024 + target.Length * 8L);
        var id = "h" + relationships.Count.ToString(CultureInfo.InvariantCulture);
        relationships.Add(target, id);
        return id;
    }

    public async Task WriteTopAsync(XmlWriter writer)
    {
        if (top is null) { return; }
        await WriteBookmarkAsync(writer, top, false).ConfigureAwait(false);
        await WriteBookmarkAsync(writer, top, true).ConfigureAwait(false);
    }

    public static async Task WriteBookmarkAsync(XmlWriter writer, DocumentBookmark bookmark, bool end)
    {
        await DocxWriter.Start(writer, end ? "bookmarkEnd" : "bookmarkStart").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "id", bookmark.Id.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        if (!end) { await DocxWriter.Attribute(writer, "name", bookmark.NativeName).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private string Name(XmlPart xml)
    {
        var name = xml.Reader.GetAttribute("name", OdfPackage.Text);
        if (name is null) { context.Invalid("A bookmark requires a source name."); }
        return name;
    }

    private static bool NativeName(string name) => name.Length is > 0 and <= 40 && (char.IsAsciiLetter(name[0]) || name[0] == '_')
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    internal static Grammar Child(Grammar parent, string ns, string name) => parent switch
    {
        Grammar.Paragraph or Grammar.Inline when ns == OdfPackage.Text && name == "note" => Grammar.Note,
        Grammar.Paragraph or Grammar.Inline when ns == OdfPackage.Text && name == "ruby" => Grammar.Ruby,
        Grammar.Ruby when ns == OdfPackage.Text && name == "ruby-base" => Grammar.Inline,
        Grammar.Paragraph or Grammar.Inline when ns == OdfPackage.Office && name == "annotation" => Grammar.Comment,
        Grammar.Comment when ns == OdfPackage.Text && name == "p" => Grammar.Paragraph,
        Grammar.Comment when ns == OdfPackage.Text && name == "list" => Grammar.List,
        Grammar.Note when ns == OdfPackage.Text && name == "note-body" => Grammar.Block,
        Grammar.Body when ns == OdfPackage.Office && name == "text" => Grammar.Block,
        Grammar.Block or Grammar.Cell when ns == OdfPackage.Text && name == "table-of-content" => Grammar.Index,
        Grammar.Index when ns == OdfPackage.Text && name == "index-body" => Grammar.Block,
        Grammar.Block or Grammar.Cell when ns == OdfPackage.Text && name is "section" or "index-title" => Grammar.Block,
        Grammar.Block or Grammar.Cell or Grammar.Item when ns == OdfPackage.Text && name is "p" or "h" => Grammar.Paragraph,
        Grammar.Block or Grammar.Cell or Grammar.Item when ns == OdfPackage.Text && name == "list" => Grammar.List,
        Grammar.Block or Grammar.Cell or Grammar.Item when ns == OdfPackage.Table && name == "table" => Grammar.Table,
        Grammar.List when ns == OdfPackage.Text && name is "list-item" or "list-header" => Grammar.Item,
        Grammar.Table when ns == OdfPackage.Table && name is "table-rows" or "table-row-group" or "table-header-rows" => Grammar.Table,
        Grammar.Table when ns == OdfPackage.Table && name == "table-row" => Grammar.Row,
        Grammar.Row when ns == OdfPackage.Table && name == "table-cell" => Grammar.Cell,
        Grammar.Paragraph or Grammar.Inline when ns == OdfPackage.Text && name is "a" or "span" || ns == OdtGraphicStyleReader.Draw && name == "a" => Grammar.Inline,
        _ => Grammar.Omitted
    };

    private void Admit(long extra)
    {
        bytes = checked(bytes + extra);
        context.Grow(retained, checked((bytes + 65535) / 65536 * 65536));
    }

    public void Dispose() { scratch.Dispose(); retained.Dispose(); }
    internal enum Grammar
    {
        Body, Block, Index, List, Item, Table, Row, Cell, Paragraph, Inline, Ruby, Note, Comment, Omitted,
        History, HistoricalRegion, HistoricalDeletion, DeletedParagraph, HistoricalNoteSpan, HistoricalNote, HistoricalNoteBody, HistoricalNoteList, HistoricalNoteListItem, HistoricalNoteParagraph
    }
    private sealed class NoteTarget(string noteClass, bool eligible, bool historicalPlaceholder)
    {
        public string Class { get; } = noteClass;
        public bool Eligible { get; } = eligible;
        public bool HistoricalPlaceholder { get; } = historicalPlaceholder;
        public bool AmbiguousHistoricalPlaceholder { get; set; }
        public DocumentBookmark? Bookmark { get; set; }
        public bool Repeated { get; set; }
    }
}
