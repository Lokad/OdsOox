using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class DatabaseGetFormulaTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Literal = "table:use-regular-expressions=\"false\"";
    private const string Record = "DGET([$Data.$A$2:.$C$12];[$Data.$N$1];[$Data.$G$2:.$G$3])";

    [Fact]
    public async Task ConditionalDatabaseRetrievalUsesOneScopeForEitherSelectedValue()
    {
        const string source = "IF([.F2]>0;DGET([.A2:.C12];2;[.G2:.G3]);DGET([.A2:.C12];3;[.H5:.H6]))";
        using var input = DatabaseSumFormulaTests.Input(source, Literal + " table:use-wildcards=\"true\"");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = Assert.IsType<XElement>(SpreadsheetFormulaTests.Cells(package).Single().Element(S + "f"));
        Assert.StartsWith("_xlfn.LET(", formula.Value);
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Contains("G2:G3", formula.Value);
        Assert.Contains("H5:H6", formula.Value);
    }

    [Theory]
    [InlineData("of:=", "", "")]
    [InlineData("record:=", " ((", "))")]
    public async Task NamedRecordIsClassifiedOnceDespiteAnEarlierWorksheetCaller(string prefix, string before, string after)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:calculation-settings {Literal}/>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:formula="of:=TYPE(Record_Value)" office:value-type="float" office:value="2"/>
            </table:table-row></table:table>
            <table:named-expressions xmlns:record="urn:oasis:names:tc:opendocument:xmlns:of:1.2">
              <table:named-expression table:name="Record_Value" table:base-cell-address="$Data.$A$1"
                  table:expression="{prefix}{before}{Record}{after}"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var formula = SpreadsheetFormulaTests.Cells(package).Single().Element(S + "f");
        Assert.Equal("TYPE(Record_Value)", formula?.Value);
        var workbookPart = Assert.IsType<ZipArchiveEntry>(package.GetEntry("xl/workbook.xml"));
        using var stream = workbookPart.Open();
        var name = Assert.Single(XDocument.Load(stream).Descendants(S + "definedName"));
        Assert.Contains("LOOKUP(1,{1},_xlfn.VSTACK(", name.Value);
        Assert.Contains("$N$1", name.Value);
    }
}
