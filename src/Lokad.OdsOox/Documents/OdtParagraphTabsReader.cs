using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal enum ParagraphPropertyScope { Style, ParagraphStyle, WriterNamedParagraphStyle, DefaultParagraph, DefaultCell, DefaultGraphic }

internal sealed class OdtParagraphTabsReader(TextStyles styles, ConversionContext context)
{
    private const string Style = OdtStyleReader.Style;

    public void ReadDefaults(XmlPart xml, ParagraphPropertyScope scope, OdtStyleReader properties)
    {
        if (xml.Reader.GetAttribute("tab-stop-distance", Style) is { } distance)
        {
            var token = ReadDistance(distance);
            // ODF evaluates this property only in a default style.
            if (scope == ParagraphPropertyScope.DefaultParagraph)
            {
                if (properties.Length(token.ToString(), 20, false) is { } units)
                {
                    if (units == 0 && token[..^2].IndexOfAnyExcept("-+0.") >= 0)
                    { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The positive default tab interval rounds below one native unit."); }
                    styles.SetDefaultTabStop(units);
                }
            }
            else if (scope == ParagraphPropertyScope.DefaultCell)
            { context.Unsupported("A cell-family default tab interval has no separate native document interval; the paragraph default is retained."); }
        }
        if (xml.Reader.GetAttribute("relative-tab-stop-position", OdfPackage.Text) is { } relative)
        {
            var token = relative.AsSpan().Trim(" \t\r\n");
            if (token is not ("true" or "false")) { context.Invalid("The default paragraph tab origin is invalid."); }
            // Unlike the interval, this attribute is evaluated only for paragraph defaults.
            if (scope == ParagraphPropertyScope.DefaultParagraph) { styles.SetRelativeTabs(token is "true"); }
        }
    }

    public bool IsZeroDistance(string distance) => ReadDistance(distance)[..^2].IndexOfAnyExcept("-+0.") < 0;

    private ReadOnlySpan<char> ReadDistance(string distance)
    {
        var token = distance.AsSpan().Trim(" \t\r\n");
        if (token.Length < 3 || OdfLexical.LengthUnit(token) == OdfLengthUnit.Unknown && !token.EndsWith("px", StringComparison.Ordinal)
            || OdfLexical.SignedDecimal(token[..^2], context.CancellationToken) != DecimalSyntax.Valid
            || token[0] == '-' && token[..^2].IndexOfAnyExcept("-0.") >= 0)
        { context.Invalid("The default tab-stop distance is not a non-negative physical length."); }
        return token;
    }

    public async Task<IReadOnlyList<WordTabStop>> ReadAsync(XmlPart xml, OdtStyleReader properties)
    {
        xml.CheckAttributes();
        var result = new List<WordTabStop>(); var positions = new Dictionary<int, WordTabStop>();
        if (xml.Reader.IsEmptyElement) { return result; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Is(Style, "tab-stop"))
            {
                var tab = ReadStop(xml, properties);
                await properties.ReadEmptyAsync(xml).ConfigureAwait(false);
                if (tab is not { } stop) { continue; }
                if (positions.TryGetValue(stop.Position, out var prior))
                {
                    if (prior != stop)
                    { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Different tab-stop policies collapse to one native position."); }
                    continue;
                }
                // The style owner covers the retained list plus dictionary/growth overlap.
                styles.AdmitTabStorage(); positions.Add(stop.Position, stop); result.Add(stop);
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { context.Unsupported("This tab-stop collection child has no preservation mapping."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a tab-stop collection."); }
        }
        context.CancellationToken.ThrowIfCancellationRequested();
        result.Sort(static (first, second) => first.Position.CompareTo(second.Position));
        context.CancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    private WordTabStop? ReadStop(XmlPart xml, OdtStyleReader properties)
    {
        var position = xml.Reader.GetAttribute("position", Style);
        if (position is null) { context.Invalid("A tab stop requires a physical position."); }
        var alignment = Token("type") ?? "left";
        if (alignment is not ("left" or "center" or "right" or "char")) { context.Invalid("A tab-stop alignment is invalid."); }
        var delimiter = xml.Reader.GetAttribute("char", Style);
        if (delimiter is not null) { Character(delimiter); }
        var pattern = Token("leader-style") ?? "none";
        if (pattern is not ("none" or "solid" or "dotted" or "dash" or "long-dash" or "dot-dash" or "dot-dot-dash" or "wave"))
        { context.Invalid("A tab-stop leader style is invalid."); }
        var type = Token("leader-type") ?? "single";
        if (type is not ("none" or "single" or "double")) { context.Invalid("A tab-stop leader type is invalid."); }
        var text = xml.Reader.GetAttribute("leader-text", Style);
        if (text is not null) { Character(text); }
        var leader = "none";
        if (text is not null)
        {
            leader = text switch { " " => "none", "." => "dot", "-" => "hyphen", "_" => "underscore", "·" => "middleDot", _ => "none" };
            if (leader == "none" && text != " ") { context.Unsupported("This textual tab leader has no native character; its leader is omitted."); }
        }
        else if (type != "none")
        {
            leader = pattern switch { "solid" => "underscore", "dotted" => "dot", "dash" or "long-dash" => "hyphen", _ => "none" };
            if (pattern is "long-dash" or "dot-dash" or "dot-dot-dash" or "wave")
            { context.Unsupported("This tab leader line pattern has no exact native leader; the available single-pattern leader is retained."); }
            if (type == "double" && pattern != "none") { context.Unsupported("Double tab leader lines have no native counterpart; a single leader is retained."); }
        }
        if (Token("leader-color") is { } color && color != "font-color")
        { context.Unsupported("A separate tab leader color has no native counterpart; the text color is retained."); }
        if (Token("leader-width") is { } width && width is not ("auto" or "normal" or "medium"))
        { context.Unsupported("A separate tab leader width has no native counterpart; the native leader width is retained."); }
        xml.CheckAttributes((Style, "position"), (Style, "type"), (Style, "char"), (Style, "leader-style"),
            (Style, "leader-type"), (Style, "leader-text"), (Style, "leader-color"), (Style, "leader-width"));
        var token = position.AsSpan().Trim(" \t\r\n");
        if (token.Length < 3 || OdfLexical.LengthUnit(token) == OdfLengthUnit.Unknown && !token.EndsWith("px", StringComparison.Ordinal)
            || OdfLexical.SignedDecimal(token[..^2], context.CancellationToken) != DecimalSyntax.Valid)
        { context.Invalid("A tab-stop position is not a physical length."); }
        return properties.Length(token.ToString(), 20, true) is { } units
            ? new(units, alignment == "char" ? "decimal" : alignment, leader, alignment == "char" ? delimiter : null) : null;

        string? Token(string name) => xml.Reader.GetAttribute(name, Style)?.Trim(' ', '\t', '\r', '\n');
        void Character(string value)
        { if (value.Length == 0 || !Rune.TryGetRuneAt(value, 0, out var rune) || rune.Utf16SequenceLength != value.Length) { context.Invalid("A tab-stop character is not one Unicode scalar."); } }
    }
}
