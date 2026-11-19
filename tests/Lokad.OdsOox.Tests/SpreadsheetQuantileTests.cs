using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetQuantileTests
{
    [Theory]
    [InlineData("PERCENTILE([.B1:.F1];)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.QUARTILE.EXC(1;2;3)", ConversionFailure.InvalidInput)]
    [InlineData("QUARTILE([.B1:.F1];ABS([.H1:.H2]))", ConversionFailure.UnsupportedContent)]
    [InlineData("PERCENTILE({1;2|3};0.5)", ConversionFailure.InvalidInput)]
    public async Task InvalidArgumentsAndUnsupportedShapesUseTheFormulaLossPolicy(string expression, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "987.125"), "");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict || failure == ConversionFailure.InvalidInput)
            { Assert.Equal(failure, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            else
            {
                await conversion;
                output.Position = 0;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "c"));
                Assert.Null(cell.Element(SpreadsheetPrintTests.S + "f"));
                Assert.Equal("987.125", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
                Assert.NotEmpty(sink.Diagnostics);
            }
            Assert.Equal(0, budget.Current);
        }
    }
}

public sealed class QuantileFixture() : SemanticFeatureFixture("quantiles.ods.xml", "features/quantiles-expectations.json", ["content", "calculations"]);

public sealed class QuantileIntentTests(QuantileFixture fixture) : IClassFixture<QuantileFixture>
{
    [Theory]
    [InlineData("C3", "PERCENTILE(A1:A6,(B1)*1)")]
    [InlineData("C7", "PERCENTILE((A1:A2,A4:A5),B1*0+0.25)")]
    [InlineData("C8", "PERCENTILE((A1,A6),(0.5)*1)")]
    [InlineData("C18", "QUARTILE(A1:A6,-0.25)")]
    public Task FormulaChangesFailWhileSavedContentPasses(string address, string changed) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml";
            var s = SpreadsheetPrintTests.S;
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var formula = doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address).Element(s + "f") ?? throw new InvalidDataException();
            Assert.NotEqual(changed, formula.Value);
            formula.Value = changed;
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/live.xml", "worksheet", doc);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        var errors = ContentExpectations.Check(path, expected, "calculations");
        Assert.NotEmpty(errors);
        Assert.All(errors, error => Assert.StartsWith(address + ":", error.Replace(" operand-edit probe", "", StringComparison.Ordinal)));
    });
}
