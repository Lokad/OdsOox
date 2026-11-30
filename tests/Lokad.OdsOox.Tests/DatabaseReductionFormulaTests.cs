using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DatabaseReductionFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Literal = "table:use-regular-expressions=\"false\" table:use-wildcards=\"false\"";
    private const string Wildcard = "table:use-regular-expressions=\"false\" table:use-wildcards=\"true\"";

    [Theory]
    [InlineData("IFERROR(DAVERAGE([.A2:.C12];[.F1];[.G2:.G3]);99)", Wildcard)]
    [InlineData("IF([.F2];DPRODUCT([.A2:.C12];[.F1];[.G2:.G3]);0)", Literal)]
    [InlineData("SUM(DMAX([.A2:.C12];2;[.G2:.G3]);DMIN([.A2:.C12];3;[.H5:.H6]))", Wildcard)]
    public async Task ComposedDatabaseReductionsRetainLiveWorksheetReferences(string expression, string settings)
    {
        using var input = DatabaseSumFormulaTests.Input(expression, settings);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = SpreadsheetFormulaTests.Cells(package).Single();
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("A2:C12", formula.Value);
        Assert.Contains("G2:G3", formula.Value);
        Assert.Contains("MMULT(", formula.Value);
        if (expression.StartsWith("SUM(", StringComparison.Ordinal)) { Assert.Contains("H5:H6", formula.Value); }
        else { Assert.Contains("F1", formula.Value); }
    }

    [Fact]
    public async Task LiteralConditionalCanSelectEitherDatabaseReductionOnRecalculation()
    {
        const string expression = "IF([.F2]>0;DPRODUCT([.A2:.C12];2;[.G2:.G3]);DMIN([.A2:.C12];2;[.H5:.H6]))";
        using var input = DatabaseSumFormulaTests.Input(expression, Literal);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = SpreadsheetFormulaTests.Cells(package).Single().Element(S + "f")?.Value;
        Assert.StartsWith("_xlfn.LET(", formula);
        Assert.Contains("G2:G3", formula);
        Assert.Contains("H5:H6", formula);
    }
}
