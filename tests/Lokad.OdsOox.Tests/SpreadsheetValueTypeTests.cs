using System.IO.Compression;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ValueTypeFixture() : SemanticFeatureFixture(
    "value-type.ods.xml", "features/value-type-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetValueTypeTests(ValueTypeFixture fixture) : IClassFixture<ValueTypeFixture>
{
    [Fact]
    public Task AnOperandEditDetectsMisclassificationWhileTheCacheRemainsIntact()
        => fixture.WithCopyAsync((path, expected) =>
        {
            const string sheet = "xl/worksheets/sheet1.xml";
            var ns = SpreadsheetPrintTests.S;
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var xml = SpreadsheetFormulaTests.Read(zip, sheet);
                var cell = xml.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "C1");
                var formula = cell.Element(ns + "f") ?? throw new InvalidDataException("The type formula is missing.");
                const string native = "TYPE(B1)";
                Assert.Contains(native, formula.Value, StringComparison.Ordinal);
                formula.Value = formula.Value.Replace(native, "IF(ISLOGICAL(B1),2,TYPE(B1))", StringComparison.Ordinal);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", sheet, "xl/worksheets/active.xml", "worksheet", xml);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.Single(ContentExpectations.Check(path, expected, "calculations"));
        });
}

public sealed class SpreadsheetValueTypeArgumentTests
{
    [Theory]
    [InlineData("TYPE()", ConversionFailure.InvalidInput)]
    [InlineData("TYPE(1;2)", ConversionFailure.InvalidInput)]
    [InlineData("TYPE([.A1]~[.A2])", ConversionFailure.UnsupportedContent)]
    public async Task TypeRequiresOneQualifiedValue(string expression, ConversionFailure failure)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "1"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output,
            new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(0, budget.Current);
    }
}
