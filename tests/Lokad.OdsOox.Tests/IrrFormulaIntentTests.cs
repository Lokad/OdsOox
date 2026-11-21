using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class IrrFormulaFixture() : SemanticFeatureFixture("irr-formulas.ods.xml",
    "features/irr-formulas-expectations.json", ["content", "bindings"]);

public sealed class IrrFormulaIntentTests(IrrFormulaFixture fixture) : IClassFixture<IrrFormulaFixture>
{
    [Theory]
    [InlineData("B1", ",A1,", ",A2,", "bindings", "content")]
    [InlineData("B3", "TRUNC(A3)", "TRUNC(A2)", "bindings", "content")]
    [InlineData("B3", ",_xlpm.i_f,_xlfn._xlws.FILTER(", ",_xlpm.i_a,_xlfn._xlws.FILTER(", "bindings", "content")]
    [InlineData("B5", "'Payments'!$A$8:$B$9", "'Payments'!$A$8:$A$9", "bindings", "content")]
    [InlineData("B1", "0.1", "0", "content", "bindings")]
    public Task SavedValuesAndLiveReferencesHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);

    [Fact]
    public Task EachSolverUsesArrayEvaluationInItsOwnCell()
        => fixture.WithCopyAsync((path, _) =>
        {
            using var package = ZipFile.OpenRead(path);
            var cells = SpreadsheetFormulaTests.Cells(package);
            var s = SpreadsheetPrintTests.S;
            foreach (var cell in cells.Where(cell => cell.Element(s + "f") is not null))
            {
                var formula = Assert.IsType<XElement>(cell.Element(s + "f"));
                Assert.Equal("array", (string?)formula.Attribute("t"));
                Assert.Equal((string?)cell.Attribute("r"), (string?)formula.Attribute("ref"));
            }
        });
}
