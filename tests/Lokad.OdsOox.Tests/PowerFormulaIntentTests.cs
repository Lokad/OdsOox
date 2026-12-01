using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class PowerFormulaFixture() : SemanticFeatureFixture("power-formulas.ods.xml",
    "features/power-formulas-expectations.json", ["content", "calculations"]);

public sealed class PowerFormulaIntentTests(PowerFormulaFixture fixture) : IClassFixture<PowerFormulaFixture>
{
    [Theory]
    [InlineData("C1", "<0,#NUM!,0)", "<0,#DIV/0!,0)", "calculations")]
    [InlineData("C2", "+0.5", "-0.5", "calculations")]
    [InlineData("D6", ",B6,", ",A6,", "calculations")]
    [InlineData("D8", "_xlfn.ORG.LIBREOFFICE.REGEX(\"0\",\"0\",\"x\")=\"x\"", "TRUE()", "calculations")]
    [InlineData("C1", "-99", "0", "content")]
    public Task PowerResultsRemainIndependentOfSavedValues(string cell, string token, string replacement, string affected)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, affected);

    [Fact]
    public Task ComposedPowerCallsShareOneScope() => fixture.WithCopyAsync((path, _) =>
    {
        using var zip = ZipFile.OpenRead(path);
        var s = SpreadsheetPrintTests.S;
        foreach (var address in new[] { "C7", "D7", "C9" })
        {
            var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address);
            var formula = Assert.Single(cell.Elements(s + "f"));
            Assert.Equal(2, formula.Value.Split("_xlfn.LET(", StringSplitOptions.None).Length);
        }
    });
}
