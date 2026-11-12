using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConversionTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static string Fixtures => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Theory]
    [InlineData("empty")]
    [InlineData("typed")]
    [InlineData("merge")]
    [InlineData("whitespace")]
    [InlineData("date-style")]
    public async Task PublicConversionMeetsIndependentIntentAndSchemas(string fixture)
    {
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var input = File.OpenRead(Path.Combine(Fixtures, "input", fixture + ".ods"));
        using var output = new MemoryStream();
        var sink = new DiagnosticSink();
        await Convert(input, output, budget, sink, CancellationToken.None);
        Assert.True(input.CanRead);
        Assert.True(output.CanWrite);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        Assert.False(budget.Disposed);
        AssertChecksums(output.ToArray());
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-output-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, Path.Combine(Fixtures, "expectations.json"), fixture));
            var comparison = PackageComparison.Compare(Path.Combine(Fixtures, "reference", fixture + ".xlsx"), path);
            Assert.False(comparison.RawEqual);
            Assert.False(comparison.PayloadEqual);
            Assert.False(comparison.NormalizedEqual);
            Assert.NotEmpty(comparison.Differences);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task DataDescriptorInputPackagesAreValidatedAndConverted()
    {
        using var original = File.OpenRead(Path.Combine(Fixtures, "input", "typed.ods"));
        using var input = new MemoryStream();
        using (var source = new ZipArchive(original, ZipArchiveMode.Read, true))
        using (var destination = new ZipArchive(new ForwardOnlyWriter(input), ZipArchiveMode.Create, true))
        {
            foreach (var entry in source.Entries)
            {
                using var read = entry.Open();
                using var write = destination.CreateEntry(entry.FullName,
                    entry.FullName == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
                read.CopyTo(write);
            }
        }
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
        AssertChecksums(output.ToArray());
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task AsyncOnlyStreamsAndNonSeekableOutputUseTheSameBytes()
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(Fixtures, "input", "typed.ods"));
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var a = new MemoryStream();
        await Convert(new MemoryStream(bytes), a, budget, new DiagnosticSink(), CancellationToken.None);
        using var b = new MemoryStream();
        using var input = new AsyncOnlyStream(new MemoryStream(bytes), true);
        using var output = new AsyncOnlyStream(b, false);
        await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(a.ToArray(), b.ToArray());
        using var unbounded = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        using var c = new MemoryStream();
        await Convert(new MemoryStream(bytes), c, unbounded, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(a.ToArray(), c.ToArray());
        Assert.Equal(0, unbounded.LiveBytes);
        Assert.False(input.Disposed);
        Assert.False(output.Disposed);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task SparseRepeatedRowsAndTextArePreservedWithoutExpandingBlanks()
    {
        using var input = Package("""
            <table:table table:name="Sparse"><table:table-column table:number-columns-repeated="16384"/><table:table-row table:number-rows-repeated="1000000"><table:table-cell office:value-type="void" table:number-columns-repeated="16384"/></table:table-row>
            <table:table-row table:number-rows-repeated="2"><table:table-cell table:number-columns-repeated="2"/>
            <table:table-cell office:value-type="string" table:number-columns-repeated="2"><text:p><text:s/>a<text:s text:c="2"/>b<text:tab/><text:line-break/>_x0041_&#13;世界 🧮</text:p><text:p>end</text:p></table:table-cell>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = ReadXml(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal(2, sheet.Descendants(Main + "row").Count());
        var cells = sheet.Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "C1000001", "D1000001", "C1000002", "D1000002" }, cells.Select(c => (string?)c.Attribute("r")));
        // Raw CR in paragraph character data collapses to a space under ODF 6.1.2.
        Assert.All(cells, c => Assert.Equal(" a  b\t\n_x0041_ 世界 🧮\nend", XmlConvert.DecodeName(c.Descendants(Main + "t").Single().Value)));
        Assert.True(output.Length < 5000);
    }

    [Theory]
    [InlineData("formula")]
    public async Task StrictModeDiagnosesUnsupportedFeatures(string fixture)
    {
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var input = File.OpenRead(Path.Combine(Fixtures, "input", fixture + ".ods"));
        using var output = new MemoryStream();
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, error.Diagnostic.Code);
        Assert.Equal(ConversionDiagnosticSeverity.Error, error.Diagnostic.Severity);
        Assert.Contains(error.Diagnostic, sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task LossyModeRetainsTextAndFormulaCacheAndReportsTheLoss()
    {
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var input = File.OpenRead(Path.Combine(Fixtures, "input", "formula.ods"));
        using var output = new MemoryStream();
        var sink = new DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("Formula", diagnostic.Sheet);
        Assert.Equal("C1", diagnostic.Cell);
        Assert.Equal("content.xml", diagnostic.Part);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").Single(c => (string?)c.Attribute("r") == "C1");
        Assert.Equal("5", cell.Element(Main + "v")?.Value);
        Assert.Null(cell.Element(Main + "f"));
    }

    [Fact]
    public async Task EveryAdmissionCanRefuseAndTheSameRootCanBeReused()
    {
        using var baseline = new TrackingBudget(long.MaxValue);
        var document = string.Concat(Enumerable.Range(1, 10).Select(i => $"<table:table table:name=\"Sheet{i}\"><table:table-row><table:table-cell office:value-type=\"string\"><text:p>{new string('z', 20000)}</text:p></table:table-cell></table:table-row></table:table>"));
        using var initial = Package(document);
        var bytes = initial.ToArray();
        await Convert(new MemoryStream(bytes), new MemoryStream(), baseline, new DiagnosticSink(), CancellationToken.None);
        Assert.True(baseline.Admissions > 20);
        for (var request = 1; request <= baseline.Admissions; request++)
        {
            using var budget = new TrackingBudget(long.MaxValue) { RefuseAt = request };
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(new MemoryStream(bytes), new MemoryStream(), budget, new DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
            Assert.Equal(ConversionDiagnosticCode.MemoryRefused, error.Diagnostic.Code);
            Assert.Equal(0, budget.Current);
            Assert.False(budget.Disposed);
            budget.RefuseAt = int.MaxValue;
            await Convert(new MemoryStream(bytes), new MemoryStream(), budget, new DiagnosticSink(), CancellationToken.None);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationWaitsForOutstandingFinalizationWrites(bool cancel)
    {
        using var input = File.OpenRead(Path.Combine(Fixtures, "input", "typed.ods"));
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var bytes = new MemoryStream();
        using var output = new FinalizationGateStream(bytes);
        using var cancellation = new CancellationTokenSource();
        var task = Convert(input, output, budget, new DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        if (cancel) { cancellation.Cancel(); }
        Assert.False(task.IsCompleted);
        Assert.True(budget.Current > 0);
        output.Release.SetResult();
        if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task); }
        else { await task; }
        Assert.Equal(0, budget.Current);
        Assert.False(output.Disposed);
    }

    [Fact]
    public async Task CancellationWaitsForOutstandingParsingRead()
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(Fixtures, "input", "typed.ods"));
        var name = Encoding.UTF8.GetBytes("content.xml");
        var nameOffset = bytes.AsSpan().IndexOf(name);
        var dataOffset = nameOffset + name.Length + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(nameOffset - 2));
        using var input = new ParsingGateStream(new MemoryStream(bytes), dataOffset);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var task = Convert(input, new MemoryStream(), budget, new DiagnosticSink(), cancellation.Token);
        await input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        cancellation.Cancel();
        Assert.False(task.IsCompleted);
        Assert.True(budget.Current > 0);
        input.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(0, budget.Current);
        Assert.False(input.Disposed);
    }

    [Fact]
    public async Task ConcurrentConversionsShareOnlyTheBorrowedRootAndAreDeterministic()
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(Fixtures, "input", "typed.ods"));
        using var budget = new TrackingBudget(64 * 1024 * 1024);
        var outputs = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var input = new YieldingInputStream(new MemoryStream(bytes));
            using var output = new MemoryStream();
            await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
            return output.ToArray();
        }));
        Assert.All(outputs, bytes => Assert.Equal(outputs[0], bytes));
        Assert.True(budget.Peak >= 4 * 1024 * 1024);
        Assert.Equal(0, budget.Current);
    }

    internal static Task Convert(Stream input, Stream output, IMemoryBudget budget, IConversionDiagnosticSink sink, CancellationToken token)
        => SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, token);

    internal static MemoryStream Package(string tables)
    {
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-source-" + Guid.NewGuid().ToString("N") + ".xml");
        var output = path + ".ods";
        try
        {
            File.WriteAllText(path, "<office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" office:version=\"1.3\"><office:body><office:spreadsheet>" + tables + "</office:spreadsheet></office:body></office:document-content>");
            FixturePackaging.Create(path, output);
            return new MemoryStream(File.ReadAllBytes(output));
        }
        finally { File.Delete(path); File.Delete(output); }
    }

    internal static XDocument ReadXml(ZipArchive zip, string part)
    {
        using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing output part.")).Open();
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
    }

    internal sealed class DiagnosticSink : IConversionDiagnosticSink
    {
        public List<ConversionDiagnostic> Diagnostics { get; } = [];
        public void Report(ConversionDiagnostic diagnostic) => Diagnostics.Add(diagnostic);
    }

    private static void AssertChecksums(byte[] bytes)
    {
        using var expected = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        using (var destination = new ZipArchive(expected, ZipArchiveMode.Create, true))
        {
            foreach (var entry in source.Entries)
            {
                using var read = entry.Open();
                using var write = destination.CreateEntry(entry.FullName, CompressionLevel.NoCompression).Open();
                read.CopyTo(write);
            }
        }
        Assert.Equal(Crcs(expected.ToArray()), Crcs(bytes));

        static Dictionary<string, uint> Crcs(byte[] archive)
        {
            var end = archive.Length - 22;
            var position = (int)BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(end + 16));
            var count = BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(end + 10));
            var values = new Dictionary<string, uint>(StringComparer.Ordinal);
            for (var index = 0; index < count; index++)
            {
                var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(position + 28));
                values.Add(Encoding.UTF8.GetString(archive, position + 46, nameLength),
                    BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(position + 16)));
                position += 46 + nameLength + BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(position + 30))
                    + BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(position + 32));
            }
            return values;
        }
    }

    private sealed class ForwardOnlyWriter(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() => inner.Flush();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }
}
