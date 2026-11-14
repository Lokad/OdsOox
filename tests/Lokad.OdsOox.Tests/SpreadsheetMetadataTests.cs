using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.MetadataTestPackages;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetMetadataTests(SpreadsheetMetadataFixture fixture) : IClassFixture<SpreadsheetMetadataFixture>
{
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Core = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private static readonly XNamespace Custom = "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
    private static readonly XNamespace Vt = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";

    [Fact]
    public void AuthoredMetadataAndAllOriginalCellsMatchIndependentIntent()
    {
        Inspect(fixture.CopyOutput(), path =>
        {
            AssertIntent(path, true);
            using var zip = ZipFile.OpenRead(path);
            var property = SpreadsheetConversionTests.ReadXml(zip, "docProps/custom.xml").Descendants(Custom + "property")
                .Single(p => (string?)p.Attribute("name") == "Amount");
            Assert.Equal("+1.2345678901234567", property.Element(Vt + "r8")?.Value);
        });
    }

    [Theory]
    [InlineData("authors")]
    [InlineData("timestamp")]
    [InlineData("precision")]
    [InlineData("statistic")]
    [InlineData("statistic-type")]
    [InlineData("custom-name")]
    [InlineData("live-property")]
    public void ValidSchemaCannotHideChangedPropertiesOrLiveBindings(string mutation)
    {
        using var bytes = new MemoryStream();
        bytes.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var part = mutation is "authors" or "timestamp" or "live-property" ? "docProps/core.xml" : "docProps/custom.xml";
            var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            if (mutation == "authors")
            {
                xml.Root?.Element(Dc + "creator")?.SetValue("Bob Last");
                xml.Root?.Element(Core + "lastModifiedBy")?.SetValue("Alice Initial");
            }
            else if (mutation == "timestamp") { xml.Descendants(XName.Get("created", "http://purl.org/dc/terms/")).Single().Value = "2001-02-03T04:05:06.123456788Z"; }
            else if (mutation == "precision") { xml.Descendants(Vt + "r8").Single().Name = Vt + "r4"; }
            else if (mutation == "statistic") { xml.Descendants(Custom + "property").Single(p => (string?)p.Attribute("name") == "ODF Cell Count").Elements().Single().Value = "9007199254740992"; }
            else if (mutation == "statistic-type") { xml.Descendants(Custom + "property").Single(p => (string?)p.Attribute("name") == "ODF Cell Count").Elements().Single().Name = Vt + "r8"; }
            else if (mutation == "custom-name") { xml.Descendants(Custom + "property").Single(p => (string?)p.Attribute("name") == "Deadline").SetAttributeValue("name", "Changed"); }
            else
            {
                xml.Root?.Element(Dc + "title")?.SetValue("Wrong live property part");
                part = "docProps/live.xml";
                MoveCore(zip, part);
            }
            Write(zip, part, xml);
        }
        Inspect(bytes.ToArray(), path => AssertIntent(path, false));
    }

    [Fact]
    public void EquivalentPropertyPartLocationsAndRelationshipIdsKeepIntent()
    {
        using var bytes = new MemoryStream();
        bytes.Write(fixture.CopyOutput());
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var core = SpreadsheetConversionTests.ReadXml(zip, "docProps/core.xml");
            MoveCore(zip, "docProps/live.xml");
            Write(zip, "docProps/live.xml", core);
        }
        Inspect(bytes.ToArray(), path => AssertIntent(path, true));
    }

    [Fact]
    public async Task TitleOnlyMetadataDoesNotInventOtherProperties()
    {
        using var input = Source("<dc:title>Title</dc:title>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("Title", SpreadsheetConversionTests.ReadXml(zip, "docProps/core.xml").Root?.Element(Dc + "title")?.Value);
        Assert.Null(zip.GetEntry("docProps/app.xml"));
        Assert.Null(zip.GetEntry("docProps/custom.xml"));
    }

    [Theory]
    [InlineData("<meta:user-defined meta:name=\"X\" meta:value-type=\"boolean\">invalid</meta:user-defined>")]
    [InlineData("<meta:user-defined meta:name=\"X\" meta:value-type=\"date\">2023-02-29</meta:user-defined>")]
    [InlineData("<meta:document-statistic meta:cell-count=\"-1\"/>")]
    [InlineData("<meta:document-statistic meta:row-count=\"1.5\"/>")]
    [InlineData("<dc:title>nested<dc:title/></dc:title>")]
    public async Task MalformedMetadataFailsAndRefunds(string metadata)
    {
        using var input = Source(metadata);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task UnknownPropertiesNeedLossPermissionAndKeepKnownContent()
    {
        using var input = Source("<dc:title>Title</dc:title><meta:unsupported>omitted</meta:unsupported>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("meta.xml", error.Diagnostic.Part);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.All(sink.Diagnostics, diagnostic => Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity));
        Assert.NotEmpty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("Title", SpreadsheetConversionTests.ReadXml(zip, "docProps/core.xml").Root?.Element(Dc + "title")?.Value);
        Assert.Equal("Keep", string.Concat(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(SpreadsheetPrintTests.S + "t").Select(t => t.Value)));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("18446744073709551615")]
    public async Task AdditionalStatisticsPreserveUnsignedNativeBounds(string count)
    {
        using var input = Source("<meta:document-statistic meta:cell-count=\"" + count + "\"/>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(count, SpreadsheetConversionTests.ReadXml(zip, "docProps/custom.xml").Descendants(Vt + "ui8").Single().Value);
    }

    [Fact]
    public async Task UnrepresentableStatisticsAreDiagnosedWithoutClamping()
    {
        using var input = Source("<meta:document-statistic meta:cell-count=\"18446744073709551616\"/>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(zip.GetEntry("docProps/custom.xml"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task RepeatedStatisticsRequireLossPermissionAndKeepTheFirstValue()
    {
        using var input = Source("<meta:document-statistic meta:cell-count=\"17\"/><meta:document-statistic meta:cell-count=\"29\"/>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics);
        Assert.All(sink.Diagnostics, diagnostic => Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("17", SpreadsheetConversionTests.ReadXml(zip, "docProps/custom.xml").Descendants(Vt + "ui8").Single().Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MetadataRefundsEveryAdmissionFailureAndCancellation(bool cancel)
    {
        using var source = fixture.OpenInput();
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, cancel, 16 * 1024 * 1024);
    }

    [Fact]
    public async Task MetadataStaysOwnedUntilOutstandingPartIoFinishes()
    {
        using var input = Source("<meta:user-defined meta:name=\"Large\">" + new string('x', 100000) + "</meta:user-defined>");
        using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "docProps/custom.xml");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var operation = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var held = budget.Current;
        Assert.True(held > 1500000);
        cancellation.Cancel();
        Assert.False(operation.IsCompleted);
        Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, budget.Current);
        Assert.False(output.Disposed);
        Assert.True(input.CanRead);
    }

    [Fact]
    public async Task MetadataPartRequiresXmlMediaType()
    {
        using var input = Source("<dc:title>Title</dc:title>");
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var manifest = SpreadsheetConversionTests.ReadXml(zip, "META-INF/manifest.xml");
            XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            manifest.Root?.Elements().Single(e => (string?)e.Attribute(m + "full-path") == "meta.xml")
                .SetAttributeValue(m + "media-type", "application/octet-stream");
            Write(zip, "META-INF/manifest.xml", manifest);
        }
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    internal static MemoryStream Source(string metadata)
    {
        using var original = SpreadsheetConversionTests.Package(
            "<table:table table:name=\"Sheet\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\"><text:p>Keep</text:p></table:table-cell></table:table-row></table:table>");
        var input = new MemoryStream();
        original.CopyTo(input);
        try { return WithMetadata(input, metadata); }
        catch { input.Dispose(); throw; }
    }

    private static void AssertIntent(string path, bool matches)
    {
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/expectations.json");
        var errors = ContentExpectations.Check(path, expected, "spreadsheet-metadata");
        Assert.True(matches == (errors.Count == 0), string.Join(Environment.NewLine, errors));
        Assert.Empty(ContentExpectations.Check(path, expected, "spreadsheet-metadata-other"));
    }

    private static void Inspect(byte[] bytes, Action<string> verify)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            File.WriteAllBytes(path, bytes);
            Assert.Empty(TargetValidation.Validate(path));
            verify(path);
        }
        finally { File.Delete(path); }
    }

    private static void MoveCore(ZipArchive zip, string part)
    {
        var relationships = SpreadsheetConversionTests.ReadXml(zip, "_rels/.rels");
        var core = relationships.Root?.Elements().Single(r => (string?)r.Attribute("Type") == "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties");
        core?.SetAttributeValue("Target", part);
        core?.SetAttributeValue("Id", "MovedCore");
        Write(zip, "_rels/.rels", relationships);
        var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
        types.Root?.Add(new XElement(types.Root.Name.Namespace + "Override", new XAttribute("PartName", "/" + part),
            new XAttribute("ContentType", "application/vnd.openxmlformats-package.core-properties+xml")));
        Write(zip, "[Content_Types].xml", types);
    }

    private static void Write(ZipArchive zip, string part, XDocument xml)
    {
        zip.GetEntry(part)?.Delete();
        using var stream = zip.CreateEntry(part).Open();
        using var writer = XmlWriter.Create(stream, new() { NewLineHandling = NewLineHandling.Entitize });
        xml.Save(writer);
    }
}

public sealed class SpreadsheetMetadataFixture : IAsyncLifetime
{
    private byte[] input = [];
    private byte[] output = [];
    public MemoryStream OpenInput() => new(input, false);
    public byte[] CopyOutput() => output.ToArray();

    public async Task InitializeAsync()
    {
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ods");
        try
        {
            FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures/features/metadata.ods.xml"), source);
            input = await File.ReadAllBytesAsync(source);
        }
        finally { File.Delete(source); }
        using var stream = OpenInput();
        using var result = await SpreadsheetFormulaTests.Convert(stream);
        output = result.ToArray();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
