using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class XnpvFormulaFixture() : SemanticFeatureFixture("xnpv-formulas.ods.xml",
    "features/xnpv-formulas-expectations.json", ["content", "bindings"]);

public sealed class XnpvFormulaIntentTests(XnpvFormulaFixture fixture) : IClassFixture<XnpvFormulaFixture>
{
    [Theory]
    [InlineData(",A1,", ",A2,", "bindings", "content")]
    [InlineData("'Payments'!$A$1:$A$3", "'Payments'!$A$1:$A$2", "bindings", "content")]
    [InlineData("'Payments'!$B$1:$B$3", "'Payments'!$C$1:$C$3", "bindings", "content")]
    [InlineData("-8.8", "0", "content", "bindings")]
    public Task SavedValuesAndLiveReferencesHaveIndependentChecks(string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, "B1", token, replacement, changed, unchanged);

    [Fact]
    public Task CashFlowSchedulesUseSingleCellArrayEvaluation()
        => fixture.WithCopyAsync((path, _) =>
        {
            using var package = ZipFile.OpenRead(path);
            var worksheet = SpreadsheetConversionTests.ReadXml(package, "xl/worksheets/sheet1.xml");
            var s = SpreadsheetPrintTests.S;
            Assert.All(worksheet.Descendants(s + "f"), formula =>
            {
                Assert.Equal("array", (string?)formula.Attribute("t"));
                Assert.Equal((string?)formula.Parent!.Attribute("r"), (string?)formula.Attribute("ref"));
            });
        });
}
