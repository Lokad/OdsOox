using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DirectedRoundingFormulaFixture() : SemanticFeatureFixture("directed-rounding-formulas.ods.xml",
    "features/directed-rounding-formulas-expectations.json", ["content", "calculations"]);

public sealed class DirectedRoundingFormulaIntentTests(DirectedRoundingFormulaFixture fixture) : IClassFixture<DirectedRoundingFormulaFixture>
{
    [Theory]
    [InlineData("D1", ",C1,", ",0,", "calculations")]
    [InlineData("D1", "SIGN(_xlpm.dr.nval)<>SIGN(_xlpm.dr.sval)", "FALSE()", "calculations")]
    [InlineData("D2", "IF(_xlpm.dr.ratio<0.1,_xlpm.dr.ratio,_xlpm.dr.aapx)", "_xlpm.dr.ratio", "calculations")]
    [InlineData("D5", "IF(_xlpm.dr.sval=0,#VALUE!", "IF(_xlpm.dr.sval=0,0", "calculations")]
    [InlineData("D1", "-99", "-12", "content")]
    public Task PreserveLiveDirectionsAndIndependentSavedValues(string cell, string token, string replacement, string changed)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, changed);

    [Fact]
    public void WritesAnExactIntegralBoundaryForEachRoundingFunction()
    {
        using var output = new MemoryStream(fixture.CopyOutput(), writable: false);
        using var archive = new ZipArchive(output, ZipArchiveMode.Read);
        var sheet = SpreadsheetConversionTests.ReadXml(archive, "xl/worksheets/sheet1.xml");
        var s = SpreadsheetPrintTests.S;
        string[] boundaryCells = ["D8", "E8", "F8", "G8"];
        var formulas = sheet.Descendants(s + "c").Where(cell => boundaryCells.Contains((string?)cell.Attribute("r")))
            .Select(cell => Assert.IsType<XElement>(cell.Element(s + "f")).Value).ToArray();
        Assert.Equal(boundaryCells.Length, formulas.Length);
        Assert.All(formulas, formula => Assert.Contains("POWER(2,52)", formula, StringComparison.Ordinal));
    }
}
