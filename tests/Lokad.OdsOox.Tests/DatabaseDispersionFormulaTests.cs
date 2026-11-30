using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DatabaseDispersionFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public async Task TypeDoesNotExpandAWildcardDeviationNameAsAReference()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:use-regular-expressions="false" table:use-wildcards="true"/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=TYPE(FilteredDeviation)" office:value-type="float" office:value="1"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="FilteredDeviation" table:base-cell-address="$Data.$A$1"
                  table:expression="of:=DSTDEVP([$Data.$A$2:.$C$12];2;[$Data.$G$2:.$G$3])"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = SpreadsheetFormulaTests.Cells(package).Single().Element(S + "f");
        Assert.Equal("TYPE(FilteredDeviation)", formula?.Value);
        var workbook = Assert.IsType<ZipArchiveEntry>(package.GetEntry("xl/workbook.xml"));
        using var part = workbook.Open();
        var name = Assert.Single(XDocument.Load(part).Descendants(S + "definedName"));
        Assert.Contains("$G$2:$G$3", name.Value);
        Assert.Contains("SQRT(", name.Value);
    }
}
