using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class OffsetFormulaTests
{
    [Fact]
    public async Task NamedOffsetKeepsCallerBoundsAndWorksheetScope()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Entry">
              <table:table-row><table:table-cell table:formula="of:=SUM(Moving)" office:value-type="float" office:value="17"/></table:table-row>
              <table:named-expressions>
                <table:named-expression table:name="Moving" table:base-cell-address="$Entry.$B$6"
                  table:expression="of:=OFFSET([$Data.C6];0;0)"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="Moving" table:base-cell-address="$Entry.$B$6"
                table:expression="of:=OFFSET([.A6:.A7];0;0)"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var names = workbook.Descendants(s + "definedName").Where(name => (string?)name.Attribute("name") == "Moving").ToArray();
            Assert.Equal(2, names.Length);
            var global = Assert.Single(names, name => name.Attribute("localSheetId") is null);
            var local = Assert.Single(names, name => (string?)name.Attribute("localSheetId") == "0");
            Assert.Equal("OFFSET(INDIRECT(IF(OR(COLUMN()<=1,ROW()>1048575),\"\",\"RC[-1]:R[1]C[-1]\"),FALSE()),0,0)", global.Value);
            Assert.Equal("OFFSET(INDEX('Data'!$A$1:$XFD$1048576,ROW(),IF(COLUMN()+1>16384,16385,COLUMN()+1)),0,0)", local.Value);
            Assert.Equal("SUM(Moving)", Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(s + "f")?.Value);
        });
    }

    [Theory]
    [InlineData("SUM(OFFSET([.B2:.C3];1;0;;2))", "SUM(OFFSET(B2:C3,1,0,,2))")]
    [InlineData("ISREF(OFFSET([.B2];0;0;-2;1))", "ISREF(OFFSET(B2,0,0,0,1))")]
    [InlineData("ISREF(OFFSET(OFFSET([.B2];;1);-1;))", "ISREF(OFFSET(OFFSET(B2,0,1),-1,0))")]
    public async Task NativeOffsetKeepsTheReferenceAndOptionalDimensionSlots(string authored, string expected)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            Assert.Equal(expected, cell.Element(SpreadsheetPrintTests.S + "f")?.Value);
            Assert.Equal("17", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        });
    }

    [Fact]
    public async Task EightLiveCoordinatesKeepNestedOffsetsWithinTheFormulaLimit()
    {
        const string authored = "SUM(OFFSET(OFFSET([.B2:.C3];[.A2];[.A3];[.A4];[.A5]);[.A6];[.A7];[.A8];[.A9]))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            var formula = cell.Element(SpreadsheetPrintTests.S + "f")!.Value;
            Assert.StartsWith("SUM(OFFSET(OFFSET(B2:C3,", formula, StringComparison.Ordinal);
            Assert.DoesNotContain("_xlfn.LET(", formula, StringComparison.Ordinal);
            Assert.All(Enumerable.Range(2, 8), row => Assert.Contains($"A{row}", formula, StringComparison.Ordinal));
            Assert.InRange(formula.Length, 1, 8192);
        });
    }

    [Fact]
    public async Task IndependentGeneratedCoordinateScopesRequireLossPermission()
    {
        const string authored = "OFFSET([.A2];IF([.A2]>3;2;1);IF([.B2]>3;1;0))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + authored, "float", "17"), "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("OFFSET with multiple generated formula scopes", diagnostic.Message, StringComparison.Ordinal);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var cell = Assert.Single(SpreadsheetFormulaTests.Cells(package));
        Assert.Null(cell.Element(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("17", cell.Element(SpreadsheetPrintTests.S + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }
}
