using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record TemporalStyle(string DateInstruction, string TimeInstruction, WordRunFormat Run, bool Mapped);

// Word pictures are compiled once per scoped ODF data style. Complete field displays
// are never stored here. The owner also admits builder/copy overlap before allocation.
internal sealed class DocumentTemporalStyles(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    public const string Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private readonly IMemoryReservation retained = context.Reserve(budget, 0);
    private readonly Dictionary<(TextStyleScope Scope, string Name), TemporalStyle> definitions = [];
    private long bytes;

    public TemporalStyle? Find(string? name, bool stylesDocument)
    {
        if (name is null) { return null; }
        if (definitions.TryGetValue((stylesDocument ? TextStyleScope.StylesAutomatic : TextStyleScope.ContentAutomatic, name), out var style)
            || definitions.TryGetValue((TextStyleScope.Named, name), out style)) { return style; }
        context.Invalid("A temporal field references a missing data style in its document scope."); return null;
    }

    public async Task ReadAsync(XmlPart xml, TextStyleScope scope)
    {
        var name = xml.Reader.GetAttribute("name", OdtStyleReader.Style);
        if (string.IsNullOrEmpty(name)) { context.Invalid("A temporal data style requires a name."); }
        var time = xml.Reader.LocalName == "time-style";
        using var scratch = context.Reserve(budget, 65536);
        var tokens = new List<(string Code, bool Hour)>();
        var characters = 0L; var mapped = true; var amPm = false; var component = false;
        string? language = xml.Reader.GetAttribute("rfc-language-tag", Number);
        var isoLanguage = xml.Reader.GetAttribute("language", Number); var country = xml.Reader.GetAttribute("country", Number); var script = xml.Reader.GetAttribute("script", Number);
        if (language is null && isoLanguage is not null)
        { language = isoLanguage + (script is null ? "" : "-" + script) + (country is null ? "" : "-" + country); }
        else if (language is null && (country is not null || script is not null)) { Unsupported("A temporal locale requires its language; the cached display is retained."); }
        if (language is not null && !Language(language)) { context.Invalid("A temporal data style has an invalid language tag."); }
        if (xml.Reader.GetAttribute("format-source", Number) is { } source)
        {
            if (source is not ("fixed" or "language")) { context.Invalid("A temporal format source must be fixed or language."); }
            if (source == "language") { Unsupported("Language-selected date/time ordering has no qualified mapping; the cached display is retained."); }
        }
        if (xml.Reader.GetAttribute("automatic-order", Number) is { } order && Boolean(order)) { Unsupported("Automatic date ordering has no qualified mapping; the cached display is retained."); }
        if (xml.Reader.GetAttribute("truncate-on-overflow", Number) is { } truncate && !Boolean(truncate)) { Unsupported("Elapsed field-time pictures have no qualified mapping; the cached display is retained."); }
        if (xml.Reader.GetAttribute("volatile", OdtStyleReader.Style) is { } volatileValue) { Boolean(volatileValue); }
        CheckAttributes((OdtStyleReader.Style, "name"), (OdtStyleReader.Style, "volatile"), (Number, "language"), (Number, "country"), (Number, "script"), (Number, "rfc-language-tag"),
            (Number, "format-source"), (Number, "automatic-order"), (Number, "truncate-on-overflow"));
        var run = new WordRunFormat { Language = language };
        var textProperties = false; var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Is(Number, "text"))
                {
                    CheckAttributes(); var literal = new StringBuilder();
                    if (!xml.Reader.IsEmptyElement)
                    {
                        var textDepth = xml.Reader.Depth;
                        while (await xml.ReadAsync().ConfigureAwait(false))
                        {
                            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == textDepth) { break; }
                            if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("Temporal picture literals permit character data only."); }
                            int count;
                            while (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace
                                && (count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                            { AdmitScratch(characters + literal.Length + count); literal.Append(xml.TextChunk(count)); }
                        }
                    }
                    var text = literal.ToString();
                    // ECMA-376 17.16.4.1 quotes literal text with apostrophes, but
                    // specifies no escape for a literal apostrophe within that text.
                    if (text.Contains('\'')) { Unsupported("Apostrophes in temporal picture literals have no qualified mapping; the cached display is retained."); }
                    Add("'" + text + "'", false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.NamespaceURI == Number)
                {
                    var field = xml.Reader.LocalName;
                    var longStyle = xml.Reader.GetAttribute("style", Number) switch { null or "short" => false, "long" => true, _ => InvalidStyle() };
                    var textual = xml.Reader.GetAttribute("textual", Number) is { } value && Boolean(value);
                    if (xml.Reader.GetAttribute("calendar", Number) is { } calendar && calendar is not ("" or "gregorian")) { Unsupported("This temporal calendar has no qualified native mapping; the cached display is retained."); }
                    if (field == "seconds" && xml.Reader.GetAttribute("decimal-places", Number) is { } decimals)
                    {
                        var digits = decimals.AsSpan().Trim();
                        if (!digits.IsEmpty && digits[0] == '+') { digits = digits[1..]; }
                        if (digits.IsEmpty || digits.IndexOfAnyExcept("0123456789") >= 0) { context.Invalid("Temporal fractional-second precision must be a nonnegative integer."); }
                        if (digits.IndexOfAnyExcept('0') >= 0) { Unsupported("Fractional field-second pictures have no qualified native mapping; the cached display is retained."); }
                    }
                    if (time && field is not ("hours" or "minutes" or "seconds" or "am-pm")) { context.Invalid("A time data style contains a date component."); }
                    var code = field switch
                    {
                        "year" => longStyle ? "yyyy" : "yy", "month" => textual ? longStyle ? "MMMM" : "MMM" : longStyle ? "MM" : "M",
                        "day" => longStyle ? "dd" : "d", "day-of-week" => longStyle ? "dddd" : "ddd",
                        "hours" => longStyle ? "HH" : "H", "minutes" => longStyle ? "mm" : "m", "seconds" => longStyle ? "ss" : "s", "am-pm" => "AM/PM", _ => null
                    };
                    if (code is null) { Unsupported("This temporal picture component has no qualified native mapping; the cached display is retained."); await xml.SkipElementAsync().ConfigureAwait(false); continue; }
                    if (field == "am-pm") { amPm = true; CheckAttributes(); }
                    else if (field == "month") { CheckAttributes((Number, "style"), (Number, "textual"), (Number, "calendar")); }
                    else if (field == "seconds") { CheckAttributes((Number, "style"), (Number, "decimal-places")); }
                    else if (field is "year" or "day" or "day-of-week") { CheckAttributes((Number, "style"), (Number, "calendar")); }
                    else { CheckAttributes((Number, "style")); }
                    component = true; Add(code, field == "hours"); await EmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Is(OdtStyleReader.Style, "text-properties"))
                {
                    if (textProperties) { context.Invalid("Temporal text properties are duplicated."); } textProperties = true;
                    if (xml.Reader.GetAttribute("color", OdtStyleReader.Fo) is { } color)
                    {
                        if (color.Length != 7 || color[0] != '#' || color.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0) { context.Invalid("A temporal text color is invalid."); }
                        run = run with { Color = color[1..].ToUpperInvariant() };
                    }
                    CheckAttributes((OdtStyleReader.Fo, "color")); await EmptyAsync(xml).ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element) { Unsupported("Conditional or other temporal style content has no qualified mapping; the cached display is retained."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Temporal data-style characters require a number:text element."); }
            }
        }
        if (mapped && !component) { context.Invalid("A temporal data style requires a date/time component."); }
        AdmitScratch(characters);
        var picture = new StringBuilder();
        foreach (var token in tokens)
        { context.CancellationToken.ThrowIfCancellationRequested(); picture.Append(token.Hour && amPm ? token.Code.ToLowerInvariant() : token.Code); }
        var escaped = picture.ToString().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        var next = checked(bytes + 8192 + name.Length * 8L + escaped.Length * 16L + (language?.Length ?? 0) * 8L);
        context.Grow(retained, Math.Max(65536, next));
        var result = new TemporalStyle("DATE \\@ \"" + escaped + "\" \\* MERGEFORMAT", "TIME \\@ \"" + escaped + "\" \\* MERGEFORMAT", run, mapped);
        if (!definitions.TryAdd((scope, name), result)) { context.Invalid("A temporal data-style name is duplicated in its scope."); } bytes = next;

        void Add(string code, bool hour)
        { AdmitScratch(characters + code.Length); tokens.Add((code, hour)); characters += code.Length; }
        void AdmitScratch(long length) => context.Grow(scratch, checked(65536 + length * 32 + (tokens.Count + 1L) * 1024));
        void Unsupported(string message) { context.Unsupported(message); mapped = false; }
        void CheckAttributes(params ReadOnlySpan<(string Namespace, string Name)> allowed)
        {
            if (xml.Reader.MoveToFirstAttribute())
            {
                do
                {
                    if (xml.Reader.NamespaceURI == "http://www.w3.org/2000/xmlns/") { continue; }
                    var accepted = false;
                    foreach (var (ns, attribute) in allowed)
                    { if (xml.Reader.NamespaceURI == ns && xml.Reader.LocalName == attribute) { accepted = true; break; } }
                    if (!accepted) { mapped = false; }
                } while (xml.Reader.MoveToNextAttribute());
                xml.Reader.MoveToElement();
            }
            xml.CheckAttributes(allowed);
        }
        bool InvalidStyle() { context.Invalid("A temporal component style must be short or long."); return false; }
    }

    private async Task EmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; } var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        { if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; } if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("This temporal component must be empty."); } }
    }
    internal static bool Boolean(string value, ConversionContext context)
    { value = value.Trim(); if (value is not ("true" or "false" or "1" or "0")) { context.Invalid("A temporal boolean is invalid."); } return value is "true" or "1"; }
    private bool Boolean(string value) => Boolean(value, context);
    private static bool Language(string value)
    {
        var span = value.AsSpan(); if (span.IsEmpty || span[0] == '-' || span[^1] == '-') { return false; }
        var first = true; var count = 0;
        foreach (var c in span)
        {
            if (c == '-') { if (count == 0) { return false; } count = 0; first = false; }
            else if (++count > 8 || (first ? !char.IsAsciiLetter(c) : !char.IsAsciiLetterOrDigit(c))) { return false; }
        }
        return true;
    }
    public void Dispose() => retained.Dispose();
}
