using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

// Native print stories are bounded by Excel's 255-character format, including commands.
// Source spans stream with depth-only scratch; empty spans never retain processed history.
internal sealed class OdsPrintStoryReader(SpreadsheetStyles styles, IMemoryBudget budget, ConversionContext context, bool calcProducer, string? documentTitle)
{
    private const int NativeLimit = 255;
    private const string Style = OdsStyleReader.Style;
    private const string Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private const string GeneratedTitleCache = "???";
    private readonly StringBuilder output = new(256);
    // At most one offset per three output characters, covered by the story scratch reservation.
    private List<int>? titleCaches;
    private readonly List<(int Depth, FontSet Font)> frames = [];
    private FontSet font = FontSet.Initial;
    private FontSpec? emitted;
    private PrintTextPosition emittedPosition;
    private FontSet? pending;
    private readonly StringBuilder literal = new(256);
    private FontSet literalFont = FontSet.Initial;
    private TextScript textScript = TextScript.Latin;
    private bool content;
    private bool paragraph;
    private bool hasText;
    private string alignment = "center";
    private bool lastWasField;
    private bool clipped;
    private bool positionedText;
    private double largestRunPoints;
    private IMemoryReservation? scratch;

    public async Task<(string Text, bool Display, double SingleLinePoints)> ReadAsync(XmlPart xml, bool document)
    {
        using var owner = context.Reserve(budget, 65536); scratch = owner;
        var display = xml.Reader.GetAttribute("display", Style) is not { } flag || Boolean(flag);
        xml.CheckAttributes((Style, "display"));
        var depth = xml.Reader.Depth; var direct = false; var regions = new HashSet<string>(StringComparer.Ordinal);
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Text, "p"))
                {
                    if (regions.Count != 0) { context.Invalid("Print story paragraphs and regions cannot be mixed."); }
                    if (!direct) { BeginRegion("center"); direct = true; }
                    await ReadParagraphAsync(xml, document).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.NamespaceURI == Style && xml.Reader.LocalName is "region-left" or "region-center" or "region-right")
                {
                    if (direct || !regions.Add(xml.Reader.LocalName)) { context.Invalid("A print story region is duplicated or mixed with direct paragraphs."); }
                    BeginRegion(xml.Reader.LocalName[7..]); xml.CheckAttributes(); var regionDepth = xml.Reader.Depth;
                    if (!xml.Reader.IsEmptyElement)
                    {
                        while (await xml.ReadAsync().ConfigureAwait(false))
                        {
                            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == regionDepth) { break; }
                            if (xml.Is(Text, "p")) { await ReadParagraphAsync(xml, document).ConfigureAwait(false); }
                            else if (xml.Reader.NodeType == XmlNodeType.Element)
                            { context.Unsupported("This print region content has no native mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside a print paragraph."); }
                        }
                    }
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { context.Unsupported("This print story content has no native mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside a print paragraph."); }
            }
        }
        FlushLiteral();
        if (!display && hasText) { context.Unsupported("Disabled print story text has no inactive native variant storage and is omitted."); }
        if (display && titleCaches is { Count: > 0 } && documentTitle is { } title)
        {
            var encoded = title.Replace("&", "&&", StringComparison.Ordinal);
            if (output.Length + (encoded.Length - GeneratedTitleCache.Length) * titleCaches.Count <= NativeLimit)
            {
                for (var i = titleCaches.Count - 1; i >= 0; i--)
                {
                    output.Remove(titleCaches[i], GeneratedTitleCache.Length).Insert(titleCaches[i], encoded);
                }
            }
        }
        var text = display ? output.ToString() : "";
        var points = display && !clipped && !positionedText && !text.Contains('\n') ? largestRunPoints : 0;
        return (text, display, points);
    }

    private void BeginRegion(string name)
    {
        FlushLiteral(); textScript = TextScript.Latin;
        alignment = name;
        Add(name switch { "left" => "&L", "right" => "&R", _ => "&C" });
        paragraph = false; emitted = null; emittedPosition = PrintTextPosition.Baseline; lastWasField = false;
    }

    private async Task ReadParagraphAsync(XmlPart xml, bool document)
    {
        const string story = "print headers or footers";
        var patch = styles.HeaderStyle(StyleFamily.Paragraph, xml.Reader.GetAttribute("style-name", Text), document);
        if (patch.Direction is not null || patch.AutomaticDirection == true)
        { context.Unsupported("Paragraph writing direction in print headers or footers has no qualified mapping; the literal text and fonts are retained."); }
        if (patch.HangingPunctuation is not null)
        { context.Unsupported("Hanging punctuation in print headers or footers has no qualified mapping; the literal text and fonts are retained."); }
        if (patch.TabStops is { Count: > 0 })
        { context.Unsupported("Explicit tab stops in print headers or footers have no native mapping; the literal text is retained."); }
        xml.CheckAttributes((Text, "style-name"));
        if (patch.Horizontal is { } horizontal && horizontal != alignment)
        { context.Unsupported("This paragraph alignment differs from its fixed native header/footer section; section alignment is retained."); }
        font = styles.HeaderFonts(FontSet.Initial, patch.Font.WithoutShapeTypography(context, story)); textScript = TextScript.Latin;
        if (paragraph) { Literal("\n"); } paragraph = true; pending = null; content = false;
        var depth = xml.Reader.Depth;
        var titleDepth = -1; var titleCacheLength = 0;
        if (xml.Reader.IsEmptyElement) { return; }
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.Element) { titleDepth = -1; }
            if (xml.Reader.NodeType == XmlNodeType.EndElement)
            {
                if (xml.Reader.Depth == depth) { pending = null; FlushLiteral(); return; }
                if (xml.Reader.Depth == titleDepth)
                {
                    if (titleCacheLength == GeneratedTitleCache.Length)
                    {
                        FlushLiteral();
                        if (!clipped) { (titleCaches ??= []).Add(output.Length - GeneratedTitleCache.Length); }
                    }
                    titleDepth = -1;
                }
                if (frames.Count != 0 && frames[^1].Depth == xml.Reader.Depth)
                { font = frames[^1].Font; frames.RemoveAt(frames.Count - 1); }
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                {
                    var chunk = xml.TextChunk(count);
                    if (titleDepth >= 0)
                    {
                        if (count > GeneratedTitleCache.Length - titleCacheLength || chunk.ContainsAnyExcept('?'))
                        { titleDepth = -1; }
                        else { titleCacheLength += count; }
                    }
                    Characters(chunk);
                }
            }
            else if (xml.Is(Text, "span"))
            {
                var patchFont = styles.HeaderStyle(StyleFamily.Text, xml.Reader.GetAttribute("style-name", Text), document).Font;
                xml.CheckAttributes((Text, "style-name"));
                if (!xml.Reader.IsEmptyElement)
                {
                    if (frames.Count == frames.Capacity)
                    {
                        var capacity = frames.Capacity == 0 ? 4 : checked(frames.Capacity * 2);
                        context.Grow(scratch ?? throw new InvalidOperationException(), checked(65536 + capacity * 1024L));
                        frames.Capacity = capacity;
                    }
                    frames.Add((xml.Reader.Depth, font));
                    font = styles.HeaderFonts(font, patchFont.WithoutShapeTypography(context, story));
                }
            }
            else if (xml.Is(Text, "s"))
            {
                var value = xml.Reader.GetAttribute("c", Text); xml.CheckAttributes((Text, "c"));
                var count = 1;
                if (value is not null)
                {
                    var number = value.AsSpan().Trim(); if (!number.IsEmpty && number[0] == '+') { number = number[1..]; }
                    if (number.IsEmpty || number.IndexOfAnyExceptInRange('0', '9') >= 0 || number.IndexOfAnyExcept('0') < 0)
                    { context.Invalid("A print story space count must be a positive integer."); }
                    if (!uint.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var spaces) || spaces > NativeLimit)
                    {
                        if (!context.AllowsLossy) { Limit(); }
                        count = NativeLimit;
                    }
                    else { count = (int)spaces; }
                }
                Literal(new string(' ', count)); await EmptyAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Is(Text, "tab") || xml.Is(Text, "line-break"))
            { var text = xml.Is(Text, "tab") ? "\t" : "\n"; xml.CheckAttributes(); Literal(text); await EmptyAsync(xml).ConfigureAwait(false); }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                if (xml.Reader.Depth == depth + 1 && HasSnapshotTitle(xml))
                {
                    context.Unsupported("A live document title cannot follow metadata edits in native print stories. Lossy conversion updates Calc's generated title cache when the current title fits.");
                    titleDepth = xml.Reader.Depth; titleCacheLength = 0;
                    continue;
                }
                var code = Field(xml, document);
                if (code is not null)
                {
                    Flush();
                    if (font.HasVariants && code is not ("&P" or "&N"))
                    { context.Unsupported("Script-specific fonts for a dynamic print field have no native font selector; Latin formatting is retained."); }
                    var start = output.Length;
                    Format(font.Latin);
                    if (Add(code)) { MeasureRun(); }
                    else { output.Length = start; }
                    textScript = TextScript.Latin;
                    content = true; hasText = true; lastWasField = code is not ("&D" or "&T");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                // Lossy fields keep their literal cache through this same streaming loop.
            }
        }
    }

    private bool HasSnapshotTitle(XmlPart xml)
        => calcProducer && xml.Is(Text, "title") && !xml.Reader.IsEmptyElement
            && xml.Reader.GetAttribute("fixed", Text) is null or "false" or "0"
            && xml.FirstUnsupportedAttribute((Text, "fixed")) is null
            && documentTitle is { Length: > 0 and <= 255 } title
            && title[0] is not ('+' or '-') && IsPrintableLatinTitle(title);

    private static bool IsPrintableLatinTitle(string title)
    {
        foreach (var character in title)
        {
            if (character is >= ' ' and <= '~' or >= 'À' and <= 'Ö' or >= 'Ø' and <= 'ö' or >= 'ø' and <= 'ÿ'
                or '–' or '—' or '“' or '”' or '…')
            { continue; }
            if ((character is >= '\u0100' and <= '\u024F' or >= '\u1E00' and <= '\u1EFF') && char.IsLetter(character))
            { continue; }
            return false;
        }
        return true;
    }

    private string? Field(XmlPart xml, bool document)
    {
        var r = xml.Reader; string? code = null; var supported = true;
        if (r.NamespaceURI == Text)
        {
            code = r.LocalName switch
            {
                "page-number" => "&P",
                "page-count" => "&N",
                "sheet-name" => "&A",
                "file-name" => "&F",
                "date" => "&D",
                "time" => "&T",
                _ => null,
            };
        }
        if (code is null) { context.Unsupported("This print field or inline element retains only its literal cache."); return null; }
        var clockField = code is "&D" or "&T";
        // Calc resaves current print clocks with a numeric placeholder style and a cached value.
        var clockValueAttribute = code == "&T" ? "time-value" : "date-value";
        var calcClockCache = clockField && calcProducer
            && r.GetAttribute(clockValueAttribute, Text) is { } clockValue
            && (code == "&D"
                ? DateOnly.TryParseExact(clockValue, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                : IsCalcGeneratedPrintTime(clockValue))
            && r.GetAttribute("data-style-name", Style) is { } name
            && styles.Numbers.FindDefinition(new(document, name)) is
                { Kind: NumberFormatKind.Number, Picture: { StandardCode: "0.00", ExtendedCode: null }, Sign: null };
        if (r.MoveToFirstAttribute())
        {
            do
            {
                if (r.NamespaceURI == "http://www.w3.org/2000/xmlns/") { continue; }
                if (r.NamespaceURI == Text && r.LocalName == "fixed") { if (Boolean(r.Value)) { supported = false; } }
                else if (calcClockCache && (r.NamespaceURI == Text && r.LocalName == clockValueAttribute
                    || r.NamespaceURI == Style && r.LocalName == "data-style-name")) { }
                else if (clockField) { supported = false; }
                else if (r.NamespaceURI == Style && r.LocalName == "num-format" && r.Value == "1") { }
                else if (r.NamespaceURI == Style && r.LocalName == "num-letter-sync" && !Boolean(r.Value)) { }
                else if (code == "&P" && r.NamespaceURI == Text && r.LocalName == "page-adjust")
                {
                    var adjustment = r.Value.AsSpan().Trim(" \t\r\n");
                    if (!adjustment.IsEmpty && adjustment[0] is '+' or '-') { adjustment = adjustment[1..]; }
                    if (adjustment.IsEmpty || adjustment.IndexOfAnyExceptInRange('0', '9') >= 0)
                    { context.Invalid("The print page number adjustment is invalid."); }
                    supported &= adjustment.IndexOfAnyExcept('0') < 0;
                }
                else if (r.NamespaceURI == Text && r.LocalName == "select-page" && r.Value == "current") { }
                else if (r.NamespaceURI == Text && r.LocalName == "display" && code == "&F")
                { code = r.Value switch { "full" => "&Z&F", "path" => "&Z", "name-and-extension" => "&F", _ => null }; supported &= code is not null; }
                else { supported = false; }
            } while (r.MoveToNextAttribute()); r.MoveToElement();
        }
        if (r.LocalName == "file-name" && r.GetAttribute("display", Text) is null) { code = "&Z&F"; }
        if (!supported) { context.Unsupported("This fixed, formatted or adjusted print field retains its literal cache."); return null; }
        return code;
    }

    private static bool IsCalcGeneratedPrintTime(ReadOnlySpan<char> value)
        => value.Length == 18 && value[8] == '.' && value[9..].IndexOfAnyExceptInRange('0', '9') < 0
            && TimeOnly.TryParseExact(value[..8], "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private void Characters(ReadOnlySpan<char> value)
    {
        var start = 0;
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] is not (' ' or '\t' or '\r' or '\n')) { continue; }
            Literal(value[start..i]); if (content && pending is null) { pending = font; } start = i + 1;
        }
        Literal(value[start..]);
    }

    private void Literal(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty) { return; }
        FlushSpace(); AppendLiteral(value, font);
        content = true; hasText = true;
    }
    private void AppendLiteral(ReadOnlySpan<char> value, FontSet selected)
    {
        if (clipped) { return; }
        if (!styles.HasScriptFonts) { WriteLiteral(value, selected.Latin); return; }
        if (literal.Length != 0 && literalFont != selected) { FlushLiteral(); }
        if (clipped) { return; }
        literalFont = selected;
        var available = NativeLimit - literal.Length;
        if (value.Length <= available) { literal.Append(value); return; }
        if (!context.AllowsLossy) { Limit(); }
        if (available > 0 && char.IsHighSurrogate(value[available - 1])) { available--; }
        literal.Append(value[..available]);
        FlushLiteral();
        Clip();
    }
    private void FlushLiteral()
    {
        if (literal.Length == 0) { return; }
        var value = literal.ToString(); var start = 0;
        while (start < value.Length)
        {
            var segment = OdfTextScript.Next(value.AsSpan(start), textScript, context);
            WriteLiteral(value.AsSpan(start, segment.Length), literalFont.Select(segment.Script));
            textScript = segment.Script; start += segment.Length;
        }
        literal.Clear();
    }
    private void WriteLiteral(ReadOnlySpan<char> value, FontSpec selected)
    {
        if (clipped) { return; }
        var start = output.Length;
        Format(selected);
        // &P/&N may consume a following signed integer as a field adjustment.
        if (lastWasField && value[0] is '+' or '-') { Add("&K" + (selected.Color is { } color ? color[2..] : "000000")); }
        lastWasField = false;
        var position = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var width = rune.Utf16SequenceLength;
            if (!Fits(rune.Value == '&' ? 2 : width)) { break; }
            if (rune.Value == '&') { output.Append("&&"); }
            else { output.Append(value.Slice(position, width)); }
            position += width;
        }
        if (position != 0) { MeasureRun(); }
        else { output.Length = start; }
    }
    private void MeasureRun()
    {
        if (emitted is not { } current) { return; }
        positionedText |= emittedPosition != PrintTextPosition.Baseline;
        largestRunPoints = Math.Max(largestRunPoints, current.Size);
    }

    private void Flush()
    { FlushSpace(); FlushLiteral(); }
    private void FlushSpace()
    {
        if (pending is not { } previous) { return; }
        pending = null; AppendLiteral(" ", previous);
    }
    private void Format(FontSpec value)
    {
        var position = value.PrintPosition;
        FormatFont(position == PrintTextPosition.Baseline ? value : value with { PrintPosition = PrintTextPosition.Baseline });
        if (emittedPosition == position) { return; }
        TogglePosition(emittedPosition);
        TogglePosition(position);
        emittedPosition = position;
    }
    private void FormatFont(FontSpec value)
    {
        if (emitted == value) { return; }
        if (value.AutomaticColor == true)
        { context.Unsupported("Automatic text color has no qualified header/footer command; a fixed color is used."); }
        if (value.Family is not (null or FontFamilyKind.None))
        { context.Unsupported("Font-family hints have no native header/footer font command; the explicit font name and printed text are retained."); }
        if (value.Name.Contains('"')) { context.Unsupported("A quoted font name cannot be encoded in a print font command; Arial is used."); value = value with { Name = "Arial" }; }
        if (Math.Truncate(value.Size) != value.Size)
        { context.Unsupported("A fractional header/footer font size is rounded to native integer points."); value = value with { Size = Math.Round(value.Size, MidpointRounding.AwayFromZero) }; }
        var previous = emitted;
        if (previous is null || value.Name != previous.Name || value.Bold != previous.Bold || value.Italic != previous.Italic)
        { Add("&\"" + value.Name + "," + (value.Bold ? value.Italic ? "Bold Italic" : "Bold" : value.Italic ? "Italic" : "Regular") + "\""); }
        if (previous is null || value.Size != previous.Size) { Add("&" + value.Size.ToString("0", CultureInfo.InvariantCulture)); }
        // A color command also terminates the variable-length size command before text digits.
        if (previous is null || value.Size != previous.Size || value.Color != previous.Color) { Add("&K" + (value.Color is { } color ? color[2..] : "000000")); }
        if (previous?.Underline != value.Underline)
        {
            if (previous?.Underline is "single") { Add("&U"); } else if (previous?.Underline is "double") { Add("&E"); }
            if (value.Underline == "single") { Add("&U"); } else if (value.Underline == "double") { Add("&E"); }
        }
        if ((previous?.Strike ?? false) != value.Strike) { Add("&S"); }
        emitted = value;
    }
    private void TogglePosition(PrintTextPosition position)
    {
        if (position == PrintTextPosition.Superscript) { Add("&X"); }
        else if (position == PrintTextPosition.Subscript) { Add("&Y"); }
    }
    private bool Add(string value)
    {
        if (!Fits(value.Length)) { return false; }
        output.Append(value);
        return true;
    }
    private bool Fits(int count)
    {
        if (clipped) { return false; }
        if (count <= NativeLimit - output.Length) { return true; }
        Clip();
        return false;
    }
    private void Clip()
    {
        if (!context.AllowsLossy) { Limit(); }
        if (clipped) { return; }
        context.Unsupported("The encoded header/footer exceeds Excel's 255-character bound. Lossy conversion retains the fitting prefix and omits the remaining text and fields.");
        clipped = true;
    }
    private void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The encoded header/footer exceeds Excel's 255-character bound.");
    private bool Boolean(string value)
    {
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(), out var result)) { context.Invalid("A print story boolean is invalid."); }
        return result;
    }
    private async Task EmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; } var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("A print whitespace element must be empty."); }
        }
    }
}
