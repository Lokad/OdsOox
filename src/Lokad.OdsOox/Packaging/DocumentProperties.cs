using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed record DocumentProperty(string Part, string Namespace, string Name, string Type, string Value, bool Mapped);

// Metadata is retained under one conversion-local owner. Strings and compiled field
// instructions are admitted before materialization and remain owned through part I/O.
internal sealed class DocumentProperties(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    public const string Meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    public const string Dc = "http://purl.org/dc/elements/1.1/";
    public const string Terms = "http://purl.org/dc/terms/";
    public const string Core = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    public const string App = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    public const string Custom = "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
    public const string Variant = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";
    private const string OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private readonly IMemoryReservation retained = context.Reserve(budget, 0);
    private readonly List<DocumentProperty> values = [];
    private readonly Dictionary<string, DocumentProperty> custom = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> customNameCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> keywords = [];
    private readonly List<(string Name, string Value)> statistics = [];
    private readonly Dictionary<(string Prefix, TemporalStyle? Style), string> instructions = [];
    private readonly Dictionary<string, string> prefixes = new(StringComparer.Ordinal);
    private long bytes;
    private string? printedBy;
    public string? PrintedByPrefix { get; private set; }
    public string? Title => values.Find(property => property.Namespace == Dc && property.Name == "title")?.Value;
    public string? Generator => values.Find(property => property.Part == "app" && property.Name == "Application")?.Value;

    public IEnumerable<(string Name, string Root, string Namespace, string Relationship, string ContentType)> Parts
    {
        get
        {
            if (values.Any(p => p.Part == "core")) { yield return ("core", "coreProperties", Core, "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "application/vnd.openxmlformats-package.core-properties+xml"); }
            if (values.Any(p => p.Part == "app")) { yield return ("app", "Properties", App, OfficeRelationships + "/extended-properties", "application/vnd.openxmlformats-officedocument.extended-properties+xml"); }
            if (values.Any(p => p.Part == "custom")) { yield return ("custom", "Properties", Custom, OfficeRelationships + "/custom-properties", "application/vnd.openxmlformats-officedocument.custom-properties+xml"); }
        }
    }

    public async Task ReadAsync(OdfPackage package)
    {
        if (!package.Contains("meta.xml")) { return; }
        await using var stream = await package.OpenPartAsync("meta.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        await ReadMetadataAsync(xml, ReadPropertyAsync, context).ConfigureAwait(false);
        if (printedBy is not null)
        {
            var name = AuxiliaryName("ODF Printed By"); Admit(name.Length); values.Add(new("custom", Custom, name, "lpwstr", printedBy, true));
            PrintedByPrefix = CustomPrefix(name);
        }
        // Choose generated names after all authored properties, independently of input order.
        foreach (var (name, value) in statistics)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            Add(new("custom", Custom, AuxiliaryName(name), "ui8", value, true));
        }
    }

    public static async Task CheckChartMetadataAsync(XmlPart xml, string? workbookGenerator, ConversionContext context)
    {
        var generatorSeen = false;
        await ReadMetadataAsync(xml, ReadChartPropertyAsync, context).ConfigureAwait(false);

        async Task ReadChartPropertyAsync(XmlPart metadata)
        {
            if (!metadata.Is(Meta, "generator"))
            {
                metadata.Unsupported("This embedded chart metadata has no native mapping and is omitted.");
                await metadata.SkipElementAsync().ConfigureAwait(false);
                return;
            }
            metadata.CheckAttributes();
            var matches = workbookGenerator is not null && !generatorSeen;
            generatorSeen = true;
            var offset = 0;
            if (!metadata.Reader.IsEmptyElement)
            {
                while (await metadata.ReadAsync().ConfigureAwait(false))
                {
                    var node = metadata.Reader.NodeType;
                    if (node == XmlNodeType.EndElement) { break; }
                    if (node == XmlNodeType.Element) { context.Invalid("A metadata generator permits character data only."); }
                    if (node is not (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)) { continue; }
                    int count;
                    while (matches && (count = await metadata.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    {
                        var remaining = workbookGenerator.AsSpan(offset);
                        matches = remaining.StartsWith(metadata.TextChunk(count), StringComparison.Ordinal);
                        if (matches) { offset += count; }
                    }
                }
            }
            if (!matches || offset != workbookGenerator?.Length)
            { context.Unsupported("A chart generator can only be preserved as the same workbook application property."); }
        }
    }

    private static async Task ReadMetadataAsync(XmlPart xml, Func<XmlPart, Task> readProperty, ConversionContext context)
    {
        var root = false; var container = false;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.Element && !root)
            {
                if (!xml.Is(OdfPackage.Office, "document-meta")) { context.Invalid("The metadata XML root is invalid."); }
                root = true; OdfPackage.CheckVersion(xml.Reader.GetAttribute("version", OdfPackage.Office), context);
                xml.CheckAttributes((OdfPackage.Office, "version"));
            }
            else if (xml.Is(OdfPackage.Office, "meta") && xml.Reader.Depth == 1)
            {
                if (container) { context.Invalid("The metadata container is duplicated."); } container = true;
                xml.CheckAttributes(); var depth = xml.Reader.Depth;
                if (xml.Reader.IsEmptyElement) { continue; }
                while (await xml.ReadAsync().ConfigureAwait(false))
                {
                    if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                    if (xml.Reader.NodeType == XmlNodeType.Element) { await readProperty(xml).ConfigureAwait(false); }
                    else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Metadata text requires a property element."); }
                }
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { context.Unsupported("This metadata container has no preservation mapping."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside the metadata container."); }
        }
        if (!root) { context.Invalid("The metadata XML root is missing."); }
    }

    private async Task ReadPropertyAsync(XmlPart xml)
    {
        var ns = xml.Reader.NamespaceURI; var source = xml.Reader.LocalName;
        if (ns == Meta && source == "document-statistic") { ReadStatistics(xml); await EmptyAsync(xml).ConfigureAwait(false); return; }
        if (ns == Meta && source == "template")
        {
            context.Unsupported("The source template association and its update policy have no qualified native mapping. The saved styles are retained.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            return;
        }
        var target = (ns, source) switch
        {
            (Dc, "title" or "subject" or "description" or "language") => ("core", Dc, source, "string"),
            (Dc, "creator") => ("core", Core, "lastModifiedBy", "string"), (Dc, "date") => ("core", Terms, "modified", "dateTime"),
            (Meta, "initial-creator") => ("core", Dc, "creator", "string"), (Meta, "creation-date") => ("core", Terms, "created", "dateTime"),
            (Meta, "print-date") => ("core", Core, "lastPrinted", "dateTime"), (Meta, "editing-cycles") => ("core", Core, "revision", "integer"),
            (Meta, "keyword") => ("core", Core, "keywords", "string"), (Meta, "generator") => ("app", App, "Application", "string"),
            (Meta, "printed-by") => ("auxiliary", Custom, "printed-by", "string"),
            (Meta, "editing-duration") => ("app", App, "TotalTime", "duration"),
            (Meta, "user-defined") => ("custom", Custom, "", ""), _ => ("", "", "", "")
        };
        if (target.Item1.Length == 0)
        { context.Unsupported("This metadata property has no preservation mapping and is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); return; }
        var name = target.Item3; var type = target.Item4;
        if (target.Item1 == "custom")
        {
            name = xml.Reader.GetAttribute("name", Meta) ?? MissingName();
            type = xml.Reader.GetAttribute("value-type", Meta)?.Trim() ?? "string";
            xml.CheckAttributes((Meta, "name"), (Meta, "value-type"));
            if (custom.ContainsKey(name)) { context.Invalid("A user-defined metadata name is duplicated."); }
        }
        else { xml.CheckAttributes(); }
        using var scratch = context.Reserve(budget, 65536);
        var builder = new StringBuilder(); var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("A metadata property permits character data only."); }
                if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    int count;
                    while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                    { context.Grow(scratch, checked(65536 + (builder.Length + count) * 16L)); builder.Append(xml.TextChunk(count)); }
                }
            }
        }
        var value = builder.ToString(); var mapped = true;
        if (target.Item1 == "custom")
        {
            switch (type)
            {
                case "string": type = "lpwstr"; break;
                case "boolean": ValidateBoolean(value); value = value.Trim(); type = "bool"; break;
                case "float": if (!ValidDouble(value)) { context.Invalid("A custom numeric property has an invalid XML double value."); } value = value.Trim(); type = "r8"; break;
                case "date":
                    if (!TemporalFieldValues.Valid(value, false)) { context.Invalid("A custom date property has an invalid XML date/time value."); }
                    if (value.Contains('T')) { type = "filetime"; value = value.Trim(); }
                    else { Unmapped("Date-only custom metadata has no native variant date-only type; its literal value is retained as a diagnosed string."); }
                    break;
                case "time":
                    if (!TemporalFieldValues.Duration(value, context.CancellationToken, out _)) { context.Invalid("A custom duration property is invalid."); }
                    Unmapped("Custom duration metadata has no native variant duration type; its literal value is retained as a diagnosed string."); break;
                default: context.Invalid("The user-defined metadata value type is invalid."); break;
            }
        }
        else if (type == "dateTime")
        { if (!value.Contains('T') || !TemporalFieldValues.Valid(value, false)) { context.Invalid("A metadata timestamp must be an XML dateTime."); } value = value.Trim(); }
        else if (type == "integer")
        { if (!Nonnegative(value)) { context.Invalid("An editing-cycle count must be a nonnegative integer."); } value = value.Trim(); }
        else if (type == "duration")
        {
            if (!TemporalFieldValues.Duration(value, context.CancellationToken, out _)) { context.Invalid("The metadata editing duration is invalid."); }
            if (!TryMinutes(value, out var minutes))
            { context.Unsupported("The editing duration cannot be represented as whole native minutes and is omitted."); return; }
            value = minutes.ToString(CultureInfo.InvariantCulture); type = "integer";
        }
        if (target.Item1 == "auxiliary")
        {
            if (printedBy is not null) { context.Unsupported("Repeated printed-by metadata cannot be represented; the first value is retained."); }
            else { Admit(value.Length); printedBy = value; } return;
        }
        if (source == "keyword" && ns == Meta)
        {
            if (value.Length == 0 || value.Contains(';') || value.Contains(','))
            { context.Unsupported("This keyword cannot retain its individual boundary in the native delimited keyword property; its literal text is retained in the diagnosed list."); }
            Admit(value.Length); keywords.Add(value);
            if (keywords.Count == 1) { Add(new("core", Core, "keywords", "string", "", true)); }
            return;
        }
        if (target.Item1 != "custom" && values.Any(p => p.Part == target.Item1 && p.Name == name))
        { context.Unsupported("Repeated metadata cannot be represented by one native property; the first value is retained."); return; }
        var property = new DocumentProperty(target.Item1, target.Item2, name, type, value, mapped); Add(property);
        if (target.Item1 == "custom")
        { custom.Add(name, property); customNameCounts[name] = customNameCounts.TryGetValue(name, out var count) ? checked(count + 1) : 1; }
        return;
        void Unmapped(string message) { context.Unsupported(message); type = "lpwstr"; mapped = false; }
        string MissingName() { context.Invalid("A user-defined metadata property requires a name."); return ""; }
    }

    public DocumentProperty? FindCustom(string? name)
    {
        if (name is null) { context.Invalid("A user-defined field requires its metadata name."); }
        if (!custom.TryGetValue(name, out var value)) { context.Unsupported("The user-defined field has no metadata destination; its cached display is retained."); return null; }
        string[] reserved = ["AUTHOR", "BYTES", "CATEGORY", "CHARACTERS", "CHARACTERSWITHSPACES", "COMMENTS", "COMPANY", "CREATETIME", "HYPERLINKBASE", "KEYWORDS", "LASTPRINTED", "LASTSAVEDBY", "LASTSAVEDTIME", "LINES", "LINKSDIRTY", "MANAGER", "NAMEOFAPPLICATION", "ODSLINK", "PAGES", "PARAGRAPHS", "REVISIONNUMBER", "SECURITY", "SUBJECT", "TEMPLATE", "TITLE", "TOTALEDITINGTIME", "WORDS"];
        if (name.Length == 0 || reserved.Contains(name, StringComparer.OrdinalIgnoreCase) || customNameCounts[name] != 1)
        { context.Unsupported("This custom field name is ambiguous with native property lookup; its cached display is retained."); return null; }
        return value;
    }

    public string CustomPrefix(string name)
    {
        if (prefixes.TryGetValue(name, out var found)) { return found; }
        Admit(name.Length * 16L + 64);
        var result = "DOCPROPERTY \"" + name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        prefixes.Add(name, result); return result;
    }

    public string Instruction(string prefix, TemporalStyle? style)
    {
        if (instructions.TryGetValue((prefix, style), out var found)) { return found; }
        var length = prefix.Length + (long)(style?.DateInstruction.Length ?? 16);
        Admit(length * 8L);
        var result = style is null ? prefix + " \\* MERGEFORMAT" : string.Concat(prefix.AsSpan(), style.DateInstruction.AsSpan(4));
        instructions.Add((prefix, style), result); return result;
    }

    private void Add(DocumentProperty property) { Admit(property.Name.Length + (long)property.Value.Length); values.Add(property); }
    private void Admit(long characters) { bytes = checked(bytes + 8192 + characters * 8); context.Grow(retained, Math.Max(65536, bytes)); }

    private string AuxiliaryName(string basis)
    {
        Admit(basis.Length + 32L); var name = basis; var suffix = 1;
        while (values.Any(p => p.Part == "custom" && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        { context.CancellationToken.ThrowIfCancellationRequested(); name = basis + " " + (++suffix).ToString(CultureInfo.InvariantCulture); }
        return name;
    }

    private void ReadStatistics(XmlPart xml)
    {
        var allowed = new[] { "page-count", "word-count", "paragraph-count", "character-count", "non-whitespace-character-count" };
        foreach (var source in allowed)
        {
            if (xml.Reader.GetAttribute(source, Meta) is not { } value) { continue; }
            if (!Nonnegative(value)) { context.Invalid("A metadata statistic must be a nonnegative integer."); }
            var digits = value.AsSpan().Trim(); if (!digits.IsEmpty && digits[0] == '+') { digits = digits[1..]; }
            if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var count)) { context.Unsupported("A metadata statistic exceeds its native integer range and is omitted."); continue; }
            var name = source switch { "page-count" => "Pages", "word-count" => "Words", "paragraph-count" => "Paragraphs", "character-count" => "CharactersWithSpaces", _ => "Characters" };
            if (values.Any(p => p.Part == "app" && p.Name == name)) { context.Unsupported("Repeated statistics cannot be represented; the first value is retained."); continue; }
            Add(new("app", App, name, "integer", count.ToString(CultureInfo.InvariantCulture), true));
        }
        foreach (var (source, name) in new[]
        {
            ("table-count", "ODF Table Count"), ("draw-count", "ODF Drawing Count"), ("image-count", "ODF Image Count"),
            ("ole-object-count", "ODF OLE Object Count"), ("object-count", "ODF Object Count"), ("frame-count", "ODF Frame Count"),
            ("sentence-count", "ODF Sentence Count"), ("syllable-count", "ODF Syllable Count"),
            ("row-count", "ODF Row Count"), ("cell-count", "ODF Cell Count")
        })
        {
            if (xml.Reader.GetAttribute(source, Meta) is not { } value) { continue; }
            if (!Nonnegative(value)) { context.Invalid("A metadata statistic must be a nonnegative integer."); }
            if (!ulong.TryParse(value.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var count))
            {
                context.Unsupported("A metadata statistic exceeds its native unsigned integer range and is omitted.");
                continue;
            }
            if (statistics.Any(p => p.Name == name))
            {
                context.Unsupported("Repeated statistics cannot be represented; the first value is retained.");
                continue;
            }
            Admit(name.Length + 20);
            statistics.Add((name, count.ToString(CultureInfo.InvariantCulture)));
        }
        xml.CheckAttributes((Meta, "page-count"), (Meta, "word-count"), (Meta, "paragraph-count"),
            (Meta, "character-count"), (Meta, "non-whitespace-character-count"), (Meta, "table-count"),
            (Meta, "draw-count"), (Meta, "image-count"), (Meta, "ole-object-count"), (Meta, "object-count"),
            (Meta, "frame-count"), (Meta, "sentence-count"), (Meta, "syllable-count"), (Meta, "row-count"), (Meta, "cell-count"));
    }

    public async Task WriteAsync(XmlWriter writer, string part)
    {
        var info = Parts.Single(p => p.Name == part);
        await writer.WriteStartElementAsync(null, info.Root, info.Namespace).ConfigureAwait(false);
        if (part == "core")
        {
            await writer.WriteAttributeStringAsync("xmlns", "dcterms", null, Terms).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("xmlns", "xsi", null, "http://www.w3.org/2001/XMLSchema-instance").ConfigureAwait(false);
        }
        var id = 2;
        foreach (var property in values.Where(p => p.Part == part))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (part == "custom")
            {
                await writer.WriteStartElementAsync(null, "property", Custom).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "fmtid", null, "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}").ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "pid", null, (id++).ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                await writer.WriteAttributeStringAsync(null, "name", null, property.Name).ConfigureAwait(false);
                await writer.WriteStartElementAsync("vt", property.Type, Variant).ConfigureAwait(false);
            }
            else
            {
                var prefix = property.Namespace == Terms ? "dcterms" : property.Namespace == Dc ? "dc" : null;
                await writer.WriteStartElementAsync(prefix, property.Name, property.Namespace).ConfigureAwait(false);
                if (property.Namespace == Terms)
                { await writer.WriteAttributeStringAsync("xsi", "type", "http://www.w3.org/2001/XMLSchema-instance", "dcterms:W3CDTF").ConfigureAwait(false); }
            }
            if (part == "core" && property.Name == "keywords")
            {
                for (var i = 0; i < keywords.Count; i++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (i != 0) { await writer.WriteStringAsync("; ").ConfigureAwait(false); }
                    await writer.WriteStringAsync(keywords[i]).ConfigureAwait(false);
                }
            }
            else { await writer.WriteStringAsync(property.Value).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            if (part == "custom") { await writer.WriteEndElementAsync().ConfigureAwait(false); }
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    internal static bool Nonnegative(string value)
    { var span = value.AsSpan().Trim(); if (!span.IsEmpty && span[0] == '+') { span = span[1..]; } return !span.IsEmpty && span.IndexOfAnyExcept("0123456789") < 0; }
    internal static bool ValidDouble(string value)
    {
        var text = value.AsSpan().Trim(); if (text is "INF" or "-INF" or "NaN") { return true; }
        if (!text.IsEmpty && text[0] is '+' or '-') { text = text[1..]; }
        var split = text.IndexOfAny('e', 'E');
        if (split >= 0)
        {
            var exponent = text[(split + 1)..]; if (!exponent.IsEmpty && exponent[0] is '+' or '-') { exponent = exponent[1..]; }
            if (exponent.IsEmpty || exponent.IndexOfAnyExcept("0123456789") >= 0) { return false; } text = text[..split];
        }
        var dot = text.IndexOf('.');
        if (dot < 0) { return !text.IsEmpty && text.IndexOfAnyExcept("0123456789") < 0; }
        return text.Length > 1 && text[..dot].IndexOfAnyExcept("0123456789") < 0 && text[(dot + 1)..].IndexOfAnyExcept("0123456789") < 0;
    }
    private void ValidateBoolean(string value) => DocumentTemporalStyles.Boolean(value, context);
    private async Task EmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; } var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        { if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; } if (xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Metadata statistics must be empty."); } }
    }
    private static bool TryMinutes(string value, out int minutes)
    {
        minutes = 0; var text = value.AsSpan().Trim(); if (text.IsEmpty || text[0] != 'P') { return false; }
        var i = 1; var clock = false; long total = 0;
        while (i < text.Length)
        {
            if (text[i] == 'T') { clock = true; i++; continue; }
            var start = i; var countLength = text[i..].IndexOfAnyExcept("0123456789.");
            if (countLength < 0) { return false; } i += countLength;
            var number = text[start..i]; var unit = text[i++];
            if (number.IndexOfAnyExcept("0.") < 0) { continue; }
            var scale = (clock, unit) switch { (false, 'D') => 1440, (true, 'H') => 60, (true, 'M') => 1, _ => 0 };
            if (scale == 0 || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var count)) { return false; }
            total += (long)count * scale; if (total > int.MaxValue) { return false; }
        }
        minutes = (int)total; return true;
    }
    public void Dispose() => retained.Dispose();
}
