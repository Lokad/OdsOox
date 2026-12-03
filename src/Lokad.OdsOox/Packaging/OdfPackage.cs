using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdfPackage
{
    public const string SpreadsheetMime = "application/vnd.oasis.opendocument.spreadsheet";
    public const string TextMime = "application/vnd.oasis.opendocument.text";
    public const string ChartMime = "application/vnd.oasis.opendocument.chart";
    private const string FormulaMime = "application/vnd.oasis.opendocument.formula";
    public const string ThumbnailPath = "Thumbnails/thumbnail.png";
    public const string Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    public const string Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    public const string Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    public const string LibreOfficeExtension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private const string Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
    private readonly Stream input;
    private readonly Dictionary<string, EntryIdentity> identities;
    private readonly ConversionContext context;
    private readonly IMemoryBudget budget;
    private readonly string mime;
    private int unreadCharts;
    private int unreadEquations;
    // Companion references are covered by the admitted package index.
    private List<(string Part, bool Metadata)>? chartCompanions;
    private Dictionary<string, Dictionary<string, ChartDashDefinition>>? chartDashes;
    private IMemoryReservation? chartDashReservation;
    private long chartDashBytes;

    private OdfPackage(Stream input, Dictionary<string, EntryIdentity> identities,
        string mime, ConversionContext context, IMemoryBudget budget)
    {
        this.input = input;
        this.identities = identities;
        this.context = context;
        this.budget = budget;
        this.mime = mime;
        Rdf = new(mime == SpreadsheetMime);
    }

    public static async Task<OdfPackage> OpenAsync(Stream input, string mime, IMemoryBudget budget, ConversionContext context)
    {
        var identities = await ReadDirectoryAsync(input, budget, context).ConfigureAwait(false);
        var package = new OdfPackage(input, identities, mime, context, budget);
        await package.ValidateMimetypeAsync().ConfigureAwait(false);
        await package.ValidateManifestAsync().ConfigureAwait(false);
        return package;
    }

    public bool Contains(string part) => identities.ContainsKey(part);
    public bool IsChartPart(string part) => identities.TryGetValue(part, out var entry) && entry.Media == ChartMime;
    public bool HasUnreadCharts => unreadCharts != 0;
    public bool IsEquationPart(string part) => identities.TryGetValue(part, out var entry) && entry.Media == FormulaMime;
    public bool IsDeclaredXml(string part) => identities.TryGetValue(part, out var entry) && entry.XmlDeclaration;
    public bool HasEquationParts { get; private set; }
    public long PartLength(string part) => identities[part].Length;
    public PackageRdf Rdf { get; }
    public IEnumerable<(string Name, string Media)> Images => identities.Values
        .Where(entry => entry.Media is "image/png" or "image/jpeg" or "image/svg+xml").Select(entry => (entry.Name, entry.Media ?? ""));
    public IEnumerable<string> Fonts => identities.Values.Where(entry => entry.Media == "font/sfnt").Select(entry => entry.Name);

    public ValueTask<Stream> OpenPartAsync(string part) => OpenPartAsync(part, context);

    private ValueTask<Stream> OpenPartAsync(string part, ConversionContext readContext)
    {
        readContext.Part = part;
        if (!identities.TryGetValue(part, out var identity))
        {
            readContext.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "A required package part is missing.");
        }
        readContext.CancellationToken.ThrowIfCancellationRequested();
        input.Position = identity.DataOffset;
        Stream stream = new EntrySlice(input, identity.CompressedLength);
        if (identity.Method == 8) { stream = new DeflateStream(stream, CompressionMode.Decompress, false); }
        return ValueTask.FromResult<Stream>(new CheckedEntryStream(stream, identity, readContext));
    }

    // The outer XML reader is suspended until the nested reader has finished all I/O.
    public Task<T> ReadNestedPartAsync<T>(string part, Func<XmlPart, Task<T>> read)
        => ReadNestedPartAsync(part, context, read);

    public async Task<T> ReadNestedPartAsync<T>(string part, ConversionContext readContext, Func<XmlPart, Task<T>> read)
    {
        var position = input.Position;
        var outerPart = readContext.Part;
        try
        {
            await using var stream = await OpenPartAsync(part, readContext).ConfigureAwait(false);
            await using var xml = new XmlPart(stream, budget, readContext);
            return await read(xml).ConfigureAwait(false);
        }
        finally
        {
            input.Position = position;
            readContext.Part = outerPart;
        }
    }

    public void MarkChartRead(string part)
    {
        var entry = identities[part];
        if (entry.ChartRead) { return; }
        identities[part] = entry with { ChartRead = true };
        unreadCharts--;
    }

    public void CheckUnreadCharts()
    {
        if (unreadCharts == 0) { return; }
        foreach (var entry in identities.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (entry.Media != ChartMime || entry.ChartRead) { continue; }
            context.Part = entry.Name;
            context.Unsupported("An unreferenced embedded chart is omitted.");
        }
    }

    public void MarkEquationRead(string part)
    {
        var entry = identities[part];
        if (entry.EquationRead) { return; }
        identities[part] = entry with { EquationRead = true };
        unreadEquations--;
    }

    public void CheckUnreadEquations()
    {
        if (unreadEquations == 0) { return; }
        foreach (var entry in identities.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (entry.Media != FormulaMime || entry.EquationRead) { continue; }
            context.Part = entry.Name;
            context.Unsupported("An embedded formula outside the supported text flow is omitted.");
        }
    }

    public async Task CheckChartCompanionsAsync(DocumentProperties properties)
    {
        if (chartCompanions is null) { return; }
        var workbookGenerator = properties.Generator;
        foreach (var (part, metadata) in chartCompanions)
        {
            await using var stream = await OpenPartAsync(part).ConfigureAwait(false);
            await using var xml = new XmlPart(stream, budget, context);
            if (metadata) { await DocumentProperties.CheckChartMetadataAsync(xml, workbookGenerator, context).ConfigureAwait(false); }
            else { await CheckChartStylesAsync(xml, part).ConfigureAwait(false); }
        }
    }

    public ChartStrokeDash FindChartDash(string part, string name, string? lineCap)
    {
        if (chartDashes is null || !chartDashes.TryGetValue(part, out var styles)
            || !styles.TryGetValue(name, out var definition) || definition.Dash == default) { return default; }
        var dash = definition.Dash;
        // DrawingML includes round caps in custom dash lengths. A 99% shift also keeps
        // Calc from reading the shortest compensated dash as its default one-width dash.
        const int roundCap = 99000;
        return lineCap switch
        {
            "round" when dash.Space > 2 * roundCap && dash.FirstLength <= int.MaxValue - roundCap
                && dash.SecondLength <= int.MaxValue - roundCap => dash with
                {
                    FirstLength = dash.FirstLength + roundCap,
                    SecondLength = dash.SecondCount == 0 ? 0 : dash.SecondLength + roundCap,
                    Space = dash.Space - roundCap,
                    Cap = ChartDashCap.Round
                },
            "square" => dash with { Cap = ChartDashCap.Square },
            _ when !definition.Rounded => dash,
            _ => default
        };
    }

    private async Task CheckChartStylesAsync(XmlPart xml, string part)
    {
        var root = false;
        var section = 0;
        Dictionary<string, ChartDashDefinition>? dashes = null;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element && !root)
            {
                if (!xml.Is(Office, "document-styles")) { context.Invalid("The embedded chart styles root is invalid."); }
                root = true;
                CheckVersion(reader.GetAttribute("version", Office), context);
                xml.CheckAttributes((Office, "version"));
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                var next = reader.Depth == 1 && reader.NamespaceURI == Office ? reader.LocalName switch
                {
                    "font-face-decls" => 1,
                    "styles" => 2,
                    "automatic-styles" => 3,
                    "master-styles" => 4,
                    _ => 0
                } : 0;
                if (next == 0)
                {
                    if (section == 2 && reader.Depth == 2 && xml.Is(Draw, "stroke-dash"))
                    {
                        ReadChartDash();
                    }
                    else { xml.Unsupported("This embedded chart style content has no native mapping and is omitted."); }
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    continue;
                }
                if (next <= section) { context.Invalid("Embedded chart style sections are duplicated or out of order."); }
                section = next;
                xml.CheckAttributes();
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            { context.Invalid("Unexpected text in the embedded chart styles part."); }
        }
        if (!root) { context.Invalid("The embedded chart styles root is missing."); }

        void ReadChartDash()
        {
            var reader = xml.Reader;
            var name = reader.GetAttribute("name", Draw);
            var dash = ParseChartDash(xml);
            if (dash != default)
            {
                xml.Unsupported("A named chart dash preset cannot retain shared editing in XLSX. Its dash pattern is retained on supported lines in lossy mode.");
            }
            else { xml.Unsupported("This embedded chart style content has no native mapping and is omitted."); }
            if (string.IsNullOrWhiteSpace(name)) { return; }
            if (dashes?.ContainsKey(name) == true)
            {
                // Inconsistent declarations cannot select a native dash by name.
                dashes[name] = default;
                return;
            }
            chartDashBytes = checked(chartDashBytes + 160 + name.Length * 2L + (dashes is null ? 384 + part.Length * 2L : 0));
            if (chartDashReservation is null) { chartDashReservation = context.Reserve(budget, chartDashBytes); }
            else { context.Grow(chartDashReservation, chartDashBytes); }
            if (dashes is null)
            {
                dashes = new(StringComparer.Ordinal);
                (chartDashes ??= new(StringComparer.Ordinal)).Add(part[..^"styles.xml".Length] + "content.xml", dashes);
            }
            dashes.Add(name, dash);
        }
    }

    private readonly record struct ChartDashDefinition(ChartStrokeDash Dash, bool Rounded);

    private static ChartDashDefinition ParseChartDash(XmlPart xml)
    {
        var reader = xml.Reader;
        var shape = reader.GetAttribute("style", Draw);
        if (!reader.IsEmptyElement || string.IsNullOrWhiteSpace(reader.GetAttribute("name", Draw))
            || shape is not ("rect" or "round")) { return default; }
        if (!ReadSegment("dots1", "dots1-length", out var firstCount, out var firstLength)
            || !ReadSegment("dots2", "dots2-length", out var secondCount, out var secondLength)
            || !ReadUnits(reader.GetAttribute("distance", Draw), out var space)
            || xml.FirstUnsupportedAttribute((Draw, "name"), (Draw, "style"), (Draw, "dots1"), (Draw, "dots1-length"),
                (Draw, "dots2"), (Draw, "dots2-length"), (Draw, "distance"), (Draw, "display-name")) is not null) { return default; }
        var rounded = shape == "round";
        if (firstCount == 0) { return secondCount == 1 ? new(new(secondLength, 1, 0, 0, space), rounded) : default; }
        if (secondCount == 0 && firstCount != 1) { return default; }
        return new(new(firstLength, firstCount, secondLength, secondCount, space), rounded);

        bool ReadSegment(string countName, string lengthName, out int count, out int length)
        {
            var repeats = reader.GetAttribute(countName, Draw);
            var units = reader.GetAttribute(lengthName, Draw);
            count = repeats switch { "1" => 1, "2" => 2, _ => 0 };
            length = 0;
            return count > 0 ? ReadUnits(units, out length) : repeats is null && units is null;
        }

        static bool ReadUnits(string? text, out int encoded)
        {
            encoded = 0;
            var number = text.AsSpan().Trim(" \t\r\n");
            if (number.IsEmpty || number[^1] != '%'
                || !int.TryParse(number[..^1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
                || value <= 0 || value > int.MaxValue / 1000) { return false; }
            encoded = value * 1000;
            return true;
        }
    }

    private async Task ValidateMimetypeAsync()
    {
        if (!identities.TryGetValue("mimetype", out var identity) || identity.Offset != 0
            || identity.Method != 0 || identity.Length != mime.Length)
        {
            context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage, "Expected the uncompressed document mimetype as the first ZIP entry.");
        }
        await using var stream = await OpenPartAsync("mimetype").ConfigureAwait(false);
        var bytes = new byte[mime.Length + 1];
        var count = 0;
        int read;
        while ((read = await stream.ReadAsync(bytes.AsMemory(count), context.CancellationToken).ConfigureAwait(false)) != 0)
        {
            count += read;
            if (count == bytes.Length) { break; }
        }
        if (count != mime.Length || !bytes.AsSpan(0, count).SequenceEqual(Encoding.UTF8.GetBytes(mime)))
        {
            context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage, "The package mimetype does not match the requested document family.");
        }
    }

    private async Task<HashSet<string>> ReadManifestAsync()
    {
        await using var stream = await OpenPartAsync("META-INF/manifest.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var rootSeen = false;
        var packageSeen = false;
        var declared = new HashSet<string>(StringComparer.Ordinal);
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.NodeType == XmlNodeType.Element && !rootSeen)
            {
                if (!xml.Is(Manifest, "manifest")) { context.Invalid("The ODF manifest root is invalid."); }
                rootSeen = true;
                CheckVersion(reader.GetAttribute("version", Manifest), context);
                xml.CheckAttributes((Manifest, "version"));
            }
            else if (xml.Is(Manifest, "file-entry") && reader.Depth == 1)
            {
                var name = reader.GetAttribute("full-path", Manifest);
                var media = reader.GetAttribute("media-type", Manifest);
                if (name is null || media is null)
                {
                    context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "The manifest has a missing or duplicate identity.");
                }
                xml.CheckAttributes((Manifest, "full-path"), (Manifest, "media-type"), (Manifest, "version"));
                if (name == "/")
                {
                    packageSeen = true;
                    if (media != mime) { context.Invalid("The manifest document media type disagrees with the mimetype."); }
                }
                else if (media == ChartMime && name.EndsWith('/') && IsCanonicalPath(name))
                {
                    var content = name + "content.xml";
                    if (!identities.TryGetValue(content, out var chart))
                    { context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "The embedded chart content part is missing."); }
                    if (mime == SpreadsheetMime)
                    {
                        identities[content] = chart with { Media = ChartMime };
                        unreadCharts++;
                    }
                    else
                    {
                        context.Unsupported("The editable Writer chart and its refresh behavior have no native mapping. Lossy conversion retains any supported preview.");
                    }
                }
                else if (mime == TextMime && media == FormulaMime && name.EndsWith('/') && IsCanonicalPath(name))
                {
                    var content = name + "content.xml";
                    if (!identities.TryGetValue(content, out var formula))
                    { context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "The embedded formula content part is missing."); }
                    identities[content] = formula with { Media = FormulaMime };
                    HasEquationParts = true;
                    unreadEquations++;
                }
                else if (identities.TryGetValue(name, out var identity))
                {
                    // Retain the already admitted ZIP identity, not arbitrary manifest strings.
                    name = identity.Name;
                    if (mime == SpreadsheetMime && (identity.Media == ChartMime || media == "text/xml"
                        && (name.EndsWith("/content.xml", StringComparison.Ordinal) || name.EndsWith("/meta.xml", StringComparison.Ordinal)
                            || name.EndsWith("/styles.xml", StringComparison.Ordinal))))
                    {
                        identities[name] = identity with { XmlDeclaration = media == "text/xml" };
                    }
                    else if (mime == TextMime && (name.EndsWith("/content.xml", StringComparison.Ordinal)
                        || name.EndsWith("/settings.xml", StringComparison.Ordinal)))
                    {
                        // The declaration can precede or follow the formula directory.
                        identities[name] = identity with { XmlDeclaration = media == "text/xml" };
                    }
                    else if (media is "image/png" or "image/jpeg" or "image/svg+xml")
                    {
                        // Retain only recognized MIME constants within the admitted ZIP index.
                        identities[name] = identity with { Media = media switch
                        { "image/png" => "image/png", "image/jpeg" => "image/jpeg", _ => "image/svg+xml" } };
                    }
                    else if (mime == TextMime && media is "font/ttf" or "font/otf" or "font/sfnt"
                        or "application/x-font-ttf" or "application/vnd.ms-opentype" or "application/font-sfnt")
                    { identities[name] = identity with { Media = "font/sfnt" }; }
                }
                else if (name.EndsWith('/') && IsCanonicalPath(name))
                {
                    context.Unsupported("An embedded-document directory declaration is not supported.");
                    await xml.SkipElementAsync().ConfigureAwait(false);
                    continue;
                }
                else
                {
                    context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "The manifest refers to a missing package part.");
                }
                if (!declared.Add(name))
                {
                    context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "The manifest has a duplicate identity.");
                }
                if (name == "content.xml" && media != "text/xml") { context.Invalid("The content part must be declared as XML."); }
                if (name == "meta.xml" && media != "text/xml") { context.Invalid("The metadata part must be declared as XML."); }
                if (name == "manifest.rdf" && media != "application/rdf+xml") { context.Invalid("The RDF metadata manifest must be declared as application/rdf+xml."); }
                if (name == "settings.xml" && media != "text/xml") { context.Invalid("The settings part must be declared as XML."); }
                if (name == ThumbnailPath && media != "image/png") { context.Invalid("The package thumbnail must be declared as image/png."); }
            }
            else if (xml.Is(Manifest, "encryption-data"))
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.EncryptedPackage, "Encrypted OpenDocument packages are not supported.");
            }
            else if (reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("An ODF manifest feature is not supported.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            {
                context.Invalid("Unexpected text in the ODF manifest.");
            }
        }
        if (!rootSeen || !packageSeen || !declared.Contains("content.xml"))
        {
            context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "The manifest lacks the document or content identity.");
        }
        return declared;
    }

    private async Task ValidateManifestAsync()
    {
        var declared = await ReadManifestAsync().ConfigureAwait(false);
        foreach (var name in identities.Keys)
        {
            if (name is "mimetype" or "META-INF/manifest.xml" || name.EndsWith('/')) { continue; }
            if (!declared.Contains(name))
            {
                context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference, "A document part is absent from the manifest.");
            }
            if (identities[name] is { Media: ChartMime, XmlDeclaration: false })
            { context.Invalid("The embedded chart content part must be declared as XML."); }
            if (identities[name] is { Media: FormulaMime, XmlDeclaration: false })
            { context.Invalid("The embedded formula content part must be declared as XML."); }
            if (unreadCharts != 0 && (name.EndsWith("/meta.xml", StringComparison.Ordinal) || name.EndsWith("/styles.xml", StringComparison.Ordinal))
                && IsChartPart(name[..(name.LastIndexOf('/') + 1)] + "content.xml"))
            {
                context.Part = name;
                if (!identities[name].XmlDeclaration) { context.Invalid("An embedded chart companion part must be declared as XML."); }
                (chartCompanions ??= []).Add((name, name.EndsWith("/meta.xml", StringComparison.Ordinal)));
                continue;
            }
            if (name == "manifest.rdf")
            {
                await Rdf.ReadAsync(this, budget, context).ConfigureAwait(false);
                continue;
            }
            if (name is not ("content.xml" or "styles.xml" or "meta.xml" or "settings.xml") && identities[name].Media is null)
            {
                context.Part = name;
                context.Unsupported("This package part will not be preserved by the implemented profile.");
            }
        }
    }

    public static void CheckVersion(string? version, ConversionContext context)
    {
        if (version is not ("1.2" or "1.3" or "1.4"))
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.UnsupportedVersion, "Only ODF 1.2, 1.3 and 1.4 are supported.");
        }
    }

    private sealed record EntryIdentity(string Name, uint Length, uint CompressedLength, uint Crc,
        ushort Flags, ushort Method, uint Offset, long DataOffset)
    {
        public string? Media { get; init; }
        public bool XmlDeclaration { get; init; }
        public bool ChartRead { get; init; }
        public bool EquationRead { get; init; }
    }

    private static async Task<Dictionary<string, EntryIdentity>> ReadDirectoryAsync(Stream input, IMemoryBudget budget, ConversionContext context)
    {
        using var scratch = context.Reserve(budget, 192 * 1024);
        var length = input.Length;
        if (length < 22) { BadPackage(); }
        var tail = new byte[(int)Math.Min(length, 65557)];
        input.Position = length - tail.Length;
        await ReadExactlyAsync(input, tail).ConfigureAwait(false);
        var end = tail.Length - 22;
        while (end >= 0 && (U32(tail, end) != 0x06054b50 || end + 22 + U16(tail, end + 20) != tail.Length)) { end--; }
        if (end < 0) { BadPackage(); }
        var count = U16(tail, end + 10);
        var size = U32(tail, end + 12);
        var offset = U32(tail, end + 16);
        if (count == ushort.MaxValue || size == uint.MaxValue || offset == uint.MaxValue)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.UnsupportedInput, "ZIP64 input is not supported by this profile.");
        }
        if (U16(tail, end + 4) != 0 || U16(tail, end + 6) != 0 || U16(tail, end + 8) != count
            || (long)offset + size != length - tail.Length + end) { BadPackage(); }
        // Admit the full retained central-directory/index working set before it is materialized.
        // The estimate includes names, the entry index, manifest identities, sorting
        // scratch and old/new capacity overlap. It is not an input or processed-byte quota.
        _ = context.Reserve(budget, checked(size * 8L + count * 512L + 4096));
        var identities = new Dictionary<string, EntryIdentity>(count, StringComparer.Ordinal);
        var header = new byte[46];
        var nameBytes = new byte[ushort.MaxValue];
        var utf8 = new UTF8Encoding(false, true);
        input.Position = offset;
        for (var index = 0; index < count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await ReadExactlyAsync(input, header).ConfigureAwait(false);
            if (U32(header, 0) != 0x02014b50) { BadPackage(); }
            var nameLength = U16(header, 28);
            await ReadExactlyAsync(input, nameBytes.AsMemory(0, nameLength)).ConfigureAwait(false);
            string name;
            try { name = utf8.GetString(nameBytes, 0, nameLength); }
            catch (DecoderFallbackException) { BadPackage(); throw; }
            if (!IsCanonicalPath(name)) { BadPackage(); }
            var flags = U16(header, 8);
            var method = U16(header, 10);
            if ((flags & 1) != 0)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.EncryptedPackage, "Encrypted ZIP entries are not supported.");
            }
            if (method is not (0 or 8))
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.UnsupportedInput, "The ZIP compression method is not supported.");
            }
            var entry = new EntryIdentity(name, U32(header, 24), U32(header, 20), U32(header, 16), flags, method, U32(header, 42), 0);
            if (entry.Length == uint.MaxValue || entry.CompressedLength == uint.MaxValue || entry.Offset == uint.MaxValue)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.UnsupportedInput, "ZIP64 input is not supported by this profile.");
            }
            if (U16(header, 34) != 0 || !identities.TryAdd(name, entry)) { BadPackage(); }
            input.Seek(U16(header, 30) + U16(header, 32), SeekOrigin.Current);
            if (input.Position > (long)offset + size) { BadPackage(); }
        }
        if (input.Position != (long)offset + size) { BadPackage(); }
        long previousEnd = 0;
        foreach (var entry in identities.Values.OrderBy(e => e.Offset))
        {
            if (entry.Offset < previousEnd || (long)entry.Offset + 30 > offset) { BadPackage(); }
            input.Position = entry.Offset;
            await ReadExactlyAsync(input, header.AsMemory(0, 30)).ConfigureAwait(false);
            if (U32(header, 0) != 0x04034b50 || U16(header, 6) != entry.Flags || U16(header, 8) != entry.Method) { BadPackage(); }
            var nameLength = U16(header, 26);
            var extraLength = U16(header, 28);
            if (entry.Name == "mimetype" && extraLength != 0) { BadPackage(); }
            await ReadExactlyAsync(input, nameBytes.AsMemory(0, nameLength)).ConfigureAwait(false);
            if (!nameBytes.AsSpan(0, nameLength).SequenceEqual(utf8.GetBytes(entry.Name))) { BadPackage(); }
            if ((entry.Flags & 8) == 0 && (U32(header, 14) != entry.Crc || U32(header, 18) != entry.CompressedLength || U32(header, 22) != entry.Length)) { BadPackage(); }
            var dataOffset = checked((long)entry.Offset + 30 + nameLength + extraLength);
            previousEnd = checked(dataOffset + entry.CompressedLength);
            if (previousEnd > offset) { BadPackage(); }
            if ((entry.Flags & 8) != 0)
            {
                if (previousEnd + 12 > offset) { BadPackage(); }
                input.Position = previousEnd;
                await ReadExactlyAsync(input, header.AsMemory(0, 12)).ConfigureAwait(false);
                if (U32(header, 0) == entry.Crc && U32(header, 4) == entry.CompressedLength && U32(header, 8) == entry.Length)
                {
                    previousEnd += 12;
                }
                else if (U32(header, 0) == 0x08074b50 && previousEnd + 16 <= offset)
                {
                    await ReadExactlyAsync(input, header.AsMemory(12, 4)).ConfigureAwait(false);
                    if (U32(header, 4) != entry.Crc || U32(header, 8) != entry.CompressedLength || U32(header, 12) != entry.Length) { BadPackage(); }
                    previousEnd += 16;
                }
                else { BadPackage(); }
            }
            identities[entry.Name] = entry with { DataOffset = dataOffset };
        }
        return identities;

        void BadPackage() => context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage,
            "The ZIP directory, entry identity or local header is invalid.");

        async ValueTask ReadExactlyAsync(Stream stream, Memory<byte> buffer)
        {
            while (buffer.Length != 0)
            {
                var read = await stream.ReadAsync(buffer, context.CancellationToken).ConfigureAwait(false);
                if (read == 0) { BadPackage(); }
                buffer = buffer[read..];
            }
        }
    }

    private static bool IsCanonicalPath(string name)
    {
        if (name.Length == 0 || name[0] == '/' || name.Contains('\\') || name.Contains('\0')) { return false; }
        var segments = name.AsSpan();
        while (segments.Length != 0)
        {
            var separator = segments.IndexOf('/');
            var segment = separator < 0 ? segments : segments[..separator];
            if (segment.Length == 0 || segment.SequenceEqual(".") || segment.SequenceEqual("..")) { return false; }
            if (separator < 0) { break; }
            segments = segments[(separator + 1)..];
        }
        return true;
    }

    private static ushort U16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2));
    private static uint U32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));

    private sealed class CheckedEntryStream(Stream inner, EntryIdentity identity, ConversionContext context) : Stream
    {
        private uint crc = uint.MaxValue;
        private long length;
        private void Check(ReadOnlySpan<byte> bytes)
        {
            length = checked(length + bytes.Length);
            crc = ZipChecksum.Update(crc, bytes);
            if (length > identity.Length || bytes.Length == 0 && (length != identity.Length || ~crc != identity.Crc))
            {
                context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage, "A package entry has an invalid length or CRC checksum.");
            }
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            int read;
            try { read = inner.Read(buffer, offset, count); }
            catch (InvalidDataException) { context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage, "A compressed package entry is invalid."); throw; }
            if (count != 0) { Check(buffer.AsSpan(offset, read)); }
            return read;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            int read;
            try { read = await inner.ReadAsync(buffer, context.CancellationToken).ConfigureAwait(false); }
            catch (InvalidDataException) { context.Fail(ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage, "A compressed package entry is invalid."); throw; }
            if (buffer.Length != 0) { Check(buffer.Span[..read]); }
            return read;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
        public override ValueTask DisposeAsync() => inner.DisposeAsync();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
    }

    private sealed class EntrySlice(Stream input, long remaining) : Stream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
        {
            if (remaining == 0) { return 0; }
            var read = await input.ReadAsync(buffer[..(int)Math.Min(buffer.Length, remaining)], token).ConfigureAwait(false);
            remaining -= read;
            return read;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use asynchronous package reads.");
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
    }
}
