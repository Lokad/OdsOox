using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class VariableBalanceFormulaFixture() : SemanticFeatureFixture("variable-balance-depreciation.ods.xml",
    "features/variable-balance-depreciation-expectations.json", ["content", "bindings"]);

public sealed class VariableBalanceFormulaIntentTests(VariableBalanceFormulaFixture fixture)
    : IClassFixture<VariableBalanceFormulaFixture>
{
    [Theory]
    [InlineData("B1", "A6", "A4", "bindings", "content")]
    [InlineData("B1", "A7", "A10", "bindings", "content")]
    [InlineData("C2", "4.5E-193", "0", "content", "bindings")]
    [InlineData("B8", "'Asset Input Value Schedule 2026'!A7", "'Asset Input Value Schedule 2026'!A6", "bindings", "content")]
    [InlineData("B10", "'Asset Input Value Schedule 2026'!A1:A2", "'Asset Input Value Schedule 2026'!A1:A3", "bindings", "content")]
    [InlineData("B11", "'Asset Input Value Schedule 2026'!$C$8", "'Asset Input Value Schedule 2026'!$C$9", "bindings", "content")]
    [InlineData("B12", "'Asset Input Value Schedule 2026'!$A$6", "'Asset Input Value Schedule 2026'!$A$5", "bindings", "content")]
    public Task SavedValuesAndLiveOperandsHaveIndependentChecks(string cell, string token, string replacement, string changed, string unchanged)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed, unchanged);

    [Fact]
    public Task SearchRecalculatesAsAnArrayInScalarAndComposedFormulas() => fixture.WithCopyAsync((path, _) =>
    {
        using var package = ZipFile.OpenRead(path);
        using var sheet = package.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var document = XDocument.Load(sheet);
        var ns = document.Root!.Name.Namespace;
        var formulas = document.Descendants(ns + "c").Where(cell => ((string?)cell.Attribute("r"))?.StartsWith('B') == true)
            .ToDictionary(cell => (string)cell.Attribute("r")!, cell => cell.Element(ns + "f")!);
        foreach (var address in new[] { "B1", "B3", "B7", "B8", "B9", "B10", "B11", "B12" })
        {
            Assert.Equal("array", (string?)formulas[address].Attribute("t"));
            Assert.Equal(address, (string?)formulas[address].Attribute("ref"));
        }
        Assert.Equal(formulas["B1"].Value, formulas["B7"].Value);
    });
}
