using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsCommentReader(SpreadsheetStyles styles, IMemoryBudget budget, ConversionContext context)
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Draw = OdsDrawingReader.Draw;
    private const string Text = OdfPackage.Text;
    private const string Office = OdfPackage.Office;
    private const string Story = "Excel notes";

    private static bool HasContinuationResets(IReadOnlyList<TextRun> runs)
    {
        if (runs.Count is not (4 or 6) || runs[1].Font != FontPatch.Empty || runs[^1].Font != FontPatch.Empty)
        { return false; }
        var first = runs[2].Font;
        if (runs.Count == 4) { return HasColorAndRegularWeight(first); }
        if (runs[3].Font != FontPatch.Empty) { return false; }

        var second = runs[4].Font;
        var regularItalic = FontPatch.Empty with { Latin = FontProfile.Empty with { Italic = false } };
        return HasColorAndRegularWeight(first) && second == regularItalic
            || first == regularItalic && HasColorAndRegularWeight(second);

        static bool HasColorAndRegularWeight(FontPatch font) => font.Color is not null
            && font == (FontPatch.Empty with { Latin = FontProfile.Empty with { Bold = false }, Color = font.Color });
    }

    private static bool HasContinuationText(ReadOnlySpan<char> body, IReadOnlyList<TextRun> runs, int? softBreak)
    {
        var firstNonAscii = body.IndexOfAnyExceptInRange(' ', '~');
        if (firstNonAscii < 0) { return true; }
        if (softBreak is null && runs.Count == 2 && firstNonAscii >= runs[1].Start)
        {
            // Keep the printable ASCII prefix and admit only tested Western letter blocks in its continuation.
            foreach (var character in body[firstNonAscii..])
            {
                if (character is not (>= ' ' and <= '~'
                    or >= '\u00C0' and <= '\u00D6' or >= '\u00D8' and <= '\u00F6'
                    or >= '\u00F8' and <= '\u017F'))
                { return false; }
            }
            return true;
        }
        if (softBreak is not int offset || offset < 0 || body[offset] != '\n'
            || body[..offset].IndexOfAnyExceptInRange(' ', '~') >= 0
            || body[(offset + 1)..].IndexOfAnyExceptInRange(' ', '~') >= 0)
        { return false; }
        // Keep a soft break inside inherited text, away from a styled run boundary.
        foreach (var run in runs)
        {
            if (run.Font == FontPatch.Empty && run.Start < offset
                && run.Start + run.Length > offset + 1)
            { return true; }
        }
        return false;
    }

    public async Task ReadAsync(XmlPart xml, SheetComments comments, int column, int row, int columns, int rows)
    {
        using var scratch = new RowBuffer(budget, context);
        using var metadata = context.Reserve(budget, 65536);
        var r = xml.Reader;
        var display = r.GetAttribute("display", Office)?.Trim() ?? "false";
        if (!OdfLexical.TryBoolean(display, out var visible)) { context.Invalid("The annotation display flag is invalid."); }
        var x = Length("x", true); var y = Length("y", true);
        var width = Length("width", false) ?? 144; var height = Length("height", false) ?? 79;
        var graphicName = r.GetAttribute("style-name", Draw);
        var hasCornerRadius = r.GetAttribute("corner-radius", Draw) is not null;
        var graphic = styles.Layout(StyleFamily.Graphic, graphicName);
        if (graphic.PictureFlipHorizontal == true || graphic.PictureFlipVertical == true)
        { context.Unsupported("Annotation mirroring has no Excel note mapping and is omitted."); }
        var textStyle = r.GetAttribute("text-style-name", Draw);
        var basePatch = styles.Layout(StyleFamily.Paragraph, textStyle);
        if (graphic.Direction is not null || graphic.AutomaticDirection == true || basePatch.Direction is not null || basePatch.AutomaticDirection == true)
        { context.Unsupported("Annotation writing direction has no qualified native mapping; the note's text and geometry are retained."); }
        var punctuationReported = false;
        var tabStopsReported = false;
        CheckPunctuation(graphic.HangingPunctuation ?? basePatch.HangingPunctuation);
        CheckTabStops(basePatch.TabStops ?? graphic.TabStops);
        xml.CheckAttributes((Office, "display"), (Office, "name"), (Svg, "x"), (Svg, "y"), (Svg, "width"), (Svg, "height"),
            (Draw, "style-name"), (Draw, "text-style-name"));
        var text = new CellTextBuilder(scratch, context, 32767);
        var baseFont = basePatch.Font;
        if (graphic.Font.Languages is not null || graphic.Font.Kerning is not null || graphic.Font.UnderlineColor is not null)
        {
            baseFont = baseFont with
            {
                Languages = baseFont.Languages ?? graphic.Font.Languages,
                Kerning = baseFont.Kerning ?? graphic.Font.Kerning,
                UnderlineColor = baseFont.UnderlineColor ?? graphic.Font.UnderlineColor
            };
        }
        text.Enter(-1, baseFont.WithoutShapeTypography(context, Story));
        string? author = null; string? alignment = null; var paragraphs = 0;
        var plainBody = false;
        var directOpaqueSpans = true;
        int? softBreak = null;
        var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(Dc, "creator"))
                {
                    if (author is not null) { context.Invalid("An annotation author is duplicated."); }
                    author = await AuthorAsync().ConfigureAwait(false);
                }
                else if (xml.Is(Text, "p") || xml.Is(Text, "h"))
                {
                    if (xml.Is(Text, "h")) { context.Unsupported("Annotation heading structure is flattened to note text."); }
                    plainBody = paragraphs == 0 && r.Depth == depth + 1 && xml.Is(Text, "p")
                        && r.GetAttribute("style-name", Text) is null;
                    if (paragraphs++ != 0) { text.Append("\n"); }
                    await ParagraphAsync().ConfigureAwait(false);
                }
                else if (xml.Is(Text, "list") || xml.Is(Text, "list-item") || xml.Is(Text, "list-header"))
                {
                    context.Unsupported("Annotation list structure and generated labels have no Excel note mapping; paragraph text is retained.");
                    // Continue into the container so that explicit list text is not discarded.
                }
                else if (xml.Is(Dc, "date") || r.NamespaceURI == "urn:oasis:names:tc:opendocument:xmlns:meta:1.0"
                    && r.LocalName is "date-string" or "creator-initials")
                {
                    context.Unsupported("Annotation dates and author initials have no legacy Excel note field and are omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (r.NodeType == XmlNodeType.Element)
                { context.Unsupported("This annotation content has no Excel note mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside an annotation paragraph."); }
            }
        }
        var paint = graphic.Shape;
        var solidOutline = graphic.StrokeOpacity != NoteStrokeOpacity.Transparent && paint.Stroke is null or "solid";
        var nativeOutlineColor = paint.StrokeColor is null or "FF000000";
        var longOutlineDash = styles.UsesLongNoteOutline(graphicName, graphic);
        var outline = hasCornerRadius ? default : styles.CalcNoteOutline(graphicName, graphic);
        // Bound notes inherit the graphic default RGB, but use their style chain for fill kind and opacity.
        var declaredPaint = styles.Declared(StyleFamily.Graphic, graphicName).Shape;
        var solidFill = graphicName is not null && declaredPaint.Fill is (null or "solid");
        // Calc's VML export preserves these whole-percent 16.16 fixed points.
        var stableOpacity = declaredPaint.FillOpacity is null or 0 or 25000 or 50000 or 75000 or 100000;
        var fillColor = solidFill && stableOpacity ? paint.FillColor : null;
        var body = text.RetainText();
        var runs = text.RetainRuns();
        // Calc reimports the first XLSX run at its caption default. An authored
        // prefix already at that face and size leaves the second run independently editable.
        var localReset = directOpaqueSpans && HasContinuationResets(runs);
        var continuationFont = plainBody && textStyle is null
            && (localReset || runs is [_, { Font: var continuation }] && continuation == FontPatch.Empty)
            && HasContinuationText(body.AsSpan(), runs, softBreak)
            ? styles.CalcNoteContinuationFont(graphicName, runs[0].Font, graphic.TextOpaque is not false) : null;
        if (localReset && continuationFont is not { Color: not null, Latin: { Bold: true, Italic: true } })
        { continuationFont = null; }
        var retained = comments.Add(new(author ?? "", body, runs, visible, x, y, width, height, alignment ?? "Left")
        {
            ContinuationFont = continuationFont,
            Vertical = paint.Vertical,
            Shadow = paint.Shadow.Resolve(context),
            StrokeDisabled = paint.Stroke == "none",
            StrokeWidth = solidOutline && (nativeOutlineColor || outline.Color is not null) || longOutlineDash ? paint.StrokeWidth : null,
            StrokeColor = outline.Color,
            LongOutlineDash = longOutlineDash,
            StrokeJoin = outline.Join,
            StartMarker = solidOutline && nativeOutlineColor
                && graphic.PictureFlipHorizontal != true && graphic.PictureFlipVertical != true
                ? styles.NoteMarkers.Get(graphicName, paint.StrokeWidth) : null,
            FillColor = fillColor,
            FillOpacity = fillColor is not null && declaredPaint.FillOpacity != 100000 ? declaredPaint.FillOpacity : null
        }, column, row, columns, rows);
        if (retained && continuationFont is not null)
        {
            var typography = (continuationFont.Latin is { Bold: true } or { Italic: true }, continuationFont.Color is not null) switch
            {
                (true, true) => "face, size, emphasis and color",
                (true, false) => "face, size and emphasis",
                (false, true) => "face, size and color",
                _ => "face and size"
            };
            context.Unsupported($"The inherited Western {typography} are retained on the note continuation. Later edits to the named graphic style do not update this XLSX note.");
        }
        if (retained && longOutlineDash)
        { context.Unsupported("The inherited dashed annotation outline is retained on this note. Edits to the named graphic style do not update the XLSX note."); }
        if (retained && outline.Inherited)
        {
            context.Unsupported(outline.Color is not null
                ? "The inherited annotation outline color is retained on this note. Edits to the named graphic style do not update the XLSX note."
                : "The inherited annotation outline join is retained on this note. Edits to the named graphic style do not update the XLSX note.");
        }
        if (retained && solidOutline && !nativeOutlineColor && outline.Color is null)
        { context.Unsupported("A nonblack solid annotation outline has no qualified Excel mapping; the native outline uses its default color."); }
        if (retained && declaredPaint.Fill == "none")
        { context.Unsupported("A disabled annotation background has no qualified Excel mapping; the note uses the default fill."); }
        else if (retained && solidFill && fillColor is null && declaredPaint.FillOpacity is not (null or 100000))
        { context.Unsupported("This annotation background opacity has no qualified Excel mapping; the note uses the default fill."); }

        if (retained && declaredPaint.GrowHeight == false)
        { context.Unsupported("A fixed annotation height has no qualified Excel mapping; the initial height is retained but the note may resize as text changes."); }
        if (retained && paint.Vertical == "justify")
        { context.Unsupported("Vertical justification in annotations retains the Excel alignment setting without qualified text layout fidelity."); }
        // A bound note uses its resolved graphic padding. An unbound note uses Calc's own caption defaults.
        if (retained && graphicName is not null && (paint.Left is > 0 || paint.Top is > 0 || paint.Right is > 0 || paint.Bottom is > 0))
        { context.Unsupported("Annotation text padding has no qualified Excel mapping; the native note uses its default insets."); }
        if (retained && paint.GrowWidth == true)
        { context.Unsupported("Automatic annotation width has no qualified Excel mapping. The saved width is retained, and text edits may grow the note vertically."); }

        void CheckPunctuation(bool? hanging)
        {
            if (punctuationReported || hanging is null) { return; }
            context.Unsupported("Hanging punctuation in annotations has no qualified native mapping; the note's text and geometry are retained.");
            punctuationReported = true;
        }

        void CheckTabStops(IReadOnlyList<DrawingTabStop>? stops)
        {
            if (tabStopsReported || stops is not { Count: > 0 }) { return; }
            context.Unsupported("Explicit tab stops in annotations have no native mapping; the note's text and geometry are retained.");
            tabStopsReported = true;
        }

        decimal? Length(string name, bool negative)
        {
            if (r.GetAttribute(name, Svg) is not { } value) { return null; }
            var span = value.AsSpan().Trim();
            var (numerator, denominator) = OdfLexical.LengthUnit(span) switch
            {
                OdfLengthUnit.Inch => (72m, 1m), OdfLengthUnit.Centimeter => (3600m, 127m), OdfLengthUnit.Millimeter => (360m, 127m),
                OdfLengthUnit.Point => (1m, 1m), OdfLengthUnit.Pica => (12m, 1m), _ => (0m, 1m)
            };
            if (numerator == 0) { context.Unsupported("Relative annotation geometry has no fixed Excel note mapping; the native default is used."); return null; }
            var lexical = span[..^2];
            var syntax = OdfLexical.SignedDecimal(lexical, context.CancellationToken);
            if (syntax == DecimalSyntax.Invalid) { context.Invalid("An annotation length is malformed."); }
            if (syntax == DecimalSyntax.MissingDigits) { context.Invalid("An annotation length requires a number."); }
            if (!decimal.TryParse(lexical, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An annotation length exceeds the supported numeric range."); }
            if (!negative && number < 0) { context.Invalid("An annotation size must not be negative."); }
            if (number < -2147483648m * denominator / numerator || number > 2147483647m * denominator / numerator)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An annotation length exceeds the native VML point range."); }
            return number * numerator / denominator;
        }
        async Task<string> AuthorAsync()
        {
            xml.CheckAttributes(); if (r.IsEmptyElement) { return ""; }
            var builder = new StringBuilder(); var authorDepth = r.Depth; var characterCount = 0;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == authorDepth) { break; }
                if (r.NodeType == XmlNodeType.Element) { context.Invalid("Annotation author metadata must contain text only."); }
                if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        var chunk = xml.TextChunk(count);
                        // Count each surrogate pair once, even if its units span two XML chunks.
                        foreach (var character in chunk)
                        {
                            if (!char.IsLowSurrogate(character)) { characterCount++; }
                        }
                        if (characterCount > 65535)
                        {
                            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                                "The annotation author exceeds Excel's 65,535-character limit.");
                        }
                        context.Grow(metadata, checked(65536 + (builder.Length + (long)count) * 8));
                        builder.Append(chunk);
                    }
                }
            }
            return builder.ToString();
        }
        async Task ParagraphAsync()
        {
            var name = r.GetAttribute("style-name", Text);
            var paragraph = name is null ? new StylePatch() : styles.Layout(StyleFamily.Paragraph, name);
            if (paragraph.Direction is not null || paragraph.AutomaticDirection == true)
            { context.Unsupported("Annotation paragraph direction has no qualified native mapping; the note's text is retained."); }
            CheckPunctuation(paragraph.HangingPunctuation);
            CheckTabStops(paragraph.TabStops);
            var horizontal = paragraph.Horizontal ?? basePatch.Horizontal ?? "left";
            var native = horizontal switch { "right" => "Right", "center" => "Center", "justify" => "Justify", _ => "Left" };
            if (horizontal is "start" or "end") { context.Unsupported("Relative note paragraph alignment has no qualified mapping; left alignment is used."); }
            if (alignment is not null && alignment != native) { context.Unsupported("Different paragraph alignments in one note have no native mapping; the first alignment is retained."); }
            alignment ??= native;
            xml.CheckAttributes((Text, "style-name"));
            if (r.IsEmptyElement) { return; }
            var paragraphDepth = r.Depth; text.BeginParagraph(); text.Enter(paragraphDepth, paragraph.Font.WithoutShapeTypography(context, Story));
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement)
                { text.Exit(r.Depth); if (r.Depth == paragraphDepth) { text.EndParagraph(); return; } }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count; while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0) { text.AppendCharacters(xml.TextChunk(count)); }
                }
                else if (xml.Is(Text, "span"))
                {
                    var spanName = r.GetAttribute("style-name", Text); xml.CheckAttributes((Text, "style-name"));
                    directOpaqueSpans &= r.Depth == paragraphDepth + 1 && spanName is not null;
                    if (!r.IsEmptyElement) { text.Enter(r.Depth, NoteFont(spanName)); }
                }
                else if (xml.Is(Text, "s"))
                {
                    var value = r.GetAttribute("c", Text)?.Trim() ?? "1";
                    var digits = value.AsSpan(); if (digits.StartsWith("+")) { digits = digits[1..]; }
                    if (digits.Length == 0 || digits.IndexOfAnyExceptInRange('0', '9') >= 0) { context.Invalid("An annotation space count is invalid."); }
                    if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count > 32767 - text.Length)
                    { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The note exceeds the XLSX text bound."); }
                    if (count == 0) { context.Invalid("An annotation space count must be positive."); }
                    text.Spaces(count); xml.CheckAttributes((Text, "c")); await EmptyAsync().ConfigureAwait(false);
                }
                else if (xml.Is(Text, "tab") || xml.Is(Text, "line-break"))
                {
                    var tab = xml.Is(Text, "tab");
                    text.Append(tab ? "\t" : "\n");
                    if (!tab)
                    { softBreak = softBreak is null && r.Depth == paragraphDepth + 1 ? text.Length - 1 : -1; }
                    xml.CheckAttributes();
                    await EmptyAsync().ConfigureAwait(false);
                }
                else if (xml.Is(Text, "a"))
                {
                    directOpaqueSpans = false;
                    context.Unsupported("Hyperlinks in Excel note text have no clickable mapping; their display text is retained.");
                    var linkName = r.GetAttribute("style-name", Text);
                    if (!r.IsEmptyElement) { text.Enter(r.Depth, NoteFont(linkName)); }
                }
                else if (r.NodeType == XmlNodeType.Element)
                {
                    directOpaqueSpans = false;
                    context.Unsupported("This annotation text feature is omitted from the note.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
            }
        }

        FontPatch NoteFont(string? name)
        {
            if (name is null) { return FontPatch.Empty; }
            var patch = styles.Layout(StyleFamily.Text, name);
            directOpaqueSpans &= patch.TextOpaque is not false;
            return patch.Font.WithoutShapeTypography(context, Story);
        }
        async Task EmptyAsync()
        {
            if (r.IsEmptyElement) { return; } var elementDepth = r.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == elementDepth) { return; }
                if (r.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("This annotation whitespace element must be empty."); }
            }
        }
    }
}
