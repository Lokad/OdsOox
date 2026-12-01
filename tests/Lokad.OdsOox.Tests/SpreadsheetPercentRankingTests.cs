using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetPercentRankingTests
{
    [Theory]
    [InlineData("PERCENTRANK(1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.PERCENTRANK.INC(;1)", ConversionFailure.InvalidInput)]
    [InlineData("PERCENTRANK([.A1];1;3;4)", ConversionFailure.InvalidInput)]
    [InlineData("PERCENTRANK([.A1:.A5];ABS([.B1:.B2]))", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.PERCENTRANK.EXC([.A1:.A5];1;[.B1]:[.B2])", ConversionFailure.UnsupportedContent)]
    [InlineData("PERCENTRANK((([.A1]~[.A2])![.A3]);1)", ConversionFailure.UnsupportedContent)]
    [InlineData("PERCENTRANK([$First.A1:$Last.A1];1)", ConversionFailure.UnsupportedContent)]
    public async Task InvalidCallsAndUnrepresentableOperandsUseTheFormulaLossPolicy(string formula, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "", "First", "Last");
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var operation = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict || failure == ConversionFailure.InvalidInput)
            { Assert.Equal(failure, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
            else
            {
                await operation;
                output.Position = 0;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
                Assert.Null(cell.Element(SpreadsheetPrintTests.S + "f"));
                Assert.Equal("987.125", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
                Assert.Equal("A1", Assert.Single(sink.Diagnostics).Cell);
            }
            Assert.Equal(0, budget.Current);
        }
    }
}

public sealed class PercentRankingFixture() : SemanticFeatureFixture("percent-ranking.ods.xml", "features/percent-ranking-expectations.json", ["content", "calculations"]);

public sealed class PercentRankingIntentTests(PercentRankingFixture fixture) : IClassFixture<PercentRankingFixture>
{
    [Theory]
    [InlineData("ROUND(", "ROUNDDOWN(")]
    [InlineData("(B2)*1", "(B2)*0+3")]
    public Task RoundingAndLivePrecisionAreIndependentOfSavedCells(string expression, string altered)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/worksheets/sheet1.xml";
                var s = SpreadsheetPrintTests.S;
                var doc = SpreadsheetConversionTests.ReadXml(zip, part);
                var formula = doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "C2").Element(s + "f") ?? throw new InvalidDataException();
                var before = formula.Value;
                formula.Value = before.Replace(expression, altered, StringComparison.Ordinal);
                Assert.NotEqual(before, formula.Value);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/percent-ranking.xml", "worksheet", doc);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            var errors = ContentExpectations.Check(path, expected, "calculations");
            Assert.NotEmpty(errors);
            Assert.All(errors, error => Assert.StartsWith("C2:", error.Replace(" operand-edit probe", "", StringComparison.Ordinal)));
        });
}
