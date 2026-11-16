using System.IO.Compression;
using System.Text;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class EmptyScriptRegistryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyRegistriesAreByteEquivalentToAbsence(bool document)
    {
        using var absent = Source(document, "", false);
        var expected = await Convert(document, absent, UnsupportedContentHandling.Strict);
        foreach (var registry in new[] {
            "<office:scripts/>", "<office:scripts></office:scripts>",
            "<o:scripts xmlns:o=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\"> \t\r\n<!--empty--><?registry empty?></o:scripts>",
            "<office:scripts><office:event-listeners/></office:scripts>",
            "<office:scripts><office:event-listeners>\n<![CDATA[ \t ]]></office:event-listeners></office:scripts>" })
        {
            using var input = Source(document, registry, false);
            Assert.Equal(expected, await Convert(document, input, UnsupportedContentHandling.Strict));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstalledControlsRetainOriginalContentAndPassNativeSchema(bool document)
    {
        var prepared = await FeatureFixtureSource.CreateAsync("empty-scripts." + (document ? "odt" : "ods") + ".xml");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (document ? ".docx" : ".xlsx"));
        try
        {
            await File.WriteAllBytesAsync(path, prepared.Output); Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, Path.Combine(AppContext.BaseDirectory, "fixtures/features/empty-scripts-expectations.json"), "content"));
        }
        finally { File.Delete(path); }
    }

    public static IEnumerable<object[]> Payloads()
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var payload in new[] {
                "<office:script xmlns:script=\"urn:oasis:names:tc:opendocument:xmlns:script:1.0\" script:language=\"javascript\">blocked()</office:script>",
                "<office:event-listeners><script:event-listener xmlns:script=\"urn:oasis:names:tc:opendocument:xmlns:script:1.0\" script:language=\"javascript\" script:event-name=\"dom:load\"/></office:event-listeners>",
                "<office:event-listeners><unknown xmlns=\"urn:registry-extension\"/></office:event-listeners>",
                "<unknown xmlns=\"urn:registry-extension\"/>",
                "<office:event-listeners xmlns:x=\"urn:registry-extension\" x:flag=\"true\"/>" })
            { yield return [document, "<office:scripts>" + payload + "</office:scripts>"]; }
            yield return [document, "<office:scripts xmlns:x=\"urn:registry-extension\" x:flag=\"true\"/>"];
            yield return [document, "<scripts xmlns=\"urn:registry-extension\"/>"];
        }
    }

    [Theory]
    [MemberData(nameof(Payloads))]
    public async Task ActualPayloadsAndUnknownAttributesKeepExplicitLoss(bool document, string registry)
    {
        using var strict = Source(document, registry, false); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, strict, output, UnsupportedContentHandling.Strict, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure); Assert.Equal("content.xml", failure.Diagnostic.Part); Assert.Equal(0, budget.Current);
        using var lossy = Source(document, registry, false); using var omitted = new MemoryStream(); sink.Diagnostics.Clear();
        await Convert(document, lossy, omitted, UnsupportedContentHandling.AllowLossy, budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        Assert.Equal(0, budget.Current); Assert.True(lossy.CanRead); Assert.True(omitted.CanWrite);
        using var baseline = Source(document, "", false);
        Assert.Equal(await Convert(document, baseline, UnsupportedContentHandling.Strict), omitted.ToArray());
    }

    public static IEnumerable<object[]> InvalidRegistries()
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var registry in new[] { "<office:scripts/><office:scripts/>",
                "<office:scripts><office:event-listeners/><office:event-listeners/></office:scripts>",
                "<office:scripts>code</office:scripts>",
                "<office:scripts><office:event-listeners><![CDATA[code]]></office:event-listeners></office:scripts>",
                "<office:scripts><office:event-listeners><broken></office:event-listeners></office:scripts>" })
            { yield return [document, registry, false]; }
            yield return [document, "<office:scripts/>", true];
        }
    }

    [Theory]
    [MemberData(nameof(InvalidRegistries))]
    public async Task MalformedOrMisplacedRegistriesFailUnderBothPolicies(bool document, string registry, bool afterBody)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(document, registry, afterBody); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, input, output, policy, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            // Planning may encounter broken XML before the unsupported payload.
            // Lossy skipping must always reject it rather than return success.
            if (registry.Contains("<broken>", StringComparison.Ordinal) && policy == UnsupportedContentHandling.Strict)
            { Assert.Contains(error.Failure, new[] { ConversionFailure.InvalidInput, ConversionFailure.UnsupportedContent }); }
            else { Assert.Equal(ConversionFailure.InvalidInput, error.Failure); }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScriptRegistriesInStylePartsRetainTheirUnsupportedScope(bool document)
    {
        using var input = document ? TextDocumentConversionTests.Package("<text:p>Original</text:p>", "", "<office:scripts/>")
            : SpreadsheetStyleTests.Package("<office:scripts/>", "", "<table:table table:name=\"Original\"/>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(document, input, output, UnsupportedContentHandling.Strict, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal("styles.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
    }

    private static MemoryStream Source(bool document, string registry, bool afterBody)
    {
        var input = document ? TextDocumentConversionTests.Package("<text:p>Original β &amp; _x0041_</text:p>", "", "")
            : SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Original\"><table:table-row><table:table-cell office:value-type=\"float\" office:value=\"42.5\"/></table:table-row></table:table>");
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            string text; using (var stream = (zip.GetEntry("content.xml") ?? throw new InvalidDataException()).Open())
            using (var reader = new StreamReader(stream, Encoding.UTF8)) { text = reader.ReadToEnd(); }
            text = afterBody ? text.Replace("</office:document-content>", registry + "</office:document-content>", StringComparison.Ordinal)
                : text.Insert(text.IndexOf('>') + 1, registry);
            zip.GetEntry("content.xml")?.Delete(); using var replacement = zip.CreateEntry("content.xml").Open(); replacement.Write(Encoding.UTF8.GetBytes(text));
        }
        input.Position = 0; return input;
    }

    private static async Task<byte[]> Convert(bool document, Stream input, UnsupportedContentHandling policy)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Convert(document, input, output, policy, budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics); Assert.Equal(0, budget.Current); return output.ToArray();
    }

    private static Task Convert(bool document, Stream input, Stream output, UnsupportedContentHandling policy, IMemoryBudget budget, IConversionDiagnosticSink sink, CancellationToken token)
        => document ? TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, token)
            : SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, token);
}
