using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtPageStyleReader(DocumentPageStyles pages, OdtStyleReader properties, OdtListStyleReader values, ConversionContext context)
{
    private const string Style = OdtStyleReader.Style;
    private const string Fo = OdtStyleReader.Fo;
    private const string Draw = OdtGraphicStyleReader.Draw;
    private const string Loext = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private static readonly WordBorder OmittedBorder = new("nil", 0, null);
    public async Task ReadLayoutAsync(XmlPart xml, TextStyleScope scope)
    {
        var name = xml.Is(Style, "default-page-layout") ? null : Required(xml.Reader.GetAttribute("name", Style));
        var mirrored = false;
        if (name is null) { xml.CheckAttributes(); }
        else
        {
            xml.CheckAttributes((Style, "name"), (Style, "page-usage"));
            var usage = xml.Reader.GetAttribute("page-usage", Style)?.Trim();
            if (usage is not (null or "all" or "mirrored" or "left" or "right")) { context.Invalid("The page usage value is invalid."); }
            mirrored = usage == "mirrored";
            if (usage is "left" or "right")
            {
                pages.DeclareLeftOrRightPageLayout();
                context.Unsupported("Left/right-only page usage has no qualified mapping; physical margins are retained without that page-selection behavior.");
            }
        }
        var patch = new PagePatch { Mirrored = mirrored };
        var seen = false;
        var header = false; var footer = false;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "page-layout-properties"))
                {
                    if (seen) { context.Invalid("Page layout properties are duplicated."); }
                    seen = true;
                    patch = patch.Overlay(ReadPageProperties(xml));
                    var children = await ReadLayoutContentAsync(xml, true).ConfigureAwait(false);
                    patch = patch with { Columns = children.Columns, FootnoteSeparator = children.Separator, BackgroundImage = children.BackgroundImage };
                    if (children.BackgroundImage == false && patch.Background is null)
                    { patch = patch with { Background = new PageBackground(null, PagePaint.None) }; }
                    if (children.UnmappedPaint)
                    { patch = patch with { Background = new PageBackground(patch.Background?.Color, PagePaint.Unmapped) }; }
                }
                else if (xml.Is(Style, "header-style") || xml.Is(Style, "footer-style"))
                {
                    var isFooter = xml.Is(Style, "footer-style");
                    if (isFooter ? footer : header) { context.Invalid("A header/footer layout is duplicated."); }
                    if (isFooter) { footer = true; } else { header = true; }
                    var layout = await new OdtHeaderFooterStyleReader(properties, values, context).ReadAsync(xml, isFooter).ConfigureAwait(false);
                    patch = isFooter ? patch with { Footer = layout } : patch with { Header = layout };
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { context.Unsupported("This header/footer/page layout group and its behavior are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text inside a page layout."); }
            }
        }
        pages.AddLayout(scope, name, patch with { SourcePart = context.Part });
    }

    public async Task ReadDrawingPageAsync(XmlPart xml, TextStyleScope scope)
    {
        var name = Required(xml.Reader.GetAttribute("name", Style));
        var mapped = xml.CheckAttributes((Style, "name"), (Style, "display-name"), (Style, "family"));
        var fill = new OdtPageDrawingFill { HasUnmappedProperties = !mapped };
        var seen = false;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "drawing-page-properties"))
                {
                    if (seen) { context.Invalid("Drawing-page properties are duplicated."); }
                    seen = true;
                    fill = ReadProperties(fill);
                    await xml.ConsumeEmptyAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    xml.Unsupported("This drawing-page style group has no preservation mapping.");
                    fill = fill with { HasUnmappedProperties = true };
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a drawing-page style."); }
            }
        }
        pages.AddDrawingPage(scope, name, fill);

        OdtPageDrawingFill ReadProperties(OdtPageDrawingFill result)
        {
            var reader = xml.Reader;
            if (!reader.MoveToFirstAttribute()) { return result; }
            do
            {
                if (reader.NamespaceURI == "http://www.w3.org/2000/xmlns/") { continue; }
                var value = reader.Value.Trim();
                if (reader.NamespaceURI == Draw && result.TryRead(reader.LocalName, value, context, out var paint)) { result = paint; }
                else if (reader.NamespaceURI == Draw && reader.LocalName == "background-size")
                {
                    if (value is not ("full" or "border")) { context.Invalid("The drawing-page background size is invalid."); }
                    result = result with { BorderOnly = value == "border" };
                }
                else
                {
                    xml.Unsupported("This drawing-page property has no preservation mapping.");
                    result = result with { HasUnmappedProperties = true };
                }
            } while (reader.MoveToNextAttribute());
            reader.MoveToElement();
            return result;
        }
    }

    public async Task ReadMastersAsync(XmlPart xml, Func<XmlPart, DocumentStory, Task> readStory)
    {
        xml.CheckAttributes();
        var depth = xml.Reader.Depth;
        if (xml.Reader.IsEmptyElement) { return; }
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Is(Style, "master-page"))
            {
                var name = Required(xml.Reader.GetAttribute("name", Style));
                var layout = Required(xml.Reader.GetAttribute("page-layout-name", Style));
                var next = xml.Reader.GetAttribute("next-style-name", Style);
                var displayName = xml.Reader.GetAttribute("display-name", Style);
                var drawingPage = xml.Reader.GetAttribute("style-name", Draw) is { } drawingName ? Required(drawingName) : null;
                xml.CheckAttributes((Style, "name"), (Style, "display-name"), (Style, "page-layout-name"), (Style, "next-style-name"), (Draw, "style-name"));
                pages.AddMaster(name, displayName, layout, next, drawingPage);
                var masterDepth = xml.Reader.Depth;
                if (!xml.Reader.IsEmptyElement)
                {
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == masterDepth) { break; }
                        if (xml.Reader.NamespaceURI == Style && xml.Reader.LocalName is "header" or "header-left" or "header-first" or "footer" or "footer-left" or "footer-first")
                        {
                            var display = xml.Reader.GetAttribute("display", Style) is not { } flag || values.Boolean(flag);
                            xml.CheckAttributes((Style, "display"));
                            var story = pages.Stories.Add(name, xml.Reader.LocalName, display, xml.Position);
                            await readStory(xml, story).ConfigureAwait(false);
                        }
                        else if (xml.Reader.NodeType == XmlNodeType.Element)
                        { context.Unsupported("Master-page header/footer content and its layout have no implemented mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                        else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected master-page character data."); }
                    }
                }
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { context.Unsupported("This master style and its content are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
        }
    }

    public async Task ReadSectionAsync(XmlPart xml, TextStyleScope scope)
    {
        var name = xml.Is(Style, "default-style") ? null : Required(xml.Reader.GetAttribute("name", Style));
        var parent = xml.Reader.GetAttribute("parent-style-name", Style);
        if (name is null) { xml.CheckAttributes((Style, "family")); }
        else { xml.CheckAttributes((Style, "family"), (Style, "name"), (Style, "display-name"), (Style, "parent-style-name")); }
        var depth = xml.Reader.Depth;
        var seen = false;
        DocumentColumns? columns = null;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "section-properties"))
                {
                    if (seen) { context.Invalid("Section properties are duplicated."); }
                    seen = true;
                    ReadSectionProperties(xml);
                    columns = (await ReadLayoutContentAsync(xml, false).ConfigureAwait(false)).Columns;
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { context.Unsupported("This section style group and its behavior are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            }
        }
        pages.AddSection(scope, name, parent, columns);
    }

    private PagePatch ReadPageProperties(XmlPart xml)
    {
        var mode = xml.Reader.GetAttribute("layout-grid-mode", Style)?.Trim();
        if (mode is not (null or "none" or "line" or "both"))
        { context.Invalid("The page layout grid mode is invalid."); }
        var patch = new PagePatch
        {
            LinePitch = mode switch { null => null, "none" or "line" => ReadLayoutGrid(xml, mode == "line"), _ => 0 }
        };
        int? all = null;
        int? gutter = null, legacyGutter = null;
        bool? writingRight = null;
        OdtPageBorderSide box = default, top = default, left = default, bottom = default, right = default;
        OdfShadow? shadow = null;
        PageBackground? legacyBackground = null;
        OdtPageDrawingFill drawingFill = default;
        if (!xml.Reader.MoveToFirstAttribute()) { return patch; }
        do
        {
            var r = xml.Reader; var name = r.LocalName; var value = r.Value.Trim(); var ns = r.NamespaceURI;
            if (ns == "http://www.w3.org/2000/xmlns/") { continue; }
            if (mode is "none" or "line" && ns == Style && name is "layout-grid-mode" or "layout-grid-base-height" or "layout-grid-ruby-height"
                or "layout-grid-lines" or "layout-grid-color" or "layout-grid-display" or "layout-grid-print"
                or "layout-grid-ruby-below" or "layout-grid-base-width" or "layout-grid-snap-to") { continue; }
            if (ns == Fo && name is "page-width" or "page-height")
            { var size = properties.Length(value, 20, false); patch = name == "page-width" ? patch with { Width = size } : patch with { Height = size }; }
            else if (ns == Fo && name is "margin" or "margin-left" or "margin-right" or "margin-top" or "margin-bottom")
            {
                var length = properties.Length(value, 20, true);
                if (length is < 0) { context.Unsupported("Negative page margins have no qualified mapping and become zero."); length = 0; }
                if (length > 31680) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Page margins exceed Word's 22-inch range."); }
                switch (name)
                {
                    case "margin": all = length; break;
                    case "margin-left": patch = patch with { Left = length }; break;
                    case "margin-right": patch = patch with { Right = length }; break;
                    case "margin-top": patch = patch with { Top = length }; break;
                    case "margin-bottom": patch = patch with { Bottom = length }; break;
                }
            }
            else if (ReadBorderSide(ns, name, value)) { }
            else if (ns == Style && name == "shadow")
            { shadow = OdfShadow.Read(value, "page shadow", context); }
            else if (ns == Fo && name == "background-color")
            {
                if (value == "transparent") { legacyBackground = new PageBackground(null, PagePaint.None); }
                else
                {
                    if (!OdfLexical.TryRgbColor(value, out var color)) { context.Invalid("The page background color is invalid."); }
                    legacyBackground = new PageBackground(color, PagePaint.None);
                }
            }
            else if (ns == Draw && drawingFill.TryRead(name, value, context, out var paint)) { drawingFill = paint; }
            else if (name == "margin-gutter" && ns is Style or Loext)
            {
                var length = properties.Length(value, 20, false);
                if (length > 31680) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Page gutters exceed Word's 22-inch range."); }
                if (ns == Style) { gutter = length; } else { legacyGutter = length; }
            }
            else if (ns == Style && name == "writing-mode")
            {
                writingRight = value is "rl-tb" or "tb-rl" or "rl" or "tb";
                if (value is not ("lr-tb" or "lr"))
                {
                    pages.DeclareUnmappedPageWritingMode();
                    context.Unsupported("This page writing mode has no qualified text-flow mapping and is omitted; its gutter binding edge is retained.");
                }
            }
            else if (ns == Style && name == "print-orientation")
            { if (value is not ("portrait" or "landscape")) { context.Invalid("Page print orientation is invalid."); } patch = patch with { Landscape = value == "landscape" }; }
            else if (ns == Style && name == "num-format")
            {
                var format = value switch { "1" => "decimal", "a" => "lowerLetter", "A" => "upperLetter", "i" => "lowerRoman", "I" => "upperRoman", _ => null };
                if (format is null) { context.Unsupported("This page numbering format uses the native decimal default in lossy mode."); }
                patch = patch with { NumberFormat = format ?? "decimal" };
            }
            else if (ns == Style && name == "vertical-align")
            {
                var vertical = value switch { "top" => "top", "middle" => "center", "bottom" => "bottom", "justify" => "both", _ => null };
                if (vertical is null) { context.Invalid("Page vertical alignment is invalid."); }
                patch = patch with { Vertical = vertical };
            }
            else if (ns == Style && name is "num-prefix" or "num-suffix" && value.Length == 0) { }
            else if (ns == Style && name == "footnote-max-height")
            {
                if (value.Length < 3 || OdfLexical.SignedDecimal(value.AsSpan(0, value.Length - 2), context.CancellationToken) != DecimalSyntax.Valid)
                { context.Invalid("The maximum footnote-area height is invalid."); }
                var height = properties.UnroundedLength(value, 20, false, out _);
                if (height is not null && value.AsSpan(0, value.Length - 2).IndexOfAnyInRange('1', '9') >= 0)
                { xml.Unsupported("Finite maximum footnote-area heights have no qualified native mapping and are omitted."); }
            }
            else
            {
                xml.Unsupported("This page layout property and its behavior have no mapping and are omitted.");
                if (ns == Draw) { drawingFill = drawingFill with { HasUnmappedProperties = true }; }
            }
        } while (xml.Reader.MoveToNextAttribute());
        xml.Reader.MoveToElement();
        if (gutter is not null && legacyGutter is not null && gutter != legacyGutter)
        { context.Unsupported("Conflicting standard and legacy page gutter widths use the standard value."); }
        var borders = box != default || top != default || left != default || bottom != default || right != default || shadow is not null
            ? new OdtPageBorders(box.Overlay(top), box.Overlay(left), box.Overlay(bottom), box.Overlay(right)) { Shadow = shadow } : null;
        return new PagePatch { Left = all, Right = all, Top = all, Bottom = all }.Overlay(patch) with
        {
            Gutter = gutter ?? legacyGutter, RightGutter = writingRight, Borders = borders,
            Background = drawingFill.Apply(legacyBackground,
                "Conflicting legacy and drawing page backgrounds use the drawing fill in lossy conversion.", context)
        };

        bool ReadBorderSide(string ns, string name, string value)
        {
            OdtPageBorderSide side;
            if (ns == Fo && name is "border" or "border-top" or "border-left" or "border-bottom" or "border-right")
            { side = new(properties.ReadBorder(value, "page", true) ?? OmittedBorder, null, null); }
            else if (ns == Fo && name is "padding" or "padding-top" or "padding-left" or "padding-bottom" or "padding-right")
            { side = new(null, properties.UnroundedLength(value, 20, false, out _) ?? 0, null); }
            else if (ns == Style && name is "border-line-width" or "border-line-width-top" or "border-line-width-left" or "border-line-width-bottom" or "border-line-width-right")
            { side = new(null, null, OdtDoubleBorderWidths.Read(value, context)); }
            else { return false; }

            if (name.EndsWith("-top", StringComparison.Ordinal)) { top = top.Overlay(side); }
            else if (name.EndsWith("-left", StringComparison.Ordinal)) { left = left.Overlay(side); }
            else if (name.EndsWith("-bottom", StringComparison.Ordinal)) { bottom = bottom.Overlay(side); }
            else if (name.EndsWith("-right", StringComparison.Ordinal)) { right = right.Overlay(side); }
            else { box = box.Overlay(side); }
            return true;
        }
    }

    private int ReadLayoutGrid(XmlPart xml, bool enabled)
    {
        var reader = xml.Reader;
        var baseHeight = Length("layout-grid-base-height");
        var rubyHeight = Length("layout-grid-ruby-height");
        _ = Length("layout-grid-base-width");
        _ = Flag("layout-grid-snap-to");
        _ = Flag("layout-grid-ruby-below");
        var display = Flag("layout-grid-display");
        var print = Flag("layout-grid-print");
        if (reader.GetAttribute("layout-grid-color", Style) is { } color && !OdfLexical.TryRgbColor(color.AsSpan().Trim(), out _))
        { context.Invalid("The layout grid color is invalid."); }
        if (reader.GetAttribute("layout-grid-lines", Style) is { } lines)
        {
            var digits = lines.AsSpan().Trim();
            if (digits.StartsWith("+", StringComparison.Ordinal)) { digits = digits[1..]; }
            if (digits.IndexOfAnyExcept("0123456789") >= 0 || digits.IndexOfAnyInRange('1', '9') < 0)
            { context.Invalid("The layout grid line count must be a positive integer."); }
        }
        if (!enabled) { return 0; }
        if (!pages.UsesWordGridMetrics || rubyHeight != 0 || baseHeight is null || display || print)
        { pages.DeclareUnqualifiedLineGrid(); }
        if (baseHeight is not { } body || rubyHeight is not { } ruby)
        {
            xml.Unsupported("A line grid requires explicit base and ruby heights for native preservation. Lossy conversion omits the grid.");
            return 0;
        }
        var pitch = decimal.Round(body, 0, MidpointRounding.AwayFromZero) + decimal.Round(ruby, 0, MidpointRounding.AwayFromZero);
        if (pitch is < 1 or > 31680)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The line grid pitch is outside Word's positive page range."); }
        if (!pages.UsesWordGridMetrics)
        { xml.Unsupported("The centered Writer line grid has no qualified native origin and row cap. Lossy conversion preserves the pitch at the top of the page body."); }
        if (ruby > 0)
        { xml.Unsupported("The line grid's ruby reservation has no native baseline mapping. Lossy conversion preserves the total pitch."); }
        if (display || print)
        { xml.Unsupported("Visible or printed line grid rules have no native mapping. Lossy conversion preserves the line pitch without the rules."); }
        return (int)pitch;

        decimal? Length(string name)
        {
            if (reader.GetAttribute(name, Style) is not { } value) { return null; }
            if (enabled) { return properties.UnroundedLength(value.Trim(), 20, false, out _); }
            // A disabled grid has no native coordinate to convert or limit.
            if (!OdfLexical.IsLength(value.AsSpan().Trim(), context.CancellationToken))
            { context.Invalid("A layout grid length is invalid."); }
            return null;
        }
        bool Flag(string name)
        {
            if (reader.GetAttribute(name, Style) is not { } value) { return false; }
            if (!OdfLexical.TryBoolean(value.AsSpan().Trim(), out var flag))
            { context.Invalid("A layout grid flag is invalid."); }
            return flag;
        }
    }

    private void ReadSectionProperties(XmlPart xml)
    {
        if (!xml.Reader.MoveToFirstAttribute()) { return; }
        do
        {
            var r = xml.Reader; var value = r.Value.Trim();
            if (r.NamespaceURI == "http://www.w3.org/2000/xmlns/") { continue; }
            if (r.NamespaceURI == Style && r.LocalName is "protect" or "dont-balance-text-columns" && !values.Boolean(value)
                || r.NamespaceURI == Style && r.LocalName == "writing-mode" && value is "page" or "lr-tb" or "lr"
                || r.NamespaceURI == Fo && r.LocalName == "background-color" && value == "transparent") { }
            else { context.Unsupported("This section formatting/protection behavior is omitted; section text is retained."); }
        } while (xml.Reader.MoveToNextAttribute());
        xml.Reader.MoveToElement();
    }

    private async Task<(DocumentColumns? Columns, DocumentFootnoteSeparator? Separator, bool? BackgroundImage, bool UnmappedPaint)> ReadLayoutContentAsync(XmlPart xml, bool page)
    {
        DocumentColumns? columns = null;
        DocumentFootnoteSeparator? separator = null;
        bool? emptyBackgroundImage = null;
        var unmappedPaint = false;
        var seenSeparator = false;
        var depth = xml.Reader.Depth;
        if (xml.Reader.IsEmptyElement) { return (null, null, null, false); }
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Is(Style, "columns"))
            {
                if (columns is not null) { context.Invalid("Column properties are duplicated."); }
                var count = values.Integer(xml.Reader.GetAttribute("column-count", Fo) ?? "1", 1, short.MaxValue);
                var gap = xml.Reader.GetAttribute("column-gap", Fo) is { } distance ? properties.Length(distance, 20, false) ?? 0 : 0;
                xml.CheckAttributes((Fo, "column-count"), (Fo, "column-gap"));
                pages.AdmitScratch(65536);
                var weights = new List<ColumnWeight>();
                bool? separatorLine = null;
                var columnDepth = xml.Reader.Depth;
                if (!xml.Reader.IsEmptyElement)
                {
                    while (await xml.ReadAsync().ConfigureAwait(false))
                    {
                        if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == columnDepth) { break; }
                        if (xml.Is(Style, "column"))
                        {
                            var raw = Required(xml.Reader.GetAttribute("rel-width", Style)).Trim();
                            if (!raw.EndsWith('*')) { context.Invalid("A text-column weight is invalid."); }
                            if (!decimal.TryParse(raw.AsSpan(0, raw.Length - 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var weight) || weight <= 0) { context.Invalid("A text-column weight is invalid."); }
                            var left = Margin("start-indent"); var right = Margin("end-indent");
                            foreach (var side in new[] { "space-before", "space-after" })
                            { if (Margin(side) != 0) { context.Unsupported("Vertical text-column spacing has no mapping and is omitted."); } }
                            xml.CheckAttributes((Style, "rel-width"), (Fo, "start-indent"), (Fo, "end-indent"), (Fo, "space-before"), (Fo, "space-after"));
                            pages.AdmitScratch(checked(65536 + (weights.Count + 1L) * 256));
                            weights.Add(new(weight, left, right));
                            await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                        }
                        else if (xml.Is(Style, "column-sep"))
                        {
                            if (separatorLine is not null) { context.Invalid("A column separator is duplicated."); }
                            separatorLine = await ReadColumnSeparatorAsync(xml, count).ConfigureAwait(false);
                        }
                        else if (xml.Reader.NodeType == XmlNodeType.Element)
                        { xml.Unsupported("This column property group is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                    }
                }
                if (weights.Count != 0 && weights.Count != count) { context.Invalid("The column definition count does not match its declared count."); }
                if (weights.Count != 0 && (weights[0].Left != 0 || weights[^1].Right != 0))
                { context.Unsupported("Outer text-column margins have no qualified mapping and are omitted."); weights[0] = weights[0] with { Left = 0 }; weights[^1] = weights[^1] with { Right = 0 }; }
                columns = new(count, weights.Count == 0 ? gap : 0, weights.ToArray()) { Separator = separatorLine == true };
            }
            else if (page && xml.Is(Style, "footnote-sep"))
            {
                if (seenSeparator) { context.Invalid("A page footnote separator is duplicated."); }
                seenSeparator = true;
                separator = await DocumentFootnoteSeparator.ReadAsync(xml, properties, context).ConfigureAwait(false);
            }
            else if (page && xml.Is(Style, "background-image"))
            {
                if (emptyBackgroundImage is not null) { context.Invalid("A page background image is duplicated."); }
                emptyBackgroundImage = await ReadEmptyBackgroundImageAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                xml.Unsupported("This page/section property group and its behavior are omitted.");
                unmappedPaint |= page && (xml.Reader.NamespaceURI == Draw || xml.Is(Style, "background-fill"));
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected page/section property text."); }
        }
        return (columns, separator, emptyBackgroundImage is null ? null : !emptyBackgroundImage.Value, unmappedPaint);
        int Margin(string name)
        {
            var margin = xml.Reader.GetAttribute(name, Fo) is { } value ? properties.Length(value.Trim(), 20, true) ?? 0 : 0;
            if (margin < 0) { context.Unsupported("Negative column indents/spacing have no qualified mapping and become zero."); return 0; }
            if (margin > 31680) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Column indents/spacing exceed the native page range."); }
            return margin;
        }
    }

    private async Task<bool> ReadEmptyBackgroundImageAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        const string diagnostic = "This page/section property group and its behavior are omitted.";
        if (reader.GetAttribute("href", DocumentLinks.Xlink) is not null)
        {
            xml.Unsupported(diagnostic);
            await xml.SkipElementAsync().ConfigureAwait(false);
            return false;
        }

        xml.CheckAttributes((Style, "repeat"), (Style, "position"), (Style, "filter-name"),
            (OdtGraphicStyleReader.Draw, "opacity"), (DocumentLinks.Xlink, "actuate"),
            (DocumentLinks.Xlink, "show"), (DocumentLinks.Xlink, "type"));
        if (reader.IsEmptyElement) { return true; }
        var message = xml.DescribeUnsupported(diagnostic);
        var depth = reader.Depth;
        var empty = true;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
            if (reader.NodeType == XmlNodeType.Element)
            {
                if (empty) { context.Unsupported(message); empty = false; }
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            { context.Invalid("Unexpected text in a page background image."); }
        }
        return empty;
    }

    private async Task<bool> ReadColumnSeparatorAsync(XmlPart xml, int count)
    {
        var r = xml.Reader;
        var width = r.GetAttribute("width", Style)?.Trim();
        if (width is null) { context.Invalid("A column separator width is missing."); }
        var length = properties.UnroundedLength(width, 1, false, out _);
        var style = r.GetAttribute("style", Style)?.Trim() ?? "solid";
        if (style is not ("none" or "solid" or "dotted" or "dashed" or "dot-dashed"))
        { context.Invalid("The column separator line style is invalid."); }
        if (r.GetAttribute("vertical-align", Style)?.Trim() is not (null or "top" or "middle" or "bottom"))
        { context.Invalid("The column separator alignment is invalid."); }
        if (r.GetAttribute("color", Style) is { } color && !OdfLexical.TryRgbColor(color.Trim(), out _))
        { context.Invalid("The column separator color is invalid."); }
        var height = 100m;
        if (r.GetAttribute("height", Style) is { } raw)
        {
            var token = raw.Trim();
            if (!token.EndsWith('%') || !decimal.TryParse(token.AsSpan(0, token.Length - 1), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out height) || height is < 0 or > 100)
            { context.Invalid("The column separator height is outside the range 0 to 100 percent or is malformed."); }
        }
        xml.CheckAttributes((Style, "width"), (Style, "style"), (Style, "color"), (Style, "height"), (Style, "vertical-align"));
        await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
        if (count == 1 || style == "none" || length == 0 || height == 0) { return false; }
        context.Unsupported("Word draws a fixed solid black separator centered between occupied columns. Lossy conversion uses this native separator, which can differ from the authored stroke and extent.");
        return true;
    }

    private string Required(string? value) { if (string.IsNullOrEmpty(value)) { context.Invalid("A page/section style identity or reference is missing."); } return value; }
}
