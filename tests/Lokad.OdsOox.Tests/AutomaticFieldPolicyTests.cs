using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class AutomaticFieldPolicyTests
{
    private const string Target = "<text:p><text:bookmark-start text:name=\"Target\"/>Original target<text:bookmark-end text:name=\"Target\"/></text:p>";
    private const string Reference = "<text:bookmark-ref text:ref-name=\"Target\" text:reference-format=\"text\">STALE REFERENCE</text:bookmark-ref>";
    private const string Sequences = "<text:sequence-decls><text:sequence-decl text:name=\"Figure\" text:display-outline-level=\"0\"/></text:sequence-decls>";

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task BodyReferencesAndVariablesRetainEditableManualCaches(bool automatic)
    {
        using var input = TextDocumentConversionTests.Package(
            "<text:variable-decls><text:variable-decl text:name=\"Client\" office:value-type=\"string\"/></text:variable-decls>"
            + Target
            + "<text:p><text:variable-set text:name=\"Client\" office:value-type=\"string\" office:string-value=\"Original variable\">Original variable</text:variable-set>; <text:variable-get text:name=\"Client\">STALE VARIABLE</text:variable-get></text:p>"
            + "<text:p>" + Reference + "</text:p>", "", "");
        AddPolicy(input, automatic);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (automatic && policy == UnsupportedContentHandling.Strict)
            {
                Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure);
                Assert.Equal(ConversionDiagnosticSeverity.Error, Assert.Single(sink.Diagnostics).Severity);
            }
            else
            {
                await conversion;
                if (automatic) { Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity); }
                await DocumentOutputAssertions.Inspect(output.ToArray(), path =>
                {
                    var fields = DocumentFields.Read(path); Assert.Empty(fields.Errors);
                    Assert.Equal(4, fields.Values.Count);
                    Assert.All(fields.Values, f => { Assert.Equal(automatic, f.Dirty); Assert.False(f.Locked); });
                    Assert.Equal(new[] { "Original variable", "STALE VARIABLE", "STALE REFERENCE" }, fields.Values.Where(f => f.Result.Length != 0).Select(f => f.Result));
                    using var zip = ZipFile.OpenRead(path);
                    if (zip.GetEntry("word/settings.xml") is not null)
                    { Assert.Empty(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(TextDocumentConversionTests.W + "updateFields")); }
                });
            }
            if (automatic) { Assert.Equal("settings.xml", Assert.Single(sink.Diagnostics).Part); }
            else { Assert.Empty(sink.Diagnostics); }
            Assert.Equal(0, budget.Current);
            Assert.True(input.CanRead && output.CanWrite);
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task UnusedDeclarationsAndIndependentFieldsDoNotActivateRefreshPolicy(bool automatic)
    {
        var body = Sequences + Target + "<text:p><text:title text:fixed=\"1\">Fixed title</text:title> <text:date>Cached date</text:date> <text:page-count>1</text:page-count></text:p>";
        using var original = TextDocumentConversionTests.Package(body, "", "");
        using var input = TextDocumentConversionTests.Package(body, "", "");
        AddPolicy(input, automatic);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(original), await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task ManualSequenceAndValueReferenceCoexistWithFixedFields()
    {
        using var input = TextDocumentConversionTests.Package(Sequences
            + "<text:p><text:sequence text:name=\"Figure\" text:ref-name=\"F1\">1</text:sequence> <text:sequence text:name=\"Figure\">2</text:sequence></text:p>"
            + "<text:p><text:sequence-ref text:ref-name=\"F1\" text:reference-format=\"value\">Stale</text:sequence-ref>"
            + " <text:title text:fixed=\"true\">Fixed</text:title></text:p>", "", "");
        AddPolicy(input, false);
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            var fields = DocumentFields.Read(path);
            Assert.Empty(fields.Errors);
            Assert.Equal(new[] { "1", "2", "Stale", "Fixed" }, fields.Values.Select(f => f.Result));
            Assert.All(fields.Values, f => Assert.False(f.Dirty));
            Assert.Equal(new[] { false, false, false, true }, fields.Values.Select(f => f.Locked));
        });
    }

    [Theory]
    [InlineData("metadata")]
    [InlineData("pagination")]
    [InlineData("header")]
    public async Task UnqualifiedManualRefreshReportsOneSettingsLossAndKeepsTheNativeFallback(string combination)
    {
        var body = Target + "<text:p text:style-name=\"A\">" + (combination switch
        {
            "metadata" => Reference + " <text:title>Cached title</text:title>",
            "pagination" => Reference + " <text:page-count>2</text:page-count>",
            _ => "Body"
        }) + "</text:p>";
        var styles = TextDocumentHeaderFooterTests.Styles(combination == "header" ? "<style:header><text:p>" + Reference + "</text:p></style:header>" : "", "", "");
        using var original = TextDocumentConversionTests.Package(body, TextDocumentHeaderFooterTests.BodyStyles, styles);
        using var input = TextDocumentConversionTests.Package(body, TextDocumentHeaderFooterTests.BodyStyles, styles);
        AddPolicy(input, false);
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("settings.xml", diagnostic.Part);
        Assert.Contains("FieldAutoUpdate=false", diagnostic.Message);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(original), output.ToArray());
        Assert.Equal(0, budget.Current);
    }

    private static void AddPolicy(MemoryStream input, bool automatic) => DocumentSettingsTests.AddSettings(input,
        "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"FieldAutoUpdate\" c:type=\"boolean\">"
        + (automatic ? "true" : "false") + "</c:config-item></c:config-item-set>");
}
