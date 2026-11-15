using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class EastAsianLineBreakTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("line-break", "normal", "kinsoku", false)]
    [InlineData("line-break", "strict", "kinsoku", true)]
    [InlineData("punctuation-wrap", "simple", "overflowPunct", false)]
    [InlineData("punctuation-wrap", "hanging", "overflowPunct", true)]
    public async Task EachPolicyRetainsItsIndependentNativeState(string name, string value, string native, bool enabled)
    {
        using var input = Source(name, value);
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(ParagraphFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new Dictionary<string, object> { ["index"] = 0, [native] = enabled } }))));
    }

    [Theory]
    [InlineData("line-break", "normal")]
    [InlineData("line-break", "strict")]
    [InlineData("punctuation-wrap", "simple")]
    [InlineData("punctuation-wrap", "hanging")]
    public async Task XmlWhitespaceAndNamespaceAliasesProduceIdenticalBytes(string name, string value)
    {
        using var plain = Source(name, value);
        using var alias = Package("<style:paragraph-properties xmlns:layout=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" layout:" + name + "=\" &#x9;" + value + "&#xA; \"/>");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(plain), await TextDocumentConversionTests.ConvertBytes(alias));
    }

    [Theory]
    [InlineData("line-break", "")]
    [InlineData("line-break", "Strict")]
    [InlineData("line-break", "true")]
    [InlineData("line-break", "loose")]
    [InlineData("line-break", "normal strict")]
    [InlineData("line-break", "\u00a0normal\u00a0")]
    [InlineData("punctuation-wrap", "")]
    [InlineData("punctuation-wrap", "Hanging")]
    [InlineData("punctuation-wrap", "false")]
    [InlineData("punctuation-wrap", "none")]
    [InlineData("punctuation-wrap", "simple hanging")]
    [InlineData("punctuation-wrap", "\u00a0simple\u00a0")]
    public async Task InvalidKnownEnumsFailUnderBothLossPolicies(string name, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(name, value);
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("line-break", "normal", "kinsoku")]
    [InlineData("punctuation-wrap", "simple", "overflowPunct")]
    public async Task TheSameLocalNameInAnotherNamespaceDoesNotSetANativePolicy(string name, string value, string native)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("<style:paragraph-properties xmlns:other=\"urn:other\" other:" + name + "=\"" + value + "\"/>");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            else
            {
                await conversion;
                Assert.Single(sink.Diagnostics);
                using var zip = new ZipArchive(new MemoryStream(output.ToArray()));
                Assert.Empty(TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + native));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task AbsentDeclarationsDoNotInventParagraphPolicies()
    {
        using var input = Package("");
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        foreach (var part in new[] { "word/document.xml", "word/styles.xml" })
        {
            var xml = TextDocumentConversionTests.Read(zip, part);
            Assert.Empty(xml.Descendants(W + "kinsoku"));
            Assert.Empty(xml.Descendants(W + "overflowPunct"));
        }
    }

    [Fact]
    public async Task Odf14UsesTheSamePolicyProfile()
    {
        var source = await FeatureFixtureSource.CreateAsync("east-asian-line-breaks.odt.xml");
        using var input = OdfVersionTests.Versioned(source.Input);
        Assert.Equal(source.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task AutomaticStylePoliciesStayInTheirDeclaringPart()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">body</text:p>",
            "<style:style style:name=\"A\" style:family=\"paragraph\" style:parent-style-name=\"P\"><style:paragraph-properties style:line-break=\"normal\" style:punctuation-wrap=\"hanging\"/></style:style>",
            "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"/></office:styles>"
            + "<office:automatic-styles><style:style style:name=\"A\" style:family=\"paragraph\"><style:paragraph-properties style:line-break=\"strict\" style:punctuation-wrap=\"simple\"/></style:style>"
            + "<style:page-layout style:name=\"Layout\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\"/></style:page-layout></office:automatic-styles>"
            + "<office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"A\">header</text:p></style:header></style:master-page></office:master-styles>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Check("word/document.xml", "0", "1");
        Check("word/header1.xml", "1", "0");
        void Check(string part, string strict, string hanging)
        {
            var xml = TextDocumentConversionTests.Read(zip, part);
            Assert.Equal(strict, (string?)xml.Descendants(W + "kinsoku").Single().Attribute(W + "val"));
            Assert.Equal(hanging, (string?)xml.Descendants(W + "overflowPunct").Single().Attribute(W + "val"));
        }
    }

    [Fact]
    public async Task CellParagraphPropertiesUseTheSharedInheritancePath()
    {
        using var input = TextDocumentConversionTests.Package(
            "<table:table table:name=\"T\"><table:table-column table:style-name=\"Column\"/><table:table-row><table:table-cell table:style-name=\"Cell\"><text:p text:style-name=\"P\">cell</text:p></table:table-cell></table:table-row></table:table>", "",
            "<office:styles><style:style style:name=\"Column\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"2in\"/></style:style>"
            + "<style:style style:name=\"Cell\" style:family=\"table-cell\"><style:paragraph-properties style:line-break=\"strict\" style:punctuation-wrap=\"hanging\"/></style:style>"
            + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties style:line-break=\"normal\"/></style:style></office:styles>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(ParagraphFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { index = 0, kinsoku = false, overflowPunct = true } }))));
    }

    [Fact]
    public async Task AdmissionRefusalAndCancellationPermitIdenticalReplay()
    {
        var source = await FeatureFixtureSource.CreateAsync("east-asian-line-breaks.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task PendingStyleWritesRetainOwnershipUntilCancellationCompletes()
    {
        var source = await FeatureFixtureSource.CreateAsync("east-asian-line-breaks.odt.xml");
        using var input = new MemoryStream(source.Input);
        using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/styles.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(conversion, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30));
        if (conversion.IsCompleted) { await conversion; }
        var held = budget.Current;
        Assert.True(held > 0);
        cancellation.Cancel();
        Assert.False(conversion.IsCompleted);
        Assert.Equal(held, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(source.Output, replay.ToArray());
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Source(string name, string value) => Package("<style:paragraph-properties style:" + name + "=\"" + value + "\"/>");
    private static MemoryStream Package(string properties) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "",
        "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\">" + properties + "</style:style></office:styles>");
    internal static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    internal static async Task Inspect(byte[] bytes, Action<string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); }
        finally { File.Delete(path); }
    }
}

public sealed class EastAsianLineBreakIntentTests(EastAsianLineBreakFixture fixture) : IClassFixture<EastAsianLineBreakFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public async Task DefaultsNamedInheritanceAndBothKindsOfResetMeetIndependentIntent()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "east-asian-line-breaks"))); }

    [Theory]
    [InlineData("kinsoku", "1")]
    [InlineData("overflowPunct", "1")]
    [InlineData("kinsoku", null)]
    [InlineData("overflowPunct", null)]
    public async Task SchemaValidPolicyChangesIncludingImplicitTrueFailIntent(string property, string? value)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
                doc.Descendants(W + "p").First().Element(W + "pPr")?.Element(W + property)?.SetAttributeValue(W + "val", value);
                EastAsianLineBreakTests.Write(zip, "word/document.xml", doc);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.NotEmpty(ContentExpectations.Check(path, expected, "east-asian-line-breaks"));
        });
    }

    [Theory]
    [InlineData("officeDocument", "document.xml", "active-document.xml")]
    [InlineData("styles", "styles.xml", "active-styles.xml")]
    public async Task IntactCanonicalPartsCannotHideChangedLivePolicies(string kind, string original, string active)
    {
        using var output = new MemoryStream();
        output.Write(fixture.CopyOutput());
        output.Position = 0;
        if (kind == "styles")
        {
            using var zip = new ZipArchive(output, ZipArchiveMode.Update, true);
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            document.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "kinsoku")?.Remove();
            EastAsianLineBreakTests.Write(zip, "word/document.xml", document);
        }
        NativeDocumentMutation.Redirect(output, original, active, kind);
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/east-asian-line-breaks-expectations.json");
        await EastAsianLineBreakTests.Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "east-asian-line-breaks")));
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/" + active);
            var policy = kind == "officeDocument" ? xml.Descendants(W + "p").First().Descendants(W + "overflowPunct").Single()
                : xml.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == "Strict").Descendants(W + "kinsoku").Single();
            policy.SetAttributeValue(W + "val", kind == "officeDocument" ? "1" : "0");
            EastAsianLineBreakTests.Write(zip, "word/" + active, xml);
        }
        await EastAsianLineBreakTests.Inspect(output.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, expected, "east-asian-line-breaks")));
    }

}

public sealed class EastAsianLineBreakFixture() : SemanticFeatureFixture("east-asian-line-breaks.odt.xml", "features/east-asian-line-breaks-expectations.json", ["east-asian-line-breaks"]) { }
