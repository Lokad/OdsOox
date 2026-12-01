using System.IO.Compression;
using System.Text.RegularExpressions;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetMeanTests
{
    [Theory]
    [InlineData("GEOMEAN()", ConversionFailure.InvalidInput)]
    [InlineData("HARMEAN(1;;8)", ConversionFailure.InvalidInput)]
    [InlineData("GEOMEAN((([.A1]~[.A2])![.A3]))", ConversionFailure.UnsupportedContent)]
    [InlineData("HARMEAN([$First.A1:$Last.A1])", ConversionFailure.UnsupportedContent)]
    public async Task InvalidOrUnrepresentableSamplesUseTheFormulaLossPolicy(string formula, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(formula);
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

    [Theory]
    [InlineData("GEOMEAN", 255)] [InlineData("HARMEAN", 255)]
    [InlineData("GEOMEAN", 256)] [InlineData("HARMEAN", 256)]
    public async Task LiteralSequenceUsesTheNativeArgumentLimit(string function, int count)
    {
        var operands = Enumerable.Repeat("4", count).ToArray();
        using var input = Source(function + "(" + string.Join(';', operands) + ")");
        if (count == 256)
        {
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedInput);
            return;
        }
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(SpreadsheetPrintTests.S + "f") ?? throw new InvalidDataException();
        Assert.Contains("{" + string.Join(',', operands) + "}", formula.Value, StringComparison.Ordinal);
        Assert.Equal("array", (string?)formula.Attribute("t"));
    }

    private static MemoryStream Source(string formula)
        => SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + formula, "float", "987.125"), "", "First", "Last");
}

public sealed class MeanFixture() : SemanticFeatureFixture("geometric-harmonic-means.ods.xml", "features/geometric-harmonic-means-expectations.json", ["content", "calculations"]);

public sealed class MeanIntentTests(MeanFixture fixture) : IClassFixture<MeanFixture>
{
    [Theory]
    [InlineData("C2", @"(\.low)=0,0,", "$1=1,0,")]
    [InlineData("C22", @"[\w.]+\.low/IF\(", "1/IF(")]
    public Task ChangedZeroOrScalingRuleFailsOnlyCalculationIntent(string address, string pattern, string replacement)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/worksheets/sheet1.xml";
                var s = SpreadsheetPrintTests.S;
                var doc = SpreadsheetConversionTests.ReadXml(zip, part);
                var formula = doc.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address)
                    .Element(s + "f") ?? throw new InvalidDataException();
                var before = formula.Value;
                formula.Value = Regex.Replace(before, pattern, replacement, RegexOptions.CultureInvariant);
                Assert.NotEqual(before, formula.Value);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", part, "xl/worksheets/means.xml", "worksheet", doc);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            var errors = ContentExpectations.Check(path, expected, "calculations");
            Assert.NotEmpty(errors);
            Assert.All(errors, error => Assert.StartsWith(address + ":", error.Replace(" operand-edit probe", "", StringComparison.Ordinal)));
        });
}
