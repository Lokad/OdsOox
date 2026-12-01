using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class DocumentLineNumbering(bool enabled, bool offsetOmitted, int increment, int? distance, bool restart, string? styleName)
{
    public bool Enabled => enabled && !offsetOmitted;
    public int Increment { get; } = increment;
    public int? Distance => distance is 0 ? 1 : distance;
    public bool Restart { get; } = restart;
    public string? StyleName { get; } = styleName;
    public WordRunFormat? Font { get; private set; }

    public void Prepare(TextStyles styles, ConversionContext context)
    {
        var previous = context.Part; context.Part = "styles.xml";
        try
        {
            var style = styles.FindNamed(false, StyleName);
            if (enabled && offsetOmitted)
            {
                context.Unsupported("Enabled line numbering without an offset hides labels in Writer. Lossy conversion leaves line numbering off.");
            }
            else if (Enabled)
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
                Font = styles.TextDefault.Overlay(style is null ? WordStyleFormat.Empty.Run : styles.Format(style).Run).ForLabel("1", context);
            }
        }
        finally { context.Part = previous; }
    }

    public static async Task<DocumentLineNumbering> ReadAsync(XmlPart xml, OdtStyleReader properties, ConversionContext context)
    {
        const string text = OdfPackage.Text; const string style = OdtStyleReader.Style;
        var reader = xml.Reader;
        var enabled = Flag("number-lines", true); var restart = Flag("restart-on-page", false);
        var empty = Flag("count-empty-lines", true); var frames = Flag("count-in-text-boxes", false);
        var increment = 5;
        if (reader.GetAttribute("increment", text) is { } raw)
        {
            var value = NonNegativeInteger(raw, context);
            if (enabled && (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out increment) || increment is < 1 or > 100))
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
        xml.CheckAttributes((text, "number-lines"), (text, "increment"), (text, "offset"), (text, "restart-on-page"),
            (text, "count-empty-lines"), (text, "count-in-text-boxes"), (text, "number-position"), (text, "style-name"),
            (style, "num-format"), (style, "num-letter-sync"));
        if (!enabled)
        {
            // Writer uses a different default distance when a configuration omits its offset.
            context.Unsupported("Disabled line-number configuration has no inactive native parameter storage; line numbering remains disabled.");
        }
        else if (offset is not null && (!empty || frames || position != "left" || format != "1" || letterSync is not null && letterSync.AsSpan().Trim(" \t\r\n") is "true" or "1"))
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
        return new(enabled, offset is null, increment, distance, restart, name);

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
