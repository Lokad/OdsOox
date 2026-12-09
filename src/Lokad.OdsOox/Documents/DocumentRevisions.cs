using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record RevisionAttribution(string Author, string Date);
internal enum WrappedLinkDeletion { None, EntireLink, Interior }
internal enum InlineDeletionSupport { None, Supported, TwoNamedSpans, MixedLinkRuns, LinkWithInlineControl, CellHistoryWithNamedPaint, TouchingNoteBookmarks }
internal readonly record struct WordRunHistory(WordRevision Revision, WordRunFormat Font, string Style, bool ComplexScript)
{
    public bool StyleOnly { get; init; }
}
internal sealed class RevisionSource(string name, string kind, RevisionAttribution? attribution)
{
    public string Name { get; } = name;
    public string Kind { get; } = kind;
    public RevisionAttribution? Attribution { get; } = attribution;
    public DeletedParagraphs? Deletion { get; set; }
    public RevisionAttribution? PriorInsertion { get; set; }
    public bool DirectCellPriorInsertion { get; set; }
    public bool KeepsCellHistoryPaint { get; set; }
    public InlineDeletionSupport StandaloneNoteBookmark { get; set; }
    public InlineDeletionSupport WrappedBody { get; set; }
    public RevisionSource? PriorFormatting { get; set; }
    public bool StyleOnlyHistory { get; set; }
    public int PointUses { get; set; }
    public XmlSourcePosition? NumberedAnchor { get; set; }
    public (WordRunFormat Font, string Style)? PreviousFormatting { get; init; }
    public bool Moved { get; init; }
    public bool Used { get; set; }
    public bool Produced { get; set; }
}

internal sealed record DeletedParagraphs(OdtSourceSnapshot Source, int Count, bool PlainTableCell, DeletedNumberedItem? NumberedItem)
{
    public StyledDeletionInterior? StyledInterior { get; init; }
    public HistoricalNoteKinds HistoricalNotes { get; init; }
}

internal readonly record struct StyledDeletionInterior(TextStyleDefinition Paragraph, TextStyleDefinition Join, TextStyleDefinition? SecondParagraph)
{
    public bool ExtendedSideIndents { get; init; }

    public static bool KeepsNamedTrailingIndent(TextStyleDefinition style, WordStyleFormat historical, WordStyleFormat live)
        => historical.Paragraph.Right is > 0 && live.Paragraph.Right is null or 0
            && style.Patch.Paragraph.Right == historical.Paragraph.Right
            && historical with { Paragraph = historical.Paragraph with { Right = live.Paragraph.Right } } == live;

    public static bool KeepsNamedSideIndents(TextStyleDefinition style, WordStyleFormat historical, WordStyleFormat live)
    {
        var paragraph = historical.Paragraph;
        if (paragraph.Left == live.Paragraph.Left) { return KeepsNamedTrailingIndent(style, historical, live); }
        if (paragraph.Left is not > 0 || live.Paragraph.Left is not (null or 0)
            || paragraph.Direction == ParagraphDirection.RightToLeft || style.Patch.Paragraph.Left != paragraph.Left)
        { return false; }
        var sameLeadingIndent = historical with { Paragraph = paragraph with { Left = live.Paragraph.Left } };
        return sameLeadingIndent == live || KeepsNamedTrailingIndent(style, sameLeadingIndent, live);
    }
}
internal sealed record DeletedNumberedItem(string ListStyle, string? ParagraphStyle, int? Restart);
internal sealed record TerminalDeletion(XmlSourcePosition Previous, RevisionSource? Next);

internal readonly record struct WordRevision(int Id, bool Deletion, RevisionAttribution Attribution)
{
    public bool Moved { get; init; }
    private string MoveElement => Deletion ? "moveFrom" : "moveTo";

    public Task StartAsync(XmlWriter writer) => StartAsync(writer, Moved ? MoveElement : Deletion ? "del" : "ins");
    public async Task StartMoveRangeAsync(XmlWriter writer)
    {
        await StartAsync(writer, MoveElement + "RangeStart").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "name", "move1").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
    public async Task EndMoveRangeAsync(XmlWriter writer)
    {
        await DocxWriter.Start(writer, MoveElement + "RangeEnd").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "id", Id.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    public async Task StartAsync(XmlWriter writer, string element)
    {
        await DocxWriter.Start(writer, element).ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "id", Id.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "author", Attribution.Author).ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "date", Attribution.Date).ConfigureAwait(false);
    }
    public async Task EmptyAsync(XmlWriter writer)
    { await StartAsync(writer).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false); }
}

// Uses the existing identity pass to plan paragraph marks. Native run fragments receive
// fresh IDs; source definitions and active memberships retain their shared attribution.
internal sealed partial class DocumentRevisions(IMemoryBudget budget, ConversionContext context, DocumentRevisions? document) : IDisposable
{
    private const string UnsupportedDeletedBlock = "This deleted block structure has no qualified native history mapping; the deletion body is omitted.";
    private const string Xml = "http://www.w3.org/XML/1998/namespace";
    private const string WriterExtension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<string, (string Name, PointScope PointScope, WrappedDeletion? Wrapped)> aliases = new(StringComparer.Ordinal);
    private Dictionary<XmlSourcePosition, (RevisionSource Source, WrappedLinkDeletion Extent)>? wrappedDeletions;
    private readonly Dictionary<string, RevisionSource> definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<int, SourceStory> sourceStories = [];
    private readonly Dictionary<XmlSourcePosition, string[]> paragraphMarks = [];
    private readonly Dictionary<XmlSourcePosition, List<(XmlSourcePosition Position, string Name)>> deletionAnchors = [];
    private readonly Dictionary<XmlSourcePosition, TableRowPlan> tableRowPlans = [];
    private readonly Dictionary<XmlSourcePosition, NumberedDeletionPoint> numberedPoints = [];
    private int numberedParagraphDepth = -1;
    private XmlSourcePosition numberedParagraph;
    private NumberedDeletionPoint? numberedPoint;
    private bool numberedText;
    private readonly HashSet<string> tableRowCellNames = new(StringComparer.Ordinal);
    private readonly Dictionary<XmlSourcePosition, RevisionSource> deletionMarks = [];
    private readonly Dictionary<XmlSourcePosition, string> mixedDeletions = [];
    private readonly List<TerminalBatch> terminalBatches = [];
    private readonly Dictionary<XmlSourcePosition, RevisionSource> terminalBeforeMarks = [];
    private readonly Dictionary<XmlSourcePosition, TerminalDeletion> terminalDeletions = [];
    private readonly HashSet<XmlSourcePosition> omittedTerminals = [];
    private readonly List<OdtSourceSnapshot> deletedBodies = [];
    private readonly LinkedList<RevisionSource> active = [];
    private readonly Dictionary<RevisionSource, LinkedListNode<RevisionSource>> activeNodes = [];
    private int activeCapacity;
    private readonly HashSet<string> structural = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (bool Eligible, int Uses)> inlineFormatting = new(StringComparer.Ordinal);
    private readonly HashSet<string> formattingBeforeDeletion = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Left, string Right)> adjacentFormatting = new(StringComparer.Ordinal);
    private string? precedingFormat;
    private (string Deletion, string Left)? pendingFormattedDeletion;
    private long bytes;
    private int nextId;
    private bool observed;
    private bool contentSeen;
    private int declarationDepth;
    private int declarationStory;
    private bool inDeclarations;
    private string? indexedRegion;
    private bool read;
    public bool? TrackChanges { get; private set; }
    public bool HasDeclarations => read;
    public IEnumerable<RevisionSource> Active => active;
    public int ActiveCount => active.Count;
    public bool HasInsertions { get; private set; }

    public TableRowScan ScanRows(DocumentTableStyles tables) => new(this, tables, budget, context);

    public WordRevision? TableRowRevision(XmlSourcePosition position, int columnCount)
    {
        if (!read || !tableRowPlans.TryGetValue(position, out var plan) || plan.Cells.Length != columnCount) { return null; }
        using var scratch = context.Reserve(budget, 4096);
        var changes = new HashSet<RevisionSource>();
        RevisionSource? first = null;
        foreach (var cell in plan.Cells)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            RevisionSource change;
            if (plan.Deletion)
            {
                var (anchor, name) = deletionAnchors[cell.Paragraph][0];
                change = MarkerDefinition(name, "change");
                if (OmittedDeletion(anchor) || change.Deletion is not { PlainTableCell: true }) { return null; }
            }
            else if (cell.Insertion is { } name)
            {
                change = MarkerDefinition(name, "change-start");
                if (change.Kind != "insertion" || structural.Contains(name)) { return null; }
            }
            else { continue; }
            if (!changes.Add(change) || first is not null && first.Attribution != change.Attribution) { return null; }
            first ??= change;
        }
        return first is null ? null : Next(first);
    }

    private void RecordTableRow(XmlSourcePosition position, ReadOnlySpan<TableRowCell> cells, bool deletion)
    {
        if (deletion)
        {
            foreach (var cell in cells)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!deletionAnchors.TryGetValue(cell.Paragraph, out var anchors) || anchors.Count != 1) { return; }
            }
        }
        Admit(2048 + cells.Length * 32L);
        tableRowPlans.Add(position, new(cells.ToArray(), deletion));
        if (!deletion) { return; }
        foreach (var cell in cells)
        {
            var name = deletionAnchors[cell.Paragraph][0].Name;
            if (!tableRowCellNames.Contains(name)) { Admit(256); tableRowCellNames.Add(name); }
        }
    }

    private sealed record TableRowPlan(TableRowCell[] Cells, bool Deletion);
    private readonly record struct TableRowCell(XmlSourcePosition Paragraph, string? Insertion);

    // The existing body scan sees the original positions even in tables with collapsed borders.
    // The insertion carrier is Writer's tracked U+200D in the first ordinary cell paragraph.
    internal sealed class TableRowScan(DocumentRevisions owner, DocumentTableStyles tables, IMemoryBudget budget,
        ConversionContext context) : IDisposable
    {
        private readonly IMemoryReservation memory = context.Reserve(budget, 4096);
        private readonly TableRowCell[] cells = new TableRowCell[63];
        private XmlSourcePosition position;
        private XmlSourcePosition paragraph;
        private string? insertion;
        private int depth = -1;
        private int cellCount;
        private CellStage stage;
        private bool deletion;
        private bool hasInsertedText;
        private int joiners;
        private char lastCharacter;
        private bool valid;

        public void Begin(XmlPart xml, int story)
        {
            var reader = xml.Reader;
            if (depth >= 0 || reader.IsEmptyElement || !owner.observed
                || owner.sourceStories.TryGetValue(story, out var state) && state.Active.Count != 0
                || !OdtTableReader.HasSingleExtent(reader, "number-rows-repeated")
                || tables.Find(DocumentTableFamily.Row, reader.GetAttribute("style-name", OdfPackage.Table)).TextChangesOnly != false)
            { return; }
            position = xml.Position; depth = reader.Depth;
            cellCount = 0; valid = true;
        }

        public async ValueTask ObserveAsync(XmlPart xml)
        {
            if (depth < 0) { return; }
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                if (valid && cellCount != 0) { owner.RecordTableRow(position, cells.AsSpan(0, cellCount), deletion); }
                depth = -1;
                return;
            }
            if (!valid) { return; }
            var childDepth = reader.Depth - depth;
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (childDepth == 1 && xml.Is(OdfPackage.Table, "table-cell") && !reader.IsEmptyElement && cellCount < cells.Length
                    && OdtTableReader.HasSingleExtent(reader, "number-columns-repeated") && OdtTableReader.HasSingleExtent(reader, "number-columns-spanned")
                    && OdtTableReader.HasSingleExtent(reader, "number-rows-spanned"))
                {
                    stage = CellStage.BeforeParagraph; insertion = null;
                    joiners = 0; lastCharacter = default; hasInsertedText = false;
                }
                else if (childDepth == 2 && stage == CellStage.BeforeParagraph && xml.Is(OdfPackage.Text, "p"))
                { paragraph = xml.ParagraphPosition; stage = CellStage.Paragraph; }
                else if (childDepth == 3 && stage == CellStage.Paragraph && xml.Is(OdfPackage.Text, "change"))
                { stage = CellStage.Deleted; }
                else if (childDepth == 3 && stage == CellStage.Paragraph && xml.Is(OdfPackage.Text, "change-start"))
                {
                    stage = CellStage.Inserting;
                    insertion = owner.ResolveName(reader.GetAttribute("change-id", OdfPackage.Text));
                }
                else if (childDepth == 3 && stage == CellStage.Inserting && xml.Is(OdfPackage.Text, "change-end")
                    && hasInsertedText && insertion == owner.ResolveName(reader.GetAttribute("change-id", OdfPackage.Text)))
                { stage = CellStage.Inserted; }
                else { valid = false; }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && childDepth == 1)
            { CloseCell(); }
            else if (childDepth == 3 && stage == CellStage.Inserting
                && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                {
                    var text = xml.TextChunk(count);
                    hasInsertedText |= text.IndexOfAnyExcept(" \t\r\n") >= 0;
                    if (cellCount == 0)
                    {
                        joiners = Math.Min(2, joiners + text.Count('\u200d'));
                        lastCharacter = text[^1];
                    }
                }
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { valid = false; }
        }

        private void CloseCell()
        {
            if (cellCount == 0)
            {
                deletion = stage == CellStage.Deleted;
                valid = deletion || stage == CellStage.Inserted && joiners == 1 && lastCharacter == '\u200d';
            }
            else { valid = deletion ? stage == CellStage.Deleted : stage is CellStage.Paragraph or CellStage.Inserted; }
            if (valid) { cells[cellCount++] = new(paragraph, insertion); }
        }

        private enum CellStage { BeforeParagraph, Paragraph, Deleted, Inserting, Inserted }

        public void Dispose() => memory.Dispose();
    }

    // A native paragraph-mark deletion can recover this whole item only at the
    // beginning of the surviving item. The identity pass already sees every node.
    public void ObserveNumberedPoint(XmlPart xml, bool candidateParagraph)
    {
        if (!observed) { return; }
        var reader = xml.Reader;
        if (candidateParagraph && !reader.IsEmptyElement && xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null)
        {
            numberedParagraphDepth = reader.Depth;
            numberedParagraph = xml.ParagraphPosition;
            numberedPoint = null;
            numberedText = false;
        }
        else if (numberedParagraphDepth >= 0)
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == numberedParagraphDepth)
            {
                if (numberedText && numberedPoint is { } point)
                {
                    Admit(512);
                    numberedPoints.Add(numberedParagraph, point);
                }
                numberedParagraphDepth = -1;
            }
            else if (numberedPoint is null && reader.Depth == numberedParagraphDepth + 1 && xml.Is(OdfPackage.Text, "change"))
            {
                numberedPoint = new(xml.Position, ResolveName(reader.GetAttribute("change-id", OdfPackage.Text)));
            }
            else if (numberedPoint is not null && reader.Depth == numberedParagraphDepth + 1
                && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            {
                numberedText = true;
            }
            else if (reader.NodeType != XmlNodeType.EndElement)
            {
                numberedParagraphDepth = -1;
            }
        }
    }

    public RevisionSource? BindNumberedDeletion(XmlSourcePosition paragraph, string listStyle, string? paragraphStyle)
    {
        if (!numberedPoints.TryGetValue(paragraph, out var point) || OmittedDeletion(point.Position)
            || !definitions.TryGetValue(point.Name, out var source) || source.PointUses != 1
            || source.Deletion?.NumberedItem is not { } item || item.ListStyle != listStyle || item.ParagraphStyle != paragraphStyle)
        { return null; }
        source.NumberedAnchor = point.Position;
        return source;
    }

    private readonly record struct NumberedDeletionPoint(XmlSourcePosition Position, string Name)
    {
        public int HistoricalCount { get; init; }
        public int? HistoricalBoundaryStart { get; init; }
        public bool HistoricalContinuation { get; init; }
    }

    public void Observe(XmlPart xml, int story, bool declarations, bool paragraph, bool marker, PointScope paragraphScope, bool wrappedLinkPoint)
    {
        var reader = xml.Reader;
        if (declarations)
        {
            if (observed || contentSeen) { context.Invalid("Tracked change definitions are duplicated or follow their text."); }
            observed = true; declarationDepth = reader.Depth; declarationStory = story; inDeclarations = !reader.IsEmptyElement;
        }
        if (paragraph) { contentSeen = true; }
        if (!observed) { return; }
        if (xml.Is(OdfPackage.Text, "changed-region") && reader.Depth == declarationDepth + 1)
        {
            var modern = reader.GetAttribute("id", Xml); var legacy = reader.GetAttribute("id", OdfPackage.Text);
            var name = Identity(modern ?? legacy);
            Admit(4096 + (name.Length + (long)(legacy?.Length ?? 0)) * 8);
            if (!aliases.TryAdd(name, (name, PointScope.None, null))) { context.Invalid("A changed-region identity is duplicated."); }
            if (legacy is not null && legacy != name && !aliases.TryAdd(Identity(legacy), (name, PointScope.None, null))) { context.Invalid("A legacy change identity is ambiguous."); }
            indexedRegion = name;
        }
        else if (reader.Depth == declarationDepth + 2 && indexedRegion is { } region
            && xml.Is(OdfPackage.Text, "format-change") && reader.GetAttribute("style-name", WriterExtension) is not null)
        {
            Admit(256);
            inlineFormatting.TryAdd(region, (true, 0));
        }
        if (paragraph)
        {
            // A following paragraph supplies the natural join for preceding deleted blocks.
            var state = Story(story); state.PendingBlocks.Clear();
            state.Paragraph = xml.ParagraphPosition; state.Depth = reader.Depth;
            state.ParagraphScope = paragraphScope;
            if (reader.IsEmptyElement) { EndParagraph(story, reader.Depth); }
        }
        if (inDeclarations && reader.Depth == declarationDepth + 4 && indexedRegion is { } moveRegion
            && xml.Is(WriterExtension, "move-id"))
        { ObserveMoveMetadata(moveRegion); }
        if (inDeclarations && reader.Depth == declarationDepth + 2 && indexedRegion is { } deletionRegion
            && xml.Is(OdfPackage.Text, "deletion") && inlineFormatting.ContainsKey(deletionRegion)
            && !formattingBeforeDeletion.Contains(deletionRegion))
        {
            Admit(256);
            formattingBeforeDeletion.Add(deletionRegion);
        }
        if (!marker) { return; }
        if (reader.NamespaceURI != OdfPackage.Text || reader.LocalName is not ("change" or "change-start" or "change-end"))
        {
            if (reader.NamespaceURI != OdfPackage.Text || reader.LocalName is not
                ("span" or "a" or "s" or "tab" or "line-break" or "bookmark" or "bookmark-start" or "bookmark-end"))
            { ObserveFormattingBoundary(story); }
            return;
        }
        var id = ResolveName(reader.GetAttribute("change-id", OdfPackage.Text)); var current = Story(story);
        if (reader.LocalName == "change")
        {
            // Track marker scope on the canonical entry, even when the point uses a legacy alias.
            var scope = aliases[id].PointScope;
            if (scope != PointScope.Other)
            {
                var eligible = scope == PointScope.None && current.Active.Count == 0;
                var currentScope = current.ParagraphScope;
                scope = eligible && currentScope != PointScope.None && reader.Depth == current.Depth + 1 ? currentScope
                    : eligible && currentScope is PointScope.StyledParagraph or PointScope.StyledNoteParagraph
                        && wrappedLinkPoint && reader.Depth == current.Depth + 2 ? PointScope.WrappedLink : PointScope.Other;
                aliases[id] = (id, scope, null);
            }
            EndFormattingScope(current);
            if (inlineFormatting.TryGetValue(id, out var format) && !formattingBeforeDeletion.Contains(id))
            { inlineFormatting[id] = (false, format.Uses); }
            if (current.Active.Count != 0) { Admit(2048); mixedDeletions.Add(xml.Position, id); }
            if (current.Depth >= 0)
            {
                if (!deletionAnchors.TryGetValue(current.Paragraph, out var anchors))
                { Admit(4096); anchors = []; deletionAnchors.Add(current.Paragraph, anchors); }
                Admit(256); anchors.Add((xml.Position, id));
            }
            else
            {
                if (current.PendingBlocks.Count == current.PendingBlocks.Capacity)
                {
                    var capacity = current.PendingBlocks.Capacity == 0 ? 4 : checked(current.PendingBlocks.Capacity * 2);
                    Admit((capacity - current.PendingBlocks.Capacity) * 128L); current.PendingBlocks.Capacity = capacity;
                }
                current.PendingBlocks.Add((xml.Position, id));
            }
        }
        else if (reader.LocalName == "change-start")
        {
            if (current.Open.ContainsKey(id)) { context.Invalid("A change range starts while the same source change is already open."); }
            EndFormattingScope(current);
            if (inlineFormatting.TryGetValue(id, out var format) && format.Eligible)
            {
                var eligible = current.Depth >= 0 && current.Active.Count == 0;
                inlineFormatting[id] = (eligible, checked(format.Uses + 1));
                if (eligible) { current.Formatting = id; }
            }
            if (current.Active.Count == current.Capacity)
            {
                var capacity = current.Capacity == 0 ? 4 : checked(current.Capacity * 2);
                Admit((capacity - current.Capacity) * 256L); current.Capacity = capacity;
            }
            current.Open.Add(id, current.Active.AddLast(id));
        }
        else if (current.Open.Remove(id, out var node))
        {
            current.Active.Remove(node);
            if (current.Formatting == id) { current.Formatting = null; }
        }
        else { context.Invalid("A change range end has no start in its text story."); }
    }

    public void ObserveAdjacentFormatting(XmlPart xml, bool directBodyChild)
    {
        if (formattingBeforeDeletion.Count == 0) { return; }
        var left = precedingFormat;
        var pending = pendingFormattedDeletion;
        precedingFormat = null;
        pendingFormattedDeletion = null;
        if (!directBodyChild || xml.Reader.NodeType != XmlNodeType.Element || !xml.Reader.IsEmptyElement
            || xml.Reader.NamespaceURI != OdfPackage.Text) { return; }

        switch (xml.Reader.LocalName)
        {
            case "change-end":
                var end = ResolveName(xml.Reader.GetAttribute("change-id", OdfPackage.Text));
                if (inlineFormatting.TryGetValue(end, out var format) && format.Eligible) { precedingFormat = end; }
                break;
            case "change" when left is not null:
                var point = ResolveName(xml.Reader.GetAttribute("change-id", OdfPackage.Text));
                if (formattingBeforeDeletion.Contains(point)) { pendingFormattedDeletion = (point, left); }
                break;
            case "change-start" when pending is { } stack:
                var start = ResolveName(xml.Reader.GetAttribute("change-id", OdfPackage.Text));
                if (inlineFormatting.TryGetValue(start, out var following) && following.Eligible
                    && !adjacentFormatting.ContainsKey(stack.Deletion))
                {
                    Admit(256);
                    adjacentFormatting.Add(stack.Deletion, (stack.Left, start));
                }
                break;
        }
    }

    public void EndParagraph(int story, int depth)
    {
        if (depth == declarationDepth) { inDeclarations = false; }
        if (!sourceStories.TryGetValue(story, out var state) || state.Depth != depth) { return; }
        EndFormattingScope(state);
        if (state.Active.Count != 0)
        {
            Admit(2048 + state.Active.Count * 32L);
            paragraphMarks.Add(state.Paragraph, state.Active.ToArray());
        }
        state.Depth = -1;
        state.Previous = state.Paragraph;
    }

    public void Prepare()
    {
        foreach (var state in sourceStories.Values)
        { context.CancellationToken.ThrowIfCancellationRequested(); FlushTerminal(state); if (state.Active.Count != 0) { context.Invalid("A tracked range crosses independent text stories or has no end."); } }
    }

    public void ObserveStructure(int story)
    {
        if (!sourceStories.TryGetValue(story, out var state)) { return; }
        EndFormattingScope(state);
        foreach (var name in state.Active)
        { context.CancellationToken.ThrowIfCancellationRequested(); if (structural.Add(name)) { Admit(2048); } }
        FlushTerminal(state);
    }

    public void ObserveFormattingBoundary(int story)
    {
        if (inlineFormatting.Count != 0 && sourceStories.TryGetValue(story, out var state)) { EndFormattingScope(state); }
    }

    private void EndFormattingScope(SourceStory state)
    {
        if (state.Formatting is not { } range) { return; }
        inlineFormatting[range] = (false, inlineFormatting[range].Uses);
        state.Formatting = null;
    }

    private void FlushTerminal(SourceStory state)
    {
        if (state.PendingBlocks.Count != 0)
        {
            Admit(4096 + state.PendingBlocks.Count * 128L);
            terminalBatches.Add(new(state.Previous, state.PendingBlocks.ToArray())); state.PendingBlocks.Clear();
        }
        state.Previous = null;
    }

    public async Task ReadDefinitionsAsync(XmlPart xml, TextStyles styles, DocumentLinks links)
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
            if (xml.Is(OdfPackage.Text, "changed-region")) { await RegionAsync(xml, styles, links).ConfigureAwait(false); }
            else if (xml.Reader.NodeType == XmlNodeType.Element) { context.Unsupported("This tracked-change definition is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in tracked definitions."); }
        }
        foreach (var name in structural)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (definitions.TryGetValue(name, out var source) && source.Kind == "insertion")
            { context.Unsupported("Insertion tracking of table, cell or section structure has no qualified native mapping; text fragments alone are retained."); }
        }
        foreach (var (position, anchors) in deletionAnchors)
        {
            RevisionSource? next = null;
            for (var i = anchors.Count - 1; i >= 0; i--)
            {
                context.CancellationToken.ThrowIfCancellationRequested(); var anchor = anchors[i];
                if (next is not null) { Admit(2048); deletionMarks.Add(anchor.Position, next); }
                if (definitions.TryGetValue(anchor.Name, out var source) && source.Deletion is { } body)
                {
                    source.PointUses = checked(source.PointUses + 1);
                    if (body.NumberedItem is null && body.Count > 1 && !mixedDeletions.ContainsKey(anchor.Position)) { next = source; }
                }
            }
            if (next is not null) { Admit(2048); deletionMarks.Add(position, next); }
        }
        BindPriorFormatting();
        foreach (var name in mixedDeletions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (definitions.TryGetValue(name, out var source) && source.Deletion is not null)
            { context.Unsupported("A deletion overlapping an insertion has no qualified combined history mapping and is omitted."); }
        }
        foreach (var batch in terminalBatches)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            using var scratch = batch.Previous is not null ? context.Reserve(budget, checked(4096 + batch.Anchors.Count * 128L)) : null;
            var points = batch.Previous is not null ? new List<(XmlSourcePosition Position, string Name)>(batch.Anchors.Count) : null;
            foreach (var point in batch.Anchors)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (definitions.TryGetValue(point.Name, out var source) && source.Deletion is { } body)
                {
                    if (batch.Previous is not null || body.NumberedItem is null) { source.PointUses = checked(source.PointUses + 1); }
                    if (body.NumberedItem is null && !mixedDeletions.ContainsKey(point.Position)) { points?.Add(point); }
                }
            }
            if (batch.Previous is not { } previous || points is not { Count: > 0 }) { continue; }
            var inserted = false;
            if (paragraphMarks.TryGetValue(previous, out var marks))
            {
                foreach (var mark in marks)
                { context.CancellationToken.ThrowIfCancellationRequested(); if (definitions[mark].Kind == "insertion") { inserted = true; break; } }
            }
            if (inserted)
            {
                context.Unsupported("This terminal deletion shares an inserted paragraph mark; combined history is omitted.");
                foreach (var point in points) { Admit(2048); omittedTerminals.Add(point.Position); }
                continue;
            }
            // At an ending boundary keep the final paragraph mark, and let the
            // preceding current paragraph absorb the deleted blocks on acceptance.
            Admit(2048); terminalBeforeMarks.Add(previous, definitions[points[0].Name]);
            for (var i = 0; i < points.Count; i++)
            {
                Admit(2048); terminalDeletions.Add(points[i].Position, new(previous, i == points.Count - 1 ? null : definitions[points[i + 1].Name]));
            }
        }
    }

    private void BindPriorFormatting()
    {
        if (formattingBeforeDeletion.Count == 0) { return; }
        foreach (var (name, source) in definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (source.PriorFormatting is not { } prior) { continue; }
            if (source.PointUses == 1 && adjacentFormatting.TryGetValue(name, out var pair)
                && inlineFormatting[pair.Left].Uses == 1 && inlineFormatting[pair.Right].Uses == 1
                && definitions.TryGetValue(pair.Left, out var left) && Matches(left, prior)
                && definitions.TryGetValue(pair.Right, out var right) && Matches(right, prior))
            {
                // Writer joins the three reviews through a common style reference.
                // A full property snapshot on either neighbor changes pending color on resave.
                left.StyleOnlyHistory = true;
                prior.StyleOnlyHistory = true;
                right.StyleOnlyHistory = true;
            }
            else
            {
                source.PriorFormatting = null;
                context.Unsupported("Earlier formatting on this deletion has no qualified adjacent review ranges and is omitted.");
            }
        }

        static bool Matches(RevisionSource range, RevisionSource prior)
            => range.Attribution == prior.Attribution && range.PriorInsertion is null
                && range.PreviousFormatting is { } style && style.Style == prior.PreviousFormatting?.Style;
    }

    private async Task RegionAsync(XmlPart xml, TextStyles styles, DocumentLinks links)
    {
        var name = ResolveName(xml.Reader.GetAttribute("id", Xml) ?? xml.Reader.GetAttribute("id", OdfPackage.Text));
        xml.CheckAttributes((Xml, "id"), (OdfPackage.Text, "id"));
        RevisionSource? source = null; var depth = xml.Reader.Depth;
        var stacked = false;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    var kind = xml.Reader.NamespaceURI == OdfPackage.Text ? xml.Reader.LocalName : "unknown";
                    if (source is not null)
                    {
                        if (!stacked && kind == "deletion" && source.PreviousFormatting is not null && !IsMoved(name))
                        {
                            stacked = true;
                            var earlier = source;
                            source = await DeletionAsync(xml, name, styles).ConfigureAwait(false);
                            if (source.Deletion is { Count: 1, NumberedItem: null } styled
                                && await ReadInlineDeletionAsync(styled, InlineDeletionBody.StyledFormatting, links).ConfigureAwait(false)
                                    == InlineDeletionSupport.Supported)
                            { source.PriorFormatting = earlier; }
                            else { context.Unsupported("Earlier formatting on a deletion with nonplain or block content is omitted."); }
                            continue;
                        }
                        var formattedInsertion = source.PreviousFormatting is not null;
                        if (stacked || kind != "insertion" || !formattedInsertion && source is not { Kind: "deletion", Moved: false })
                        { context.Invalid("A changed region has multiple change definitions."); }
                        // Writer serializes the later change first, then the earlier insertion
                        // attribution. The original marker still belongs to the later change.
                        stacked = true;
                        xml.CheckAttributes();
                        var insertion = await InlineAttributionAsync(xml, false, false).ConfigureAwait(false);
                        var (_, scope, wrapped) = aliases[name];
                        if (formattedInsertion) { source.PriorInsertion = insertion; }
                        else if (source.Deletion is { Count: 1, NumberedItem: null } body && wrapped is { } candidate
                            && await ReadInlineDeletionAsync(body, InlineDeletionBody.WrappedLink, links, candidate.Link).ConfigureAwait(false)
                                is not InlineDeletionSupport.None and var support
                            && (support != InlineDeletionSupport.LinkWithInlineControl || candidate.Extent == WrappedLinkDeletion.Interior))
                        {
                            source.PriorInsertion = insertion;
                            source.WrappedBody = support;
                            Admit(512);
                            (wrappedDeletions ??= []).Add(candidate.Position, (source, candidate.Extent));
                        }
                        else if (source.Deletion is { Count: 1, NumberedItem: null } single
                            && await ReadInlineDeletionAsync(single, scope switch
                            {
                                PointScope.StyledParagraph => InlineDeletionBody.PlainOrStyled,
                                PointScope.StyledNoteParagraph => InlineDeletionBody.StyledNote,
                                PointScope.CellParagraph => InlineDeletionBody.CellParagraph,
                                _ => InlineDeletionBody.Plain,
                            }, links).ConfigureAwait(false)
                                is (InlineDeletionSupport.Supported or InlineDeletionSupport.CellHistoryWithNamedPaint) and var history)
                        {
                            source.PriorInsertion = insertion;
                            source.DirectCellPriorInsertion = scope == PointScope.CellParagraph;
                            source.KeepsCellHistoryPaint = history == InlineDeletionSupport.CellHistoryWithNamedPaint;
                        }
                        else { context.Unsupported("Earlier insertion history on a nonplain or block deletion is omitted."); }
                        continue;
                    }
                    if (kind == "insertion")
                    {
                        xml.CheckAttributes();
                        source = new(name, kind, await InlineAttributionAsync(xml, false, IsMoved(name)).ConfigureAwait(false)) { Moved = IsMoved(name) };
                    }
                    else if (kind == "deletion") { source = await DeletionAsync(xml, name, styles).ConfigureAwait(false); }
                    else if (kind == "format-change" && inlineFormatting.TryGetValue(name, out var format))
                    {
                        if (format.Eligible && xml.Reader.GetAttribute("style-name", WriterExtension) is { } previous
                            && styles.FindRevisionStyle(previous) is { } style)
                        {
                            xml.CheckAttributes((WriterExtension, "style-name"));
                            source = new(name, kind, await InlineAttributionAsync(xml, true, false).ConfigureAwait(false))
                            { PreviousFormatting = (styles.Format(style).Run, style.Id) };
                        }
                        else
                        {
                            if (!format.Eligible) { context.Unsupported("Formatting history outside a single ordinary text range has no qualified native mapping and is omitted."); }
                            source = new(name, kind, null);
                            await xml.SkipElementAsync().ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        context.Unsupported("This formatting history has no qualified native revision mapping and is omitted.");
                        source = new(name, kind, null); await xml.SkipElementAsync().ConfigureAwait(false);
                    }
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a changed region."); }
            }
        }
        if (source is null || !definitions.TryAdd(name, source)) { context.Invalid("A changed region is empty or duplicated."); }
        if (!stacked && !source.Moved && aliases[name].PointScope == PointScope.StyledNoteParagraph
            && source.Deletion is { Count: 1, NumberedItem: null } noteDeletion
            && noteDeletion.Source.Positions.Paragraphs is [var noteParagraph]
            && links.HasDeletedBookmarks(noteParagraph, out var needsGetters) && !needsGetters)
        {
            source.StandaloneNoteBookmark = await ReadInlineDeletionAsync(noteDeletion, InlineDeletionBody.NoteBookmark, links).ConfigureAwait(false);
        }
        HasInsertions |= source.Kind == "insertion" || source.PreviousFormatting is not null && source.PriorInsertion is not null;
    }

    public void CompleteWrappedDeletion(string change, XmlSourcePosition position, DocumentLinks.HistoryLink link, bool interior)
    {
        var name = ResolveName(change);
        if (aliases[name].PointScope != PointScope.WrappedLink) { return; }
        Admit(512 + ((long)(link.Href?.Length ?? 0) + (link.Style?.Length ?? 0) + (link.VisitedStyle?.Length ?? 0)) * 8);
        aliases[name] = (name, PointScope.WrappedLink,
            new(position, link, interior ? WrappedLinkDeletion.Interior : WrappedLinkDeletion.EntireLink));
    }

    public WrappedLinkDeletion WrappedDeletionAt(XmlSourcePosition position)
        => wrappedDeletions is not null && wrappedDeletions.TryGetValue(position, out var wrapped) && wrapped.Source.PointUses == 1
            ? wrapped.Extent : WrappedLinkDeletion.None;

    private async Task<RevisionSource> DeletionAsync(XmlPart xml, string name, TextStyles styles)
    {
        xml.CheckAttributes(); RevisionAttribution? attribution = null;
        Admit(2048); var snapshot = new OdtSourceSnapshot(budget, context); deletedBodies.Add(snapshot);
        await snapshot.CaptureAsync(xml, source => source.Is(OdfPackage.Office, "change-info") ? ReadAttributionAsync(source) : null).ConfigureAwait(false);
        if (attribution is null) { context.Invalid("A tracked deletion requires change attribution."); }
        var parsed = await ReadAsync().ConfigureAwait(false);
        if (parsed.Supported && parsed.Count == 0) { context.Unsupported("This deletion contains no reconstructible paragraph history and is omitted."); }
        var retain = parsed.Supported && parsed.Count != 0;
        if (!retain) { deletedBodies.RemoveAt(deletedBodies.Count - 1); snapshot.Dispose(); }
        var historicalNotes = retain && document is null && parsed.Count == 1 && snapshot.Positions.Notes.Count != 0
            ? await ReadSimpleHistoricalNotesAsync(snapshot).ConfigureAwait(false) : HistoricalNoteKinds.None;
        return new(name, "deletion", attribution)
        {
            Deletion = retain ? new(snapshot, parsed.Count, parsed.PlainTableCell, parsed.NumberedItem)
            {
                StyledInterior = parsed.StyledInterior,
                HistoricalNotes = historicalNotes
            } : null,
            Moved = IsMoved(name)
        };

        async Task ReadAttributionAsync(XmlPart source)
        {
            if (attribution is not null) { context.Invalid("Change attribution is duplicated."); }
            attribution = await AttributionAsync(source, IsMoved(name)).ConfigureAwait(false);
        }

        async Task<(int Count, bool Supported, bool PlainTableCell, DeletedNumberedItem? NumberedItem, StyledDeletionInterior? StyledInterior)> ReadAsync()
        {
            await using var replay = new XmlPart(snapshot.Open(), budget, context, snapshot.Positions);
            await replay.ReadAsync().ConfigureAwait(false);
            var count = 0; var supported = true; var depth = replay.Reader.Depth;
            var plain = tableRowCellNames.Contains(name); DeletedNumberedItem? numbered = null;
            var styled = document is null && !plain && !IsMoved(name);
            TextStyleDefinition? first = null;
            TextStyleDefinition? inner = null;
            TextStyleDefinition? second = null;
            TextStyleDefinition? join = null;
            WordStyleFormat? leadingFormat = null;
            var extended = false;
            var hasSideIndent = false;
            if (!replay.Reader.IsEmptyElement)
            {
                while (await replay.ReadAsync().ConfigureAwait(false))
                {
                    if (replay.Reader.NodeType == XmlNodeType.EndElement && replay.Reader.Depth == depth) { break; }
                    if (replay.Is(OdfPackage.Text, "p") || replay.Is(OdfPackage.Text, "h"))
                    {
                        count = checked(count + 1);
                        if (plain && count == 1 && replay.Is(OdfPackage.Text, "p"))
                        { plain = await ReadPlainDeletedTextAsync(replay).ConfigureAwait(false); }
                        else
                        {
                            plain = false;
                            var style = styled && join is null && replay.Is(OdfPackage.Text, "p")
                                && replay.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null
                                ? styles.Find(true, replay.Reader.GetAttribute("style-name", OdfPackage.Text), false)
                                : null;
                            if (style is not { Key.Scope: TextStyleScope.Named })
                            {
                                styled = false;
                                await replay.SkipElementAsync().ConfigureAwait(false);
                                continue;
                            }

                            var paragraphDepth = replay.Reader.Depth;
                            var empty = replay.Reader.IsEmptyElement;
                            if (!empty)
                            {
                                styled = await replay.ReadAsync().ConfigureAwait(false);
                                empty = styled && replay.Reader.NodeType == XmlNodeType.EndElement && replay.Reader.Depth == paragraphDepth;
                            }
                            if (empty)
                            {
                                if (count >= 3) { join = style; }
                                else { styled = false; }
                                continue;
                            }

                            styled = styled && (await ReadDeletedTextBodyAsync(replay, paragraphDepth, allowInteriorCellControls: false)
                                .ConfigureAwait(false)).Plain;
                            if (!styled) { continue; }
                            switch (count)
                            {
                                case 1: first = style; break;
                                case 2: inner = style; break;
                                case 3: second = style; break;
                                case 4 when first is { } leading && inner is { } one && second is { } two:
                                    leadingFormat = styles.ParagraphFormat(leading);
                                    extended = KeepsLeadingStyle(one, leading) && KeepsLeadingStyle(two, leading) && KeepsLeadingStyle(style, leading);
                                    break;
                                default:
                                    if (extended && first is { } origin) { extended = KeepsLeadingStyle(style, origin); }
                                    break;
                            }
                        }
                    }
                    else if (count == 0 && numbered is null && supported && replay.Is(OdfPackage.Text, "list"))
                    {
                        numbered = await ReadNumberedItemAsync(replay).ConfigureAwait(false);
                        if (numbered is null) { supported = false; context.Unsupported(UnsupportedDeletedBlock); }
                    }
                    else if (replay.Reader.NodeType == XmlNodeType.Element)
                    { supported = false; context.Unsupported(UnsupportedDeletedBlock); await replay.SkipElementAsync().ConfigureAwait(false); }
                    else if (replay.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Deleted character data requires a paragraph."); }
                }
            }
            if (numbered is not null && count != 0) { supported = false; context.Unsupported(UnsupportedDeletedBlock); }
            var extendedSideIndents = count > 4 && extended && hasSideIndent && join == first;
            return (numbered is null ? count : 1, supported, numbered is null && plain && count == 1, numbered,
                styled && (count is 3 or 4 || extendedSideIndents) && inner is not null && join is not null
                    ? new(inner, join, second) { ExtendedSideIndents = extendedSideIndents } : null);

            bool KeepsLeadingStyle(TextStyleDefinition style, TextStyleDefinition leading)
            {
                if (style == leading) { return true; }
                if (leadingFormat is not { } format
                    || !StyledDeletionInterior.KeepsNamedSideIndents(style, styles.ParagraphFormat(style), format))
                { return false; }
                hasSideIndent = true;
                return true;
            }
        }
    }

    private async Task<HistoricalNoteKinds> ReadSimpleHistoricalNotesAsync(OdtSourceSnapshot snapshot)
    {
        await using var xml = new XmlPart(snapshot.Open(), budget, context, snapshot.Positions);
        if (!await xml.ReadAsync().ConfigureAwait(false)) { return HistoricalNoteKinds.None; }
        while (await xml.ReadAsync().ConfigureAwait(false) && xml.Reader.NodeType is XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace) { }
        if (!xml.Is(OdfPackage.Text, "p") || xml.Reader.IsEmptyElement) { return HistoricalNoteKinds.None; }
        var depth = xml.Reader.Depth;
        var notes = 0;
        var kinds = HistoricalNoteKinds.None;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth)
            { return notes == snapshot.Positions.Notes.Count ? kinds : HistoricalNoteKinds.None; }
            if (xml.Reader.NodeType != XmlNodeType.Element) { continue; }
            if (xml.Is(OdfPackage.Text, "s") && xml.Reader.IsEmptyElement) { continue; }
            if (IsNamedTextSpan(xml))
            {
                if (!await ReadNamedSpanAsync().ConfigureAwait(false)) { return HistoricalNoteKinds.None; }
            }
            else if (!xml.Is(OdfPackage.Text, "note") || !await ReadNoteAsync().ConfigureAwait(false))
            { return HistoricalNoteKinds.None; }
        }
        return HistoricalNoteKinds.None;

        async Task<bool> ReadNamedSpanAsync()
        {
            var span = xml.Reader.Depth;
            var hasContent = false;
            var hasNote = false;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == span) { return hasContent; }
                if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    if (xml.Is(OdfPackage.Text, "s") && xml.Reader.IsEmptyElement) { hasContent = true; continue; }
                    if (hasNote || !xml.Is(OdfPackage.Text, "note") || !await ReadNoteAsync().ConfigureAwait(false))
                    { return false; }
                    hasContent = hasNote = true;
                }
                else if (!hasContent) { hasContent = await ReadNonWhitespaceAsync(xml).ConfigureAwait(false); }
            }
            return false;
        }

        async Task<bool> ReadNoteAsync()
        {
            var kind = await DocumentNotes.ReadSimpleHistoryKindAsync(xml).ConfigureAwait(false);
            if (kind == HistoricalNoteKinds.None) { return false; }
            kinds |= kind;
            notes++;
            return true;
        }
    }

    private enum InlineDeletionBody { Plain, PlainOrStyled, StyledNote, CellParagraph, NoteBookmark, WrappedLink, StyledFormatting }

    private async Task<InlineDeletionSupport> ReadInlineDeletionAsync(DeletedParagraphs body, InlineDeletionBody kind, DocumentLinks links,
        DocumentLinks.HistoryLink wrapped = default)
    {
        await using var replay = new XmlPart(body.Source.Open(), budget, context, body.Source.Positions);
        await replay.ReadAsync().ConfigureAwait(false);
        while (await replay.ReadAsync().ConfigureAwait(false))
        {
            if (replay.Reader.NodeType != XmlNodeType.Element) { continue; }
            if (!replay.Is(OdfPackage.Text, "p") || replay.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is not null)
            { return InlineDeletionSupport.None; }
            if (kind == InlineDeletionBody.WrappedLink)
            { return await ReadWrappedDeletionBodyAsync(replay, links, wrapped).ConfigureAwait(false); }
            if (kind == InlineDeletionBody.CellParagraph)
            { return await ReadCellInsertionHistoryAsync(replay).ConfigureAwait(false); }
            if (kind == InlineDeletionBody.NoteBookmark)
            { return await ReadStandaloneNoteBookmarkAsync(replay, links).ConfigureAwait(false); }
            var supported = kind switch
            {
                InlineDeletionBody.Plain => await ReadPlainDeletedTextAsync(replay).ConfigureAwait(false),
                InlineDeletionBody.PlainOrStyled or InlineDeletionBody.StyledNote =>
                    await ReadStyledInsertionHistoryAsync(replay, links, kind == InlineDeletionBody.StyledNote).ConfigureAwait(false),
                _ => await ReadFormattingHistoryAsync(replay).ConfigureAwait(false),
            };
            return supported ? InlineDeletionSupport.Supported : InlineDeletionSupport.None;
        }
        return InlineDeletionSupport.None;
    }

    private static async Task<InlineDeletionSupport> ReadWrappedDeletionBodyAsync(XmlPart xml, DocumentLinks links, DocumentLinks.HistoryLink wrapped)
    {
        var reader = xml.Reader;
        var depth = reader.Depth;
        if (reader.IsEmptyElement || !await xml.ReadAsync().ConfigureAwait(false) || reader.Depth != depth + 1
            || reader.IsEmptyElement || !links.IsStackedHistoryLink(xml) || DocumentLinks.HistoryLink.From(xml) != wrapped)
        { return InlineDeletionSupport.None; }
        var linkDepth = reader.Depth;
        var spans = 0;
        var directText = false;
        var hasText = false;
        var extended = false;
        var inlineControl = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == linkDepth)
            {
                if (!hasText || !await xml.ReadAsync().ConfigureAwait(false) ||
                    reader.NodeType != XmlNodeType.EndElement || reader.Depth != depth) { break; }
                if (inlineControl) { return InlineDeletionSupport.LinkWithInlineControl; }
                if (extended || spans > 2 || spans > 0 && directText) { return InlineDeletionSupport.MixedLinkRuns; }
                return spans == 2 ? InlineDeletionSupport.TwoNamedSpans : InlineDeletionSupport.Supported;
            }
            if (reader.Depth != linkDepth + 1) { break; }
            if (IsNamedTextSpan(xml))
            {
                if (await ReadWrappedNamedSpanAsync(xml).ConfigureAwait(false) is not { } span) { break; }
                if (spans < 3) { spans++; }
                hasText |= span.Text;
                extended |= span.Spaces || !span.Text;
            }
            else if (IsInlineSpace(xml)) { extended = true; }
            else if (reader.IsEmptyElement && (xml.Is(OdfPackage.Text, "tab") || xml.Is(OdfPackage.Text, "line-break"))
                && xml.FirstUnsupportedAttribute() is null)
            {
                if (inlineControl || !hasText) { break; }
                inlineControl = true;
                hasText = false;
            }
            else if (IsHistoryText(reader.NodeType))
            {
                directText = true;
                if (!hasText) { hasText = await ReadNonWhitespaceAsync(xml).ConfigureAwait(false); }
            }
            else if (reader.NodeType is not (XmlNodeType.Comment or XmlNodeType.ProcessingInstruction)) { break; }
        }
        return InlineDeletionSupport.None;
    }

    private static async Task<(bool Text, bool Spaces)?> ReadWrappedNamedSpanAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        var depth = reader.Depth;
        var hasContent = false;
        var hasText = false;
        var spaces = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            { return hasContent ? (hasText, spaces) : null; }
            if (reader.Depth != depth + 1) { break; }
            if (IsInlineSpace(xml)) { hasContent = spaces = true; }
            else if (IsHistoryText(reader.NodeType))
            {
                hasContent = true;
                if (!hasText) { hasText = await ReadNonWhitespaceAsync(xml).ConfigureAwait(false); }
            }
            else if (reader.NodeType is not (XmlNodeType.Comment or XmlNodeType.ProcessingInstruction)) { break; }
        }
        return null;
    }

    private static bool IsHistoryText(XmlNodeType kind)
        => kind is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace;

    internal static bool IsInlineSpace(XmlPart xml)
        => xml.Is(OdfPackage.Text, "s") && xml.Reader.IsEmptyElement
            && xml.FirstUnsupportedAttribute((OdfPackage.Text, "c")) is null;

    private static async Task<bool> ReadStyledInsertionHistoryAsync(XmlPart xml, DocumentLinks links, bool noteHistory)
    {
        var reader = xml.Reader;
        if (reader.IsEmptyElement) { return false; }
        var depth = reader.Depth;
        var spans = 0;
        var plainText = false;
        var plainContent = false;
        var bookmarkTokens = 0;
        var spansInsideFirstRange = true;
        var hasLink = false;
        var whitespaceSpan = false;
        var spanText = false;
        var spanContent = false;
        var needsTextAfterControl = false;
        var hasInteriorControl = false;
        var hasInteriorBreak = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (reader.Depth == depth)
                {
                    if (hasInteriorControl && (spans != 1 || plainText || hasLink || bookmarkTokens != 0)) { return false; }
                    if (bookmarkTokens != 0)
                    {
                        return !hasLink && plainContent && (spans == 0
                            || bookmarkTokens == 2 && spans <= 2 && spansInsideFirstRange && !whitespaceSpan);
                    }
                    if (hasLink) { return !whitespaceSpan; }
                    // Retain the single whitespace-only span previously admitted on its own.
                    return whitespaceSpan ? spans == 1 && !plainText : spans != 0 || plainContent;
                }
                if (!spanText || needsTextAfterControl) { return false; }
                whitespaceSpan |= !spanContent;
                continue;
            }
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (noteHistory && reader.Depth == depth + 2 && spanContent && !needsTextAfterControl)
                {
                    // One manual break can keep its own review inside a single named note span.
                    var lineBreak = !hasInteriorControl && reader.IsEmptyElement && xml.Is(OdfPackage.Text, "line-break")
                        && xml.FirstUnsupportedAttribute() is null;
                    if (lineBreak || !hasInteriorBreak && IsInlineSpace(xml))
                    {
                        hasInteriorBreak |= lineBreak;
                        hasInteriorControl = needsTextAfterControl = true;
                        continue;
                    }
                }
                if (reader.Depth != depth + 1) { return false; }
                if (reader.IsEmptyElement && DocumentLinks.IsBookmarkToken(xml) && links.DeletedBookmark(xml) is { Range: true })
                {
                    if (bookmarkTokens < 3) { bookmarkTokens++; }
                    continue;
                }
                if (links.IsStackedHistoryLink(xml))
                {
                    if (!await ReadPlainDeletedTextAsync(xml).ConfigureAwait(false)) { return false; }
                    hasLink = true;
                    continue;
                }
                if (!IsNamedTextSpan(xml)) { return false; }
                spans++;
                spansInsideFirstRange &= bookmarkTokens == 1;
                spanText = false;
                spanContent = false;
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                if (reader.Depth == depth + 1)
                {
                    plainText = true;
                    if (!plainContent) { plainContent = await ReadNonWhitespaceAsync(xml).ConfigureAwait(false); }
                }
                else
                {
                    spanText = true;
                    if (!spanContent || needsTextAfterControl)
                    {
                        var content = await ReadNonWhitespaceAsync(xml).ConfigureAwait(false);
                        spanContent |= content;
                        if (content) { needsTextAfterControl = false; }
                    }
                }
            }
        }
        return false;
    }

    private static async Task<InlineDeletionSupport> ReadCellInsertionHistoryAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        if (reader.IsEmptyElement) { return InlineDeletionSupport.None; }
        var depth = reader.Depth;
        var hasSpan = false;
        var hasPlainText = false;
        var hasPlainNode = false;
        var hasBreakOrSpace = false;
        var hasPlainControl = false;
        var plainSegmentHasText = false;
        var needsPlainTextAfterControl = false;
        string? pairStart = null;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                if (needsPlainTextAfterControl || hasPlainControl && !hasSpan
                    || hasPlainNode && !hasPlainText || !hasSpan && !hasPlainText)
                { return InlineDeletionSupport.None; }
                return hasSpan && (hasPlainText || hasBreakOrSpace)
                    ? InlineDeletionSupport.CellHistoryWithNamedPaint : InlineDeletionSupport.Supported;
            }
            if (reader.Depth != depth + 1) { return InlineDeletionSupport.None; }
            if (IsNamedTextSpan(xml))
            {
                if (needsPlainTextAfterControl) { return InlineDeletionSupport.None; }
                plainSegmentHasText = false;
                var spanDepth = reader.Depth;
                if (!await xml.ReadAsync().ConfigureAwait(false)) { return InlineDeletionSupport.None; }
                var span = await ReadDeletedTextBodyAsync(xml, spanDepth, allowInteriorCellControls: true).ConfigureAwait(false);
                if (!span.Plain) { return InlineDeletionSupport.None; }
                hasSpan = true;
                hasBreakOrSpace |= span.HasBreakOrSpace;
            }
            else if (IsHistoryText(reader.NodeType))
            {
                hasPlainNode = true;
                if (!plainSegmentHasText && await ReadNonWhitespaceAsync(xml).ConfigureAwait(false))
                {
                    hasPlainText = plainSegmentHasText = true;
                    needsPlainTextAfterControl = false;
                    pairStart = null;
                }
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                if (!IsInlineSpace(xml) && !(reader.IsEmptyElement
                    && (xml.Is(OdfPackage.Text, "tab") || xml.Is(OdfPackage.Text, "line-break"))
                    && xml.FirstUnsupportedAttribute() is null))
                { return InlineDeletionSupport.None; }
                var control = reader.LocalName;
                if (plainSegmentHasText)
                {
                    pairStart = control;
                }
                else
                {
                    if (pairStart is null || pairStart == control || pairStart != "line-break" && control != "line-break")
                    { return InlineDeletionSupport.None; }
                    pairStart = null;
                }
                hasPlainControl = needsPlainTextAfterControl = true;
                plainSegmentHasText = false;
            }
        }
        return InlineDeletionSupport.None;
    }

    private static async Task<InlineDeletionSupport> ReadStandaloneNoteBookmarkAsync(XmlPart xml, DocumentLinks links)
    {
        var reader = xml.Reader;
        if (reader.IsEmptyElement) { return InlineDeletionSupport.None; }
        var depth = reader.Depth;
        DocumentBookmark? range = null;
        DocumentBookmark? active = null;
        var hasNestedRange = false;
        var touchingPairCount = 0;
        var startsAtTouchingBoundary = false;
        var consecutiveTouchingPairs = 0;
        var followsDirectLeaf = false;
        var hasDeepBranch = false;
        var sawInnerRange = false;
        var lastOuterChildCount = 0;
        var hasSpanSinceBookmark = false;
        var hasClosedRange = false;
        var hasMultipleRanges = false;
        var requiresOneEdge = false;
        var text = false;
        var leadingText = false;
        var hasSpan = false;
        var hasMultipleSpans = false;
        var plainBeforeSpan = false;
        var plainAfterSpan = false;
        var blankAfterSpan = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                if (!hasClosedRange || range is not null) { return InlineDeletionSupport.None; }
                if (touchingPairCount != 0)
                {
                    // Three shared boundaries qualify only as disjoint pairs or one run of four leaves.
                    return leadingText && text && !hasDeepBranch && !hasMultipleRanges
                        && (touchingPairCount < 3 || consecutiveTouchingPairs is 0 or 2)
                        ? InlineDeletionSupport.TouchingNoteBookmarks : InlineDeletionSupport.None;
                }
                var supported = hasNestedRange ? leadingText && text
                    : requiresOneEdge ? leadingText != text : leadingText || text;
                return supported ? InlineDeletionSupport.Supported : InlineDeletionSupport.None;
            }
            if (reader.Depth != depth + 1) { return InlineDeletionSupport.None; }
            if (IsHistoryText(reader.NodeType))
            {
                followsDirectLeaf = false;
                if (range is not null && sawInnerRange)
                {
                    if (!text) { text = await ReadNonWhitespaceAsync(xml).ConfigureAwait(false); }
                }
                else if (range is not null && hasSpan)
                {
                    // The single-span range retains its existing plain-text and edge requirements.
                    if (!hasMultipleSpans && !plainAfterSpan && !blankAfterSpan)
                    {
                        plainAfterSpan = await ReadNonWhitespaceAsync(xml).ConfigureAwait(false);
                        blankAfterSpan = !plainAfterSpan;
                    }
                }
                else if (!text) { text = await ReadNonWhitespaceAsync(xml).ConfigureAwait(false); }
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.IsEmptyElement && DocumentLinks.IsBookmarkToken(xml)
                    && links.DeletedBookmark(xml) is { Range: true } bookmark
                    && !DocumentComments.IsWriterHelperName(bookmark.Name))
                {
                    if (xml.Is(OdfPackage.Text, "bookmark-start"))
                    {
                        if (bookmark.DeletedParentId != (active?.Id ?? -1)) { return InlineDeletionSupport.None; }
                        if (active is not null)
                        {
                            var touching = followsDirectLeaf && touchingPairCount < 3 && ReferenceEquals(active, range)
                                && bookmark.DeletedChildRanges == 0;
                            if (!leadingText || !text && !touching) { return InlineDeletionSupport.None; }
                            if (touching)
                            {
                                touchingPairCount++;
                                if (startsAtTouchingBoundary) { consecutiveTouchingPairs++; }
                            }
                            startsAtTouchingBoundary = touching;
                            var requiresPlainMargin = !ReferenceEquals(active, range) || active.DeletedChildRanges > 1
                                || bookmark.DeletedChildRanges != 0;
                            if (requiresPlainMargin && (hasClosedRange || hasSpanSinceBookmark)) { return InlineDeletionSupport.None; }
                            // A lone child below the outer range must itself enclose a branch.
                            if (!ReferenceEquals(active, range) && active.DeletedChildRanges == 1 && bookmark.DeletedChildRanges == 0)
                            { return InlineDeletionSupport.None; }
                            hasNestedRange = sawInnerRange = true;
                            hasDeepBranch |= !ReferenceEquals(active, range);
                        }
                        else
                        {
                            if (hasClosedRange)
                            {
                                if (!text || requiresOneEdge || lastOuterChildCount > 1 || hasDeepBranch) { return InlineDeletionSupport.None; }
                                hasMultipleRanges = true;
                            }
                            else { leadingText = text; }
                            range = bookmark;
                            sawInnerRange = hasDeepBranch = false;
                            hasSpan = hasMultipleSpans = plainBeforeSpan = plainAfterSpan = blankAfterSpan = false;
                        }
                        active = bookmark;
                        followsDirectLeaf = false;
                    }
                    else if (text && xml.Is(OdfPackage.Text, "bookmark-end"))
                    {
                        if (!ReferenceEquals(active, bookmark)) { return InlineDeletionSupport.None; }
                        if (ReferenceEquals(active, range))
                        {
                            if (!hasMultipleSpans && blankAfterSpan
                                || (bookmark.DeletedChildRanges > 1 || hasDeepBranch) && hasSpanSinceBookmark)
                            { return InlineDeletionSupport.None; }
                            requiresOneEdge = !hasMultipleSpans && (plainBeforeSpan || plainAfterSpan);
                            if ((hasMultipleRanges || hasNestedRange) && requiresOneEdge) { return InlineDeletionSupport.None; }
                            lastOuterChildCount = bookmark.DeletedChildRanges;
                            range = null;
                            hasClosedRange = true;
                        }
                        else if (bookmark.DeletedChildRanges != 0 && hasSpanSinceBookmark) { return InlineDeletionSupport.None; }
                        active = links.DeletedBookmarkParent(bookmark);
                        followsDirectLeaf = active is not null && ReferenceEquals(active, range)
                            && bookmark.DeletedChildRanges == 0;
                    }
                    else { return InlineDeletionSupport.None; }
                    text = hasSpanSinceBookmark = false;
                }
                else if (range is not null && IsNamedTextSpan(xml))
                {
                    followsDirectLeaf = false;
                    if (hasSpan) { hasMultipleSpans = true; }
                    else { plainBeforeSpan = text; }
                    if (!await ReadPlainDeletedTextAsync(xml).ConfigureAwait(false)) { return InlineDeletionSupport.None; }
                    hasSpan = hasSpanSinceBookmark = true;
                    text = true;
                }
                else { return InlineDeletionSupport.None; }
            }
        }
        return InlineDeletionSupport.None;
    }

    private static async Task<bool> ReadFormattingHistoryAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        if (reader.IsEmptyElement) { return false; }
        var depth = reader.Depth;
        var spans = 0;
        var text = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { return text; }
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (text || spans == 2 || reader.Depth != depth + spans + 1 || !IsNamedTextSpan(xml)) { return false; }
                spans++;
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                if (spans == 0 || reader.Depth != depth + spans + 1) { return false; }
                text = true;
            }
        }
        return false;
    }

    public static bool IsNamedTextSpan(XmlPart xml)
        => xml.Is(OdfPackage.Text, "span") && !xml.Reader.IsEmptyElement
            && xml.Reader.GetAttribute("style-name", OdfPackage.Text) is { Length: > 0 }
            && xml.FirstUnsupportedAttribute((OdfPackage.Text, "style-name")) is null;

    private static async Task<bool> ReadNonWhitespaceAsync(XmlPart xml)
    {
        if (xml.Reader.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA)) { return false; }
        int count;
        while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
        {
            if (xml.TextChunk(count).IndexOfAnyExcept(" \t\r\n") >= 0) { return true; }
        }
        return false;
    }

    private static async Task<DeletedNumberedItem?> ReadNumberedItemAsync(XmlPart xml)
    {
        const string text = OdfPackage.Text;
        var reader = xml.Reader;
        var listStyle = reader.GetAttribute("style-name", text);
        if (listStyle is not { Length: > 0 } || xml.FirstUnsupportedAttribute((text, "style-name")) is not null)
        { await xml.SkipElementAsync().ConfigureAwait(false); return null; }
        if (reader.IsEmptyElement) { return null; }
        var depth = reader.Depth;
        var items = 0;
        var paragraph = false;
        var valid = true;
        int? restartValue = null;
        string? paragraphStyle = null;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
            if (!valid) { continue; }
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.Depth == depth + 1 && xml.Is(text, "list-item") && !reader.IsEmptyElement && items < 2)
                {
                    if (items == 0 && reader.GetAttribute("start-value", text) is { } restart)
                    {
                        var value = restart.AsSpan().Trim();
                        valid = int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var start)
                            && !value.StartsWith("-", StringComparison.Ordinal)
                            && xml.FirstUnsupportedAttribute((text, "start-value")) is null;
                        if (valid) { restartValue = start; }
                    }
                    else { valid = xml.FirstUnsupportedAttribute() is null; }
                    if (valid) { items++; paragraph = false; }
                }
                else if (reader.Depth == depth + 2 && items > 0 && !paragraph && xml.Is(text, "p")
                    && xml.FirstUnsupportedAttribute((text, "style-name")) is null)
                {
                    paragraph = true;
                    var style = reader.GetAttribute("style-name", text);
                    if (items == 1)
                    {
                        paragraphStyle = style;
                        valid = await ReadPlainDeletedTextAsync(xml).ConfigureAwait(false);
                    }
                    else
                    {
                        valid = style == paragraphStyle && (reader.IsEmptyElement || await xml.ReadAsync().ConfigureAwait(false)
                            && reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth + 2);
                    }
                }
                else { valid = false; }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth + 1 && !paragraph)
            { valid = false; }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { valid = false; }
        }
        return valid && items == 2 ? new(listStyle, paragraphStyle, restartValue) : null;
    }

    private static async Task<bool> ReadPlainDeletedTextAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        if (reader.IsEmptyElement) { return false; }
        var depth = reader.Depth;
        return await xml.ReadAsync().ConfigureAwait(false)
            && (await ReadDeletedTextBodyAsync(xml, depth, allowInteriorCellControls: false).ConfigureAwait(false)).Plain;
    }

    private static async Task<(bool Plain, bool HasBreakOrSpace)> ReadDeletedTextBodyAsync(XmlPart xml, int depth, bool allowInteriorCellControls)
    {
        var reader = xml.Reader;
        var plain = true;
        var hasText = false;
        var hasBreakOrSpace = false;
        do
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (allowInteriorCellControls && hasText && reader.IsEmptyElement
                    && (IsInlineSpace(xml) || (xml.Is(OdfPackage.Text, "tab") || xml.Is(OdfPackage.Text, "line-break"))
                        && xml.FirstUnsupportedAttribute() is null))
                {
                    hasBreakOrSpace |= reader.LocalName is "line-break" or "s";
                    hasText = false;
                    continue;
                }
                plain = false;
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (plain && !hasText) { hasText = await ReadNonWhitespaceAsync(xml).ConfigureAwait(false); }
        } while (await xml.ReadAsync().ConfigureAwait(false));
        return (plain && hasText, hasBreakOrSpace);
    }

    private async Task<RevisionAttribution> InlineAttributionAsync(XmlPart xml, bool formatting, bool moved)
    {
        RevisionAttribution? result = null; var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(OdfPackage.Office, "change-info"))
                { if (result is not null) { context.Invalid("Change attribution is duplicated."); } result = await AttributionAsync(xml, moved).ConfigureAwait(false); }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { context.Invalid(formatting ? "A formatting change definition contains unexpected content." : "An insertion definition contains unexpected content."); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
                { context.Invalid(formatting ? "Formatting change text belongs at its change markers." : "Insertion text belongs at its change markers."); }
            }
        }
        if (result is null) { context.Invalid(formatting ? "A tracked formatting change requires change attribution." : "A tracked insertion requires change attribution."); }
        return result;
    }

    private async Task<RevisionAttribution> AttributionAsync(XmlPart xml, bool moved)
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
                else if (moved && xml.Is(WriterExtension, "move-id")) { await xml.SkipElementAsync().ConfigureAwait(false); }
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
        var kind = xml.Reader.LocalName;
        var source = MarkerDefinition(name, kind);
        if (source.Kind == "deletion")
        {
            source.Used = true;
            if (source.Deletion?.NumberedItem is not null)
            {
                if (source.NumberedAnchor != xml.Position || !source.Produced) { context.Unsupported(UnsupportedDeletedBlock); }
                return null;
            }
            return source.Deletion is null ? null : source;
        }
        if (source.PreviousFormatting is not null && source.PriorInsertion is null) { source.Used = true; return source; }
        if (source.Kind != "insertion" && source.PreviousFormatting is null) { return null; }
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

    private RevisionSource MarkerDefinition(string name, string kind)
    {
        if (!definitions.TryGetValue(name, out var source)) { context.Invalid("A change marker references a missing definition."); }
        if (source.Kind == "deletion" && kind != "change" || source.Kind == "insertion" && kind == "change")
        { context.Invalid("A change marker and its definition have different change types."); }
        return source;
    }

    public WordRevision Next(RevisionSource source)
    {
        var id = NextId();
        source.Produced = true;
        return new(id, source.Kind == "deletion", source.Attribution ?? throw new InvalidOperationException("Only attributed changes produce native revisions.")) { Moved = source.Moved };
    }

    public WordRevision NextInsertion(RevisionAttribution attribution) => new(NextId(), false, attribution);

    public WordRevision NextRunInsertion(RevisionSource source)
        => source.PriorInsertion is { } attribution ? NextInsertion(attribution) : Next(source);

    private int NextId()
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var owner = document ?? this;
        if (owner.nextId == int.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Native revision identities are exhausted."); }
        return owner.nextId++;
    }

    public WordRevision? ParagraphMark(XmlSourcePosition position)
    {
        if (deletionMarks.TryGetValue(position, out var deletion)) { return Next(deletion); }
        return FinalMark(position);
    }

    public WordRevision? ContinuationMark(XmlSourcePosition anchor, XmlSourcePosition paragraph)
        => deletionMarks.TryGetValue(anchor, out var deletion) ? Next(deletion) : FinalMark(paragraph);

    public bool HasSingleDeletionAnchor(XmlSourcePosition paragraph)
        => deletionAnchors.TryGetValue(paragraph, out var anchors) && anchors.Count == 1;

    public bool HasStandaloneNoteBookmark(XmlSourcePosition paragraph)
        => deletionAnchors.TryGetValue(paragraph, out var anchors) && anchors is [(var position, var name)]
            && !OmittedDeletion(position) && definitions.TryGetValue(name, out var source)
            && source is { StandaloneNoteBookmark: not InlineDeletionSupport.None, PointUses: 1 };

    public bool OmittedDeletion(XmlSourcePosition position) => mixedDeletions.ContainsKey(position) || omittedTerminals.Contains(position);

    public bool HasIndependentCrossingPair(XmlSourcePosition paragraph, DocumentComments comments, DocumentLinks links)
    {
        if (!deletionAnchors.TryGetValue(paragraph, out var anchors) || anchors.Count != 2) { return false; }
        // Open both historical starts only after verifying the two independent source bindings.
        foreach (var (position, name) in anchors)
        {
            if (OmittedDeletion(position) || !definitions.TryGetValue(name, out var source) || source.PointUses != 1
                || source.Deletion is not { Count: 1, NumberedItem: null } body || body.Source.Positions.Paragraphs is not [var deleted]
                || !comments.MatchesIndependentCrossing(position, links.CrossingHelpers(deleted))) { return false; }
        }
        return true;
    }
    public TerminalDeletion? TerminalAt(XmlSourcePosition position) => terminalDeletions.GetValueOrDefault(position);
    public bool NeedsTerminalProperties(XmlSourcePosition position) => terminalBeforeMarks.ContainsKey(position);

    private WordRevision? FinalMark(XmlSourcePosition position)
        => terminalBeforeMarks.TryGetValue(position, out var deletion) ? Next(deletion) : InsertionMark(position);

    private WordRevision? InsertionMark(XmlSourcePosition position)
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
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (source.Deletion?.NumberedItem is not null)
            {
                if (!source.Used) { context.Unsupported(UnsupportedDeletedBlock); }
                continue;
            }
            if ((source.Kind == "insertion" || source.Deletion is not null || source.PreviousFormatting is not null)
                && (!source.Used || !source.Produced))
            { context.Unsupported("A change has no converted content attachment; its unattached history is omitted."); }
        }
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
        return value.Name;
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
    public void Dispose() { foreach (var body in deletedBodies) { body.Dispose(); } memory.Dispose(); }
    internal enum PointScope { None, StyledParagraph, StyledNoteParagraph, CellParagraph, WrappedLink, Other }
    private readonly record struct WrappedDeletion(XmlSourcePosition Position, DocumentLinks.HistoryLink Link, WrappedLinkDeletion Extent);

    private sealed class SourceStory
    {
        public LinkedList<string> Active { get; } = [];
        public Dictionary<string, LinkedListNode<string>> Open { get; } = new(StringComparer.Ordinal);
        public int Capacity { get; set; }
        public XmlSourcePosition Paragraph { get; set; }
        public int Depth { get; set; } = -1;
        public PointScope ParagraphScope { get; set; }
        public XmlSourcePosition? Previous { get; set; }
        public string? Formatting { get; set; }
        public List<(XmlSourcePosition Position, string Name)> PendingBlocks { get; } = [];
    }
    private sealed record TerminalBatch(XmlSourcePosition? Previous, IReadOnlyList<(XmlSourcePosition Position, string Name)> Anchors);
}
