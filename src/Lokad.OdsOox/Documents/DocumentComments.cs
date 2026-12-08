using System.Runtime.CompilerServices;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct InteriorCommentPoints(XmlSourcePosition? First, XmlSourcePosition? Second)
{
    public bool Contains(XmlSourcePosition position) => First == position || Second == position;
}

internal readonly record struct WriterCrossingHelpers(string First, string? Second, InteriorCommentPoints InteriorPoints)
{
    public bool Styled { get; init; }
}

internal readonly record struct CrossingCommentStarts(string FirstHelper, int FirstId, string? SecondHelper, int SecondId,
    InteriorCommentPoints InteriorPoints)
{
    public int? ForHelper(string? name)
        => name == FirstHelper ? FirstId : SecondHelper is not null && name == SecondHelper ? SecondId : null;
}

internal sealed record CommentMetadata(string Author, string? Initials, string? Date, XmlSourcePosition? TerminalParagraph, bool Resolved);
internal sealed record DocumentComment(int Id, XmlSourcePosition Position, CommentMetadata Metadata, bool Range, bool SuppressIdentities, bool StartsInDeletion)
{
    public int? ReplyParentId { get; set; }
    public bool ThreadRoot { get; set; }
    public XmlSourcePosition? ExtendedParagraph => Metadata.Resolved || ThreadRoot || ReplyParentId.HasValue ? Metadata.TerminalParagraph : null;
}

// Indexes source ranges and native occurrences. Bodies are replayed through the ordinary
// document writer; repeated occurrences share metadata, never retained body markup.
internal sealed class DocumentComments(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    public const string Dc = DocumentAttribution.Dc;
    public const string Meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    public const int MaximumWriterHelperNameLength = 64;
    private const int MaximumOpenPointReplies = 3;
    private const int MaximumResolvedPointReplies = 3;
    private const int MaximumCellRangeReplies = 3;
    private const int MaximumBodyRangeReplies = 8;
    private const int MixedBodyRangeReplies = 4;
    private const string WriterExtension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private const string WriterHelperSuffix = "____ Copy 1";
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<XmlSourcePosition, Source> sources = [];
    private readonly Dictionary<XmlSourcePosition, Source> ends = [];
    private Dictionary<XmlSourcePosition, HistoricalAnchors>? historicalAnchors;
    private Dictionary<XmlSourcePosition, (Source First, Source? Second, bool RequiresPartner, bool Wrapped)>? crossingStarts;
    private readonly Dictionary<string, Source> names = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, List<DocumentComment>> occurrences = [];
    private readonly Dictionary<Source, DocumentComment> open = [];
    private long bytes;
    private int count;
    private int pendingCrossings;
    private bool plannedReplies;
    public bool Any => count != 0;
    public bool AnyExtensions { get; private set; }
    public bool UsesLegacyMixedThreadLayout { get; private set; }
    public IEnumerable<DocumentComment> Extended => occurrences.Values.SelectMany(comments => comments)
        .Where(comment => comment.Metadata.Resolved || comment.ReplyParentId.HasValue);
    public bool HasSourceAnnotations => sources.Count != 0;
    public IReadOnlyList<DocumentComment> At(XmlSourcePosition position) => occurrences.TryGetValue(position, out var value) ? value : [];

    public void Observe(XmlPart xml, int story, bool eligible)
    {
        if (xml.Is(OdfPackage.Office, "annotation"))
        {
            var name = xml.Reader.GetAttribute("name", OdfPackage.Office);
            var parentName = xml.Reader.GetAttribute("parent-name", WriterExtension);
            Admit(4096 + ((name?.Length ?? 0L) + (parentName?.Length ?? 0L)) * 8);
            var source = new Source(xml.AnnotationPosition, story, eligible, name) { ParentName = parentName };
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

    private void PlanReply(Source reply, Source parent, XmlSourcePosition? replyTerminal, XmlSourcePosition? parentTerminal, ThreadLayout layout)
    {
        reply.ThreadParent = parent;
        reply.Layout = parent.Layout = layout;
        reply.ThreadParagraph = replyTerminal;
        parent.ThreadReply ??= reply;
        parent.PlannedReplyCount++;
        parent.ThreadParagraph = parentTerminal;
        plannedReplies = true;
    }

    public void PrepareReplies()
    {
        if (!plannedReplies) { return; }
        foreach (var source in sources.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (source.ParentName is { } name && names.TryGetValue(name, out var owner))
            { owner.ReplyClaims++; }
        }
        foreach (var source in sources.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (source.ThreadParent is not { } parent) { continue; }
            if (parent.ThreadReply is { NextRangeReply: not null } first)
            {
                if (CanLinkRange(first, parent)) { continue; }
                Source? child = first;
                while (child is not null)
                {
                    ClearLink(child);
                    var next = child.NextRangeReply;
                    child.NextRangeReply = null;
                    child = next;
                }
            }
            else
            {
                if (CanLink(source, parent)) { continue; }
                ClearLink(source);
            }
            parent.ThreadReply = null;
            parent.ThreadParagraph = null;
        }

        static bool CanLink(Source child, Source parent)
            => child.Eligible && parent.Eligible && child.Range == parent.Range && !parent.DuplicateName
                && child.ReplyClaims == 0 && parent.ReplyClaims == parent.PlannedReplyCount;

        static bool CanLinkRange(Source first, Source parent)
        {
            for (Source? child = first; child is not null; child = child.NextRangeReply)
            {
                if (!CanLink(child, parent)) { return false; }
            }
            return true;
        }

        static void ClearLink(Source child)
        {
            child.ThreadParent = null;
            child.ThreadParagraph = null;
        }
    }

    // Writer serializes same-range replies outside their roots, with adjacent markers.
    // Writer resaves can reverse the order of the closing markers in a shared range.
    // At a shared point it writes the named root immediately before its unnamed replies.
    public struct CoextensiveReplyScan
    {
        private int depth;
        private bool cellThread;
        private bool threadResolved;
        private bool mixedRangeResolution;
        private bool rangeStartsWithRoot;
        private bool splitRangeStarts;
        private bool reversedRangeEnds;
        private int inlineControls;
        private int styledSpans;
        private int rangeEndsRead;
        private ReplyStage stage;
        private Source? reply;
        private EarlierRangeReplies earlierRangeReplies;
        private int earlierRangeReplyCount;
        private bool disjointRangeReplies;
        private Source? parent;
        private Source? pendingRangeEnd;
        private XmlSourcePosition? terminal;
        private XmlSourcePosition? firstTerminal;

        public void BeginParagraph(int paragraphDepth, bool cell)
        {
            depth = paragraphDepth + 1;
            cellThread = cell;
            Reset();
        }

        public void Observe(XmlPart xml, DocumentComments comments)
        {
            if (depth == 0) { return; }
            var reader = xml.Reader;
            if (reader.Depth < depth)
            {
                depth = 0;
                Reset();
                return;
            }

            if (stage is ReplyStage.FindSpanText or ReplyStage.FindSpanEnd)
            {
                if (reader.Depth == depth + 1 && reader.NodeType == XmlNodeType.Text)
                {
                    stage = ReplyStage.FindSpanEnd;
                    return;
                }
                if (stage == ReplyStage.FindSpanEnd && reader.Depth == depth && reader.NodeType == XmlNodeType.EndElement)
                {
                    stage = ReplyStage.FindFirstEnd;
                    return;
                }
                Reset();
                return;
            }

            if (reader.Depth == depth)
            {
                switch (stage)
                {
                    case ReplyStage.FindAnnotation:
                        StartAnnotation(xml, comments);
                        return;
                    case ReplyStage.ReplyBody:
                        if (reader.NodeType == XmlNodeType.EndElement && terminal is { } lastReply)
                        {
                            if (parent is not null && reply is not null)
                            {
                                if (rangeStartsWithRoot) { stage = ReplyStage.FindText; return; }
                                comments.PlanReply(reply, parent, lastReply, firstTerminal, UniformThreadLayout);
                                var maximum = threadResolved ? MaximumResolvedPointReplies : MaximumOpenPointReplies;
                                if (parent.PlannedReplyCount == maximum) { break; }
                                reply = null; terminal = null; stage = ReplyStage.FindReply; return;
                            }
                            firstTerminal = lastReply; terminal = null; stage = ReplyStage.FindParent; return;
                        }
                        break;
                    case ReplyStage.FindParent:
                        if (xml.Is(OdfPackage.Office, "annotation")
                            && comments.sources[xml.AnnotationPosition] is { Name.Length: > 0, ParentName: null } root
                            && root.Name == reply?.ParentName && TryThreadMember(xml, reply: false, range: true))
                        { parent = root; stage = ReplyStage.ParentBody; return; }
                        if (ReadUnsharedPrefix(xml) || TryStartRangeSibling(xml, comments)) { return; }
                        if (splitRangeStarts)
                        {
                            Reset();
                            StartAnnotation(xml, comments);
                            return;
                        }
                        break;
                    case ReplyStage.ParentBody:
                        if (reader.NodeType == XmlNodeType.EndElement && terminal.HasValue)
                        {
                            if (reply is not null) { stage = ReplyStage.FindText; return; }
                            firstTerminal = terminal; terminal = null; stage = ReplyStage.FindReply; return;
                        }
                        break;
                    case ReplyStage.FindReply:
                        if (xml.Is(OdfPackage.Office, "annotation")
                            && comments.sources[xml.AnnotationPosition] is { ParentName.Length: > 0 } child
                            && (child.Name is null && !splitRangeStarts || child.Name is { Length: > 0 } && parent is { PlannedReplyCount: 0 })
                            && child.ParentName == parent?.Name && TryThreadMember(xml, reply: true, range: child.Name is not null))
                        {
                            rangeStartsWithRoot = child.Name is not null;
                            reply = child;
                            stage = ReplyStage.ReplyBody;
                            return;
                        }
                        if (parent is { PlannedReplyCount: 0 } && ReadUnsharedPrefix(xml)) { return; }
                        Reset();
                        StartAnnotation(xml, comments);
                        return;
                    case ReplyStage.FindTextAfterControl:
                        if (reader.NodeType == XmlNodeType.Text) { stage = ReplyStage.FindFirstEnd; return; }
                        break;
                    case ReplyStage.FindText:
                    case ReplyStage.FindFirstEnd:
                        if (stage == ReplyStage.FindText && rangeStartsWithRoot && TryStartRangeSibling(xml, comments)) { return; }
                        if (reader.NodeType == XmlNodeType.Text)
                        {
                            if (!cellThread || !splitRangeStarts || IsUnsharedText(reader)) { stage = ReplyStage.FindFirstEnd; }
                            return;
                        }
                        var sharedRangeReplies = earlierRangeReplyCount != 0 && !disjointRangeReplies;
                        if (stage == ReplyStage.FindFirstEnd && sharedRangeReplies
                            && inlineControls < (cellThread && earlierRangeReplyCount == 1 ? 2 : 1)
                            && (cellThread || earlierRangeReplyCount == 1 && styledSpans == 0)
                            && (xml.Is(OdfPackage.Text, "tab")
                                || cellThread && !threadResolved && earlierRangeReplyCount == MaximumCellRangeReplies - 1
                                && xml.Is(OdfPackage.Text, "line-break"))
                            && reader.IsEmptyElement && xml.FirstUnsupportedAttribute() is null)
                        {
                            inlineControls++;
                            stage = ReplyStage.FindTextAfterControl;
                            return;
                        }
                        // Writer can include two direct styled text spans in a shared selection.
                        if ((cellThread && !splitRangeStarts || sharedRangeReplies && earlierRangeReplyCount == 1 && inlineControls == 0)
                            && styledSpans < 2
                            && xml.Is(OdfPackage.Text, "span") && !reader.IsEmptyElement
                            && reader.GetAttribute("style-name", OdfPackage.Text) is { Length: > 0 }
                            && xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null)
                        {
                            styledSpans++;
                            stage = ReplyStage.FindSpanText;
                            return;
                        }
                        if (stage != ReplyStage.FindFirstEnd) { break; }
                        if (sharedRangeReplies)
                        {
                            var last = earlierRangeReplyCount + 1;
                            if (!Closes(xml, comments, RangeOpeningAt(0)))
                            {
                                if (!Closes(xml, comments, RangeOpeningAt(last))) { break; }
                                reversedRangeEnds = true;
                            }
                            rangeEndsRead = 1;
                            stage = ReplyStage.FindRangeEnd;
                            return;
                        }
                        var closesRoot = Closes(xml, comments, parent);
                        if (CanUseUnsharedEdges && (!cellThread && closesRoot || Closes(xml, comments, reply)))
                        {
                            pendingRangeEnd = closesRoot ? reply : parent;
                        }
                        else if (mixedRangeResolution && splitRangeStarts && rangeStartsWithRoot && CanUseContainedEdges
                            && Closes(xml, comments, reply))
                        {
                            pendingRangeEnd = parent;
                        }
                        else if (cellThread && splitRangeStarts
                            || !(cellThread && !rangeStartsWithRoot ? Closes(xml, comments, reply) : closesRoot)) { break; }
                        stage = ReplyStage.FindSecondEnd;
                        return;
                    case ReplyStage.FindSecondEnd:
                        if (pendingRangeEnd is not null && IsUnsharedText(reader)
                            && (!splitRangeStarts || rangeStartsWithRoot && ReferenceEquals(pendingRangeEnd, parent)))
                        {
                            stage = ReplyStage.FindEndAfterUnsharedText;
                            return;
                        }
                        if (disjointRangeReplies) { break; }
                        if (splitRangeStarts)
                        {
                            if (!cellThread && !mixedRangeResolution && Closes(xml, comments, pendingRangeEnd))
                            { PlanRangeReplies(comments, UniformThreadLayout); }
                            break;
                        }
                        if (!mixedRangeResolution && (cellThread || !rangeStartsWithRoot)
                            && Closes(xml, comments, cellThread && !rangeStartsWithRoot ? parent : reply))
                        { PlanRangeReplies(comments, UniformThreadLayout); }
                        break;
                    case ReplyStage.FindEndAfterUnsharedText:
                        if (reader.NodeType == XmlNodeType.Text) { return; }
                        if (Closes(xml, comments, pendingRangeEnd))
                        {
                            if (!mixedRangeResolution) { PlanRangeReplies(comments, UniformThreadLayout); }
                            else if (disjointRangeReplies && earlierRangeReplyCount == 1)
                            { PlanRangeReplies(comments, ThreadLayout.MixedContainedRange); }
                        }
                        else if (TryStartContainedSibling(xml, comments)) { return; }
                        break;
                    case ReplyStage.FindRangeEnd:
                        var lastIndex = earlierRangeReplyCount + 1;
                        var expected = RangeOpeningAt(reversedRangeEnds ? lastIndex - rangeEndsRead : rangeEndsRead);
                        if (!Closes(xml, comments, expected)) { break; }
                        if (rangeEndsRead < lastIndex) { rangeEndsRead++; return; }
                        if (!mixedRangeResolution || lastIndex == MixedBodyRangeReplies)
                        { PlanRangeReplies(comments, mixedRangeResolution ? ThreadLayout.MixedRange : UniformThreadLayout); }
                        break;
                }
                Reset();
            }
            else if (reader.NodeType == XmlNodeType.Element && stage is ReplyStage.ReplyBody or ReplyStage.ParentBody)
            {
                if (reader.Depth == depth + 1 && xml.Is(OdfPackage.Text, "p")
                    && xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null)
                { terminal = xml.ParagraphPosition; }
                else if (reader.Depth != depth + 1 || !IsMetadata(xml)) { Reset(); }
            }
        }

        private bool CanUseContainedEdges => !threadResolved
            && (!cellThread || rangeStartsWithRoot && splitRangeStarts)
            && (earlierRangeReplyCount == 0 || disjointRangeReplies);

        private bool CanUseUnsharedEdges => !mixedRangeResolution && CanUseContainedEdges;

        private bool ReadUnsharedPrefix(XmlPart xml)
        {
            var canStart = cellThread ? parent is not null && !threadResolved : CanUseUnsharedEdges;
            if (!canStart || !IsUnsharedText(xml.Reader)) { return false; }
            splitRangeStarts = true;
            return true;
        }

        private bool IsUnsharedText(XmlReader reader)
            => reader.NodeType == XmlNodeType.Text && (!cellThread || !string.IsNullOrWhiteSpace(reader.Value));

        private bool TryStartContainedSibling(XmlPart xml, DocumentComments comments)
        {
            var maximum = cellThread ? MaximumCellRangeReplies : MaximumBodyRangeReplies;
            if (earlierRangeReplyCount == maximum - 1 || !splitRangeStarts || !rangeStartsWithRoot
                || !ReferenceEquals(pendingRangeEnd, parent) || reply is not { } first
                || !xml.Is(OdfPackage.Office, "annotation")
                || comments.sources[xml.AnnotationPosition] is not { Name.Length: > 0, ParentName.Length: > 0 } sibling
                || sibling.ParentName != first.ParentName || !TryAnnotation(xml, reply: true, out var resolved)
                || cellThread && resolved
                || (mixedRangeResolution || resolved) && (earlierRangeReplyCount != 0 || mixedRangeResolution && resolved))
            { return false; }
            mixedRangeResolution |= resolved;
            disjointRangeReplies = true;
            earlierRangeReplies[earlierRangeReplyCount++] = new(first, terminal);
            reply = sibling;
            terminal = null;
            pendingRangeEnd = null;
            stage = ReplyStage.ReplyBody;
            return true;
        }

        private void PlanRangeReplies(DocumentComments comments, ThreadLayout layout)
        {
            if (reply is null || parent is null) { return; }
            parent.RangeThreadStartsWithRoot = rangeStartsWithRoot;
            parent.DisjointRangeReplies = disjointRangeReplies;
            parent.SeparatedCellReplies = cellThread && splitRangeStarts;
            var parentTerminal = rangeStartsWithRoot ? firstTerminal : terminal;
            for (var i = 0; i < earlierRangeReplyCount; i++)
            {
                var earlier = earlierRangeReplies[i];
                comments.PlanReply(earlier.Reply, parent, earlier.Terminal, parentTerminal, layout);
                earlier.Reply.NextRangeReply = i + 1 < earlierRangeReplyCount ? earlierRangeReplies[i + 1].Reply : reply;
            }
            comments.PlanReply(reply, parent, rangeStartsWithRoot ? terminal : firstTerminal, parentTerminal, layout);
        }

        private Source? RangeOpeningAt(int index)
        {
            if (rangeStartsWithRoot)
            {
                if (index == 0) { return parent; }
                index--;
            }
            if (index == earlierRangeReplyCount + 1) { return parent; }
            return index < earlierRangeReplyCount ? earlierRangeReplies[index].Reply : reply;
        }

        private bool TryStartRangeSibling(XmlPart xml, DocumentComments comments)
        {
            var maximum = cellThread ? MaximumCellRangeReplies : MaximumBodyRangeReplies;
            if (splitRangeStarts || earlierRangeReplyCount == maximum - 1 || reply is not { } previous
                || !xml.Is(OdfPackage.Office, "annotation")
                || comments.sources[xml.AnnotationPosition] is not { Name.Length: > 0, ParentName.Length: > 0 } sibling
                || sibling.ParentName != previous.ParentName || !TryThreadMember(xml, reply: true, range: true)) { return false; }
            earlierRangeReplies[earlierRangeReplyCount++] = new(previous, rangeStartsWithRoot ? terminal : firstTerminal);
            reply = sibling;
            terminal = null;
            stage = ReplyStage.ReplyBody;
            return true;
        }

        private ThreadLayout UniformThreadLayout => threadResolved ? ThreadLayout.Resolved : ThreadLayout.Open;

        private bool TryThreadMember(XmlPart xml, bool reply, bool range)
        {
            if (!TryAnnotation(xml, reply, out var resolved)) { return false; }
            if (resolved == threadResolved) { return true; }
            if (!range || cellThread) { return false; }
            mixedRangeResolution = true;
            return true;
        }

        private static bool Closes(XmlPart xml, DocumentComments comments, Source? annotation)
            => xml.Is(OdfPackage.Office, "annotation-end") && xml.Reader.IsEmptyElement
                && comments.ends.TryGetValue(xml.AnnotationPosition, out var ending) && ReferenceEquals(ending, annotation)
                && xml.FirstUnsupportedAttribute((OdfPackage.Office, "name")) is null;

        private void StartAnnotation(XmlPart xml, DocumentComments comments)
        {
            if (!xml.Is(OdfPackage.Office, "annotation")
                || comments.sources[xml.AnnotationPosition] is not { Name.Length: > 0 } candidate) { return; }
            if (candidate.ParentName == "" || !TryAnnotation(xml, candidate.ParentName is not null, out threadResolved)) { return; }
            if (candidate.ParentName is null) { parent = candidate; stage = ReplyStage.ParentBody; }
            else { reply = candidate; stage = ReplyStage.ReplyBody; }
        }

        private static bool TryAnnotation(XmlPart xml, bool reply, out bool resolved)
        {
            resolved = false;
            var resolution = xml.Reader.GetAttribute("resolved", WriterExtension);
            var display = xml.Reader.GetAttribute("display", OdfPackage.Office);
            return !xml.Reader.IsEmptyElement
                && (resolution is null || OdfLexical.TryBoolean(resolution.AsSpan().Trim(" \t\r\n"), out resolved))
                && (display is null || OdfLexical.TryBoolean(display.AsSpan().Trim(" \t\r\n"), out var visible) && !visible)
                && (reply ? xml.FirstUnsupportedAttribute((OdfPackage.Office, "name"), (OdfPackage.Office, "display"),
                              (WriterExtension, "resolved"), (WriterExtension, "parent-name"))
                    : xml.FirstUnsupportedAttribute((OdfPackage.Office, "name"), (OdfPackage.Office, "display"),
                        (WriterExtension, "resolved"))) is null;
        }

        private void Reset()
        {
            stage = ReplyStage.FindAnnotation;
            threadResolved = mixedRangeResolution = rangeStartsWithRoot = reversedRangeEnds = splitRangeStarts = false;
            inlineControls = 0;
            styledSpans = 0;
            rangeEndsRead = 0;
            parent = reply = pendingRangeEnd = null;
            disjointRangeReplies = false;
            terminal = firstTerminal = null;
            while (earlierRangeReplyCount > 0) { earlierRangeReplies[--earlierRangeReplyCount] = default; }
        }

        [InlineArray(MaximumBodyRangeReplies - 1)]
        private struct EarlierRangeReplies
        {
            private RangeReply item;
        }

        private readonly record struct RangeReply(Source Reply, XmlSourcePosition? Terminal);

        private enum ReplyStage
        {
            FindAnnotation, ReplyBody, FindParent, ParentBody, FindReply, FindText, FindTextAfterControl,
            FindSpanText, FindSpanEnd, FindFirstEnd, FindSecondEnd, FindEndAfterUnsharedText, FindRangeEnd
        }
    }

    public void PlanHistoricalAnchor(XmlSourcePosition paragraph, XmlSourcePosition start, XmlSourcePosition? end,
        XmlSourcePosition? secondStart, string? writerHelper, XmlSourcePosition? helperOwner, bool needsGetter, HistoricalStyle style)
    {
        var first = sources[start];
        Source? second = null;
        if (secondStart is { } next)
        {
            second = sources[next];
            if (!IsWriterAnnotationName(first.Name.AsSpan()) || !IsWriterAnnotationName(second.Name.AsSpan())
                || first.Name == second.Name) { return; }
        }
        Source? range = null;
        if (end is { } position && (!ends.TryGetValue(position, out range)
            || !(ReferenceEquals(range, first) || ReferenceEquals(range, second)))) { return; }
        if (writerHelper is not null && (range is null || range.Position != helperOwner
            || !IsWriterAnnotationName(range.Name.AsSpan()))) { return; }
        if (second is not null && range is not null && writerHelper is null) { return; }

        Admit(256 + (writerHelper?.Length ?? 0) * 8L + (second is null ? 0 : 256));
        if (range is not null)
        {
            range.HistoricalRange = true;
            range.WriterHelper = writerHelper;
        }
        (historicalAnchors ??= []).Add(paragraph, new(first, second, needsGetter, style));
    }

    public void PlanStyledHistoricalPoint(XmlSourcePosition paragraph, XmlSourcePosition annotation)
    {
        if (FindWriterPoint(annotation) is not { } point) { return; }
        Admit(256);
        (historicalAnchors ??= []).Add(paragraph, new(point, null, false, HistoricalStyle.StyledPoint));
    }

    public static bool IsWriterHelperName(ReadOnlySpan<char> name)
        => name.Length <= MaximumWriterHelperNameLength && name.EndsWith(WriterHelperSuffix, StringComparison.Ordinal)
            && IsWriterAnnotationName(name[..^WriterHelperSuffix.Length]);

    public void PlanCrossingStarts(XmlSourcePosition change, XmlSourcePosition start, XmlSourcePosition end,
        XmlSourcePosition? secondStart, XmlSourcePosition? secondEnd, bool requiresPartner, bool wrapped)
    {
        var first = PairedSource(start, end);
        if (first is null) { return; }
        Source? second = null;
        if (secondStart is { } innerStart && secondEnd is { } innerEnd)
        {
            second = PairedSource(innerStart, innerEnd);
            if (second is null) { return; }
        }
        Admit(256);
        (crossingStarts ??= []).Add(change, (first, second, requiresPartner, wrapped));

        Source? PairedSource(XmlSourcePosition from, XmlSourcePosition to)
        {
            var source = sources[from];
            return source.Eligible && IsWriterAnnotationName(source.Name.AsSpan())
                && ends.TryGetValue(to, out var paired) && ReferenceEquals(paired, source) ? source : null;
        }
    }

    public CrossingCommentStarts? StartCrossings(XmlSourcePosition change, WriterCrossingHelpers pair, XmlSourcePosition paragraph,
        DocumentRevisions revisions, DocumentLinks links)
    {
        if (crossingStarts is null || !crossingStarts.TryGetValue(change, out var planned)
            || planned.Wrapped && !pair.Styled
            || planned.RequiresPartner && !revisions.HasIndependentCrossingPair(paragraph, this, links)) { return null; }
        if (pair.Second is not { } secondHelper)
        {
            // Match historical points after discovery can rule out a later range end.
            if (pair.InteriorPoints.First is { } first)
            {
                var point = FindWriterPoint(first);
                if (point is null || pair.InteriorPoints.Second is { } next
                    && (FindWriterPoint(next) is not { } secondPoint || secondPoint.Name == point.Name)) { return null; }
            }
            return planned.Second is null && Matches(pair.First, planned.First)
                ? new CrossingCommentStarts(pair.First, Start(planned.First), null, 0, pair.InteriorPoints) : null;
        }
        if (planned.Second is not { } second) { return null; }
        var inLiveOrder = Matches(pair.First, planned.First) && Matches(secondHelper, second);
        if (!inLiveOrder && !(Matches(pair.First, second) && Matches(secondHelper, planned.First))) { return null; }
        var firstId = Start(planned.First);
        var secondId = Start(second);
        return inLiveOrder ? new(pair.First, firstId, secondHelper, secondId, default)
            : new(pair.First, secondId, secondHelper, firstId, default);

        int Start(Source source)
        {
            var id = NextId();
            pendingCrossings++;
            source.CrossingId = id;
            return id;
        }
    }

    public bool MatchesIndependentCrossing(XmlSourcePosition position, WriterCrossingHelpers? helpers)
        => helpers is { Second: null, InteriorPoints.First: null } pair && crossingStarts is not null
            && crossingStarts.TryGetValue(position, out var planned) && planned.RequiresPartner && planned.Second is null
            && (!planned.Wrapped || pair.Styled) && Matches(pair.First, planned.First);

    private static bool Matches(string helper, Source source)
        => helper.AsSpan(0, helper.Length - WriterHelperSuffix.Length).SequenceEqual(source.Name.AsSpan());

    private Source? FindWriterPoint(XmlSourcePosition position)
        => sources.TryGetValue(position, out var point) && !point.Range && IsWriterAnnotationName(point.Name.AsSpan()) ? point : null;

    private static bool IsWriterAnnotationName(ReadOnlySpan<char> name)
    {
        const string prefix = "__Annotation__";
        if (!name.StartsWith(prefix, StringComparison.Ordinal)) { return false; }
        var numbers = name[prefix.Length..];
        var separator = numbers.IndexOf('_');
        return separator > 0 && separator < numbers.Length - 1
            && numbers[..separator].IndexOfAnyExceptInRange('0', '9') < 0
            && numbers[(separator + 1)..].IndexOfAnyExceptInRange('0', '9') < 0;
    }

    public void PrepareHistoricalAnchors(DocumentLinks links)
    {
        if (historicalAnchors is null) { return; }
        var sourceNames = names.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var anchors in historicalAnchors.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var source = anchors.HelperOwner;
            if (source?.WriterHelper is not { } helper || links.HasWriterHelperUse(helper)) { continue; }
            // Writer consumes these helpers on import. A name still bound to an
            // annotation can change its start and has a different editing policy.
            source.IgnoreWriterHelper = !sourceNames.TryGetValue(helper.AsSpan(0, helper.Length - WriterHelperSuffix.Length), out _);
        }
    }

    private HistoricalAnchors? HistoricalAnchor(XmlSourcePosition paragraph)
        // Discovery can find a range end outside the deletion after it has seen a candidate point.
        => historicalAnchors is not null && historicalAnchors.TryGetValue(paragraph, out var anchor)
            && anchor.First.HistoricalAnchorQualified && anchor.Second is not { HistoricalAnchorQualified: false } ? anchor : null;

    public bool HasHistoricalAnchor(XmlSourcePosition paragraph, out bool needsGetter, out HistoricalStyle style)
    {
        var anchor = HistoricalAnchor(paragraph);
        needsGetter = anchor is { NeedsGetter: true };
        style = anchor?.Style ?? HistoricalStyle.Plain;
        return anchor.HasValue;
    }

    public bool IsHistoricalPointWithGetter(XmlSourcePosition paragraph, XmlSourcePosition annotation)
        => HistoricalAnchor(paragraph) is { NeedsGetter: true } anchor && anchor.First.Position == annotation;

    public bool IsHistoricalStart(XmlSourcePosition paragraph, XmlSourcePosition annotation)
        => HistoricalAnchor(paragraph) is { } anchor
            && (anchor.First.Position == annotation || anchor.Second?.Position == annotation);

    public bool IsStaleWriterHelper(XmlSourcePosition paragraph, string? name)
        => HistoricalAnchor(paragraph)?.HelperOwner is { IgnoreWriterHelper: true, WriterHelper: { } helper } && name == helper;

    public async Task<DocumentComment?> ReadAsync(XmlPart xml, bool suppress, bool historicalStart, bool allowResolved,
        bool allowThread, bool allowResolvedThread, bool allowLegacyMixedThread)
    {
        if (!sources.TryGetValue(xml.AnnotationPosition, out var source)) { context.Invalid("A source annotation identity was not indexed."); }
        if (!source.Eligible && !historicalStart)
        {
            context.Unsupported("Annotations outside the main text story have no qualified native comment anchor; the annotation is omitted.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return null;
        }
        DocumentComment? parent = null;
        var legacyThread = allowLegacyMixedThread && source.Layout == ThreadLayout.MixedRange;
        var thread = allowThread && (source.Layout == ThreadLayout.Open || allowResolvedThread || legacyThread) && (source.Range
            ? CanReadRangeThread()
            : open.Count == 0 && (source.ThreadReply is not null || source.ThreadParent is { } owner
                && occurrences.TryGetValue(owner.Position, out var roots) && roots.Count == 1
                && (parent = roots[0]).Metadata.TerminalParagraph.HasValue));
        if (thread && source.SeparatedCellReplies)
        {
            context.Unsupported("Word opens the replies in this table-cell thread as separate comments. The file retains their independent ranges and thread links for Writer.");
        }
        var metadata = source.Metadata;
        if (metadata is null)
        {
            metadata = await ReadMetadataAsync(xml, source, allowResolved || thread && source.Layout != ThreadLayout.Open, thread)
                .ConfigureAwait(false);
            source.Metadata = metadata;
        }
        else { await xml.SkipElementAsync().ConfigureAwait(false); }
        var range = source.Range;
        if (range && open.ContainsKey(source))
        {
            context.Unsupported("A repeated annotation range crosses its repeated source boundary; additional copies retain point comments.");
            range = false;
        }
        var crossing = source.CrossingId;
        var id = crossing ?? NextId();
        Admit(8192);
        if (crossing.HasValue) { source.CrossingId = null; pendingCrossings--; }
        var comment = new DocumentComment(id, source.Position, metadata, range, suppress, crossing.HasValue);
        if (thread)
        {
            UsesLegacyMixedThreadLayout |= legacyThread;
            if (parent is not null) { LinkReply(comment, parent); }
            else if (range && !source.RangeThreadStartsWithRoot)
            {
                for (var child = source.ThreadReply; child is not null; child = child.NextRangeReply)
                {
                    LinkReply(open[child], comment);
                }
            }
        }
        AnyExtensions |= metadata.Resolved;
        if (!occurrences.TryGetValue(source.Position, out var found)) { found = []; occurrences.Add(source.Position, found); }
        found.Add(comment);
        if (range) { open.Add(source, comment); }
        return comment;

        bool CanReadRangeThread()
        {
            if (source.ThreadParent is { } owner)
            {
                var rootsFirst = owner.RangeThreadStartsWithRoot;
                if (rootsFirst && !HasOpen(owner, out parent)) { return false; }
                if (owner.DisjointRangeReplies) { return open.Count == 1; }
                var expectedOpen = rootsFirst ? 1 : 0;
                for (var child = owner.ThreadReply; child is not null; child = child.NextRangeReply)
                {
                    if (ReferenceEquals(child, source)) { return open.Count == expectedOpen; }
                    if (!HasOpen(child, out var previous) || rootsFirst && previous?.ReplyParentId != parent?.Id) { return false; }
                    expectedOpen++;
                }
                return false;
            }

            if (source.ThreadReply is null) { return false; }
            if (source.RangeThreadStartsWithRoot) { return open.Count == 0; }
            if (open.Count != source.PlannedReplyCount) { return false; }
            for (var child = source.ThreadReply; child is not null; child = child.NextRangeReply)
            {
                if (!HasOpen(child, out _)) { return false; }
            }
            return true;
        }

        bool HasOpen(Source pending, out DocumentComment? occurrence)
            => open.TryGetValue(pending, out occurrence) && occurrence.Metadata.TerminalParagraph.HasValue;
    }

    private void LinkReply(DocumentComment reply, DocumentComment parent)
    {
        reply.ReplyParentId = parent.Id;
        parent.ThreadRoot = true;
        AnyExtensions = true;
    }

    public DocumentComment? End(XmlPart xml, bool groupedDeletion)
    {
        if (!ends.TryGetValue(xml.AnnotationPosition, out var source) || (!source.Eligible && !(groupedDeletion && source.HistoricalRange)))
        { return null; }
        if (open.Remove(source, out var comment)) { return comment; }
        context.Unsupported("A repeated annotation end has no expanded start; the first completed range is retained.");
        return null;
    }

    public void FinishBody()
    {
        if (open.Count != 0 || pendingCrossings != 0)
        { context.Invalid("A converted annotation range has no matching end in its text story."); }
    }

    private int NextId()
    {
        if (count == int.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Native comment identities are exhausted."); }
        return count++;
    }

    public static bool IsMetadata(XmlPart xml)
        => xml.Reader.NamespaceURI == Dc && xml.Reader.LocalName is "creator" or "date"
            || xml.Reader.NamespaceURI == Meta && xml.Reader.LocalName is "creator-initials" or "date-string";

    private async Task<CommentMetadata> ReadMetadataAsync(XmlPart xml, Source source, bool allowResolved, bool thread)
    {
        var mapped = thread && source.ThreadParent is not null
            ? xml.CheckAttributes((OdfPackage.Office, "name"), (OdfPackage.Office, "display"), (WriterExtension, "resolved"), (WriterExtension, "parent-name"))
            : xml.CheckAttributes((OdfPackage.Office, "name"), (OdfPackage.Office, "display"), (WriterExtension, "resolved"));
        var resolved = false;
        if (xml.Reader.GetAttribute("resolved", WriterExtension) is { } authored &&
            !OdfLexical.TryBoolean(authored.AsSpan().Trim(" \t\r\n"), out resolved))
        { context.Invalid("The annotation resolved flag is not an ODF boolean."); }
        var plain = resolved && allowResolved && mapped && (source.Name is null ||
            !source.DuplicateName && names.TryGetValue(source.Name, out var owner) && ReferenceEquals(owner, source));
        XmlSourcePosition? terminal = null;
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
                        date = DocumentAttribution.Date(date, context);
                    }
                    else
                    {
                        if (dateCaption) { Duplicate(); }
                        dateCaption = true;
                        context.Unsupported("An annotation's authored date display string has no native comment field and is omitted; its typed date is retained.");
                    }
                }
                else if (plain && xml.Is(OdfPackage.Text, "p") && xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null)
                {
                    terminal = xml.ParagraphPosition;
                    plain = await ReadPlainParagraphAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    plain = false;
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Annotation text requires a paragraph or list."); }
            }
        }
        if (resolved && (!plain || terminal is null))
        { context.Unsupported("This resolved annotation has no qualified native resolved-state mapping; the comment remains open."); }
        return new(author ?? "", initials, date, thread ? source.ThreadParagraph : plain ? terminal : null, plain && terminal.HasValue);
        void Duplicate() => context.Invalid("Annotation metadata is duplicated.");
    }

    private static async ValueTask<bool> ReadPlainParagraphAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return true; }
        var depth = xml.Reader.Depth;
        var plain = true;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return plain; }
            if (xml.Reader.NodeType == XmlNodeType.Element) { plain = false; await xml.SkipElementAsync().ConfigureAwait(false); }
        }
        return false;
    }

    private Task<string> TextAsync(XmlPart xml, bool trim, bool retain, int limit)
        => DocumentAttribution.ReadTextAsync(xml, budget, context, trim, retain, limit, Admit);

    private void Admit(long amount) { var next = checked(bytes + amount); context.Grow(memory, next); bytes = next; }
    public void Dispose() => memory.Dispose();

    public enum HistoricalStyle { Plain, StyledPoint, StyledRange }

    private readonly record struct HistoricalAnchors(Source First, Source? Second, bool NeedsGetter, HistoricalStyle Style)
    {
        public Source? HelperOwner => First.WriterHelper is not null ? First : Second;
    }

    private enum ThreadLayout { Open, Resolved, MixedRange, MixedContainedRange }

    private sealed class Source(XmlSourcePosition position, int story, bool eligible, string? name)
    {
        public XmlSourcePosition Position { get; } = position;
        public int Story { get; } = story;
        public string? Name { get; } = name;
        public string? ParentName { get; init; }
        public Source? ThreadParent { get; set; }
        public Source? ThreadReply { get; set; }
        public Source? NextRangeReply { get; set; }
        public int PlannedReplyCount { get; set; }
        public ThreadLayout Layout { get; set; }
        public bool RangeThreadStartsWithRoot { get; set; }
        public bool DisjointRangeReplies { get; set; }
        public bool SeparatedCellReplies { get; set; }
        public XmlSourcePosition? ThreadParagraph { get; set; }
        public int ReplyClaims { get; set; }
        public bool Eligible { get; set; } = eligible;
        public bool DuplicateName { get; set; }
        public bool Range { get; set; }
        public bool HistoricalRange { get; set; }
        public bool HistoricalAnchorQualified => Range == HistoricalRange && (WriterHelper is null || IgnoreWriterHelper);
        public string? WriterHelper { get; set; }
        public bool IgnoreWriterHelper { get; set; }
        public int? CrossingId { get; set; }
        public CommentMetadata? Metadata { get; set; }
    }
}
