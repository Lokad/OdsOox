using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class AutomaticFieldPolicyTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AutomaticEditingPolicyRequiresLossPermissionWhileOriginalFieldCachesRemainIndependent(bool automatic)
    {
        using var input = TextDocumentConversionTests.Package(
            "<text:variable-decls><text:variable-decl text:name=\"Client\" office:value-type=\"string\"/></text:variable-decls>"
            + "<text:p><text:bookmark-start text:name=\"Target\"/>Original target<text:bookmark-end text:name=\"Target\"/></text:p>"
            + "<text:p><text:variable-set text:name=\"Client\" office:value-type=\"string\" office:string-value=\"Original variable\">Original variable</text:variable-set>; <text:variable-get text:name=\"Client\">STALE VARIABLE</text:variable-get></text:p>"
            + "<text:p><text:bookmark-ref text:ref-name=\"Target\" text:reference-format=\"text\">STALE REFERENCE</text:bookmark-ref></text:p>", "", "");
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"FieldAutoUpdate\" c:type=\"boolean\">"
            + (automatic ? "true" : "false") + "</c:config-item></c:config-item-set>");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            {
                Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure);
                Assert.Equal(ConversionDiagnosticSeverity.Error, Assert.Single(sink.Diagnostics).Severity);
            }
            else
            {
                await conversion; Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
                await DocumentOutputAssertions.Inspect(output.ToArray(), path =>
                {
                    var fields = DocumentFields.Read(path); Assert.Empty(fields.Errors);
                    Assert.Equal(new[] { "Original variable", "STALE VARIABLE", "STALE REFERENCE" }, fields.Values.Where(f => f.Result.Length != 0).Select(f => f.Result));
                    using var zip = ZipFile.OpenRead(path);
                    if (zip.GetEntry("word/settings.xml") is not null)
                    { Assert.Empty(TextDocumentConversionTests.Read(zip, "word/settings.xml").Descendants(TextDocumentConversionTests.W + "updateFields")); }
                });
            }
            Assert.Equal("settings.xml", Assert.Single(sink.Diagnostics).Part); Assert.Equal(0, budget.Current);
            Assert.True(input.CanRead && output.CanWrite);
        }
    }
}
