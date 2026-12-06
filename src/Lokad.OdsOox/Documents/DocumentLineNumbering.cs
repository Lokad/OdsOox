using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class DocumentLineNumbering(bool enabled, bool offsetOmitted, int increment, int? distance, bool restart,
    string? styleName, bool activeBuiltInCandidate, bool dormantCandidate)
{
    internal const string DormantBaseId = "LineNumberEligibleBase";
    internal const string DormantBaseName = "Line Number Eligible Base";
    private const string InactiveWarning = "Disabled line-number configuration has no inactive native parameter storage; line numbering remains disabled.";

    public bool Enabled => enabled && !offsetOmitted || DormantNormal is not null;
    public TextStyleDefinition? DormantNormal { get; private set; }
    public int Increment { get; } = increment;
    public int? Distance => distance is 0 ? 1 : distance;
    public bool Restart { get; } = restart;
    public string? StyleName { get; } = styleName;
    public WordRunFormat? Font { get; private set; }

    public void Prepare(TextStyles styles, bool writerBuiltInProfile, ConversionContext context)
    {
        var previous = context.Part; context.Part = "styles.xml";
        try
        {
            var style = styles.FindNamed(false, StyleName);
            if (enabled && offsetOmitted)
            {
                context.Unsupported("Enabled line numbering without an offset hides labels in Writer. Lossy conversion leaves line numbering off.");
            }
            else if (enabled && !offsetOmitted)
            {
                if (distance is 0)
                { context.Unsupported("Word treats a zero line-number offset as automatic. Lossy conversion uses the smallest positive offset of one twip."); }
                foreach (var definition in styles.Definitions)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (!definition.Key.Paragraph && string.Equals(definition.DisplayName, "Line Number", StringComparison.OrdinalIgnoreCase))
                    {
                        context.Unsupported("A source character style collides with the native line-number role; existing style formatting is retained instead of a separate line-number font.");
                        return;
                    }
                }
                var label = styles.TextDefault.Overlay(style is null ? WordStyleFormat.Empty.Run : styles.Format(style).Run)
                    .ForLabel("1", context);
                Font = writerBuiltInProfile && activeBuiltInCandidate
                    && style is { StylesDocument: true, Parent: null, Next: null, DisplayName: "Line numbering", FontAliases.Any: false }
                    && style.Patch == WordStyleFormat.Empty ? WithWriterParagraphDefaults(label, styles) : label;
            }
        }
        finally { context.Part = previous; }
    }

    public void PrepareDormant(TextStyles styles, bool simpleBody, bool writerBuiltInProfile, ConversionContext context)
    {
        if (!dormantCandidate) { return; }
        var previous = context.Part;
        context.Part = "styles.xml";
        try
        {
            if (simpleBody && DormantStyles(styles) is { } normal
                && styles.Default.Paragraph.SuppressLineNumbers is null
                && HasOnlyDormantStyleOverrides(styles, normal, context, out var hasWriterLineNumberStyle))
            {
                DormantNormal = normal;
                context.Unsupported("Line numbering uses an active section to keep its interval and distance while Normal suppresses the labels. Clear line-number suppression on Normal to resume numbering; Caption and Index remain excluded.");
                var label = styles.TextDefault.ForLabel("1", context);
                Font = writerBuiltInProfile && !hasWriterLineNumberStyle ? WithWriterParagraphDefaults(label, styles) : label;
            }
        }
        finally { context.Part = previous; }
    }

    private static WordRunFormat WithWriterParagraphDefaults(WordRunFormat label, TextStyles styles)
    {
        // The Writer built-in uses the paragraph document defaults, independently of Normal.
        var paragraph = styles.ParagraphSourceFont(null);
        if (paragraph is not { Font: not null, Size: { Relative: false } }) { return label; }
        var hasParagraphColor = paragraph.Color is not null || paragraph.AutomaticColor is not null;
        return label with
        {
            Font = paragraph.Font,
            Size = paragraph.Size,
            Color = hasParagraphColor ? paragraph.Color : label.Color,
            AutomaticColor = hasParagraphColor ? paragraph.AutomaticColor : label.AutomaticColor
        };
    }

    public bool UsesDormantBase(TextStyleDefinition style) => DormantNormal is not null
        && style.Key is { Paragraph: true, Scope: TextStyleScope.Named, Name: "Caption" or "Index" };

    private static TextStyleDefinition? DormantStyles(TextStyles styles)
    {
        var normal = styles.LookupNamed(true, WriterBodyTextStyle.StandardName);
        if (normal is null || normal.Parent is not null || styles.WordName(normal) != WriterBodyTextStyle.NormalName)
        { return null; }
        return ExplicitOptOut("Caption") && ExplicitOptOut("Index") ? normal : null;

        bool ExplicitOptOut(string role) => styles.LookupNamed(true, role) is { Patch.Paragraph.SuppressLineNumbers: true } style
            && style.Parent == normal.Key.Name && styles.WordName(style) == role;
    }

    private static bool HasOnlyDormantStyleOverrides(TextStyles styles, TextStyleDefinition normal, ConversionContext context,
        out bool hasWriterLineNumberStyle)
    {
        hasWriterLineNumberStyle = false;
        foreach (var style in styles.Definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var name = styles.WordName(style);
            if (name.Equals(DormantBaseName, StringComparison.OrdinalIgnoreCase)
                || name.Equals("Line Number", StringComparison.OrdinalIgnoreCase)) { return false; }
            if (!style.Key.Paragraph)
            {
                hasWriterLineNumberStyle |= name.Equals("Line numbering", StringComparison.OrdinalIgnoreCase)
                    || style.Key.Name.Equals("Line_20_numbering", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (style == normal) { continue; }
            if (style.Key is { Scope: TextStyleScope.Named, Name: "Caption" or "Index" }) { continue; }
            if (style.Patch.Paragraph.SuppressLineNumbers is not null) { return false; }
            if (style.Parent != normal.Key.Name &&
                (style.Parent is null || styles.LookupNamed(true, style.Parent)?.Parent != normal.Key.Name
                 || style.Parent is "Caption" or "Index")) { return false; }
        }
        return normal.Patch.Paragraph.SuppressLineNumbers is null;
    }

    public static async Task<DocumentLineNumbering> ReadAsync(XmlPart xml, OdtStyleReader properties, TextStyles styles, bool writer, ConversionContext context)
    {
        const string text = OdfPackage.Text; const string style = OdtStyleReader.Style;
        var reader = xml.Reader;
        var enabled = Flag("number-lines", true); var restart = Flag("restart-on-page", false);
        var empty = Flag("count-empty-lines", true); var frames = Flag("count-in-text-boxes", false);
        var increment = 5;
        if (reader.GetAttribute("increment", text) is { } raw)
        {
            var value = NonNegativeInteger(raw, context);
            var validIncrement = int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out increment)
                && increment is >= 1 and <= 100;
            if (enabled && !validIncrement)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Line-number increments exceed the native Word range 1 through 100."); }
        }
        var offset = reader.GetAttribute("offset", text);
        var distance = offset is not null ? properties.Length(offset, 20, false) : null;
        if (enabled && distance > 31680)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The line-number distance exceeds the native Word 22-inch bound."); }
        var position = reader.GetAttribute("number-position", text)?.AsSpan().Trim(" \t\r\n").ToString() ?? "left";
        if (position is not ("left" or "right" or "inner" or "outer")) { context.Invalid("The line-number margin position is invalid."); }
        var format = reader.GetAttribute("num-format", style)?.AsSpan().Trim(" \t\r\n").ToString() ?? "1";
        var letterSync = reader.GetAttribute("num-letter-sync", style);
        if (letterSync is not null && !OdfLexical.TryBoolean(letterSync.AsSpan().Trim(" \t\r\n"), out _))
        { context.Invalid("The line-number letter synchronization flag is invalid."); }
        var name = reader.GetAttribute("style-name", text);
        if (name is { Length: 0 }) { context.Invalid("A line-number character style name is empty."); }
        var mappedAttributes = xml.CheckAttributes((text, "number-lines"), (text, "increment"), (text, "offset"), (text, "restart-on-page"),
            (text, "count-empty-lines"), (text, "count-in-text-boxes"), (text, "number-position"), (text, "style-name"),
            (style, "num-format"), (style, "num-letter-sync"));
        var supportedPolicy = empty && !frames && position == "left" && format == "1"
            && (letterSync is null || letterSync.AsSpan().Trim(" \\t\\r\\n") is "false" or "0");
        var activeBuiltIn = enabled && writer && supportedPolicy && mappedAttributes && reader.IsEmptyElement
            && name == "Line_20_numbering" && distance is > 0;
        var dormant = !enabled && context.AllowsLossy && writer && supportedPolicy && mappedAttributes
            && name is null && reader.IsEmptyElement && increment is >= 1 and <= 100
            && distance is > 0 and <= 31680 && DormantStyles(styles) is not null;
        if (!enabled)
        { context.Unsupported(InactiveWarning); }
        else if (enabled && offset is not null && !supportedPolicy)
        { context.Unsupported("This line-number counting, margin or numbering-format policy has no qualified native mapping; left decimal numbering of all body lines is retained."); }
        if (!reader.IsEmptyElement)
        {
            var depth = reader.Depth;
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
                if (reader.NodeType == XmlNodeType.Element)
                { context.Unsupported("Line-number separators or other configuration content have no native mapping and are omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in line-number configuration."); }
            }
        }
        return new(enabled, offset is null, increment, distance, restart, name, activeBuiltIn, dormant);

        bool Flag(string name, bool fallback)
        {
            var raw = reader.GetAttribute(name, text);
            if (raw is null) { return fallback; }
            if (!OdfLexical.TryBoolean(raw.AsSpan().Trim(" \t\r\n"), out var result)) { context.Invalid("A line-number configuration flag is invalid."); }
            return result;
        }
    }

    public static ReadOnlySpan<char> NonNegativeInteger(string value, ConversionContext context)
    {
        var token = value.AsSpan().Trim(" \t\r\n");
        var negative = !token.IsEmpty && token[0] == '-';
        if (!token.IsEmpty && token[0] is '+' or '-') { token = token[1..]; }
        if (token.IsEmpty || token.IndexOfAnyExceptInRange('0', '9') >= 0)
        { context.Invalid("A line-number value is not a nonnegative integer."); }
        if (negative && token.IndexOfAnyExcept('0') >= 0) { context.Invalid("A line-number value is negative."); }
        return token;
    }
}
