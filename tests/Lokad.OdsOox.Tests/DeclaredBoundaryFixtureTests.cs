using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DeclaredBoundaryFixtureTests
{
    [Theory]
    [InlineData("ods-vector-shape", "ods")]
    [InlineData("ods-vector-media", "ods")]
    [InlineData("ods-external-object", "ods")]
    [InlineData("ods-inline-chart", "ods")]
    [InlineData("ods-external-function", "ods")]
    [InlineData("ods-date-validation", "ods")]
    [InlineData("odt-linked-section", "odt")]
    [InlineData("odt-author-field", "odt")]
    [InlineData("odt-database-field", "odt")]
    [InlineData("odt-equation", "odt")]
    public async Task DeclaredExclusionsRequireLossPermissionAndRetainSurroundingContent(string name, string family)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures", "features", "boundaries");
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + "." + family); var target = Path.ChangeExtension(source, family == "ods" ? ".xlsx" : ".docx");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, name + "." + family + ".xml"), source);
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = File.OpenRead(source); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
                var task = family == "ods"
                    ? SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None)
                    : TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
                if (policy == UnsupportedContentHandling.Strict)
                {
                    var error = await Assert.ThrowsAsync<ConversionException>(() => task);
                    Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(ConversionDiagnosticSeverity.Error, error.Diagnostic.Severity);
                }
                else
                {
                    await task; Assert.NotEmpty(sink.Diagnostics);
                    Assert.All(sink.Diagnostics, diagnostic => { Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code); Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity); });
                    await File.WriteAllBytesAsync(target, output.ToArray()); Assert.Empty(TargetValidation.Validate(target));
                    using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                    if (family == "ods")
                    {
                        XNamespace s = SpreadsheetPrintTests.S; var doc = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet1.xml");
                        var cells = doc.Descendants(s + "c").ToDictionary(n => (string?)n.Attribute("r") ?? "");
                        Assert.Equal("Keep source cell", string.Concat(cells["A1"].Descendants(s + "t").Select(n => n.Value)));
                        if (name == "ods-external-function") { Assert.Equal("Cached external result", string.Concat(cells["B1"].Descendants(s + "t").Select(n => n.Value))); Assert.Empty(cells["B1"].Elements(s + "f")); }
                        if (name == "ods-date-validation") { Assert.Equal("99", cells["B1"].Element(s + "v")?.Value); Assert.Empty(doc.Descendants(s + "dataValidation")); }
                    }
                    else
                    {
                        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"; var doc = SpreadsheetFormulaTests.Read(zip, "word/document.xml");
                        var paragraphs = doc.Descendants(w + "p").Select(n => string.Concat(n.Descendants(w + "t").Select(t => t.Value))).ToArray();
                        Assert.Contains("Before source paragraph", paragraphs); Assert.Contains("After source paragraph", paragraphs);
                        if (name == "odt-linked-section") { Assert.Contains("Linked cached text", paragraphs); }
                        if (name == "odt-author-field") { Assert.Contains("AV", paragraphs); }
                        if (name == "odt-database-field") { Assert.Contains("Paris", paragraphs); }
                    }
                }
                Assert.True(input.CanRead); Assert.True(output.CanWrite); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
            }
        }
        finally { File.Delete(source); File.Delete(target); }
    }

    [Fact]
    public async Task ProtectedSectionBoundaryRetainsTextAndEditingPolicyWithoutLoss()
    {
        var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt"); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures/features/boundaries/odt-protected-section.odt.xml"), source);
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = File.OpenRead(source); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
                await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); Assert.Empty(sink.Diagnostics);
                await DocumentOutputAssertions.Inspect(output.ToArray(), path =>
                {
                    Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { editingRestriction = "forms", protectedParagraphs = new[] { false, true, false } })));
                    using var zip = ZipFile.OpenRead(path); var body = TextDocumentConversionTests.Read(zip, "word/document.xml");
                    Assert.Equal(new[] { "Before source paragraph", "Protected cached text", "After source paragraph" }, body.Descendants(TextDocumentConversionTests.W + "p").Select(DocumentText.Read));
                });
                Assert.True(input.CanRead && output.CanWrite); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
            }
        }
        finally { File.Delete(source); }
    }
}
