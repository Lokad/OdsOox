using System.IO.Compression;
using System.Text;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class WriterBodyTextLookaheadTests
{
    private const string BodyText = """
        <style:style style:name="Text_20_body" style:family="paragraph" style:display-name="Text body"
          style:parent-style-name="Standard" style:class="text"/>
        """;
    private const string Body = "<style:style style:name=\"Standard\" style:family=\"paragraph\"/>" + BodyText;
    private const string EmptyAutomatic = "<office:automatic-styles></office:automatic-styles>";
    private const string AutomaticChild = """
        <office:automatic-styles>
          <style:style style:name="Unseen" style:family="paragraph" style:parent-style-name="Text_20_body"/>
        </office:automatic-styles>
        """;
    private const string Standard = "<style:style style:name=\"Standard\" style:family=\"paragraph\" style:class=\"text\"/>";
    private const string SingleSpacing = """
        <style:default-style style:family="paragraph">
          <style:paragraph-properties fo:margin-top="0in" fo:margin-bottom="0cm" fo:line-height="100%"/>
        </style:default-style>
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalWriterStandardMapsToNormalWithLiveSourceIdentities(bool bodyClass)
    {
        using var source = StandardSample(Standard, bodyClass ? BodyText : "",
            "<text:p text:style-name=\"Standard\">Existing paragraph</text:p>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "word/styles.xml");
        var mapped = Assert.Single(styles.Descendants(W + "style"), style => (string?) style.Element(W + "name")?.Attribute(W + "val") == "Normal");
        var id = (string?) mapped.Attribute(W + "styleId");
        Assert.NotNull(id);
        Assert.Equal(id, (string?) Assert.Single(Read(zip, "word/document.xml").Descendants(W + "pStyle")).Attribute(W + "val"));
        if (bodyClass)
        {
            var body = Assert.Single(styles.Descendants(W + "style"), style => (string?) style.Element(W + "name")?.Attribute(W + "val") == "Body Text");
            Assert.Equal(id, (string?) body.Element(W + "basedOn")?.Attribute(W + "val"));
        }
    }

    [Fact]
    public async Task WriterNeutralDefaultKeepsSingleSpacingLiveAndRetainsAnEqualLocalOverride()
    {
        using var source = StandardSample(Standard, SingleSpacing, """
            <text:p text:style-name="Standard">Inherits the builtin</text:p>
            <text:p text:style-name="Local">Authors single spacing</text:p>
            """);
        ChangeContent(source, text => text.Replace(EmptyAutomatic, """
            <office:automatic-styles>
              <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Standard">
                <style:paragraph-properties fo:line-height="100%"/>
              </style:style>
            </office:automatic-styles>
            """, StringComparison.Ordinal));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "word/styles.xml");
        var normal = Assert.Single(styles.Descendants(W + "style"), style => (string?) style.Element(W + "name")?.Attribute(W + "val") == "Normal");
        Assert.Equal("240", (string?) normal.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line"));
        var defaults = Assert.Single(styles.Descendants(W + "docDefaults"));
        Assert.Equal("240", (string?) Assert.Single(defaults.Descendants(W + "spacing")).Attribute(W + "line"));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p");
        Assert.Collection(paragraphs, inherited => Assert.Null(Pitch(inherited)), authored => Assert.Equal("240", Pitch(authored)));

        static string? Pitch(System.Xml.Linq.XElement paragraph)
            => (string?) paragraph.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line");
    }

    [Theory]
    [InlineData("normal-name")]
    [InlineData("normal-display")]
    [InlineData("direct-margin")]
    [InlineData("default-margin")]
    [InlineData("proportional-default")]
    [InlineData("nested-standard")]
    [InlineData("toc")]
    public async Task WriterStandardKeepsItsFirstClassDiagnosticForUnqualifiedGraphs(string blocked)
    {
        var standard = blocked == "direct-margin" ? Standard[..^2]
            + "><style:paragraph-properties fo:margin-top=\"6pt\"/></style:style>" : Standard;
        var named = blocked switch
        {
            "normal-name" => "<style:style style:name=\"normal\" style:family=\"paragraph\"/>",
            "normal-display" => "<style:style style:name=\"Other\" style:display-name=\"Normal\" style:family=\"paragraph\"/>",
            "default-margin" => "<style:default-style style:family=\"paragraph\"><style:paragraph-properties fo:margin-top=\"6pt\"/></style:default-style>",
            "proportional-default" => SingleSpacing.Replace("100%", "125%", StringComparison.Ordinal),
            "nested-standard" => SingleSpacing,
            _ => ""
        };
        var body = blocked switch
        {
            "toc" => "<text:p>Keep</text:p><text:table-of-content text:name=\"Contents\">"
                + "<text:table-of-content-source/><text:index-body/></text:table-of-content>",
            "nested-standard" => "<text:section text:name=\"Nested\"><text:p text:style-name=\"Standard\">Keep</text:p></text:section>",
            _ => "<text:p>Keep</text:p>"
        };
        using var source = StandardSample(standard, named, body);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(source, budget, sink, UnsupportedContentHandling.Strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("}class on element", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics));
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream StandardSample(string standard, string named, string body)
    {
        var source = Package(body, "", "<office:styles>" + standard + named
            + "</office:styles><office:automatic-styles/><office:master-styles/>");
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        return source;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheNormalReaderReportsMalformedXml(bool declarations)
    {
        using var source = Sample(true, "");
        ChangeContent(source, declarations
            ? text => text.Replace(EmptyAutomatic, "<office:automatic-styles><unbound:style/>", StringComparison.Ordinal)
            : text => text.Replace("</text:p>", "</text:h>", StringComparison.Ordinal));

        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(source, budget, strict, UnsupportedContentHandling.Strict));
        var diagnostic = Assert.Single(strict.Diagnostics);
        Assert.Same(error.Diagnostic, diagnostic);
        Assert.Equal(declarations ? ConversionFailure.UnsupportedContent : ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(declarations ? "styles.xml" : "content.xml", diagnostic.Part);
        source.Position = 0;
        var lossy = new DiagnosticSink();
        error = await Assert.ThrowsAsync<ConversionException>(() => Run(source, budget, lossy, UnsupportedContentHandling.AllowLossy));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.InvalidXml, error.Diagnostic.Code);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Equal(declarations ? 2 : 1, lossy.Diagnostics.Count);
        if (declarations)
        {
            Assert.Equal(ConversionDiagnosticSeverity.Warning, lossy.Diagnostics[0].Severity);
            Assert.Equal("styles.xml", lossy.Diagnostics[0].Part);
            Assert.Contains("}class on element", lossy.Diagnostics[0].Message, StringComparison.Ordinal);
        }
        Assert.Same(error.Diagnostic, lossy.Diagnostics[^1]);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("content", false)]
    [InlineData("content", true)]
    [InlineData("styles", true)]
    public async Task AbsentOrLateStyleGroupsKeepTheOriginalClassDiagnostic(string part, bool late)
    {
        using var source = Sample(true, part == "styles" ? "<office:master-styles/>" + AutomaticChild : "");
        if (part == "content")
        {
            ChangeContent(source, text => text.Replace(EmptyAutomatic, "", StringComparison.Ordinal)
                .Replace("</office:document-content>", (late ? AutomaticChild : "") + "</office:document-content>", StringComparison.Ordinal));
        }
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(source, budget, sink, UnsupportedContentHandling.Strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("}class on element", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics));
        source.Position = 0;
        var warnings = new DiagnosticSink();
        await Run(source, budget, warnings, UnsupportedContentHandling.AllowLossy);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(warnings.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CancellationKeepsBothReadersAdmittedUntilThePendingReadReturns()
    {
        var baseline = await CancelAtFirstContentRead(false);
        var qualified = await CancelAtFirstContentRead(true);
        Assert.True(qualified - baseline >= 128 * 1024, $"Additional admitted bytes were {qualified - baseline}.");

        static async Task<long> CancelAtFirstContentRead(bool classified)
        {
            using var source = Sample(classified, "");
            using var input = new ParsingGateStream(source, ZipPartReadStream.FindPayload(source.ToArray(), "content.xml"));
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            using var cancellation = new CancellationTokenSource();
            var sink = new DiagnosticSink();
            var conversion = Run(input, budget, sink, UnsupportedContentHandling.Strict, cancellation.Token);
            await input.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var heldBytes = budget.Current;
            cancellation.Cancel();
            Assert.False(conversion.IsCompleted);
            Assert.Equal(heldBytes, budget.Current);
            input.Release.SetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
            Assert.Empty(sink.Diagnostics);
            Assert.Equal(0, budget.Current);
            Assert.False(input.Disposed);
            source.Position = 0;
            await Run(source, budget, sink, UnsupportedContentHandling.Strict);
            Assert.Equal(0, budget.Current);
            return heldBytes;
        }
    }

    [Theory]
    [InlineData(UnsupportedContentHandling.Strict)]
    [InlineData(UnsupportedContentHandling.AllowLossy)]
    public async Task ARefusedLookaheadReportsOneResourceFailureAndDoesNotUseLossyFallback(UnsupportedContentHandling policy)
    {
        using var source = Sample(true, "");
        var payload = ZipPartReadStream.FindPayload(source.ToArray(), "content.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        budget.BeforeAdmission = () =>
        {
            if (source.Position == payload && budget.Requests[^1] == 128 * 1024) { budget.RefuseAt = budget.Admissions; }
        };
        var sink = new DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(source, budget, sink, policy));
        Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.MemoryRefused, error.Diagnostic.Code);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Same(error.Diagnostic, Assert.Single(sink.Diagnostics));
        Assert.Equal(0, budget.Current);
        Assert.True(source.CanRead);
    }

    [Fact]
    public async Task InputAndSinkFailuresPropagateAndRefundBorrowedMemory()
    {
        using var source = Sample(true, "");
        var offset = ZipPartReadStream.FindPayload(source.ToArray(), "content.xml");
        using var input = new FailingRead(source, offset);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new DiagnosticSink();
        Assert.Same(input.Error, await Assert.ThrowsAsync<IOException>(() => Run(input, budget, sink, UnsupportedContentHandling.AllowLossy)));
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        Assert.False(input.Disposed);

        source.Position = 0;
        budget.BeforeAdmission = () =>
        {
            if (source.Position == offset && budget.Requests[^1] == 128 * 1024) { budget.RefuseAt = budget.Admissions; }
        };
        var throwing = new ThrowingSink();
        Assert.Same(throwing.Failure, await Assert.ThrowsAsync<InvalidOperationException>(
            () => Run(source, budget, throwing, UnsupportedContentHandling.Strict)));
        Assert.Equal(0, budget.Current);
        Assert.False(budget.Disposed);
    }

    private static Task Run(Stream source, TrackingBudget budget, IConversionDiagnosticSink sink, UnsupportedContentHandling policy)
        => Run(source, budget, sink, policy, CancellationToken.None);

    private static async Task Run(Stream source, TrackingBudget budget, IConversionDiagnosticSink sink, UnsupportedContentHandling policy, CancellationToken cancellation)
    {
        using var output = new MemoryStream();
        await TextDocumentConverter.ConvertAsync(source, output, new(policy), budget, sink, cancellation);
    }

    private static MemoryStream Sample(bool classified, string extraStyles)
    {
        var styles = classified ? Body : Body.Replace(" style:class=\"text\"", "", StringComparison.Ordinal);
        var source = Package("<text:p>keep</text:p>", "", "<office:styles>" + styles + "</office:styles>" + extraStyles);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        return source;
    }

    private static void ChangeContent(MemoryStream source, Func<string, string> change)
    {
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry("content.xml") ?? throw new InvalidDataException("A test part is missing.");
            string current;
            using (var reader = new StreamReader(entry.Open(), Encoding.UTF8)) { current = reader.ReadToEnd(); }
            var changed = change(current);
            Assert.NotEqual(current, changed);
            entry.Delete();
            using var stream = zip.CreateEntry("content.xml").Open();
            stream.Write(Encoding.UTF8.GetBytes(changed));
        }
        source.Position = 0;
    }

    private sealed class FailingRead(Stream source, long offset) : AsyncOnlyStream(source, true)
    {
        public IOException Error { get; } = new("The borrowed input could not be read.");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
            => Position == offset ? ValueTask.FromException<int>(Error) : base.ReadAsync(buffer, cancellationToken);
    }

    private sealed class ThrowingSink : IConversionDiagnosticSink
    {
        public InvalidOperationException Failure { get; } = new("The borrowed sink refused the diagnostic.");
        public void Report(ConversionDiagnostic diagnostic) => throw Failure;
    }
}
