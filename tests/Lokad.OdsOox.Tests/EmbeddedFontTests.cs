using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class EmbeddedCffFixture : IAsyncLifetime
{
    public byte[] Source { get; private set; } = [];
    public byte[] Native { get; private set; } = [];
    public async Task InitializeAsync() => (Source, Native) = await FeatureFixtureSource.CreateAsync("embedded-fonts-cff.odt.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class EmbeddedSymbolFixture : IAsyncLifetime
{
    public byte[] Source { get; private set; } = [];
    public byte[] Native { get; private set; } = [];
    public async Task InitializeAsync() => (Source, Native) = await FeatureFixtureSource.CreateAsync("embedded-fonts-symbol.odt.xml");
    public Task DisposeAsync() => Task.CompletedTask;
}

public sealed class EmbeddedFontTests(EmbeddedFontIntentFixture fixture, EmbeddedCffFixture cff, EmbeddedSymbolFixture symbol) : IClassFixture<EmbeddedFontIntentFixture>, IClassFixture<EmbeddedCffFixture>, IClassFixture<EmbeddedSymbolFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W, Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0",
        Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", Link = "http://www.w3.org/1999/xlink", Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
    private const string Regular = "Fonts/OdsOoxFixture-Regular.ttf";
    private static string Expectations(bool cff) => Path.Combine(AppContext.BaseDirectory, "fixtures/features/embedded-fonts" + (cff ? "-cff" : "") + "-expectations.json");

    [Fact]
    public Task CffBytesAndLiveRunSelectionHaveIndependentIntent()
        => DocumentOutputAssertions.Inspect(cff.Native, path =>
        { foreach (var intent in new[] { "content", "fonts", "runs" }) { Assert.Empty(ContentExpectations.Check(path, Expectations(true), intent)); } });

    [Fact]
    public Task SymbolFontBytesAndOriginalPrivateUseCharactersHaveIndependentIntent()
        => DocumentOutputAssertions.Inspect(symbol.Native, path =>
        { foreach (var intent in new[] { "content", "fonts", "runs" }) { Assert.Empty(ContentExpectations.Check(path, Path.Combine(AppContext.BaseDirectory, "fixtures/features/embedded-fonts-symbol-expectations.json"), intent)); } });

    [Theory]
    [InlineData("descriptors")]
    [InlineData("hints")]
    [InlineData("inferred-family")]
    [InlineData("styles-source")]
    [InlineData("escaped-member")]
    [InlineData("embedding-disabled")]
    [InlineData("mime-alias")]
    [InlineData("identical-alternative")]
    [InlineData("family-alias")]
    public async Task EquivalentSourcesRetainFontsAndRuns(string variant)
    {
        using var input = Copy(fixture.Source);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var content = Read(zip, "content.xml");
            if (variant == "descriptors") { foreach (var f in content.Descendants(Style + "font-face")) { f.Attribute(Svg + "font-weight")?.Remove(); f.Attribute(Svg + "font-style")?.Remove(); } }
            else if (variant == "inferred-family") { foreach (var f in content.Descendants(Style + "font-face")) { f.Attribute(Svg + "font-family")?.Remove(); } }
            else if (variant == "family-alias") { foreach (var f in content.Descendants(Style + "font-face")) { f.SetAttributeValue(Svg + "font-family", "OdsOox Authored Alias"); } }
            else if (variant == "hints") { foreach (var f in content.Descendants(Style + "font-face")) { f.Attribute(Style + "font-family-generic")?.Remove(); f.Attribute(Style + "font-pitch")?.Remove(); } }
            else if (variant == "escaped-member") { content.Descendants(Svg + "font-face-uri").First().SetAttributeValue(Link + "href", "./Fonts/OdsOoxFixture-%52egular.ttf"); }
            else if (variant == "embedding-disabled")
            { var settings = Read(zip, "settings.xml"); settings.Descendants().Where(x => x.Name.LocalName == "config-item").First().SetValue("false"); Write(zip, "settings.xml", settings); }
            else if (variant == "mime-alias")
            { var manifest = Read(zip, "META-INF/manifest.xml"); foreach (var e in manifest.Descendants(Manifest + "file-entry").Where(e => (string?)e.Attribute(Manifest + "media-type") == "font/ttf")) { e.SetAttributeValue(Manifest + "media-type", "application/x-font-ttf"); } Write(zip, "META-INF/manifest.xml", manifest); }
            else if (variant == "identical-alternative")
            {
                var uri = content.Descendants(Svg + "font-face-uri").First(); var copy = new XElement(uri); copy.SetAttributeValue(Link + "href", "Fonts/copy.ttf"); uri.AddAfterSelf(copy);
                AddAsset(zip, "Fonts/copy.ttf", Asset(zip, Regular));
            }
            else
            {
                XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
                var faces = content.Root?.Element(office + "font-face-decls") ?? throw new InvalidDataException(); faces.Remove();
                Write(zip, "styles.xml", new XDocument(new XElement(office + "document-styles", new XAttribute(office + "version", "1.3"), faces)));
                Declare(zip, "styles.xml", "text/xml");
            }
            Write(zip, "content.xml", content);
        }
        var bytes = await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            if (variant != "family-alias") { foreach (var intent in new[] { "content", "fonts", "runs" }) { Assert.Empty(ContentExpectations.Check(path, Expectations(false), intent)); } return; }
            var expected = path + ".json";
            try
            {
                File.WriteAllText(expected, File.ReadAllText(Expectations(false)).Replace("OdsOox Fixture", "OdsOox Authored Alias", StringComparison.Ordinal));
                foreach (var intent in new[] { "content", "fonts", "runs" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
            }
            finally { File.Delete(expected); }
        });
    }

    [Theory]
    [InlineData("font")]
    [InlineData("bold")]
    [InlineData("italic")]
    public async Task RunCorruptionFailsRunIntentWithFontAssetsAndTextUnchanged(string property)
    {
        using var output = Copy(fixture.Native);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var main = Read(zip, "word/document.xml"); var run = main.Descendants(W + "r").First(x => x.Element(W + "t")?.Value == "A");
            var properties = run.Element(W + "rPr") ?? throw new InvalidDataException();
            if (property == "font") { properties.Element(W + "rFonts")?.SetAttributeValue(W + "ascii", "Missing font"); }
            else { var element = property == "bold" ? "b" : "i"; (properties.Element(W + element) ?? throw new InvalidDataException()).SetAttributeValue(W + "val", "1"); }
            Write(zip, "word/document.xml", main);
        }
        await DocumentOutputAssertions.Inspect(output.ToArray(), path =>
        { Assert.NotEmpty(ContentExpectations.Check(path, Expectations(false), "runs")); foreach (var intent in new[] { "content", "fonts" }) { Assert.Empty(ContentExpectations.Check(path, Expectations(false), intent)); } });
    }

    [Fact]
    public async Task UnusedFontFilesRemainInThePackageWithoutActiveFontBindings()
    {
        using var input = Copy(fixture.Source);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var content = Read(zip, "content.xml");
            foreach (var f in content.Descendants(Style + "font-face")) { f.RemoveNodes(); f.Attribute(Svg + "font-weight")?.Remove(); f.Attribute(Svg + "font-style")?.Remove(); }
            Write(zip, "content.xml", content);
        }
        var output = await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            using var empty = JsonDocument.Parse("[]"); Assert.Empty(EmbeddedFontExpectations.Check(path, empty.RootElement));
            foreach (var intent in new[] { "content", "runs" }) { Assert.Empty(ContentExpectations.Check(path, Expectations(false), intent)); }
            using var original = new ZipArchive(new MemoryStream(fixture.Source)); using var target = ZipFile.OpenRead(path); Assert.Equal(Hashes(original, "Fonts/"), Hashes(target, "word/fonts/"));
        });
    }

    [Theory]
    [InlineData("header")]
    [InlineData("empty")]
    [InlineData("truncated")]
    [InlineData("bounds")]
    [InlineData("alignment")]
    [InlineData("duplicate")]
    [InlineData("overlap")]
    [InlineData("table-checksum")]
    [InlineData("file-checksum")]
    [InlineData("missing-table")]
    [InlineData("head-magic")]
    [InlineData("style-flags")]
    [InlineData("name-bounds")]
    [InlineData("name-unicode")]
    [InlineData("cmap-bounds")]
    public async Task InvalidFontContainersFailUnderBothLossPolicies(string mutation)
    {
        using var input = Copy(fixture.Source);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var data = Asset(zip, Regular); var head = Table(data, "head"); var name = Table(data, "name");
            var repair = true;
            switch (mutation)
            {
                case "header": data[0] = 9; repair = false; break;
                case "empty": data = []; repair = false; break;
                case "truncated": data = data[..31]; repair = false; break;
                case "bounds": Put32(data, 20, uint.MaxValue); repair = false; break;
                case "alignment": Put32(data, 20, (uint)(Get32(data, 20) + 1)); repair = false; break;
                case "duplicate": data.AsSpan(12, 4).CopyTo(data.AsSpan(28, 4)); repair = false; break;
                case "overlap": Put32(data, 36, Get32(data, 20)); repair = false; break;
                case "table-checksum": data[Table(data, "glyf")] ^= 1; repair = false; break;
                case "file-checksum": data[head + 8] ^= 1; repair = false; break;
                case "missing-table": Encoding.ASCII.GetBytes("namm").CopyTo(data, Record(data, "name")); break;
                case "head-magic": data[head + 12] ^= 1; break;
                case "style-flags": data[head + 45] ^= 1; break;
                case "name-bounds": Put16(data, name + 6 + 10, ushort.MaxValue); break;
                case "name-unicode":
                    var record = Enumerable.Range(0, Get16(data, name + 2)).Select(i => name + 6 + i * 12).First(i => Get16(data, i) == 3 && Get16(data, i + 6) == 1);
                    Put16(data, name + Get16(data, name + 4) + Get16(data, record + 10), 0xd800); break;
                case "cmap-bounds": Put32(data, Table(data, "cmap") + 8, uint.MaxValue); break;
            }
            if (repair) { Repair(data); }
            Replace(zip, Regular, data);
        }
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Theory]
    [InlineData("https://unreachable.invalid/font.ttf", false)]
    [InlineData("../font.ttf", false)]
    [InlineData("Fonts/%2e%2e/font.ttf", false)]
    [InlineData("Fonts%2fsource.ttf", false)]
    [InlineData("Fonts/OdsOoxFixture-Regular.ttf#face", false)]
    [InlineData("Fonts/OdsOoxFixture-Regular.ttf?version=2", false)]
    [InlineData("Fonts/missing.ttf", true)]
    [InlineData("Fonts/bad%xx.ttf", true)]
    public async Task FontMemberReferencesUseTheSharedPackageBoundary(string href, bool invalid)
    {
        using var input = Copy(fixture.Source);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        { var xml = Read(zip, "content.xml"); xml.Descendants(Svg + "font-face-uri").First().SetAttributeValue(Link + "href", href); Write(zip, "content.xml", xml); }
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(invalid ? ConversionFailure.InvalidInput : ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (invalid) { await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.AllowLossy, sink)); }
        else { var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics); await DocumentOutputAssertions.Inspect(output, path => Assert.Empty(ContentExpectations.Check(path, Expectations(false), "content"))); }
    }

    [Theory]
    [InlineData("weight")]
    [InlineData("style")]
    public async Task ContradictoryDescriptorsRequireDiagnosedLossAndRetainOriginalFontFiles(string property)
    {
        using var input = Copy(fixture.Source);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        { var xml = Read(zip, "content.xml"); xml.Descendants(Style + "font-face").First().SetAttributeValue(Svg + "font-" + property, property switch { "family" => "Another family", "weight" => "bold", _ => "italic" }); Write(zip, "content.xml", xml); }
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); var bytes = await Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        { Assert.Empty(ContentExpectations.Check(path, Expectations(false), "content")); using var target = ZipFile.OpenRead(path); using var original = new ZipArchive(new MemoryStream(fixture.Source)); Assert.Equal(Hashes(original, "Fonts/"), Hashes(target, "word/fonts/")); });
    }

    [Theory]
    [InlineData("descriptor")]
    [InlineData("empty-sources")]
    [InlineData("missing-href")]
    [InlineData("missing-format")]
    [InlineData("format-content")]
    [InlineData("duplicate-sources")]
    public async Task MalformedSourceDeclarationsFailUnderBothLossPolicies(string mutation)
    {
        using var input = Copy(fixture.Source);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var content = Read(zip, "content.xml"); var face = content.Descendants(Style + "font-face").First();
            var sources = face.Element(Svg + "font-face-src") ?? throw new InvalidDataException();
            if (mutation == "descriptor") { face.SetAttributeValue(Svg + "font-weight", "heavy"); }
            else if (mutation == "empty-sources") { sources.RemoveNodes(); }
            else if (mutation == "missing-href") { sources.Descendants(Svg + "font-face-uri").First().Attribute(Link + "href")?.Remove(); }
            else if (mutation == "missing-format") { sources.Descendants(Svg + "font-face-format").First().Attribute(Svg + "string")?.Remove(); }
            else if (mutation == "format-content") { sources.Descendants(Svg + "font-face-format").First().SetValue("unexpected"); }
            else { sources.AddAfterSelf(new XElement(sources)); }
            Write(zip, "content.xml", content);
        }
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        { var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.InvalidInput, error.Failure); }
    }

    [Fact]
    public async Task CompetingFontVersionsKeepBothFilesAndRequireExplicitSelectionLoss()
    {
        using var input = Copy(fixture.Source);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var data = Asset(zip, Regular); data[Table(data, "head") + 35] ^= 1; Repair(data); AddAsset(zip, "Fonts/alternative.ttf", data);
            var content = Read(zip, "content.xml"); var uri = content.Descendants(Svg + "font-face-uri").First(); var alternative = new XElement(uri); alternative.SetAttributeValue(Link + "href", "Fonts/alternative.ttf"); uri.AddAfterSelf(alternative); Write(zip, "content.xml", content);
        }
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var sink = new SpreadsheetConversionTests.DiagnosticSink(); var bytes = await Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Contains("compete", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            foreach (var intent in new[] { "content", "fonts", "runs" }) { Assert.Empty(ContentExpectations.Check(path, Expectations(false), intent)); }
            input.Position = 0; using var original = new ZipArchive(input, ZipArchiveMode.Read, true); using var target = ZipFile.OpenRead(path); Assert.Equal(Hashes(original, "Fonts/"), Hashes(target, "word/fonts/"));
        });
    }

    [Fact]
    public Task EveryAdmissionAndCancellationRefundsFontStorageForReplay()
        => ConversionAdmissionAssertions.SweepAsync(fixture.Source, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);

    [Fact]
    public async Task LargeOpaqueFontTablesStreamWithBoundedAdmissionAndOriginalBytes()
    {
        using var input = Copy(fixture.Source);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var original = Asset(zip, Regular); var count = Get16(original, 4); var data = new byte[original.Length + 16 + 16 * 1024 * 1024];
            original.AsSpan(0, 12).CopyTo(data); Put16(data, 4, (ushort)(count + 1));
            var power = 1; var selector = 0; while (power * 2 <= count + 1) { power *= 2; selector++; }
            Put16(data, 6, (ushort)(power * 16)); Put16(data, 8, (ushort)selector); Put16(data, 10, (ushort)((count + 1) * 16 - power * 16));
            var records = Enumerable.Range(0, count).Select(i => original.AsSpan(12 + i * 16, 16).ToArray()).ToList();
            foreach (var record in records) { Put32(record, 8, Get32(record, 8) + 16); }
            var added = new byte[16]; Encoding.ASCII.GetBytes("ZZZZ").CopyTo(added, 0); Put32(added, 8, (uint)(original.Length + 16)); Put32(added, 12, 16 * 1024 * 1024); records.Add(added);
            foreach (var (record, i) in records.OrderBy(record => Get32(record, 0)).Select((record, i) => (record, i))) { record.CopyTo(data, 12 + i * 16); }
            original.AsSpan(12 + count * 16).CopyTo(data.AsSpan(12 + (count + 1) * 16)); Repair(data); Replace(zip, Regular, data);
        }
        using var baseline = new TrackingBudget(32 * 1024 * 1024); using var baselineSource = new MemoryStream(fixture.Source, false); using var baselineTarget = new MemoryStream();
        await TextDocumentConversionTests.Convert(baselineSource, baselineTarget, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        input.Position = 0; using var budget = new TrackingBudget(32 * 1024 * 1024); using var output = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.True(budget.Peak <= baseline.Peak + 65536); Assert.Equal(0, budget.Current);
        using var sourceZip = new ZipArchive(input, ZipArchiveMode.Read, true); using var targetZip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Hashes(sourceZip, "Fonts/"), Hashes(targetZip, "word/fonts/"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutstandingFontIoKeepsStorageUntilTheBorrowerCompletes(bool reading)
    {
        var offsets = Offsets(fixture.Source, Regular);
        using var source = new MemoryStream(fixture.Source, false); using var gatedRead = new ParsingGateStream(source, offsets.Payload);
        using var backing = new MemoryStream(); using var gatedWrite = new ZipPartGateStream(backing, "word/fonts/font0.ttf");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var entered = reading ? gatedRead.Entered : gatedWrite.Entered; var release = reading ? gatedRead.Release : gatedWrite.Release;
        var operation = TextDocumentConversionTests.Convert(reading ? gatedRead : source, reading ? backing : gatedWrite, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try { await entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); }
        finally { release.TrySetResult(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current);
        using var replay = new MemoryStream(fixture.Source, false); using var output = new MemoryStream();
        await TextDocumentConversionTests.Convert(replay, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(fixture.Native, output.ToArray()); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task FontMetadataAndCopyAreTheOnlyPayloadPassesAndCrcCorruptionFails()
    {
        using var counted = new ZipPartReadStream(fixture.Source, Regular); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        await TextDocumentConversionTests.Convert(counted, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(2, counted.PartReads);
        var corrupt = fixture.Source.ToArray(); var offsets = Offsets(corrupt, Regular); corrupt[offsets.Central + 16] ^= 1; corrupt[offsets.Local + 14] ^= 1;
        using var input = Copy(corrupt); var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionDiagnosticCode.InvalidPackage, error.Diagnostic.Code);
    }

    [Fact]
    public async Task FragmentedAsynchronousReadsRetainExactFontAndPackageBytes()
    {
        using var input = new FragmentedInput(new MemoryStream(fixture.Source, false));
        Assert.Equal(fixture.Native, await Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
    }

    private sealed class FragmentedInput(Stream inner) : AsyncOnlyStream(inner, true)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token)
            => base.ReadAsync(buffer[..Math.Min(3, buffer.Length)], token);
    }

    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, IConversionDiagnosticSink sink)
    {
        input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); Assert.False(budget.Disposed); }
    }
    private static MemoryStream Copy(byte[] bytes) { var output = new MemoryStream(); output.Write(bytes); output.Position = 0; return output; }
    private static XDocument Read(ZipArchive zip, string name) => TextDocumentConversionTests.Read(zip, name);
    private static void Write(ZipArchive zip, string name, XDocument xml) => EmbeddedFontIntentFixture.Write(zip, name, xml);
    private static byte[] Asset(ZipArchive zip, string name) { using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException()).Open(); using var memory = new MemoryStream(); stream.CopyTo(memory); return memory.ToArray(); }
    private static void Replace(ZipArchive zip, string name, byte[] bytes) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); stream.Write(bytes); }
    private static void Declare(ZipArchive zip, string name, string media) { var manifest = Read(zip, "META-INF/manifest.xml"); manifest.Root?.Add(new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", name), new XAttribute(Manifest + "media-type", media))); Write(zip, "META-INF/manifest.xml", manifest); }
    private static void AddAsset(ZipArchive zip, string name, byte[] bytes) { Replace(zip, name, bytes); Declare(zip, name, "font/ttf"); }
    private static string[] Hashes(ZipArchive zip, string prefix) => zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal)).Select(e => ConvertHash(Asset(zip, e.FullName))).Order(StringComparer.Ordinal).ToArray();
    private static string ConvertHash(byte[] bytes) => System.Convert.ToHexString(SHA256.HashData(bytes));
    private static ushort Get16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
    private static uint Get32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
    private static void Put16(byte[] data, int offset, ushort value) => BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), value);
    private static void Put32(byte[] data, int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset), value);
    private static int Record(byte[] data, string tag) => Enumerable.Range(0, Get16(data, 4)).Select(i => 12 + i * 16).Single(i => Encoding.ASCII.GetString(data, i, 4) == tag);
    private static int Table(byte[] data, string tag) => checked((int)Get32(data, Record(data, tag) + 8));
    private static uint Sum(ReadOnlySpan<byte> bytes) { uint sum = 0; for (var i = 0; i < bytes.Length; i++) { sum = unchecked(sum + ((uint)bytes[i] << (24 - i % 4 * 8))); } return sum; }
    private static void Repair(byte[] data)
    {
        var head = Table(data, "head"); Put32(data, head + 8, 0);
        for (var i = 0; i < Get16(data, 4); i++) { var record = 12 + i * 16; Put32(data, record + 4, Sum(data.AsSpan((int)Get32(data, record + 8), (int)Get32(data, record + 12)))); }
        Put32(data, head + 8, unchecked(0xb1b0afba - Sum(data)));
    }
    private static (int Central, int Local, int Payload) Offsets(byte[] source, string name)
    {
        var central = source.AsSpan().LastIndexOf(Encoding.UTF8.GetBytes(name)) - 46; Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(central)));
        var local = (int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(central + 42));
        return (central, local, local + 30 + BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(local + 26)) + BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(local + 28)));
    }
}
