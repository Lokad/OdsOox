using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdtListStyleReader(OdtStyleReader properties, TextNumbering numbering, ConversionContext context)
{
    private const string Text = OdfPackage.Text;
    private const string Style = OdtStyleReader.Style;
    private const string Fo = OdtStyleReader.Fo;
    private const string Number = DocumentTemporalStyles.Number;
    private const string Loext = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private const string Xlink = "http://www.w3.org/1999/xlink";
    private const string OmittedLevel = "This list level style, including an image label, has no preservation mapping and is omitted.";
    private static readonly (string Namespace, string Name)[] LayoutAttributes =
    [
        (Text, "list-level-position-and-space-mode"), (Text, "space-before"), (Text, "min-label-width"),
        (Text, "min-label-distance"), (Style, "font-name"), (Fo, "text-align")
    ];
    private static readonly (string Namespace, string Name)[] PictureLayoutAttributes =
    [.. LayoutAttributes, (Fo, "width"), (Fo, "height"), (Style, "vertical-pos"), (Style, "vertical-rel")];

    public async Task ReadLabelFormatAsync(XmlPart xml, TextStyleScope scope)
    {
        var name = Required(xml.Reader.GetAttribute("name", Style));
        xml.CheckAttributes((Style, "name"));
        numbering.AdmitScratch(65536);
        var parts = new List<ListLabelPart>();
        long characters = name.Length;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Number, "num-list-label"))
                {
                    var digits = Digits(Required(xml.Reader.GetAttribute("level", Text)), true);
                    var level = int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? Math.Min(parsed, 10) : 10;
                    xml.CheckAttributes((Text, "level"));
                    Admit(0); parts.Add(new("", level));
                    await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(Number, "text"))
                {
                    xml.CheckAttributes();
                    var literal = new StringBuilder();
                    var textDepth = xml.Reader.Depth;
                    if (!xml.Reader.IsEmptyElement)
                    {
                        while (await xml.ReadAsync().ConfigureAwait(false))
                        {
                            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == textDepth) { break; }
                            if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("A list-label literal permits character data only."); }
                            int count;
                            while (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace
                                && (count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                            { Admit(checked(literal.Length + count)); literal.Append(xml.TextChunk(count)); }
                        }
                    }
                    Admit(literal.Length); parts.Add(new(literal.ToString(), 0)); characters = checked(characters + literal.Length);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                { context.Unsupported("This list-label format component is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a list-label format."); }
            }
        }
        numbering.AddLabelFormat(scope, name, parts.ToArray(), characters);
        numbering.ResetScratch();
        void Admit(long pending) => numbering.AdmitScratch(checked(65536 + (characters + pending) * 8 + (parts.Count + 1L) * 128));
    }

    public async Task ReadAsync(XmlPart xml, TextStyleScope scope, bool document, PackageImages images)
    {
        numbering.AdmitScratch(64 * 1024);
        var outline = xml.Is(Text, "outline-style");
        if (outline && (scope != TextStyleScope.Named || !document)) { context.Invalid("The outline style belongs in the named styles.xml container."); }
        var name = Required(xml.Reader.GetAttribute("name", Style));
        var display = xml.Reader.GetAttribute("display-name", Style) ?? name;
        var consecutive = xml.Reader.GetAttribute("consecutive-numbering", Text);
        if (consecutive is not null && Boolean(consecutive))
        {
            context.Unsupported("Consecutive numbering across list levels is replaced by independent level counters.");
        }
        if (outline) { xml.CheckAttributes((Style, "name")); }
        else { xml.CheckAttributes((Style, "name"), (Style, "display-name"), (Text, "consecutive-numbering")); }
        var levels = new ListLevelSpec?[9];
        long characters = name.Length + (long)display.Length;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                var picture = !outline && context.AllowsLossy && xml.Is(Text, "list-level-style-image");
                if (outline ? xml.Is(Text, "outline-level-style") : xml.Is(Text, "list-level-style-number") || xml.Is(Text, "list-level-style-bullet") || picture)
                {
                    var level = Integer(Required(xml.Reader.GetAttribute("level", Text)), 1, int.MaxValue) - 1;
                    if (level >= levels.Length)
                    {
                        context.Unsupported(outline ? "Outline numbering definitions above level nine have no native DOCX mapping and are omitted."
                            : "List numbering definitions above level nine have no native DOCX mapping and are omitted.");
                        await xml.SkipElementAsync().ConfigureAwait(false);
                        continue;
                    }
                    if (levels[level] is not null) { context.Invalid("A list level style is duplicated."); }
                    levels[level] = picture ? await ReadPictureLevelAsync(xml, document, images).ConfigureAwait(false)
                        : await ReadLevelAsync(xml, document).ConfigureAwait(false);
                    var retained = levels[level];
                    if (retained is not null)
                    {
                        characters = checked(characters + retained.Prefix.Length + retained.Suffix.Length + retained.Font.Characters
                            + retained.FontAliases.Characters + (retained.CharacterStyle?.Name.Length ?? 0) + (retained.LabelFormatName?.Length ?? 0));
                        if (retained.LabelKind == ListLabelKind.Inline && retained.LabelFormat is { } parts)
                        { foreach (var part in parts) { characters = checked(characters + part.Text.Length); } }
                        numbering.AdmitScratch(checked(64 * 1024 + characters * 4));
                    }
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported(OmittedLevel);
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a list style."); }
            }
        }
        numbering.Add(new(scope, name, display, levels, document, context.Part) { Outline = outline });
        numbering.ResetScratch();
    }

    private async Task<ListLevelSpec?> ReadPictureLevelAsync(XmlPart xml, bool document, PackageImages images)
    {
        var attributes = xml.Reader;
        var href = attributes.GetAttribute("href", Xlink);
        if (href is null || attributes.GetAttribute("type", Xlink) is not (null or "simple")
            || attributes.GetAttribute("show", Xlink) is not (null or "embed")
            || attributes.GetAttribute("actuate", Xlink) is not (null or "onLoad")
            || xml.FirstUnsupportedAttribute((Text, "level"), (Xlink, "href"), (Xlink, "type"), (Xlink, "show"), (Xlink, "actuate")) is not null)
        {
            context.Unsupported(OmittedLevel);
            await xml.SkipElementAsync().ConfigureAwait(false);
            return null;
        }

        var width = 0;
        var height = 0;
        ListLevelLayout? layout = null;
        var qualified = true;
        var depth = attributes.Depth;
        if (!attributes.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (attributes.NodeType == XmlNodeType.EndElement && attributes.Depth == depth) { break; }
                if (xml.Is(Style, "list-level-properties"))
                {
                    if (layout is not null) { context.Invalid("List level layout is duplicated."); }
                    width = Length(xml, "width", Fo, false);
                    height = Length(xml, "height", Fo, false);
                    qualified &= attributes.GetAttribute("vertical-pos", Style) is (null or "middle")
                        && attributes.GetAttribute("vertical-rel", Style) is (null or "line");
                    (layout, _) = await ReadLayoutAsync(xml, true).ConfigureAwait(false);
                }
                else if (attributes.NodeType == XmlNodeType.Element)
                { qualified = false; await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (attributes.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in an image list level."); }
            }
        }

        if (!qualified || layout is null || width <= 0 || height <= 0)
        { context.Unsupported(OmittedLevel); return null; }
        var image = images.Reference(href);
        if (image is null) { return null; }
        if (image.IsSvg) { context.Unsupported(OmittedLevel); return null; }
        context.Unsupported("The image remains an editable list label. Native editors can change its size and vertical position.");
        return new("bullet", "•", "", 1, 1, layout, new(), default, null, document)
        { Picture = new(image, width, height) };
    }

    private async Task<ListLevelSpec> ReadLevelAsync(XmlPart xml, bool document)
    {
        var bullet = xml.Is(Text, "list-level-style-bullet");
        var labelFormat = bullet ? null : xml.Reader.GetAttribute("num-list-format-name", Style);
        if (labelFormat is not null) { Required(labelFormat); }
        var inline = xml.Reader.GetAttribute("num-list-format", Loext);
        if (inline is not null && (bullet || labelFormat is not null))
        {
            context.Unsupported(bullet ? "Inline numeric label formats on bullet levels are omitted; the authored bullet is retained."
                : "Concurrent named and inline label formats have no qualified precedence; the named format is retained.");
            inline = null;
        }
        var custom = labelFormat is not null || inline is not null;
        var prefix = custom ? "" : Affix(xml.Reader.GetAttribute("num-prefix", Style) ?? "");
        var suffix = custom ? "" : Affix(xml.Reader.GetAttribute("num-suffix", Style) ?? "");
        var start = 1;
        var displayLevels = 1;
        var characterStyle = xml.Reader.GetAttribute("style-name", Text);
        string format;
        if (bullet)
        {
            var glyph = Required(xml.Reader.GetAttribute("bullet-char", Text));
            if (!Rune.TryGetRuneAt(glyph, 0, out var rune) || rune.Utf16SequenceLength != glyph.Length) { context.Invalid("A bullet must be one Unicode character."); }
            prefix = Affix(prefix + glyph + suffix);
            suffix = "";
            format = "bullet";
            var relative = xml.Reader.GetAttribute("bullet-relative-size", Text);
            if (relative is not null && relative != "100%") { context.Unsupported("Relative bullet sizing is omitted; the label uses its resolved font size."); }
            xml.CheckAttributes((Text, "level"), (Text, "bullet-char"), (Text, "style-name"), (Text, "bullet-relative-size"), (Style, "num-prefix"), (Style, "num-suffix"), (Loext, "num-list-format"));
        }
        else
        {
            format = xml.Reader.GetAttribute("num-format", Style) switch
            {
                null or "" => "none", "1" => "decimal", "a" => "lowerLetter", "A" => "upperLetter", "i" => "lowerRoman", "I" => "upperRoman", _ => "unsupported"
            };
            if (format == "unsupported") { context.Unsupported("This numbering sequence is omitted; list text and indentation are retained without a label."); format = "none"; }
            var sync = xml.Reader.GetAttribute("num-letter-sync", Style);
            if (sync is not null && Boolean(sync) && format is "lowerLetter" or "upperLetter")
            {
                context.Unsupported("Synchronized alphabetic numbering is replaced by the native repeated-letter sequence after z/Z.");
            }
            var initial = xml.Reader.GetAttribute("start-value", Text);
            if (initial is not null) { start = Integer(initial, 1, int.MaxValue); }
            var displayed = xml.Reader.GetAttribute("display-levels", Text);
            if (displayed is not null) { var count = DisplayLevels(displayed); if (!custom) { displayLevels = count; } }
            if (!custom && format == "none" && (prefix.Length != 0 || suffix.Length != 0))
            {
                context.Unsupported("Number affixes on a suppressed numbering sequence are omitted.");
                prefix = ""; suffix = "";
            }
            xml.CheckAttributes((Text, "level"), (Text, "style-name"), (Text, "start-value"), (Text, "display-levels"),
                (Style, "num-format"), (Style, "num-letter-sync"), (Style, "num-prefix"), (Style, "num-suffix"), (Style, "num-list-format-name"), (Loext, "num-list-format"));
        }
        var layout = new ListLevelLayout(0, 0, null, "nothing", "left");
        var font = new WordRunFormat();
        TextFontAliases aliases = default;
        string? layoutAlias = null;
        var seenLayout = false;
        var seenFont = false;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "list-level-properties"))
                {
                    if (seenLayout) { context.Invalid("List level layout is duplicated."); }
                    seenLayout = true;
                    (layout, layoutAlias) = await ReadLayoutAsync(xml, false).ConfigureAwait(false);
                }
                else if (xml.Is(Style, "text-properties"))
                {
                    if (seenFont) { context.Invalid("List level text properties are duplicated."); }
                    seenFont = true;
                    (font, aliases, _) = properties.ReadText(xml, document, false, false, defaultGraphic: false, defaultParagraph: false);
                    await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("This list level property group has no preservation mapping and is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in a list level style."); }
            }
        }
        return new(format, prefix, suffix, displayLevels, start, layout, font,
            aliases with { Latin = aliases.Latin ?? (font.Font is null ? layoutAlias : null) }, characterStyle is null ? null : new(document, characterStyle), document)
        { LabelFormatName = labelFormat, LabelFormat = inline is null ? null : ReadInlineFormat(inline),
            LabelKind = labelFormat is not null ? ListLabelKind.Named : inline is not null ? ListLabelKind.Inline : ListLabelKind.Legacy };
    }

    private ListLabelPart[] ReadInlineFormat(string value)
    {
        numbering.AdmitScratch(checked(65536 + value.Length * 32L));
        var parts = new List<ListLabelPart>();
        var literal = 0;
        for (var index = 0; index + 2 < value.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (value[index] != '%') { continue; }
            var level = value[index + 1] - '0';
            var length = level == 1 && index + 3 < value.Length && value[index + 2] == '0' && value[index + 3] == '%' ? 4
                : level is >= 1 and <= 9 && value[index + 2] == '%' ? 3 : 0;
            if (length == 0) { continue; }
            if (index > literal) { parts.Add(new(value[literal..index], 0)); }
            parts.Add(new(value.Substring(index, length), length == 4 ? 10 : level));
            index += length - 1; literal = index + 1;
        }
        if (literal < value.Length) { parts.Add(new(value[literal..], 0)); }
        return parts.ToArray();
    }

    private async Task<(ListLevelLayout Layout, string? Alias)> ReadLayoutAsync(XmlPart xml, bool picture)
    {
        var mode = xml.Reader.GetAttribute("list-level-position-and-space-mode", Text) ?? "label-width-and-position";
        if (mode is not ("label-width-and-position" or "label-alignment")) { context.Invalid("The list positioning mode is invalid."); }
        var before = Length(xml, "space-before", Text, true);
        var width = Length(xml, "min-label-width", Text, false);
        var distance = Length(xml, "min-label-distance", Text, false);
        var alias = xml.Reader.GetAttribute("font-name", Style);
        var alignment = xml.Reader.GetAttribute("text-align", Fo) ?? "start";
        alignment = alignment switch { "start" => "left", "end" => "right", "left" or "right" or "center" => alignment, _ => "unsupported" };
        if (alignment == "unsupported") { context.Unsupported("This list label alignment is replaced by left alignment."); alignment = "left"; }
        xml.CheckAttributes(picture ? PictureLayoutAttributes : LayoutAttributes);
        var left = (long)before + width;
        if (left is < int.MinValue or > int.MaxValue) { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The list indentation exceeds native Word units."); }
        var layout = new ListLevelLayout((int)left, -width, null, "nothing", alignment)
        {
            Positioning = ListLevelPositioning.WidthAndPosition,
            MinimumLabelDistance = distance
        };
        if (mode == "label-alignment") { layout = new(0, 0, null, "tab", alignment) { Positioning = ListLevelPositioning.LabelAlignment }; }
        var depth = xml.Reader.Depth;
        var seen = false;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Style, "list-level-label-alignment"))
                {
                    if (seen) { context.Invalid("List label alignment is duplicated."); }
                    seen = true;
                    var margin = Length(xml, "margin-left", Fo, true);
                    var indent = Length(xml, "text-indent", Fo, true);
                    var tab = xml.Reader.GetAttribute("list-tab-stop-position", Text);
                    var position = tab is null ? (int?)null : properties.Length(tab, 20, false);
                    var followed = xml.Reader.GetAttribute("label-followed-by", Text) ?? "listtab";
                    var suffix = followed switch { "listtab" => "tab", "space" => "space", "nothing" => "nothing", _ => "invalid" };
                    if (suffix == "invalid") { context.Invalid("The list label separator is invalid."); }
                    xml.CheckAttributes((Fo, "margin-left"), (Fo, "text-indent"), (Text, "list-tab-stop-position"), (Text, "label-followed-by"));
                    if (mode == "label-alignment")
                    { layout = new(margin, indent, followed == "listtab" ? position : null, suffix, alignment) { Positioning = ListLevelPositioning.LabelAlignment }; }
                    await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    context.Unsupported("This list layout property is omitted.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected character data in list layout."); }
            }
        }
        return (layout, alias);
    }

    private int Length(XmlPart xml, string name, string ns, bool negative)
        => xml.Reader.GetAttribute(name, ns) is { } value ? properties.Length(value, 20, negative) ?? 0 : 0;

    private string Affix(string value)
        => numbering.LabelLiteral(value);

    private string Required(string? value)
    {
        if (string.IsNullOrEmpty(value)) { context.Invalid("A required list style attribute is missing."); }
        return value;
    }

    public bool Boolean(string value)
    {
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(), out var result)) { context.Invalid("A list Boolean attribute is invalid."); }
        return result;
    }

    public int Integer(string value, int minimum, int maximum)
        => ReadInteger(value, minimum, maximum, context);

    public static int ReadInteger(string value, int minimum, int maximum, ConversionContext context)
    {
        var digits = Digits(value, minimum != 0, context);
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || result > maximum)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A list number or level exceeds the native DOCX bound.");
        }
        return result;
    }

    private int DisplayLevels(string value)
    {
        var digits = Digits(value, true);
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var result) ? Math.Min(result, 9) : 9;
    }

    private ReadOnlySpan<char> Digits(string value, bool positive)
        => Digits(value, positive, context);

    private static ReadOnlySpan<char> Digits(string value, bool positive, ConversionContext context)
    {
        var digits = value.AsSpan().Trim();
        if (digits.StartsWith("+", StringComparison.Ordinal)) { digits = digits[1..]; }
        if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0 || positive && digits.IndexOfAnyExcept('0') < 0)
        {
            context.Invalid("A list integer attribute is invalid.");
        }
        return digits;
    }
}
