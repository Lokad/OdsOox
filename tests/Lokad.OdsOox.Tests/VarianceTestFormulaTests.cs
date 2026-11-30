using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class VarianceTestFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task VarianceTestKeepsTypedAndTinySamplesInsideAConditionalFormula()
    {
        const string formula = "IF([.A2]>1;COM.MICROSOFT.F.TEST({1;TRUE;\"3\";5};{0;1E-160;2E-160});0)";
        using var input = Input(Cell("of:=" + formula, "float", "0.25"), "");
        using var output = await Convert(input);
        await Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(package), candidate => candidate.Element(S + "f") is not null);
        var expression = cell.Element(S + "f");
        Assert.NotNull(expression);
        Assert.Equal("array", (string?)expression.Attribute("t"));
        Assert.StartsWith("_xlfn.LET(", expression.Value);
        Assert.DoesNotContain("_xlfn.LET(", expression.Value["_xlfn.LET(".Length..]);
        Assert.Contains("{1,TRUE,\"3\",5}", expression.Value);
        Assert.Contains("POWER(2,537)", expression.Value);
        Assert.Contains("FDIST(", expression.Value);
        Assert.Equal("0.25", (string?)cell.Element(S + "v"));
    }
}
