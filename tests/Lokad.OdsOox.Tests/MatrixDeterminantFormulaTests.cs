using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class MatrixDeterminantFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("MDETERM([.A2])", "A2", false)]
    [InlineData("MDETERM([.A2:.B3])+[.G2:.G3]", "A2:B3", false)]
    [InlineData("MDETERM([.A2:.B3]*2)", "A2:B3*2", true)]
    [InlineData("MDETERM([.A2:.B3]*2)+SUM(([.G2:.G3]))", "SUM((G2:G3))", true)]
    [InlineData("MDETERM({TRUE;0|0;TRUE})", "{TRUE,0;0,TRUE}", false)]
    public async Task DeterminantsPreserveOperandShapeAndAuthoredCache(string formula, string operand, bool array)
    {
        using var input = Input(Cell("of:=" + formula, "float", "123"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "c"));
        var native = cell.Element(S + "f");
        Assert.NotNull(native);
        Assert.StartsWith("_xlfn.LET(", native.Value, StringComparison.Ordinal);
        Assert.Contains("MDETERM(1*", native.Value, StringComparison.Ordinal);
        Assert.Contains(operand, native.Value, StringComparison.Ordinal);
        Assert.Equal(array ? "array" : null, (string?)native.Attribute("t"));
        Assert.Equal(array ? "A1" : null, (string?)native.Attribute("ref"));
        Assert.Equal("123", (string?)cell.Element(S + "v"));
    }

    [Theory]
    [InlineData("MDETERM()", ConversionFailure.InvalidInput)]
    [InlineData("MDETERM([.A2]~[.B2])", ConversionFailure.UnsupportedContent)]
    [InlineData("MDETERM([.A2:.B3]*2)+[.G2:.G3]", ConversionFailure.UnsupportedContent)]
    [InlineData("MDETERM([.A2:.B3]*2)+SUM([.G2:.G3]+1)", ConversionFailure.UnsupportedContent)]
    [InlineData("MDETERM([.A2:.B3]*2)+SUM(([.G2:.G3])+1)", ConversionFailure.UnsupportedContent)]
    public async Task DeterminantsRequireOneRectangularOperand(string formula, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + formula, "float", "123"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }

    [Fact]
    public async Task RelativeDeterminantsInDefinedNamesAreDiagnosed()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row><table:table-cell table:formula="of:=LiveDeterminant" office:value-type="float" office:value="123"/></table:table-row>
            </table:table>
            <table:named-expressions>
              <table:named-expression table:name="LiveDeterminant" table:base-cell-address="$Data.$A$1"
                table:expression="of:=MDETERM([.$A$2])"/>
            </table:named-expressions>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }
}
