using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class XirrFormulaFixture() : SemanticFeatureFixture("xirr-formulas.ods.xml",
    "features/xirr-formulas-expectations.json", ["content", "bindings"]);

public sealed class XirrFormulaIntentTests(XirrFormulaFixture fixture) : IClassFixture<XirrFormulaFixture>
{
    [Theory]
    [InlineData("B1", "'Payments'!$B$1:$B$3", "'Payments'!$B$1:$B$2", "bindings", "content")]
    [InlineData("C2", ",A2,", ",A1,", "bindings", "content")]
    [InlineData("B3", "-0.75", "0", "content", "bindings")]
    public Task SavedValuesAndLiveReferencesHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);

    [Fact]
    public Task ComposedSolversUseOneCellArrayEvaluation()
        => fixture.WithCopyAsync((path, _) =>
        {
            using var package = ZipFile.OpenRead(path);
            var s = SpreadsheetPrintTests.S;
            var cell = SpreadsheetFormulaTests.Cells(package).Single(cell => (string?)cell.Attribute("r") == "D1");
            var formula = Assert.IsType<XElement>(cell.Element(s + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("D1", (string?)formula.Attribute("ref"));
        });
}
