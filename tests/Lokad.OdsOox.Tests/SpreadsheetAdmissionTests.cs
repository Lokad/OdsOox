using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetAdmissionTests
{
    [Theory]
    [InlineData("date", "office:date-value=\"2024-02-29\"")]
    [InlineData("time", "office:time-value=\"PT1H\"")]
    [InlineData("currency", "office:value=\"42\" office:currency=\"EUR\"")]
    [InlineData("percentage", "office:value=\"0.5\"")]
    public async Task UnmappedValueTypesFailInEitherContentPolicy(string type, string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetConversionTests.Package("<table:table table:name=\"A\"><table:table-row><table:table-cell office:value-type=\"" + type + "\" " + attributes + "/></table:table-row></table:table>");
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input,
                new MemoryStream(), new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("1.3")]
    public async Task DeclaredOdfVersionsUseTheSameConversionPath(string version)
    {
        using var input = await MutatedPackage("version-" + version);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var output = new MemoryStream();
        await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet1.xml"));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("duplicate", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage)]
    [InlineData("path", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage)]
    [InlineData("mimetype", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage)]
    [InlineData("missing-reference", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference)]
    [InlineData("undeclared", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPartReference)]
    [InlineData("manifest-encryption", ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.EncryptedPackage)]
    [InlineData("zip-encryption", ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.EncryptedPackage)]
    [InlineData("zip64", ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.UnsupportedInput)]
    [InlineData("local-name", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage)]
    [InlineData("crc", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidPackage)]
    [InlineData("malformed", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidXml)]
    [InlineData("dtd", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidXml)]
    [InlineData("version", ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.UnsupportedVersion)]
    public async Task MalformedAndUnsupportedPackagesHaveDistinctFailures(string mutation, ConversionFailure failure, ConversionDiagnosticCode code)
    {
        using var input = await MutatedPackage(mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(code, error.Diagnostic.Code);
        Assert.Contains(error.Diagnostic, sink.Diagnostics);
        Assert.True(input.CanRead);
        Assert.True(output.CanWrite);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("<table:table table:name=\"A\"/><table:table table:name=\"a\"/>", ConversionDiagnosticCode.InvalidSheetName)]
    [InlineData("<table:table table:name=\"bad/name\"/>", ConversionDiagnosticCode.InvalidSheetName)]
    [InlineData("<table:table table:name=\"A\"><table:table-row table:number-rows-repeated=\"2147483648\"/></table:table>", ConversionDiagnosticCode.FormatLimit)]
    [InlineData("<table:table table:name=\"A\"><table:table-row table:number-rows-repeated=\"0\"/></table:table>", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<table:table table:name=\"A\"><table:table-row><table:table-cell table:number-columns-repeated=\"16385\"/></table:table-row></table:table>", ConversionDiagnosticCode.FormatLimit)]
    [InlineData("<table:table table:name=\"A\"><table:table-row><table:table-cell office:value-type=\"float\" office:value=\"no\"/></table:table-row></table:table>", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<table:table table:name=\"A\"><table:table-row><table:table-cell office:value-type=\"boolean\" office:boolean-value=\"yes\"/></table:table-row></table:table>", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<table:table table:name=\"A\"><table:table-row><table:table-cell office:value=\"2\"/></table:table-row></table:table>", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<table:table table:name=\"A\"><table:table-row><table:table-cell office:value-type=\"float\" office:value=\"1E9999\"/></table:table-row></table:table>", ConversionDiagnosticCode.FormatLimit)]
    [InlineData("<table:table table:name=\"A\"><table:table-row><table:table-cell office:value-type=\"float\" office:value=\"INF\"/></table:table-row></table:table>", ConversionDiagnosticCode.FormatLimit)]
    public async Task ValuesNamesAndCoordinatesAreValidatedBeforeWritingInvalidReferences(string tables, ConversionDiagnosticCode code)
    {
        using var input = SpreadsheetConversionTests.Package(tables);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(code, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task NonSeekableInputIsRejectedBeforeAnyReadOrAdmission()
    {
        using var input = new AsyncOnlyStream(new MemoryStream([1, 2, 3]), false);
        using var budget = new TrackingBudget(long.MaxValue);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.UnsupportedInput, error.Diagnostic.Code);
        Assert.Equal(0, budget.Admissions);
        Assert.False(input.Disposed);
    }

    [Fact]
    public async Task PreCancellationDoesNotCreateStorageAndDoesNotBecomeResourceRefusal()
    {
        using var input = SpreadsheetConversionTests.Package("<table:table table:name=\"A\"/>");
        using var budget = new TrackingBudget(0);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token));
        Assert.Equal(0, budget.Admissions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IoAndActualAllocationFailuresAreNotResourceRefusal(bool allocation)
    {
        using var input = SpreadsheetConversionTests.Package("<table:table table:name=\"A\"/>");
        using var budget = new TrackingBudget(long.MaxValue);
        if (allocation)
        {
            budget.BeforeAdmission = () => throw new OutOfMemoryException("simulated allocator failure");
            await Assert.ThrowsAsync<OutOfMemoryException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        }
        else
        {
            using var failing = new FailingOutput();
            await Assert.ThrowsAsync<IOException>(() => SpreadsheetConversionTests.Convert(input, failing, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        }
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task XmlLookaheadGrowthIsAdmittedAndRefusalCleansUp()
    {
        using var input = SpreadsheetConversionTests.Package("<table:table table:name=\"A\" unknown=\"" + new string('a', 1024 * 1024) + "\"/>");
        using var budget = new TrackingBudget(2 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
        Assert.Equal(0, budget.Current);
        Assert.True(budget.Peak <= budget.Limit);
    }

    [Fact]
    public async Task LongTextHitsAFormatBoundInsteadOfAccumulatingAnEntireXmlPart()
    {
        using var input = SpreadsheetConversionTests.Package("<table:table table:name=\"A\"><table:table-row><table:table-cell office:value-type=\"string\"><text:p>" + new string('a', 200000) + "</text:p></table:table-cell></table:table-row></table:table>");
        using var budget = new TrackingBudget(2 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CancellationAtEveryAdmissionRefundsTheRootForAnotherConversion()
    {
        var tables = string.Concat(Enumerable.Range(0, 12).Select(i => "<table:table table:name=\"S" + i + "\"/>"));
        using var baseline = new TrackingBudget(16 * 1024 * 1024);
        using var input = SpreadsheetConversionTests.Package(tables);
        await SpreadsheetConversionTests.Convert(input, new MemoryStream(), baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        for (var request = 1; request <= baseline.Admissions; request++)
        {
            input.Position = 0;
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            using var cancellation = new CancellationTokenSource();
            budget.BeforeAdmission = () => { if (budget.Admissions == request) { cancellation.Cancel(); } };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token));
            Assert.Equal(0, budget.Current);
            input.Position = 0;
            budget.BeforeAdmission = null;
            await SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(0, budget.Current);
        }
    }

    private static async Task<MemoryStream> MutatedPackage(string mutation)
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "input", "typed.ods"));
        if (mutation is "zip-encryption" or "zip64" or "local-name" or "crc")
        {
            var name = Encoding.UTF8.GetBytes("content.xml");
            var central = bytes.AsSpan().LastIndexOf(name) - 46;
            var local = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(central + 42));
            if (mutation == "zip-encryption") { bytes[central + 8] |= 1; }
            if (mutation == "zip64") { BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(central + 24), uint.MaxValue); }
            if (mutation == "local-name") { bytes[local + 30] = (byte)'C'; }
            if (mutation == "crc")
            {
                bytes[central + 16] ^= 1;
                bytes[local + 14] ^= 1;
            }
            return new MemoryStream(bytes);
        }
        var output = new MemoryStream();
        output.Write(bytes);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            if (mutation.StartsWith("version-", StringComparison.Ordinal))
            {
                foreach (var part in new[] { "content.xml", "META-INF/manifest.xml" })
                {
                    var entry = zip.GetEntry(part) ?? throw new InvalidDataException();
                    string markup;
                    using (var reader = new StreamReader(entry.Open())) { markup = reader.ReadToEnd(); }
                    entry.Delete();
                    using var writer = new StreamWriter(zip.CreateEntry(part).Open(), new UTF8Encoding(false));
                    writer.Write(markup.Replace("1.3", mutation[8..], StringComparison.Ordinal));
                }
            }
            else if (mutation == "duplicate") { using var duplicate = zip.CreateEntry("content.xml").Open(); }
            else if (mutation == "path") { using var path = zip.CreateEntry("../content.xml").Open(); }
            else if (mutation == "undeclared") { using var extra = zip.CreateEntry("extra.xml").Open(); }
            else
            {
                var manifest = mutation is "missing-reference" or "manifest-encryption";
                var name = mutation == "mimetype" ? "mimetype" : manifest ? "META-INF/manifest.xml" : "content.xml";
                var entry = zip.GetEntry(name) ?? throw new InvalidDataException();
                string text;
                using (var reader = new StreamReader(entry.Open())) { text = reader.ReadToEnd(); }
                text = mutation switch
                {
                    "mimetype" => "not an ODS document",
                    "missing-reference" => text.Replace("content.xml", "missing.xml", StringComparison.Ordinal),
                    "manifest-encryption" => AddEncryption(text),
                    "malformed" => text[..^10],
                    "version" => text.Replace("office:version=\"1.3\"", "office:version=\"9.9\"", StringComparison.Ordinal),
                    "dtd" => text.Replace("<office:document-content", "<!DOCTYPE office:document-content SYSTEM 'https://example.invalid/external.dtd'><office:document-content", StringComparison.Ordinal),
                    _ => throw new InvalidOperationException()
                };
                entry.Delete();
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }
        output.Position = 0;
        return output;

        static string AddEncryption(string text)
        {
            var document = XDocument.Parse(text);
            XNamespace ns = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            document.Descendants(ns + "file-entry").Single(e => (string?)e.Attribute(ns + "full-path") == "content.xml").Add(new XElement(ns + "encryption-data"));
            return document.ToString();
        }
    }

    private sealed class FailingOutput : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() => throw new IOException("simulated output failure");
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("simulated output failure");
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken) => ValueTask.FromException(new IOException("simulated output failure"));
    }
}
