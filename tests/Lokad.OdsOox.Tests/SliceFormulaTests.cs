using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class SliceFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Fact]
    public async Task TakeKeepsAnEditableColumnCountAndAuthoredResultRange()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=COM.MICROSOFT.TAKE({1;2|3;4|5;6};;[.E2])"
                  table:number-matrix-columns-spanned="2" table:number-matrix-rows-spanned="3"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
            var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("A1:B3", (string?)formula.Attribute("ref"));
            Assert.Equal("17", (string?)cell.Element(S + "v"));
            Assert.Contains("E2", formula.Value, StringComparison.Ordinal);
            Assert.Contains("SIGN(STANDARDIZE(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.TAKE(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task DropAcceptsScalarConditionalsAndSingletonCounts()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.DROP({1;2|3;4|5;6};IF([.D1]>0;1;2);{1})", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("D1", formula.Value, StringComparison.Ordinal);
            Assert.Contains("{1}", formula.Value, StringComparison.Ordinal);
            Assert.Contains("_xlfn.DROP(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ReferenceDataKeepsTheSliceAndWarnsAboutBlankType()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.DROP([.D1:.E4];1;-1)", "float", "17"), "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal("A1", warning.Cell);
        Assert.Contains("empty text", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"));
        var formula = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Contains("D1:E4", formula.Value, StringComparison.Ordinal);
        Assert.Contains("_xlfn.DROP(", formula.Value, StringComparison.Ordinal);
        Assert.Equal("17", (string?)cell.Element(S + "v"));
    }

    [Fact]
    public async Task AbsentCountsProduceAnErrorWithoutExaminingTheReference()
    {
        using var input = Input(Cell("of:=COM.MICROSOFT.TAKE([.D1:.E4];;)", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Contains("_xlfn.SEQUENCE(-1,1)", formula.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.TAKE(", formula.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("TAKE", "#N/A", "error", "1,1,1;2,2,2;3,3,3;3,3,3")]
    [InlineData("DROP", "12", "float", "1,2,3;4,5,6;7,7,7;7,7,7")]
    public async Task CalcVerticalCountsKeepTheFixedLiveResultAndStoredType(string name, string saved,
        string valueType, string projection)
    {
        var source = $"COM.MICROSOFT.{name}([.$A$2:.$C$5]+0;[.$E$2:.$E$3];1)";
        const string generator = "LibreOffice/26.8";
        var message = name + " keeps the two original row-count cells editable. Cells inserted between them are excluded from the target counts.";
        using var strict = WorksheetCountArray(source, 4, generator, valueType, saved);
        await SpreadsheetPrintTests.Reject(strict, ConversionFailure.UnsupportedContent);

        using var input = WorksheetCountArray(source, 4, generator, valueType, saved);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("J1", warning.Cell);
        Assert.Equal(message, warning.Message);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true))
        {
            var cells = Cells(zip).ToDictionary(cell => (string?)cell.Attribute("r") ?? "");
            var anchor = cells["J1"];
            var formula = Assert.IsType<XElement>(anchor.Element(S + "f"));
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Equal("J1:L4", (string?)formula.Attribute("ref"));
            Assert.Equal(saved, (string?)anchor.Element(S + "v"));
            Assert.Equal(valueType == "error" ? "e" : "n", (string?)anchor.Attribute("t"));
            Assert.Equal("0.999999999999995", (string?)cells["E2"].Element(S + "v"));
            Assert.Equal("-0.999999999999995", (string?)cells["E3"].Element(S + "v"));
            Assert.Contains("$A$2:$C$5+0", formula.Value, StringComparison.Ordinal);
            Assert.Contains("$E$2", formula.Value, StringComparison.Ordinal);
            Assert.Contains("$E$3", formula.Value, StringComparison.Ordinal);
            Assert.Contains("SIGN(STANDARDIZE(", formula.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("1E-14", formula.Value, StringComparison.OrdinalIgnoreCase);
            Assert.Contains($"_xlfn.{name}(", formula.Value, StringComparison.Ordinal);
            Assert.Contains("CHOOSE({" + projection + "}", formula.Value, StringComparison.Ordinal);
            Assert.NotNull(zip.GetEntry("xl/metadata.xml"));
        }
    }

    [Theory]
    [InlineData("COM.MICROSOFT.TAKE([.$A$2:.$C$5]+0;[.$E$2:.$E$3];1)", 0, "LibreOffice/26.8")]
    [InlineData("COM.MICROSOFT.TAKE([.$A$2:.$C$5]+0;[.$E$2:.$E$3];1)", 3, "LibreOffice/26.8")]
    [InlineData("COM.MICROSOFT.TAKE([.$A$2:.$C$5]+0;[.$E$2:.$E$3];1)", 4, "Other Spreadsheet/1")]
    [InlineData("COM.MICROSOFT.DROP([.$A$2:.$C$5]+0;[.$F$2:.$G$2];1)", 4, "LibreOffice/26.8")]
    [InlineData("COM.MICROSOFT.DROP([.$A$2:.$C$5];[.$E$2:.$E$3];1)", 4, "LibreOffice/26.8")]
    [InlineData("COM.MICROSOFT.DROP([.$A$2:.$C$5]+0;[.$E$2:.$E$3];2)", 4, "LibreOffice/26.8")]
    [InlineData("ABS(COM.MICROSOFT.TAKE([.$A$2:.$C$5]+0;[.$E$2:.$E$3];1))", 4, "LibreOffice/26.8")]
    public async Task OtherArrayCountProfilesStillRequireCaches(string source, int rows, string generator)
    {
        using var input = WorksheetCountArray(source, rows, generator, "float", "17");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    private static MemoryStream WorksheetCountArray(string source, int rows, string generator, string valueType, string value)
    {
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XNamespace calc = "urn:org:documentfoundation:names:experimental:calc:xmlns:calcext:1.0";
        var cell = new XElement(table + "table-cell", new XAttribute(table + "formula", "of:=" + source),
            new XAttribute(office + "value-type", valueType == "error" ? "string" : valueType));
        if (valueType == "error")
        {
            cell.SetAttributeValue(calc + "value-type", "error");
            cell.SetAttributeValue(office + "string-value", value);
        }
        else { cell.SetAttributeValue(office + "value", value); }
        if (rows != 0)
        {
            cell.SetAttributeValue(table + "number-matrix-columns-spanned", 3);
            cell.SetAttributeValue(table + "number-matrix-rows-spanned", rows);
        }
        var workbook = new XElement(table + "table", new XAttribute(table + "name", "Data"),
            new XElement(table + "table-row",
                new XElement(table + "table-cell", new XAttribute(table + "number-columns-repeated", 9)), cell),
            Row("0.999999999999995"), Row("-0.999999999999995"));
        var result = SpreadsheetStyleTests.Package("", "", workbook.ToString());
        MetadataTestPackages.WithMetadata(result, $"<meta:generator>{generator}</meta:generator>");
        return result;

        XElement Row(string count) => new(table + "table-row",
            new XElement(table + "table-cell", new XAttribute(table + "number-columns-repeated", 4)),
            new XElement(table + "table-cell", new XAttribute(office + "value-type", "float"),
                new XAttribute(office + "value", count)));
    }

    [Theory]
    [InlineData("COM.MICROSOFT.TAKE()", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.DROP(;1)", ConversionFailure.InvalidInput)]
    [InlineData("COM.MICROSOFT.TAKE({1|2};{1|2})", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.DROP({1|2};SQRT([.D1:.D3]))", ConversionFailure.UnsupportedContent)]
    [InlineData("COM.MICROSOFT.TAKE([.$D$1:$Other.$D$2];1)", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(COM.MICROSOFT.DROP({1|2};0))+[.D1:.D2]", ConversionFailure.UnsupportedContent)]
    public async Task DiagnosesMalformedCallsAndUnqualifiedOperands(string source, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + source, "float", "17"), "", "Other");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}
