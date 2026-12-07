using System.Buffers;
using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class WordParagraph : IDisposable
{
    private readonly XmlWriter writer;
    private readonly ConversionContext context;
    private readonly DocumentLinks links;
    private readonly TextCombinationIds combinationIds;
    private readonly IMemoryReservation reservation;
    private readonly StringBuilder buffer;
    private readonly List<(int Depth, WordRunFormat Font, string? Style, WordHyperlink? Link, int? NamedPaintOpacity, bool OverridesParagraphPaint)> frames = [];
    private readonly List<(DocumentBookmark? Bookmark, bool End, WordHyperlink? Link, WordDrawingFrame? Drawing, (int Id, bool Range)? Comment, RevisionSource? Revision, Func<RawSpaceState, Task>? History)> markers = [];
    private readonly IMemoryBudget budget;
    private readonly DocumentRevisions? revisions;
    private readonly RevisionSource? deletion;
    private readonly RevisionMembership? revisionMembership;
    private readonly WordRunFormat paragraphSourceFont;
    private readonly WordRunFormat paragraphDefault;
    private readonly WordRunFormat textDefault;
    private readonly bool trackScripts;
    private readonly bool bindStyles;
    private WordRunFormat font;
    private RevisionSource? formatting;
    private string? style;
    private WordRunFormat? bufferedFont;
    private bool useNamedEmphasis;
    private int? namedPaintOpacity;
    private WordRunFormat? namedNoteParagraphPaint;
    private bool overridesParagraphPaint;
    private bool useNamedBodyFace;
    private bool useNamedLatinSize;
    private bool useNamedLatinBreakSize;
    private int? localRunSizeBarrier;
    private bool useNamedParagraphFace;
    private bool useNamedParagraphLatinSize;
    private bool useNamedParagraphAsianFace;
    private bool useNamedParagraphComplexSize;
    private bool useNamedParagraphKerning;
    private bool bufferedNamedRunFormatting;
    private string? bufferedStyle;
    private WordHyperlink? link;
    private WordHyperlink? bufferedLink;
    private WordHyperlink? openLink;
    private (WordRunFormat Font, string? Style, WordHyperlink? Link, bool NamedRunFormatting)? pendingSpace;
    private bool content;
    private bool fragmentWritten;
    private bool fragmentRawSpace;
    private TextScript textScript = TextScript.Latin;
    private OdtTextCombination activeCombination;
    private WordTextCombination? nativeCombination;
    private int combinedLatinLetters;
    private bool combinedTrailingSpace;
    private bool rubyText;
    private bool pendingNoteNumberGap;
    private bool pendingAutomaticIndent;
    private bool checkAutomaticIndent;
    private TerminalLine? terminalLine = new TerminalLine(null);

    public WordParagraph(XmlWriter writer, WordRunFormat font, WordRunFormat paragraphDefault, WordRunFormat textDefault, bool trackScripts, bool bindStyles, DocumentRevisions? revisions, RevisionSource? deletion, DocumentLinks links, TextCombinationIds combinationIds, IMemoryBudget budget, ConversionContext context)
    {
        this.writer = writer;
        this.font = font;
        paragraphSourceFont = font;
        this.paragraphDefault = paragraphDefault;
        this.textDefault = textDefault;
        this.trackScripts = trackScripts;
        this.bindStyles = bindStyles;
        this.context = context;
        this.links = links;
        this.combinationIds = combinationIds;
        this.revisions = revisions;
        this.deletion = deletion;
        this.budget = budget;
        if (revisions?.HasInsertions == true) { revisionMembership = new(); }
        reservation = context.Reserve(budget, 64 * 1024);
        buffer = new(4097);
        if (deletion is null && revisions is not null) { foreach (var source in revisions.Active) { AddRevision(source); } }
    }

    public void Enter(int depth, WordRunFormat patch, string? id)
        => Enter(depth, patch, id, null);

    public void Enter(int depth, WordRunFormat patch, string? id, int? paintOpacity)
    {
        if (frames.Count == frames.Capacity)
        {
            var capacity = frames.Capacity == 0 ? 4 : checked(frames.Capacity * 2);
            Admit(capacity, markers.Capacity);
            frames.Capacity = capacity;
        }
        frames.Add((depth, font, style, link, namedPaintOpacity, overridesParagraphPaint));
        namedPaintOpacity = paintOpacity;
        if (useNamedLatinSize && localRunSizeBarrier is null
            && patch != WordStyleFormat.Empty.Run with { Font = patch.Font })
        { localRunSizeBarrier = depth; }
        overridesParagraphPaint |= namedNoteParagraphPaint is not null
            && patch is { Color: not null } or { AutomaticColor: not null } or { Opacity: not null };
        if (patch.Combination.Mode == TextCombinationMode.Letters)
        { patch = patch with { Combination = patch.Combination with { LetterScope = ++nextLetterScope } }; }
        font = font.Overlay(patch);
        style = id ?? style;
    }

    public void Exit(int depth)
    {
        if (frames.Count == 0 || frames[^1].Depth != depth) { return; }
        font = frames[^1].Font;
        style = frames[^1].Style;
        link = frames[^1].Link;
        namedPaintOpacity = frames[^1].NamedPaintOpacity;
        overridesParagraphPaint = frames[^1].OverridesParagraphPaint;
        if (localRunSizeBarrier == depth) { localRunSizeBarrier = null; }
        frames.RemoveAt(frames.Count - 1);
    }

    public void EnterLink(int depth, WordRunFormat patch, string? id, WordHyperlink? hyperlink)
    {
        Enter(depth, patch, id);
        link = hyperlink;
    }

    public async Task EndLinkAsync()
    {
        if (collectingKumimoji && frames.Count != 0 && activeCombination.LetterScope == font.Combination.LetterScope
            && activeCombination.LetterScope != frames[^1].Font.Combination.LetterScope)
        { await EndCombinationAsync().ConfigureAwait(false); }
        else { await FlushAsync().ConfigureAwait(false); }
        if (link is not null) { await MarkerAsync(null, false, link, null, null).ConfigureAwait(false); }
    }

    public Task BookmarkAsync(DocumentBookmark bookmark, bool end)
    {
        if (terminalLine is { } line) { terminalLine = line with { BookmarkAfterBreak = true }; }
        return MarkerAsync(bookmark, end, link, null, null);
    }
    public Task CommentAsync(DocumentComment comment, bool end) => MarkerAsync(null, end, link, (comment.Id, comment.Range), null);
    public Task CrossingCommentStartAsync(int id) => MarkerAsync(null, false, link, (id, true), null);
    public Task RevisionAsync(RevisionSource source, bool end)
    {
        if (revisions is null && source.PreviousFormatting is not null)
        {
            context.Unsupported("Formatting history in this text story has no qualified native mapping and is omitted.");
            return Task.CompletedTask;
        }
        return MarkerAsync(null, end, link, null, source);
    }

    private async Task MarkerAsync(DocumentBookmark? bookmark, bool end, WordHyperlink? hyperlink, (int Id, bool Range)? comment, RevisionSource? revision)
    {
        if (pendingSpace is null)
        {
            await FlushAsync().ConfigureAwait(false);
            await WriteMarkerAsync(bookmark, end, hyperlink, comment, revision).ConfigureAwait(false);
            return;
        }
        // A raw space before a marker may still be discarded at paragraph end.
        // Keep zero-width boundaries until that space's fate is known.
        GrowMarkers(); markers.Add((bookmark, end, hyperlink, null, comment, revision, null));
    }

    public async Task DeletedAsync(RevisionSource source, bool inheritHyperlink, bool inheritParagraphPaint, Func<WordParagraph, Task> write)
    {
        whitespaceLineHeight.ObserveOpaqueContent();
        var paint = inheritParagraphPaint && !overridesParagraphPaint ? namedNoteParagraphPaint : null;
        var sourceFont = paint is null ? EffectiveFont : ResolvedFont; var sourceStyle = style; var sourceLink = inheritHyperlink ? link : null;
        var sourceContent = content; var sourceScript = textScript;
        if (pendingSpace is null) { await WriteAsync(RawSpaceState.None).ConfigureAwait(false); }
        else { GrowMarkers(); markers.Add((null, false, null, null, null, null, WriteAsync)); }
        async Task WriteAsync(RawSpaceState precedingRawSpace)
        {
            await EndCombinationAsync().ConfigureAwait(false);
            if (revisionMembership?.Active.Count > 0) { context.Unsupported("Expanded repeat boundaries leave this deletion inside an insertion; its history fragments retain no insertion membership."); }
            await SwitchLinkAsync(null).ConfigureAwait(false);
            using var history = new WordParagraph(writer, sourceFont, paragraphDefault, textDefault, trackScripts, bindStyles, revisions, source, links, combinationIds, budget, context);
            history.hiddenTextLineHeight = hiddenTextLineHeight.ForNestedContent();
            history.namedNoteParagraphPaint = paint;
            history.style = sourceStyle; history.link = sourceLink; history.content = sourceContent && precedingRawSpace != RawSpaceState.Written; history.textScript = sourceScript;
            if (precedingRawSpace == RawSpaceState.Trimmed)
            { history.pendingSpace = (paint is null ? sourceFont : history.EffectiveFont, sourceStyle, sourceLink, false); }
            await write(history).ConfigureAwait(false); await history.FinishAsync().ConfigureAwait(false);
            hiddenTextLineHeight.ObserveOpaqueContent(history.hiddenTextLineHeight.HasHiddenText);
        }
    }

    public async Task NextDeletedParagraphAsync()
    {
        await FinishAsync().ConfigureAwait(false); content = false; fragmentWritten = false; fragmentRawSpace = false; textScript = TextScript.Latin;
        terminalLine = new TerminalLine(null);
    }

    public async Task FinishDeletedFragmentAsync()
    {
        // The last deletion paragraph is a fragment whose closing tag is stripped
        // by ODF reconstruction; its final raw space is not a paragraph terminator.
        if (buffer.Length != 0 || fragmentWritten || fragmentRawSpace) { await FlushSpaceAsync().ConfigureAwait(false); }
        await FinishAsync().ConfigureAwait(false);
        if (GroupedDeletion)
        {
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            GroupedDeletionParagraph = null;
            GroupedDeletionAllowsStyledGetters = false;
            GroupedDeletionAllowsNotes = false;
            GroupedDeletionAllowsLinkFields = false;
            CrossingComments = null;
        }
    }

    public bool GroupedDeletion => GroupedDeletionParagraph.HasValue;
    public XmlSourcePosition? GroupedDeletionParagraph { get; private set; }
    public bool GroupedDeletionAllowsStyledGetters { get; private set; }
    public bool GroupedDeletionAllowsNotes { get; private set; }
    public bool GroupedDeletionAllowsLinkFields { get; private set; }
    public CrossingCommentStarts? CrossingComments { get; private set; }

    public async Task BeginGroupedDeletionAsync(XmlSourcePosition paragraph, CrossingCommentStarts? crossingComments,
        bool allowsStyledGetters, bool allowsNotes, bool allowsLinkFields)
    {
        if (deletion is null || revisions is null || GroupedDeletion)
        { throw new InvalidOperationException("The grouped deletion requires one owned historical fragment."); }
        // Keep historical runs and their editable anchors in one native revision.
        await revisions.Next(deletion).StartAsync(writer).ConfigureAwait(false);
        GroupedDeletionParagraph = paragraph;
        GroupedDeletionAllowsStyledGetters = allowsStyledGetters;
        GroupedDeletionAllowsNotes = allowsNotes;
        GroupedDeletionAllowsLinkFields = allowsLinkFields;
        CrossingComments = crossingComments;
    }

    private void GrowMarkers()
    {
        if (markers.Count != markers.Capacity) { return; }
        var capacity = markers.Capacity == 0 ? 4 : checked(markers.Capacity * 2);
        Admit(frames.Capacity, capacity); markers.Capacity = capacity;
    }

    public async Task DrawingAsync(WordDrawingFrame frame)
    {
        if (frame.Inline)
        {
            whitespaceLineHeight.ObserveInlineMetrics();
            try
            {
                CheckOpaqueAutomaticIndentLeader();
                await FlushSpaceAsync().ConfigureAwait(false);
                await DrawAsync(frame, link).ConfigureAwait(false);
                content = true;
            }
            finally { frame.Dispose(); }
        }
        else if (pendingSpace is null)
        {
            try { await DrawAsync(frame, link).ConfigureAwait(false); }
            finally { frame.Dispose(); }
        }
        else
        {
            try
            {
                GrowMarkers(); markers.Add((null, false, link, frame, null, null, null));
            }
            catch { frame.Dispose(); throw; }
        }
    }

    public async Task EquationAsync(WordEquation equation)
    {
        if (EffectiveFont.Hidden == true)
        {
            context.Unsupported("An equation in hidden text has no qualified native visibility mapping and is omitted.");
            return;
        }
        whitespaceLineHeight.ObserveInlineMetrics();
        CheckOpaqueAutomaticIndentLeader();
        hiddenTextLineHeight.ObserveOpaqueContent(false);
        await FlushSpaceAsync().ConfigureAwait(false);
        await EndCombinationAsync().ConfigureAwait(false);
        await SwitchLinkAsync(link).ConfigureAwait(false);
        if (pendingNoteNumberGap) { ReportNoteNumberGap(); }
        terminalLine = null;
        await StartRevisionScopeAsync().ConfigureAwait(false);
        await equation.WriteAsync(writer, context, EffectiveFont.Size?.Value ?? TextStyles.InitialFontSize.Value).ConfigureAwait(false);
        await EndRevisionScopeAsync().ConfigureAwait(false);
        content = fragmentWritten = true;
    }

    public async Task NoteDrawingAsync(WordDrawingFrame frame, PackageImages images, bool rectangle)
    {
        if (frame is WordShapeFrame shape)
        {
            using (shape)
            {
                if (rectangle && shape is { Inline: true, Width: > 0, Height: > 0, Shadow: null, Baseline: 0 }
                    && shape.Drawing.Content is WordPrimitive
                    { Preset: "rect", CornerRadius: null or 0, Label: null, FlipHorizontal: false, FlipVertical: false }
                    && shape.Format is { Background: null or "transparent", HasVisibleBorder: false,
                        ImageOpacity: null or 100000, Vertical: null or "bottom", VerticalRelative: null or "baseline",
                        Left: null or 0, Right: null or 0, Top: null or 0, Bottom: null or 0 }
                    && shape.Format.ImageCrop is not { IsEmpty: false }
                    && shape.Format.Shape is { Fill: "solid", FillColor: { } color, FillOpacity: null or 100000,
                        Stroke: "none", GrowHeight: not true, GrowWidth: not true })
                {
                    context.Unsupported("Word cannot render native shapes in footnotes or endnotes reliably. Lossy conversion retains the inline rectangle as an SVG picture without native shape editing.");
                    var image = images.AddGeneratedRectangle(shape.Width, shape.Height, color);
                    var picture = new ImageFrame(context.Reserve(budget, 1024))
                    {
                        Image = new(image, null), Id = shape.Id, Name = shape.Name, Title = shape.Title, Description = shape.Description,
                        Anchor = shape.Anchor, Width = shape.Width, Height = shape.Height, X = shape.X, Y = shape.Y,
                        Format = shape.Format, HorizontalRelative = shape.HorizontalRelative, VerticalRelative = shape.VerticalRelative,
                        Baseline = shape.Baseline, ZOrder = shape.ZOrder
                    };
                    await DrawingAsync(picture).ConfigureAwait(false);
                    return;
                }
                context.Unsupported("Word cannot render native shapes in footnotes or endnotes reliably. The drawing is omitted and its visible label text is retained in the note.");
                using var scratch = context.Reserve(budget, 64 * 1024);
                var characters = new char[4096];
                var groups = new Stack<(WordGroup Group, int Next)>();
                var sawText = false;
                await AppendLabelAsync(shape.Drawing).ConfigureAwait(false);
                while (groups.TryPop(out var state))
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (state.Next >= state.Group.Members.Count) { continue; }
                    groups.Push((state.Group, state.Next + 1));
                    await AppendLabelAsync(state.Group.Members[state.Next]).ConfigureAwait(false);
                }
                if (sawText) { await TokenAsync("br", false).ConfigureAwait(false); }

                async Task AppendLabelAsync(WordDrawingMember member)
                {
                    if (member.Content is WordGroup group)
                    {
                        context.Grow(scratch, 64 * 1024 + (groups.Count + 1L) * 64);
                        groups.Push((group, 0));
                        return;
                    }
                    if (member.Content is not WordPrimitive { Label: { } label }) { return; }
                    using var stream = label.Open();
                    using var reader = XmlReader.Create(stream, new XmlReaderSettings
                    { Async = true, ConformanceLevel = ConformanceLevel.Fragment, DtdProcessing = DtdProcessing.Prohibit });
                    var newLine = true;
                    while (!reader.EOF)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != DocxWriter.Main)
                        { await reader.ReadAsync().ConfigureAwait(false); continue; }
                        if (reader.LocalName is "rt" or "pPr" or "rPr" or "drawing")
                        { await reader.SkipAsync().ConfigureAwait(false); continue; }
                        if (reader.LocalName == "p") { newLine = true; }
                        var token = reader.LocalName;
                        if (token is "t" or "tab" or "br")
                        {
                            if (newLine) { await TokenAsync("br", false).ConfigureAwait(false); newLine = false; }
                            sawText = true;
                            if (token == "t" && !reader.IsEmptyElement)
                            {
                                await reader.ReadAsync().ConfigureAwait(false);
                                int read;
                                while (reader.NodeType is XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace
                                    && (read = await reader.ReadValueChunkAsync(characters, 0, characters.Length).ConfigureAwait(false)) != 0)
                                { await LiteralAsync(characters.AsMemory(0, read), false).ConfigureAwait(false); }
                            }
                            else if (token != "t") { await TokenAsync(token, false).ConfigureAwait(false); }
                        }
                        await reader.ReadAsync().ConfigureAwait(false);
                    }
                }
            }
            return;
        }
        if (!frame.Inline)
        {
            try { context.Unsupported("Word lays out pictures in footnotes and endnotes inline. The picture is retained inline with the note text."); }
            catch { frame.Dispose(); throw; }
            frame.Anchor = "as-char";
        }
        await DrawingAsync(frame).ConfigureAwait(false);
    }

    private async Task DrawAsync(WordDrawingFrame frame, WordHyperlink? hyperlink)
    {
        await EndCombinationAsync().ConfigureAwait(false);
        await SwitchLinkAsync(hyperlink).ConfigureAwait(false);
        await StartRunAsync().ConfigureAwait(false);
        var format = EffectiveFont;
        if (frame.Inline) { hiddenTextLineHeight.ObserveOpaqueContent(format.Hidden == true); }
        await WritePropertiesAsync(format, style, frame.Baseline, false, null).ConfigureAwait(false);
        if (frame is ImageFrame picture) { links.UseImage(picture.Image); }
        else if (frame is WordShapeFrame shape)
        {
            foreach (var member in shape.EmbeddedFrames)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (member is ImageFrame image) { links.UseImage(image.Image); }
            }
        }
        await WordDrawingWriter.WriteAsync(writer, frame, links.DrawingRelationship(hyperlink), hyperlink, context).ConfigureAwait(false);
        await EndRunAsync().ConfigureAwait(false);
        if (frame is WordShapeFrame textFrame)
        {
            foreach (var detached in textFrame.DetachedPictures)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                links.UseImage(detached.Image);
                await StartRunAsync().ConfigureAwait(false);
                await WritePropertiesAsync(format, style, detached.Baseline, false, null).ConfigureAwait(false);
                await WordDrawingWriter.WriteAsync(writer, detached, null, null, context).ConfigureAwait(false);
                await EndRunAsync().ConfigureAwait(false);
            }
        }
    }

    public async Task CharactersAsync(string text)
    {
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is not (' ' or '\t' or '\r' or '\n')) { continue; }
            await LiteralAsync(text.AsMemory(start, index - start), UseNamedRunFormattingHere).ConfigureAwait(false);
            if (deletion is not null && content) { fragmentRawSpace = true; }
            if (content && pendingSpace is null) { pendingSpace = (EffectiveFont, style, link, UseNamedRunFormattingHere); }
            start = index + 1;
        }
        await LiteralAsync(text.AsMemory(start), UseNamedRunFormattingHere).ConfigureAwait(false);
    }

    private async Task LiteralAsync(ReadOnlyMemory<char> text, bool namedRunFormatting)
    {
        if (text.Length == 0) { return; }
        await FlushSpaceAsync().ConfigureAwait(false);
        await AppendAsync(text, EffectiveFont, style, link, namedRunFormatting).ConfigureAwait(false);
        content = true;
    }

    public async Task SpacesAsync(long count)
    {
        await FlushSpaceAsync().ConfigureAwait(false);
        // A repeated space token does not allocate an array proportional to the repetition.
        var spaces = new string(' ', (int)Math.Min(count, 4096));
        while (count > 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var length = (int)Math.Min(count, spaces.Length);
            await AppendAsync(spaces.AsMemory(0, length), EffectiveFont, style, link, UseNamedRunFormattingHere).ConfigureAwait(false);
            count -= length;
        }
        content = true;
    }

    public async Task TokenAsync(string token, bool authored)
    {
        if (token == "br") { pendingAutomaticIndent = false; }
        else { CheckOpaqueAutomaticIndentLeader(); }
        await FlushSpaceAsync().ConfigureAwait(false);
        await EndCombinationAsync().ConfigureAwait(false);
        await SwitchLinkAsync(link).ConfigureAwait(false);
        var precedingLine = terminalLine;
        var effective = EffectiveFont;
        whitespaceLineHeight.ObserveToken(effective, token == "tab", authored && token == "br");
        hiddenTextLineHeight.ObserveToken(effective, token == "br");
        // A leading break ends the marker-only first line of a start-aligned note.
        if (token == "br") { pendingNoteNumberGap = false; }
        await StartRunAsync().ConfigureAwait(false);
        var history = authored ? PriorRun(PreviousRunFont(), false) : null;
        var emitted = token == "tab" && useNamedEmphasis && UseNamedRunFormattingHere ? InheritEmphasis(effective) : effective;
        if (token == "br" && authored && useNamedLatinBreakSize && UseNamedRunFormattingHere
            && textScript == TextScript.Latin && link is null && history is null && emitted.Position is null)
        { emitted = emitted with { Size = null }; }
        await WritePropertiesAsync(emitted, style, 0, false, null, false, history).ConfigureAwait(false);
        await DocxWriter.Start(writer, token).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await EndRunAsync().ConfigureAwait(false);
        terminalLine = token == "br" ? new TerminalLine(effective) : precedingLine?.WithWhitespace(effective);
        content = true;
        textScript = TextScript.Latin;
    }

    public async Task RubyAsync(string? alignment, string guide, WordRunFormat guidePatch, string? guideStyle,
        Func<WordParagraph, Task> writeBase)
    {
        CheckOpaqueAutomaticIndentLeader();
        whitespaceLineHeight.ObserveOpaqueContent();
        var continued = content && pendingSpace is null;
        await FlushSpaceAsync().ConfigureAwait(false);
        await EndCombinationAsync().ConfigureAwait(false);
        await SwitchLinkAsync(link).ConfigureAwait(false);

        var baseFont = EffectiveFont;
        var guideFont = (baseFont with
        {
            Size = GuideDefault(baseFont.Size),
            AsianSize = baseFont.AsianSize is { } asian ? GuideDefault(asian) : null,
            ComplexSize = baseFont.ComplexSize is { } complex ? GuideDefault(complex) : null
        }).Overlay(guidePatch);
        var baseSize = baseFont.Size?.HalfPoints ?? 24;
        var guideScript = OdfTextScript.Advance(Rune.GetRuneAt(guide, 0), TextScript.Latin);
        var (guideSize, language) = guideScript switch
        {
            TextScript.Asian => (guideFont.AsianSize ?? guideFont.Size, guideFont.AsianLanguage),
            TextScript.Complex => (guideFont.ComplexSize ?? guideFont.Size, guideFont.ComplexLanguage),
            _ => (guideFont.Size, guideFont.LatinLanguage)
        };
        var halfPoints = guideSize?.HalfPoints ?? 12;
        await StartRunAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "ruby").ConfigureAwait(false);
        await DocxWriter.Start(writer, "rubyPr").ConfigureAwait(false);
        await DocxWriter.Value(writer, "rubyAlign", alignment ?? "left").ConfigureAwait(false);
        await DocxWriter.Value(writer, "hps", halfPoints.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await DocxWriter.Value(writer, "hpsRaise", baseSize.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await DocxWriter.Value(writer, "hpsBaseText", baseSize.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        await DocxWriter.Value(writer, "lid", language.Value ?? "und").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "rt").ConfigureAwait(false);
        using (var guideParagraph = new WordParagraph(writer, guideFont, paragraphDefault, textDefault, true, bindStyles, null, null, links, combinationIds, budget, context))
        {
            guideParagraph.style = guideStyle;
            guideParagraph.rubyText = true;
            await guideParagraph.LiteralAsync(guide.AsMemory(), false).ConfigureAwait(false);
            await guideParagraph.FinishAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "rubyBase").ConfigureAwait(false);
        using (var baseParagraph = new WordParagraph(writer, font, paragraphDefault, textDefault, trackScripts, bindStyles, null, null, links, combinationIds, budget, context))
        {
            baseParagraph.hiddenTextLineHeight = hiddenTextLineHeight.ForNestedContent();
            baseParagraph.style = style;
            baseParagraph.rubyText = true;
            baseParagraph.content = continued;
            baseParagraph.textScript = textScript;
            await writeBase(baseParagraph).ConfigureAwait(false);
            if (baseParagraph.pendingSpace is { } trailing) { pendingSpace = (trailing.Font, trailing.Style, link, false); }
            await baseParagraph.FinishAsync().ConfigureAwait(false);
            hiddenTextLineHeight.ObserveOpaqueContent(guideFont.Hidden == true || baseParagraph.hiddenTextLineHeight.HasHiddenText);
            textScript = baseParagraph.textScript;
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await EndRunAsync().ConfigureAwait(false);
        content = true;

        static OdtFontSize GuideDefault(OdtFontSize? size) => new(Math.Max(2, (size?.Value ?? 24) / 2), FontSizeKind.Absolute);
    }

    public async Task NoteAsync(DocumentNote note, WordRunFormat patch, string? citationStyle, bool body)
    {
        if (note.Mark is null) { whitespaceLineHeight.ObserveInlineMetrics(); }
        else { whitespaceLineHeight.ObserveOpaqueContent(); }
        await FlushSpaceAsync().ConfigureAwait(false);
        await EndCombinationAsync().ConfigureAwait(false);
        await SwitchLinkAsync(link).ConfigureAwait(false);
        if (body) { await DocxWriter.Start(writer, "r").ConfigureAwait(false); }
        else { await StartRunAsync().ConfigureAwait(false); }
        var noteFont = EffectiveFont.Overlay(patch);
        if (!body && GroupedDeletionAllowsNotes && style is not null && citationStyle is not null && style != citationStyle)
        { context.Unsupported("A historical note anchor's named character style is stored as direct formatting alongside the native note-reference style."); }
        hiddenTextLineHeight.ObserveOpaqueContent(noteFont.Hidden == true);
        if (note.Mark is null) { RequireOrdinaryText(noteFont); }
        await WritePropertiesAsync(note.Mark is { } label ? noteFont.ForLabel(label, context) : noteFont, citationStyle ?? style, 0, citationStyle is null, null).ConfigureAwait(false);
        if (!body || note.Mark is null)
        {
            await DocxWriter.Start(writer, (note.Endnote ? "endnote" : "footnote") + (body ? "Ref" : "Reference")).ConfigureAwait(false);
            if (!body)
            {
                await DocxWriter.Attribute(writer, "id", note.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);
                if (note.Mark is not null) { await DocxWriter.Attribute(writer, "customMarkFollows", "1").ConfigureAwait(false); }
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (note.Mark is { } mark)
        {
            await DocxWriter.Start(writer, deletion is null || body ? "t" : "delText").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve").ConfigureAwait(false);
            await writer.WriteStringAsync(mark).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
            if (trackScripts) { foreach (var rune in mark.EnumerateRunes()) { textScript = OdfTextScript.Advance(rune, textScript); } }
        }
        if (body) { await writer.WriteEndElementAsync().ConfigureAwait(false); }
        else { await EndRunAsync().ConfigureAwait(false); }
        terminalLine = null;
        content = true;
    }

    public void CheckNoteNumberGap(bool needsFirstLineContent)
    {
        if (needsFirstLineContent) { pendingNoteNumberGap = true; }
        else { ReportNoteNumberGap(); }
    }

    private void ReportNoteNumberGap()
    {
        pendingNoteNumberGap = false;
        context.Unsupported("Word can omit Writer's automatic gap after a note number in a hanging paragraph. The note mark, text and indentation are retained.");
    }

    public async Task BeginFieldAsync(WordField? field)
    {
        CheckOpaqueAutomaticIndentLeader();
        whitespaceLineHeight.ObserveOpaqueContent();
        await FlushSpaceAsync().ConfigureAwait(false);
        await EndCombinationAsync().ConfigureAwait(false);
        await SwitchLinkAsync(link).ConfigureAwait(false);
        if (field is not null)
        {
            var format = EffectiveFont;
            hiddenTextLineHeight.ObserveOpaqueContent(format.Hidden == true);
            await WriteFieldStartAsync(field, formatFieldRuns: true).ConfigureAwait(false);
        }
        // ODF's interoperability whitespace rule treats an opaque field as an inline
        // content boundary, including an empty cached result. Its own text is literal.
        terminalLine = null;
        content = true;
    }

    public Task FieldCharactersAsync(string value) => LiteralAsync(value.AsMemory(), false);

    public async Task BeginIndexAsync(WordField field)
    {
        var previous = content;
        var previousLine = terminalLine;
        await BeginFieldAsync(field).ConfigureAwait(false);
        // Generated range markers are not an ODF inline whitespace boundary.
        content = previous;
        terminalLine = previousLine;
    }

    public async Task EndFieldAsync(WordField? field)
    {
        await EndCombinationAsync().ConfigureAwait(false);
        if (field is not null) { await FieldMarkerAsync("end", field, formatFieldRuns: true).ConfigureAwait(false); }
    }

    private async Task WriteFieldStartAsync(WordField field, bool formatFieldRuns)
    {
        await FieldMarkerAsync("begin", field, formatFieldRuns).ConfigureAwait(false);
        await StartRunAsync().ConfigureAwait(false);
        if (formatFieldRuns) { await WritePropertiesAsync(EffectiveFont, style, 0, false, null).ConfigureAwait(false); }
        await DocxWriter.Start(writer, deletion is null ? "instrText" : "delInstrText").ConfigureAwait(false);
        await writer.WriteAttributeStringAsync("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve").ConfigureAwait(false);
        await writer.WriteStringAsync(" ").ConfigureAwait(false);
        await writer.WriteStringAsync(field.Instruction).ConfigureAwait(false);
        await writer.WriteStringAsync(" ").ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await EndRunAsync().ConfigureAwait(false);
        await FieldMarkerAsync("separate", field, formatFieldRuns).ConfigureAwait(false);
    }

    private async Task FieldMarkerAsync(string type, WordField field, bool formatFieldRuns)
    {
        await StartRunAsync().ConfigureAwait(false);
        if (formatFieldRuns) { await WritePropertiesAsync(EffectiveFont, style, 0, false, null).ConfigureAwait(false); }
        await DocxWriter.Start(writer, "fldChar").ConfigureAwait(false);
        await DocxWriter.Attribute(writer, "fldCharType", type).ConfigureAwait(false);
        if (formatFieldRuns && type == "begin")
        {
            if (field.Locked) { await DocxWriter.Attribute(writer, "fldLock", "1").ConfigureAwait(false); }
            await DocxWriter.Attribute(writer, "dirty", field.Locked || !field.Dirty ? "0" : "1").ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false); await EndRunAsync().ConfigureAwait(false);
    }

    private async Task FlushSpaceAsync()
    {
        if (pendingSpace is not { } pending) { return; }
        pendingSpace = null;
        await AppendAsync(" ".AsMemory(), pending.Font, pending.Style, pending.Link, pending.NamedRunFormatting).ConfigureAwait(false);
        await FlushMarkersAsync(RawSpaceState.Written).ConfigureAwait(false);
    }

    private async Task AppendAsync(ReadOnlyMemory<char> text, WordRunFormat value, string? id, WordHyperlink? hyperlink, bool namedRunFormatting)
    {
        if (checkAutomaticIndent) { CheckAutomaticIndentText(value, id is not null || hyperlink is not null); }
        var combination = value.Combination.Active;
        if (activeCombination != combination)
        {
            if (collectingKumimoji && Rune.DecodeFromUtf16(text.Span, out var first, out _) == OperationStatus.Done
                && AttachesToPreviousGlyph(first))
            {
                ReportUnqualifiedKumimoji();
                await WriteKumimojiAsync(false).ConfigureAwait(false);
            }
            await EndCombinationAsync().ConfigureAwait(false);
            activeCombination = combination;
            if (combination.Mode is not null)
            {
                whitespaceLineHeight.ObserveOpaqueContent();
                if (rubyText || deletion is not null) { RequireOrdinaryText(value); }
                else if (combination.Mode == TextCombinationMode.Letters) { collectingKumimoji = true; }
                else { nativeCombination = new(combinationIds.Next(), combination.NativeBrackets(context)); }
            }
        }
        if (collectingKumimoji)
        {
            hiddenTextLineHeight.ObserveOpaqueContent(value.Hidden == true);
            text = text[(await ReadKumimojiAsync(text, value, id, hyperlink).ConfigureAwait(false))..];
        }
        if (nativeCombination is not null && combinedLatinLetters >= 0) { ObserveCombinationText(text.Span); }
        if (!text.IsEmpty) { await AppendRunAsync(text, value, id, hyperlink, namedRunFormatting).ConfigureAwait(false); }
    }

    public void TrackAutomaticIndent()
    {
        checkAutomaticIndent = true;
        pendingAutomaticIndent = true;
    }

    private void CheckOpaqueAutomaticIndentLeader()
    {
        if (!pendingAutomaticIndent) { return; }
        pendingAutomaticIndent = false;
        checkAutomaticIndent = false;
        context.Unsupported("Automatic first-line indentation has no qualified native mapping for this leading content. Lossy conversion retains the paragraph's native character indent.");
    }

    private void CheckAutomaticIndentText(WordRunFormat run, bool independentlyStyled)
    {
        if (pendingAutomaticIndent && (run.Hidden == true || run.Combination.Active.Mode is not null))
        {
            CheckOpaqueAutomaticIndentLeader();
            return;
        }
        pendingAutomaticIndent = false;
        // Writer can keep the paragraph font through edits of separate runs. Word uses the leading run.
        if (independentlyStyled || run.Hidden == true || run.Combination.Active.Mode is not null)
        {
            checkAutomaticIndent = false;
            context.Unsupported("Independently styled text can change automatic first-line indentation in Word after edits. Lossy conversion retains the paragraph's native character indent.");
        }
    }

    private async Task AppendRunAsync(ReadOnlyMemory<char> text, WordRunFormat value, string? id, WordHyperlink? hyperlink, bool namedRunFormatting)
    {
        if (bufferedFont != value || bufferedStyle != id || !ReferenceEquals(bufferedLink, hyperlink)
            || bufferedNamedRunFormatting != namedRunFormatting)
        {
            await FlushRunAsync().ConfigureAwait(false);
            bufferedFont = value;
            bufferedNamedRunFormatting = namedRunFormatting;
            bufferedStyle = id;
            bufferedLink = hyperlink;
        }
        while (text.Length != 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(buffer.Length == 4096 ? 1 : 4096 - buffer.Length, text.Length);
            buffer.Append(text.Span[..count]);
            text = text[count..];
            if (buffer.Length >= 4096 && !char.IsHighSurrogate(buffer[^1])) { await FlushRunAsync().ConfigureAwait(false); }
        }
    }

    private void ObserveCombinationText(ReadOnlySpan<char> text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                combinedTrailingSpace |= combinedLatinLetters != 0;
                continue;
            }
            if (combinedTrailingSpace || OdfTextScript.Classify(rune) != TextScript.Latin || !Rune.IsLetterOrDigit(rune))
            {
                combinedLatinLetters = -1;
                break;
            }
            combinedLatinLetters = Math.Min(combinedLatinLetters + 1, 2);
        }
    }

    private async Task EndCombinationAsync()
    {
        if (collectingKumimoji) { await WriteKumimojiAsync(true).ConfigureAwait(false); }
        await FlushRunAsync().ConfigureAwait(false);
        if (nativeCombination is not null && combinedLatinLetters == 2)
        { context.Unsupported("Word displays an unbroken Latin word or number in one reduced line; its native combining group is retained."); }
        activeCombination = default;
        nativeCombination = null;
        combinedLatinLetters = 0;
        combinedTrailingSpace = false;
    }

    private void RequireOrdinaryText(WordRunFormat value)
    {
        if (value.Combination.Active.Mode is not null)
        { context.Unsupported("This inline content has no qualified text-combining layout; the content is retained."); }
    }

    private async Task FlushAsync()
    {
        if (collectingKumimoji && kumimoji is { Count: > 0 })
        {
            var completed = activeCombination != EffectiveFont.Combination.Active;
            if (!completed) { context.Unsupported("A native inline boundary interrupts the Kumimoji prefix; its text is retained as ordinary runs."); }
            await WriteKumimojiAsync(completed).ConfigureAwait(false);
        }
        await FlushRunAsync().ConfigureAwait(false);
    }

    private async Task FlushRunAsync()
    {
        if (buffer.Length == 0 || bufferedFont is null) { return; }
        await SwitchLinkAsync(bufferedLink).ConfigureAwait(false);
        var text = buffer.ToString();
        var asian = bufferedFont.NeedsAsianFormatting;
        var complex = bufferedFont.HasComplexFormatting;
        var previous = PreviousRunFont();
        var previousAsian = previous?.Font.NeedsAsianFormatting == true;
        var previousComplex = previous?.Font.HasComplexFormatting == true;
        if (!asian && !complex && !previousAsian && !previousComplex)
        {
            if (trackScripts) { foreach (var rune in text.EnumerateRunes()) { textScript = OdfTextScript.Advance(rune, textScript); } }
            await RunAsync(text, bufferedFont, bufferedStyle, TextScript.Latin).ConfigureAwait(false);
        }
        else
        {
            // The paragraph owner covers this bounded snapshot, one substring and the
            // selected formats through each awaited write; source text never accumulates.
            var asianFont = asian ? bufferedFont.ForAsian() : bufferedFont;
            var asianId = asian ? DocxWriter.AsianStyleId(bufferedStyle) : bufferedStyle;
            var complexFont = complex ? ComplexFont(bufferedFont) : bufferedFont;
            var start = 0;
            while (start < text.Length)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var end = Segment(start, out var script);
                var selected = script == TextScript.Asian ? asianFont : script == TextScript.Complex ? complexFont : bufferedFont;
                await RunAsync(start == 0 && end == text.Length ? text : text[start..end], selected,
                    script == TextScript.Asian ? asianId : bufferedStyle, script).ConfigureAwait(false);
                start = end;
            }
            int Segment(int start, out TextScript selectedScript)
            {
                var end = start; selectedScript = TextScript.Latin;
                while (end < text.Length)
                {
                    if (Rune.DecodeFromUtf16(text.AsSpan(end), out var rune, out var consumed) != OperationStatus.Done)
                    { context.Invalid("A text run contains an incomplete Unicode scalar."); }
                    var script = OdfTextScript.Advance(rune, textScript);
                    var selected = script == TextScript.Asian && (asian || previousAsian) ? TextScript.Asian
                        : script == TextScript.Complex && (complex || previousComplex) ? TextScript.Complex : TextScript.Latin;
                    if (end == start) { selectedScript = selected; }
                    else if (selected != selectedScript) { break; }
                    textScript = script; end += consumed;
                }
                return end;
            }
        }
        buffer.Clear();

        async Task RunAsync(string text, WordRunFormat format, string? id, TextScript script)
        {
            whitespaceLineHeight.ObserveText(text, format);
            hiddenTextLineHeight.ObserveText(text, format, nativeCombination is not null);
            var precedingLine = terminalLine;
            await StartRunAsync().ConfigureAwait(false);
            var previousRun = previous;
            if (previousRun is { } prior)
            {
                if (script == TextScript.Asian && previousAsian)
                { prior = (prior.Font.ForAsian(), DocxWriter.AsianStyleId(prior.Style)); }
                else if (script == TextScript.Complex && previousComplex) { prior.Font = ComplexFont(prior.Font); }
                prior.Font = prior.Font.ForTextCase(text, context);
                previousRun = prior;
            }
            var history = PriorRun(previousRun, script == TextScript.Complex && previousComplex);
            var emitted = format.ForTextCase(text, context);
            var inheritsFace = useNamedBodyFace && id is null && bufferedLink is null && nativeCombination is null;
            if (bufferedNamedRunFormatting && useNamedParagraphFace && id is null && bufferedLink is null && nativeCombination is null)
            {
                emitted = emitted with { Font = null };
                if (useNamedParagraphLatinSize && script == TextScript.Latin) { emitted = emitted with { Size = null }; }
            }
            if (useNamedLatinSize && bufferedNamedRunFormatting && script == TextScript.Latin
                && bufferedLink is null && nativeCombination is null && emitted.Position is null && history is null
                && OdfTextScript.Next(text, TextScript.Latin, context) == (text.Length, TextScript.Latin))
            { emitted = emitted with { Size = null }; }
            if ((bufferedNamedRunFormatting && useNamedEmphasis || inheritsFace) && script == TextScript.Latin
                && OdfTextScript.Next(text, TextScript.Latin, context) == (text.Length, TextScript.Latin))
            {
                if (bufferedNamedRunFormatting && useNamedEmphasis) { emitted = InheritEmphasis(emitted); }
                if (inheritsFace) { emitted = emitted with { Font = null }; }
            }
            if (bufferedLink?.PaintStyle is { Resolved.Run: { } linkPaint } linkStyle && id == linkStyle.Id
                && nativeCombination is null && emitted.Shadow is null && emitted.Relief is null && emitted.Outline is not true
                && (emitted.Color, emitted.AutomaticColor, emitted.Opacity) == (linkPaint.Color, linkPaint.AutomaticColor, linkPaint.Opacity)
                && emitted.Underline with { Type = emitted.Underline.Type ?? OdfLineType.Single }
                    == linkPaint.Underline with { Type = linkPaint.Underline.Type ?? OdfLineType.Single })
            { emitted = emitted with { Color = null, AutomaticColor = null, Opacity = null, Underline = default }; }
            if (useNamedParagraphAsianFace && bufferedNamedRunFormatting && bufferedStyle is null
                && bufferedLink is null && nativeCombination is null && script == TextScript.Asian)
            {
                // The Asian variant snapshots the face again. The run carries its script-specific size.
                id = null;
                emitted = emitted with { AsianFont = null };
            }
            if ((useNamedParagraphComplexSize || useNamedParagraphKerning) && bufferedNamedRunFormatting && id is null
                && bufferedLink is null && nativeCombination is null)
            {
                emitted = emitted with
                {
                    ComplexSize = useNamedParagraphComplexSize ? null : emitted.ComplexSize,
                    Kerning = useNamedParagraphKerning && emitted.Kerning is true ? null : emitted.Kerning
                };
            }
            await WritePropertiesAsync(emitted, id, 0, false, nativeCombination,
                script == TextScript.Complex && complex, history).ConfigureAwait(false);
            await DocxWriter.Start(writer, deletion is null || deletion.Moved ? "t" : "delText").ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve").ConfigureAwait(false);
            await writer.WriteStringAsync(text).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false); await EndRunAsync().ConfigureAwait(false);
            if (precedingLine is { } line && text.AsSpan().Trim(' ').IsEmpty)
            { terminalLine = line.WithWhitespace(format); }
        }

        static WordRunFormat ComplexFont(WordRunFormat value)
        {
            if (value.NeedsComplexPosition) { value = value.ForComplexPosition(); }
            return value.ComplexSize is null ? value with { ComplexSize = TextStyles.InitialFontSize } : value;
        }
    }

    public async Task FinishAsync()
    {
        pendingSpace = null;
        await EndCombinationAsync().ConfigureAwait(false);
        await FlushMarkersAsync(RawSpaceState.Trimmed).ConfigureAwait(false);
        await SwitchLinkAsync(null).ConfigureAwait(false);
    }

    public void CheckTerminalLine(WordLineSpacing? spacing, WordRunFormat baseFont, WordRunFormat? markFont,
        bool useBreakFont, bool useMarkFont, bool hiddenMark = false)
    {
        if (terminalLine is not { } line || spacing is { Rule: WordLineSpacingRule.Exact }) { return; }
        var baseline = paragraphDefault.Overlay(baseFont);
        if (hiddenMark)
        {
            if (line.WhitespaceFont is { } whitespace &&
                (line.AmbiguousWhitespace || !SameLineFace(whitespace, baseline) || !SameLineSize(whitespace, baseline)))
            { context.Unsupported("Word can ignore the font metrics of styled whitespace before a hidden paragraph mark. The whitespace and mark formatting are retained."); }
            return;
        }
        var marker = markFont is null ? baseline : baseline.Overlay(markFont);
        var source = line.WhitespaceFont ?? baseline;
        if (line.WhitespaceFont is null && line.BreakFont is { } beforeBreak)
        {
            if (useBreakFont && !line.BookmarkAfterBreak) { source = beforeBreak; }
            else if (useMarkFont) { source = marker; }
        }
        if (line.AmbiguousWhitespace || !SameLineFace(source, marker) || !SameLineSize(source, marker))
        { context.Unsupported("Word uses paragraph-mark metrics for the final empty line. The source line break, whitespace and mark formatting are retained."); }
    }

    private static bool SameLineFace(WordRunFormat left, WordRunFormat right) =>
        SameLineTypeface(left, right) && left.Hidden.GetValueOrDefault() == right.Hidden.GetValueOrDefault();

    private static bool SameLineTypeface(WordRunFormat left, WordRunFormat right) =>
        StringComparer.OrdinalIgnoreCase.Equals(left.Font, right.Font) &&
        StringComparer.OrdinalIgnoreCase.Equals(left.AsianFont ?? left.Font, right.AsianFont ?? right.Font) &&
        StringComparer.OrdinalIgnoreCase.Equals(left.ComplexFont ?? left.Font, right.ComplexFont ?? right.Font) &&
        left.Bold.GetValueOrDefault() == right.Bold.GetValueOrDefault() &&
        left.Italic.GetValueOrDefault() == right.Italic.GetValueOrDefault() &&
        (left.AsianBold ?? left.Bold).GetValueOrDefault() == (right.AsianBold ?? right.Bold).GetValueOrDefault() &&
        (left.AsianItalic ?? left.Italic).GetValueOrDefault() == (right.AsianItalic ?? right.Italic).GetValueOrDefault() &&
        (left.ComplexBold ?? left.Bold).GetValueOrDefault() == (right.ComplexBold ?? right.Bold).GetValueOrDefault() &&
        (left.ComplexItalic ?? left.Italic).GetValueOrDefault() == (right.ComplexItalic ?? right.Italic).GetValueOrDefault() &&
        left.Position == right.Position;

    private static bool SameLineSize(WordRunFormat left, WordRunFormat right) =>
        left.Size?.HalfPoints == right.Size?.HalfPoints &&
        (left.AsianSize ?? left.Size)?.HalfPoints == (right.AsianSize ?? right.Size)?.HalfPoints &&
        (left.ComplexSize ?? left.Size)?.HalfPoints == (right.ComplexSize ?? right.Size)?.HalfPoints;

    private static bool AtLeastAsLarge(WordRunFormat left, WordRunFormat right) =>
        left.Size?.HalfPoints >= right.Size?.HalfPoints &&
        (left.AsianSize ?? left.Size)?.HalfPoints >= (right.AsianSize ?? right.Size)?.HalfPoints &&
        (left.ComplexSize ?? left.Size)?.HalfPoints >= (right.ComplexSize ?? right.Size)?.HalfPoints;

    private readonly record struct TerminalLine(WordRunFormat? BreakFont)
    {
        public WordRunFormat? WhitespaceFont { get; init; }
        public bool AmbiguousWhitespace { get; init; }
        public bool BookmarkAfterBreak { get; init; }

        public TerminalLine WithWhitespace(WordRunFormat font)
        {
            if (WhitespaceFont is not { } previous) { return this with { WhitespaceFont = font }; }
            if (SameLineFace(previous, font))
            {
                if (SameLineSize(previous, font) || AtLeastAsLarge(previous, font)) { return this; }
                if (AtLeastAsLarge(font, previous)) { return this with { WhitespaceFont = font }; }
            }
            return this with { AmbiguousWhitespace = true };
        }
    }

    private async Task FlushMarkersAsync(RawSpaceState precedingRawSpace)
    {
        if (markers.Count == 0) { return; }
        await FlushAsync().ConfigureAwait(false);
        foreach (var marker in markers)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (marker.History is { } history) { await history(precedingRawSpace).ConfigureAwait(false); precedingRawSpace = RawSpaceState.None; }
            else if (marker.Drawing is { } image)
            {
                try { await DrawAsync(image, marker.Link).ConfigureAwait(false); }
                finally { image.Dispose(); }
            }
            else { await WriteMarkerAsync(marker.Bookmark, marker.End, marker.Link, marker.Comment, marker.Revision).ConfigureAwait(false); }
        }
        markers.Clear();
    }

    private async Task WriteMarkerAsync(DocumentBookmark? bookmark, bool end, WordHyperlink? hyperlink, (int Id, bool Range)? comment, RevisionSource? revision)
    {
        if (revision is not null)
        {
            if (revision.PreviousFormatting is not null)
            {
                if (end && !ReferenceEquals(formatting, revision))
                {
                    context.Unsupported("An expanded formatting range end has no matching start and is omitted.");
                    return;
                }
                if (!end && formatting is not null)
                {
                    context.Unsupported("Overlapping expanded formatting ranges have no qualified native mapping; the outer history is retained.");
                    return;
                }
                formatting = end ? null : revision;
                if (revision.PriorInsertion is null) { return; }
            }
            if (end)
            {
                var membership = revisionMembership ?? throw new InvalidOperationException("Revision membership requires its owner.");
                if (membership.Nodes.Remove(revision, out var node)) { membership.Active.Remove(node); }
            }
            else { AddRevision(revision); }
        }
        else if (comment is { } anchor)
        {
            await SwitchLinkAsync(hyperlink).ConfigureAwait(false);
            var id = anchor.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (anchor.Range)
            {
                await StartRevisionScopeAsync().ConfigureAwait(false);
                await DocxWriter.Start(writer, end ? "commentRangeEnd" : "commentRangeStart").ConfigureAwait(false);
                await DocxWriter.Attribute(writer, "id", id).ConfigureAwait(false); await writer.WriteEndElementAsync().ConfigureAwait(false);
                await EndRevisionScopeAsync().ConfigureAwait(false);
            }
            if (!anchor.Range || end)
            {
                await StartRunAsync().ConfigureAwait(false); await DocxWriter.Start(writer, "commentReference").ConfigureAwait(false);
                await DocxWriter.Attribute(writer, "id", id).ConfigureAwait(false);
                await writer.WriteEndElementAsync().ConfigureAwait(false); await EndRunAsync().ConfigureAwait(false);
            }
        }
        else if (bookmark is null)
        {
            // Even a source link with no surviving character data retains its target.
            if (hyperlink is null || hyperlink.Emitted) { return; }
            await SwitchLinkAsync(hyperlink).ConfigureAwait(false);
            await SwitchLinkAsync(null).ConfigureAwait(false);
        }
        else
        {
            await SwitchLinkAsync(hyperlink).ConfigureAwait(false);
            await StartRevisionScopeAsync().ConfigureAwait(false);
            await DocumentLinks.WriteBookmarkAsync(writer, bookmark, end).ConfigureAwait(false);
            await EndRevisionScopeAsync().ConfigureAwait(false);
        }
    }

    private async Task SwitchLinkAsync(WordHyperlink? hyperlink)
    {
        if (ReferenceEquals(openLink, hyperlink)) { return; }
        if (openLink?.HistoricalField is { } previous)
        { await FieldMarkerAsync("end", previous, formatFieldRuns: false).ConfigureAwait(false); }
        else if (openLink is not null) { await writer.WriteEndElementAsync().ConfigureAwait(false); }
        openLink = hyperlink;
        if (hyperlink is null) { return; }
        if (hyperlink.HistoricalField is { } field)
        {
            // A native hyperlink element cannot be a child of a run deletion.
            await WriteFieldStartAsync(field, formatFieldRuns: false).ConfigureAwait(false);
            hyperlink.Emitted = true;
            return;
        }
        await DocxWriter.Start(writer, "hyperlink").ConfigureAwait(false);
        if (hyperlink.Relationship is { } relationship) { await writer.WriteAttributeStringAsync("r", "id", DocxWriter.Relationships, relationship).ConfigureAwait(false); }
        if (hyperlink.Anchor is { } anchor) { await DocxWriter.Attribute(writer, "anchor", anchor).ConfigureAwait(false); }
        if (hyperlink.Tooltip is { } tooltip) { await DocxWriter.Attribute(writer, "tooltip", tooltip).ConfigureAwait(false); }
        if (hyperlink.Frame is { } frame) { await DocxWriter.Attribute(writer, "tgtFrame", frame).ConfigureAwait(false); }
        hyperlink.Emitted = true;
    }

    private void Admit(int frameCapacity, int markerCapacity)
        => context.Grow(reservation, checked(64 * 1024 + frameCapacity * 1024L + markerCapacity * 512L + (revisionMembership?.Capacity ?? 0) * 256L));

    private void AddRevision(RevisionSource source)
    {
        var membership = revisionMembership ?? throw new InvalidOperationException("Revision membership requires its owner.");
        if (membership.Active.Count == membership.Capacity)
        {
            var capacity = membership.Capacity == 0 ? 4 : checked(membership.Capacity * 2);
            context.Grow(reservation, checked(64 * 1024 + frames.Capacity * 1024L + markers.Capacity * 512L + capacity * 256L));
            membership.Capacity = capacity;
        }
        membership.Nodes.Add(source, membership.Active.AddLast(source));
    }
    private async Task StartRevisionScopeAsync()
    {
        if (deletion is not null && !GroupedDeletion) { await (revisions ?? throw new InvalidOperationException("Deletion history requires its owner.")).Next(deletion).StartAsync(writer).ConfigureAwait(false); }
        if (revisionMembership is null) { return; }
        foreach (var source in revisionMembership.Active)
        { await (revisions ?? throw new InvalidOperationException("Revision membership requires its owner.")).NextRunInsertion(source).StartAsync(writer).ConfigureAwait(false); }
    }
    private async Task EndRevisionScopeAsync()
    { for (var i = 0; i < (revisionMembership?.Active.Count ?? 0) + (deletion is null || GroupedDeletion ? 0 : 1); i++) { await writer.WriteEndElementAsync().ConfigureAwait(false); } }
    private async Task StartRunAsync()
    {
        if (pendingNoteNumberGap) { ReportNoteNumberGap(); }
        terminalLine = null;
        await StartRevisionScopeAsync().ConfigureAwait(false);
        await DocxWriter.Start(writer, "r").ConfigureAwait(false);
        fragmentWritten = true;
    }
    private async Task EndRunAsync()
    { await writer.WriteEndElementAsync().ConfigureAwait(false); await EndRevisionScopeAsync().ConfigureAwait(false); }

    private sealed class RevisionMembership
    {
        public LinkedList<RevisionSource> Active { get; } = [];
        public Dictionary<RevisionSource, LinkedListNode<RevisionSource>> Nodes { get; } = [];
        public int Capacity { get; set; }
    }
    private enum RawSpaceState { None, Written, Trimmed }

    public void Dispose()
    {
        foreach (var marker in markers) { marker.Drawing?.Dispose(); }
        reservation.Dispose();
    }
    private Task WritePropertiesAsync(WordRunFormat value, string? id, int baseline, bool superscript, WordTextCombination? combination)
        => WritePropertiesAsync(value, id, baseline, superscript, combination, false, null);

    private Task WritePropertiesAsync(WordRunFormat value, string? id, int baseline, bool superscript, WordTextCombination? combination,
        bool complexScript, WordRunHistory? history)
    {
        value.ValidateLanguages(context);
        // Comment readers can drop runs carrying character-style references. Keep the
        // complete resolved formatting while omitting that optional native binding.
        return DocxWriter.WriteRunPropertiesAsync(writer, value, bindStyles ? id : null, baseline, superscript, combination, complexScript, history, context);
    }

    private (WordRunFormat Font, string Style)? PreviousRunFont()
    {
        if (formatting?.PreviousFormatting is not { } previous) { return null; }
        var font = textDefault.Overlay(paragraphSourceFont).Overlay(previous.Font);
        if (font.Combination.Active.Mode is not null || nativeCombination is not null || collectingKumimoji)
        {
            context.Unsupported("Text combining has no qualified formatting history; the current run is retained.");
            return null;
        }
        return (font, previous.Style);
    }

    private WordRunHistory? PriorRun((WordRunFormat Font, string Style)? previous, bool complexScript)
    {
        if (previous is not { } prior || formatting is not { } source) { return null; }
        prior.Font.ValidateLanguages(context);
        return new((revisions ?? throw new InvalidOperationException("Formatting history requires its owner.")).Next(source),
            prior.Font, prior.Style, complexScript) { StyleOnly = source.StyleOnlyHistory || source.PriorInsertion is not null };
    }

    public void UseNamedEmphasis() => useNamedEmphasis = true;
    public void UseNamedBodyFace() => useNamedBodyFace = true;
    public void UseNamedLatinSize(bool inheritLineBreakSize)
    {
        useNamedLatinSize = true;
        useNamedLatinBreakSize = inheritLineBreakSize;
    }
    public void UseNamedNoteParagraphPaint(WordRunFormat paint) => namedNoteParagraphPaint = paint;

    public void UseNamedParagraphFace(bool inheritAsianFace, bool inheritComplexSize, bool inheritKerning, bool inheritLatinSize)
    {
        useNamedParagraphFace = true;
        useNamedParagraphLatinSize = inheritLatinSize;
        useNamedParagraphAsianFace = inheritAsianFace;
        useNamedParagraphComplexSize = inheritComplexSize;
        useNamedParagraphKerning = inheritKerning;
    }

    private bool UseNamedRunFormattingHere => (useNamedEmphasis || useNamedParagraphFace) && frames.Count == 0
        || useNamedLatinSize && localRunSizeBarrier is null;
    private static WordRunFormat InheritEmphasis(WordRunFormat value)
        => value with { Bold = null, Italic = null, Color = null, AutomaticColor = null, Opacity = null };

    private WordRunFormat ResolvedFont => (style is null ? paragraphDefault : textDefault).Overlay(font);

    private WordRunFormat EffectiveFont
    {
        get
        {
            var effective = ResolvedFont;
            // Even equal automatic-style paint is authored separately from the named paragraph.
            var inheritsParagraph = namedNoteParagraphPaint is { } paint && !overridesParagraphPaint
                && effective.Color == paint.Color && effective.Opacity == paint.Opacity;
            // The paragraph can contribute opacity when a named character style does not set it.
            var inheritsCharacter = namedPaintOpacity == (effective.Opacity ?? 100000);
            return bindStyles && (inheritsParagraph || inheritsCharacter)
                && effective is { AutomaticColor: not true, Outline: not true, Relief: null or WordFontRelief.None, Shadow: null }
                ? effective with { Color = null, AutomaticColor = null, Opacity = null }
                : effective;
        }
    }
}
