using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtStyleReader(TextStyles styles, TextNumbering numbering, DocumentTableStyles tables, DocumentGraphicStyles graphics, DocumentPageStyles pages, ConversionContext context)
{
    public const string Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    public const string Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private const string Loext = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private static readonly (string Namespace, string Name)[] NamedAttributes =
    [
        (Style, "name"), (Style, "family"), (Style, "parent-style-name"), (Style, "next-style-name"), (Style, "display-name"),
        (Style, "list-style-name"), (Style, "default-outline-level"), (Style, "master-page-name"), (Style, "class")
    ];
    private readonly OdtParagraphTabsReader tabs = new(styles, context);
    private List<string>? defaultHyphenationLimits;
    private bool? writerBodyTextAvailable;
    private bool writerStandardAvailable;
    private bool writerStandardSingleSpacing;
    private bool? writerContentFontAliasesAbsent;
    private bool hasAutomaticHyphenation;
    public bool HasParagraphBorderSpacing { get; private set; }
    public bool HasHiddenText { get; private set; }
    public bool HasWriterHeadingTenStyle { get; private set; }
    public OdtPageStyleReader Pages() => new(pages, this, new(this, numbering, context), context);
    public void UseTextOpacity() => styles.UseTextOpacity();
    public WordRunFormat ResolveFonts(WordRunFormat run, TextFontAliases aliases, bool document) => styles.ResolveFonts(run, aliases, document);

    internal static bool TryContextualSpacing(string value, out bool enabled)
    {
        var token = value.AsSpan().Trim(" \t\r\n");
        enabled = token is "true";
        return enabled || token is "false";
    }

    public void CheckDefaultHyphenationLimits()
    {
        if (!hasAutomaticHyphenation || defaultHyphenationLimits is null) { return; }
        var part = context.Part;
        context.Part = styles.DefaultSourcePart;
        try
        {
            foreach (var diagnostic in defaultHyphenationLimits) { context.Unsupported(diagnostic); }
        }
        finally { context.Part = part; }
    }

    public async Task ReadContainerAsync(XmlPart xml, OdfPackage package, bool document, bool writer, bool writerBuiltInProfile,
        DocumentFonts fonts, PackageImages images,
        Func<XmlPart, Task> readNotes, Func<XmlPart, TextStyleScope, Task> readTemporal)
    {
        var container = xml.Reader.LocalName;
        var scope = container == "automatic-styles"
            ? document ? TextStyleScope.StylesAutomatic : TextStyleScope.ContentAutomatic : TextStyleScope.Named;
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
                var family = declared is not null && !declared.AsSpan().Trim(" \t\r\n").IsEmpty ? FontName(declared) : null;
                var pitch = xml.Reader.GetAttribute("font-pitch", Style);
                var plainWriterFace = writer && family is not null && declared is not null && pitch is ("fixed" or "variable")
                    && xml.Reader.IsEmptyElement && xml.Reader.GetAttribute("font-family-generic", Style) == "system"
                    && xml.FirstUnsupportedAttribute((Style, "name"), (Svg, "font-family"), (Style, "font-family-generic"), (Style, "font-pitch")) is null;
                var reportUnmapped = true;
                if (!document && plainWriterFace && declared is not null && pitch is not null
                    && styles.MatchesPlainSystemFontFace(name, declared, pitch))
                {
                    var absent = writerContentFontAliasesAbsent ??= await WriterBodyTextStyle.ContentFontAliasesAbsentAsync(package, context).ConfigureAwait(false);
                    reportUnmapped = !absent;
                }
                var hints = FontHints.Read(xml, document: true, namedFamily: family is not null, reportUnmapped, context);
                styles.AddFont(document, name, family, hints);
                if (document && plainWriterFace && declared is not null && pitch is not null)
                { styles.RememberPlainSystemFontFace(name, declared, pitch); }
                await fonts.ReadSourcesAsync(xml, new(document, name, family, hints)).ConfigureAwait(false);
            }
            else if (container is "styles" or "automatic-styles" && (xml.Is(Style, "style") || xml.Is(Style, "default-style")))
            {
                await ReadStyleAsync(xml, package, scope, document, writer, writerBuiltInProfile).ConfigureAwait(false);
            }
            else if (container is "styles" or "automatic-styles" && (xml.Is(OdfPackage.Text, "list-style") || xml.Is(OdfPackage.Text, "outline-style")))
            {
                await new OdtListStyleReader(this, numbering, context).ReadAsync(xml, scope, document, images).ConfigureAwait(false);
            }
            else if (xml.Reader.NamespaceURI == DocumentTemporalStyles.Number && xml.Reader.LocalName is "date-style" or "time-style")
            {
                if (container is not ("styles" or "automatic-styles")) { context.Invalid("Temporal data styles belong in a style container."); }
                await readTemporal(xml, scope).ConfigureAwait(false);
            }
            else if (container is "styles" or "automatic-styles" && xml.Is(DocumentTemporalStyles.Number, "num-list-format"))
            {
                await new OdtListStyleReader(this, numbering, context).ReadLabelFormatAsync(xml, scope).ConfigureAwait(false);
            }
            else if (xml.Is(OdfPackage.Text, "notes-configuration"))
            {
                if (!document || container != "styles") { context.Invalid("Document note configuration belongs in styles.xml named styles."); }
                await readNotes(xml).ConfigureAwait(false);
            }
            else if (xml.Is(OdfPackage.Text, "linenumbering-configuration"))
            {
                if (!document || container != "styles") { context.Invalid("Document line numbering belongs in styles.xml named styles."); }
                pages.SetLineNumbering(await DocumentLineNumbering.ReadAsync(xml, this, styles, writer, context).ConfigureAwait(false));
            }
            else if (xml.Is(Style, "page-layout") || xml.Is(Style, "default-page-layout"))
            {
                if (xml.Is(Style, "page-layout") ? container != "automatic-styles" : container != "styles" || !document) { context.Invalid("A page layout is outside its declared style scope."); }
                await Pages().ReadLayoutAsync(xml, scope).ConfigureAwait(false);
            }
            else if (document && container == "styles" && xml.Is(DocumentTheme.SourceNamespace, "theme")) { await styles.ReadThemeAsync(xml).ConfigureAwait(false); }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                xml.Unsupported("This document style family or layout has no preservation mapping.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a document style container."); }
        }
    }

    private async Task ReadStyleAsync(XmlPart xml, OdfPackage package, TextStyleScope scope, bool document, bool writer, bool writerBuiltInProfile)
    {
        var family = xml.Reader.GetAttribute("family", Style);
        if (family == "ruby") { await ReadRubyStyleAsync(xml, scope, document).ConfigureAwait(false); return; }
        if (family == "section") { await Pages().ReadSectionAsync(xml, scope).ConfigureAwait(false); return; }
        if (family == "drawing-page" && xml.Is(Style, "style")) { await Pages().ReadDrawingPageAsync(xml, scope).ConfigureAwait(false); return; }
        if (family == "graphic")
        {
            await new OdtGraphicStyleReader(graphics, this, context).ReadAsync(xml, scope, document).ConfigureAwait(false);
            return;
        }
        if (OdtTableStyleReader.Family(family) is { } tableFamily)
        {
            await new OdtTableStyleReader(tables, this, context).ReadAsync(xml, tableFamily, scope, document).ConfigureAwait(false);
            return;
        }
        if (family is not ("text" or "paragraph"))
        {
            xml.Unsupported("This document style family has no preservation mapping.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }
        var isDefault = xml.Is(Style, "default-style");
        var name = isDefault ? "" : Required(xml.Reader.GetAttribute("name", Style));
        var parent = xml.Reader.GetAttribute("parent-style-name", Style);
        var next = isDefault ? null : xml.Reader.GetAttribute("next-style-name", Style);
        var simpleParagraphStyle = !isDefault && family == "paragraph" && next is null;
        if (next is not null && (family != "paragraph" || scope != TextStyleScope.Named))
        { context.Unsupported("Next paragraph styles on this style family or automatic style require loss permission."); next = null; }
        var display = xml.Reader.GetAttribute("display-name", Style);
        var list = xml.Reader.GetAttribute("list-style-name", Style);
        var outline = xml.Reader.GetAttribute("default-outline-level", Style);
        var master = xml.Reader.GetAttribute("master-page-name", Style);
        if (master is not null && family != "paragraph") { context.Unsupported("Master pages on this style family have no mapping."); master = null; }
        int? defaultOutline = null;
        if (outline is not null)
        {
            if (family != "paragraph") { context.Unsupported("Default outline assignment on non-paragraph styles has no mapping."); }
            else if (outline == "10" && writerBuiltInProfile && document && !isDefault && scope == TextStyleScope.Named
                && name == "Heading_20_10" && display == "Heading 10" && parent == "Heading" && next == "Text_20_body"
                && list is null && master is null && xml.Reader.GetAttribute("class", Style) == "chapter"
                && xml.FirstUnsupportedAttribute(NamedAttributes) is null)
            {
                context.Unsupported("Writer's named Heading 10 has no native DOCX outline level. The named style uses body-text outline level.");
                // Keep the source level for the active-use check. Native level 9 denotes body text.
                defaultOutline = 10;
                HasWriterHeadingTenStyle = true;
            }
            else { defaultOutline = outline.Length == 0 ? 0 : new OdtListStyleReader(this, numbering, context).Integer(outline, 1, 9); }
        }
        if (list is not null && family != "paragraph") { context.Unsupported("List styles on non-paragraph styles have no preservation mapping."); }
        // Writer derives these classes from its built-in identities. The displayed
        // name must also survive the existing native style-name mapping.
        var writerParagraph = writer && document && !isDefault && scope == TextStyleScope.Named && family == "paragraph";
        var classification = (name, display ?? name, writerParagraph ? xml.Reader.GetAttribute("class", Style) : null);
        var builtInClass = classification is
                ("Heading", "Heading", "chapter") or ("List", "List", "list")
                or ("Caption", "Caption", "extra") or ("Index", "Index", "index");
        var writerBodyClass = classification is (WriterBodyTextStyle.SourceKey, WriterBodyTextStyle.SourceName, "text")
            && parent == "Standard" && next is null && list is null && outline is null && master is null
            && !styles.HasContextualSpacing && xml.FirstUnsupportedAttribute(NamedAttributes) is null;
        var writerPreformattedClass = classification is ("Preformatted_20_Text", "Preformatted Text", "html")
            && parent == "Standard" && next is null && list is null && outline is null && master is null
            && xml.FirstUnsupportedAttribute(NamedAttributes) is null;
        var plainWriterStandard = writerParagraph && WriterBodyTextStyle.IsPlainStandard(xml);
        var writerStandard = plainWriterStandard && !styles.HasContextualSpacing;
        if ((writerBodyClass || writerStandard) && !writerBodyTextAvailable.HasValue)
        {
            var result = await WriterBodyTextStyle.InspectAsync(package, context).ConfigureAwait(false);
            writerBodyTextAvailable = result.BodyText;
            writerStandardAvailable = result.Standard;
            writerStandardSingleSpacing = result.StandardSingleSpacing;
            writerContentFontAliasesAbsent = result.ContentFontAliasesAbsent;
        }
        writerBodyClass &= writerBodyTextAvailable == true;
        writerStandard &= writerStandardAvailable;
        ReadOnlySpan<(string Namespace, string Name)> namedAttributes = NamedAttributes;
        var mappedAttributes = isDefault ? xml.CheckAttributes((Style, "family"))
            : xml.CheckAttributes(builtInClass || writerBodyClass || writerStandard ? namedAttributes : namedAttributes[..^1]);
        simpleParagraphStyle &= mappedAttributes && list is null && outline is null && master is null;
        var run = new WordRunFormat();
        var paragraph = new WordParagraphFormat();
        var textHyphenation = new WordHyphenation();
        TextFontAliases aliases = default;
        var depth = xml.Reader.Depth;
        var seenText = false;
        var seenParagraph = false;
        var onlyTopMargin = false;
        var halfToSingleLineHeight = false;
        var indentDeclaration = ParagraphIndentDeclaration.Empty;
        var boldOnly = false;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "text-properties"))
                {
                    if (seenText) { context.Invalid("Text properties are duplicated."); }
                    seenText = true;
                    boldOnly = simpleParagraphStyle && scope == TextStyleScope.Named && parent is not null
                        && xml.Reader.GetAttribute("font-weight", Fo) == "bold"
                        && xml.FirstUnsupportedAttribute((Fo, "font-weight")) is null;
                    (run, aliases, textHyphenation) = ReadText(xml, document, scope == TextStyleScope.Named && !isDefault,
                        family == "paragraph", defaultGraphic: false, defaultParagraph: isDefault && family == "paragraph");
                    await ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (family == "paragraph" && xml.Is(Style, "paragraph-properties"))
                {
                    if (seenParagraph) { context.Invalid("Paragraph properties are duplicated."); }
                    seenParagraph = true;
                    var paragraphScope = isDefault ? ParagraphPropertyScope.DefaultParagraph
                        : writerParagraph ? ParagraphPropertyScope.WriterNamedParagraphStyle : ParagraphPropertyScope.ParagraphStyle;
                    (paragraph, onlyTopMargin, halfToSingleLineHeight, indentDeclaration) = await ReadParagraphAsync(xml,
                        paragraphScope).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    simpleParagraphStyle = false;
                    xml.Unsupported("This document style property group has no preservation mapping.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a document style."); }
            }
        }
        paragraph = paragraph with { Hyphenation = paragraph.Hyphenation.Overlay(textHyphenation) };
        var automaticChild = scope == TextStyleScope.ContentAutomatic && parent is not null;
        var indentOwnership = StyleIndentOwnership.Materialized;
        if (simpleParagraphStyle)
        {
            if (scope == TextStyleScope.Named && parent is null && !seenText && indentDeclaration == ParagraphIndentDeclaration.Root)
            { indentOwnership = StyleIndentOwnership.NamedRoot; }
            else if (automaticChild && !seenText && indentDeclaration is ParagraphIndentDeclaration.Local or ParagraphIndentDeclaration.EndAligned)
            { indentOwnership = StyleIndentOwnership.Automatic; }
            else if (automaticChild && !seenText && indentDeclaration == ParagraphIndentDeclaration.MarginPair)
            { indentOwnership = StyleIndentOwnership.AutomaticMarginPair; }
            else if (scope == TextStyleScope.Named && parent is not null
                && (!seenText || boldOnly && indentDeclaration == ParagraphIndentDeclaration.Empty)
                && indentDeclaration is ParagraphIndentDeclaration.Empty or ParagraphIndentDeclaration.Root
                    or ParagraphIndentDeclaration.Local or ParagraphIndentDeclaration.PositiveFirstLine)
            { indentOwnership = StyleIndentOwnership.NamedChild; }
        }
        var plainAutomaticChild = simpleParagraphStyle && !seenText && automaticChild;
        var plainNamedLineChild = simpleParagraphStyle && !seenText && !isDefault && scope == TextStyleScope.Named && parent is not null
            && indentDeclaration is ParagraphIndentDeclaration.Empty or ParagraphIndentDeclaration.MarginPairWithContextualReset;
        var definition = styles.Add(new(family == "paragraph" ? TextStyleFamily.Paragraph : TextStyleFamily.Character, scope, name), parent, next, display,
            new WordStyleFormat(run, paragraph) { ListStyle = list is null || family != "paragraph" ? null : new(document, list), DefaultOutline = defaultOutline, MasterPage = master },
            aliases, document, isDefault, plainAutomaticChild && onlyTopMargin, halfToSingleLineHeight, indentOwnership,
            plainAutomaticChild && indentDeclaration == ParagraphIndentDeclaration.MarginPairWithContextualReset,
            plainAutomaticChild && indentDeclaration == ParagraphIndentDeclaration.MarginPairWithContextualResetAndDirection, plainNamedLineChild);
        if (writerBodyClass) { styles.UseWriterBodyTextName(definition); }
        if (writerPreformattedClass) { styles.UseWriterPreformattedFace(definition); }
        if (writerStandard) { styles.UseWriterStandardName(definition, writerStandardSingleSpacing); }
        else if (plainWriterStandard) { styles.RecordWriterContextualStandard(definition); }
    }

    private async Task ReadRubyStyleAsync(XmlPart xml, TextStyleScope scope, bool document)
    {
        var isDefault = xml.Is(Style, "default-style");
        var name = isDefault ? "" : Required(xml.Reader.GetAttribute("name", Style));
        var parent = xml.Reader.GetAttribute("parent-style-name", Style);
        var display = xml.Reader.GetAttribute("display-name", Style);
        if (isDefault) { xml.CheckAttributes((Style, "family")); }
        else { xml.CheckAttributes((Style, "family"), (Style, "name"), (Style, "parent-style-name"), (Style, "display-name")); }
        var depth = xml.Reader.Depth;
        var patch = WordStyleFormat.Empty;
        var seen = false;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "ruby-properties"))
                {
                    if (seen) { context.Invalid("Ruby properties are duplicated."); }
                    seen = true;
                    var alignment = xml.Reader.GetAttribute("ruby-align", Style) switch
                    {
                        null => null, "left" => "left", "center" => "center", "right" => "right",
                        "distribute-letter" => "distributeLetter", "distribute-space" => "distributeSpace", _ => "invalid"
                    };
                    var position = xml.Reader.GetAttribute("ruby-position", Style);
                    if (alignment == "invalid" || position is not (null or "above" or "below"))
                    { context.Invalid("A ruby position or alignment is invalid."); }
                    var interCharacter = position == "below" && xml.Reader.GetAttribute("ruby-position", Loext) == "inter-character";
                    var placement = position switch
                    {
                        "below" => interCharacter ? RubyPlacement.InterCharacter : RubyPlacement.Below,
                        "above" => RubyPlacement.Above,
                        _ => (RubyPlacement?)null
                    };
                    patch = patch with { RubyAlignment = alignment, RubyPosition = placement };
                    if (interCharacter)
                    {
                        xml.CheckAttributes((Style, "ruby-align"), (Style, "ruby-position"), (Loext, "ruby-position"));
                        context.Unsupported("Word uses different spacing for inter-character ruby guides, including the tone mark. Lossy conversion uses native right-side layout for a single Han base with a Bopomofo guide.");
                    }
                    else { xml.CheckAttributes((Style, "ruby-align"), (Style, "ruby-position")); }
                    await ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    xml.Unsupported("This ruby style property group has no preservation mapping.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a ruby style."); }
            }
        }
        styles.Add(new(TextStyleFamily.Ruby, scope, name), parent, null, display, patch, default, document, isDefault, false, false,
            StyleIndentOwnership.Materialized, false, false, false);
    }

    public (WordRunFormat Format, TextFontAliases Aliases, WordHyphenation Hyphenation) ReadText(
        XmlPart xml, bool document, bool namedStyle, bool paragraph, bool defaultGraphic, bool defaultParagraph)
    {
        var hyphenation = new WordHyphenation();
        if (xml.Reader.GetAttribute("hyphenate", Fo) is { } automaticHyphenation)
        {
            if (!OdfLexical.TryBoolean(automaticHyphenation.AsSpan().Trim(" \t\r\n"), out var enabled)) { context.Invalid("The automatic hyphenation policy is not an ODF boolean."); }
            if (paragraph)
            {
                hyphenation = hyphenation with { Enabled = enabled };
                hasAutomaticHyphenation |= enabled;
            }
            else { context.Unsupported("Hyphenation in character, table or label styles has no paragraph-wide native mapping and is omitted."); }
        }
        if (xml.Reader.GetAttribute("hyphenation-no-caps", Loext) is { } caps)
        {
            var token = caps.AsSpan().Trim(" \t\r\n");
            if (token is not ("true" or "false")) { context.Invalid("The capital-word hyphenation policy is not an ODF boolean."); }
            if (paragraph) { hyphenation = hyphenation with { DoNotCaps = token is "true" }; }
            else { context.Unsupported("Capital-word hyphenation in character, table or label styles has no paragraph-wide native mapping and is omitted."); }
        }
        if (xml.Reader.GetAttribute("hyphenation-zone", Loext) is { } zone)
        {
            var distance = ReadHyphenationInteger(zone, "zone", 31680);
            if (paragraph) { hyphenation = hyphenation with { Zone = distance }; }
            else { context.Unsupported("Hyphenation zones in character, table or label styles have no paragraph-wide native mapping and are omitted."); }
        }
        var nonePair = defaultGraphic ? TextLanguage.NonePair.Inherit : TextLanguage.NonePair.Invalid;
        var format = new WordRunFormat
        {
            Hidden = ReadHidden(xml.Reader),
            Size = FontSize(xml.Reader, "", namedStyle), AsianSize = FontSize(xml.Reader, "-asian", namedStyle),
            ComplexSize = FontSize(xml.Reader, "-complex", namedStyle),
            LatinLanguage = TextLanguage.Read(xml.Reader, "", nonePair, context),
            AsianLanguage = TextLanguage.Read(xml.Reader, "-asian", nonePair, context),
            ComplexLanguage = TextLanguage.Read(xml.Reader, "-complex", nonePair, context)
        };
        var opacity = xml.Reader.GetAttribute("opacity", Loext);
        var legacyOpacity = xml.Reader.GetAttribute("opacity", Draw);
        if (opacity is not null || legacyOpacity is not null)
        {
            var legacy = legacyOpacity is null ? (int?)null : OdfOpacity.Read(legacyOpacity, context);
            format = format with { Opacity = opacity is null ? legacy : OdfOpacity.Read(opacity, context) };
            UseTextOpacity();
        }
        TextFontAliases aliases = default;
        if (!xml.Reader.MoveToFirstAttribute()) { return (format, aliases, hyphenation); }
        do
        {
            var reader = xml.Reader;
            var ns = reader.NamespaceURI;
            var name = reader.LocalName;
            var value = reader.Value;
            if (ns == "http://www.w3.org/2000/xmlns/") { continue; }
            if (ns == Fo && name == "hyphenate") { continue; }
            if (ns == OdfPackage.Text && name is "display" or "condition") { continue; }
            if (ns == Loext && name is "hyphenation-no-caps" or "hyphenation-zone") { continue; }
            if (defaultParagraph && hyphenation.Enabled != true && IsProducerHyphenationDefault(ns, name, value))
            {
                // A later paragraph style can enable hyphenation and use the default limits.
                (defaultHyphenationLimits ??= []).Add(xml.DescribeUnsupported("This text property has no preservation mapping."));
                continue;
            }
            if (name == "opacity" && ns is Loext or Draw) { continue; }
            if (ns == Fo && name == "font-family") { format = format with { Font = FontName(value) }; }
            else if (ns == Style && name == "font-name") { aliases = aliases with { Latin = Required(value) }; }
            else if (ns == Style && name == "font-name-asian") { aliases = aliases with { Asian = Required(value) }; }
            else if (ns == Style && name == "font-name-complex") { aliases = aliases with { Complex = Required(value) }; }
            else if (ns == Style && name == "font-family-asian") { format = format with { AsianFont = FontName(value) }; }
            else if (ns == Style && name == "font-family-complex") { format = format with { ComplexFont = FontName(value) }; }
            // Sizes are read together above so attribute order cannot choose precedence.
            else if (ns == Fo && name == "font-size" || ns == Style && name is "font-size-asian" or "font-size-complex"
                or "font-size-rel" or "font-size-rel-asian" or "font-size-rel-complex") { }
            else if (ns == Fo && name == "font-weight") { format = format with { Bold = FontWeight(value) }; }
            else if (ns == Fo && name == "font-style") { format = format with { Italic = FontStyle(value) }; }
            else if (ns == Fo && name == "font-variant")
            {
                var token = value.AsSpan().Trim(" \t\r\n");
                if (token is not ("normal" or "small-caps")) { context.Invalid("The font variant is not normal or small-caps."); }
                format = format with { SmallCaps = token is "small-caps" };
            }
            else if (ns == Fo && name == "text-transform")
            {
                OdtTextTransform? transform = value.AsSpan().Trim(" \t\r\n") switch
                {
                    "none" => OdtTextTransform.None, "uppercase" => OdtTextTransform.Uppercase,
                    "lowercase" => OdtTextTransform.Lowercase, "capitalize" => OdtTextTransform.Capitalize, _ => null
                };
                if (transform is null) { context.Invalid("The text transformation is invalid."); }
                format = format with { TextTransform = transform };
            }
            else if (ns == Style && name == "font-weight-complex") { format = format with { ComplexBold = FontWeight(value) }; }
            else if (ns == Style && name == "font-style-complex") { format = format with { ComplexItalic = FontStyle(value) }; }
            else if (ns == Style && name == "font-weight-asian") { format = format with { AsianBold = FontWeight(value) }; }
            else if (ns == Style && name == "font-style-asian") { format = format with { AsianItalic = FontStyle(value) }; }
            else if (ns == Style && name == "letter-kerning")
            {
                var token = value.AsSpan().Trim(" \t\r\n");
                if (token is not ("true" or "false")) { context.Invalid("The character pair-kerning policy is not an ODF boolean."); }
                format = format with { Kerning = token is "true" };
            }
            else if (ns == Fo && name == "letter-spacing") { format = format with { CharacterSpacing = ReadCharacterSpacing(value) }; }
            else if (ns == Style && name == "text-position")
            { format = format with { Position = OdtTextPosition.Parse(value, context) }; styles.UseTextPosition(); }
            else if (ns == Style && name == "text-combine")
            { format = format with { Combination = format.Combination with { Mode = OdtTextCombination.ReadMode(value, context) } }; }
            else if (ns == Style && name is "text-combine-start-char" or "text-combine-end-char")
            {
                var bracket = OdtTextCombination.ReadBracket(value, context);
                var combination = format.Combination;
                format = format with { Combination = name == "text-combine-start-char" ? combination with { Left = bracket } : combination with { Right = bracket } };
            }
            else if (ns == Style && name == "text-emphasize") { format = format with { AsianEmphasis = OdtTextEmphasis.Parse(value, context) }; }
            else if (ns == Style && name == "font-relief")
            {
                var relief = value.AsSpan().Trim(" \t\r\n") switch
                {
                    "none" => WordFontRelief.None,
                    "embossed" => WordFontRelief.Embossed,
                    "engraved" => WordFontRelief.Engraved,
                    _ => (WordFontRelief?)null
                };
                if (relief is null) { context.Invalid("The font relief mode is invalid."); }
                format = format with { Relief = relief };
            }
            else if (ns == Style && name == "text-outline")
            {
                if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var outline))
                { context.Invalid("The text outline flag is not an ODF boolean."); }
                format = format with { Outline = outline };
            }
            else if (ns == Fo && name == "text-shadow") { format = format with { Shadow = OdtTextShadow.Read(value, context) }; }
            else if (ns == Fo && name == "color")
            {
                if (!OdfLexical.TryRgbColor(value, out var rgb)) { context.Invalid("The text color is invalid."); }
                format = format with { Color = rgb };
            }
            else if (ns == Style && name == "use-window-font-color")
            {
                if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var automatic)) { context.Invalid("The automatic text color flag is not an ODF boolean."); }
                format = format with { AutomaticColor = automatic };
            }
            else if (ns == Fo && name == "background-color") { format = format with { Background = BackgroundColor(value) }; }
            else if (ns == Style && name is "text-underline-style" or "text-underline-type" or "text-underline-mode" or "text-underline-width" or "text-underline-color")
            { format = format with { Underline = ReadUnderline(format.Underline, name, value, xml) }; }
            else if (ns == Style && name is "text-line-through-style" or "text-line-through-type" or "text-line-through-width"
                or "text-line-through-mode" or "text-line-through-color" or "text-line-through-text" or "text-line-through-text-style")
            { format = format with { Strike = ReadStrikethrough(format.Strike, name, value) }; }
            else if (!TextLanguage.IsAttribute(ns, name) && !FontHints.IsTextAttribute(ns, name)) { xml.Unsupported("This text property has no preservation mapping."); }
        } while (xml.Reader.MoveToNextAttribute());
        xml.Reader.MoveToElement();
        ReadHints(format.Font, aliases.Latin, ""); ReadHints(format.AsianFont, aliases.Asian, "-asian"); ReadHints(format.ComplexFont, aliases.Complex, "-complex");
        if (format.HasAsianFormatting) { styles.UseAsianFormatting(); }
        if (format.HasComplexFormatting || aliases.Complex is not null) { styles.UseComplexFormatting(); }
        return (format, aliases, hyphenation);

        static bool IsProducerHyphenationDefault(string ns, string name, string value)
        {
            var span = value.AsSpan().Trim(" \t\r\n");
            if (ns == Loext && name == "hyphenation-no-last-word") { return OdfLexical.TryBoolean(span, out var skip) && !skip; }
            var expected = (ns, name) switch
            {
                (Fo, "hyphenation-remain-char-count" or "hyphenation-push-char-count") => 2,
                (Loext, "hyphenation-compound-remain-char-count" or "hyphenation-compound-push-char-count") => 2,
                (Loext, "hyphenation-word-char-count") => 5,
                _ => 0
            };
            return expected != 0 && int.TryParse(span, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var count) && count == expected;
        }

        void ReadHints(string? family, string? alias, string suffix)
        {
            // The referenced Writer face already reports an identical system selector.
            var repeatedSystemHint = document && namedStyle && paragraph && suffix.Length != 0 && alias is not null
                && xml.Reader.GetAttribute("font-family-generic" + suffix, Style) == "system"
                && xml.Reader.GetAttribute("font-family" + suffix, Style) is { } declared
                && xml.Reader.GetAttribute("font-pitch" + suffix, Style) is { } pitch
                && styles.MatchesPlainSystemFontFace(alias, declared, pitch);
            var hints = FontHints.ReadText(xml, suffix, document: true, reportUnmapped: !repeatedSystemHint, context);
            if (family is null || hints is null) { return; }
            if (alias is not null && styles.FontName(document, alias) is { } named && !FontHints.MatchNames(family, named, context)) { return; }
            styles.AddFontHints(family, hints.Value);
        }
    }

    private WordUnderline ReadUnderline(WordUnderline underline, string name, string value, XmlPart xml)
    {
        var token = value.AsSpan().Trim(" \t\r\n");
        switch (name)
        {
            case "text-underline-style":
                return underline with { Pattern = OdfTextDecoration.ReadPattern(token, "underline", context) };
            case "text-underline-type":
                return underline with { Type = OdfTextDecoration.ReadType(token, "underline", context) };
            case "text-underline-mode":
                return underline with { WordsOnly = OdfTextDecoration.ReadWordsOnly(token, "underline", context) };
            case "text-underline-width":
                var width = OdfTextDecoration.ReadWidth(token, "underline", context);
                if (width == OdfLineWidth.Other)
                { xml.Unsupported("This underline thickness has no preservation mapping. The native line keeps automatic sizing."); }
                return underline with { Bold = width == OdfLineWidth.Bold };
            default:
                return underline with { Color = OdfTextDecoration.ReadColor(token, "underline", context) };
        }
    }

    private WordStrikethrough ReadStrikethrough(WordStrikethrough strike, string name, string value)
    {
        const string decoration = "strikethrough";
        var token = value.AsSpan().Trim(" \t\r\n");
        switch (name)
        {
            case "text-line-through-style":
                return strike with { Pattern = OdfTextDecoration.ReadPattern(token, decoration, context) };
            case "text-line-through-type":
                var type = OdfTextDecoration.ReadType(token, decoration, context);
                if (type == OdfLineType.Double) { styles.UseDoubleStrikethrough(); }
                return strike with { Type = type };
            case "text-line-through-mode":
                return strike with { WordsOnly = OdfTextDecoration.ReadWordsOnly(token, decoration, context) };
            case "text-line-through-width":
                return strike with { Width = OdfTextDecoration.ReadWidth(token, decoration, context) };
            case "text-line-through-color":
                return strike with { FixedColor = OdfTextDecoration.ReadColor(token, decoration, context) != "auto" };
            case "text-line-through-text":
                return strike with { TextSubstitution = value.Length != 0 };
            default:
                // This reference has no effect on native lines. Active substitution is diagnosed at use.
                _ = Required(value);
                return strike;
        }
    }

    private bool? ReadHidden(XmlReader reader)
    {
        var display = reader.GetAttribute("display", OdfPackage.Text);
        var condition = reader.GetAttribute("condition", OdfPackage.Text);
        var token = display.AsSpan().Trim(" \t\r\n");
        if (display is not null && token is not ("true" or "none" or "condition")
            || token is "condition" && condition.AsSpan().Trim(" \t\r\n") is not "none"
            || token is not "condition" && condition is not null)
        { context.Invalid("Text visibility requires true, none, or condition with the fixed none condition."); }
        HasHiddenText |= token is "none" or "condition";
        return display is null ? null : token is not "true";
    }

    private WordBackground BackgroundColor(string value)
    {
        if (value == "transparent") { return new(null); }
        if (!OdfLexical.TryRgbColor(value, out var rgb)) { context.Invalid("The text or paragraph background color is invalid."); }
        return new(rgb);
    }

    internal enum ParagraphIndentDeclaration
    {
        None, Empty, Root, Local, PositiveFirstLine, EndAligned,
        MarginPair, MarginPairWithContextualReset, MarginPairWithContextualResetAndDirection
    }

    [Flags]
    private enum IndentAttributes
    {
        Left = 1, Right = 2, FirstLine = 4, Top = 8, EndAlign = 16, Other = 32, Bottom = 64, Contextual = 128, Direction = 256
    }

    public async Task<(WordParagraphFormat Format, bool OnlyTopMargin, bool HalfToSingleLineHeight, ParagraphIndentDeclaration Indents)>
        ReadParagraphAsync(XmlPart xml, ParagraphPropertyScope scope)
    {
        var format = ReadParagraph(xml, scope, out var onlyTopMargin, out var halfToSingleLineHeight, out var indents);
        if (xml.Reader.IsEmptyElement) { return (format, onlyTopMargin, halfToSingleLineHeight, indents); }
        var depth = xml.Reader.Depth; var seen = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                onlyTopMargin = false;
                indents = ParagraphIndentDeclaration.None;
            }
            if (xml.Is(Style, "tab-stops"))
            {
                if (seen) { context.Invalid("A paragraph tab-stop set is duplicated."); }
                seen = true; format = format with { Tabs = await tabs.ReadAsync(xml, this).ConfigureAwait(false) };
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { xml.Unsupported("This paragraph property child has no preservation mapping."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in paragraph properties."); }
        }
        return (format, onlyTopMargin, halfToSingleLineHeight, indents);
    }

    private WordParagraphFormat ReadParagraph(XmlPart xml, ParagraphPropertyScope scope, out bool onlyTopMargin,
        out bool halfToSingleLineHeight, out ParagraphIndentDeclaration indents)
    {
        tabs.ReadDefaults(xml, scope, this);
        var format = new WordParagraphFormat { LineSpacing = ReadLineSpacing(xml.Reader, out halfToSingleLineHeight) };
        var paragraphStyle = scope is ParagraphPropertyScope.ParagraphStyle or ParagraphPropertyScope.WriterNamedParagraphStyle;
        var acceptBorders = paragraphStyle || scope == ParagraphPropertyScope.DefaultParagraph;
        WordParagraphBorderSide all = default, top = default, left = default, bottom = default, right = default;
        bool? join = null;
        OdfShadow? shadow = null;
        var before = false; var after = false;
        onlyTopMargin = false;
        indents = paragraphStyle ? ParagraphIndentDeclaration.Empty : ParagraphIndentDeclaration.None;
        if (!xml.Reader.MoveToFirstAttribute()) { return format; }
        IndentAttributes indentAttributes = 0;
        onlyTopMargin = true;
        do
        {
            var reader = xml.Reader;
            if (reader.NamespaceURI == "http://www.w3.org/2000/xmlns/") { continue; }
            var name = reader.LocalName;
            var value = reader.Value;
            // A diagnosed line-spacing declaration can disappear from the mapped format.
            onlyTopMargin = onlyTopMargin && reader.NamespaceURI == Fo && name == "margin-top";
            if (paragraphStyle)
            {
                indentAttributes |= reader.NamespaceURI switch
                {
                    Fo => name switch
                    {
                        "margin-left" => IndentAttributes.Left,
                        "margin-right" => IndentAttributes.Right,
                        "text-indent" => IndentAttributes.FirstLine,
                        "margin-top" => IndentAttributes.Top,
                        "margin-bottom" => IndentAttributes.Bottom,
                        "text-align" when value == "end" => IndentAttributes.EndAlign,
                        _ => IndentAttributes.Other
                    },
                    Style when name == "contextual-spacing" => IndentAttributes.Contextual,
                    Style when name == "writing-mode" => IndentAttributes.Direction,
                    _ => IndentAttributes.Other
                };
            }
            if (reader.NamespaceURI == Style && name == "tab-stop-distance"
                || reader.NamespaceURI == OdfPackage.Text && name == "relative-tab-stop-position") { continue; }
            // Writer's default graphic style uses zero for the ordinary document interval.
            if (scope == ParagraphPropertyScope.DefaultGraphic && reader.NamespaceURI == Loext && name == "tab-stop-distance"
                && tabs.IsZeroDistance(value)) { continue; }
            if (reader.NamespaceURI == Fo && name == "line-height"
                || reader.NamespaceURI == Style && name is "line-height-at-least" or "line-spacing") { continue; }
            if (acceptBorders)
            {
                if (ReadBorderSide(reader.NamespaceURI, name, value)) { continue; }
                if (reader.NamespaceURI == Style && name == "join-border")
                {
                    if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var flag))
                    { context.Invalid("A paragraph join-border property requires a Boolean value."); }
                    join = flag;
                    continue;
                }
                if (reader.NamespaceURI == Style && name == "shadow")
                {
                    shadow = OdfShadow.Read(value, "paragraph shadow", context);
                    continue;
                }
            }
            if (reader.NamespaceURI == Fo && name == "background-color") { format = format with { Background = BackgroundColor(value) }; }
            else if (reader.NamespaceURI == Style && name == "snap-to-layout-grid")
            {
                if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var snap))
                { context.Invalid("Paragraph grid snapping requires a Boolean value."); }
                format = format with { SnapToGrid = snap };
            }
            else if (reader.NamespaceURI == Style && name == "font-independent-line-spacing")
            {
                if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var independent))
                { context.Invalid("Font-independent line spacing requires a Boolean value."); }
                // Native automatic line spacing uses the effective font metrics.
                if (independent) { xml.Unsupported("Font-independent line spacing has no native mapping. Font metrics remain in use."); }
            }
            else if (reader.NamespaceURI == Style && name == "text-autospace")
            {
                var mode = value.AsSpan().Trim(" \t\r\n");
                if (mode is not ("none" or "ideograph-alpha")) { context.Invalid("The paragraph text-autospace mode is invalid."); }
                format = format with { AutoSpace = mode is "ideograph-alpha" };
            }
            else if (reader.NamespaceURI == Style && name == "auto-text-indent")
            {
                if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var automatic))
                { context.Invalid("Automatic first-line indentation requires a Boolean value."); }
                if (automatic && !styles.AutomaticIndentIgnoresLineSpacing)
                { xml.Unsupported("Writer's spacing-dependent automatic first-line indent has no qualified native mapping. Lossy conversion retains explicit offsets."); }
                format = format with { AutomaticFirstLineIndent = automatic };
            }
            else if (reader.NamespaceURI == Fo && name == "hyphenation-ladder-count")
            { format = format with { Hyphenation = format.Hyphenation with { ConsecutiveLineLimit = ReadHyphenationInteger(value, "ladder count", ushort.MaxValue) } }; }
            else if (reader.NamespaceURI == Fo && name == "hyphenation-keep")
            {
                var token = value.AsSpan().Trim(" \t\r\n");
                if (token is not ("auto" or "page")) { context.Invalid("The boundary hyphenation policy must be auto or page."); }
                format = format with { Hyphenation = format.Hyphenation with { Keep = token is "page" } };
            }
            else if (reader.NamespaceURI == Loext && name == "hyphenation-keep-type")
            {
                var token = value.AsSpan().Trim(" \t\r\n");
                var kind = token switch { "auto" => "auto", "page" => "page", "column" => "column", "spread" => "spread", "always" => "always", _ => null };
                if (kind is null) { context.Invalid("The boundary hyphenation region is invalid."); }
                format = format with { Hyphenation = format.Hyphenation with { KeepScope = kind } };
            }
            else if (reader.NamespaceURI == Loext && name == "hyphenation-keep-line")
            {
                var token = value.AsSpan().Trim(" \t\r\n");
                if (token is not ("true" or "false")) { context.Invalid("The boundary hyphenation line policy is invalid."); }
                format = format with { Hyphenation = format.Hyphenation with { KeepLine = token is "true" } };
            }
            else if (reader.NamespaceURI == Style && name == "writing-mode")
            {
                if (!OdfLexical.TryWritingMode(value.AsSpan().Trim(" \t\r\n"), out var mode))
                { context.Invalid("The paragraph writing mode is invalid."); }
                if (OdfLexical.IsVertical(mode))
                { context.Unsupported("Vertical or sideways paragraph writing modes have no preservation mapping."); }
                else
                {
                    // 'page' resets to the containing layout instead of inheriting
                    // a paragraph parent's explicit writing direction.
                    format = format with { Direction = mode switch
                    {
                        OdfWritingMode.RightToLeft => ParagraphDirection.RightToLeft,
                        OdfWritingMode.ContainingLayout => ParagraphDirection.ContainingLayout, _ => ParagraphDirection.LeftToRight
                    } };
                }
            }
            else if (reader.NamespaceURI == Style && name == "line-break")
            {
                var mode = value.AsSpan().Trim(" \t\r\n");
                if (mode is not ("normal" or "strict")) { context.Invalid("The paragraph line-break policy is invalid."); }
                format = format with { ForbiddenLineBreaks = mode is "strict" };
            }
            else if (reader.NamespaceURI == Style && name == "punctuation-wrap")
            {
                var mode = value.AsSpan().Trim(" \t\r\n");
                if (mode is not ("simple" or "hanging")) { context.Invalid("The paragraph punctuation-wrap policy is invalid."); }
                format = format with { HangingPunctuation = mode is "hanging" };
            }
            else if (reader.NamespaceURI == Style && name == "contextual-spacing")
            {
                if (!TryContextualSpacing(value, out var enabled))
                { context.Invalid("Paragraph contextual spacing is not an ODF boolean."); }
                format = format with { ContextualSpacing = enabled };
                if (enabled) { styles.UseContextualSpacing(); }
            }
            else if (reader.NamespaceURI == Fo && name is "orphans" or "widows")
            {
                var lines = PaginationLines(value);
                format = name == "orphans" ? format with { Orphans = lines } : format with { Widows = lines };
            }
            else if (reader.NamespaceURI == OdfPackage.Text && name == "number-lines")
            {
                if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var include)) { context.Invalid("The paragraph line-number flag is invalid."); }
                format = format with { SuppressLineNumbers = !include };
            }
            else if (reader.NamespaceURI == OdfPackage.Text && name == "line-number")
            {
                _ = DocumentLineNumbering.NonNegativeInteger(value, context);
                var include = reader.GetAttribute("number-lines", OdfPackage.Text);
                if (include is not null && OdfLexical.TryBoolean(include.AsSpan().Trim(" \t\r\n"), out var active) && active)
                { context.Unsupported("A paragraph-local line-number restart has no qualified native mapping and is omitted."); }
            }
            else if (reader.NamespaceURI == Fo && name == "text-align")
            {
                if (value is "left" or "center" or "right" or "justify" or "start" or "end")
                {
                    // ODF start/end are logical; w:start/w:end preserve direction-dependent alignment.
                    format = format with { Alignment = value == "justify" ? "both" : value };
                }
                else { context.Unsupported("This paragraph alignment has no preservation mapping."); }
            }
            else if (scope == ParagraphPropertyScope.WriterNamedParagraphStyle
                && reader.NamespaceURI == Style && name == "justify-single-word"
                && OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var expand) && !expand
                && reader.GetAttribute("text-align", Fo) == "center" && reader.GetAttribute("text-align-last", Fo) is null)
            {
                // In this Writer alignment group, omission keeps single-word expansion disabled even after style edits.
                continue;
            }
            else if (reader.NamespaceURI == Style && name == "vertical-align" && paragraphStyle)
            {
                var mode = value.AsSpan().Trim(" \t\r\n");
                switch (mode)
                {
                    case "top": format = format with { GlyphAlignment = "top" }; break;
                    case "middle": format = format with { GlyphAlignment = "center" }; break;
                    case "baseline": format = format with { GlyphAlignment = "baseline" }; break;
                    case "bottom":
                        xml.Unsupported("Writer's bottom character alignment uses different font metrics from Word. Lossy conversion retains inherited character alignment.");
                        break;
                    case "auto":
                        xml.Unsupported("Word can remove explicit automatic character alignment on save, changing later parent-style edits. Lossy conversion retains inherited character alignment.");
                        break;
                    default: context.Invalid("The vertical character alignment is invalid."); break;
                }
            }
            else if (reader.NamespaceURI == Fo && name is "margin-top" or "margin-bottom" or "margin-left" or "margin-right" or "text-indent")
            {
                var length = Length(value, 20, name is "margin-left" or "margin-right" or "text-indent");
                format = name switch
                {
                    "margin-top" => format with { Before = length }, "margin-bottom" => format with { After = length },
                    "margin-left" => format with { Left = length }, "margin-right" => format with { Right = length },
                    _ => format with { FirstLine = length }
                };
            }
            else if (reader.NamespaceURI == Fo && name is "break-before" or "break-after")
            {
                if (name == "break-before") { before = true; } else { after = true; }
                format = Flow(format, name, value);
            }
            else if (reader.NamespaceURI == Style && name == "page-number")
            { format = Flow(format, name, value); }
            else if (reader.NamespaceURI == Fo && name is "keep-with-next" or "keep-together")
            {
                var keep = value.Trim();
                if (keep is not ("auto" or "always")) { context.Invalid("A paragraph keep property is invalid."); }
                format = name == "keep-with-next" ? format with { KeepNext = keep == "always" } : format with { KeepLines = keep == "always" };
            }
            else
            {
                HasParagraphBorderSpacing = HasParagraphBorderSpacing || AffectsBorderSpacing(reader.NamespaceURI, name, value.AsSpan().Trim(" \t\r\n"));
                xml.Unsupported("This paragraph property has no preservation mapping.");
            }
        } while (xml.Reader.MoveToNextAttribute());
        xml.Reader.MoveToElement();
        onlyTopMargin &= format.Before is not null;
        var pairedMargins = format is { Before: not null, After: not null };
        indents = indentAttributes switch
        {
            0 => indents,
            IndentAttributes.Left | IndentAttributes.Right | IndentAttributes.FirstLine
                when format is { Left: >= 0, Right: >= 0, FirstLine: > 0 } => ParagraphIndentDeclaration.Root,
            IndentAttributes.Left when format.Left is >= 0 => ParagraphIndentDeclaration.Local,
            IndentAttributes.Right when format.Right is >= 0 => ParagraphIndentDeclaration.Local,
            IndentAttributes.FirstLine when format.FirstLine is <= 0 => ParagraphIndentDeclaration.Local,
            IndentAttributes.FirstLine when format.FirstLine is > 0 => ParagraphIndentDeclaration.PositiveFirstLine,
            IndentAttributes.Top when onlyTopMargin => ParagraphIndentDeclaration.Local,
            IndentAttributes.Top | IndentAttributes.Bottom when pairedMargins => ParagraphIndentDeclaration.MarginPair,
            IndentAttributes.Top | IndentAttributes.Bottom | IndentAttributes.Contextual
                when pairedMargins && format.ContextualSpacing == false => ParagraphIndentDeclaration.MarginPairWithContextualReset,
            IndentAttributes.Top | IndentAttributes.Bottom | IndentAttributes.Contextual | IndentAttributes.Direction
                when pairedMargins && format is { ContextualSpacing: false, Direction: ParagraphDirection.LeftToRight or ParagraphDirection.RightToLeft }
                => ParagraphIndentDeclaration.MarginPairWithContextualResetAndDirection,
            IndentAttributes.EndAlign => ParagraphIndentDeclaration.EndAligned,
            _ => ParagraphIndentDeclaration.None
        };
        if (before && after && format is not { BreakBefore: "auto", BreakAfter: "auto" })
        { context.Invalid("Break-before and break-after cannot share one paragraph property element."); }
        if (all == default && top == default && left == default && bottom == default && right == default && join is null && shadow is null) { return format; }
        return format with
        {
            Borders = new(styles.InvertParagraphBorderSpacing, all.Overlay(top), all.Overlay(left), all.Overlay(bottom), all.Overlay(right), join, shadow)
        };

        bool ReadBorderSide(string ns, string name, string value)
        {
            WordParagraphBorderSide patch;
            if (ns == Fo && name is "border" or "border-top" or "border-left" or "border-bottom" or "border-right")
            { patch = new(ReadBorder(value, "paragraph", true), null, null); }
            else if (ns == Fo && name is "padding" or "padding-top" or "padding-left" or "padding-bottom" or "padding-right")
            { patch = new(null, Length(value.AsSpan().Trim(" \t\r\n"), 20, false), null); }
            else if (ns == Style && name is "border-line-width" or "border-line-width-top" or "border-line-width-left" or "border-line-width-bottom" or "border-line-width-right")
            { patch = new(null, null, OdtDoubleBorderWidths.Read(value, context)); }
            else { return false; }
            if (name.EndsWith("-top", StringComparison.Ordinal)) { top = top.Overlay(patch); }
            else if (name.EndsWith("-left", StringComparison.Ordinal)) { left = left.Overlay(patch); }
            else if (name.EndsWith("-bottom", StringComparison.Ordinal)) { bottom = bottom.Overlay(patch); }
            else if (name.EndsWith("-right", StringComparison.Ordinal)) { right = right.Overlay(patch); }
            else { all = all.Overlay(patch); }
            return true;
        }

        bool AffectsBorderSpacing(string ns, string name, ReadOnlySpan<char> value)
        {
            if (ns == Style && name == "shadow" || ns == Fo && name is "border" or "border-left" or "border-right" or "border-top" or "border-bottom")
            { return !value.SequenceEqual("none"); }
            if (ns != Fo || name is not ("padding" or "padding-left" or "padding-right" or "padding-top" or "padding-bottom")) { return false; }
            // Test for an exact zero before converting to native units.
            return OdfLexical.LengthUnit(value) == OdfLengthUnit.Unknown
                || value[..^2].TrimStart('+').IndexOfAnyExcept("0.") >= 0
                || OdfLexical.SignedDecimal(value[..^2], context.CancellationToken) != DecimalSyntax.Valid;
        }
    }

    private int ReadHyphenationInteger(string value, string property, int maximum)
    {
        var token = value.AsSpan().Trim(" \t\r\n");
        if (token.SequenceEqual("no-limit")) { return 0; }
        if (!token.IsEmpty && token[0] == '+') { token = token[1..]; }
        if (token.IsEmpty || token.IndexOfAnyExceptInRange('0', '9') >= 0)
        { context.Invalid("A hyphenation " + property + " requires no-limit or a positive integer."); }
        token = token.TrimStart('0');
        if (token.IsEmpty) { context.Invalid("A finite hyphenation " + property + " must be positive."); }
        if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count > maximum)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The hyphenation " + property + " exceeds its native bound of " + maximum.ToString(CultureInfo.InvariantCulture) + "."); }
        return count;
    }

    private WordLineSpacing? ReadLineSpacing(XmlReader reader, out bool halfToSingleLineHeight)
    {
        halfToSingleLineHeight = false;
        // These declarations describe one inherited property. Local fo:line-height
        // takes precedence over either secondary declaration, independent of order.
        var height = reader.GetAttribute("line-height", Fo);
        var minimum = reader.GetAttribute("line-height-at-least", Style);
        var extra = reader.GetAttribute("line-spacing", Style);
        var normal = new WordLineSpacing(240, WordLineSpacingRule.Auto);
        if (height is not null)
        {
            var token = height.AsSpan().Trim(" \t\r\n");
            if (token is "normal") { return normal; }
            if (token.EndsWith("%", StringComparison.Ordinal))
            {
                var number = token[..^1];
                if (number.StartsWith("+", StringComparison.Ordinal) || OdfLexical.SignedDecimal(number, context.CancellationToken) != DecimalSyntax.Valid)
                { context.Invalid("A paragraph line-height percentage is invalid."); }
                if (!decimal.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent)
                    || percent <= 0 || percent > int.MaxValue / 2.4m)
                { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The line-height percentage is outside positive native line units."); }
                // Single spacing also represents normal and exact-zero resets in DOCX.
                halfToSingleLineHeight = IsHalfToSingleLineHeight(number, percent);
                return Positive(decimal.Round(percent * 2.4m, 0, MidpointRounding.AwayFromZero), WordLineSpacingRule.Auto) with
                { RoundedPercent = percent < 100.5m ? 0 : (int)decimal.Round(percent, 0, MidpointRounding.AwayFromZero) };
            }
            return Physical(token, WordLineSpacingRule.Exact);
        }
        if (minimum is not null)
        {
            if (extra is not null) { context.Unsupported("Concurrent minimum height and extra line spacing have no qualified precedence; minimum height is retained."); }
            var spacing = Physical(minimum.AsSpan().Trim(" \t\r\n"), WordLineSpacingRule.AtLeast);
            return spacing is { } floor ? floor with { HasCompetingLeading = extra is not null } : null;
        }
        if (extra is not null)
        {
            var token = extra.AsSpan().Trim(" \t\r\n");
            if (OdfLexical.IsLength(token, context.CancellationToken)
                && token[..^2].IndexOfAnyInRange('1', '9') < 0)
            { return normal; }
            context.Unsupported("Extra inter-line spacing has no native font-independent mapping; inherited line height is retained.");
        }
        return null;

        static bool IsHalfToSingleLineHeight(ReadOnlySpan<char> number, decimal percent)
        {
            // Decimal parsing can round a long fraction across either boundary.
            var significant = number.TrimStart('0');
            return percent switch
            {
                < 50m or > 100m => false,
                50m => significant.StartsWith("50", StringComparison.Ordinal),
                100m => !significant.StartsWith("100.", StringComparison.Ordinal)
                    || significant[4..].IndexOfAnyInRange('1', '9') < 0,
                _ => true
            };
        }

        WordLineSpacing? Physical(ReadOnlySpan<char> value, WordLineSpacingRule rule)
        {
            if (value.Length < 3 || value.StartsWith("+", StringComparison.Ordinal) || OdfLexical.SignedDecimal(value[..^2], context.CancellationToken) != DecimalSyntax.Valid)
            { context.Invalid("A paragraph line height is not a physical length."); }
            if (OdfLexical.LengthUnit(value) == OdfLengthUnit.Unknown && !value.EndsWith("px", StringComparison.Ordinal))
            { context.Invalid("A paragraph line height uses an invalid ODF length unit."); }
            return Length(value, 20, false) is { } units ? Positive(units, rule) : null;
        }
        WordLineSpacing Positive(decimal value, WordLineSpacingRule rule)
        {
            if (value < 1) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The line height rounds below one positive native unit."); }
            return new((int)value, rule);
        }
    }

    private byte? PaginationLines(string value)
    {
        var token = value.AsSpan().Trim(" \t\r\n");
        var negative = token.StartsWith("-", StringComparison.Ordinal);
        if (token.StartsWith("+", StringComparison.Ordinal) || negative) { token = token[1..]; }
        if (token.Length == 0) { context.Invalid("A widow or orphan limit is not a non-negative integer."); }
        var lines = 0;
        for (var index = 0; index < token.Length; index++)
        {
            if ((index & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
            if (!char.IsAsciiDigit(token[index])) { context.Invalid("A widow or orphan limit is not a non-negative integer."); }
            // Three denotes every value above the paired native two-line limit;
            // huge source integers need no unbounded integer storage.
            lines = Math.Min(3, lines * 10 + token[index] - '0');
        }
        if (negative && lines != 0) { context.Invalid("A widow or orphan limit is negative."); }
        if (lines > 2) { context.Unsupported("Widow or orphan limits above two lines have no native mapping."); return null; }
        return (byte)lines;
    }

    public WordParagraphFormat Flow(WordParagraphFormat format, string name, string value)
    {
        value = value.Trim();
        if (name == "page-number") { return format with { PageNumber = value == "auto" ? -1 : new OdtListStyleReader(this, numbering, context).Integer(value, 0, int.MaxValue) }; }
        if (value is not ("auto" or "page" or "column")) { context.Invalid("A page/column break value is invalid."); }
        return name == "break-before" ? format with { BreakBefore = value } : format with { BreakAfter = value };
    }

    public int? Length(string value, int unitsPerPoint, bool negative)
        => Length(value.AsSpan(), unitsPerPoint, negative);

    private int? Length(ReadOnlySpan<char> value, int unitsPerPoint, bool negative)
        => ScaledLength(value, unitsPerPoint, negative) is { } scaled
            ? (int)decimal.Round(scaled, 0, MidpointRounding.AwayFromZero) : null;

    private decimal? ScaledLength(ReadOnlySpan<char> value, int unitsPerPoint, bool negative)
        => ScaledLength(value, unitsPerPoint, negative, out _);

    public decimal? UnroundedLength(string value, int unitsPerPoint, bool negative, out decimal number)
        => ScaledLength(value.AsSpan(), unitsPerPoint, negative, out number);

    private decimal? ScaledLength(ReadOnlySpan<char> value, int unitsPerPoint, bool negative, out decimal number)
    {
        number = 0;
        if (value.Length < 3) { context.Invalid("A physical text length is invalid."); }
        var factor = OdfLexical.LengthUnit(value) switch
        {
            OdfLengthUnit.Point => 1m, OdfLengthUnit.Inch => 72m, OdfLengthUnit.Centimeter => 72m / 2.54m,
            OdfLengthUnit.Millimeter => 72m / 25.4m, OdfLengthUnit.Pica => 12m, _ => 0m
        };
        if (factor == 0) { context.Unsupported("Relative or unsupported text lengths have no preservation mapping."); return null; }
        if (!decimal.TryParse(value[..^2], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out number))
        {
            if (OdfLexical.SignedDecimal(value[..^2], context.CancellationToken) == DecimalSyntax.Valid && (negative || !value.StartsWith("-", StringComparison.Ordinal)))
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The physical length exceeds native Word units."); }
            context.Invalid("A physical text length is invalid or out of range.");
        }
        if (!negative && number < 0) { context.Invalid("A physical text length is negative."); }
        var scale = factor * unitsPerPoint;
        if (number > int.MaxValue / scale || number < int.MinValue / scale)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The physical length exceeds native Word units.");
        }
        var scaled = number * scale;
        return scaled;
    }

    public WordBorder? ReadBorder(string value, string subject, bool deferDoubleWidth)
    {
        if (value.Trim() == "none") { return new("nil", 0, null); }
        var words = value.Split((char[]?)null, 4, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 3) { context.Invalid("A " + subject + " border is invalid."); }
        var scaled = UnroundedLength(words[0], 8, false, out var number);
        if (!OdfLexical.TryRgbColor(words[2], out var color)) { context.Invalid("A " + subject + " color is invalid."); }
        var kind = words[1] switch { "solid" => "single", "double" or "dashed" or "dotted" => words[1], "none" => "nil", _ => "unsupported" };
        if (kind == "unsupported") { context.Unsupported("This " + subject + " border style is omitted."); return null; }
        if (scaled is null) { return null; }
        // ODF gives the total width of a double border; Word gives each of its
        // two strokes and the equal gap. Keep the original total for priority.
        var component = kind == "double" ? scaled.Value / 3 : scaled.Value;
        var size = (int)decimal.Round(component, 0, MidpointRounding.AwayFromZero);
        var deferred = false;
        if (kind != "nil" && (size < 2 || size > 96))
        {
            deferred = kind == "double" && deferDoubleWidth;
            if (!deferred)
            {
                context.Unsupported(kind == "double" ? OdtDoubleBorderWidths.GenericWidthDiagnostic
                    : "The border width is rounded to the supported Word range of 0.25 to 12 points.");
            }
            size = Math.Clamp(size, 2, 96);
        }
        return new(kind, size, color)
        {
            SourceWidth = new(number, OdfLexical.LengthUnit(words[0]), OdtBorderWidth.IsExact(words[0].AsSpan(0, words[0].Length - 2), number)),
            DeferredWidthWarning = deferred
        };
    }

    private int? ReadCharacterSpacing(string value)
    {
        var token = value.AsSpan().Trim(" \t\r\n");
        if (token is "normal") { return 0; }
        if (token.Length < 3 || OdfLexical.LengthUnit(token) == OdfLengthUnit.Unknown && !token.EndsWith("px", StringComparison.Ordinal)
            || OdfLexical.SignedDecimal(token[..^2], context.CancellationToken) != DecimalSyntax.Valid)
        { context.Invalid("Character spacing is not a physical length or normal."); }
        var units = Length(token.ToString(), 20, true);
        if (units is < -31680 or > 31680)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Character spacing exceeds the native Word range of minus to plus 22 inches."); }
        return units;
    }

    private bool? Choice(string value, string enabled, string disabled)
    {
        if (value == enabled) { return true; }
        if (value == disabled) { return false; }
        context.Unsupported("This text property value has no preservation mapping.");
        return null;
    }

    private OdtFontSize? FontSize(XmlReader reader, string script, bool relativeSizes)
    {
        var value = reader.GetAttribute("font-size" + script, script.Length == 0 ? Fo : Style);
        var offset = reader.GetAttribute("font-size-rel" + script, Style);
        var size = value is null ? null : Parse(value, false);
        var adjustment = offset is null ? null : Parse(offset, true);
        if (value is not null && adjustment is { Value: not 0 })
        { context.Unsupported("Concurrent font-size and nonzero relative-size attributes have no qualified precedence; font-size is retained."); }
        return value is not null ? size : adjustment;

        OdtFontSize? Parse(string value, bool offset)
        {
            var token = value.AsSpan().Trim(" \t\r\n");
            OdtFontSize? result;
            if (!offset && token.EndsWith("%", StringComparison.Ordinal))
            {
                if (!decimal.TryParse(token[..^1], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var percentage) || percentage < 0) { context.Invalid("A percentage font size is invalid."); }
                result = new(percentage, FontSizeKind.Percentage);
            }
            else
            {
                var length = ScaledLength(token, 2, offset);
                result = length is not { } amount ? null : offset ? new(amount, FontSizeKind.Offset) : OdtFontSize.Absolute(amount, context);
            }
            if (result is { Relative: true } && !relativeSizes)
            { context.Unsupported("Relative font sizes require a named common text or cell style."); return null; }
            return result;
        }
    }

    private bool? FontWeight(string value)
    {
        var token = value.AsSpan().Trim(" \t\r\n");
        if (token is "normal" or "400") { return false; }
        if (token is "bold" or "700") { return true; }
        if (token is not ("100" or "200" or "300" or "500" or "600" or "800" or "900")) { context.Invalid("A font weight is invalid."); }
        context.Unsupported("This numeric font weight has no native bold/normal representation.");
        return null;
    }

    private bool? FontStyle(string value)
    {
        var token = value.AsSpan().Trim(" \t\r\n");
        if (token is "normal") { return false; }
        if (token is "italic") { return true; }
        if (token is not "oblique") { context.Invalid("A font style is invalid."); }
        context.Unsupported("Oblique font style has no qualified native italic mapping.");
        return null;
    }

    private string Required(string? value)
    {
        if (string.IsNullOrEmpty(value)) { context.Invalid("A document style identity is missing."); }
        return value;
    }

    private string FontName(string value)
    {
        var syntax = FontHints.ReadFamily(value, out var name, out var remaining);
        if (syntax == FontFamilySyntax.UnclosedQuote) { context.Invalid("A quoted font family is invalid."); }
        if (syntax == FontFamilySyntax.MissingComma) { context.Invalid("A font family list is invalid."); }
        if (!remaining.IsEmpty) { context.Unsupported("The font fallback list is reduced to its first family."); }
        return Required(name.ToString());
    }

    public Task ReadEmptyAsync(XmlPart xml) => xml.ConsumeEmptyAsync();
}
