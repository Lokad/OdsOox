using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class IntegerReductionFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("GCD([.$A$1];[.$B$1])", "$A$1", "$B$1", false)]
    [InlineData("LCM([.$A$1];[.$B$1])", "$A$1", "$B$1", false)]
    [InlineData("GCD([.$A$1:.$A$1];36)", "$A$1:$A$1", "36", true)]
    [InlineData("LCM([.$A$1:.$B$1]~[.$D$1:.$E$1])", "$A$1:$B$1", "$D$1:$E$1", true)]
    [InlineData("GCD({24;36|60;12};36)", "{24,36;60,12}", "36", true)]
    [InlineData("GCD(LCM(24;36);18)", "_xlpm.ir0_", "_xlpm.ir1_", false)]
    [InlineData("LCM(24;;36;48;60)", "24", "60", false)]
    public async Task IntegerSequencesRetainLiveInputsAndTheirSavedCache(string source, string first, string second, bool reduce)
    {
        using var input = Input(Cell("of:=" + source, "float", "123"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Cells(zip));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Equal("123", cell.Element(S + "v")?.Value);
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("A1", (string?)formula.Attribute("ref"));
        Assert.Contains(first, formula.Value, StringComparison.Ordinal);
        Assert.Contains(second, formula.Value, StringComparison.Ordinal);
        Assert.Contains("GCD(", formula.Value, StringComparison.Ordinal);
        Assert.Equal(reduce, formula.Value.Contains("_xlfn.REDUCE(", StringComparison.Ordinal));
        Assert.DoesNotContain("ISFORMULA(0)", formula.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GCD()", ConversionFailure.InvalidInput)]
    [InlineData("LCM()", ConversionFailure.InvalidInput)]
    [InlineData("GCD({1;\"2\"})", ConversionFailure.UnsupportedContent)]
    [InlineData("LCM({2.5;3})", ConversionFailure.UnsupportedContent)]
    public async Task MalformedCallsAndUnmappedMatricesAreDiagnosed(string formula, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + formula, "float", "123"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}
