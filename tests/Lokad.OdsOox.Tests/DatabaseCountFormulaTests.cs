using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DatabaseCountFormulaTests
{
    private const string Literal = "table:use-regular-expressions=\"false\"";
    private const string Wildcard = Literal + " table:use-wildcards=\"true\"";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("DCOUNT", "0", Literal)]
    [InlineData("DCOUNTA", "0.2", Wildcard)]
    [InlineData("DCOUNT", "[.$A$2:.$C$12]", Wildcard)]
    [InlineData("DCOUNTA", "[.$A$2:.$C$12]", Literal)]
    public async Task LegacyOmittedSelectorsUseTheSameRecordCount(string function, string legacy, string settings)
    {
        using var omitted = DatabaseSumFormulaTests.Input(Call(""), settings);
        using var spelled = DatabaseSumFormulaTests.Input(Call(legacy), settings);
        using var expected = await SpreadsheetFormulaTests.Convert(omitted);
        using var actual = await SpreadsheetFormulaTests.Convert(spelled);
        Assert.Equal(expected.ToArray(), actual.ToArray());

        string Call(string field) => $"{function}([.$A$2:.$C$12];{field};[.$G$2:.$I$5])";
    }

    [Theory]
    [InlineData("DCOUNT", Literal)]
    [InlineData("DCOUNTA", Wildcard)]
    public async Task AReferencedSelectorRemainsEditable(string function, string settings)
    {
        using var input = DatabaseSumFormulaTests.Input($"{function}([.$A$2:.$C$12];[.N1];[.$G$2:.$I$5])", settings);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains("N1", formula.Value);
        Assert.Contains("$G$2:$I$5", formula.Value);
    }

    [Fact]
    public async Task TwoWildcardFieldCountsFitInOneFormula()
    {
        using var input = DatabaseSumFormulaTests.Input("DCOUNT([.A2:.C12];2;[.G2:.I5])+DCOUNTA([.A2:.C12];3;[.G2:.I5])", Wildcard);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f"));
        Assert.InRange(formula.Value.Length, 1, 8192);
        Assert.Contains("DCOUNT(A2:C12,2,G2:I5)", formula.Value);
        Assert.Contains("DCOUNTA(A2:C12,3,G2:I5)", formula.Value);
    }

    [Fact]
    public async Task AComputedSelectorSharesTheDatabaseFormulaScope()
    {
        using var input = DatabaseSumFormulaTests.Input("DCOUNT([.A2:.C12];STANDARDIZE(1;POWER(2;-53);1);[.G2:.I5])", Literal);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(SpreadsheetFormulaTests.Cells(zip).Single().Element(S + "f"));
        const string let = "_xlfn.LET(";
        Assert.StartsWith(let, formula.Value, StringComparison.Ordinal);
        Assert.Equal(-1, formula.Value.IndexOf(let, let.Length, StringComparison.Ordinal));
    }
}
