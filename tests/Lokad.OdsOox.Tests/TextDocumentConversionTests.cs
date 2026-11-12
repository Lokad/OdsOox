using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentConversionTests
{
    internal static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    internal const string Namespaces = """
        xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
        xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
        xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0"
        xmlns:fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"
        xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0"
        xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0"
        xmlns:xlink="http://www.w3.org/1999/xlink"
        xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0"
        """;
    private static string Fixtures => Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public async Task PublicConversionMeetsFrozenParagraphIntentAndTargetSchemas()
    {
        using var input = File.OpenRead(Path.Combine(Fixtures, "input", "paragraphs.odt"));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new DiagnosticSink();
        await Convert(input, output, budget, sink, CancellationToken.None);
        Assert.True(input.CanRead);
        Assert.True(output.CanWrite);
        Assert.False(budget.Disposed);
        Assert.Equal(0, budget.Current);
        Assert.Empty(sink.Diagnostics);
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-text-" + Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, Path.Combine(Fixtures, "expectations.json"), "paragraphs"));
            var comparison = PackageComparison.Compare(Path.Combine(Fixtures, "reference", "paragraphs.docx"), path);
            Assert.False(comparison.RawEqual);
            Assert.False(comparison.PayloadEqual);
            Assert.False(comparison.NormalizedEqual);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task AsyncOnlyNonSeekableOutputAndUnboundedAdmissionHaveIdenticalBytes()
    {
        using var source = Package("<text:p>Hello 世界 🧮<text:tab/>end</text:p>", "", "");
        var bytes = source.ToArray();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var first = new MemoryStream();
        await Convert(source, first, budget, new DiagnosticSink(), CancellationToken.None);
        using var second = new MemoryStream();
        using var input = new AsyncOnlyStream(new MemoryStream(bytes), true);
        using var output = new AsyncOnlyStream(second, false);
        await Convert(input, output, budget, new DiagnosticSink(), CancellationToken.None);
        using var unbounded = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        using var third = new MemoryStream();
        using var repeat = new MemoryStream(bytes);
        await Convert(repeat, third, unbounded, new DiagnosticSink(), CancellationToken.None);
        Assert.Equal(first.ToArray(), second.ToArray());
        Assert.Equal(first.ToArray(), third.ToArray());
        Assert.False(input.Disposed);
        Assert.False(output.Disposed);
        Assert.Equal(0, budget.Current);
        Assert.Equal(0, unbounded.LiveBytes);
    }

    [Fact]
    public async Task RawWhitespaceCollapsesAcrossSpansAndExplicitTokensRemainAtEdges()
    {
        using var input = Package("""
            <text:p>  a <text:span text:style-name="Bold"> b </text:span> c  </text:p>
            <text:p><text:s/> a<text:s text:c="2"/>b <text:line-break/> next<text:tab/>end<text:s/></text:p>
            <text:p/><text:p>_x0041_&#13;世界 🧮</text:p>
            """, """
            <style:style style:name="Bold" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style>
            """, "");
        var bytes = await ConvertBytes(input);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new[] { "a b c", "  a  b \n next\tend ", "", "_x0041_ 世界 🧮" }, paragraphs.Select(Text));
        var runs = paragraphs[0].Elements(W + "r").ToArray();
        Assert.Equal(new[] { "a ", "b ", "c" }, runs.Select(Text));
        Assert.Equal("1", runs[1].Element(W + "rPr")?.Element(W + "b")?.Attribute(W + "val")?.Value);
        Assert.All(paragraphs.SelectMany(p => p.Descendants(W + "t")), t => Assert.Equal("preserve", (string?)t.Attribute(XNamespace.Xml + "space")));
    }

    [Fact]
    public async Task LargeUnicodeParagraphsAndRepeatedSpacesUseBoundedLiveStorage()
    {
        var text = string.Concat(Enumerable.Repeat("a世界🧮", 40000));
        using var small = Package("<text:p>a世界🧮<text:s text:c=\"2\"/></text:p>", "", "");
        using var large = Package("<text:p>" + text + "<text:s text:c=\"100000\"/></text:p>", "", "");
        using var budgetSmall = new TrackingBudget(8 * 1024 * 1024);
        using var budgetLarge = new TrackingBudget(8 * 1024 * 1024);
        using var outputSmall = new MemoryStream();
        using var outputLarge = new MemoryStream();
        await Convert(small, outputSmall, budgetSmall, new DiagnosticSink(), CancellationToken.None);
        await Convert(large, outputLarge, budgetLarge, new DiagnosticSink(), CancellationToken.None);
        using var zip = new ZipArchive(outputLarge, ZipArchiveMode.Read, true);
        Assert.Equal(text + new string(' ', 100000), Text(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        Assert.InRange(budgetLarge.Peak - budgetSmall.Peak, -65536, 65536);
        Assert.Equal(0, budgetLarge.Current);
    }

    [Theory]
    [InlineData("<text:numbered-paragraph><text:p>lost</text:p></text:numbered-paragraph>")]
    [InlineData("<text:p><text:bookmark-ref text:ref-name=\"later\">lost</text:bookmark-ref></text:p>")]
    [InlineData("<text:p><office:annotation><text:p>lost</text:p></office:annotation></text:p>")]
    public async Task UnsupportedContentRequiresExplicitLossPolicy(string content)
    {
        using var input = Package(content, "", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.DoesNotContain("lost", Read(zip, "word/document.xml").ToString());
    }

    [Fact]
    public async Task IndependentDocumentChecksRejectTextAndFormattingMutations()
    {
        using var input = File.OpenRead(Path.Combine(Fixtures, "input", "paragraphs.odt"));
        var bytes = await ConvertBytes(input);
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-text-control-" + Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            foreach (var formatting in new[] { false, true })
            {
                using var storage = new MemoryStream();
                storage.Write(bytes);
                using (var zip = new ZipArchive(storage, ZipArchiveMode.Update, true))
                {
                    var document = Read(zip, "word/document.xml");
                    if (formatting) { document.Descendants(W + "b").Single(b => (string?)b.Attribute(W + "val") == "1").SetAttributeValue(W + "val", "0"); }
                    else { document.Descendants(W + "t").First().Value += "changed"; }
                    zip.GetEntry("word/document.xml")?.Delete();
                    using var stream = zip.CreateEntry("word/document.xml").Open();
                    document.Save(stream);
                }
                await File.WriteAllBytesAsync(path, storage.ToArray());
                Assert.Empty(TargetValidation.Validate(path));
                Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(Fixtures, "expectations.json"), "paragraphs"));
            }
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("<text:p><text:s text:c=\"0\"/></text:p>", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<text:p><text:s text:c=\"no\"/></text:p>", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<text:p><text:tab>unexpected</text:tab></text:p>", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<text:p text:style-name=\"missing\">x</text:p>", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<text:p>unclosed", ConversionDiagnosticCode.InvalidXml)]
    [InlineData("unexpected", ConversionDiagnosticCode.InvalidContent)]
    public async Task InvalidDocumentContentHasDiagnosedFailureAndRefunds(string content, ConversionDiagnosticCode code)
    {
        using var input = Package(content, "", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(code, error.Diagnostic.Code);
        Assert.Equal("content.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task SpaceCountsUsePositiveIntegerSyntaxAndNativePackageBounds()
    {
        using var input = Package("<text:p><text:s text:c=\" +0002 \"/>x</text:p>", "", "");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        Assert.Equal("  x", Text(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        using var tooLarge = Package("<text:p><text:s text:c=\"4294967296\"/></text:p>", "", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(tooLarge, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task WrongDocumentFamilyFailsBeforeWritingOutput()
    {
        using var input = File.OpenRead(Path.Combine(Fixtures, "input", "typed.ods"));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.InvalidPackage, error.Diagnostic.Code);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
    }

    internal static Task Convert(Stream input, Stream output, IMemoryBudget budget, IConversionDiagnosticSink sink, CancellationToken token)
        => TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, token);

    internal static async Task<byte[]> ConvertBytes(Stream input)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new DiagnosticSink();
        await Convert(input, output, budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        return output.ToArray();
    }

    internal static MemoryStream Package(string paragraphs, string automaticStyles, string namedStyles)
    {
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Write("mimetype", "application/vnd.oasis.opendocument.text", CompressionLevel.NoCompression);
            Write("content.xml", "<office:document-content " + Namespaces + " office:version=\"1.3\"><office:automatic-styles>" + automaticStyles
                + "</office:automatic-styles><office:body><office:text>" + paragraphs + "</office:text></office:body></office:document-content>", CompressionLevel.Optimal);
            if (namedStyles.Length != 0)
            {
                Write("styles.xml", "<office:document-styles " + Namespaces + " office:version=\"1.3\">" + namedStyles + "</office:document-styles>", CompressionLevel.Optimal);
            }
            Write("META-INF/manifest.xml", "<manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"1.3\">"
                + "<manifest:file-entry manifest:full-path=\"/\" manifest:media-type=\"application/vnd.oasis.opendocument.text\"/>"
                + "<manifest:file-entry manifest:full-path=\"content.xml\" manifest:media-type=\"text/xml\"/>"
                + (namedStyles.Length == 0 ? "" : "<manifest:file-entry manifest:full-path=\"styles.xml\" manifest:media-type=\"text/xml\"/>")
                + "</manifest:manifest>", CompressionLevel.Optimal);
            void Write(string name, string value, CompressionLevel compression)
            {
                using var stream = zip.CreateEntry(name, compression).Open();
                stream.Write(Encoding.UTF8.GetBytes(value));
            }
        }
        output.Position = 0;
        return output;
    }

    internal static XDocument Read(ZipArchive zip, string part)
    {
        using var stream = (zip.GetEntry(part) ?? throw new InvalidDataException("Missing part.")).Open();
        return XDocument.Load(stream);
    }

    internal static string Text(XElement element) => string.Concat(element.DescendantsAndSelf().Select(e =>
        e.Name == W + "t" ? e.Value : e.Name == W + "tab" && e.Parent?.Name == W + "r" ? "\t" : e.Name == W + "br" ? "\n" : ""));
}
