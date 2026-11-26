using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class OffsetFormulaTests
{
    [Fact]
    public async Task RelativeOffsetListRebasesOneFormulaForARepeatedBinding()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$D$2"
                table:condition="of:cell-content-is-in-list(OFFSET([.A2];0;0;3;1))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Other">
              <table:table-row><table:table-cell/></table:table-row>
              <table:table-row table:number-rows-repeated="2">
                <table:table-cell table:number-columns-repeated="3"/>
                <table:table-cell table:number-columns-repeated="2" table:content-validation-name="List"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            var rule = Assert.Single(sheet.Descendants(s + "dataValidation"));
            Assert.Equal("D2:E3", (string?)rule.Attribute("sqref"));
            Assert.Equal("OFFSET(A2,0,0,3,1)", rule.Element(s + "formula1")?.Value);
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.Empty(workbook.Descendants(s + "definedName"));
        });
    }

    [Fact]
    public async Task RelativeOffsetListChecksTheLastRepeatedCellForGridOverflow()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(OFFSET([.B1];0;0;2;1))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:number-columns-repeated="16382"/>
              <table:table-cell table:number-columns-repeated="2" table:content-validation-name="List"
                office:value-type="float" office:value="17"/>
            </table:table-row></table:table>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("outside the worksheet grid", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        var s = SpreadsheetPrintTests.S;
        Assert.Empty(sheet.Descendants(s + "dataValidation"));
        Assert.Equal(["XFC1", "XFD1"], sheet.Descendants(s + "c").Select(cell => (string?)cell.Attribute("r")));
        Assert.Equal(["17", "17"], sheet.Descendants(s + "v").Select(value => value.Value));
    }

    [Fact]
    public async Task OffsetListsRequireOneAxisAfterApplyingDimensions()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(OFFSET([$Entry.$A$1:.$B$2];0;0))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task AbsoluteOffsetListUsesTheFirstSheetAsTheDefaultBase()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List"
                table:condition="of:cell-content-is-in-list(OFFSET([$Data.$A$1];0;0;2;1))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Data"><table:table-row>
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var definition = Assert.Single(workbook.Descendants(s + "definedName"));
            Assert.Equal("0", (string?)definition.Attribute("localSheetId"));
            Assert.Equal("OFFSET('Data'!$A$1,0,0,2,1)", definition.Value);
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            var rule = Assert.Single(sheet.Descendants(s + "dataValidation"));
            Assert.Equal("'Entry'!_OdsOox.ValidationRange1", rule.Element(s + "formula1")?.Value);
        });
    }

    [Fact]
    public async Task OffsetListResolvesItsNamedAnchorOnTheValidationBaseSheet()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$B$1"
                table:condition="of:cell-content-is-in-list(OFFSET(ListHead;0;0;2;1))"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="ListHead" table:cell-range-address="$Data.$A$1" table:base-cell-address="$Entry.$B$1"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Data">
              <table:table-row><table:table-cell table:content-validation-name="List"/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="ListHead" table:cell-range-address="$Data.$B$1" table:base-cell-address="$Data.$A$1"/>
              </table:named-expressions>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var names = workbook.Descendants(s + "definedName").ToLookup(name => (string?)name.Attribute("name"));
            var source = Assert.Single(names["_OdsOox.ValidationRange1"]);
            Assert.Equal("0", (string?)source.Attribute("localSheetId"));
            Assert.Equal("OFFSET('Entry'!_OdsOox.ValidationRange2,0,0,2,1)", source.Value);
            var anchor = Assert.Single(names["_OdsOox.ValidationRange2"]);
            Assert.Equal("0", (string?)anchor.Attribute("localSheetId"));
            Assert.Equal("'Entry'!ListHead", anchor.Value);
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            var rule = Assert.Single(sheet.Descendants(s + "dataValidation"));
            Assert.Equal("'Entry'!_OdsOox.ValidationRange1", rule.Element(s + "formula1")?.Value);
        });
    }

    [Fact]
    public async Task ComputedOffsetListUsesEachBindingSheetForItsGeometry()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$D$2"
                table:condition="of:cell-content-is-in-list(OFFSET([.A2];0;0;IF([.A$8]&gt;2;3;2);1))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Choices">
              <table:table-row><table:table-cell/></table:table-row>
              <table:table-row table:number-rows-repeated="2">
                <table:table-cell table:number-columns-repeated="3"/>
                <table:table-cell table:number-columns-repeated="2" table:content-validation-name="List"/>
              </table:table-row>
            </table:table>
            <table:table table:name="Reserve">
              <table:table-row><table:table-cell/></table:table-row>
              <table:table-row>
                <table:table-cell table:number-columns-repeated="4"/>
                <table:table-cell table:content-validation-name="List"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            const string helper = "_OdsOox.ValidationRange1.Geometry1";
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var definitions = workbook.Descendants(s + "definedName").ToArray();
            Assert.Equal(["1", "2"], definitions.Select(name => (string?)name.Attribute("localSheetId")));
            Assert.All(definitions, definition =>
            {
                Assert.Equal(helper, (string?)definition.Attribute("name"));
                Assert.StartsWith("_xlfn.LET(", definition.Value);
                Assert.Contains("INDIRECT(IF(COLUMN()<=3,\"\",\"R8C[-3]\"),FALSE())", definition.Value);
            });
            var choices = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            var reserve = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet3.xml");
            var shared = Assert.Single(choices.Descendants(s + "dataValidation"));
            Assert.Equal("D2:E3", (string?)shared.Attribute("sqref"));
            Assert.Equal($"OFFSET(A2,0,0,{helper},1)", shared.Element(s + "formula1")?.Value);
            var single = Assert.Single(reserve.Descendants(s + "dataValidation"));
            Assert.Equal("E2", (string?)single.Attribute("sqref"));
            Assert.Equal($"OFFSET(B2,0,0,{helper},1)", single.Element(s + "formula1")?.Value);
        });
    }

    [Fact]
    public async Task AbsoluteComputedOffsetListKeepsAnInlineReferenceToTheScalarName()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$B$1"
                table:condition="of:cell-content-is-in-list(OFFSET([$Data.$A$1];0;0;IF([$Entry.$C$1]&gt;2;3;2);1))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Choices"><table:table-row>
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            const string helper = "_OdsOox.ValidationRange1.Geometry1";
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var name = Assert.Single(workbook.Descendants(s + "definedName"));
            Assert.Equal("1", (string?)name.Attribute("localSheetId"));
            Assert.Equal(helper, (string?)name.Attribute("name"));
            Assert.Contains("'Entry'!$C$1", name.Value);
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            var rule = Assert.Single(sheet.Descendants(s + "dataValidation"));
            Assert.Equal($"OFFSET('Data'!$A$1,0,0,{helper},1)", rule.Element(s + "formula1")?.Value);
        });
    }

    [Fact]
    public async Task ComputedOffsetListWithRelativeGeometryOnAFixedSheetRequiresLossPermission()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(OFFSET([.A1];0;0;IF([$Data.A$8]&gt;2;3;2);1))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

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
    [InlineData("SUM(OFFSET(DataGrid;0;1;;1))", "SUM(OFFSET(DataGrid,0,1,,1))")]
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
    public async Task OffsetRejectsDirectScalarAnchors()
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=OFFSET(1;0;0)", "float", "17"), "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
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
