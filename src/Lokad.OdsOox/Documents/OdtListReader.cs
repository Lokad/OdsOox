using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtListReader(TextStyles styles, TextNumbering numbering, DocumentTableStyles tables, DocumentGraphicStyles graphics, DocumentPageStyles pages, bool stylesDocument, ConversionContext context)
{
    public const int MaximumLevels = 9;
    private const string Text = OdfPackage.Text;
    private const string Xml = "http://www.w3.org/XML/1998/namespace";
    private readonly SourceListState?[] previous = new SourceListState?[MaximumLevels];
    private readonly List<SourceListState> activeLists = [];

    // Scan only the same block grammar that the conversion visits. An unstyled root list
    // can inherit a list style from a later paragraph, so discover those hints before output.
    public async Task ReadHintsAsync(XmlPart xml, bool subtree, bool scanFrames)
    {
        if (subtree && xml.Reader.IsEmptyElement) { return; }
        var depth = subtree ? xml.Reader.Depth : -1;
        numbering.AdmitScratch(64 * 1024);
        var active = new List<(int Depth, XmlSourcePosition Position, bool Unstyled, int ItemDepth, int Cell)>();
        var cells = new List<int>();
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
            if (reader.NodeType == XmlNodeType.EndElement && active.Count != 0 && active[^1].Depth == reader.Depth)
            {
                active.RemoveAt(active.Count - 1);
            }
            else if (reader.NodeType == XmlNodeType.EndElement && active.Count != 0 && active[^1].ItemDepth == reader.Depth)
            {
                active[^1] = active[^1] with { ItemDepth = -1 };
            }
            else if (reader.NodeType == XmlNodeType.EndElement && cells.Count != 0 && cells[^1] == reader.Depth) { cells.RemoveAt(cells.Count - 1); }
            else if (xml.Is(OdfPackage.Office, "body") || xml.Is(OdfPackage.Office, "text") || xml.Is(Text, "section")
                || xml.Is(Text, "table-of-content") || xml.Is(Text, "index-body") || xml.Is(Text, "index-title")) { }
            else if (xml.Is(OdfPackage.Table, "table-cell"))
            {
                if (!reader.IsEmptyElement)
                {
                    numbering.AdmitScratch(checked(65536 + (cells.Count + 1L) * 256 + active.Count * 1024L));
                    cells.Add(reader.Depth);
                }
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == OdfPackage.Table
                && reader.LocalName is "table" or "table-row" or "table-rows" or "table-header-rows" or "table-row-group") { }
            else if (xml.Is(Text, "list") && (active.Count == 0
                || cells.Count != 0 && active[^1].Cell != cells[^1]
                || active.Count != 0 && active[^1].ItemDepth >= 0 && reader.Depth == active[^1].ItemDepth + 1))
            {
                var cell = cells.Count == 0 ? -1 : cells[^1];
                CheckDepth(active.Count(frame => frame.Cell == cell));
                if (!reader.IsEmptyElement)
                {
                    numbering.AdmitScratch(checked(65536 + cells.Count * 256L + (active.Count + 1L) * 1024));
                    active.Add((reader.Depth, xml.ListPosition, reader.GetAttribute("style-name", Text) is null, -1, cell));
                }
            }
            else if (xml.Is(Text, "p") || xml.Is(Text, "h"))
            {
                if (active.Count != 0 && active[^1].ItemDepth >= 0 && reader.Depth == active[^1].ItemDepth + 1)
                {
                    var style = styles.Find(true, reader.GetAttribute("style-name", Text), stylesDocument);
                    var reference = (style is null ? styles.Default : styles.ParagraphFormat(style)).ListStyle;
                    if (reference is { Name.Length: > 0 })
                    {
                        var cell = cells.Count == 0 ? -1 : cells[^1];
                        foreach (var frame in active) { if (frame.Unstyled && frame.Cell == cell) { numbering.Hint(frame.Position, reference); } }
                    }
                }
                if (scanFrames) { await ReadFrameHintsAsync(xml).ConfigureAwait(false); }
                else { await xml.SkipElementAsync().ConfigureAwait(false); }
            }
            else if (scanFrames && reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == OdtGraphicStyleReader.Draw
                && reader.LocalName is "frame" or "g")
            { await ReadFrameHintsAsync(xml).ConfigureAwait(false); }
            else if ((xml.Is(Text, "list-item") || xml.Is(Text, "list-header")) && active.Count != 0 && reader.Depth == active[^1].Depth + 1)
            {
                active[^1] = active[^1] with { ItemDepth = reader.IsEmptyElement ? -1 : reader.Depth };
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.Depth != 0)
            {
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task ReadFrameHintsAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
            if (xml.Is(OdtGraphicStyleReader.Draw, "text-box")) { await ReadHintsAsync(xml, true, false).ConfigureAwait(false); }
            else if (reader.NodeType == XmlNodeType.Element
                && !(reader.NamespaceURI == OdtGraphicStyleReader.Draw && reader.LocalName is "frame" or "g" or "a")
                && !(reader.NamespaceURI == Text && reader.LocalName is "span" or "a"))
            { await xml.SkipElementAsync().ConfigureAwait(false); }
        }
    }

    public async Task WriteAsync(XmlPart xml, XmlWriter writer, Func<XmlPart, XmlWriter, WordListParagraph?, string?, Task> paragraph,
        Func<XmlPart, XmlWriter, Task> table, bool suppressIdentities, bool historicalNote)
    {
        numbering.AdmitScratch(64 * 1024);
        var frames = new List<Frame>(MaximumLevels);
        var counters = new List<ListCounter>(MaximumLevels);
        Enter();
        if (xml.Reader.IsEmptyElement) { Exit(); return; }
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            var frame = frames[^1];
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                if (reader.Depth == frame.Depth)
                {
                    Exit();
                    if (frames.Count == 0) { return; }
                }
                else if (reader.Depth == frame.ItemDepth) { frame.ItemDepth = -1; }
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                if (reader.Depth == frame.Depth + 1 && (xml.Is(Text, "list-item") || xml.Is(Text, "list-header")))
                {
                    var header = xml.Is(Text, "list-header");
                    if (header && frame.SeenItem) { context.Invalid("A list header must precede all list items and occur once."); }
                    frame.SeenItem = true;
                    frame.Header = header;
                    frame.FirstParagraph = true;
                    frame.ItemDepth = reader.Depth;
                    frame.Restart = null;
                    if (reader.IsEmptyElement) { context.Invalid("A list item or header must contain a paragraph or nested list."); }
                    if (header) { xml.CheckAttributes(); }
                    else
                    {
                        var start = reader.GetAttribute("start-value", Text);
                        if (start is not null)
                        {
                            if (frame.Levels[frame.Level].Format == "bullet") { context.Invalid("A numbering restart cannot be applied to a bullet item."); }
                            frame.Restart = Integers().Integer(start, 0, int.MaxValue);
                            frame.HasRestart = true;
                        }
                        xml.CheckAttributes((Text, "start-value"));
                    }
                    if (reader.IsEmptyElement) { frame.ItemDepth = -1; }
                }
                else if (frame.ItemDepth >= 0 && reader.Depth == frame.ItemDepth + 1 && (xml.Is(Text, "p") || xml.Is(Text, "h")))
                {
                    var heading = xml.Is(Text, "h");
                    var suppress = heading && reader.GetAttribute("is-list-header", Text) is { } headerValue && Integers().Boolean(headerValue);
                    var headingRestart = heading && reader.GetAttribute("restart-numbering", Text) is { } restartValue && Integers().Boolean(restartValue);
                    if (headingRestart && frame.Header || suppress && frame.FirstParagraph && frame.Restart is not null)
                    { context.Unsupported("Heading restarts in list headers or on a label-suppressed item have no qualified mapping; the restart is omitted."); }
                    var numbered = !frame.Header && !suppress && (frame.FirstParagraph || headingRestart);
                    if (numbered)
                    {
                        if (headingRestart) { frame.State.Counter.Value = Integers().Integer(reader.GetAttribute("start-value", Text) ?? "0", 0, int.MaxValue); }
                        else if (frame.Restart is { } restart) { frame.State.Counter.Value = restart; }
                        else
                        {
                            if (frame.State.Counter.Value == int.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The list counter exceeds the native DOCX integer bound."); }
                            frame.State.Counter.Value++;
                        }
                        frame.State.Counter.HasNumber = true;
                    }
                    var layout = numbered ? numbering.Numbering(frame.Pattern, counters, bindUncountedAncestors: false,
                        historicalItemRestart: historicalNote && frame.Restart is not null)
                        : new WordListParagraph(null, frame.Level, frame.Pattern.Levels[frame.Level].Layout);
                    frame.HasRestart |= headingRestart;
                    var deletionListStyle = !heading && !frame.HasRestart && frame.Level == 0
                        && layout.NumberingId is { } id && id == frame.PreviousNumberingId
                        && frame.Pattern.Levels[0] is { Format: "decimal", Text: "%1." }
                        ? frame.ExplicitStyle : null;
                    if (numbered) { frame.PreviousNumberingId = layout.NumberingId; }
                    await paragraph(xml, writer, layout, deletionListStyle).ConfigureAwait(false);
                    frame.FirstParagraph = false;
                }
                else if (frame.ItemDepth >= 0 && reader.Depth == frame.ItemDepth + 1 && xml.Is(Text, "list"))
                {
                    // A leading sublist can reference its implicit ancestor before any
                    // paragraph prints that counter. Later unprinted items retain it.
                    if (!frame.State.Counter.HasNumber || frame.FirstParagraph && frame.Restart is not null)
                    {
                        frame.State.Counter.Value = frame.Restart ?? frame.Levels[frame.Level].Start;
                        frame.State.Counter.HasNumber = true;
                    }
                    Enter();
                    if (reader.IsEmptyElement) { Exit(); }
                }
                else if (frame.ItemDepth >= 0 && reader.Depth == frame.ItemDepth + 1 && xml.Is(OdfPackage.Table, "table"))
                {
                    await table(xml, writer).ConfigureAwait(false);
                }
                else
                {
                    context.Unsupported("This list block and its content have no preservation mapping and are omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("List character data requires a paragraph."); }
        }

        OdtListStyleReader Integers() => new(new(styles, numbering, tables, graphics, pages, context), numbering, context);

        void Enter()
        {
            var reader = xml.Reader;
            CheckDepth(frames.Count);
            var parent = frames.Count == 0 ? null : frames[^1];
            var level = frames.Count;
            var name = reader.GetAttribute("style-name", Text);
            if (name is { Length: 0 }) { context.Invalid("The list style name is empty."); }
            var style = name is not null ? numbering.Find(new(stylesDocument, name)) : parent?.State.Style
                ?? (activeLists.Count == 0 ? null : activeLists[^1].Style) ?? numbering.Find(numbering.Hint(xml.ListPosition));
            var levels = numbering.ResolveLevels(style, parent?.Levels, level);
            var pattern = numbering.Pattern(style?.DisplayName ?? "Default", levels);
            var continuation = reader.GetAttribute("continue-list", Text);
            var continued = reader.GetAttribute("continue-numbering", Text);
            var implicitContinuation = continued is not null && Integers().Boolean(continued);
            var state = continuation is not null ? numbering.Continued(continuation)
                : implicitContinuation && previous[level] is { } preceding && ReferenceEquals(preceding.Style, style) ? preceding : null;
            if (state is not null && activeLists.Any(f => ReferenceEquals(f.Counter, state.Counter)))
            {
                context.Unsupported("Continuation of an active ancestor list is replaced by a new counter.");
                state = null;
            }
            var counter = state?.Counter ?? new ListCounter(levels[level].Start - 1, parent?.State.Counter.Domain ?? new());
            var own = new SourceListState(style, counter);
            numbering.Identify(suppressIdentities ? null : reader.GetAttribute("id", Xml), own);
            xml.CheckAttributes((Text, "style-name"), (Text, "continue-list"), (Text, "continue-numbering"), (Xml, "id"));
            frames.Add(new(reader.Depth, level, own, levels, pattern, style is null ? null : name));
            counters.Add(counter);
            numbering.AdmitScratch(checked(65536 + (activeLists.Count + 1L) * 1024));
            activeLists.Add(own);
        }

        void Exit()
        {
            var frame = frames[^1];
            previous[frame.Level] = frame.State;
            frames.RemoveAt(frames.Count - 1);
            counters.RemoveAt(counters.Count - 1);
            activeLists.RemoveAt(activeLists.Count - 1);
        }
    }

    private void CheckDepth(int level)
    {
        if (level >= MaximumLevels) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "DOCX numbering supports at most nine list levels."); }
    }

    private sealed class Frame(int depth, int level, SourceListState state, ListLevelSpec[] levels, WordListPattern pattern, string? explicitStyle)
    {
        public int Depth { get; } = depth;
        public int Level { get; } = level;
        public SourceListState State { get; } = state;
        public ListLevelSpec[] Levels { get; } = levels;
        public WordListPattern Pattern { get; } = pattern;
        public int ItemDepth { get; set; } = -1;
        public bool SeenItem { get; set; }
        public bool Header { get; set; }
        public bool FirstParagraph { get; set; }
        public int? Restart { get; set; }
        public string? ExplicitStyle { get; } = explicitStyle;
        public int? PreviousNumberingId { get; set; }
        public bool HasRestart { get; set; }
    }
}
