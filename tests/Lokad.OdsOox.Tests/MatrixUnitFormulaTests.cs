using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class MatrixUnitFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("SUM(MUNIT([.A2]))", "A2")]
    [InlineData("ROWS(MUNIT(3-2^-51))", "STANDARDIZE(")]
    [InlineData("TYPE(MUNIT([.A2]))", "TYPE(_xlfn.MUNIT(")]
    public async Task UnitMatricesUseLiveScalarDimensions(string formula, string expected)
    {
        using var input = Input(Cell("of:=" + formula, "float", "123"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c"));
        var expression = (string?)cell.Element(S + "f");
        Assert.NotNull(expression);
        Assert.Contains("_xlfn.MUNIT(", expression, StringComparison.Ordinal);
        Assert.Contains(expected, expression, StringComparison.Ordinal);
        Assert.Equal("123", (string?)cell.Element(S + "v"));
    }

    [Theory]
    [InlineData("MUNIT()", ConversionFailure.InvalidInput)]
    [InlineData("MUNIT([.A2:.A4])", ConversionFailure.UnsupportedContent)]
    public async Task UnitMatrixDimensionsHaveAQualifiedArityAndShape(string formula, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + formula, "float", "123"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}
