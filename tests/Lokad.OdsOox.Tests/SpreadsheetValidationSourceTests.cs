using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetValidationSourceTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private static readonly XNamespace Xm = "http://schemas.microsoft.com/office/excel/2006/main";

    [Theory]
    [InlineData("[$Entry.$A$1:.$A$3]", "$A$1:$A$3", true)]
    [InlineData("[.$A$1:.$A$3]", "$A$1:$A$3", true)]
    [InlineData("[$Other.$A$1:.$A$3]", "'Other'!$A$1:$A$3", true)]
    [InlineData("[$Entry.$A$1:$entry.$A$3]", "$A$1:$A$3", true)]
    [InlineData("[$Entry.$A$1:.$C$1]", "$A$1:$C$1", true)]
    [InlineData("[.$A:.$A]", "$A:$A", true)]
    [InlineData("[.$1:.$1]", "$1:$1", true)]
    [InlineData("[.$A$1]", "$A$1", true)]
    [InlineData("[$Entry.$A$1:.$B$3]", "'Entry'!$A$1:$B$3", false)]
    [InlineData("[$Entry.$1:.$2]", "'Entry'!$1:$2", false)]
    [InlineData("[.$XFD$1048576]", "$XFD$1048576", true)]
    public async Task AbsoluteListSourcesKeepTheirWorksheetAndGeometry(string source, string expected, bool inline)
    {
        using var input = Source(source); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal(inline ? 2 : 3, book.Descendants(S + "sheet").Count());
        var sheet = SpreadsheetPrintTests.Sheet(zip); var rule = Assert.Single(sheet.Descendants(S + "dataValidation"));
        Assert.Equal("list", (string?)rule.Attribute("type"));
        CheckSource(book, rule, expected, inline);
        if (!inline)
        {
            var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
            var formula = Assert.Single(helper.Descendants(S + "f"));
            var area = expected == "'Entry'!$1:$2" ? "'Entry'!$A$1:$XFD$2" : expected;
            Assert.Equal("_xlfn.TOCOL(IF(ISBLANK(" + area + "),\"\"," + area + "))", formula.Value);
        }
        Assert.Equal("0", (string?)rule.Attribute("showDropDown")); Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("stored", sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "D1").Descendants(S + "t").Single().Value);
    }

    [Theory]
    [InlineData("[$Other.$A$1:.$A$3]", "no", "LibreOffice/26.8.2.2", true, "'Other'!$A$1:$A$3")]
    [InlineData("[$Other.$A$1:.$C$1]", "no", "LibreOffice/26.8.2.2", false, "'Other'!$A$1:$C$1")]
    [InlineData("[$Other.$A$1:.$A$3]", "none", "Independent", true, "'Other'!$A$1:$A$3")]
    [InlineData("TRANSPOSE([$Other.$A$1:.$A$3])", "no", "LibreOffice/26.8.2.2", true, "'Other'!$A$1:$A$3")]
    [InlineData("TRANSPOSE([$Other.$A$1:.$C$1])", "no", "LibreOffice/26.8.2.2", false, "'Other'!$A$1:$C$1")]
    [InlineData("[$Other.$A$1:.$A$3]", "no", "Independent", true, null)]
    [InlineData("[$Other.$A$1:.$B$129]", "no", "LibreOffice/26.8.2.2", false, null)]
    [InlineData("[$Other.$A1:.$B3]", "no", "LibreOffice/26.8.2.2", false, null)]
    [InlineData("[.$A$1:.$B$3]", "no", "LibreOffice/26.8.2.2", false, null)]
    [InlineData("[$Other.$A$1:.$A$3]", "invalid", "LibreOffice/26.8.2.2", false, null)]
    public async Task HiddenFixedListUsesTheNativeLiveReference(string expression, string display, string producer,
        bool allowBlank, string? expected)
    {
        using var input = ListWithDisplayMode(expression, display, producer, allowBlank);
        if (expected is null)
        {
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
            return;
        }

        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal(2, book.Descendants(S + "sheet").Count());
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)rule.Attribute("allowBlank"));
        CheckSource(book, rule, expected, inline: true);
    }

    [Fact]
    public async Task HiddenCalcCallerRowListKeepsItsOriginBandAndNativeReceiverRow()
    {
        using var input = CallerBandLists("no", true, false, "Entry", false);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var name = Assert.Single(book.Descendants(S + "definedName"));
        Assert.Equal("'Entry'!$A:$B", name.Value);
        Assert.Equal("1", (string?)name.Attribute("hidden"));
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Equal("D3:D4", (string?)rule.Attribute("sqref"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
        const string left = "COLUMN(INDEX(_OdsOox.ValidationRange1,1,1))";
        Assert.Equal($"INDIRECT(ADDRESS(ROW(),{left},4)&\":\"&ADDRESS(ROW(),{left}+COLUMNS(_OdsOox.ValidationRange1)-1,4))",
            rule.Element(S + "formula1")?.Value);

        using var dormant = CallerBandLists("no", false, false, "Entry", false);
        using var dormantOutput = await SpreadsheetFormulaTests.Convert(dormant);
        using var dormantZip = new ZipArchive(dormantOutput, ZipArchiveMode.Read, true);
        Assert.Empty(SpreadsheetFormulaTests.Read(dormantZip, "xl/workbook.xml").Descendants(S + "definedName"));

        using var foreignBinding = CallerBandLists("no", true, false, "Other", false);
        await SpreadsheetPrintTests.Reject(foreignBinding, ConversionFailure.InvalidInput);
        using var foreignBand = ListWithDisplayMode("[$Other.$A1:.$B1]", "no", "LibreOffice/26.8.2.2", false);
        await SpreadsheetPrintTests.Reject(foreignBand, ConversionFailure.InvalidInput);
        using var allowBlank = ListWithDisplayMode("[.$A1:.$B1]", "no", "LibreOffice/26.8.2.2", true);
        await SpreadsheetPrintTests.Reject(allowBlank, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task HiddenCalcCallerColumnListKeepsItsOriginBandAndNativeReceiverColumn()
    {
        using var input = CallerBandLists("no", true, false, "Entry", true);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var name = Assert.Single(book.Descendants(S + "definedName"));
        Assert.Equal("'Entry'!$1:$2", name.Value);
        Assert.Equal("1", (string?)name.Attribute("hidden"));
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Equal("C4:D4", (string?)rule.Attribute("sqref"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
        const string first = "ROW(INDEX(_OdsOox.ValidationRange1,1,1))";
        Assert.Equal($"INDIRECT(ADDRESS({first},COLUMN(),4)&\":\"&ADDRESS({first}+ROWS(_OdsOox.ValidationRange1)-1,COLUMN(),4))",
            rule.Element(S + "formula1")?.Value);

        using var dormant = CallerBandLists("no", false, false, "Entry", true);
        using var dormantOutput = await SpreadsheetFormulaTests.Convert(dormant);
        using var dormantZip = new ZipArchive(dormantOutput, ZipArchiveMode.Read, true);
        Assert.Empty(SpreadsheetFormulaTests.Read(dormantZip, "xl/workbook.xml").Descendants(S + "definedName"));

        using var foreignBinding = CallerBandLists("no", true, false, "Other", true);
        await SpreadsheetPrintTests.Reject(foreignBinding, ConversionFailure.InvalidInput);
        using var foreignBand = ListWithDisplayMode("[$Other.A$1:.A$2]", "no", "LibreOffice/26.8.2.2", false);
        await SpreadsheetPrintTests.Reject(foreignBand, ConversionFailure.InvalidInput);
        using var allowBlank = ListWithDisplayMode("[.A$1:.A$2]", "no", "LibreOffice/26.8.2.2", true);
        await SpreadsheetPrintTests.Reject(allowBlank, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task DisplayedCallerRowListKeepsTheOrdinaryReferenceInMixedLossyRules()
    {
        using var strict = CallerBandLists("no", true, true, "Entry", false);
        await SpreadsheetPrintTests.Reject(strict, ConversionFailure.UnsupportedContent);

        using var input = CallerBandLists("no", true, true, "Entry", false);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("D3", diagnostic.Cell);
        Assert.Contains("shares a source band with a displayed list", diagnostic.Message, StringComparison.Ordinal);

        using var standard = CallerBandLists("none", true, true, "Entry", false);
        using var original = await SpreadsheetFormulaTests.Convert(standard);
        Assert.Equal(original.ToArray(), output.ToArray());
    }

    [Fact]
    public async Task HiddenCallerColumnListKeepsTheAdjacentDisplayedListNative()
    {
        using var input = CallerBandLists("no", true, true, "Entry", true);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").ToArray();
        Assert.Collection(rules,
            hidden =>
            {
                Assert.Equal("C4:D4", (string?)hidden.Attribute("sqref"));
                Assert.Contains("ROWS(_OdsOox.ValidationRange1)", hidden.Element(S + "formula1")?.Value, StringComparison.Ordinal);
            },
            shown =>
            {
                Assert.Equal("C6:D6", (string?)shown.Attribute("sqref"));
                Assert.Equal("0", (string?)shown.Attribute("showDropDown"));
                Assert.Equal("C$1:C$2", shown.Element(S + "formula1")?.Value);
            });
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName");
        Assert.Equal("'Entry'!$1:$2", Assert.Single(names).Value);
    }

    private static MemoryStream CallerBandLists(string displayMode, bool bindHidden, bool bindShown, string recipient, bool columnBand)
    {
        var source = columnBand ? "of:cell-content-is-in-list([.C$1:.C$2])" : "of:cell-content-is-in-list([.$A3:.$B3])";
        var hiddenBasis = columnBand ? "Entry.C4" : "Entry.D3";
        var shownBasis = columnBand ? "Entry.C6" : "Entry.F3";
        var hidden = SpreadsheetValidationTests.Rule(source,
            $"table:display-list=\"{displayMode}\" table:allow-empty-cell=\"false\" table:base-cell-address=\"{hiddenBasis}\"", "");
        var shown = SpreadsheetValidationTests.Rule(source,
            $"table:display-list=\"unsorted\" table:allow-empty-cell=\"false\" table:base-cell-address=\"{shownBasis}\"", "")
            .Replace("table:name=\"Rule\"", "table:name=\"Shown\"", StringComparison.Ordinal);
        var hiddenCell = bindHidden ? "<table:table-cell table:content-validation-name=\"Rule\"/>" : "<table:table-cell/>";
        var shownCell = bindShown ? "<table:table-cell table:content-validation-name=\"Shown\"/>" : "<table:table-cell/>";
        var cells = "<table:table-cell table:number-columns-repeated=\"3\"/>" + hiddenCell + "<table:table-cell/>" + shownCell;
        var rows = "<table:table-row table:number-rows-repeated=\"2\"/><table:table-row>" + cells + "</table:table-row>"
            + "<table:table-row>" + cells + "</table:table-row>";
        if (columnBand)
        {
            const string leading = "<table:table-cell table:number-columns-repeated=\"2\"/>";
            const string repeated = "<table:table-cell table:number-columns-repeated=\"2\"";
            rows = "<table:table-row table:number-rows-repeated=\"3\"/><table:table-row>" + leading
                + hiddenCell.Replace("<table:table-cell", repeated, StringComparison.Ordinal)
                + "</table:table-row><table:table-row/><table:table-row>" + leading
                + shownCell.Replace("<table:table-cell", repeated, StringComparison.Ordinal) + "</table:table-row>";
        }
        var entry = SpreadsheetValidationTests.Table(recipient == "Entry" ? rows : "<table:table-row><table:table-cell/></table:table-row>");
        var other = "<table:table table:name=\"Other\"><table:table-column table:number-columns-repeated=\"6\"/>"
            + (recipient == "Other" ? rows : "<table:table-row><table:table-cell/></table:table-row>") + "</table:table>";
        var package = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + hidden + shown
            + "</table:content-validations>" + entry + other);
        MetadataTestPackages.WithMetadata(package, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        return package;
    }

    [Fact]
    public async Task HiddenCalcDirectRectangleAtCapacityRequiresTheLiveProjection()
    {
        const string area = "[$Other.$A$1:.$B$128]";
        using var input = ListWithDisplayMode(area, "no", "LibreOffice/26.8.2.2", false);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var diagnostic = Assert.Single(strict.Diagnostics);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Contains("reserves 256 entries", diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        output.SetLength(0);
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        var options = new SpreadsheetConversionOptions(UnsupportedContentHandling.AllowLossy);
        await SpreadsheetConverter.ConvertAsync(input, output, options, budget, lossy, CancellationToken.None);
        var directWarning = Assert.Single(lossy.Diagnostics);
        Assert.Equal(diagnostic.Message, directWarning.Message);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var box = Assert.Single(book.Descendants(S + "definedName"), n => (string?)n.Attribute("name") == "_OdsOox.ValidationFixed1.Box");
        Assert.Equal("'Other'!$A$1:$B$128", box.Value);
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
        Assert.StartsWith("OFFSET(_OdsOox.ValidationFixed1.Slots,", rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value);

        using var transposed = ListWithDisplayMode("TRANSPOSE(" + area + ")", "no", "LibreOffice/26.8.2.2", false);
        using var transposedOutput = new MemoryStream();
        var transposedDiagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(transposed, transposedOutput, options, budget, transposedDiagnostics, CancellationToken.None);
        Assert.Equal(directWarning, Assert.Single(transposedDiagnostics.Diagnostics));
        Assert.Equal(output.ToArray(), transposedOutput.ToArray());
    }

    [Fact]
    public async Task HiddenCalcForeignRectangleKeepsBlankPoliciesInSeparateProjections()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Allow" table:display-list="no" table:allow-empty-cell="true"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list([$Other.$A$1:.$B$2])"/>
              <table:content-validation table:name="Deny" table:display-list="no" table:allow-empty-cell="false"
                table:base-cell-address="$Entry.$B$1" table:condition="of:cell-content-is-in-list([$Other.$A$1:.$B$2])"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Allow"/>
              <table:table-cell table:content-validation-name="Deny"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(["A1", "B1"], sink.Diagnostics.Select(diagnostic => diagnostic.Cell));
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(["1", "0"], rules.Select(rule => (string?)rule.Attribute("allowBlank")));
        Assert.All(rules, rule => Assert.Equal("1", (string?)rule.Attribute("showDropDown")));
        var formulas = rules.Select(rule => rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value).ToArray();
        Assert.Contains("INDIRECT(ADDRESS(ROW(),COLUMN(),4))", formulas[0]);
        Assert.Contains("_OdsOox.ValidationFixed2.Slots", formulas[1]);
        Assert.DoesNotContain("INDIRECT", formulas[1]);
        var auxiliary = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        var arrays = auxiliary.Descendants(S + "f").Where(f => (string?)f.Attribute("t") == "array").ToArray();
        Assert.Equal(["D1:D256", "E1:E256", "H1:H256"], arrays.Select(f => (string?)f.Attribute("ref")));
        Assert.Contains("NA()", arrays[0].Value);
        Assert.Contains("ISBLANK", arrays[1].Value);
        Assert.Contains("ValidationFixed2.Box", arrays[2].Value);
    }

    [Theory]
    [InlineData("TRANSPOSE([$Other.$A$1:.$B$128])", "unsorted", "LibreOffice/26.8.2.2")]
    [InlineData("TRANSPOSE([$Other.$A$1:.$B$129])", "no", "LibreOffice/26.8.2.2")]
    [InlineData("TRANSPOSE([$Other.$A$1:.$A$3])", "unsorted", "LibreOffice/26.8.2.2")]
    [InlineData("TRANSPOSE([$Other.$A$1:.$A$3])", "no", "Independent")]
    [InlineData("TRANSPOSE([$Other.$A$1:.$B$3])", "no", "LibreOffice/26.8.2.2")]
    [InlineData("TRANSPOSE([$Other.$A1:.$A3])", "no", "LibreOffice/26.8.2.2")]
    [InlineData("TRANSPOSE([$Other.$A$1])", "no", "LibreOffice/26.8.2.2")]
    public async Task TransposedListRequiresCalcHiddenFixedVector(string expression, string display, string producer)
    {
        using var input = ListWithDisplayMode(expression, display, producer, false);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    private static MemoryStream ListWithDisplayMode(string expression, string display, string producer, bool allowBlank)
    {
        var attributes = $"table:display-list=\"{display}\" table:allow-empty-cell=\"{(allowBlank ? "true" : "false")}\" table:base-cell-address=\"$Entry.$A$1\"";
        var definition = SpreadsheetValidationTests.Rule($"of:cell-content-is-in-list({expression})", attributes, "");
        var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + definition
            + "</table:content-validations>" + SpreadsheetValidationTests.Table("<table:table-row>"
                + SpreadsheetValidationTests.Cell + "</table:table-row>")
            + "<table:table table:name=\"Other\"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>");
        MetadataTestPackages.WithMetadata(input, $"<meta:generator>{producer}</meta:generator>");
        return input;
    }

    [Theory]
    [InlineData("$Other.$A$1:.$A$3", false, false, "LibreOffice/26.8.2.2", "'Other'!$A$1:$A$3")]
    [InlineData("$Other.$A$1:.$C$1", false, false, "LibreOffice/26.8.2.2", "'Other'!$A$1:$C$1")]
    [InlineData("$Other.$A$1", false, false, "LibreOffice/26.8.2.2", "'Other'!$A$1")]
    [InlineData("$Other.$A$1", true, false, "LibreOffice/26.8.2.2", null)]
    [InlineData("$Other.$A$1", false, true, "LibreOffice/26.8.2.2", null)]
    [InlineData("$Other.$A$1:.$A$3", false, true, "LibreOffice/26.8.2.2", null)]
    [InlineData("$Other.$A1:.$A3", false, false, "LibreOffice/26.8.2.2", null)]
    [InlineData("$Other.$A$1:.$B$3", false, false, "LibreOffice/26.8.2.2", null)]
    [InlineData("$Other.$A$1:.$A$3", false, false, "Independent", null)]
    public async Task HiddenFixedWorkbookNamePreservesTheLiveDefinedRange(string range, bool allowBlank,
        bool shadow, string generator, string? expected)
    {
        var attributes = $"table:display-list=\"no\" table:allow-empty-cell=\"{(allowBlank ? "true" : "false")}\" table:base-cell-address=\"$Entry.$A$1\"";
        var definition = SpreadsheetValidationTests.Rule("of:cell-content-is-in-list(Choices)", attributes, "");
        var local = shadow ? """
            <table:named-expressions><table:named-range table:name="cHoIcEs" table:base-cell-address="$Other.$A$1"
              table:cell-range-address="$Other.$D$1:.$D$3"/></table:named-expressions>
            """ : "";
        using var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + definition
            + "</table:content-validations>" + SpreadsheetValidationTests.Table("<table:table-row>"
                + SpreadsheetValidationTests.Cell + "</table:table-row>")
            + $$"""
            <table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row>{{local}}</table:table>
            <table:named-expressions><table:named-range table:name="Choices" table:base-cell-address="$Entry.$A$1"
              table:cell-range-address="{{range}}"/></table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>");
        if (expected is null)
        {
            var failure = range == "$Other.$A$1:.$B$3" && !allowBlank && !shadow
                && generator == "LibreOffice/26.8.2.2" ? ConversionFailure.UnsupportedContent : ConversionFailure.InvalidInput;
            await SpreadsheetPrintTests.Reject(input, failure);
            return;
        }

        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal(2, book.Descendants(S + "sheet").Count());
        var names = book.Descendants(S + "definedName").ToArray();
        var original = Assert.Single(names, n => n.Attribute("hidden") is null);
        var alias = Assert.Single(names, n => (string?)n.Attribute("hidden") == "1");
        Assert.Equal("Choices", (string?)original.Attribute("name"));
        Assert.Equal(expected, original.Value);
        Assert.Equal("Choices", alias.Value);
        Assert.Equal("0", (string?)alias.Attribute("localSheetId"));
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("'Entry'!" + (string?)alias.Attribute("name"), rule.Element(S + "formula1")?.Value);
    }

    [Theory]
    [InlineData("Other", "$A$1:.$C$1", "Band", false, true)]
    [InlineData("Other", "$A$1:.$A$3", "Band", false, true)]
    [InlineData("Entry", "$A$1:.$A$3", "Band", false, false)]
    [InlineData("Other", "$A$1:.$A$3", "Band", true, false)]
    [InlineData("Other", "$A$1:.$A$3", "Middle", false, false)]
    public async Task HiddenFixedWorkbookVectorAliasRetainsTheEditableBinding(string sheet, string extent,
        string target, bool shadow, bool mapped)
    {
        var local = shadow ? """
            <table:named-expressions>
              <table:named-range table:name="band" table:cell-range-address="$Other.$F$1:.$F$3"/>
            </table:named-expressions>
            """ : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="rule" table:display-list="no" table:allow-empty-cell="false"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="rule"/>
              <table:table-cell table:formula="of:=INDEX(Choices;1;1)" office:value-type="float" office:value="2"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row>{{local}}</table:table>
            <table:named-expressions>
              <table:named-range table:name="Band" table:cell-range-address="${{sheet}}.{{extent}}"/>
              <table:named-expression table:name="Choices" table:base-cell-address="$Entry.$A$1" table:expression="{{target}}"/>
              <table:named-expression table:name="Middle" table:base-cell-address="$Entry.$A$1" table:expression="Band"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        if (!mapped)
        {
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
            return;
        }

        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var workbook = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal(2, workbook.Descendants(S + "sheet").Count());
        var names = workbook.Descendants(S + "definedName").ToArray();
        Assert.Equal("Band", Assert.Single(names, n => (string?)n.Attribute("name") == "Choices").Value);
        Assert.Equal($"'Other'!{extent.Replace(":.", ":", StringComparison.Ordinal)}",
            Assert.Single(names, n => (string?)n.Attribute("name") == "Band").Value);
        var alias = Assert.Single(names, n => (string?)n.Attribute("hidden") == "1");
        Assert.Equal("Choices", alias.Value);
        Assert.Equal("0", (string?)alias.Attribute("localSheetId"));
        var worksheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal("INDEX(Choices,1,1)", Assert.Single(worksheet.Descendants(S + "f")).Value);
        var rule = Assert.Single(worksheet.Descendants(S + "dataValidation"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("'Entry'!" + (string?)alias.Attribute("name"), rule.Element(S + "formula1")?.Value);
    }

    [Fact]
    public async Task DefinedNameOperandsKeepIdentityAndLiteralEscapeText()
    {
        const string name = "Choice_β_x0041_";
        var definition = "<table:named-expressions><table:named-range table:name=\"" + name + "\" table:cell-range-address=\"$Entry.$A$1:.$A$3\"/></table:named-expressions>";
        using var input = Source(name, definition); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        var original = Assert.Single(names, n => n.Attribute("hidden") is null); var alias = Assert.Single(names, n => (string?)n.Attribute("hidden") == "1");
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "formula1")).Value;
        Assert.Equal("Choice_β_x005F_x0041_", (string?)original.Attribute("name")); Assert.Equal("Choice_β_x005F_x0041_", alias.Value);
        Assert.Equal("0", (string?)alias.Attribute("localSheetId")); Assert.Equal("'Entry'!" + (string?)alias.Attribute("name"), formula);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkbookNamedListsQualifyRelativeRowsAndShareOffsetDependencies(bool sharedWithOffset)
    {
        var offsetRule = sharedWithOffset ? """
            <table:content-validation table:name="Offset" table:base-cell-address="$Entry.$B$3"
              table:condition="of:cell-content-is-in-list(OFFSET(Choices;0;0;3;1))"/>
            """ : "";
        var offsetCell = sharedWithOffset ? """<table:table-cell table:content-validation-name="Offset"/>""" : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="PermitBlank" table:base-cell-address="$Entry.$B$3"
                table:allow-empty-cell="true" table:condition="of:cell-content-is-in-list(Choices)"/>
              <table:content-validation table:name="RejectBlank" table:base-cell-address="$Entry.$B$3"
                table:allow-empty-cell="false" table:condition="of:cell-content-is-in-list(Choices)"/>
              {{offsetRule}}
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row table:number-rows-repeated="2"><table:table-cell/></table:table-row>
              <table:table-row>
                <table:table-cell office:value-type="string"><text:p>apple</text:p></table:table-cell>
                <table:table-cell table:content-validation-name="PermitBlank"/>
                <table:table-cell table:content-validation-name="RejectBlank"/>
                {{offsetCell}}
              </table:table-row>
              <table:table-row><table:table-cell/></table:table-row>
              <table:table-row><table:table-cell office:value-type="string"><text:p>pear</text:p></table:table-cell></table:table-row>
              <table:table-row table:number-rows-repeated="2"><table:table-cell/></table:table-row>
              <table:table-row>
                <table:table-cell office:value-type="string"><text:p>plum</text:p></table:table-cell>
                <table:table-cell table:content-validation-name="PermitBlank"/>
                <table:table-cell table:content-validation-name="RejectBlank"/>
              </table:table-row>
            </table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:base-cell-address="$Entry.$B$3" table:cell-range-address="$Entry.$A3:$Entry.$A5"/>
              <table:named-range table:name="Unused" table:base-cell-address="$Entry.$B$3" table:cell-range-address="$Entry.$A3:$Entry.$A5"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
            var names = book.Descendants(S + "definedName").ToArray();
            var original = Assert.Single(names, n => (string?)n.Attribute("name") == "Choices");
            var caller = sharedWithOffset ? """ROW(INDIRECT("RC",FALSE()))""" : "ROW('Entry'!$A1)";
            const string grid = "'Entry'!$A$1:$XFD$1048576";
            Assert.Equal($"INDEX({grid},{caller},1):INDEX({grid},IF({caller}+2>1048576,1048577,{caller}+2),1)", original.Value);
            Assert.Null(original.Attribute("localSheetId"));
            Assert.Contains("ROW(!$A1)", Assert.Single(names, n => (string?)n.Attribute("name") == "Unused").Value, StringComparison.Ordinal);
            var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").ToArray();
            foreach (var address in new[] { "B3", "C3", "B8", "C8" })
            {
                var rule = Assert.Single(rules, n => (string?)n.Attribute("sqref") == address);
                var formula = rule.Element(S + "formula1")?.Value;
                var alias = Assert.Single(names, n => "'Entry'!" + (string?)n.Attribute("name") == formula);
                Assert.Equal("0", (string?)alias.Attribute("localSheetId"));
                Assert.Equal("Choices", alias.Value);
                Assert.Equal(address.StartsWith('B') ? "1" : "0", (string?)rule.Attribute("allowBlank"));
            }
            if (sharedWithOffset)
            {
                var rule = Assert.Single(rules, n => (string?)n.Attribute("sqref") == "D3");
                var formula = rule.Element(S + "formula1")?.Value;
                var source = Assert.Single(names, n => "'Entry'!" + (string?)n.Attribute("name") == formula);
                Assert.Contains("OFFSET(", source.Value, StringComparison.Ordinal);
                Assert.Single(names, n => n.Value == "Choices"
                    && source.Value.Contains("'Entry'!" + (string?)n.Attribute("name"), StringComparison.Ordinal));
            }
        });
    }

    [Theory]
    [InlineData("Entry", false, true)]
    [InlineData("Data O''Brien", false, true)]
    [InlineData("Entry", true, true)]
    [InlineData("Entry", false, false)]
    public async Task CrossSheetWorkbookListsKeepTheirSourceAndLookupScopes(string basis, bool absoluteRows, bool bindList)
    {
        var first = absoluteRows ? "$A$3" : "$A3";
        var last = absoluteRows ? "$A$5" : "$A5";
        var binding = bindList ? """table:content-validation-name="List" """ : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$'{{basis}}'.$B$3"
                table:allow-empty-cell="true" table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Data O'Brien">
              <table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions>
                <table:named-range table:name="Choices" table:cell-range-address="$'Data O''Brien'.$D$3:$'Data O''Brien'.$D$5"/>
              </table:named-expressions>
            </table:table>
            <table:table table:name="Entry">
              <table:table-row table:number-rows-repeated="2"><table:table-cell/></table:table-row>
              <table:table-row>
                <table:table-cell/>
                <table:table-cell {{binding}}/>
                <table:table-cell table:formula="of:=SUM(Choices)" office:value-type="float" office:value="5"/>
              </table:table-row>
            </table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:base-cell-address="$Entry.$B$3"
                table:cell-range-address="$'Data O''Brien'.{{first}}:$'Data O''Brien'.{{last}}"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
            var names = book.Descendants(S + "definedName").ToArray();
            var global = Assert.Single(names, n => (string?)n.Attribute("name") == "Choices" && n.Attribute("localSheetId") is null);
            const string dataSheet = "'Data O''Brien'!";
            const string grid = dataSheet + "$A$1:$XFD$1048576";
            var caller = bindList && basis == "Entry" ? $"ROW({dataSheet}$A1)" : "ROW(!$A1)";
            Assert.Equal(absoluteRows ? dataSheet + "$A$3:$A$5"
                : $"INDEX({grid},{caller},1):INDEX({grid},IF({caller}+2>1048576,1048577,{caller}+2),1)", global.Value);
            var local = Assert.Single(names, n => (string?)n.Attribute("name") == "Choices" && (string?)n.Attribute("localSheetId") == "0");
            Assert.Equal(dataSheet + "$D$3:$D$5", local.Value);
            var sheet = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet2.xml");
            var ordinary = Assert.Single(sheet.Descendants(S + "c"), c => (string?)c.Attribute("r") == "C3");
            Assert.Equal("SUM(Choices)", ordinary.Element(S + "f")?.Value);
            Assert.Equal("5", ordinary.Element(S + "v")?.Value);
            var rules = sheet.Descendants(S + "dataValidation");
            if (!bindList) { Assert.Empty(rules); return; }

            var rule = Assert.Single(rules);
            var alias = Assert.Single(names, n => (string?)n.Attribute("hidden") == "1");
            Assert.Equal("B3", (string?)rule.Attribute("sqref"));
            Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
            Assert.Equal(basis == "Entry" ? "Choices" : dataSheet + "Choices", alias.Value);
            Assert.Equal(basis == "Entry" ? "1" : "0", (string?)alias.Attribute("localSheetId"));
            Assert.Equal($"'{basis}'!" + (string?)alias.Attribute("name"), rule.Element(S + "formula1")?.Value);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkbookNamedListsTrackTheFixedRowAndRelativeColumnsOnOneSheet(bool multipleSheets)
    {
        var peer = multipleSheets ? """<table:table table:name="Peer"><table:table-row><table:table-cell/></table:table-row></table:table>""" : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="PermitBlank" table:base-cell-address="$Entry.$B$3"
                table:allow-empty-cell="true" table:condition="of:cell-content-is-in-list(Choices)"/>
              <table:content-validation table:name="RejectBlank" table:base-cell-address="$Entry.$B$3"
                table:allow-empty-cell="false" table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row table:number-rows-repeated="2"><table:table-cell/></table:table-row>
              <table:table-row>
                <table:table-cell/>
                <table:table-cell table:content-validation-name="PermitBlank"/>
                <table:table-cell table:content-validation-name="RejectBlank"/>
              </table:table-row>
            </table:table>
            {{peer}}
            <table:named-expressions>
              <table:named-range table:name="Choices" table:base-cell-address="$Entry.$B$3" table:cell-range-address="$Entry.B$10:$Entry.D$10"/>
              <table:named-range table:name="Unused" table:base-cell-address="$Entry.$B$3" table:cell-range-address="$Entry.B$10:$Entry.D$10"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
            var names = book.Descendants(S + "definedName").ToArray();
            var original = Assert.Single(names, n => (string?)n.Attribute("name") == "Choices");
            const string fallback = "INDEX('Entry'!$A$1:$XFD$1048576,10,COLUMN(!A$1)):INDEX('Entry'!$A$1:$XFD$1048576,10,IF(COLUMN(!A$1)+2>16384,16385,COLUMN(!A$1)+2))";
            const string qualified = "INDEX('Entry'!$10:$10,1,COLUMN('Entry'!A$1)):INDEX('Entry'!$10:$10,1,IF(COLUMN('Entry'!A$1)+2>16384,16385,COLUMN('Entry'!A$1)+2))";
            Assert.Equal(multipleSheets ? fallback : qualified, original.Value);
            Assert.Null(original.Attribute("localSheetId"));
            Assert.Equal(fallback, Assert.Single(names, n => (string?)n.Attribute("name") == "Unused").Value);
            var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").ToArray();
            Assert.Equal(["B3", "C3"], rules.Select(n => (string?)n.Attribute("sqref")));
            Assert.Equal(["1", "0"], rules.Select(n => (string?)n.Attribute("allowBlank")));
            foreach (var rule in rules)
            {
                var formula = rule.Element(S + "formula1")?.Value;
                var alias = Assert.Single(names, n => "'Entry'!" + (string?)n.Attribute("name") == formula);
                Assert.Equal("0", (string?)alias.Attribute("localSheetId"));
                Assert.Equal("Choices", alias.Value);
                Assert.Equal("0", (string?)rule.Attribute("showDropDown"));
            }
        });
    }

    [Theory]
    [InlineData("direct", true)]
    [InlineData("shared-recipient", false)]
    [InlineData("different-lookup-base", false)]
    [InlineData("same-sheet", false)]
    [InlineData("other-recipient", false)]
    [InlineData("authored-alias", false)]
    [InlineData("ordinary-other", false)]
    [InlineData("compound-global", false)]
    [InlineData("ordinary-shadow", true)]
    [InlineData("qualified-shadow", true)]
    public Task CrossSheetHorizontalWorkbookListQualifiesExactlyOneDirectRecipient(string scenario, bool qualified)
        // The original recipient case keeps its test identity and now qualifies with a second lookup scope.
        => AssertCrossSheetHorizontalWorkbookListScope(scenario, qualified || scenario == "other-recipient");

    [Theory]
    [InlineData("two-consumers", true)]
    [InlineData("two-left-consumers", true)]
    [InlineData("two-nested", false)]
    [InlineData("two-left-nested", false)]
    [InlineData("two-computed-index", false)]
    [InlineData("two-compound-global", false)]
    [InlineData("two-positive-left-offset", false)]
    [InlineData("three-recipients", true)]
    [InlineData("three-left-disjoint", true)]
    [InlineData("three-left-nested", false)]
    public Task CrossSheetHorizontalWorkbookListChecksSharedRecipientAndConsumerScope(string scenario, bool qualified)
        => AssertCrossSheetHorizontalWorkbookListScope(scenario, qualified);

    private static async Task AssertCrossSheetHorizontalWorkbookListScope(string scenario, bool qualified)
    {
        var threeRecipients = scenario.StartsWith("three-", StringComparison.Ordinal);
        var extendsLeft = scenario.StartsWith("two-left-", StringComparison.Ordinal)
            || scenario.StartsWith("three-left-", StringComparison.Ordinal);
        var extra = scenario switch
        {
            "shared-recipient" => ("Other", "Entry", "PermitBlank"),
            "different-lookup-base" => ("Other", "Entry", "Extra"),
            "same-sheet" => ("Source", "Source", "Extra"),
            "other-recipient" => ("Other", "Other", "Extra"),
            _ when scenario.StartsWith("two-", StringComparison.Ordinal) || threeRecipients => ("Peer", "Peer", "Extra"),
            "authored-alias" => ("Other", "Other", "Extra"),
            _ => ("", "", ""),
        };
        var extraRule = extra.Item3 == "Extra"
            ? Rule("Extra", extra.Item2, scenario == "authored-alias" ? "Alias" : "Choices", false, "A") : "";
        var alias = scenario switch
        {
            "authored-alias" => """
                <table:named-expression table:name="Alias" table:base-cell-address="$Other.$A$2" table:expression="of:=Choices"/>
                """,
            "compound-global" or "two-compound-global" => """
                <table:named-expression table:name="Total" table:expression="of:=SUM(cHoIcEs)"/>
                """,
            _ => "",
        };
        var otherCells = scenario switch
        {
            "ordinary-other" => FormulaCell("SUM(cHoIcEs)"),
            "two-consumers" or "two-left-consumers" => FormulaCell("SUM(cHoIcEs)") + FormulaCell("INDEX(cHoIcEs;1;3)"),
            "two-nested" or "two-left-nested" => FormulaCell("SUM(cHoIcEs)+1"),
            "two-computed-index" => FormulaCell("INDEX(cHoIcEs;1;1+2)"),
            "three-left-nested" => Cell("Third") + FormulaCell("SUM(cHoIcEs)+1"),
            _ when threeRecipients => Cell("Third"),
            "qualified-shadow" => FormulaCell("SUM('Shadow'.cHoIcEs)"),
            _ => extra.Item1 == "Other" ? Cell(extra.Item3) : "<table:table-cell/>",
        };
        var shadowCells = Cell("ShadowRule") + (scenario == "ordinary-shadow" ? FormulaCell("SUM(cHoIcEs)") : "");
        var shadow = """
            <table:named-expressions>
              <table:named-range table:name="Choices" table:base-cell-address="$Shadow.$A$2" table:cell-range-address="$Shadow.$B$1:$Shadow.$D$1"/>
            </table:named-expressions>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              {{Rule("PermitBlank", "Entry", "Choices", true, "A")}}
              {{Rule("RejectBlank", "Entry", "Choices", false, "A")}}
              {{Rule("ShadowRule", "Shadow", "Choices", false, "A")}}
              {{extraRule}}
              {{(threeRecipients ? Rule("Third", "Other", "Choices", false, "A") : "")}}
              {{(scenario == "three-left-disjoint" ? Rule("Disjoint", "Entry", "Choices", true, "E") : "")}}
            </table:content-validations>
            {{Sheet("Entry", Cell("PermitBlank") + Cell("RejectBlank")
              + (scenario == "three-left-disjoint" ? """<table:table-cell table:number-columns-repeated="2"/>""" + Cell("Disjoint") : ""), "")}}
            {{Sheet("Source", extra.Item1 == "Source" ? Cell(extra.Item3) : "<table:table-cell/>", "")}}
            {{Sheet("Shadow", shadowCells, shadow)}}
            {{Sheet("Other", otherCells, "")}}
            {{(extra.Item1 == "Peer" ? Sheet("Peer", Cell("Extra"), "") : "")}}
            <table:named-expressions>
              <table:named-range table:name="Choices" table:base-cell-address="{{(extendsLeft ? "$Entry.$C$2" : "$Entry.$A$2")}}"
                table:cell-range-address="{{(scenario == "two-positive-left-offset" ? "$Source.B$1:$Source.D$1" : "$Source.A$1:$Source.C$1")}}"/>
              {{alias}}
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
            var names = book.Descendants(S + "definedName").ToArray();
            var original = Assert.Single(names, n => (string?)n.Attribute("name") == "Choices" && n.Attribute("localSheetId") is null);
            const string fallback = "INDEX('Source'!$A$1:$XFD$1048576,1,COLUMN(!A$1)):INDEX('Source'!$A$1:$XFD$1048576,1,IF(COLUMN(!A$1)+2>16384,16385,COLUMN(!A$1)+2))";
            const string crossSheet = "INDEX('Source'!$1:$1,1,COLUMN('Source'!A$1)):INDEX('Source'!$1:$1,1,IF(COLUMN('Source'!A$1)+2>16384,16385,COLUMN('Source'!A$1)+2))";
            if (extendsLeft)
            {
                const string leftFallback = "INDEX('Source'!$A$1:$XFD$1048576,1,IF(COLUMN(!A$1)-2<1,16385,COLUMN(!A$1)-2)):INDEX('Source'!$A$1:$XFD$1048576,1,COLUMN(!A$1))";
                const string leftCrossSheet = "INDEX('Source'!$1:$1,1,IF(COLUMN('Source'!A$1)-2<1,16385,COLUMN('Source'!A$1)-2)):INDEX('Source'!$1:$1,1,COLUMN('Source'!A$1))";
                Assert.Equal(qualified ? leftCrossSheet : leftFallback, original.Value);
            }
            else if (scenario == "two-positive-left-offset")
            { Assert.StartsWith("INDEX('Source'!$A$1:$XFD$1048576,1,IF(COLUMN(!A$1)+1", original.Value, StringComparison.Ordinal); }
            else { Assert.Equal(qualified ? crossSheet : fallback, original.Value); }
            Assert.Equal("'Shadow'!$B$1:$D$1", Assert.Single(names,
                n => (string?)n.Attribute("name") == "Choices" && (string?)n.Attribute("localSheetId") == "2").Value);
            Assert.Single(names, n => (string?)n.Attribute("localSheetId") == "2" && n.Value == "'Shadow'!Choices");
            var entry = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").ToArray();
            Assert.Equal(scenario == "three-left-disjoint" ? ["1", "0", "1"] : ["1", "0"],
                entry.Select(rule => (string?)rule.Attribute("allowBlank")));
            if (scenario == "three-left-disjoint")
            {
                Assert.Equal(["A2", "B2", "E2"], entry.Select(rule => (string?)rule.Attribute("sqref")));
            }
            if (threeRecipients)
            {
                AssertRecipient(4, "Other");
                AssertRecipient(5, "Peer");
            }
            if (scenario is "compound-global" or "two-compound-global")
            {
                Assert.Equal("SUM(cHoIcEs)", Assert.Single(names, n => (string?)n.Attribute("name") == "Total").Value);
            }
            if (scenario is "other-recipient" or "two-consumers" or "two-left-consumers")
            {
                var other = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet4.xml");
                var peer = scenario is "two-consumers" or "two-left-consumers";
                if (peer) { Assert.Equal(["SUM(cHoIcEs)", "INDEX(cHoIcEs,1,3)"], other.Descendants(S + "f").Select(f => f.Value)); }
                AssertRecipient(peer ? 5 : 4, peer ? "Peer" : "Other");
            }
            if (scenario is "ordinary-other" or "ordinary-shadow" or "qualified-shadow")
            {
                var member = scenario == "ordinary-shadow" ? "xl/worksheets/sheet3.xml" : "xl/worksheets/sheet4.xml";
                var worksheet = SpreadsheetFormulaTests.Read(zip, member);
                Assert.Equal(scenario == "qualified-shadow" ? "SUM('Shadow'!cHoIcEs)" : "SUM(cHoIcEs)",
                    Assert.Single(worksheet.Descendants(S + "f")).Value);
            }
            void AssertRecipient(int worksheetIndex, string name)
            {
                var sheet = SpreadsheetFormulaTests.Read(zip, $"xl/worksheets/sheet{worksheetIndex}.xml");
                var operand = Assert.Single(sheet.Descendants(S + "formula1")).Value;
                var recipient = Assert.Single(names, n => operand == $"'{name}'!" + (string?)n.Attribute("name"));
                Assert.Equal((worksheetIndex - 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    (string?)recipient.Attribute("localSheetId"));
                Assert.Equal("Choices", recipient.Value);
            }
        });

        static string Rule(string name, string basis, string list, bool blanks, string column)
            => $"""
                <table:content-validation table:name="{name}" table:base-cell-address="${basis}.${column}$2"
                  table:allow-empty-cell="{(blanks ? "true" : "false")}" table:condition="of:cell-content-is-in-list({list})"/>
                """;

        static string Cell(string rule) => $"""<table:table-cell table:content-validation-name="{rule}"/>""";

        static string FormulaCell(string formula)
            => $"""<table:table-cell table:formula="of:={formula}" office:value-type="float" office:value="0"/>""";

        static string Sheet(string name, string cells, string definitions) => $"""
            <table:table table:name="{name}">
              <table:table-row><table:table-cell/></table:table-row>
              <table:table-row>{cells}</table:table-row>
              {definitions}
            </table:table>
            """;
    }

    [Fact]
    public async Task CrossSheetHorizontalWorkbookListKeepsGlobalMappingWhenAnOrdinaryFormulaLosesItsLocalShadow()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row><table:table-cell table:content-validation-name="List"/></table:table-row>
            </table:table>
            <table:table table:name="Source">
              <table:table-row><table:table-cell office:value-type="float" office:value="1"/></table:table-row>
            </table:table>
            <table:table table:name="Shadow">
              <table:table-row><table:table-cell table:formula="of:=SUM(cHoIcEs)" office:value-type="float" office:value="0"/></table:table-row>
              <table:named-expressions>
                <table:named-expression table:name="Choices" table:expression="of:=UNKNOWNFUNC()"/>
              </table:named-expressions>
            </table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Source.A$1:$Source.C$1"/>
            </table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("UNKNOWNFUNC", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var name = Assert.Single(book.Descendants(S + "definedName"), n => (string?)n.Attribute("name") == "Choices");
        Assert.Null(name.Attribute("localSheetId"));
        Assert.StartsWith("INDEX('Source'!$A$1:$XFD$1048576,1,COLUMN(!A$1))", name.Value, StringComparison.Ordinal);
        var sheet = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        Assert.Equal("SUM(cHoIcEs)", Assert.Single(sheet.Descendants(S + "f")).Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("INDEX([.$A$1:.$B$3];0;IF([.$E$1]>0;1;2))", "INDEX(")]
    [InlineData("INDEX([.$A$1:.$B$3];CHOOSE([.$E$1];1;2);0)", "INDEX(")]
    [InlineData("( IF(TRUE();INDEX([.$A$1:.$B$3];2;0);OFFSET([.$A$1:.$A$3];0;0)) )", "(IF(")]
    [InlineData("CHOOSE([.$E$1];[.$A$1:.$A$3];[.$A$1:.$C$1])", "CHOOSE(")]
    public async Task ListSelectorsKeepReferencesInTheBindingSheet(string expression, string prefix)
    {
        using var input = Source(expression);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var name = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
        Assert.Equal("0", (string?)name.Attribute("localSheetId"));
        Assert.Equal("1", (string?)name.Attribute("hidden"));
        Assert.StartsWith(prefix, name.Value);
        Assert.Contains("$A$1:", name.Value, StringComparison.Ordinal);
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Equal("list", (string?)rule.Attribute("type"));
        Assert.Equal("'Entry'!" + (string?)name.Attribute("name"), rule.Element(S + "formula1")?.Value);
    }

    [Theory]
    [InlineData("[Other.$A$1:.$A$3]")]
    [InlineData("[$Entry.$A$1:$Other.$A$3]")]
    [InlineData("SUM([.$A$1:.$A$3])")]
    public async Task UnmappedSourceExpressionsRemainExplicitLosses(string expression)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(expression); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var task = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { var error = await Assert.ThrowsAsync<ConversionException>(() => task); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); }
            else { await task; Assert.NotEmpty(sink.Diagnostics); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation")); }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("INDEX(MissingList;0;IF([.$E$1]>0;1;0))", "one row or column")]
    [InlineData("IF([.$E$1]>0;MissingList;[.$A$1:.$A$2])", "one row or column")]
    [InlineData("INDEX([.$A$1:.$A$2];IF([.$E$1:.$E$2]>0;1;2);0)", "scalar positions")]
    public async Task ListSelectorsReportUnmappedShapes(string expression, string reason)
    {
        using var input = Source(expression);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Collection(sink.Diagnostics,
            rule => Assert.Contains(reason, rule.Message, StringComparison.Ordinal),
            binding => Assert.Equal("D1", binding.Cell));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("IF([.E$1]>0;[$Other.$A$1:.$B$2];[$Other.$A$1:.$A$2])", "IF(INDEX('Entry'!$A$1:$XFD$1048576,")]
    [InlineData("CHOOSE([.$E$1];[$Other.$A$1:.$A$2];IF([.$F$1]>0;[$Other.$A$1:.$B$2];NA()))", "CHOOSE(")]
    public async Task RectangularSelectorsUsePhysicalRangesAndKeepNativeBranches(string source, string function)
    {
        using var input = Source(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var name = Assert.Single(book.Descendants(S + "definedName"));
        Assert.Equal("0", (string?)name.Attribute("localSheetId"));
        Assert.StartsWith(function, name.Value);
        Assert.Contains("'_OdsOoxValidation'!$A$1:$A$4", name.Value, StringComparison.Ordinal);
        Assert.Contains("'Other'!$A$1:$A$2", name.Value, StringComparison.Ordinal);
        var dataValidation = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Equal("'Entry'!" + (string?)name.Attribute("name"), dataValidation.Element(S + "formula1")?.Value);
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        var projection = Assert.Single(helper.Descendants(S + "f"));
        Assert.Equal("A1:A4", (string?)projection.Attribute("ref"));
        Assert.Equal("_xlfn.TOCOL(IF(ISBLANK('Other'!$A$1:$B$2),\"\",'Other'!$A$1:$B$2))", projection.Value);
    }

    [Theory]
    [InlineData("INDEX([$Other.$A$1:.$B$2])", 0)]
    [InlineData("INDEX([$Other.$A$1:.$B$2];[.$E$1])", 1)]
    [InlineData("INDEX([$Other.$A$1:.$B$2];[.E$1];[.$F$1];[.$G$1])", 3)]
    public async Task RectangularIndexKeepsEachPositionInOneScopedName(string source, int positionCount)
    {
        using var input = Source(source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        Assert.Equal(positionCount + 1, names.Length);
        var selector = names[^1];
        Assert.All(names, name => Assert.Equal("0", (string?)name.Attribute("localSheetId")));
        Assert.Contains("'_OdsOoxValidation'!$A$1:$A$4", selector.Value, StringComparison.Ordinal);
        Assert.Contains("INDEX('Other'!$A$1:$B$2,", selector.Value, StringComparison.Ordinal);
        foreach (var name in names[..^1])
        {
            Assert.StartsWith("_xlfn.LET(", name.Value);
            var qualified = "'Entry'!" + (string?)name.Attribute("name");
            var uses = selector.Value.StartsWith("IF(" + qualified + "=1,", StringComparison.Ordinal) ? 1 : 2;
            Assert.Equal(uses, selector.Value.Split(qualified, StringSplitOptions.None).Length - 1);
        }
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Equal("'Entry'!" + (string?)selector.Attribute("name"), rule.Element(S + "formula1")?.Value);
    }

    [Fact]
    public async Task NestedIndexUsesTheSameProjectionAsAnAdjacentBranch()
    {
        using var input = Source("IF([.$E$1]>0;INDEX([$Other.$A$1:.$B$2];[.$F$1];0);[$Other.$A$3:.$B$4])");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        Assert.Equal(2, names.Length);
        Assert.Contains("'_OdsOoxValidation'!$A$1:$A$4", names[1].Value, StringComparison.Ordinal);
        Assert.Contains("'_OdsOoxValidation'!$A$5:$A$8", names[1].Value, StringComparison.Ordinal);
        var projection = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml").Descendants(S + "f"));
        Assert.Equal("A1:A8", (string?)projection.Attribute("ref"));
    }

    [Fact]
    public async Task IndexWithAnEmptyAreaPositionRetainsItsErrorWithoutAProjection()
    {
        using var input = Source("INDEX([$Other.$A$1:.$B$2];0;0;)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var name = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
        Assert.Equal("INDEX('Other'!$A$1:$B$2,0,0,#VALUE!)", name.Value);
        Assert.Null(zip.GetEntry("xl/metadata.xml"));
    }

    [Fact]
    public async Task AnOutOfGridRelativeBranchKeepsTheOtherList()
    {
        using var input = Source("IF([.$F$1]=1;[$Other.$A1:.$B2];[$Other.$A$1:.$A$2])");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var name = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
        Assert.Equal("IF('Entry'!$F$1=1,#REF!,'Other'!$A$1:$A$2)", name.Value);
        Assert.Null(zip.GetEntry("xl/metadata.xml"));
        Assert.Equal("'Entry'!" + (string?)name.Attribute("name"), SpreadsheetPrintTests.Sheet(zip).Descendants(S + "formula1").Single().Value);
    }

    [Fact]
    public async Task IndexWithAnOmittedColumnCanSelectAlongACollapsedRow()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(INDEX([$Other.$A$1:.$B1];[.$D$1]))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        Assert.Equal(2, names.Length);
        var position = "'Entry'!" + (string?)names[0].Attribute("name");
        var selector = names[1].Value;
        Assert.Contains("ROWS(INDEX('Other'!", selector, StringComparison.Ordinal);
        Assert.Contains("=1,1," + position + ")", selector, StringComparison.Ordinal);
        Assert.Contains("=1," + position + ",0)", selector, StringComparison.Ordinal);
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Equal("A1:A2", (string?)rule.Attribute("sqref"));
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        Assert.Equal("A1:A4", (string?)Assert.Single(helper.Descendants(S + "f")).Attribute("ref"));
    }

    [Fact]
    public async Task AnOutOfGridRelativeIndexHasNoProjectedCells()
    {
        using var input = Source("INDEX([$Other.$A1:.$B2];[.$F$1];0)");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(zip.GetEntry("xl/metadata.xml"));
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        Assert.Equal(2, names.Length);
        Assert.Contains("#REF!,INDEX(", names[^1].Value, StringComparison.Ordinal);
        Assert.Contains("1048577", names[^1].Value, StringComparison.Ordinal);
        Assert.Equal("'Entry'!" + (string?)names[^1].Attribute("name"), SpreadsheetPrintTests.Sheet(zip).Descendants(S + "formula1").Single().Value);
    }

    [Fact]
    public async Task RelativeSelectorSplitsBindingsAndReusesTheFixedBranch()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(IF([.$Y$1]=1;[$Other.$A1:.$XFD2];[$Other.$A$1:.$B$2]))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row table:number-rows-repeated="70">
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var names = book.Descendants(S + "definedName").ToArray();
        var router = Assert.Single(names, name => name.Value.StartsWith("INDIRECT(", StringComparison.Ordinal));
        Assert.Equal("0", (string?)router.Attribute("localSheetId"));
        Assert.Equal(3, names.Length);
        Assert.All(names.Except([router]), name => Assert.Equal(
            $"IF('Entry'!$Y$1=1,'Entry'!{(string?)router.Attribute("name")},'_OdsOoxValidation'!$C$1:$C$4)", name.Value));
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        Assert.Equal(["A1:A1048576", "C1:C4", "D1:D131072"], helper.Descendants(S + "f").Select(f => (string?)f.Attribute("ref")));
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").ToArray();
        Assert.Equal(["A1:A63", "A64:A70"], rules.Select(rule => (string?)rule.Attribute("sqref")));
    }

    [Fact]
    public async Task RelativeSelectorGroupsInvalidCallerColumns()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$E$1"
                table:condition="of:cell-content-is-in-list(IF([.$Y$1]=1;[$Other.A$1:.B$2];[$Other.$A$1:.$A$2]))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:number-columns-repeated="7" table:content-validation-name="List"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").ToArray();
        Assert.Equal(["A1:D1", "E1", "F1", "G1"], rules.Select(rule => (string?)rule.Attribute("sqref")));
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        var router = Assert.Single(names, name => name.Value.StartsWith("INDIRECT(", StringComparison.Ordinal));
        Assert.Equal(5, names.Length);
        Assert.All(names.Except([router]), name => Assert.Equal(
            $"IF('Entry'!$Y$1=1,'Entry'!{(string?)router.Attribute("name")},'Other'!$A$1:$A$2)", name.Value));
    }

    [Fact]
    public async Task OversizedRelativeBranchOmitsOnlyAffectedBindings()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(IF([.$Y$1]=1;[$Other.$A$1:.$B524288];[$Other.$A$1:.$A$2]))"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("A2", warning.Cell);
        Assert.Contains("branch exceeds the XLSX column height", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("A1", (string?)Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation")).Attribute("sqref"));
        var projection = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml").Descendants(S + "f"));
        Assert.Equal("A1:A1048576", (string?)projection.Attribute("ref"));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(true, "requires automatic calculation")]
    [InlineData(false, "branch exceeds the XLSX column height")]
    public async Task AFailedRectangularSelectorOmitsItsWholeBindingAndProjection(bool manual, string reason)
    {
        var oversized = manual ? "[$Other.$A$1:.$B$2]" : "[$Other.$A$1:.$B$524289]";
        using var input = Source("IF([.$E$1]>0;[$Other.$A$1:.$B$3];" + oversized + ")");
        if (manual)
        {
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
                DocumentSettingsTests.Item("AutoCalculate", "boolean", "false")));
        }
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("D1", warning.Cell);
        Assert.Contains(reason, warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(zip.GetEntry("xl/metadata.xml"));
        Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task UnusedRangeRulesDoNotAddNativeAliasDefinitions()
    {
        using var original = Source("[.$A$1:.$A$3]", "", false);
        using var output = await SpreadsheetFormulaTests.Convert(original); using var result = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Empty(SpreadsheetFormulaTests.Read(result, "xl/workbook.xml").Descendants(S + "definedName"));
    }

    [Theory]
    [InlineData("[.$XFE$1]", ConversionDiagnosticCode.FormatLimit)]
    [InlineData("[.$A$1048577]", ConversionDiagnosticCode.FormatLimit)]
    [InlineData("[.$A$0]", ConversionDiagnosticCode.InvalidContent)]
    public async Task SourceCoordinateBoundsFailInBothPoliciesAndRefund(string expression, ConversionDiagnosticCode code)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(expression); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(code, error.Diagnostic.Code); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
        }
    }

    [Theory]
    [InlineData("[Entry.$A$1:.$A$3]", "$A$1:$A$3", true)]
    [InlineData("[.$A4:.$A6]", "$A1:$A3", true)]
    [InlineData("[.D4]", "D1", true)]
    public async Task RelativeAreasKeepCallerCoordinatesAndGuards(string expression, string expected, bool inline)
    {
        using var input = Source(expression); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        CheckSource(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml"),
            Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation")), expected, inline);
    }

    [Fact]
    public async Task AnOffGridRectangularSourceRetainsItsBindingAndPhysicalError()
    {
        using var input = Source("[.$A1:.$B3]");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation"));
        Assert.Equal("D1", rule.Element(Xm + "sqref")?.Value);
        var lookup = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        var error = Assert.Single(lookup.Descendants(S + "c"), n => (string?)n.Attribute("t") == "e");
        Assert.Equal("#N/A", error.Element(S + "v")?.Value);
        Assert.Empty(lookup.Descendants(S + "f"));
    }

    [Fact]
    public async Task AListBindingKeepsItsGuardWhenARepeatedRowPassesTheGridEdge()
    {
        const string source = "cell-content-is-in-list([.$B1048575:.$B1048576])";
        using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule(source, "", ""),
            "<table:table-row table:number-rows-repeated=\"2\">" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        Assert.Equal("A1:A2", (string?)rule.Attribute("sqref"));
        var name = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
        Assert.Equal((string?)name.Attribute("name"), rule.Element(S + "formula1")?.Value);
        Assert.Contains("IF(ROW(!$A1)+1048575>1048576,1048577,ROW(!$A1)+1048575)", name.Value, StringComparison.Ordinal);
    }

    private static void CheckSource(XDocument book, XElement rule, string expected, bool inline)
    {
        var names = book.Descendants(S + "definedName");
        var formula = rule.Element(S + "formula1")?.Value;
        if (inline) { Assert.Empty(names); Assert.Equal(expected, formula); }
        else
        {
            var name = Assert.Single(names);
            Assert.Equal("1", (string?)name.Attribute("hidden"));
            Assert.Equal("0", (string?)name.Attribute("localSheetId"));
            if (expected == "#REF!") { Assert.Equal(expected, name.Value); }
            else { Assert.StartsWith("'_OdsOoxValidation'!$A$1:$A$", name.Value); }
            Assert.Equal("'Entry'!" + (string?)name.Attribute("name"), formula);
        }
    }

    [Fact]
    public async Task RectangularListsShareTheHelperAndKeepTheirOwnColumnOffsets()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Allow" table:base-cell-address="$Entry.$D$1"
                table:condition="of:cell-content-is-in-list([.A1:.B2])"/>
              <table:content-validation table:name="Reject" table:base-cell-address="$Entry.$E$1" table:allow-empty-cell="false"
                table:condition="of:cell-content-is-in-list([.A1:.B2])"/>
            </table:content-validations>
            <table:table table:name="Entry">
              <table:table-row table:number-rows-repeated="2">
                <table:table-cell table:number-columns-repeated="3"/>
                <table:table-cell table:content-validation-name="Allow"/>
                <table:table-cell table:content-validation-name="Reject"/>
              </table:table-row>
              <table:table-row><table:table-cell/></table:table-row>
              <table:table-row>
                <table:table-cell table:number-columns-repeated="3"/>
                <table:table-cell table:content-validation-name="Allow"/>
              </table:table-row>
            </table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var names = book.Descendants(S + "definedName").ToArray();
        Assert.Equal(8, names.Length);
        Assert.All(names, name =>
        {
            Assert.Null(name.Attribute("localSheetId"));
            Assert.Equal("1", (string?)name.Attribute("hidden"));
            Assert.StartsWith("'_OdsOoxValidation2'!", name.Value);
        });
        Assert.Equal("veryHidden", (string?)book.Descendants(S + "sheet").Last().Attribute("state"));
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet2.xml");
        var formula = Assert.Single(helper.Descendants(S + "f"));
        Assert.Equal("A1:A10", (string?)formula.Attribute("ref"));
        Assert.Equal("array", (string?)formula.Attribute("t"));
        Assert.Equal("_xlfn.TOCOL(IF(ISBLANK('Entry'!$A$1:$B$5),\"\",'Entry'!$A$1:$B$5))", formula.Value);
        Assert.Equal("1", (string?)Assert.Single(helper.Descendants(S + "c"), cell => cell.Element(S + "f") is not null).Attribute("cm"));
        var metadata = SpreadsheetFormulaTests.Read(zip, "xl/metadata.xml");
        Assert.Equal("XLDAPR", (string?)metadata.Descendants(S + "metadataType").Single().Attribute("name"));
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(["D1:D2", "E1:E2", "D4"], rules.Select(rule => rule.Element(Xm + "sqref")?.Value));
        Assert.Equal(["1", "0", "1"], rules.Select(rule => (string?)rule.Attribute("allowBlank")));
        var formulas = rules.Select(rule => rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value).ToArray();
        Assert.All(formulas, formula => Assert.StartsWith("OFFSET(INDIRECT(ADDRESS(", formula));
        Assert.Contains("_OdsOox.ProjectedFirstColumn,COLUMN(INDIRECT(\"RC\",FALSE()))-3,", formulas[0]);
        Assert.Contains("_OdsOox.ProjectedFirstColumn,COLUMN(INDIRECT(\"RC\",FALSE()))-4,", formulas[1]);
        Assert.Equal(formulas[0], formulas[2]);
    }

    [Fact]
    public async Task GuardedAbsoluteListsShareExactSourcesAndKeepSeparateSpillColumns()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Allow" table:condition="of:cell-content-is-in-list([$Other.$A$1:.$B$2])">
                <table:error-message table:display="true" table:message-type="stop" table:title="Authored"><text:p>Keep this choice message.</text:p></table:error-message>
              </table:content-validation>
              <table:content-validation table:name="Reject" table:base-cell-address="$Entry.$D$1" table:allow-empty-cell="false"
                table:condition="of:cell-content-is-in-list([$other.$B$2:.$A$1])"/>
              <table:content-validation table:name="Distinct"
                table:condition="of:cell-content-is-in-list([$Other.$C$1:.$D$2])"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Allow" office:value-type="string" office:string-value="stored"/>
              <table:table-cell table:content-validation-name="Reject"/>
              <table:table-cell table:content-validation-name="Distinct"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell table:content-validation-name="Allow"/></table:table-row></table:table>
            <table:table table:name="_OdsOoxValidation"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(["A1", "C1"], sink.Diagnostics.Select(d => d.Cell));
        Assert.All(sink.Diagnostics, d => Assert.Contains("256 entries in Calc", d.Message, StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal("_OdsOoxValidation2", (string?)book.Descendants(S + "sheet").Last().Attribute("name"));
        var boxes = book.Descendants(S + "definedName").Where(n => ((string?)n.Attribute("name"))?.EndsWith(".Box", StringComparison.Ordinal) == true);
        Assert.Equal(["'Other'!$A$1:$B$2", "'Other'!$C$1:$D$2"], boxes.Select(n => n.Value));
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet4.xml");
        Assert.Equal(["D1:D256", "H1:H256"], helper.Descendants(S + "f")
            .Select(f => (string?)f.Attribute("ref")).OfType<string>());
        Assert.Equal(["G1", "K1"], helper.Descendants(S + "c").Where(c => (string?)c.Attribute("t") == "e")
            .Select(c => (string?)c.Attribute("r")));
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(["1", "0", "1"], rules.Select(r => (string?)r.Attribute("allowBlank")));
        Assert.Equal("Authored", (string?)rules[0].Attribute("errorTitle"));
        Assert.Equal("Keep this choice message.", (string?)rules[0].Attribute("error"));
        Assert.Equal(rules[0].Element(X14 + "formula1")?.Value, rules[1].Element(X14 + "formula1")?.Value);
        Assert.Equal(rules[0].Element(X14 + "formula1")?.Value, Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet2.xml")
            .Descendants(X14 + "formula1")).Value);
        Assert.Equal("stored", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "t").Single().Value);
    }

    [Fact]
    public async Task NamedRectanglesKeepTheirLiveProjectionAndAliasIdentities()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Allow" table:condition="of:cell-content-is-in-list(Choices)"/>
              <table:content-validation table:name="Reject" table:base-cell-address="$Entry.$A$1" table:allow-empty-cell="false"
                table:condition="of:cell-content-is-in-list(choices)"/>
              <table:content-validation table:name="Alias" table:condition="of:cell-content-is-in-list(AliasChoices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Allow"/>
              <table:table-cell table:content-validation-name="Reject"/>
              <table:table-cell table:content-validation-name="Alias"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell table:content-validation-name="Allow"/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Other.$A$1:$Other.$B$2"/>
              <table:named-expression table:name="AliasChoices" table:expression="of:=Choices"/>
            </table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var diagnostic = Assert.Single(strict.Diagnostics);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Contains("named rectangular validation list 'Choices'", diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        output.SetLength(0);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(["A1", "C1"], sink.Diagnostics.Select(d => d.Cell));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var names = book.Descendants(S + "definedName").ToDictionary(n => (string)n.Attribute("name")!, n => n.Value);
        Assert.Equal("'Other'!$A$1:$B$2", names["Choices"]);
        Assert.Equal("Choices", names["AliasChoices"]);
        Assert.Equal("Choices", names["_OdsOox.ValidationFixed1.Box"]);
        Assert.Equal("AliasChoices", names["_OdsOox.ValidationFixed2.Box"]);
        Assert.DoesNotContain(names.Keys, name => name.StartsWith("_OdsOox.ValidationRange", StringComparison.Ordinal));
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        Assert.Equal(["D1:D256", "H1:H256"], helper.Descendants(S + "f")
            .Select(f => (string?)f.Attribute("ref")).OfType<string>());
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(["1", "0", "1"], rules.Select(r => (string?)r.Attribute("allowBlank")));
        Assert.Equal(rules[0].Element(X14 + "formula1")?.Value, rules[1].Element(X14 + "formula1")?.Value);
        Assert.NotEqual(rules[0].Element(X14 + "formula1")?.Value, rules[2].Element(X14 + "formula1")?.Value);
        Assert.Equal(rules[0].Element(X14 + "formula1")?.Value, Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet2.xml")
            .Descendants(X14 + "formula1")).Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task HiddenCalcRectanglesUseTheLiveWorkbookAlias(bool allowBlank, bool shadow)
    {
        var blank = allowBlank ? "true" : "false";
        var local = shadow ? """
            <table:named-expressions><table:named-range table:name="aLiAsChOiCeS"
              table:cell-range-address="$Other.$A$1:.$A$2"/></table:named-expressions>
            """ : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Hidden" table:display-list="no" table:allow-empty-cell="{{blank}}"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(AliasChoices)"/>
              <table:content-validation table:name="Shown" table:allow-empty-cell="false"
                table:base-cell-address="$Entry.$B$1" table:condition="of:cell-content-is-in-list(AliasChoices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Hidden"/>
              <table:table-cell table:content-validation-name="Shown"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row>{{local}}</table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Other.$A$1:.$B$2"/>
              <table:named-expression table:name="AliasChoices" table:expression="Choices"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        if (shadow)
        {
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
            return;
        }

        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(allowBlank ? new[] { "A1", "B1" } : ["A1"], sink.Diagnostics.Select(diagnostic => diagnostic.Cell));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var names = book.Descendants(S + "definedName").ToDictionary(n => (string)n.Attribute("name")!, n => n.Value);
        Assert.Equal("Choices", names["AliasChoices"]);
        Assert.Equal("AliasChoices", names["_OdsOox.ValidationFixed1.Box"]);
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(["1", "0"], rules.Select(r => (string?)r.Attribute("showDropDown")));
        Assert.Equal([blank == "true" ? "1" : "0", "0"], rules.Select(r => (string?)r.Attribute("allowBlank")));
        var formulas = rules.Select(rule => rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value).ToArray();
        if (allowBlank)
        {
            Assert.Equal("AliasChoices", names["_OdsOox.ValidationFixed2.Box"]);
            Assert.Contains("INDIRECT(ADDRESS(ROW(),COLUMN(),4))", formulas[0]);
            Assert.Contains("_OdsOox.ValidationFixed2.Slots", formulas[1]);
            Assert.DoesNotContain("INDIRECT", formulas[1]);
        }
        else { Assert.Equal(formulas[0], formulas[1]); }
    }

    [Fact]
    public async Task HiddenCalcNamedRectangleKeepsTheWorkbookNameAndSeparateBlankPolicies()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Allow" table:display-list="no" table:allow-empty-cell="true"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
              <table:content-validation table:name="Deny" table:display-list="no" table:allow-empty-cell="false"
                table:base-cell-address="$Entry.$B$1" table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Allow"/>
              <table:table-cell table:content-validation-name="Deny"/>
              <table:table-cell table:formula="of:=INDEX(Choices;1;1)" office:value-type="float" office:value="2"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Other.$A$1:.$B$2"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(["A1", "B1"], sink.Diagnostics.Select(diagnostic => diagnostic.Cell));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var names = book.Descendants(S + "definedName").ToDictionary(n => (string)n.Attribute("name")!, n => n.Value);
        Assert.Equal("'Other'!$A$1:$B$2", names["Choices"]);
        Assert.Equal("Choices", names["_OdsOox.ValidationFixed1.Box"]);
        Assert.Equal("Choices", names["_OdsOox.ValidationFixed2.Box"]);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Contains("INDEX(Choices,1,1)", Assert.Single(sheet.Descendants(S + "f")).Value);
        var rules = sheet.Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(["1", "0"], rules.Select(rule => (string?)rule.Attribute("allowBlank")));
        Assert.All(rules, rule => Assert.Equal("1", (string?)rule.Attribute("showDropDown")));
        var formulas = rules.Select(rule => rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value).ToArray();
        Assert.Contains("INDIRECT(ADDRESS(ROW(),COLUMN(),4))", formulas[0]);
        Assert.Contains("_OdsOox.ValidationFixed2.Slots", formulas[1]);
        Assert.DoesNotContain("INDIRECT", formulas[1]);
    }

    [Theory]
    [InlineData("B1:C1", "Other", true)]
    [InlineData("B1:B2", "Other", true)]
    [InlineData("B1:B16385", "Other", false)]
    [InlineData("B1:C1", "Entry", false)]
    public async Task HiddenCalcBlankAllowedNamedVectorUsesTheForeignProjection(string extent, string owner, bool mapped)
    {
        var endpoints = extent.Split(':');
        static string Absolute(string address) => $"${address[0]}${address[1..]}";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Rule" table:display-list="no" table:allow-empty-cell="true"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Rule"/>
              <table:table-cell table:formula="of:=INDEX(Choices;1;1)" office:value-type="float" office:value="2"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="${{owner}}.{{Absolute(endpoints[0])}}:.{{Absolute(endpoints[1])}}"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        if (!mapped)
        {
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
            return;
        }

        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var warning = Assert.Single(sink.Diagnostics).Message;
        Assert.Contains("reserves 16384 entries", warning, StringComparison.Ordinal);
        Assert.Contains("Excel can reject eligible Boolean values", warning, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName")
            .ToDictionary(n => Assert.IsType<string>((string?)n.Attribute("name")), n => n.Value);
        Assert.Equal($"'Other'!{Absolute(endpoints[0])}:{Absolute(endpoints[1])}", names["Choices"]);
        Assert.Equal("Choices", names["_OdsOox.ValidationFixed1.Box"]);
        var worksheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal("INDEX(Choices,1,1)", Assert.Single(worksheet.Descendants(S + "f")).Value);
        var rule = Assert.Single(worksheet.Descendants(X14 + "dataValidation"));
        Assert.Equal("list", (string?)rule.Attribute("type"));
        Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        var formula = rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value;
        Assert.StartsWith("OFFSET(_OdsOox.ValidationFixed1.Slots,", formula, StringComparison.Ordinal);
        Assert.Contains("INDIRECT", formula);
        var projected = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml").Descendants(S + "f").ToArray();
        Assert.Equal(2, projected.Count(f => f.Value.StartsWith("_xlfn.EXPAND(_xlfn.TOCOL(", StringComparison.Ordinal)
            && ((string?)f.Attribute("ref"))?.EndsWith("16384", StringComparison.Ordinal) == true));
        Assert.Contains(projected, f => f.Value == "F1>16384");
    }

    [Theory]
    [InlineData("row")]
    [InlineData("column")]
    [InlineData("shadowed-alias")]
    [InlineData("shadowed-target")]
    [InlineData("chain")]
    [InlineData("chain-column")]
    [InlineData("chain-shadowed-middle")]
    [InlineData("chain-shadowed-target")]
    [InlineData("chain-same-sheet")]
    [InlineData("three-hop")]
    [InlineData("three-hop-column")]
    [InlineData("three-hop-shadowed-terminal")]
    [InlineData("three-hop-shadowed-bridge")]
    [InlineData("three-hop-same-sheet")]
    [InlineData("three-hop-cycle")]
    [InlineData("three-hop-orphan")]
    [InlineData("three-hop-standard-none")]
    [InlineData("four-hop")]
    [InlineData("chain-cycle")]
    [InlineData("chain-orphan")]
    public async Task HiddenCalcBlankAllowedVectorKeepsForeignWorkbookAliases(string form)
    {
        var row = form is not ("column" or "chain-column" or "three-hop-column");
        var address = row ? "$B$2:.$G$2" : "$B$2:.$B$7";
        var threeHop = form.StartsWith("three-hop", StringComparison.Ordinal);
        var extraBridge = threeHop || form == "four-hop";
        var chain = form.StartsWith("chain", StringComparison.Ordinal) || extraBridge;
        var display = form == "three-hop-standard-none" ? "none" : "no";
        var target = chain ? "Middle" : "Vector";
        var middleTarget = form switch
        {
            _ when extraBridge => "Extra",
            "chain-cycle" => "Choices",
            "chain-orphan" => "Missing",
            _ => "Vector"
        };
        var middle = chain ? $"""<table:named-expression table:name="Middle" table:expression="{middleTarget}"/>""" : "";
        var extraTarget = form switch
        {
            "three-hop-cycle" => "Choices",
            "three-hop-orphan" => "Missing",
            "four-hop" => "Further",
            _ => "Vector"
        };
        var extra = extraBridge
            ? $"""<table:named-expression table:name="Extra" table:expression="{extraTarget}"/>"""
            : "";
        var further = form == "four-hop" ? """<table:named-expression table:name="Further" table:expression="Vector"/>""" : "";
        var terminalSheet = form.EndsWith("-same-sheet", StringComparison.Ordinal) ? "$Entry" : "$Other";
        var shadowName = form switch
        {
            "shadowed-alias" => "Choices",
            "shadowed-target" or "chain-shadowed-target" or "three-hop-shadowed-terminal" => "Vector",
            "three-hop-shadowed-bridge" => "Extra",
            "chain-shadowed-middle" => "Middle",
            _ => null
        };
        var shadow = shadowName is not null
            ? $"""<table:named-expressions><table:named-range table:name="{shadowName}" table:cell-range-address="$Other.$K$3:.$K$6"/></table:named-expressions>"""
            : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Rule" table:display-list="{{display}}" table:allow-empty-cell="true"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Rule"/>
              <table:table-cell table:formula="of:=INDEX(Choices;1;1)" office:value-type="float" office:value="2"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row>{{shadow}}</table:table>
            <table:named-expressions>
              <table:named-expression table:name="Choices" table:base-cell-address="$Entry.$A$1" table:expression="{{target}}"/>
              {{middle}}{{extra}}{{further}}
              <table:named-range table:name="Vector" table:cell-range-address="{{terminalSheet}}.{{address}}"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        if (display == "none")
        {
            using var standard = await SpreadsheetFormulaTests.Convert(input);
            await SpreadsheetFormulaTests.Validate(standard);
            using var standardZip = new ZipArchive(standard, ZipArchiveMode.Read, true);
            var standardRule = SpreadsheetValidationTests.Single(standardZip);
            Assert.Equal("'Entry'!_OdsOox.ValidationRange1", standardRule.Element(S + "formula1")?.Value);
            Assert.Empty(SpreadsheetPrintTests.Sheet(standardZip).Descendants(X14 + "dataValidation"));
            return;
        }

        if (form is not ("row" or "column" or "chain" or "chain-column" or "three-hop" or "three-hop-column" or "four-hop"))
        {
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
            return;
        }

        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("'Choices' reserves 16384 entries", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName")
            .ToDictionary(n => (string)n.Attribute("name")!, n => n.Value);
        Assert.Equal(target, names["Choices"]);
        if (chain) { Assert.Equal(middleTarget, names["Middle"]); }
        if (extraBridge) { Assert.Equal(extraTarget, names["Extra"]); }
        if (form == "four-hop") { Assert.Equal("Vector", names["Further"]); }
        Assert.Equal(row ? "'Other'!$B$2:$G$2" : "'Other'!$B$2:$B$7", names["Vector"]);
        Assert.Equal("Choices", names["_OdsOox.ValidationFixed1.Box"]);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal("INDEX(Choices,1,1)", Assert.Single(sheet.Descendants(S + "f")).Value);
        var rule = Assert.Single(sheet.Descendants(X14 + "dataValidation"));
        Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        var formula = rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value;
        Assert.StartsWith("OFFSET(_OdsOox.ValidationFixed1.Slots,", formula, StringComparison.Ordinal);
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml").Descendants(S + "f").ToArray();
        Assert.Equal(2, helper.Count(f => f.Value.StartsWith("_xlfn.EXPAND(_xlfn.TOCOL(", StringComparison.Ordinal)
            && ((string?)f.Attribute("ref"))?.EndsWith("16384", StringComparison.Ordinal) == true));
    }

    [Theory]
    [InlineData("$K$2:.$P$2", 64, false, true)]
    [InlineData("$K$2:.$K$7", 64, false, true)]
    [InlineData("$K$2:.$M$3", 64, false, true)]
    [InlineData("$K$2:.$M$3", 65, false, false)]
    [InlineData("$K$2:.$M$3", 64, true, false)]
    public async Task HiddenCalcBlankAllowedListsKeepDeepFixedWorkbookNames(
        string address, int hops, bool hasShadow, bool projected)
    {
        const string leaf = "Items";
        var aliases = Enumerable.Range(1, hops).Select(hop =>
        {
            var target = hop == hops ? leaf : $"Choice_{hop + 1:D3}";
            return $"""<table:named-expression table:name="Choice_{hop:D3}" table:expression="{target}"/>""";
        });
        var shadow = hasShadow ? """
            <table:named-expressions>
              <table:named-range table:name="Choice_063" table:cell-range-address="$Data.$B$10:.$D$11"/>
            </table:named-expressions>
            """ : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Rule" table:display-list="no" table:allow-empty-cell="true"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choice_001)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Rule"/>
              <table:table-cell table:formula="of:=INDEX(Choice_001;1;1)" office:value-type="float" office:value="2"/>
            </table:table-row></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row>{{shadow}}</table:table>
            <table:named-expressions>
              {{string.Concat(aliases)}}
              <table:named-range table:name="{{leaf}}" table:cell-range-address="$Data.{{address}}"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetPrintTests.Reject(input, projected ? ConversionFailure.UnsupportedContent : ConversionFailure.InvalidInput);
        if (!projected) { return; }

        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Contains("'Choice_001'", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName")
            .ToDictionary(n => (string)n.Attribute("name")!, n => n.Value);
        for (var hop = 1; hop <= hops; hop++)
        {
            Assert.Equal(hop == hops ? leaf : $"Choice_{hop + 1:D3}", names[$"Choice_{hop:D3}"]);
        }
        Assert.Equal("Choice_001", names["_OdsOox.ValidationFixed1.Box"]);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal("INDEX(Choice_001,1,1)", Assert.Single(sheet.Descendants(S + "f")).Value);
        var rule = Assert.Single(sheet.Descendants(X14 + "dataValidation"));
        Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        Assert.StartsWith("OFFSET(_OdsOox.ValidationFixed1.Slots,", rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("$Data.$B$2:.$G$2", true, false, true)]
    [InlineData("$Data.$B$2:.$B$7", true, false, true)]
    [InlineData("$Entry.$B$2:.$B$7", true, false, false)]
    [InlineData("$Data.$B$2:.$B$7", false, false, false)]
    [InlineData("$Data.$B$2:.$G$2", true, true, true)]
    [InlineData("$Data.$B$2:.$B$7", true, true, true)]
    [InlineData("$Entry.$B$2:.$B$7", true, true, false)]
    [InlineData("$Data.$B$2:.$B$7", false, true, false)]
    public async Task HiddenCalcBlankAllowedVectorKeepsItsDirectWorksheetLocalRange(
        string address, bool allowBlank, bool alias, bool supported)
    {
        var local = alias
            ? $"""<table:named-range table:name="Bank" table:cell-range-address="{address}"/><table:named-expression table:name="Choices" table:base-cell-address="$Entry.$A$1" table:expression="Bank"/>"""
            : $"""<table:named-range table:name="Choices" table:cell-range-address="{address}"/>""";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Rule" table:display-list="no" table:allow-empty-cell="{{(allowBlank ? "true" : "false")}}"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Rule"/>
              <table:table-cell table:formula="of:=INDEX(Choices;1;1)" office:value-type="float" office:value="2"/>
            </table:table-row><table:named-expressions>{{local}}</table:named-expressions></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Peer"><table:table-row><table:table-cell/></table:table-row><table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Data.$L$2:.$L$7"/>
            </table:named-expressions></table:table>
            <table:named-expressions><table:named-range table:name="Choices" table:cell-range-address="$Data.$K$2:.$K$7"/></table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetPrintTests.Reject(input, supported ? ConversionFailure.UnsupportedContent : ConversionFailure.InvalidInput);
        if (!supported) { return; }

        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("A1", warning.Cell);
        Assert.Contains("'Entry!Choices' reserves 16384 entries", warning.Message, StringComparison.Ordinal);
        Assert.Contains("copied or edited worksheet-local names", warning.Message, StringComparison.Ordinal);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var definitions = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        var choices = definitions.Where(n => (string?)n.Attribute("name") == "Choices")
            .ToDictionary(n => (string?)n.Attribute("localSheetId") ?? "");
        Assert.Equal("'Data'!$K$2:$K$7", choices[""].Value);
        Assert.Equal("'Data'!$L$2:$L$7", choices["2"].Value);
        var terminal = address.StartsWith("$Data.$B$2:.$G", StringComparison.Ordinal) ? "'Data'!$B$2:$G$2" : "'Data'!$B$2:$B$7";
        if (alias)
        {
            var bank = Assert.Single(definitions, n => (string?)n.Attribute("name") == "Bank");
            Assert.Equal("0", (string?)bank.Attribute("localSheetId"));
            Assert.Equal(terminal, bank.Value);
            Assert.Equal("'Entry'!Bank", choices["0"].Value);
        }
        else { Assert.Equal(terminal, choices["0"].Value); }
        Assert.Equal("'Entry'!Choices", Assert.Single(definitions, n => (string?)n.Attribute("name") == "_OdsOox.ValidationFixed1.Box").Value);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal("INDEX(Choices,1,1)", Assert.Single(sheet.Descendants(S + "f")).Value);
        var rule = Assert.Single(sheet.Descendants(X14 + "dataValidation"));
        Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        Assert.StartsWith("OFFSET(_OdsOox.ValidationFixed1.Slots,", rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value, StringComparison.Ordinal);
    }


    [Theory]
    [InlineData(2, "column", true)]
    [InlineData(3, "row", true)]
    [InlineData(4, "column", false)]
    [InlineData(2, "rectangle", false)]
    [InlineData(2, "denied", false)]
    [InlineData(2, "shown", false)]
    [InlineData(2, "workbook-hop", false)]
    [InlineData(1, "workbook-terminal-column", true)]
    [InlineData(2, "workbook-terminal-row", true)]
    [InlineData(2, "workbook-terminal-shadowed", false)]
    [InlineData(2, "workbook-terminal-rectangle", false)]
    [InlineData(2, "forward-shadow", false)]
    public async Task HiddenCalcBlankAllowedVectorUsesOnlyQualifiedWorksheetAliasChains(int depth, string shape, bool projected)
    {
        const string entry = "$Entry.$A$1";
        var workbookTerminal = shape.StartsWith("workbook-terminal-", StringComparison.Ordinal);
        var address = shape switch
        {
            "row" or "workbook-terminal-row" => "$Data.$B$2:.$G$2",
            "rectangle" or "workbook-terminal-rectangle" => "$Data.$B$2:.$D$5",
            _ => "$Data.$B$2:.$B$7"
        };
        var aliases = Enumerable.Range(1, depth).Select(hop =>
        {
            var next = hop == 1 ? workbookTerminal ? "SharedItems" : "Items" : $"ListHop_{hop - 1:D2}";
            return $"""<table:named-expression table:name="ListHop_{hop:D2}" table:base-cell-address="{entry}" table:expression="{next}"/>""";
        }).ToArray();
        var local = shape switch
        {
            "workbook-hop" => aliases[^1],
            "forward-shadow" => string.Concat(aliases.Reverse()),
            _ => string.Concat(aliases)
        };
        var workbook = shape == "workbook-hop" ? aliases[0]
            : """<table:named-range table:name="ListHop_01" table:cell-range-address="$Data.$L$2:.$L$7"/>""";
        if (workbookTerminal)
        { workbook += $"""<table:named-range table:name="SharedItems" table:cell-range-address="{address}"/>"""; }
        var peerShadow = shape == "workbook-terminal-shadowed"
            ? """<table:named-range table:name="SharedItems" table:cell-range-address="$Data.$K$3:.$K$8"/>"""
            : "";
        var choice = $"ListHop_{depth:D2}";
        var display = shape == "shown" ? "sort-ascending" : "no";
        var blanks = shape == "denied" ? "false" : "true";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Rule" table:display-list="{{display}}" table:allow-empty-cell="{{blanks}}"
                table:base-cell-address="{{entry}}" table:condition="of:cell-content-is-in-list({{choice}})"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row><table:table-cell table:content-validation-name="Rule"/></table:table-row>
              <table:named-expressions><table:named-range table:name="Items" table:cell-range-address="{{address}}"/>{{local}}</table:named-expressions>
            </table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Peer"><table:table-row><table:table-cell/></table:table-row>
              <table:named-expressions><table:named-range table:name="ListHop_02" table:cell-range-address="$Data.$K$2:.$K$7"/>{{peerShadow}}</table:named-expressions>
            </table:table>
            <table:named-expressions>{{workbook}}<table:named-range table:name="Items" table:cell-range-address="$Data.$H$2:.$H$7"/></table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        if (!projected && shape != "shown")
        {
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
            return;
        }

        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var native = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName").ToArray();
        var projection = native.Where(n => (string?)n.Attribute("name") == "_OdsOox.ValidationFixed1.Box");
        if (!projected) { Assert.Empty(projection); return; }

        Assert.Equal($"'Entry'!{choice}", Assert.Single(projection).Value);
        var localNames = native.Where(n => (string?)n.Attribute("localSheetId") == "0")
            .ToDictionary(n => (string)n.Attribute("name")!, n => n.Value);
        for (var hop = 1; hop <= depth; hop++)
        {
            var next = hop == 1 ? workbookTerminal ? "SharedItems" : "Items" : $"ListHop_{hop - 1:D2}";
            Assert.Equal(workbookTerminal && hop == 1 ? next : $"'Entry'!{next}", localNames[$"ListHop_{hop:D2}"]);
        }
        var nativeAddress = shape is "row" or "workbook-terminal-row" ? "'Data'!$B$2:$G$2" : "'Data'!$B$2:$B$7";
        Assert.Equal(nativeAddress, localNames["Items"]);
        if (workbookTerminal)
        {
            var terminal = Assert.Single(native, n => (string?)n.Attribute("name") == "SharedItems");
            Assert.Null(terminal.Attribute("localSheetId"));
            Assert.Equal(nativeAddress, terminal.Value);
        }
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation"));
        Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        Assert.Contains("reserves 16384 entries", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("blank-allowed")]
    [InlineData("blank-allowed-normative")]
    [InlineData("blank-allowed-three-hop")]
    [InlineData("blank-allowed-three-hop-normative")]
    [InlineData("blank-allowed-three-hop-same-sheet")]
    [InlineData("blank-allowed-three-hop-shadowed-terminal")]
    [InlineData("blank-allowed-three-hop-shadowed-bridge")]
    [InlineData("blank-allowed-three-hop-cycle")]
    [InlineData("blank-denied-three-hop")]
    [InlineData("blank-allowed-same-sheet")]
    [InlineData("same-sheet")]
    [InlineData("shadowed")]
    [InlineData("cycle")]
    public async Task HiddenCalcDeniedWorkbookListKeepsBothAliasLinks(string scenario)
    {
        var allowsBlank = scenario.StartsWith("blank-allowed", StringComparison.Ordinal);
        var display = scenario.EndsWith("-normative", StringComparison.Ordinal) ? "none" : "no";
        var blank = allowsBlank ? "true" : "false";
        var sheet = scenario.EndsWith("same-sheet", StringComparison.Ordinal) ? "Entry" : "Other";
        var threeHop = scenario.Contains("three-hop", StringComparison.Ordinal);
        var terminal = threeHop ? "Bridge" : scenario == "cycle" ? "Choices" : "Band";
        var nestedTarget = scenario.EndsWith("-cycle", StringComparison.Ordinal) ? "Choices" : "Band";
        var bridge = threeHop
            ? $"""<table:named-expression table:name="Bridge" table:base-cell-address="$Entry.$A$1" table:expression="{nestedTarget}"/>"""
            : "";
        var shadowName = scenario switch
        {
            "shadowed" => "Selection",
            "blank-allowed-three-hop-shadowed-bridge" => "Bridge",
            "blank-allowed-three-hop-shadowed-terminal" => "Band",
            _ => null
        };
        var shadow = shadowName is not null ? $"""
            <table:named-expressions>
              <table:named-range table:name="{shadowName}" table:cell-range-address="$Other.$D$1:.$E$2"/>
            </table:named-expressions>
            """ : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="Deny" table:display-list="{{display}}" table:allow-empty-cell="{{blank}}"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Deny"/>
              <table:table-cell table:formula="of:=INDEX(Choices;1;1)" office:value-type="float" office:value="2"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row>{{shadow}}</table:table>
            <table:named-expressions>
              <table:named-expression table:name="Choices" table:base-cell-address="$Entry.$A$1" table:expression="Selection"/>
              <table:named-expression table:name="Selection" table:base-cell-address="$Entry.$A$1" table:expression="{{terminal}}"/>
              {{bridge}}
              <table:named-range table:name="Band" table:cell-range-address="${{sheet}}.$A$1:.$B$2"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");

        if (threeHop && display == "none")
        {
            using var standard = await SpreadsheetFormulaTests.Convert(input);
            await SpreadsheetFormulaTests.Validate(standard);
            using var standardZip = new ZipArchive(standard, ZipArchiveMode.Read, true);
            var standardRule = SpreadsheetValidationTests.Single(standardZip);
            Assert.Equal("'Entry'!_OdsOox.ValidationRange1", standardRule.Element(S + "formula1")?.Value);
            Assert.Empty(SpreadsheetPrintTests.Sheet(standardZip).Descendants(X14 + "dataValidation"));
            return;
        }

        if (sheet == "Entry" || shadowName is not null || scenario.EndsWith("cycle", StringComparison.Ordinal) || threeHop && !allowsBlank)
        {
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
            return;
        }

        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var diagnostic = Assert.Single(sink.Diagnostics).Message;
        if (allowsBlank)
        {
            Assert.Contains("'Choices' requires a 256-entry Calc reserve", diagnostic, StringComparison.Ordinal);
            Assert.DoesNotContain("saving and reopening", diagnostic, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("'Choices' requires a 256-entry Calc reserve", diagnostic, StringComparison.Ordinal);
            Assert.Contains("may require saving and reopening in Calc", diagnostic, StringComparison.Ordinal);
            Assert.Contains("Excel can accept physically blank cells", diagnostic, StringComparison.Ordinal);
        }
        Assert.Contains("the numbers zero and one, and stored errors.", diagnostic, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var nameValues = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName")
            .ToDictionary(n => (string)n.Attribute("name")!, n => n.Value);
        Assert.Equal("Selection", nameValues["Choices"]);
        Assert.Equal(terminal, nameValues["Selection"]);
        if (threeHop) { Assert.Equal("Band", nameValues["Bridge"]); }
        Assert.Equal("'Other'!$A$1:$B$2", nameValues["Band"]);
        Assert.Equal("Choices", nameValues["_OdsOox.ValidationFixed1.Box"]);
        var worksheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal("INDEX(Choices,1,1)", Assert.Single(worksheet.Descendants(S + "f")).Value);
        var rule = Assert.Single(worksheet.Descendants(X14 + "dataValidation"));
        Assert.Equal(allowsBlank ? "1" : "0", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        var formula = rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value;
        if (allowsBlank)
        {
            Assert.StartsWith("OFFSET(_OdsOox.ValidationFixed1.Slots,", formula, StringComparison.Ordinal);
            var projection = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml").Descendants(S + "f").Select(f => f.Value).ToArray();
            Assert.Equal(2, projection.Count(f => f.StartsWith("IF(F3,_xlfn.VSTACK", StringComparison.Ordinal)));
            Assert.Contains("INDIRECT", formula);
        }
        else
        {
            Assert.Contains("_OdsOox.ValidationFixed1.Slots", formula);
            Assert.DoesNotContain("INDIRECT", formula);
        }
    }

    [Fact]
    public async Task HiddenCalcLocalRectanglesKeepBothScopesAndBlankPolicies()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="AllowEntry" table:display-list="no" table:allow-empty-cell="true"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
              <table:content-validation table:name="DenyEntry" table:display-list="no" table:allow-empty-cell="false"
                table:base-cell-address="$Entry.$B$1" table:condition="of:cell-content-is-in-list(Choices)"/>
              <table:content-validation table:name="AllowPeer" table:display-list="no" table:allow-empty-cell="true"
                table:base-cell-address="$Peer.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="AllowEntry"/>
              <table:table-cell table:content-validation-name="DenyEntry"/>
            </table:table-row><table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Data.$A$1:.$B$2"/>
            </table:named-expressions></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="Peer"><table:table-row><table:table-cell table:content-validation-name="AllowPeer"/>
            </table:table-row><table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Data.$C$1:.$D$2"/>
            </table:named-expressions></table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Data.$E$1:.$F$2"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(3, sink.Diagnostics.Count);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName")
            .ToDictionary(n => ((string?)n.Attribute("localSheetId"), (string?)n.Attribute("name")), n => n.Value);
        Assert.Equal("'Data'!$A$1:$B$2", names[("0", "Choices")]);
        Assert.Equal("'Data'!$C$1:$D$2", names[("2", "Choices")]);
        Assert.Equal("'Data'!$E$1:$F$2", names[(null, "Choices")]);
        Assert.Equal("'Entry'!Choices", names[(null, "_OdsOox.ValidationFixed1.Box")]);
        Assert.Equal("'Entry'!Choices", names[(null, "_OdsOox.ValidationFixed2.Box")]);
        Assert.Equal("'Peer'!Choices", names[(null, "_OdsOox.ValidationFixed3.Box")]);
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation")
            .Concat(SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml").Descendants(X14 + "dataValidation")).ToArray();
        Assert.Equal(["1", "0", "1"], rules.Select(rule => (string?)rule.Attribute("allowBlank")));
        Assert.All(rules, rule => Assert.Equal("1", (string?)rule.Attribute("showDropDown")));
        var formulas = rules.Select(rule => rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value).ToArray();
        Assert.Contains("INDIRECT(ADDRESS(ROW(),COLUMN(),4))", formulas[0]);
        Assert.DoesNotContain("INDIRECT", formulas[1]);
        Assert.Contains("INDIRECT(ADDRESS(ROW(),COLUMN(),4))", formulas[2]);
    }

    [Fact]
    public async Task CalcHiddenListKeepsDeclaredNamesOutsideTheExcelGrid()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:display-list="no" table:allow-empty-cell="true"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(RowSourceStep001)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="List"/>
              <table:table-cell table:formula="of:=INDEX(RowSourceStep001;1;1)" office:value-type="float" office:value="1"/>
            </table:table-row></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="XFE1" table:cell-range-address="$Data.$A$1:.$A$3"/>
              <table:named-expression table:name="A0" table:expression="XFE1"/>
              <table:named-expression table:name="RowSourceStep001" table:expression="A0"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(0, budget.Current);
        Assert.Single(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName")
            .ToDictionary(n => (string)n.Attribute("name")!, n => n.Value);
        Assert.Equal("'Data'!$A$1:$A$3", names["XFE1"]);
        Assert.Equal("XFE1", names["A0"]);
        Assert.Equal("A0", names["RowSourceStep001"]);
        Assert.Equal("RowSourceStep001", names["_OdsOox.ValidationFixed1.Box"]);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal("INDEX(RowSourceStep001,1,1)", Assert.Single(sheet.Descendants(S + "f")).Value);
        Assert.Single(sheet.Descendants(X14 + "dataValidation"));
    }

    [Theory]
    [InlineData("XFD1048576", true, true)]
    [InlineData("XFD00000001", true, true)]
    [InlineData("RowSourceStep001", true, false)]
    [InlineData("RowSourceStep001", false, true)]
    public async Task OutOfGridNameAdmissionRequiresAnEligibleCalcDeclaration(string name, bool calcProducer, bool declared)
    {
        var definition = declared ? $"""
            <table:named-expressions>
              <table:named-range table:name="{name}" table:cell-range-address="$Entry.$A$1"/>
            </table:named-expressions>
            """ : "";
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell office:value-type="float" office:value="4"/>
              <table:table-cell table:formula="of:={{name}}" office:value-type="float" office:value="9"/>
            </table:table-row></table:table>{{definition}}
            """);
        if (calcProducer) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("supported XLSX name profile", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"));
        var result = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"), element => (string?)element.Attribute("r") == "B1");
        Assert.Null(result.Element(S + "f"));
        Assert.Equal("9", result.Element(S + "v")?.Value);
    }

    [Fact]
    public async Task HiddenCalcRectanglesKeepWorksheetNameAndAliasScope()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Direct" table:display-list="no" table:allow-empty-cell="false"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
              <table:content-validation table:name="Alias" table:display-list="no" table:allow-empty-cell="false"
                table:base-cell-address="$Entry.$B$1" table:condition="of:cell-content-is-in-list(AliasChoices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Direct"/>
              <table:table-cell table:content-validation-name="Alias"/>
            </table:table-row><table:named-expressions>
              <table:named-range table:name="Choices" table:base-cell-address="$Entry.$A$1" table:cell-range-address="$Other.$A$1:.$B$2"/>
              <table:named-expression table:name="AliasChoices" table:base-cell-address="$Entry.$A$1" table:expression="Choices"/>
            </table:named-expressions></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Other.$C$1:.$D$2"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(["A1", "B1"], sink.Diagnostics.Select(d => d.Cell));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var names = book.Descendants(S + "definedName").ToDictionary(
            n => ((string?)n.Attribute("localSheetId"), (string?)n.Attribute("name")), n => n.Value);
        Assert.Equal("'Other'!$A$1:$B$2", names[("0", "Choices")]);
        Assert.Equal("'Other'!$C$1:$D$2", names[(null, "Choices")]);
        Assert.Equal("'Entry'!Choices", names[("0", "AliasChoices")]);
        Assert.Equal("'Entry'!Choices", names[(null, "_OdsOox.ValidationFixed1.Box")]);
        Assert.Equal("'Entry'!AliasChoices", names[(null, "_OdsOox.ValidationFixed2.Box")]);
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(["1", "1"], rules.Select(r => (string?)r.Attribute("showDropDown")));
        Assert.Equal(["0", "0"], rules.Select(r => (string?)r.Attribute("allowBlank")));
        Assert.NotEqual(rules[0].Element(X14 + "formula1")?.Value, rules[1].Element(X14 + "formula1")?.Value);
    }

    [Theory]
    [InlineData("no", true)]
    [InlineData("none", false)]
    public async Task BlankAllowedWorksheetAliasProjectsEmptySlotsOnlyForCalcHiddenLists(string display, bool matchEmpty)
    {
        using var original = SpreadsheetStyleTests.Package("", "", $"""
            <table:content-validations>
              <table:content-validation table:name="Alias" table:display-list="{display}" table:allow-empty-cell="true"
                table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(ZChoices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Alias"/>
            </table:table-row><table:named-expressions>
              <table:named-range table:name="Candidates" table:base-cell-address="$Data.$A$1" table:cell-range-address="$Data.$A$1:.$B$2"/>
              <table:named-expression table:name="ZChoices" table:base-cell-address="$Entry.$A$1" table:expression="Candidates"/>
            </table:named-expressions></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Candidates" table:cell-range-address="$Data.$C$1:.$D$2"/>
              <table:named-expression table:name="ZChoices" table:base-cell-address="$Entry.$A$1" table:expression="Candidates"/>
            </table:named-expressions>
            """);
        MetadataTestPackages.WithMetadata(original, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetPrintTests.Reject(original, ConversionFailure.UnsupportedContent);
        original.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(original, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(matchEmpty ? 2 : 1, sink.Diagnostics.Count);
        Assert.Contains("'Entry!ZChoices' requires a 256-entry Calc reserve", sink.Diagnostics[0].Message, StringComparison.Ordinal);
        if (matchEmpty)
        {
            Assert.Equal("Excel can make different membership decisions for Boolean values, the numbers zero and one, and stored errors in the named rectangular validation list 'Entry!ZChoices'.",
                sink.Diagnostics[1].Message);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName")
            .ToDictionary(n => ((string?)n.Attribute("localSheetId"), (string?)n.Attribute("name")), n => n.Value);
        Assert.Equal("'Entry'!Candidates", names[("0", "ZChoices")]);
        Assert.Equal("'Entry'!ZChoices", names[(null, "_OdsOox.ValidationFixed1.Box")]);
        Assert.Equal("Candidates", names[(null, "ZChoices")]);
        var rule = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation").Single();
        Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
        Assert.Equal("1", (string?)rule.Attribute("showDropDown"));
        var formula = rule.Element(X14 + "formula1")?.Element(Xm + "f")?.Value;
        Assert.NotNull(formula);
        Assert.Equal(matchEmpty, formula.Contains("INDIRECT(ADDRESS(ROW(),COLUMN(),4))", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, false, true, true, "'Peer'!AFirstBand")]
    [InlineData(true, true, true, true, "AFirstBand")]
    [InlineData(false, false, true, true, "AFirstBand")]
    [InlineData(true, false, false, true, "AFirstBand")]
    [InlineData(true, false, true, false, "AFirstBand")]
    public async Task OrdinaryCalcWorksheetValidationAliasesKeepEarlierLocalTargets(bool calc, bool forward, bool consumed,
        bool shadowed, string aliasBody)
    {
        const string terminal = """<table:named-range table:name="AFirstBand" table:cell-range-address="$Data.$A$1:.$B$2"/>""";
        const string alias = """<table:named-expression table:name="ZAliasChoices" table:base-cell-address="$Peer.$A$1" table:expression="AFirstBand"/>""";
        const string workbookName = """<table:named-range table:name="AFirstBand" table:cell-range-address="$Data.$C$1:.$D$2"/>""";
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:table table:name="Peer"><table:table-row>
              <table:table-cell {(consumed ? """table:formula="of:=INDEX(ZAliasChoices;1;1)" office:value-type="string" office:string-value="peer" """ : "")}/>
            </table:table-row><table:named-expressions>
              {(forward ? alias + terminal : terminal + alias)}
            </table:named-expressions></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>{(shadowed ? workbookName : "")}</table:named-expressions>
            """);
        if (calc) { MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var names = book.Descendants(S + "definedName")
            .ToDictionary(n => ((string?)n.Attribute("localSheetId"), (string?)n.Attribute("name")), n => n.Value);
        Assert.Equal(aliasBody, names[("0", "ZAliasChoices")]);
        Assert.Equal("'Data'!$A$1:$B$2", names[("0", "AFirstBand")]);
        if (shadowed) { Assert.Equal("'Data'!$C$1:$D$2", names[(null, "AFirstBand")]); }
        Assert.Equal(2, book.Descendants(S + "sheet").Count());
        if (consumed)
        {
            var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Single();
            Assert.Equal("INDEX(ZAliasChoices,1,1)", cell.Element(S + "f")?.Value);
            Assert.Equal("peer", cell.Element(S + "v")?.Value);
        }
    }

    [Theory]
    [InlineData("Choices", "$Other.$A$1:.$A$3")]
    [InlineData("Choices", "$Other.$A1:.$B$2")]
    [InlineData("Missing", "$Other.$A$1:.$B$2")]
    public async Task NamedRectangleProjectionPreservesOtherValidationSources(string choice, string bounds)
    {
        var named = $"""
            <table:named-expressions>
              <table:named-range table:name="Choices" table:base-cell-address="$Entry.$D$4" table:cell-range-address="{bounds}"/>
            </table:named-expressions>
            """;
        using var input = Source(choice, named, true, "$Entry.$D$4");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.DoesNotContain(book.Descendants(S + "definedName"),
            n => ((string?)n.Attribute("name"))?.Contains(".ValidationFixed", StringComparison.Ordinal) == true);
        Assert.Contains("_OdsOox.ValidationRange", SpreadsheetPrintTests.Sheet(zip).Descendants(S + "formula1").Single().Value,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task NamedRectangleProjectionPreservesShadowedValidationNames()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Local" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(Choices)"/>
              <table:content-validation table:name="Alias" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list(AliasChoices)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Local"/>
              <table:table-cell table:content-validation-name="Alias"/>
            </table:table-row><table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Other.$C$1:$Other.$C$2"/>
            </table:named-expressions></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Other.$A$1:$Other.$B$2"/>
              <table:named-expression table:name="AliasChoices" table:expression="of:=Choices"/>
            </table:named-expressions>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var names = book.Descendants(S + "definedName").Where(n => n.Attribute("hidden") is not null).ToArray();
        Assert.Equal(["'Entry'!Choices", "AliasChoices"], names.Select(n => n.Value));
        Assert.All(names, n => Assert.Equal("0", (string?)n.Attribute("localSheetId")));
        Assert.Equal(2, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "formula1").Count());
        Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "dataValidation"));
    }

    [Fact]
    public async Task WorkbookRectangleBoxUsesTheProjectionScopeWhenALocalNameShadowsIt()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Workbook" table:base-cell-address="$Data.$A$1"
                table:condition="of:cell-content-is-in-list(CHOICES)"/>
              <table:content-validation table:name="WorkbookAlias" table:base-cell-address="$Data.$A$1"
                table:condition="of:cell-content-is-in-list(ALIASCHOICES)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="Workbook"/>
              <table:table-cell table:content-validation-name="WorkbookAlias"/>
            </table:table-row><table:named-expressions>
              <table:named-range table:name="cHoIcEs" table:cell-range-address="$Data.$C$1:$Data.$D$2"/>
              <table:named-range table:name="aliaschoices" table:cell-range-address="$Data.$C$3:$Data.$D$4"/>
            </table:named-expressions></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Data.$A$1:$Data.$B$2"/>
              <table:named-range table:name="UniqueChoices" table:cell-range-address="$Data.$A$3:$Data.$B$4"/>
              <table:named-expression table:name="AliasChoices" table:expression="of:=UniqueChoices"/>
            </table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(["A1", "B1"], sink.Diagnostics.Select(d => d.Cell));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        var names = book.Descendants(S + "definedName").ToDictionary(n => (string)n.Attribute("name")!, StringComparer.Ordinal);
        Assert.Equal("0", (string?)names["cHoIcEs"].Attribute("localSheetId"));
        Assert.Equal("'Data'!$C$1:$D$2", names["cHoIcEs"].Value);
        Assert.Null(names["Choices"].Attribute("localSheetId"));
        Assert.Equal("'Data'!$A$1:$B$2", names["Choices"].Value);
        Assert.Equal("0", (string?)names["aliaschoices"].Attribute("localSheetId"));
        Assert.Null(names["AliasChoices"].Attribute("localSheetId"));
        Assert.Equal("UniqueChoices", names["AliasChoices"].Value);
        var boxes = names.Where(n => n.Key.EndsWith(".Box", StringComparison.Ordinal)).Select(n => n.Value).ToArray();
        Assert.Equal(["Choices", "AliasChoices"], boxes.Select(n => n.Value));
        Assert.All(boxes, box => Assert.Equal("2", (string?)box.Attribute("localSheetId")));
        Assert.All(names.Values.Where(n => n.Attribute("hidden") is not null && !boxes.Contains(n)),
            n => Assert.Null(n.Attribute("localSheetId")));
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        Assert.Equal(["_xlfn.TOCOL(IF(ISBLANK(_OdsOox.ValidationFixed1.Box),\"\",_OdsOox.ValidationFixed1.Box))",
            "_xlfn.TOCOL(IF(ISBLANK(_OdsOox.ValidationFixed2.Box),\"\",_OdsOox.ValidationFixed2.Box))"],
            helper.Descendants(S + "f").Where(f => f.Attribute("ref") is not null).Select(f => f.Value));
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(X14 + "formula1").Select(f => f.Value).ToArray();
        Assert.Equal(2, rules.Length);
        Assert.StartsWith("OFFSET(_OdsOox.ValidationFixed1.Slots,", rules[0], StringComparison.Ordinal);
        Assert.StartsWith("OFFSET(_OdsOox.ValidationFixed2.Slots,", rules[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorksheetRectangularAliasesKeepTheirAuthoredLocalDependency(bool forward)
    {
        const string choices = """<table:named-range table:name="Choices" table:cell-range-address="$Data.$C$1:$Data.$D$2"/>""";
        const string alias = """<table:named-expression table:name="ZAlias" table:base-cell-address="$Entry.$A$1" table:expression="of:=Choices"/>""";
        var declarations = forward ? alias + choices : choices + alias;
        using var input = SpreadsheetStyleTests.Package("", "", $"""
            <table:content-validations>
              <table:content-validation table:name="EntryRule" table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(Choices)"/>
              <table:content-validation table:name="EntryCaseRule" table:base-cell-address="$eNtRy.$A$1" table:condition="of:cell-content-is-in-list(cHoIcEs)"/>
              <table:content-validation table:name="PeerRule" table:base-cell-address="$Peer.$A$1" table:condition="of:cell-content-is-in-list(Choices)" table:allow-empty-cell="false"/>
              <table:content-validation table:name="AliasRule" table:base-cell-address="$Entry.$A$1" table:condition="of:cell-content-is-in-list(ZAlias)"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row>
              <table:table-cell table:content-validation-name="EntryRule"/>
              <table:table-cell table:content-validation-name="PeerRule"/>
              <table:table-cell table:content-validation-name="AliasRule"/>
              <table:table-cell table:formula="of:=ROWS(ZAlias)" office:value-type="float" office:value="2"/>
            </table:table-row><table:named-expressions>{declarations}</table:named-expressions></table:table>
            <table:table table:name="Peer"><table:table-row>
              <table:table-cell table:content-validation-name="EntryCaseRule"/>
            </table:table-row><table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Data.$E$1:$Data.$F$2"/>
            </table:named-expressions></table:table>
            <table:table table:name="Data"><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="_OdsOoxValidation"><table:table-row>
              <table:table-cell office:value-type="string" office:string-value="collision"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Data.$A$1:$Data.$B$2"/>
            </table:named-expressions>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("'Entry!Choices'", Assert.Single(strict.Diagnostics).Message, StringComparison.Ordinal);

        input.Position = 0;
        output.SetLength(0);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(forward ? new[] { "A1", "B1" } : ["A1", "B1", "C1"], sink.Diagnostics.Select(d => d.Cell));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal("_OdsOoxValidation2", (string?)book.Descendants(S + "sheet").Last().Attribute("name"));
        var names = book.Descendants(S + "definedName").ToArray();
        Assert.Equal(["0", "1", null], names.Where(n => (string?)n.Attribute("name") == "Choices")
            .Select(n => (string?)n.Attribute("localSheetId")));
        Assert.Equal(forward ? "Choices" : "'Entry'!Choices", Assert.Single(names, n => (string?)n.Attribute("name") == "ZAlias").Value);
        var boxes = names.Where(n => ((string?)n.Attribute("name"))?.EndsWith(".Box", StringComparison.Ordinal) == true);
        Assert.Equal(forward ? new[] { "'Entry'!Choices", "'Peer'!Choices" } : ["'Entry'!Choices", "'Peer'!Choices", "'Entry'!ZAlias"],
            boxes.Select(n => n.Value));
        Assert.All(boxes, box => Assert.Null(box.Attribute("localSheetId")));
        var slots = names.Where(n => ((string?)n.Attribute("name"))?.EndsWith(".Slots", StringComparison.Ordinal) == true);
        Assert.All(slots, slot => Assert.StartsWith("'_OdsOoxValidation2'!", slot.Value, StringComparison.Ordinal));
        var entry = SpreadsheetPrintTests.Sheet(zip);
        var projected = entry.Descendants(X14 + "dataValidation").ToArray();
        Assert.Equal(forward ? new[] { "1", "0" } : ["1", "0", "1"], projected.Select(r => (string?)r.Attribute("allowBlank")));
        Assert.Equal(projected[0].Element(X14 + "formula1")?.Value, Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet2.xml")
            .Descendants(X14 + "formula1")).Value);
        Assert.Equal("ROWS(ZAlias)", entry.Descendants(S + "f").Single().Value);
        Assert.Equal(forward ? 1 : 0, entry.Descendants(S + "dataValidation").Count());
        if (forward) { Assert.Contains("_OdsOox.ValidationRange", entry.Descendants(S + "formula1").Single().Value, StringComparison.Ordinal); }
    }

    [Theory]
    [InlineData("$B$2", false, "requires automatic calculation")]
    [InlineData("$B$129", true, "exceeds the 256-entry initial Calc reserve")]
    public async Task NamedRectangleReportsUnavailableProjection(string last, bool automatic, string reason)
    {
        var named = $"""
            <table:named-expressions>
              <table:named-range table:name="Choices" table:cell-range-address="$Other.$A$1:.{last}"/>
            </table:named-expressions>
            """;
        using var input = Source("Choices", named, true, "$Entry.$D$4");
        if (!automatic)
        {
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
                DocumentSettingsTests.Item("AutoCalculate", "boolean", "false")));
        }
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(reason, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation"));
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal("Choices", (string?)Assert.Single(book.Descendants(S + "definedName")).Attribute("name"));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("[.$A$1:.$B$2]")]
    [InlineData("[$Other.$A1:.$B$2]")]
    [InlineData("[$Other.$A$1:.$A$3]")]
    [InlineData("[$Other.$A$1:.$B$129]")]
    public async Task GuardedProjectionDoesNotChangeOtherListSources(string source)
    {
        using var input = Source(source);
        using var strict = await SpreadsheetFormulaTests.Convert(input);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(strict.ToArray(), output.ToArray());
    }

    [Fact]
    public async Task RectangularListSplitsOnlyBetweenCompleteLists()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$A$1"
                table:condition="of:cell-content-is-in-list([$Other.$A1:.$XFD2])"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row table:number-rows-repeated="70">
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            <table:table table:name="Other"><table:table-row><table:table-cell/></table:table-row></table:table>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var helper = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet3.xml");
        var arrays = helper.Descendants(S + "f").ToArray();
        Assert.Equal(["A1:A1048576", "C1:C131072"], arrays.Select(f => (string?)f.Attribute("ref")));
        Assert.Contains("'Other'!$A$1:$XFD$64", arrays[0].Value, StringComparison.Ordinal);
        Assert.Contains("'Other'!$A$64:$XFD$71", arrays[1].Value, StringComparison.Ordinal);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal("veryHidden", (string?)book.Descendants(S + "sheet").Last().Attribute("state"));
        var lookup = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet4.xml");
        var rows = lookup.Descendants(S + "row").ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Equal(["1", "16384", "1", "64", "1", "_OdsOoxValidation"], rows[0].Elements(S + "c").Select(cell => cell.Value));
        Assert.Equal(["1", "16384", "64", "71", "3", "_OdsOoxValidation"], rows[1].Elements(S + "c").Select(cell => cell.Value));
        Assert.Empty(lookup.Descendants(S + "f"));
        var names = book.Descendants(S + "definedName").ToArray();
        var router = Assert.Single(names, name => name.Value.StartsWith("INDIRECT(", StringComparison.Ordinal));
        Assert.Equal(3, names.Length);
        Assert.All(names.Except([router]), name => Assert.Equal("'Entry'!" + (string?)router.Attribute("name"), name.Value));
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").ToArray();
        Assert.Equal(["A1:A63", "A64:A70"], rules.Select(rule => (string?)rule.Attribute("sqref")));
        Assert.Equal(2, rules.Select(rule => rule.Element(S + "formula1")?.Value).Distinct().Count());
    }

    [Theory]
    [InlineData("[$Entry.$A:.$B]", false)]
    [InlineData("[.$A$1:.$B524288]", true)]
    public async Task RectangularListReportsAnOversizedBinding(string source, bool firstRowFits)
    {
        using var input = SpreadsheetStyleTests.Package("", "", $$"""
            <table:content-validations>
              <table:content-validation table:name="List" table:base-cell-address="$Entry.$D$1"
                table:condition="of:cell-content-is-in-list({{source}})"/>
            </table:content-validations>
            <table:table table:name="Entry"><table:table-row table:number-rows-repeated="2">
              <table:table-cell table:number-columns-repeated="3"/>
              <table:table-cell table:content-validation-name="List"/>
            </table:table-row></table:table>
            """);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(firstRowFits ? "D2" : "D1", warning.Cell);
        Assert.Contains("exceeds the XLSX column height", warning.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants().Where(n => n.Name.LocalName == "dataValidation");
        if (firstRowFits) { Assert.Equal("D1", Assert.Single(rules).Element(Xm + "sqref")?.Value); }
        else { Assert.Empty(rules); }
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ManualCalculationReportsTheRectangularListLoss()
    {
        using var input = Source("[$Entry.$A$1:.$B$3]");
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            DocumentSettingsTests.Item("AutoCalculate", "boolean", "false")));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("requires automatic calculation", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal("manual", (string?)book.Descendants(S + "calcPr").Single().Attribute("calcMode"));
        Assert.Equal(2, book.Descendants(S + "sheet").Count());
        Assert.Empty(book.Descendants(S + "definedName"));
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Empty(sheet.Descendants(S + "dataValidation"));
        Assert.Equal("stored", sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "D1").Descendants(S + "t").Single().Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(null, "0")]
    [InlineData("$Entry.$D$4", "0")]
    [InlineData("Other.D4", "1")]
    public async Task NameLookupUsesTheAuthoredBaseScope(string? basis, string scope)
    {
        var definitions = "<table:named-expressions><table:named-range table:name=\"Choices\" table:cell-range-address=\"$Entry.$A$1:.$A$3\"/></table:named-expressions>";
        using var input = Source("Choices", definitions, true, basis); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var alias = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(S + "definedName"), n => n.Attribute("hidden") is not null);
        Assert.Equal(scope, (string?)alias.Attribute("localSheetId")); Assert.Equal("Choices", alias.Value);
        Assert.Equal("'" + (scope == "0" ? "Entry" : "Other") + "'!" + (string?)alias.Attribute("name"), SpreadsheetPrintTests.Sheet(zip).Descendants(S + "formula1").Single().Value);
    }

    [Theory]
    [InlineData(".D4")]
    [InlineData("Entry.D0")]
    [InlineData("Entry.D4:Entry.E5")]
    [InlineData("Missing.D4")]
    [InlineData("_OdsOoxValidation.D4")]
    public async Task NamedSourcesRequireAnExistingSingleCellBaseWhenSpecified(string basis)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("MissingChoice", "", true, basis); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task LiteralHelpersCannotCaptureMissingRangeOrNamedSources()
    {
        var literal = SpreadsheetValidationTests.Rule("cell-content-is-in-list(\"literal\")", "", "").Replace("table:name=\"Rule\"", "table:name=\"Literal\"", StringComparison.Ordinal);
        var area = SpreadsheetValidationTests.Rule("cell-content-is-in-list([$'_OdsOoxValidation'.$A$1])", "", "");
        var named = SpreadsheetValidationTests.Rule("cell-content-is-in-list(MissingChoice)", "", "").Replace("table:name=\"Rule\"", "table:name=\"Named\"", StringComparison.Ordinal);
        var row = "<table:table-row><table:table-cell table:content-validation-name=\"Literal\"/><table:table-cell table:content-validation-name=\"Rule\"/><table:table-cell table:content-validation-name=\"Named\" table:formula=\"of:=MissingChoice\" office:value-type=\"float\" office:value=\"99\"/></table:table-row>";
        using var input = SpreadsheetValidationTests.Source(literal + area + named, row); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml"); var sheets = book.Descendants(S + "sheet").ToArray();
        Assert.Equal(new[] { "Entry", "_OdsOoxValidation2" }, sheets.Select(n => (string?)n.Attribute("name")));
        Assert.Equal("veryHidden", (string?)sheets[1].Attribute("state"));
        var names = book.Descendants(S + "definedName").ToArray(); Assert.Equal(2, names.Length);
        Assert.Contains(names, n => n.Value == "MissingChoice" && (string?)n.Attribute("localSheetId") == "0");
        Assert.DoesNotContain(names, n => (string?)n.Attribute("name") == "MissingChoice");
        var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Single(); Assert.Equal("MissingChoice", cell.Element(S + "f")?.Value); Assert.Equal("99", cell.Element(S + "v")?.Value);
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "dataValidation").ToArray();
        Assert.Equal(3, rules.Length);
        Assert.Equal("'_OdsOoxValidation'!$A$1", rules.Single(n => (string?)n.Attribute("sqref") == "B1").Element(S + "formula1")?.Value);
    }

    internal static MemoryStream Source(string expression) => Source(expression, "");
    internal static MemoryStream Source(string expression, bool allowEmpty) => Source(expression, "", true, "$Entry.$D$4", allowEmpty);
    internal static MemoryStream SourceWithoutBase(string expression) => SourceWithoutBase(expression, true);
    internal static MemoryStream SourceWithoutBase(string expression, bool bound) => Source(expression, "", bound, null);
    private static MemoryStream Source(string expression, string definitions) => Source(expression, definitions, true);
    private static MemoryStream Source(string expression, string definitions, bool bound)
        => Source(expression, definitions, bound, "$Entry.$D$4");

    private static MemoryStream Source(string expression, string definitions, bool bound, string? basis)
        => Source(expression, definitions, bound, basis, allowEmpty: false);

    private static MemoryStream Source(string expression, string definitions, bool bound, string? basis, bool allowEmpty)
    {
        var blank = allowEmpty ? "true" : "false";
        var baseAddress = basis is null ? "" : " table:base-cell-address=\"" + System.Security.SecurityElement.Escape(basis) + "\"";
        var rule = SpreadsheetValidationTests.Rule("of:cell-content-is-in-list(" + expression + ")", "table:allow-empty-cell=\"" + blank + "\"" + baseAddress, "");
        var rows = "<table:table-row><table:table-cell office:value-type=\"string\" office:string-value=\"One\"/><table:table-cell/><table:table-cell/><table:table-cell" + (bound ? " table:content-validation-name=\"Rule\"" : "") + " office:value-type=\"string\" office:string-value=\"stored\"/></table:table-row>";
        return SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + rule + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + "<table:table table:name=\"Other\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"string\" office:string-value=\"Other\"/></table:table-row></table:table>" + definitions);
    }
}
