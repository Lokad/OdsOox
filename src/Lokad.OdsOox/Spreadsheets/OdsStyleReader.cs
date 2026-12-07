using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsStyleReader(SpreadsheetStyles styles, bool mayUseContentFontFaces, bool calcProducer, ConversionContext context)
{
    public const string Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private const string Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private const string LegacyTable = "http://openoffice.org/2009/table";
    internal const string UnsupportedStyleProperty = "This source style property has no preservation mapping.";

    public async Task ReadContainerAsync(XmlPart xml, bool stylesDocument)
    {
        var container = xml.Reader.LocalName;
        var scope = container == "automatic-styles"
            ? stylesDocument ? StyleScope.StylesAutomatic : StyleScope.ContentAutomatic : StyleScope.Named;
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (container == "font-face-decls" && xml.Is(Style, "font-face"))
            {
                var name = Required(xml.Reader.GetAttribute("name", Style));
                var declared = xml.Reader.GetAttribute("font-family", Svg);
                var family = declared is null || declared.AsSpan().Trim(" \t\r\n").IsEmpty ? null : FontName(declared);
                // Styles-part lookups cannot borrow a content-local declaration.
                var reportUnmapped = stylesDocument || mayUseContentFontFaces || !xml.Reader.IsEmptyElement;
                var hints = FontHints.Read(xml, document: false, namedFamily: family is not null, reportUnmapped, context);
                styles.AddFontName(stylesDocument, name, family, hints);
                await FontHints.ReadSourcesAsync(xml, context).ConfigureAwait(false);
            }
            else if (container is "styles" or "automatic-styles" && (xml.Is(Style, "style") || xml.Is(Style, "default-style")))
            {
                await ReadStyleAsync(xml, scope, stylesDocument).ConfigureAwait(false);
            }
            else if (container is "styles" or "automatic-styles" && xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.NamespaceURI == OdsNumberStyleReader.Number)
            {
                await new OdsNumberStyleReader(styles.Numbers, context, chart: false).ReadAsync(xml, scope).ConfigureAwait(false);
            }
            else if (container == "automatic-styles" && xml.Is(Style, "page-layout")) { await styles.Printing.ReadLayoutAsync(xml, stylesDocument, false).ConfigureAwait(false); }
            else if (container == "styles" && xml.Is(Style, "default-page-layout")) { await styles.Printing.ReadLayoutAsync(xml, stylesDocument, true).ConfigureAwait(false); }
            else if (calcProducer && stylesDocument && container == "styles" && xml.Is(Draw, "gradient")
                && xml.Reader.GetAttribute("name", Draw) is { Length: > 0 } gradientName)
            {
                xml.Unsupported("This style family, number format or page layout has no preservation mapping.");
                styles.AddLinearGradient(gradientName, await OdsLinearGradient.ReadAsync(xml).ConfigureAwait(false));
            }
            else if (calcProducer && context.AllowsLossy && xml.Is(Draw, "stroke-dash"))
            {
                xml.Unsupported("This style family, number format or page layout has no preservation mapping.");
                var reader = xml.Reader;
                var longDash = stylesDocument && container == "styles" && reader.IsEmptyElement
                    && reader.GetAttribute("style", Draw) == "rect"
                    && reader.GetAttribute("dots1", Draw) == "1"
                    && reader.GetAttribute("dots1-length", Draw) == "800%"
                    && reader.GetAttribute("distance", Draw) == "300%"
                    && xml.FirstUnsupportedAttribute((Draw, "name"), (Draw, "display-name"), (Draw, "style"),
                        (Draw, "dots1"), (Draw, "dots1-length"), (Draw, "distance")) is null;
                styles.ObserveNoteOutlineDash(longDash ? reader.GetAttribute("name", Draw) : null);
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (stylesDocument && container == "styles" && xml.Is(Draw, "marker")
                && styles.NoteMarkers.AdmitsMarkerDeclaration(xml.Reader.GetAttribute("name", Draw)))
            { await xml.ConsumeEmptyAsync().ConfigureAwait(false); }
            else if (stylesDocument && container == "styles" && xml.Is(DocumentTheme.SourceNamespace, "theme")) { await styles.ReadThemeAsync(xml).ConfigureAwait(false); }
            else if (container == "master-styles" && xml.Is(Style, "master-page")) { await styles.Printing.ReadMasterAsync(xml, stylesDocument).ConfigureAwait(false); }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                xml.Unsupported("This style family, number format or page layout has no preservation mapping.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a style container."); }
        }
    }

    private async Task ReadStyleAsync(XmlPart xml, StyleScope scope, bool document)
    {
        var family = xml.Reader.GetAttribute("family", Style) switch
        {
            "table-cell" => (StyleFamily?)StyleFamily.Cell, "text" => StyleFamily.Text,
            "table-row" => StyleFamily.Row, "table-column" => StyleFamily.Column, "table" => StyleFamily.Table,
            "paragraph" => StyleFamily.Paragraph, "graphic" => StyleFamily.Graphic, _ => null
        };
        if (family is null)
        {
            xml.Unsupported("This source style family has no preservation mapping.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }
        var isDefault = xml.Is(Style, "default-style");
        var name = isDefault ? "" : Required(xml.Reader.GetAttribute("name", Style));
        var parent = xml.Reader.GetAttribute("parent-style-name", Style);
        var displayName = xml.Reader.GetAttribute("display-name", Style);
        var dataStyle = xml.Reader.GetAttribute("data-style-name", Style);
        var master = family == StyleFamily.Table ? xml.Reader.GetAttribute("master-page-name", Style) : null;
        if (dataStyle is not null && family != StyleFamily.Cell) { context.Unsupported("Number styles on non-cell style families have no preservation mapping."); }
        if (isDefault) { xml.CheckAttributes((Style, "family"), (Style, "data-style-name")); }
        else if (family == StyleFamily.Table) { xml.CheckAttributes((Style, "name"), (Style, "family"), (Style, "parent-style-name"), (Style, "display-name"), (Style, "master-page-name")); }
        else { xml.CheckAttributes((Style, "name"), (Style, "family"), (Style, "parent-style-name"), (Style, "display-name"), (Style, "data-style-name")); }
        if (displayName is not null && family is not (StyleFamily.Table or StyleFamily.Paragraph or StyleFamily.Graphic) && (scope != StyleScope.Named || family != StyleFamily.Cell))
        {
            context.Unsupported("Display names for automatic or non-cell styles have no target style-gallery mapping.");
        }
        var patch = new StylePatch { DataStyle = dataStyle is null || family != StyleFamily.Cell ? null : new NumberStyleReference(document, dataStyle), MasterPage = master };
        string? watermarkSource = null;
        var activeRasterColor = false;
        var printStyle = calcProducer && scope == StyleScope.StylesAutomatic && !isDefault && family is StyleFamily.Paragraph or StyleFamily.Text;
        var deferWatermark = context.AllowsLossy && scope == StyleScope.ContentAutomatic && !isDefault && parent is null;
        var localTabStyle = scope == StyleScope.ContentAutomatic && !isDefault && family == StyleFamily.Paragraph ? name : null;
        var namedShapeBold = scope == StyleScope.Named && document && !isDefault && family == StyleFamily.Graphic
            && styles.ShapeUnderlines.IsNamedGraphicStyle(name);
        var shapeBold = namedShapeBold || scope == StyleScope.ContentAutomatic && !isDefault && (family switch
        {
            StyleFamily.Text => styles.ShapeUnderlines.IsDirectShapeUnderlineSpan(name),
            StyleFamily.Graphic or StyleFamily.Paragraph => styles.ShapeUnderlines.IsFrameTextStyle(family.Value, name),
            _ => false
        });
        var shapeSpacing = scope == StyleScope.ContentAutomatic && !isDefault && parent is null && (family switch
        {
            StyleFamily.Text => styles.ShapeUnderlines.IsDirectShapeSpacingSpan(name),
            StyleFamily.Paragraph => styles.ShapeUnderlines.IsDirectShapeSpacingParagraph(name),
            _ => false
        });
        var shapeLayout = localTabStyle is not null && parent is null && styles.ShapeUnderlines.IsDirectShapeLayoutParagraph(name);
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    var property = xml.Reader.LocalName;
                    if (!isDefault && family == StyleFamily.Cell && xml.Is(Style, "map"))
                    { await styles.Conditions.ReadMapAsync(xml, new(family.Value, scope, name)).ConfigureAwait(false); continue; }
                    var supported = xml.Reader.NamespaceURI == Style && family switch
                    {
                        StyleFamily.Cell => property is "text-properties" or "table-cell-properties" or "paragraph-properties",
                        StyleFamily.Text => property == "text-properties",
                        StyleFamily.Paragraph => property is "text-properties" or "paragraph-properties",
                        StyleFamily.Graphic => property is "graphic-properties" or "text-properties" or "paragraph-properties",
                        StyleFamily.Row => property == "table-row-properties",
                        StyleFamily.Column => property == "table-column-properties", StyleFamily.Table => property == "table-properties", _ => false
                    };
                    if (!supported)
                    {
                        xml.Unsupported("This style property group has no preservation mapping.");
                        if (calcProducer && !isDefault && family == StyleFamily.Paragraph && scope == StyleScope.ContentAutomatic
                            && xml.Is(OdfPackage.LibreOfficeExtension, "graphic-properties"))
                        {
                            var eligible = seen.Add(property) && xml.Reader.IsEmptyElement && xml.Reader.GetAttribute("fill", Draw) == "gradient"
                                && xml.FirstUnsupportedAttribute((Draw, "fill"), (Draw, "fill-gradient-name")) is null;
                            patch = patch with { GradientName = eligible ? xml.Reader.GetAttribute("fill-gradient-name", Draw) : null };
                        }
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    if (!seen.Add(property)) { context.Invalid("A style property group is duplicated."); }
                    var next = ReadProperties(xml, property, document, family.Value, isDefault,
                        localTabStyle, scope == StyleScope.ContentAutomatic && !isDefault && family == StyleFamily.Graphic ? name : null,
                        printStyle, shapeBold, shapeSpacing, shapeLayout, deferWatermark, ref watermarkSource, ref activeRasterColor);
                    if (family == StyleFamily.Graphic && patch.Direction is { } priorMode && next.Direction is { } nextMode && priorMode != nextMode)
                    { context.Invalid("Graphic and paragraph writing modes in one graphic style must agree."); }
                    if (calcProducer && context.AllowsLossy && family == StyleFamily.Graphic && property == "graphic-properties")
                    {
                        var reader = xml.Reader;
                        var markerEnd = reader.GetAttribute("marker-end", Draw) is { Length: > 0 };
                        if (document && scope == StyleScope.Named)
                        {
                            if (name == "Note" && parent == "Default")
                            { next = next with { NoteOutlineDash = next.Shape.Stroke == "dash" ? reader.GetAttribute("stroke-dash", Draw) : null, HasNoteEndMarker = markerEnd }; }
                            else if (isDefault || name == "Default")
                            { next = next with { HasNoteEndMarker = markerEnd }; }
                        }
                        else if (scope == StyleScope.ContentAutomatic && parent == "Note")
                        {
                            var clearsStartMarker = reader.GetAttribute("marker-start", Draw) == ""
                                && reader.GetAttribute("stroke-dash", Draw) is null && !markerEnd;
                            var markerWidth = reader.GetAttribute("marker-start-width", Draw);
                            next = next with
                            {
                                ClearsNoteStartMarker = clearsStartMarker && markerWidth == "0in",
                                LocalNoteOutlineJoin = clearsStartMarker && markerWidth is null or "0in"
                                    && next.Shape.StrokeJoin is "round" or "bevel" or "miter" ? next.Shape.StrokeJoin : null
                            };
                        }
                    }
                    var admitsTabStops = property == "paragraph-properties" && family is StyleFamily.Graphic or StyleFamily.Paragraph;
                    var stops = await ReadNestedPropertiesAsync(xml, admitsTabStops).ConfigureAwait(false);
                    if (stops is not null) { next = next with { TabStops = stops }; }
                    patch = patch.Overlay(next);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a style definition."); }
            }
        }
        // Calc saves an object-level single underline without the type, both in child
        // graphic styles and on the corresponding automatic paragraph.
        if (namedShapeBold) { patch = patch with { Font = patch.Font with { UnderlineType = "single" } }; }
        else if (!isDefault && patch.Font is { UnderlineStyle: "solid", UnderlineType: null, UnderlineColor: not null }
            && (family == StyleFamily.Graphic && parent is not null && scope is (StyleScope.Named or StyleScope.ContentAutomatic)
                || family == StyleFamily.Paragraph && parent is null && scope == StyleScope.ContentAutomatic))
        { patch = patch with { Font = patch.Font with { SingleShapeUnderline = true } }; }
        if (isDefault) { styles.SetDefault(family.Value, patch, activeRasterColor); }
        else { styles.Add(new(family.Value, scope, name), parent, displayName, patch, watermarkSource); }
    }

    private static bool IsZeroStrokeOpacity(string value, CancellationToken cancellationToken)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        if (text.IsEmpty || text[0] == '+') { return false; }
        var percent = text[^1] == '%';
        var exponent = percent ? -1 : text.IndexOfAny('e', 'E');
        var number = exponent >= 0 ? text[..exponent] : percent ? text[..^1] : text;
        // Check the digits independently of any rounding, including underflow in a scalar.
        return OdfLexical.SignedDecimal(number, cancellationToken) == DecimalSyntax.Valid
            && number.IndexOfAnyExcept("0.-") < 0
            && (exponent < 0 || OdfLexical.TryDouble(text, out var scalar) && scalar == 0);
    }

    private static bool IsZeroAbsoluteLength(string value, CancellationToken cancellationToken)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        return OdfLexical.LengthUnit(text) != OdfLengthUnit.Unknown
            && OdfLexical.SignedDecimal(text[..^2], cancellationToken) == DecimalSyntax.Valid
            && text[..^2].IndexOfAnyExcept("0.-+") < 0;
    }

    private static PrintTextPosition? PrintPosition(string value)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        var separator = text.IndexOfAny(" \t\r\n");
        if (separator < 0) { return null; }
        var shift = text[..separator];
        var size = text[(separator + 1)..].Trim(" \t\r\n");
        if (shift is "0%" && size is "100%") { return PrintTextPosition.Baseline; }
        if (size is not "58%") { return null; }
        return shift switch { "101%" => PrintTextPosition.Superscript, "-101%" => PrintTextPosition.Subscript, _ => null };
    }

    private StylePatch ReadProperties(XmlPart xml, string property, bool document, StyleFamily family, bool isDefault,
        string? localTabStyle, string? localGraphicStyle, bool printStyle, bool shapeBold, bool shapeSpacing, bool shapeLayout, bool deferWatermark,
        ref string? watermarkSource, ref bool activeRasterColor)
    {
        var patch = new StylePatch();
        var automatic = property == "text-properties" ? xml.Reader.GetAttribute("use-window-font-color", Style) : null;
        var font = new FontPatch
        {
            Latin = new() { StylesDocument = document },
            AutomaticColor = automatic is null ? null : Boolean(automatic.AsSpan().Trim(" \t\r\n"))
        };
        BorderSide? allBorders = null;
        long? allShapePadding = null;
        string? legacyTabColor = null;
        var breakSeen = false;
        var hasLanguages = false;
        var shapeParagraphLayout = shapeLayout && property == "paragraph-properties"
            && xml.Reader.GetAttribute("writing-mode", Style) is null or "lr-tb" or "lr"
            && xml.Reader.GetAttribute("writing-mode-automatic", Style) is null or "false" or "0";
        var leftMargin = shapeParagraphLayout && xml.Reader.GetAttribute("margin-left", Fo) is { } left
            ? ShapeParagraphLength(left, signed: false) : null;
        var shapeParagraphGaps = shapeParagraphLayout && xml.Reader.GetAttribute("margin", Fo) is null
            && xml.Reader.GetAttribute("contextual-spacing", Style) is null or "false" or "0";
        var shapeLineSpacing = shapeParagraphLayout && xml.Reader.GetAttribute("line-height-at-least", Style) is null
            && xml.Reader.GetAttribute("line-spacing", Style) is null
            && xml.Reader.GetAttribute("font-independent-line-spacing", Style) is null or "false" or "0";
        if (xml.Reader.MoveToFirstAttribute())
        {
            do
            {
                var reader = xml.Reader;
                if (reader.NamespaceURI == "http://www.w3.org/2000/xmlns/") { continue; }
                var value = reader.Value;
                var ns = reader.NamespaceURI;
                var name = reader.LocalName;
                if (property == "text-properties")
                {
                    if (ReadFontProfile(ns, name, value)) { }
                    else if (family != StyleFamily.Cell && TextLanguage.IsAttribute(ns, name)) { hasLanguages = true; }
                    else if (family != StyleFamily.Cell && ns == Style && name == "letter-kerning")
                    { font = font with { Kerning = Boolean(value.AsSpan().Trim(" \t\r\n")) }; }
                    else if (shapeSpacing && ns == Fo && name == "letter-spacing" && ShapeLetterSpacing(value) is { } spacing)
                    { font = font with { LetterSpacing = spacing }; }
                    else if (ns == Fo && name == "color") { font = font with { Color = Color(value) }; }
                    else if (ns == Style && name == "use-window-font-color") { }
                    else if (printStyle && ns == Style && name == "text-position" && PrintPosition(value) is { } position)
                    { font = font with { PrintPosition = position }; }
                    else if (name == "opacity" && ns is DocumentTheme.SourceNamespace or Draw)
                    {
                        var opacity = OdfOpacity.Read(value, context);
                        // Calc saves zero with its automatic-color selector.
                        var opaque = opacity == 100000 || opacity == 0 && font.AutomaticColor == true;
                        if (family is StyleFamily.Graphic or StyleFamily.Text) { patch = patch with { TextOpaque = opaque }; }
                        if (!opaque) { UnsupportedProperty(); }
                    }
                    else if (ns == Style && name == "text-underline-style")
                    {
                        font = font with { UnderlineStyle = Choice(value, "solid", "none") ? "solid" : "none" };
                    }
                    else if (ns == Style && name == "text-underline-type")
                    {
                        font = font with { UnderlineType = Enum(value, "single", "double", "none") };
                    }
                    else if (ns == Style && name == "text-underline-width")
                    {
                        var heavy = OdfTextDecoration.ReadSpreadsheetUnderlineWidth(xml, shapeBold, context);
                        if (heavy || family is StyleFamily.Graphic or StyleFamily.Paragraph or StyleFamily.Text)
                        { font = font with { BoldShapeUnderline = heavy }; }
                    }
                    else if (ns == Style && name == "text-underline-color")
                    {
                        var underlineColor = OdfTextDecoration.ReadColor(value.AsSpan().Trim(" \t\r\n"), "underline", context);
                        if (family != StyleFamily.Cell) { font = font with { UnderlineColor = underlineColor }; }
                        else if (underlineColor != "auto")
                        { xml.Unsupported("Separate underline colors have no preservation mapping; the native line follows its text color."); }
                    }
                    else if (ns == Style && name == "text-line-through-style") { font = font with { Strike = Choice(value, "solid", "none") }; }
                    else { UnsupportedProperty(); }
                }
                else if (property == "graphic-properties")
                {
                    if (ns == OdfPackage.LibreOfficeExtension && name == ShapeDecorations.Attribute)
                    {
                        if (localGraphicStyle is not null && OdfLexical.TryBoolean(value, out var decorative)
                            && styles.Decorations.Admits(localGraphicStyle, decorative))
                        { patch = patch with { Decorative = decorative }; }
                        else { UnsupportedProperty(); }
                    }
                    else if (ns == Draw && name is "marker-start" or "marker-start-width" or "marker-start-center")
                    {
                        if (!styles.NoteMarkers.AdmitsLocalDeclaration(localGraphicStyle)) { UnsupportedProperty(); }
                    }
                    else if (ns == Draw && name is "fill" or "stroke")
                    {
                        var kind = name == "fill" ? Enum(value, "none", "solid", "bitmap", "gradient", "hatch") : Enum(value, "none", "solid", "dash");
                        if (kind is not ("none" or "solid")) { UnsupportedProperty(); }
                        patch = patch with { Shape = name == "fill" ? patch.Shape with { Fill = kind } : patch.Shape with { Stroke = kind } };
                    }
                    else if (ns == Draw && name == "fill-gradient-name")
                    {
                        if (calcProducer) { patch = patch with { GradientName = value }; }
                        UnsupportedProperty();
                    }
                    else if (ns == Draw && name == "fill-color") { patch = patch with { Shape = patch.Shape with { FillColor = Color(value) } }; }
                    else if (ns == Svg && name == "stroke-color") { patch = patch with { Shape = patch.Shape with { StrokeColor = Color(value) } }; }
                    else if (ns == Svg && name == "stroke-opacity")
                    {
                        UnsupportedProperty();
                        patch = patch with { StrokeOpacity = value.AsSpan().Trim(" \t\r\n") switch
                        {
                            "100%" => NoteStrokeOpacity.Opaque,
                            _ => IsZeroStrokeOpacity(value, context.CancellationToken)
                                ? NoteStrokeOpacity.Transparent : NoteStrokeOpacity.Other
                        } };
                    }
                    else if (ns == Draw && name == "opacity") { patch = patch with { Shape = patch.Shape with { FillOpacity = OdfOpacity.Read(value, context) } }; }
                    else if (ns == Draw && patch.Shape.Shadow.TryRead(name, value, context, out var shadow))
                    { patch = patch with { Shape = patch.Shape with { Shadow = shadow } }; }
                    else if (ns == Svg && name == "stroke-width")
                    {
                        var width = OdfDrawingLength.Read(value, false, context);
                        if (width > 20116800) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The shape line exceeds the native width bound."); }
                        patch = patch with { Shape = patch.Shape with { StrokeWidth = width } };
                    }
                    else if (ns == Draw && name == "stroke-linejoin")
                    {
                        if (value is not ("miter" or "round" or "bevel" or "middle" or "none")) { context.Invalid("A shape line join is invalid."); }
                        if (value is "middle" or "none") { UnsupportedProperty(); }
                        patch = patch with { Shape = patch.Shape with { StrokeJoin = value } };
                    }
                    else if (ns == Svg && name == "stroke-linecap")
                    {
                        if (value is not ("butt" or "round" or "square")) { context.Invalid("A shape line cap is invalid."); }
                        patch = patch with { Shape = patch.Shape with { StrokeCap = value } };
                    }
                    else if (ns == Draw && name == "textarea-vertical-align")
                    { patch = patch with { Shape = patch.Shape with { Vertical = Enum(value, "top", "middle", "bottom", "justify") } }; }
                    else if (ns == Fo && name == "wrap-option")
                    {
                        var wrapping = value.AsSpan().Trim(" \t\r\n");
                        if (wrapping is not ("wrap" or "no-wrap")) { context.Invalid("A shape text-wrap selector is invalid."); }
                        patch = patch with { Shape = patch.Shape with { Wrap = wrapping is "wrap" } };
                    }
                    else if (ns == Draw && name is "auto-grow-height" or "auto-grow-width")
                    {
                        var grow = Boolean(value.AsSpan().Trim(" \t\r\n"));
                        patch = patch with { Shape = name == "auto-grow-height" ? patch.Shape with { GrowHeight = grow } : patch.Shape with { GrowWidth = grow } };
                    }
                    else if (ns == Fo && name is "min-height" or "min-width" or "max-height" or "max-width"
                        || ns == Draw && name is "fit-to-size" or "fit-to-contour" || ns == Style && name == "overflow-behavior")
                    {
                        UnsupportedProperty();
                        if (ns != Fo || name != "min-height" || !IsZeroAbsoluteLength(value, context.CancellationToken))
                        { patch = patch with { HasUnsupportedTextBoxSizing = true }; }
                    }
                    else if (ns == Style && name == "writing-mode")
                    {
                        var mode = ShapeWritingMode(value, context);
                        patch = patch with { Direction = mode };
                    }
                    else if (ns == Fo && name is "padding" or "padding-left" or "padding-right" or "padding-top" or "padding-bottom")
                    {
                        var size = OdfDrawingLength.Read(value, false, context);
                        if (size > int.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The shape text inset exceeds the native coordinate bound."); }
                        if (name == "padding") { allShapePadding = size; }
                        else { patch = patch with { Shape = name switch
                        {
                            "padding-left" => patch.Shape with { Left = size }, "padding-right" => patch.Shape with { Right = size },
                            "padding-top" => patch.Shape with { Top = size }, _ => patch.Shape with { Bottom = size }
                        } }; }
                    }
                    else if (ns == Draw && name == "image-opacity") { patch = patch with { PictureOpacity = OdfOpacity.Read(value, context) }; }
                    else if (ns == Draw && OdfRasterColorDefaults.IsColorProperty(name))
                    {
                        if (!OdfRasterColorDefaults.IsNeutral(name, value, context.CancellationToken))
                        {
                            activeRasterColor = true;
                            if (deferWatermark && name == "color-mode" && value.AsSpan().Trim(" \t\r\n").SequenceEqual("watermark")
                                && OdfRasterColorDefaults.HasNeutralWatermarkCompanions(reader, context.CancellationToken))
                            { watermarkSource = xml.DescribeUnsupported(""); }
                            else { UnsupportedProperty(); }
                        }
                    }
                    else if (ns == Fo && name == "clip") { patch = patch with { ImageCrop = OdfImageCrop.Read(value, context) }; }
                    else if (ns == Style && name == "mirror")
                    {
                        if (value is not ("none" or "horizontal" or "vertical" or "horizontal vertical" or "vertical horizontal"))
                        { context.Unsupported("Page-dependent or unknown picture mirroring has no native mapping; the picture is not mirrored."); }
                        patch = patch with { PictureFlipHorizontal = value is "horizontal" or "horizontal vertical" or "vertical horizontal",
                            PictureFlipVertical = value is "vertical" or "horizontal vertical" or "vertical horizontal" };
                    }
                    else if (ns == Fo && name is "border" or "border-left" or "border-right" or "border-top" or "border-bottom" && value == "none"
                        || ns == Style && name == "print-content" && Boolean(value)
                        || ns == Style && name == "wrap" && value is "none" or "run-through") { }
                    else { UnsupportedProperty(); }
                }
                else if (property == "paragraph-properties" && family is StyleFamily.Paragraph or StyleFamily.Graphic && ns == Style && name == "writing-mode")
                {
                    var mode = ShapeWritingMode(value, context);
                    patch = patch with { Direction = mode };
                }
                else if (property == "paragraph-properties" && family is StyleFamily.Paragraph or StyleFamily.Graphic && ns == Style && name == "writing-mode-automatic")
                { patch = patch with { AutomaticDirection = Boolean(value.AsSpan().Trim(" \t\r\n")) }; }
                else if (property == "paragraph-properties" && family is StyleFamily.Paragraph or StyleFamily.Graphic && ns == Style && name == "punctuation-wrap")
                { patch = patch with { HangingPunctuation = Choice(value, "hanging", "simple") }; }
                else if (localTabStyle is not null && property == "paragraph-properties"
                    && ns == OdfPackage.LibreOfficeExtension && name == ShapeTabIntervals.Attribute)
                {
                    if (!styles.TabIntervals.Retain(localTabStyle, value, xml)) { UnsupportedProperty(); }
                }
                else if (property == "paragraph-properties" && family is StyleFamily.Paragraph or StyleFamily.Graphic
                    && ns == Style && name == "font-independent-line-spacing")
                {
                    if (Boolean(value.AsSpan().Trim(" \t\r\n")))
                    { xml.Unsupported("Font-independent shape line spacing has no native mapping. The line height uses font metrics."); }
                }
                else if (shapeLineSpacing && ns == Fo && name == "line-height" && ShapeLineSpacing(value) is { } lineSpacing)
                { patch = patch with { LabelLineSpacing = lineSpacing }; }
                else if (shapeParagraphGaps && ns == Fo && name is "margin-top" or "margin-bottom"
                    && ShapeParagraphGap(value) is { } gap)
                { patch = name == "margin-top" ? patch with { LabelSpaceBefore = gap } : patch with { LabelSpaceAfter = gap }; }
                else if (shapeParagraphLayout && ns == Fo && name is "margin-left" or "margin-right" or "text-indent")
                {
                    switch (name)
                    {
                        case "margin-left" when leftMargin is not null:
                            patch = patch with { LabelLeftMargin = leftMargin };
                            break;
                        case "margin-right" when ShapeParagraphLength(value, signed: false) == 0:
                            break;
                        case "text-indent" when ShapeParagraphLength(value, signed: true) is { } indent
                            && (indent == 0 || leftMargin is > 0 && indent >= -leftMargin.Value):
                            patch = patch with { LabelFirstLineIndent = indent };
                            break;
                        default:
                            UnsupportedProperty();
                            break;
                    }
                }
                else if (property == "paragraph-properties" && ns == Fo && name == "text-align")
                {
                    patch = patch with { Horizontal = family is StyleFamily.Paragraph or StyleFamily.Graphic
                        ? Enum(value, "left", "center", "right", "justify", "start", "end") : Enum(value, "left", "center", "right", "justify") };
                }
                else if (property == "table-cell-properties")
                {
                    if (ns == Fo && name == "background-color") { patch = patch with { Fill = value == "transparent" ? "none" : Color(value) }; }
                    else if (ns == Fo && name == "border") { allBorders = Border(value, diagonal: false); }
                    else if (ns == Fo && name == "border-left") { patch = patch with { Left = Border(value, diagonal: false) }; }
                    else if (ns == Fo && name == "border-right") { patch = patch with { Right = Border(value, diagonal: false) }; }
                    else if (ns == Fo && name == "border-top") { patch = patch with { Top = Border(value, diagonal: false) }; }
                    else if (ns == Fo && name == "border-bottom") { patch = patch with { Bottom = Border(value, diagonal: false) }; }
                    else if (ns == Style && name == "diagonal-bl-tr") { patch = patch with { DiagonalUp = Border(value, diagonal: true) }; }
                    else if (ns == Style && name == "diagonal-tl-br") { patch = patch with { DiagonalDown = Border(value, diagonal: true) }; }
                    else if (ns == Style && name == "vertical-align")
                    {
                        var alignment = Enum(value, "top", "middle", "bottom");
                        patch = patch with { Vertical = alignment == "middle" ? "center" : alignment };
                    }
                    else if (ns == Fo && name == "wrap-option") { patch = patch with { Wrap = Choice(value, "wrap", "no-wrap") }; }
                    else if (ns == Style && name == "shrink-to-fit") { patch = patch with { Shrink = Boolean(value) }; }
                    else if (ns == Style && name == "text-align-source")
                    { patch = patch with { ValueTypeAlignment = Choice(value, "value-type", "fix") }; }
                    else if (ns == Style && name == "cell-protect") { patch = patch with { Protection = CellProtection.Read(value, context) }; }
                    else if (ns == Style && name == "rotation-angle")
                    {
                        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var angle) || angle < 0 || angle > 359) { context.Invalid("The cell rotation is invalid."); }
                        if (angle is > 90 and < 270) { context.Unsupported("Cell rotations between 90 and 270 degrees have no XLSX mapping."); angle = 0; }
                        patch = patch with { Rotation = angle <= 90 ? angle : 450 - angle };
                    }
                    else { UnsupportedProperty(); }
                }
                else if (ns == Style && property == "table-row-properties" && name == "row-height") { patch = patch with { Height = Length(value, 0, 409) }; }
                else if (ns == Style && property == "table-column-properties" && name == "column-width")
                {
                    // The native width bound depends on the resolved default cell font.
                    patch = patch with { Width = Length(value, 0, double.MaxValue) };
                }
                else if (ns == Style && (property == "table-row-properties" && name == "use-optimal-row-height"
                    || property == "table-column-properties" && name == "use-optimal-column-width")) { patch = patch with { Optimal = Boolean(value) }; }
                else if (property is "table-row-properties" or "table-column-properties" && ns == Fo && name is "break-before" or "break-after")
                {
                    if (breakSeen) { context.Invalid("A row or column property group cannot specify both break-before and break-after."); }
                    breakSeen = true;
                    var text = value.AsSpan().Trim(" \t\r\n");
                    if (text is not ("auto" or "page" or "column")) { context.Invalid("A spreadsheet break must be auto, page or column."); }
                    if (text is "column") { xml.Unsupported("Column-flow breaks have no qualified XLSX mapping; this break declaration is omitted."); }
                    patch = name == "break-before" ? patch with { BreakBefore = text is "page" } : patch with { BreakAfter = text is "page" };
                }
                else if (property == "table-properties" && ns == Style && name == "writing-mode") { patch = patch with { Direction = WritingMode(xml, context) }; }
                else if (property == "table-properties" && ns == Style && name == "page-number") { patch = patch with { PrintStart = SpreadsheetPrintStyles.Start(value, true, context) }; }
                else if (property == "table-properties" && ns == OdfPackage.Table && name == "display")
                { patch = patch with { TableVisible = Boolean(value) }; }
                else if (property == "table-properties" && name == "tab-color" && ns is OdfPackage.Table or LegacyTable)
                {
                    var color = Color(value);
                    if (ns == OdfPackage.Table) { patch = patch with { TabColor = color }; }
                    else { legacyTabColor = color; }
                }
                else { UnsupportedProperty(); }
            } while (xml.Reader.MoveToNextAttribute());
            xml.Reader.MoveToElement();
        }
        // A font-face alias and side-specific borders take precedence over their fallbacks,
        // independently of XML attribute order.
        if (property == "text-properties")
        {
            font = font with
            {
                Latin = ReadHints(font.Latin, ""), Asian = ReadHints(font.Asian, "-asian"), Complex = ReadHints(font.Complex, "-complex")
            };
            if (hasLanguages)
            {
                var nonePair = isDefault && family == StyleFamily.Graphic
                    ? TextLanguage.NonePair.WarnAndInherit : TextLanguage.NonePair.Invalid;
                var latin = TextLanguage.Read(xml.Reader, "", nonePair, context);
                var asian = TextLanguage.Read(xml.Reader, "-asian", nonePair, context);
                var complex = TextLanguage.Read(xml.Reader, "-complex", nonePair, context);
                if (latin != default || asian != default || complex != default)
                { font = font with { Languages = new(latin, asian, complex) }; }
            }
        }
        font = font.PreferAliases();
        if (patch.TabColor is { } tabColor && legacyTabColor is not null && tabColor != legacyTabColor)
        { context.Unsupported("The standard and legacy tab colors disagree. Lossy conversion retains the standard color."); }
        return patch with
        {
            Font = font, Left = patch.Left ?? allBorders, Right = patch.Right ?? allBorders,
            Top = patch.Top ?? allBorders, Bottom = patch.Bottom ?? allBorders,
            TabColor = patch.TabColor ?? legacyTabColor,
            Shape = allShapePadding is null ? patch.Shape : patch.Shape with
            { Left = patch.Shape.Left ?? allShapePadding, Right = patch.Shape.Right ?? allShapePadding, Top = patch.Shape.Top ?? allShapePadding, Bottom = patch.Shape.Bottom ?? allShapePadding }
        };

        void UnsupportedProperty() => xml.Unsupported(UnsupportedStyleProperty);

        FontProfile ReadHints(FontProfile profile, string suffix)
        {
            var hints = FontHints.ReadText(xml, suffix, document: false, reportUnmapped: true, context);
            var directName = hints is null ? null : profile.Name;
            var family = hints?.Family;
            if (profile.Alias is { } alias && (directName is not null || styles.HasUnboundFontFaces))
            {
                if (!styles.TryFontFace(document, alias, out var face))
                {
                    if (directName is not null) { context.Invalid("A style refers to a missing font-face declaration."); }
                }
                else if (face.Name is null)
                {
                    styles.ReportUnboundFontFace();
                    profile = profile with { Alias = null };
                }
                else if (directName is not null)
                {
                    if (!FontHints.MatchNames(directName, face.Name, context)) { return profile; }
                    if (face.Hints.Family is not null && family is not null && face.Hints.Family != family)
                    { context.Unsupported("Conflicting direct and declared font hints require loss permission; the alias declaration is retained."); }
                    family = face.Hints.Family ?? family;
                }
            }
            return directName is not null ? profile with { Family = family } : profile;
        }

        bool ReadFontProfile(string ns, string name, string value)
        {
            if (FontHints.IsTextAttribute(ns, name)) { return true; }
            var script = TextScript.Latin;
            if (ns == Style && name.EndsWith("-asian", StringComparison.Ordinal)) { name = name[..^6]; script = TextScript.Asian; }
            else if (ns == Style && name.EndsWith("-complex", StringComparison.Ordinal)) { name = name[..^8]; script = TextScript.Complex; }
            var profile = font.Profile(script);
            if ((ns == Fo || script != TextScript.Latin) && name == "font-family") { profile = profile with { Name = FontName(value), StylesDocument = document }; }
            else if (ns == Style && name == "font-name") { profile = profile with { Alias = Required(value), StylesDocument = document }; }
            else if ((ns == Fo || script != TextScript.Latin) && name == "font-size") { profile = profile with { Size = Length(value, 1, 409) }; }
            else if ((ns == Fo || script != TextScript.Latin) && name == "font-weight") { profile = profile with { Bold = Choice(value, "bold", "normal") }; }
            else if ((ns == Fo || script != TextScript.Latin) && name == "font-style") { profile = profile with { Italic = Choice(value, "italic", "normal") }; }
            else { return false; }
            font = font.WithProfile(script, profile); return true;
        }
    }

    private async Task<IReadOnlyList<DrawingTabStop>?> ReadNestedPropertiesAsync(XmlPart xml, bool admitsTabStops = false)
    {
        if (xml.Reader.IsEmptyElement) { return null; }
        IReadOnlyList<DrawingTabStop>? stops = null;
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (admitsTabStops && xml.Is(Style, "tab-stops"))
            {
                if (stops is not null) { context.Invalid("A tab-stop list is duplicated."); }
                stops = await ReadTabStopsAsync(xml).ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                xml.Unsupported("Nested style properties have no preservation mapping.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in style properties."); }
        }
        return stops;
    }

    private async Task<IReadOnlyList<DrawingTabStop>> ReadTabStopsAsync(XmlPart xml)
    {
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return []; }
        List<DrawingTabStop>? stops = null;
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Is(Style, "tab-stop"))
            {
                var stop = ReadTabStop(xml);
                await ReadNestedPropertiesAsync(xml).ConfigureAwait(false);
                if (stop is not { } current) { continue; }
                var existing = stops?.FindIndex(prior => prior.Position == current.Position) ?? -1;
                if (existing >= 0)
                {
                    if (stops![existing] != current)
                    {
                        context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                            "Different worksheet shape tab alignments share one native position.");
                    }
                    continue;
                }
                if (stops?.Count == 32)
                {
                    context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                        "Worksheet shape paragraphs support at most 32 distinct native tab stops.");
                }
                styles.AdmitTabStorage();
                (stops ??= []).Add(current);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                xml.Unsupported("This tab-stop collection child has no preservation mapping.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            { context.Invalid("Unexpected text in a tab-stop collection."); }
        }
        stops?.Sort(static (first, second) => first.Position.CompareTo(second.Position));
        return stops is null ? [] : stops;
    }

    private DrawingTabStop? ReadTabStop(XmlPart xml)
    {
        var reader = xml.Reader;
        var alignment = reader.GetAttribute("type", Style)?.Trim(' ', '\t', '\r', '\n') switch
        {
            null or "left" => DrawingTabAlignment.Left,
            "center" => DrawingTabAlignment.Center,
            "right" => DrawingTabAlignment.Right,
            "char" => DrawingTabAlignment.Decimal,
            _ => (DrawingTabAlignment?)null
        };
        if (alignment is null) { context.Invalid("A worksheet shape tab-stop alignment is invalid."); }
        var delimiter = Character("char");
        if (alignment == DrawingTabAlignment.Decimal && delimiter is null)
        { context.Invalid("A character-aligned worksheet shape tab stop requires a delimiter."); }
        var position = reader.GetAttribute("position", Style);
        if (string.IsNullOrEmpty(position)) { context.Invalid("A worksheet shape tab stop requires a physical position."); }
        var token = position.AsSpan().Trim(" \t\r\n");
        const string subject = "A worksheet shape tab position";
        if (!OdfDrawingLength.TryReadValue(token, context, out var coordinate, subject, allowPixels: true))
        {
            context.Invalid(subject + " is not a physical length.");
        }
        if (coordinate < int.MinValue || coordinate > int.MaxValue)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, subject + " exceeds the native coordinate range."); }
        xml.CheckAttributes((Style, "position"), (Style, "type"), (Style, "char"), (Style, "leader-style"),
            (Style, "leader-type"), (Style, "leader-text"), (Style, "leader-text-style"), (Style, "leader-color"), (Style, "leader-width"));
        var leader = Character("leader-text");
        var leaderStyle = reader.GetAttribute("leader-style", Style)?.Trim(' ', '\t', '\r', '\n');
        var leaderType = reader.GetAttribute("leader-type", Style)?.Trim(' ', '\t', '\r', '\n');
        if (leader is not null ? leader != " " : leaderStyle is not (null or "none") && leaderType != "none")
        { xml.Unsupported("Worksheet shape tab leaders have no native mapping; the position and alignment are retained."); }
        if (coordinate < 0)
        {
            xml.Unsupported("Negative worksheet shape tab positions have no qualified mapping; the stop is omitted.");
            return null;
        }
        if (alignment == DrawingTabAlignment.Decimal)
        {
            xml.Unsupported("Character-aligned worksheet shape tabs have no portable native delimiter; native decimal alignment is used.");
        }
        return new((int)decimal.Round(coordinate, MidpointRounding.AwayFromZero), alignment.Value);

        string? Character(string name)
        {
            var value = reader.GetAttribute(name, Style);
            if (value is not null && (value.Length == 0 || !Rune.TryGetRuneAt(value, 0, out var rune) || rune.Utf16SequenceLength != value.Length))
            { context.Invalid("A worksheet shape tab character must be one Unicode scalar."); }
            return value;
        }
    }

    private string Required(string? value)
    {
        if (string.IsNullOrEmpty(value)) { context.Invalid("A style or font declaration is missing a required name."); }
        return value;
    }

    private string FontName(string value)
    {
        if (FontHints.ReadFamily(value, out var name, out var remaining) != FontFamilySyntax.Valid)
        { context.Invalid("A spreadsheet font family list is invalid."); }
        if (name.IsEmpty || name.Length > 31 || name.IndexOfAnyInRange('\0', '\x1f') >= 0)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A font name is empty, contains a control character, or exceeds the supported XLSX font-name bound.");
        }
        if (!remaining.IsEmpty)
        {
            do
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (FontHints.ReadFamily(remaining[1..], out var fallback, out remaining) != FontFamilySyntax.Valid
                    || fallback.Trim().IsEmpty || fallback.IndexOfAnyInRange('\0', '\x1f') >= 0)
                { context.Invalid("A spreadsheet font family list is invalid."); }
            } while (!remaining.IsEmpty);
            context.Unsupported("The font fallback list is reduced to its first family.");
        }
        if (name.Contains(','))
        { context.Unsupported("Calc can normalize a comma in a font family on XLSX save. Lossy conversion retains the requested name."); }
        return name.ToString();
    }

    private bool Boolean(ReadOnlySpan<char> value)
    {
        if (!OdfLexical.TryBoolean(value, out var result)) { context.Invalid("A style boolean is invalid."); }
        return result;
    }

    private bool Choice(string value, string enabled, string disabled)
    {
        if (value == enabled) { return true; }
        if (value != disabled) { context.Unsupported("This style property value has no preservation mapping."); }
        return false;
    }

    private string Enum(string value, params ReadOnlySpan<string> values)
    {
        foreach (var item in values) { if (value == item) { return item; } }
        context.Unsupported("This style property value has no preservation mapping.");
        return values[0];
    }

    private string Color(string value)
    {
        if (!OdfLexical.TryRgbColor(value, out var rgb)) { context.Invalid("An RGB style color is invalid."); }
        return "FF" + rgb;
    }

    private DrawingLineSpacing? ShapeLineSpacing(string value)
    {
        const int maxPercent = 13_200;
        // Calc stores fixed spacing in signed hundredths of a millimeter.
        // Its smallest and largest positive values round to these DrawingML values.
        const int minFixed = 3;
        const int maxFixed = 92_883;
        var text = value.AsSpan().Trim(" \t\r\n");
        if (text is "normal") { return new(100_000, IsProportional: true); }
        if (text.EndsWith("%", StringComparison.Ordinal))
        {
            if (OdfLexical.SignedDecimal(text[..^1], context.CancellationToken) != DecimalSyntax.Valid
                || !decimal.TryParse(text[..^1], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var percent)
                || percent is < 1 or > maxPercent || percent != decimal.Truncate(percent)) { return null; }
            return new((int)percent * 1000, IsProportional: true);
        }
        var fixedSpacing = ShapeSpacingPoints(text, "A shape label line height");
        return fixedSpacing is >= minFixed and <= maxFixed ? new((int)fixedSpacing, IsProportional: false) : null;
    }

    private int? ShapeParagraphGap(string value)
    {
        const int minPositive = 3; // Calc's smallest positive paragraph margin rounds to 0.03 points.
        const int max = 158_400; // DrawingML ST_TextSpacingPoint.
        var spacing = ShapeSpacingPoints(value.AsSpan(), "A shape label paragraph gap");
        return spacing is 0 or >= minPositive and <= max ? (int)spacing : null;
    }

    private decimal? ShapeSpacingPoints(ReadOnlySpan<char> value, string subject)
    {
        const int emusPerHundredthPoint = 127;
        return OdfDrawingLength.TryReadValue(value, context, out var length, subject) && length >= 0
            ? decimal.Round(length / emusPerHundredthPoint, 0, MidpointRounding.AwayFromZero) : null;
    }

    private int? ShapeParagraphLength(string value, bool signed)
    {
        const int max = 51_206_400; // DrawingML ST_TextMargin and ST_TextIndent.
        if (!OdfDrawingLength.TryReadValue(value, context, out var length, "A shape label paragraph length")
            || length < (signed ? -max : 0) || length > max) { return null; }
        return (int)decimal.Round(length, 0, MidpointRounding.AwayFromZero);
    }

    private int? ShapeLetterSpacing(string value)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        if (text is "normal") { return 0; }
        var (numerator, denominator) = OdfLexical.LengthUnit(text) switch
        {
            OdfLengthUnit.Inch => (7200m, 1m), OdfLengthUnit.Centimeter => (360000m, 127m),
            OdfLengthUnit.Millimeter => (36000m, 127m), OdfLengthUnit.Point => (100m, 1m),
            OdfLengthUnit.Pica => (1200m, 1m), _ => (0m, 1m)
        };
        if (numerator == 0 || OdfLexical.SignedDecimal(text[..^2], context.CancellationToken) != DecimalSyntax.Valid
            || !decimal.TryParse(text[..^2], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number)
            || Math.Abs(number) > 400000m * denominator / numerator) { return null; }
        return (int)decimal.Round(number * numerator / denominator, 0, MidpointRounding.AwayFromZero);
    }

    // ODF absolute lengths are converted to points without ambient DPI or culture.
    private double Length(string value, double minimum, double maximum)
    {
        var text = value.AsSpan().Trim();
        var factor = OdfLexical.LengthUnit(text) switch
        {
            OdfLengthUnit.Point => 1, OdfLengthUnit.Pica => 12, OdfLengthUnit.Inch => 72,
            OdfLengthUnit.Centimeter => 72 / 2.54, OdfLengthUnit.Millimeter => 72 / 25.4, _ => 0
        };
        if (factor == 0)
        {
            context.Unsupported("This relative or unknown style length has no preservation mapping.");
            return minimum;
        }
        if (!double.TryParse(text[..^2], NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) || number < 0)
        {
            context.Invalid("An absolute style length is invalid.");
        }
        var result = number * factor;
        if (result < minimum || result > maximum)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A style length exceeds the supported XLSX bound.");
        }
        return result;
    }

    public static OdfWritingMode? WritingMode(XmlPart xml, ConversionContext context)
    {
        if (!OdfLexical.TryWritingMode(xml.Reader.Value.AsSpan().Trim(" \t\r\n"), out var mode))
        { context.Invalid("The spreadsheet writing mode is invalid."); }
        if (!OdfLexical.IsVertical(mode)) { return mode; }
        xml.Unsupported("Vertical or sideways spreadsheet writing modes have no preservation mapping; this direction declaration is omitted.");
        return null;
    }

    private static OdfWritingMode ShapeWritingMode(string value, ConversionContext context)
    {
        if (!OdfLexical.TryWritingMode(value.AsSpan().Trim(" \t\r\n"), out var mode)) { context.Invalid("The shape writing mode is invalid."); }
        return mode;
    }

    private BorderSide Border(string value, bool diagonal)
    {
        var text = value.AsSpan().Trim(" \t\r\n");
        if (text is "none" or "hidden") { return new("none", null); }
        Span<Range> ranges = stackalloc Range[4];
        var count = text.SplitAny(ranges, " \t\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (count != 3)
        {
            context.Unsupported("Only explicit border width, line style and RGB color are supported.");
            return new("none", null);
        }
        double? parsedWidth = null;
        ReadOnlySpan<char> widthToken = default;
        string? line = null;
        string? color = null;
        foreach (var range in ranges[..count])
        {
            var token = text[range];
            if (token.StartsWith("#"))
            {
                if (color is not null) { context.Invalid("A cell border has duplicate colors."); }
                color = Color(token.ToString());
            }
            else if (OdfLexical.LengthUnit(token) != OdfLengthUnit.Unknown)
            {
                if (parsedWidth is not null) { context.Invalid("A cell border has duplicate widths."); }
                parsedWidth = Length(token.ToString(), 0, 409);
                widthToken = token;
            }
            else if (line is null)
            {
                line = token switch { "solid" => "solid", "double" => "double", "dotted" => "dotted", "dashed" => "dashed", _ => "none" };
                if (line == "none") { context.Unsupported("This border line style or shorthand has no preservation mapping."); }
            }
            else { context.Unsupported("This border shorthand has no preservation mapping."); }
        }
        if (parsedWidth is not { } width || color is null || line is null)
        {
            context.Unsupported("Only explicit absolute border widths, line styles and RGB colors are supported.");
            return new("none", null);
        }
        if (width == 0) { return new("none", null); }
        // Calc rounds ODF widths to 0.01 mm and then to twips. The 15-twip solid cell
        // edge spans 0.255 mm inclusive through 0.275 mm exclusive (9180 to 9900 EMUs).
        if (!diagonal && line == "solid" && width is >= 0.72 and <= 0.78
            && OdfDrawingLength.TryReadValue(widthToken, context, out var preciseWidth, "A cell border width")
            && preciseWidth is >= 9180m and < 9900m)
        { return new("thin", color); }
        var size = width <= 0.75 ? "thin" : width <= 1.5 ? "medium" : "thick";
        if (Math.Abs(width - 0.75) > 0.01 && Math.Abs(width - 1.5) > 0.01 && Math.Abs(width - 2.25) > 0.01)
        {
            context.Unsupported("The border width is quantized to an XLSX thin, medium or thick line.");
        }
        var style = line switch
        {
            "solid" => size, "double" => "double", "dotted" => "dotted",
            "dashed" => size == "thin" ? "dashed" : "mediumDashed", _ => "none"
        };
        return new(style, color);
    }
}
