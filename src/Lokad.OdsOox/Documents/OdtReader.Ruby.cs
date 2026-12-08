using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed partial class OdtReader
{
    private async Task<bool> WriteRubyAsync(XmlPart xml, XmlWriter writer, WordParagraph paragraph, WordParagraphFormat format,
        int leadingIndent, ParagraphContinuation? continuation, bool shapeLabel, int? anchorDepth, bool checkedTabGrid)
    {
        var rubyStyle = ReadRubyStyle(xml);
        var depth = xml.Reader.Depth;
        if (xml.Reader.IsEmptyElement || !await ReadRubyChildAsync(xml, depth).ConfigureAwait(false) || !xml.Is(OdfPackage.Text, "ruby-base"))
        { context.Invalid("A ruby annotation requires a base followed by a guide."); }
        xml.CheckAttributes();
        var baseDepth = xml.Reader.Depth;
        var native = !shapeLabel && deletionBody is null;
        var baseRuns = new List<RubyTextToken>();
        using var memory = context.Reserve(budget, 0);
        long characterCount = 0;
        var hasBaseCharacters = false;
        var hasBaseSpaces = false;
        var hasTab = false;
        if (!native)
        {
            context.Unsupported("Ruby guides in shape labels or deleted text have no qualified native mapping; the base is retained.");
            if (!xml.Reader.IsEmptyElement)
            {
                checkedTabGrid = await WriteInlineAsync(xml, writer, paragraph, format, leadingIndent, continuation,
                    shapeLabel, baseDepth, false, true, InlineHistoryPaint.None, anchorDepth, checkedTabGrid).ConfigureAwait(false);
            }
        }
        else if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var reader = xml.Reader;
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (reader.Depth == baseDepth) { break; }
                    if (xml.Reader.NamespaceURI == OdfPackage.Text && reader.LocalName == "span")
                    { AddToken(new(RubyTokenKind.EndSpan, reader.Depth, null, null, null, 0)); }
                }
                else if (xml.Is(OdfPackage.Text, "span"))
                {
                    var (font, id) = ReadInlineStyle(xml);
                    if (!reader.IsEmptyElement) { AddToken(new(RubyTokenKind.BeginSpan, reader.Depth, null, font, id, 0)); }
                }
                else if (xml.Is(OdfPackage.Text, "s"))
                {
                    AddToken(new(RubyTokenKind.Spaces, 0, null, null, null, ReadInlineSpaces(xml)));
                    hasBaseSpaces = true;
                    await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(OdfPackage.Text, "tab"))
                {
                    if (!checkedTabGrid)
                    {
                        CheckInlineTabGrid(format, leadingIndent, continuation?.List);
                        checkedTabGrid = true;
                    }
                    xml.CheckAttributes();
                    AddToken(new(RubyTokenKind.Tab, 0, null, null, null, 0));
                    hasTab = true;
                    await StyleReader().ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (reader.NodeType == XmlNodeType.Element)
                {
                    xml.Unsupported("A ruby base with non-character inline content has no qualified native guide; its base is converted as ordinary inline content.");
                    await ReplayAsync(paragraph, baseRuns).ConfigureAwait(false);
                    baseRuns.Clear();
                    checkedTabGrid = await WriteInlineAsync(xml, writer, paragraph, format, leadingIndent, continuation,
                        shapeLabel, baseDepth, true, true, InlineHistoryPaint.None, anchorDepth, checkedTabGrid).ConfigureAwait(false);
                    native = false;
                    break;
                }
                else if (IsRubyTextNode(reader.NodeType))
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        ReserveToken(count);
                        var text = xml.TextChunk(count);
                        if (text.IndexOfAnyExcept(" \t\r\n") >= 0) { hasBaseCharacters = true; }
                        baseRuns.Add(new(RubyTokenKind.Text, 0, new string(text), null, null, 0));
                    }
                }
            }
        }
        if (!await ReadRubyChildAsync(xml, depth).ConfigureAwait(false) || !xml.Is(OdfPackage.Text, "ruby-text"))
        { context.Invalid("A ruby annotation requires exactly one guide after its base."); }
        var (guideFont, guideStyle) = ReadInlineStyle(xml);
        var guide = await ReadRubyGuideAsync(xml, native ? memory : null).ConfigureAwait(false);
        if (await ReadRubyChildAsync(xml, depth).ConfigureAwait(false)) { context.Invalid("Unexpected element after a ruby guide."); }
        if (native)
        {
            var hasBaseText = hasBaseCharacters || hasBaseSpaces && !hasTab;
            if (!hasBaseText && guide.Length != 0)
            { context.Unsupported("A ruby guide without base text has no qualified Word layout and is omitted."); }
            if (!hasBaseText || guide.Length == 0) { await ReplayAsync(paragraph, baseRuns).ConfigureAwait(false); }
            else
            {
                if (hasTab)
                { context.Unsupported("Word places tabs and guides differently inside ruby. Lossy conversion retains the editable base, tabs and guide with native Word layout."); }
                var alignment = rubyStyle.RubyAlignment;
                if (rubyStyle.RubyPosition == RubyPlacement.Below)
                { context.Unsupported("Word does not reserve space below the ruby base; the guide is placed above the base."); }
                else if (rubyStyle.RubyPosition == RubyPlacement.InterCharacter)
                {
                    if (baseRuns is [{ Kind: RubyTokenKind.Text, Text: { Length: 1 } text }]
                        && text[0] is >= '一' and <= '鿿' && IsBopomofoSyllable(guide))
                    { alignment = "rightVertical"; }
                    else { context.Unsupported("This inter-character ruby has no qualified native right-side layout; the guide is placed above the base."); }
                }
                await paragraph.RubyAsync(alignment, guide, guideFont, guideStyle, target => ReplayAsync(target, baseRuns)).ConfigureAwait(false);
            }
        }
        return checkedTabGrid;

        void ReserveToken(int length)
        {
            characterCount = checked(characterCount + length);
            context.Grow(memory, checked(4096 + characterCount * 8 + (baseRuns.Count + 1L) * 256));
        }

        void AddToken(RubyTextToken token) { ReserveToken(0); baseRuns.Add(token); }
    }

    private static bool IsBopomofoSyllable(ReadOnlySpan<char> guide)
    {
        // The unmarked tone and a trailing tone mark use the same native guide carrier.
        if (guide[^1] is '\u02CA' or '\u02C7' or '\u02CB') { guide = guide[..^1]; }
        return guide.Length is >= 1 and <= 3 && guide.IndexOfAnyExceptInRange('\u3105', '\u3129') < 0;
    }

    private WordStyleFormat ReadRubyStyle(XmlPart xml)
    {
        var result = styles.RubyFormat(xml.Reader.GetAttribute("style-name", OdfPackage.Text), stylesDocument);
        xml.CheckAttributes((OdfPackage.Text, "style-name"));
        return result;
    }

    private async Task<bool> ReadRubyChildAsync(XmlPart xml, int depth)
    {
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { return false; }
            if (reader.NodeType == XmlNodeType.Element) { return true; }
            if (!IsRubyTextNode(reader.NodeType)) { continue; }
            await CheckRubyWhitespaceAsync(xml).ConfigureAwait(false);
        }
        context.Invalid("The ruby annotation is incomplete.");
        return false;
    }

    private async Task<string> ReadRubyGuideAsync(XmlPart xml, IMemoryReservation? memory)
    {
        if (xml.Reader.IsEmptyElement) { return ""; }
        var depth = xml.Reader.Depth;
        var baseBytes = memory?.Bytes ?? 0;
        var text = memory is null ? null : new StringBuilder();
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
            if (reader.NodeType == XmlNodeType.Element) { context.Invalid("A ruby guide must contain only text."); }
            if (text is null || memory is null || !IsRubyTextNode(reader.NodeType)) { continue; }
            int count;
            while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
            {
                context.Grow(memory, checked(baseBytes + 4096 + (text.Length + (long)count) * 16));
                text.Append(xml.TextChunk(count));
            }
        }
        return text?.ToString() ?? "";
    }

    private static bool IsRubyTextNode(XmlNodeType kind)
        => kind is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace;

    private async Task CheckRubyWhitespaceAsync(XmlPart xml)
    {
        int count;
        while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
        {
            if (xml.TextChunk(count).IndexOfAnyExcept(" \t\r\n") >= 0) { context.Invalid("Unexpected text outside a ruby base or guide."); }
        }
    }

    private async Task ReplayAsync(WordParagraph paragraph, List<RubyTextToken> runs)
    {
        foreach (var run in runs)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            switch (run.Kind)
            {
                case RubyTokenKind.Text: await paragraph.CharactersAsync(run.Text ?? "").ConfigureAwait(false); break;
                case RubyTokenKind.Spaces: await paragraph.SpacesAsync(run.Spaces).ConfigureAwait(false); break;
                case RubyTokenKind.Tab: await paragraph.TokenAsync("tab", true).ConfigureAwait(false); break;
                case RubyTokenKind.BeginSpan: paragraph.Enter(run.Depth, run.Font ?? WordStyleFormat.Empty.Run, run.Style); break;
                case RubyTokenKind.EndSpan: paragraph.Exit(run.Depth); break;
            }
        }
    }

    private enum RubyTokenKind { Text, Spaces, Tab, BeginSpan, EndSpan }
    private readonly record struct RubyTextToken(RubyTokenKind Kind, int Depth, string? Text, WordRunFormat? Font, string? Style, long Spaces);

    // The ordinary inline path also handles nested bases in lossy mode. These frames
    // validate the wrappers and skip guides without recursion or a document-sized buffer.
    private sealed class RubyFallbackFrames(OdtReader owner, IMemoryBudget budget, ConversionContext context) : IDisposable
    {
        private readonly List<(int Depth, RubyStage Stage)> frames = [];
        private IMemoryReservation? memory;

        public async Task<bool> HandleAsync(XmlPart xml)
        {
            var reader = xml.Reader;
            if (frames.Count != 0 && reader.Depth <= frames[^1].Depth + 1)
            {
                var (depth, stage) = frames[^1];
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (reader.Depth == depth && stage == RubyStage.End) { frames.RemoveAt(frames.Count - 1); }
                    else if (reader.Depth == depth + 1 && stage == RubyStage.Base) { frames[^1] = (depth, RubyStage.BeforeGuide); }
                    else { InvalidRubySequence(); }
                }
                else if (xml.Is(OdfPackage.Text, "ruby-base") && stage == RubyStage.BeforeBase)
                {
                    xml.CheckAttributes();
                    frames[^1] = (depth, reader.IsEmptyElement ? RubyStage.BeforeGuide : RubyStage.Base);
                }
                else if (xml.Is(OdfPackage.Text, "ruby-text") && stage == RubyStage.BeforeGuide)
                {
                    _ = owner.ReadInlineStyle(xml);
                    await owner.ReadRubyGuideAsync(xml, null).ConfigureAwait(false);
                    frames[^1] = (depth, RubyStage.End);
                }
                else if (reader.NodeType == XmlNodeType.Element) { InvalidRubySequence(); }
                else if (IsRubyTextNode(reader.NodeType)) { await owner.CheckRubyWhitespaceAsync(xml).ConfigureAwait(false); }
                return true;
            }
            if (!xml.Is(OdfPackage.Text, "ruby")) { return false; }
            _ = owner.ReadRubyStyle(xml);
            if (reader.IsEmptyElement) { InvalidRubySequence(); }
            xml.Unsupported("A nested ruby guide is omitted; its base is converted as ordinary inline content.");
            memory ??= context.Reserve(budget, 0);
            context.Grow(memory, checked(4096 + (frames.Count + 1L) * 64));
            frames.Add((reader.Depth, RubyStage.BeforeBase));
            return true;
        }

        public void Dispose() => memory?.Dispose();
        private void InvalidRubySequence() => context.Invalid("A nested ruby requires one base followed by one guide.");
        private enum RubyStage { BeforeBase, Base, BeforeGuide, End }
    }
}
