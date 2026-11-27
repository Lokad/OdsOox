using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class OffsetFormulaTests
{
    [Theory]
    [InlineData("")]
    [InlineData("table:base-cell-address=\"$Entry.$A$1\"")]
    public async Task IdenticalOffsetSourcesShareNamesAcrossIndependentRules(string basis)
    {
        const string condition = "of:cell-content-is-in-list(OFFSET(ListHead;0;0;2;1))";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Unused" {{basis}} table:condition="{{condition}}"/>
              <table:content-validation table:name="Allow" {{basis}} table:condition="{{condition}}">
                <table:help-message table:display="true"><text:p>Choose a value.</text:p></table:help-message>
              </table:content-validation>
              <table:content-validation table:name="Reject" {{basis}} table:condition="{{condition}}" table:allow-empty-cell="false">
                <table:error-message table:display="true" table:message-type="warning"><text:p>Value required.</text:p></table:error-message>
              </table:content-validation>
              <table:content-validation table:name="AlsoReject" {{basis}} table:condition="{{condition}}" table:allow-empty-cell="false">
                <table:error-message table:display="true" table:message-type="warning"><text:p>Value required.</text:p></table:error-message>
              </table:content-validation>
              <table:content-validation table:name="OtherBase" table:base-cell-address="$Data.$A$1" table:condition="{{condition}}"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row><table:table-cell table:content-validation-name="Allow"/></table:table-row>
              <table:table-row><table:table-cell table:content-validation-name="Reject"/></table:table-row>
              <table:table-row><table:table-cell table:content-validation-name="AlsoReject"/></table:table-row>
              <table:table-row><table:table-cell table:content-validation-name="OtherBase"/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="ListHead" table:cell-range-address="$Data.$A$1" table:base-cell-address="$Entry.$A$1"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Data">
              <table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="ListHead" table:cell-range-address="$Data.$B$1" table:base-cell-address="$Data.$A$1"/>
              </table:named-expressions>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var hidden = workbook.Descendants(s + "definedName").Where(name => (string?)name.Attribute("hidden") == "1").ToArray();
            Assert.Equal(4, hidden.Length);
            var entrySource = Assert.Single(hidden, name => (string?)name.Attribute("localSheetId") == "0" && name.Value.StartsWith("OFFSET(", StringComparison.Ordinal));
            var dataSource = Assert.Single(hidden, name => (string?)name.Attribute("localSheetId") == "1" && name.Value.StartsWith("OFFSET(", StringComparison.Ordinal));
            Assert.Single(hidden, name => (string?)name.Attribute("localSheetId") == "0" && name.Value == "'Entry'!ListHead");
            Assert.Single(hidden, name => (string?)name.Attribute("localSheetId") == "1" && name.Value == "'Data'!ListHead");
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var rules = sheet.Descendants(s + "dataValidation").ToArray();
            Assert.Equal(["A1", "A2", "A3", "A4"], rules.Select(rule => (string?)rule.Attribute("sqref")));
            Assert.Equal(["1", "0", "0", "1"], rules.Select(rule => (string?)rule.Attribute("allowBlank")));
            Assert.Equal("Choose a value.", (string?)rules[0].Attribute("prompt"));
            Assert.Equal("warning", (string?)rules[1].Attribute("errorStyle"));
            Assert.Equal("Value required.", (string?)rules[1].Attribute("error"));
            var entryFormula = "'Entry'!" + (string?)entrySource.Attribute("name");
            Assert.All(rules[..3], rule => Assert.Equal(entryFormula, rule.Element(s + "formula1")?.Value));
            Assert.Equal("'Data'!" + (string?)dataSource.Attribute("name"), rules[3].Element(s + "formula1")?.Value);
        });
    }

    [Fact]
    public async Task SharedOffsetSourceChecksTheBoundsOfEveryBinding()
    {
        const string condition = "of:cell-content-is-in-list(OFFSET([.B1];0;0;2;1))";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Safe" table:condition="{{condition}}"/>
              <table:content-validation table:name="Overflows" table:condition="{{condition}}"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row>
                <table:table-cell table:number-columns-repeated="16381"/>
                <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Safe"
                  office:value-type="float" office:value="17"/>
              </table:table-row>
              <table:table-row>
                <table:table-cell table:number-columns-repeated="16382"/>
                <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Overflows"
                  office:value-type="float" office:value="19"/>
              </table:table-row>
            </table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("XFC2", warning.Cell);
        Assert.Contains("outside the worksheet grid", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        var s = SpreadsheetPrintTests.S;
        var rule = Assert.Single(sheet.Descendants(s + "dataValidation"));
        Assert.Equal("XFB1:XFC1", (string?)rule.Attribute("sqref"));
        Assert.Equal("OFFSET(XFC1,0,0,2,1)", rule.Element(s + "formula1")?.Value);
        Assert.Equal(["17", "17", "19", "19"], sheet.Descendants(s + "v").Select(value => value.Value));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task RepeatedOffsetSourcesReportWarningsForEveryLossyCompilation()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:calculation-settings table:case-sensitive="true"/>
            <table:content-validations>
              <table:content-validation table:name="One" table:base-cell-address="$Entry.$B$1"
                table:condition="of:cell-content-is-in-list(OFFSET([$Entry.$A$1];0;0;IF(&quot;a&quot;&lt;&quot;B&quot;;2;1);1))"/>
              <table:content-validation table:name="Two" table:base-cell-address="$Entry.$B$1"
                table:condition="of:cell-content-is-in-list(OFFSET([$Entry.$A$1];0;0;IF(&quot;a&quot;&lt;&quot;B&quot;;2;1);1))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="One"/>
              <table:table-cell table:content-validation-name="Two"/>
            </table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic =>
        {
            Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Contains("case-sensitive mapping", diagnostic.Message, StringComparison.Ordinal);
        });
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
        Assert.Equal(2, sheet.Descendants(SpreadsheetPrintTests.S + "dataValidation").Count());
        Assert.Equal(0, budget.Current);
    }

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

    [Theory]
    [InlineData("IF(TRUE();[.B2];[.B3])", "IF(TRUE(),OFFSET(")]
    [InlineData("INDEX([.B2:.B3];2;1)", "OFFSET(INDEX(")]
    [InlineData("CHOOSE(1;[.B2];[.B3])", "CHOOSE(1,OFFSET(")]
    public async Task OffsetListSelectorUsesOneNamePerBindingSheet(string anchor, string expectedPrefix)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Allow" table:base-cell-address="$Entry.$D$2"
                table:condition="of:cell-content-is-in-list(OFFSET({{anchor}};0;0;2;1))"/>
              <table:content-validation table:name="Reject" table:base-cell-address="$Entry.$D$2" table:allow-empty-cell="false"
                table:condition="of:cell-content-is-in-list(OFFSET({{anchor}};0;0;2;1))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Choices">
              <table:table-row table:number-rows-repeated="2">
                <table:table-cell table:number-columns-repeated="3"/>
                <table:table-cell table:content-validation-name="Allow"/>
                <table:table-cell table:content-validation-name="Reject"/>
              </table:table-row>
            </table:table>
            <table:table table:name="Reserve"><table:table-row>
              <table:table-cell table:number-columns-repeated="4"/>
              <table:table-cell table:content-validation-name="Allow"/>
            </table:table-row></table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            const string name = "_OdsOox.ValidationRange1";
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var definitions = workbook.Descendants(s + "definedName").ToArray();
            Assert.Equal(["1", "2"], definitions.Select(definition => (string?)definition.Attribute("localSheetId")));
            Assert.All(definitions, definition =>
            {
                Assert.Equal(name, (string?)definition.Attribute("name"));
                Assert.Equal("1", (string?)definition.Attribute("hidden"));
                Assert.StartsWith(expectedPrefix, definition.Value);
                Assert.Contains("RC[-2]", definition.Value, StringComparison.Ordinal);
                Assert.Contains("R[1]C[-2]", definition.Value, StringComparison.Ordinal);
            });
            var choices = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            var rules = choices.Descendants(s + "dataValidation").ToArray();
            Assert.Equal(["D1:D2", "E1:E2"], rules.Select(rule => (string?)rule.Attribute("sqref")));
            Assert.Equal(["1", "0"], rules.Select(rule => (string?)rule.Attribute("allowBlank")));
            Assert.All(rules, rule => Assert.Equal("'Choices'!" + name, rule.Element(s + "formula1")?.Value));
            var reserve = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet3.xml");
            var single = Assert.Single(reserve.Descendants(s + "dataValidation"));
            Assert.Equal("E1", (string?)single.Attribute("sqref"));
            Assert.Equal("'Reserve'!" + name, single.Element(s + "formula1")?.Value);
        });
    }

    [Theory]
    [InlineData("IF(TRUE();Items;Items)", true, false)]
    [InlineData("CHOOSE(1;'Entry'.Items;''.Items)", true, true)]
    [InlineData("INDEX(Items;2;1)", false, false)]
    public async Task OffsetListSelectorKeepsTheAuthoredNameAndItsCallerCoordinates(string anchor, bool local, bool expression)
    {
        var item = expression
            ? "<table:named-expression table:name=\"Items\" table:base-cell-address=\"$Entry.$B$2\" table:expression=\"of:=[Entry.A2:.A3]\"/>"
            : "<table:named-range table:name=\"Items\" table:base-cell-address=\"$Entry.$B$2\" table:cell-range-address=\"Entry.A2:.A3\"/>";
        var definitions = $"<table:named-expressions>{item}</table:named-expressions>";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$D$7"
                table:condition="of:cell-content-is-in-list(OFFSET({{anchor}};0;0;2;1))"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row><table:table-cell/></table:table-row>
              {{(local ? definitions : "")}}
            </table:table>
            <table:table table:name="Other"><table:table-row>
              <table:table-cell/><table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            {{(local ? "" : definitions)}}
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var names = workbook.Descendants(s + "definedName").ToDictionary(name => (string)name.Attribute("name")!);
            Assert.Equal(3, names.Count);
            var authored = names["Items"];
            Assert.Null(authored.Attribute("hidden"));
            Assert.Equal(local ? "0" : null, (string?)authored.Attribute("localSheetId"));
            Assert.StartsWith(local ? "INDEX('Entry'!$A$1:$XFD$1048576," : "INDIRECT(", authored.Value);
            Assert.Contains("ROW(INDIRECT(\"RC\",FALSE()))", authored.Value, StringComparison.Ordinal);
            Assert.Contains("COLUMN(INDIRECT(\"RC\",FALSE()))", authored.Value, StringComparison.Ordinal);
            var alias = names["_OdsOox.ValidationRange2"];
            Assert.Equal("0", (string?)alias.Attribute("localSheetId"));
            Assert.Equal(local ? "'Entry'!Items" : "Items", alias.Value);
            var source = names["_OdsOox.ValidationRange1"];
            Assert.Equal("1", (string?)source.Attribute("localSheetId"));
            Assert.Contains("'Entry'!_OdsOox.ValidationRange2", source.Value, StringComparison.Ordinal);
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            var rule = Assert.Single(sheet.Descendants(s + "dataValidation"));
            Assert.Equal("'Other'!_OdsOox.ValidationRange1", rule.Element(s + "formula1")?.Value);
        });
    }

    [Fact]
    public async Task OffsetListSelectorKeepsItsRangeWhenAnEarlierNameIsOmitted()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$B$1"
                table:condition="of:cell-content-is-in-list(OFFSET(INDEX(Items;1;1);0;0;2;1))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell/><table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Grid" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Entry.$A$1"/>
              <table:named-expression table:name="Omitted" table:base-cell-address="$Entry.$A$1" table:expression="of:=OFFSET('Entry'.Grid;0;0)"/>
              <table:named-range table:name="Items" table:base-cell-address="$Entry.$B$1" table:cell-range-address="Entry.A1:.A2"/>
            </table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("Defined name 'Omitted' is omitted", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var s = SpreadsheetPrintTests.S;
        var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
        var names = workbook.Descendants(s + "definedName").ToDictionary(name => (string)name.Attribute("name")!);
        Assert.DoesNotContain("Omitted", names.Keys);
        Assert.Equal("'Entry'!$A$1", names["Grid"].Value);
        Assert.StartsWith("INDIRECT(IF(", names["Items"].Value);
        Assert.Contains("_OdsOox.ValidationRange2", names["_OdsOox.ValidationRange1"].Value, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task OffsetListFollowsComputedNamesAndKeepsWorkbookScopeThroughAShadow()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$B$1"
                table:condition="of:cell-content-is-in-list(OFFSET(IF(TRUE();OuterWindow;InlineWindow);0;0;2;1))"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row><table:table-cell/><table:table-cell table:content-validation-name="List"/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="Grid" table:base-cell-address="$Entry.$B$1" table:cell-range-address="$Entry.$F$1"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Grid" table:base-cell-address="$Entry.$B$1" table:cell-range-address="Entry.A1"/>
              <table:named-expression table:name="Moving" table:base-cell-address="$Entry.$B$1" table:expression="of:=OFFSET(Grid;0;0;1;1)"/>
              <table:named-expression table:name="OuterWindow" table:base-cell-address="$Entry.$B$1" table:expression="of:=Moving"/>
              <table:named-expression table:name="InlineWindow" table:base-cell-address="$Entry.$B$1" table:expression="of:=OFFSET([Entry.A1];0;0;1;1)"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var names = workbook.Descendants(s + "definedName").ToLookup(name => (string?)name.Attribute("name"));
            const string reference = "INDIRECT(IF(COLUMN(INDIRECT(\"RC\",FALSE()))<=1,\"\",\"RC[-1]\"),FALSE())";
            var grid = names["Grid"].ToArray();
            Assert.Equal(["'Entry'!$F$1", reference], grid.Select(name => name.Value));
            Assert.Equal("Moving", Assert.Single(names["OuterWindow"]).Value);
            Assert.Equal("OFFSET(" + reference + ",0,0,1,1)", Assert.Single(names["InlineWindow"]).Value);
            var helper = Assert.Single(names["_OdsOox.OffsetAnchor1"]);
            Assert.Equal("1", (string?)helper.Attribute("localSheetId"));
            Assert.Equal("Grid", helper.Value);
            Assert.Equal("OFFSET('Other'!_OdsOox.OffsetAnchor1,0,0,1,1)", Assert.Single(names["Moving"]).Value);
        });
    }

    [Fact]
    public async Task OffsetListLeavesCircularNameDependenciesRepresentable()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$B$1"
                table:condition="of:cell-content-is-in-list(OFFSET(LoopStart;0;0;2;1))"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row><table:table-cell/><table:table-cell table:content-validation-name="List"/></table:table-row>
              <table:named-expressions>
                <table:named-expression table:name="LoopStart" table:expression="of:=LoopEnd"/>
                <table:named-expression table:name="LoopEnd" table:expression="of:=LoopStart"/>
              </table:named-expressions>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var names = workbook.Descendants(s + "definedName").ToDictionary(name => (string)name.Attribute("name")!);
            Assert.Equal("'Entry'!LoopEnd", names["LoopStart"].Value);
            Assert.Equal("'Entry'!LoopStart", names["LoopEnd"].Value);
            Assert.Equal("'Entry'!LoopStart", names["_OdsOox.ValidationRange2"].Value);
        });
    }

    [Theory]
    [InlineData("[.B1]")]
    [InlineData("INDEX([.B1:.B2];1;1)")]
    public async Task RelativeOffsetListChecksTheLastRepeatedCellForGridOverflow(string anchor)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(OFFSET({{anchor}};0;0;2;1))"/>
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
        var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
        var s = SpreadsheetPrintTests.S;
        Assert.Empty(sheet.Descendants(s + "dataValidation"));
        Assert.Empty(workbook.Descendants(s + "definedName"));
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

    [Fact]
    public async Task NamedOffsetBindsForwardNamesAndSharesOneWorkbookAliasAcrossShadowedSheets()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Entry">
              <table:table-row><table:table-cell table:formula="of:=SHEETS()" office:value-type="float" office:value="2"/></table:table-row>
              <table:named-expressions>
                <table:named-expression table:name="LocalMoving" table:base-cell-address="$Entry.$B$1"
                  table:expression="of:=OFFSET('Data'.LocalGrid;0;0)"/>
                <table:named-range table:name="LocalGrid" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Entry.$A$1"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Data">
              <table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="LocalGrid" table:base-cell-address="$Data.$A$1" table:cell-range-address="$Data.$A$1"/>
              </table:named-expressions>
            </table:table>
            <table:named-expressions>
              <table:named-expression table:name="MovingFirst" table:base-cell-address="$Entry.$B$1"
                table:expression="of:=OFFSET(localgrid;0;0)"/>
              <table:named-expression table:name="MovingSecond" table:base-cell-address="$Data.$B$1"
                table:expression="of:=OFFSET(LocalGrid;1;0)"/>
              <table:named-range table:name="LocalGrid" table:base-cell-address="$Data.$A$2" table:cell-range-address="$Data.$A$2"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var helper = Assert.Single(workbook.Descendants(s + "sheet"), sheet => (string?)sheet.Attribute("state") == "veryHidden");
            Assert.Equal("_OdsOoxNameScope", (string?)helper.Attribute("name"));
            var names = workbook.Descendants(s + "definedName").Where(name => (string?)name.Attribute("name") != "LocalGrid")
                .ToDictionary(name => (string)name.Attribute("name")!, StringComparer.Ordinal);
            var alias = Assert.Single(names, name => name.Key.StartsWith("_OdsOox.OffsetAnchor", StringComparison.Ordinal)).Value;
            Assert.Equal("2", (string?)alias.Attribute("localSheetId"));
            Assert.Equal("1", (string?)alias.Attribute("hidden"));
            Assert.Equal("LocalGrid", alias.Value);
            Assert.Equal("OFFSET('Data'!LocalGrid,0,0)", names["LocalMoving"].Value);
            Assert.Equal("OFFSET('_OdsOoxNameScope'!_OdsOox.OffsetAnchor1,0,0)", names["MovingFirst"].Value);
            Assert.Equal("OFFSET('_OdsOoxNameScope'!_OdsOox.OffsetAnchor1,1,0)", names["MovingSecond"].Value);
            Assert.Equal("1", names["_OdsOox.GeneratedSheetCount"].Value);
            Assert.Equal("(_xlfn.SHEETS()-_OdsOox.GeneratedSheetCount)", Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(s + "f")?.Value);
        });
    }

    [Theory]
    [InlineData(false, "incompatible workbook-name fallback")]
    [InlineData(true, "depends on an omitted defined expression")]
    public async Task NamedOffsetOmitsDependentsWhenTheAnchorCannotRetainItsScope(bool omittedLocal, string reason)
    {
        var local = omittedLocal ? """
            <table:named-expressions>
              <table:named-expression table:name="Grid" table:base-cell-address="$Entry.$A$1"
                table:expression="of:=NO_SUCH_FUNCTION()"/>
            </table:named-expressions>
            """ : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:table table:name="Entry">
              <table:table-row><table:table-cell table:formula="of:=SUM(OuterMoving)" office:value-type="float" office:value="17"/></table:table-row>
              {{local}}
            </table:table>
            <table:named-expressions>
              <table:named-expression table:name="OuterMoving" table:base-cell-address="$Entry.$A$1"
                table:expression="of:=OFFSET(InnerMoving;1;0)"/>
              <table:named-expression table:name="InnerMoving" table:base-cell-address="$Entry.$A$1"
                table:expression="of:=OFFSET('Entry'.Grid;0;0)"/>
              <table:named-range table:name="Grid" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Entry.$A$1"/>
            </table:named-expressions>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(omittedLocal ? 3 : 2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic =>
        {
            Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal("content.xml", diagnostic.Part);
        });
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains(reason, StringComparison.Ordinal));
        Assert.Equal(omittedLocal ? 2 : 1, sink.Diagnostics.Count(diagnostic =>
            diagnostic.Message.Contains("depends on an omitted defined expression", StringComparison.Ordinal)));
        using var package = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var s = SpreadsheetPrintTests.S;
        var name = Assert.Single(SpreadsheetConversionTests.ReadXml(package, "xl/workbook.xml").Descendants(s + "definedName"));
        Assert.Equal("Grid", (string?)name.Attribute("name"));
        Assert.Null(name.Attribute("localSheetId"));
        Assert.Equal("17", Assert.Single(SpreadsheetFormulaTests.Cells(package)).Element(s + "v")?.Value);
        Assert.Equal(0, budget.Current);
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

    [Theory]
    [InlineData("INDEX([.A3:.C3];2)", "INDEX(A3:C3,2)")]
    [InlineData("INDEX(([.A2:.A3]~[.C2:.C3]);1;1;2)", "INDEX((A2:A3,C2:C3),1,1,2)")]
    [InlineData("CHOOSE(2;[.A2];OFFSET([.A4];1;0))", "CHOOSE(2,A2,OFFSET(A4,1,0))")]
    [InlineData("IF([.A1];[.A2];[.A4])", "IF(A1,A2,A4)")]
    [InlineData("(([.A2:.A5]![.A3:.A6]))", "(A2:A5 A3:A6)")]
    public async Task OffsetSelectorAnchorsKeepReferencesAndGrouping(string authored, string expected)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell($"of:=ISREF(OFFSET({authored};0;0))", "boolean", "true"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            Assert.Equal($"ISREF(OFFSET({expected},0,0))", cell.Element(SpreadsheetPrintTests.S + "f")?.Value);
        });
    }

    [Fact]
    public async Task OffsetKeepsTheErrorFromAnIfBranch()
    {
        const string formula = "ISREF(OFFSET(IF([.A1];[.A2];NA());1;0))";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell($"of:={formula}", "boolean", "true"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var cell = Assert.Single(SpreadsheetFormulaTests.Cells(zip));
            Assert.Equal("ISREF(IF(A1,OFFSET(A2,1,0),NA()))", cell.Element(SpreadsheetPrintTests.S + "f")?.Value);
        });
    }

    [Fact]
    public async Task NestedNamedSelectorsKeepTheirReferenceOperationsInEachBranch()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Entry"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="Selected" table:base-cell-address="$Entry.$A$1"
                table:expression="of:=OFFSET(INDEX(CHOOSE(2;[$Data.$A$1:.$A$3];[$Entry.$A$1:.$A$3]);2;1);1;0)"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var expression = Assert.Single(workbook.Descendants(s + "definedName"));
            Assert.Equal("CHOOSE(2,OFFSET(INDEX('Data'!$A$1:$A$3,2,1),1,0),OFFSET(INDEX('Entry'!$A$1:$A$3,2,1),1,0))", expression.Value);
        });
    }

    [Theory]
    [InlineData("IF([.A1]>0;[.A2];1)")]
    [InlineData("([.A2]~[.C2])")]
    public async Task OffsetRejectsSelectorsThatReturnScalarsOrDisjointAreas(string anchor)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell($"of:=OFFSET({anchor};0;0)", "float", "17"), "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task OffsetRejectsDirectScalarAnchors()
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=OFFSET(1;0;0)", "float", "17"), "");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task OffsetInSumProductUsesTheSharedTypedFactorCoercion()
    {
        const string authored = "SUMPRODUCT(OFFSET([.C1:.C3];0;0);[.D1:.D3])";
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell($"of:={authored}", "float", "17"), "");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(SpreadsheetPrintTests.S + "f")!;
            Assert.Equal("array", (string?)formula.Attribute("t"));
            Assert.Contains("SUMPRODUCT(IF(ISTEXT(", formula.Value, StringComparison.Ordinal);
            var anchor = "OFFSET(C1:C3,0,0)";
            Assert.Equal(2, formula.Value.Split(anchor, StringSplitOptions.None).Length);
        });
    }

    [Theory]
    [InlineData("[.B3]", "IF(AND(ISREF(B3),NOT(ISREF(OFFSET(B3,-5,0)))),#VALUE!,OFFSET(B3,-5,0))")]
    [InlineData("INDEX([.B3:.B5];8;1)", "IF(ISREF(INDEX(B3:B5,8,1)),IF(NOT(ISREF(OFFSET(INDEX(B3:B5,8,1),-5,0))),#VALUE!,OFFSET(INDEX(B3:B5,8,1),-5,0)),INDEX(B3:B5,8,1))")]
    public async Task AuthoredOffsetGuardsReferenceIdentityBeforeReportingInvalidGeometry(string anchor, string expected)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:table table:name="Entry">
              <table:table-row><table:table-cell table:formula="of:=SUM(OFFSET({{anchor}};-5;0))"
                table:number-matrix-columns-spanned="1" table:number-matrix-rows-spanned="1"
                office:value-type="float" office:value="17"/></table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var formula = Assert.Single(SpreadsheetFormulaTests.Cells(zip)).Element(SpreadsheetPrintTests.S + "f")!;
            Assert.Contains(expected, formula.Value, StringComparison.Ordinal);
            Assert.Contains("SUM(IF(ISTEXT(", formula.Value, StringComparison.Ordinal);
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
