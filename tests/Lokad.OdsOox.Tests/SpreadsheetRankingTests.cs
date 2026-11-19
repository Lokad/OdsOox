using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetRankingTests
{
    [Theory]
    [InlineData("RANK(1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.RANK.EQ(;[.A1:.A6])", ConversionFailure.InvalidInput)]
    [InlineData("RANK(1;;0)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.RANK.AVG(1;[.A1:.A6];0;1)", ConversionFailure.InvalidInput)]
    [InlineData("RANK([.B1:.B2];[.A1:.A6])", ConversionFailure.UnsupportedContent)]
    [InlineData("RANK(1;[.A1:.A6];ABS([.B1:.B2]))", ConversionFailure.UnsupportedContent)]
    [InlineData("RANK(1;[.A1:.A6];[.B1]:[.B2])", ConversionFailure.UnsupportedContent)]
    [InlineData("RANK(([.B1]~[.B2]);[.A1:.A6])", ConversionFailure.UnsupportedContent)]
    public async Task InvalidCallsAndNonscalarArgumentsHaveDistinctDiagnostics(string formula, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "");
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

public sealed class RankingFixture() : SemanticFeatureFixture("ranking.ods.xml", "features/ranking-expectations.json", ["content", "calculations"]);

public sealed class RankingIntentTests(RankingFixture fixture) : IClassFixture<RankingFixture>
{
    [Theory]
    [InlineData("C2", "RANK(B1*0+40,A1:A6,B2)")]
    [InlineData("C3", "_xlfn.RANK.EQ(B1,A1:A6,B2*0)")]
    [InlineData("C4", "_xlfn.RANK.EQ(B1,A1:A6,B2)")]
    [InlineData("C15", "_xlfn.RANK.AVG(B1,(A1,A4),B2)")]
    public Task RankingChangesFailWithTheSavedContentIntact(string address, string formula) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml";
            var s = SpreadsheetPrintTests.S;
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var cell = doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address);
            cell.SetElementValue(s + "f", formula);
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/ranking.xml", "worksheet", doc);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        var errors = ContentExpectations.Check(path, expected, "calculations");
        Assert.NotEmpty(errors);
        Assert.All(errors, error => Assert.StartsWith(address + ":", error.Replace(" operand-edit probe", "", StringComparison.Ordinal)));
    });
}
