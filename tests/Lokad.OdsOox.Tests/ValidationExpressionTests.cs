using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ValidationExpressionTests
{
    [Theory]
    [InlineData("SUM([.A1])", "decimal", "SUM(")]
    [InlineData("MEDIAN([.A1:.A3])", "decimal", "MEDIAN(")]
    [InlineData("MEDIAN(1;[.A1:.A3])", "decimal", "MEDIAN(")]
    [InlineData("SUM(1;[.A1:.A3])", "decimal", "SUM(")]
    [InlineData("STDEV(1;[.A1:.A3])", "decimal", "STDEV(")]
    [InlineData("STDEVP(1;[.A1:.A3])", "decimal", "STDEVP(")]
    [InlineData("AVEDEV(1;[.A1:.A3])", "decimal", "AVEDEV(")]
    [InlineData("DEVSQ(1;[.A1:.A3])", "decimal", "DEVSQ(")]
    [InlineData("SKEWP(1;[.A1:.A3])", "decimal", "_xlfn.SKEW.P(")]
    [InlineData("COVAR([.A1:.A3];[.B1:.B3])", "decimal", "COVAR(")]
    [InlineData("VAR(1;[.A1:.A3])", "decimal", "VAR(")]
    [InlineData("VARP(1;[.A1:.A3])", "decimal", "VARP(")]
    [InlineData("SMALL([.A1:.A3];1.9)", "decimal", "SMALL(")]
    [InlineData("LARGE([.A1:.A3];SUM([.A1:.A3]))", "decimal", "ROUNDUP(")]
    [InlineData("[.A1]+1", "decimal", "+1")]
    [InlineData("TIME(12;0;0)", "time", "/24+")]
    [InlineData("1e2", "decimal", "1e2")]
    [InlineData("DATE(2024;1;1)", "decimal", "_xlfn.LET(")]
    [InlineData("1+2", "date", "1+2")]
    [InlineData("TIME(12;0;0)", "date", "/24+")]
    [InlineData("DATE(2024;1;1)", "date", "_xlfn.LET(")]
    [InlineData("TODAY()+[.B1]+1", "date", "TODAY()+INDIRECT(\"RC[1]\",FALSE())+1")]
    [InlineData("TODAY()*0", "date", "TODAY()*0")]
    public async Task PreviouslyExcludedExpressionsUseLiveNativeBounds(string expression, string kind, string native)
    {
        using var input = Source(expression, kind, false);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal(kind, (string?)rule.Attribute("type"));
            var name = ValidationTestFormula.Name(rule.Element(s + "formula1")?.Value ?? "");
            var helper = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"), n => (string?)n.Attribute("name") == name);
            Assert.Equal(name, (string?)helper.Attribute("name")); Assert.Contains(native, helper.Value, StringComparison.Ordinal);
            Assert.Equal("999", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "v")).Value);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompiledAndDeferredExpressionsRefundEveryRefusedOrCanceledAdmission(bool deferred, bool cancel)
    {
        using var input = Source("[.$B2]+Threshold", "decimal", deferred);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Theory]
    [InlineData("[.A1]+", ConversionFailure.InvalidInput)]
    [InlineData("TIME(1;2)", ConversionFailure.InvalidInput)]
    [InlineData("TIME(1;2;3;4)", ConversionFailure.InvalidInput)]
    [InlineData("[.A1] 1", ConversionFailure.InvalidInput)]
    [InlineData("ABS([.A1]", ConversionFailure.InvalidInput)]
    [InlineData("\"12:00\"", ConversionFailure.UnsupportedContent)]
    [InlineData("([.A1:.A2])", ConversionFailure.UnsupportedContent)]
    [InlineData("[.A1:.A2]+1", ConversionFailure.UnsupportedContent)]
    [InlineData("IF(TRUE();[.A1:.A2];0)", ConversionFailure.UnsupportedContent)]
    [InlineData("SUM(ABS([.A1:.A2]))", ConversionFailure.UnsupportedContent)]
    [InlineData("SMALL([.A1:.A3];[.A1:.A2])", ConversionFailure.UnsupportedContent)]
    [InlineData("[Other.A1]+1", ConversionFailure.UnsupportedContent)]
    public async Task UnsupportedAndMalformedExpressionsKeepTheirFailureKinds(string expression, ConversionFailure expected)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(expression, "decimal", false); using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var conversion = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.AllowLossy && expected == ConversionFailure.UnsupportedContent)
            {
                await conversion; Assert.NotEmpty(sink.Diagnostics); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "dataValidation"));
                Assert.DoesNotContain(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(SpreadsheetPrintTests.S + "definedName"), n => ((string?)n.Attribute("name"))?.StartsWith("_OdsOox.", StringComparison.Ordinal) == true);
            }
            else { Assert.Equal(expected, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("between", "time", "[.A2]", "[.B2]", false, false, true)]
    [InlineData("not-between", "time", "[.A2]", "[.B2]", false, false, true)]
    [InlineData("between", "time", "[.A2]", "[.B2]", true, false, true)]
    [InlineData("not-between", "time", "[.A2]", "[.B2]", true, false, true)]
    [InlineData("between", "time", "[.A2]", "[.B2]", true, true, true)]
    [InlineData("between", "time", "[.A2]", "[.B2]", false, true, true)]
    [InlineData("not-between", "time", "[.A2]", "[.B2]", true, true, true)]
    [InlineData("not-between", "time", "[.A2]", "[.B2]", false, true, true)]
    [InlineData("between", "time", "[.A1]", "[.B3]", false, true, false)]
    [InlineData("between", "time", "[.A2]", "[.$B2]", false, false, false)]
    [InlineData("between", "time", "0.25", "[.$B2]", false, false, false)]
    [InlineData("between", "time", "0.25", "[.B3]", true, true, false)]
    [InlineData("between", "time", "0.25", "[.B2]", true, true, false)]
    [InlineData("between", "time", "[.A$2]", "[.B2]", true, true, false)]
    [InlineData("between", "time", "[.A2]", "[.$B2]", true, true, false)]
    [InlineData("between", "decimal-number", "[.A2]", "[.B2]", true, true, false)]
    [InlineData("between", "decimal-number", "[.A2]", "[.B2]", false, false, false)]
    public async Task DirectTimeIntervalsKeepTheActualCallerOnlyInTheQualifiedShape(string interval,
        string sourceType, string first, string second, bool allowBlank, bool repeated, bool live)
    {
        var definition = SpreadsheetValidationTests.Rule(
            $"of:cell-content-is-{sourceType}() and cell-content-is-{interval}({first},{second})",
            $"table:base-cell-address=\"$Entry.$C$2\" table:allow-empty-cell=\"{(allowBlank ? "true" : "false")}\"", "");
        var testedCell = repeated ? SpreadsheetValidationTests.Cell.Replace("/>", " table:number-columns-repeated=\"2\"/>",
            StringComparison.Ordinal) : SpreadsheetValidationTests.Cell;
        using var input = SpreadsheetValidationTests.Source(definition,
            "<table:table-row/><table:table-row><table:table-cell table:number-columns-repeated=\"2\"/>" + testedCell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal(sourceType == "time" ? "time" : "decimal", (string?)rule.Attribute("type"));
            Assert.Equal(interval == "between" ? "between" : "notBetween", (string?)rule.Attribute("operator"));
            Assert.Equal(live && allowBlank ? "1" : "0", (string?)rule.Attribute("allowBlank"));
            Assert.Equal(repeated ? "C2:D2" : "C2", (string?)rule.Attribute("sqref"));
            var lower = Assert.Single(rule.Elements(s + "formula1")).Value;
            var upper = Assert.Single(rule.Elements(s + "formula2")).Value;
            if (live)
            {
                const string upperIndex = "INDEX($A$1:$XFD$1048576,ROW(),IF(COLUMN()-1<1,16385,COLUMN()-1))";
                var sentinel = allowBlank ? (interval == "between" ? "0" : "1") : "NA()";
                var guard = "IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4)))," + sentinel + ",";
                Assert.Equal(guard + "INDEX($A$1:$XFD$1048576,ROW(),IF(COLUMN()-2<1,16385,COLUMN()-2)))", lower);
                Assert.Equal(allowBlank ? guard + upperIndex + ")" : upperIndex, upper);
            }
            else
            {
                Assert.StartsWith(allowBlank ? "IF(ISBLANK(C2),0," : "IF(ISBLANK(C2),NA(),", lower, StringComparison.Ordinal);
                if (first.StartsWith('[')) { Assert.Contains("COLUMN(C2)", lower, StringComparison.Ordinal); }
                else { Assert.EndsWith("," + first + ")", lower, StringComparison.Ordinal); }
                if (second.StartsWith('[')) { Assert.Contains("ROW(C2)", upper, StringComparison.Ordinal); }
                else { Assert.EndsWith(second + (allowBlank ? ")" : ""), upper, StringComparison.Ordinal); }
                if (allowBlank) { Assert.StartsWith("IF(ISBLANK(C2),0,", upper, StringComparison.Ordinal); }
            }
            Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"));
        });
    }

    [Theory]
    [InlineData("between", false, false, "C2:C3", "NA()")]
    [InlineData("not-between", true, true, "C2:D3", "1")]
    public async Task RepeatedTimeIntervalRowsKeepOneCallerRelativeNativeBinding(string interval, bool allowBlank,
        bool repeatedColumns, string area, string blankBound)
    {
        var definition = SpreadsheetValidationTests.Rule(
            $"of:cell-content-is-time() and cell-content-is-{interval}([.A2],[.F2])",
            $"table:base-cell-address=\"$Entry.$C$2\" table:allow-empty-cell=\"{(allowBlank ? "true" : "false")}\"", "");
        var cell = repeatedColumns ? SpreadsheetValidationTests.Cell.Replace("/>", " table:number-columns-repeated=\"2\"/>",
            StringComparison.Ordinal) : SpreadsheetValidationTests.Cell;
        var row = "<table:table-cell table:number-columns-repeated=\"2\"/>" + cell;
        var rows = repeatedColumns
            ? "<table:table-row>" + row + "</table:table-row><table:table-row>" + row + "</table:table-row>"
            : "<table:table-row table:number-rows-repeated=\"2\">" + row + "</table:table-row>";
        using var input = SpreadsheetValidationTests.Source(definition,
            "<table:table-row/>" + rows);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal("time", (string?)rule.Attribute("type"));
            Assert.Equal(interval == "between" ? "between" : "notBetween", (string?)rule.Attribute("operator"));
            Assert.Equal(allowBlank ? "1" : "0", (string?)rule.Attribute("allowBlank"));
            Assert.Equal(area, (string?)rule.Attribute("sqref"));
            var guard = "IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4)))," + blankBound + ",";
            var lowerFormula = Assert.Single(rule.Elements(s + "formula1")).Value;
            var upperFormula = Assert.Single(rule.Elements(s + "formula2")).Value;
            if (!repeatedColumns)
            {
                Assert.StartsWith(guard + "IF(ISTEXT(", lowerFormula, StringComparison.Ordinal);
                Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", lowerFormula);
                Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", upperFormula);
                var trackers = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet2.xml");
                Assert.Equal(["R[0]C[-2]", "R[0]C[3]"], trackers.Descendants(s + "v").Select(value => value.Value));
                return;
            }
            const string upper = "INDEX($A$1:$XFD$1048576,ROW(),IF(COLUMN()+3>16384,16385,COLUMN()+3))";
            Assert.Equal(guard + "INDEX($A$1:$XFD$1048576,ROW(),IF(COLUMN()-2<1,16385,COLUMN()-2)))", lowerFormula);
            Assert.Equal(allowBlank ? guard + upper + ")" : upper, upperFormula);
        });
    }

    [Theory]
    [InlineData("between", false, "NA()", null, null)]
    [InlineData("not-between", false, "NA()", null, null)]
    [InlineData("between", true, "0", null, null)]
    [InlineData("not-between", true, "1", null, null)]
    [InlineData("between", false, "NA()", "0.250", null)]
    [InlineData("not-between", false, "NA()", "0.250", null)]
    [InlineData("between", true, "0", "0.250", null)]
    [InlineData("not-between", true, "1", "0.250", null)]
    [InlineData("between", false, "NA()", null, "0.750")]
    [InlineData("not-between", false, "NA()", null, "0.750")]
    [InlineData("between", true, "0", null, "0.750")]
    [InlineData("not-between", true, "1", null, "0.750")]
    public async Task SingleCellTimeIntervalsPreserveRelativeRowOffsets(string interval, bool allowBlank,
        string sentinel, string? lowerLiteral, string? upperLiteral)
    {
        var first = lowerLiteral ?? "[.A1]";
        var second = upperLiteral ?? "[.B3]";
        var definition = SpreadsheetValidationTests.Rule(
            $"of:cell-content-is-time() and cell-content-is-{interval}({first},{second})",
            $"table:base-cell-address=\"$Entry.$C$2\" table:allow-empty-cell=\"{(allowBlank ? "true" : "false")}\"", "");
        using var input = SpreadsheetValidationTests.Source(definition,
            "<table:table-row/><table:table-row><table:table-cell table:number-columns-repeated=\"2\"/>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal("time", (string?)rule.Attribute("type"));
            Assert.Equal(interval == "between" ? "between" : "notBetween", (string?)rule.Attribute("operator"));
            Assert.Equal(allowBlank ? "1" : "0", (string?)rule.Attribute("allowBlank"));
            Assert.Equal("C2", (string?)rule.Attribute("sqref"));
            var guard = "IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4)))," + sentinel + ",";
            var lower = lowerLiteral ??
                "INDEX($A$1:$XFD$1048576,IF(ROW()-1<1,1048577,ROW()-1),IF(COLUMN()-2<1,16385,COLUMN()-2))";
            var upper = upperLiteral ??
                "INDEX($A$1:$XFD$1048576,IF(ROW()+1>1048576,1048577,ROW()+1),IF(COLUMN()-1<1,16385,COLUMN()-1))";
            Assert.Equal(guard + lower + ")", Assert.Single(rule.Elements(s + "formula1")).Value);
            Assert.Equal(allowBlank ? guard + upper + ")" : upper, Assert.Single(rule.Elements(s + "formula2")).Value);
            Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"));
        });
    }

    [Theory]
    [InlineData(">", "greaterThan", "-1")]
    [InlineData("<", "lessThan", "1")]
    [InlineData("=", "equal", "0")]
    [InlineData(">=", "greaterThanOrEqual", "0")]
    [InlineData("<=", "lessThanOrEqual", "0")]
    [InlineData("!=", "notEqual", "1")]
    public async Task SingleCellTimeComparisonsUseTheLiveBoundAndBlankDestination(string comparison, string operation,
        string allowedBlankBound)
    {
        foreach (var allowBlank in new[] { false, true })
        {
            var definition = SpreadsheetValidationTests.Rule(
                $"of:cell-content-is-time() and cell-content(){comparison}[.A1]",
                $"table:base-cell-address=\"$Entry.$C$2\" table:allow-empty-cell=\"{(allowBlank ? "true" : "false")}\"", "");
            using var input = SpreadsheetValidationTests.Source(definition,
                "<table:table-row/><table:table-row><table:table-cell table:number-columns-repeated=\"2\"/>" +
                SpreadsheetValidationTests.Cell + "</table:table-row>");
            await SpreadsheetCommentTests.Check(input, zip =>
            {
                var s = SpreadsheetPrintTests.S;
                var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
                Assert.Equal("time", (string?)rule.Attribute("type"));
                Assert.Equal(operation, (string?)rule.Attribute("operator"));
                Assert.Equal(allowBlank ? "1" : "0", (string?)rule.Attribute("allowBlank"));
                Assert.Equal("C2", (string?)rule.Attribute("sqref"));
                var blankBound = allowBlank ? allowedBlankBound : "NA()";
                Assert.Equal("IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4)))," + blankBound +
                    ",INDEX($A$1:$XFD$1048576,IF(ROW()-1<1,1048577,ROW()-1),IF(COLUMN()-2<1,16385,COLUMN()-2)))",
                    Assert.Single(rule.Elements(s + "formula1")).Value);
                Assert.Empty(rule.Elements(s + "formula2"));
                Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"));
            });
        }
    }

    [Theory]
    [InlineData("date", "<", "lessThan", true, "1")]
    [InlineData("date", "<", "lessThan", false, "NA()")]
    [InlineData("time", ">", "greaterThan", true, "-1")]
    [InlineData("time", ">", "greaterThan", false, "NA()")]
    public async Task AbsoluteTemporalComparisonsKeepTheirBoundsAndPhysicalBlankPolicy(string kind, string comparison,
        string operation, bool allowBlank, string blankBound)
    {
        var definition = SpreadsheetValidationTests.Rule(
            $"of:cell-content-is-{kind}() and cell-content(){comparison}[.$A$1]",
            $"table:base-cell-address=\"$Entry.$C$2\" table:allow-empty-cell=\"{(allowBlank ? "true" : "false")}\"", "");
        var row = "<table:table-row><table:table-cell table:number-columns-repeated=\"2\"/>" +
            SpreadsheetValidationTests.Cell + "</table:table-row>";
        using var input = SpreadsheetValidationTests.Source(definition,
            "<table:table-row/>" + row + "<table:table-row/>" + row);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation").ToArray();
            Assert.Equal(2, rules.Length);
            Assert.Equal(new[] { "C2", "C4" }, rules.Select(rule => (string?)rule.Attribute("sqref")));
            foreach (var rule in rules)
            {
                var cell = (string?)rule.Attribute("sqref");
                Assert.Equal(kind, (string?)rule.Attribute("type"));
                Assert.Equal(operation, (string?)rule.Attribute("operator"));
                Assert.Equal(allowBlank ? "1" : "0", (string?)rule.Attribute("allowBlank"));
                Assert.Equal($"IF(ISBLANK({cell}),{blankBound},$A$1)", Assert.Single(rule.Elements(s + "formula1")).Value);
                Assert.Empty(rule.Elements(s + "formula2"));
            }
        });
    }

    [Theory]
    [InlineData("time", "[.A$1]", false, "INDEX($A$1:$XFD$1048576,1,IF(COLUMN(C2)-2<1,16385,COLUMN(C2)-2))")]
    [InlineData("time", "[.$A$1]", true, "$A$1")]
    [InlineData("time", "0.5", false, null)]
    [InlineData("time", "[.A1]", true, "INDEX($A$1:$XFD$1048576,IF(ROW(C2)-1<1,1048577,ROW(C2)-1),IF(COLUMN(C2)-2<1,16385,COLUMN(C2)-2))")]
    [InlineData("date", "[.A1]", false, "INDEX($A$1:$XFD$1048576,IF(ROW(C2)-1<1,1048577,ROW(C2)-1),IF(COLUMN(C2)-2<1,16385,COLUMN(C2)-2))")]
    [InlineData("decimal-number", "[.$A$1]", false, "$A$1")]
    [InlineData("decimal-number", "[.A1]", false, "INDEX($A$1:$XFD$1048576,IF(ROW(C2)-1<1,1048577,ROW(C2)-1),IF(COLUMN(C2)-2<1,16385,COLUMN(C2)-2))")]
    public async Task ComparisonBoundsOutsideSingleRelativeTimeCellsKeepTheirNativeAnchors(string sourceType, string operand,
        bool repeated, string? anchoredBound)
    {
        var definition = SpreadsheetValidationTests.Rule(
            $"of:cell-content-is-{sourceType}() and cell-content()>={operand}",
            "table:base-cell-address=\"$Entry.$C$2\" table:allow-empty-cell=\"true\"", "");
        var cell = repeated ? SpreadsheetValidationTests.Cell.Replace("/>", " table:number-columns-repeated=\"2\"/>",
            StringComparison.Ordinal) : SpreadsheetValidationTests.Cell;
        using var input = SpreadsheetValidationTests.Source(definition,
            "<table:table-row/><table:table-row><table:table-cell table:number-columns-repeated=\"2\"/>" + cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal(sourceType == "decimal-number" ? "decimal" : sourceType, (string?)rule.Attribute("type"));
            Assert.Equal(repeated ? "C2:D2" : "C2", (string?)rule.Attribute("sqref"));
            Assert.Equal(anchoredBound is null ? "1" : "0", (string?)rule.Attribute("allowBlank"));
            Assert.Equal(anchoredBound is null ? "0.5" : "IF(ISBLANK(C2),0," + anchoredBound + ")",
                Assert.Single(rule.Elements(s + "formula1")).Value);
            Assert.Empty(rule.Elements(s + "formula2"));
        });
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task GuardedLiteralTimeBoundKeepsNativeFormulaLimit(int extraCharacters, bool live)
    {
        const string guard = "IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),NA(),";
        const string value = "0.25";
        var literal = value + new string('0', 254 - guard.Length - value.Length + extraCharacters);
        var definition = SpreadsheetValidationTests.Rule(
            $"of:cell-content-is-time() and cell-content-is-between({literal},[.B3])",
            "table:base-cell-address=\"$Entry.$C$2\" table:allow-empty-cell=\"false\"", "");
        using var input = SpreadsheetValidationTests.Source(definition,
            "<table:table-row/><table:table-row><table:table-cell table:number-columns-repeated=\"2\"/>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            var lower = Assert.Single(rule.Elements(s + "formula1")).Value;
            var upper = Assert.Single(rule.Elements(s + "formula2")).Value;
            Assert.Equal((live ? guard : "IF(ISBLANK(C2),NA(),") + literal + ")", lower);
            Assert.True(lower.Length <= 255);
            Assert.Contains(live ? "ROW()" : "ROW(C2)", upper, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task DateIntervalKeepsALiveDirectBoundAndOneCalendarScope()
    {
        var definition = SpreadsheetValidationTests.Rule(
            "of:cell-content-is-date() and cell-content-is-between([.D1],DATEVALUE([.B1])+[.$C$1])",
            "table:base-cell-address=\"$Entry.$A$1\" table:allow-empty-cell=\"true\"", "");
        using var input = SpreadsheetValidationTests.Source(definition, "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal("custom", (string?)rule.Attribute("type"));
            Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
            Assert.Null(rule.Attribute("operator"));
            Assert.Null(rule.Element(s + "formula2"));
            var helper = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"));
            var formula = rule.Element(s + "formula1")?.Value;
            Assert.Equal("IF(ISNUMBER(A1),IFERROR(MEDIAN(A1,(INDIRECT(\"RC[3]\",FALSE()))*1,(" + (string?)helper.Attribute("name") + ")*1)=A1,FALSE()),ISBLANK(A1))", formula);
            Assert.Single(helper.Value.Split("_xlfn.LET(", StringSplitOptions.None).Skip(1));
            Assert.Contains("INDIRECT(\"RC[1]\",FALSE())", helper.Value, StringComparison.Ordinal);
            Assert.Contains("INDIRECT(\"R1C3\",FALSE())", helper.Value, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("between", "DATEVALUE([.B1])", "[.C1]", false, true)]
    [InlineData("not-between", "[.C1]", "DateValue( [.B1] )", false, true)]
    [InlineData("between", "DATEVALUE([.B1])", "[.C1]", true, false)]
    [InlineData("between", "DATEVALUE([.B1])+0", "[.C1]", false, false)]
    [InlineData("between", "DATEVALUE([.$B1])", "[.C1]", false, false)]
    [InlineData("between", "DATEVALUE([.B1])", "[.$C1]", false, false)]
    [InlineData("between", "DATEVALUE([.B1])", "DATEVALUE([.C1])", false, false)]
    public async Task DateIntervalUsesZeroOnlyForTheQualifiedDateValueOperand(string interval, string first, string second,
        bool allowBlank, bool usesZeroFallback)
    {
        var definition = SpreadsheetValidationTests.Rule(
            $"of:cell-content-is-date() and cell-content-is-{interval}({first},{second})",
            $"table:base-cell-address=\"$Entry.$A$1\" table:allow-empty-cell=\"{(allowBlank ? "true" : "false")}\"", "");
        using var input = SpreadsheetValidationTests.Source(definition,
            "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal("custom", (string?)rule.Attribute("type"));
            Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
            var formula = rule.Element(s + "formula1")?.Value ?? "";
            const string fallback = "IFERROR((_OdsOox.ValidationRange1)*1,0)";
            const string reference = "(INDIRECT(\"RC[2]\",FALSE()))*1";
            if (usesZeroFallback)
            {
                const string destination = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
                var inRange = interval == "between" ? fallback + "," + reference + ")=" : reference + "," + fallback + ")<>";
                Assert.Equal("IF(ISNUMBER(" + destination + "),IFERROR(MEDIAN(" + destination + "," + inRange
                    + destination + ",FALSE()),FALSE())", formula);
            }
            else
            {
                Assert.DoesNotContain("IFERROR((_OdsOox.ValidationRange", formula, StringComparison.Ordinal);
                Assert.StartsWith("IF(ISNUMBER(A1),IFERROR(MEDIAN(A1,", formula, StringComparison.Ordinal);
                Assert.EndsWith(allowBlank ? ",ISBLANK(A1))" : ",FALSE())", formula, StringComparison.Ordinal);
            }
        });
    }

    [Fact]
    public async Task CallerRelativeDateIntervalFitsTheNativeFormulaBoundAtTheGridEdge()
    {
        var unused = SpreadsheetValidationTests.Rule("cell-content-is-decimal-number() and cell-content()>[.A1]+1", "", "");
        var definitions = string.Concat(Enumerable.Range(1, 99).Select(index =>
            unused.Replace("table:name=\"Rule\"", $"table:name=\"Unused{index}\"", StringComparison.Ordinal)));
        definitions += SpreadsheetValidationTests.Rule("of:cell-content-is-date() and cell-content-is-not-between(DATEVALUE([.B1]),[.A1])",
            "table:base-cell-address=\"$Entry.$XFD$1048576\" table:allow-empty-cell=\"false\"", "");
        using var input = SpreadsheetValidationTests.Source(definitions,
            "<table:table-row table:number-rows-repeated=\"1048575\"/><table:table-row>"
            + "<table:table-cell table:number-columns-repeated=\"16383\"/>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal("XFD1048576", (string?)rule.Attribute("sqref"));
            var formula = Assert.Single(rule.Elements(s + "formula1")).Value;
            Assert.Contains("IFERROR((_OdsOox.ValidationRange100)*1,0)", formula, StringComparison.Ordinal);
            Assert.Contains("(INDIRECT(\"R[-1048575]C[-16383]\",FALSE()))*1", formula, StringComparison.Ordinal);
            Assert.Equal(3, formula.Split("INDIRECT(ADDRESS(ROW(),COLUMN(),4))", StringSplitOptions.None).Length - 1);
            Assert.Equal(242, formula.Length);
        });
    }

    [Fact]
    public async Task AnUnusedExpressionDoesNotEmitItsNameAliasesOrAcquireCalendarDependencies()
    {
        using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("cell-content-is-decimal-number() and cell-content()>[.A1]+Threshold", "", ""),
            "<table:table-row><table:table-cell office:value-type=\"date\" office:date-value=\"1900-01-01\"/></table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            Assert.Empty(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(SpreadsheetPrintTests.S + "definedName"));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "dataValidation"));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NameBindingModeResetsAfterSuccessfulAndOmittedExpressions(bool supported)
    {
        var rule = SpreadsheetValidationTests.Rule("cell-content-is-decimal-number() and cell-content()>Threshold+" + (supported ? "1" : "UNKNOWN()"), "", "");
        using var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + rule + "</table:content-validations>"
            + SpreadsheetValidationTests.Table("<table:table-row><table:table-cell table:content-validation-name=\"Rule\" table:formula=\"of:=Threshold+1\" office:value-type=\"float\" office:value=\"999\"/></table:table-row>")
            + "<table:named-expressions><table:named-expression table:name=\"Threshold\" table:expression=\"of:=7\"/></table:named-expressions>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(0, budget.Current); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var s = SpreadsheetPrintTests.S; Assert.Equal("Threshold+1", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "f")).Value);
        Assert.Equal("999", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "v")).Value);
        Assert.Equal(supported ? 3 : 1, SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName").Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeFormulaAndFunctionDepthBoundsRemainEnforced(bool depth)
    {
        var expression = depth ? string.Concat(Enumerable.Repeat("ABS(", 65)) + "1" + new string(')', 65) : "1+" + new string(' ', 8192) + "2";
        using var input = Source(expression, "decimal", true); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task NameAliasesStayOwnedAcrossHeldCanceledWorkbookWrites()
    {
        using var input = Source("[.$B2]+Threshold", "decimal", true); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "xl/workbook.xml", PartWritePoint.AfterHeader);
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(conversion, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30)); if (conversion.IsCompleted) { await conversion; }
        var held = budget.Current; Assert.True(held > 2 * 1024 * 1024); cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Fact]
    public async Task RepeatedUsesOfOneNameShareOneScopedAlias()
    {
        using var input = Source("Threshold+Threshold", "decimal", true);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(SpreadsheetPrintTests.S + "definedName").ToArray();
            Assert.Equal(3, names.Length); Assert.Single(names, n => n.Value == "Threshold");
        });
    }

    [Fact]
    public async Task ExpressionMatchingRetainsExplicitDefaultCalculationSettings()
    {
        var rule = SpreadsheetValidationTests.Rule("cell-content-is-decimal-number() and cell-content()>COUNTIF([$Entry.$B$1:.$B$2];1)", "", "");
        using var input = SpreadsheetStyleTests.Package("", "", "<table:calculation-settings/>"
            + "<table:content-validations>" + rule + "</table:content-validations>"
            + SpreadsheetValidationTests.Table("<table:table-row>" + SpreadsheetValidationTests.Cell + "<table:table-cell table:formula=\"of:=1+2\" office:value-type=\"float\" office:value=\"999\"/></table:table-row>"));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current); Assert.Empty(sink.Diagnostics);
        output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var s = SpreadsheetPrintTests.S;
        var binding = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation")).Element(s + "formula1")?.Value;
        var definition = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"));
        Assert.Equal(definition.Attribute("name")?.Value, ValidationTestFormula.Name(binding ?? ""));
        Assert.Contains("SUMPRODUCT", definition.Value, StringComparison.Ordinal);
        Assert.Equal("1+2", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "f")).Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExpressionCriteriaKeepTheCalendarGuardInBothSourceOrders(bool dateFirst)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var date = "<table:table-row><table:table-cell office:value-type=\"date\" office:date-value=\"1900-02-28\"/></table:table-row>";
            var bound = "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>";
            using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("cell-content-is-time() and cell-content()>TIME(12;0;0)", "", ""), dateFirst ? date + bound : bound + date);
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Contains("date-system-aware", error.Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        }
    }

    private static MemoryStream Source(string expression, string kind, bool deferred)
        => SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + SpreadsheetValidationTests.Rule(
            "of:cell-content-is-" + (kind == "decimal" ? "decimal-number" : kind) + "() and cell-content()>" + expression,
            deferred ? "" : "table:base-cell-address=\"$Entry.$A$1\"", "") + "</table:content-validations>"
            + SpreadsheetValidationTests.Table("<table:table-row><table:table-cell table:content-validation-name=\"Rule\" office:value-type=\"float\" office:value=\"999\"/></table:table-row>")
            + "<table:named-expressions><table:named-expression table:name=\"Threshold\" table:expression=\"of:=7\"/></table:named-expressions>");
}

public sealed class ValidationExpressionIntentFixture() : SemanticFeatureFixture(
    "validation-expressions.ods.xml", "features/validation-expressions-expectations.json", ["validation-expressions"]) { }

public sealed class ValidationExpressionIntentTests(ValidationExpressionIntentFixture fixture) : IClassFixture<ValidationExpressionIntentFixture>
{
    [Fact]
    public async Task BothBoundExpressionsNamesCallerAxesRepeatsAndOriginalCellsMeetIndependentIntent()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "validation-expressions"))); }

    [Theory]
    [InlineData("snapshot")]
    [InlineData("operator")]
    [InlineData("second-operator")]
    [InlineData("relative-row")]
    [InlineData("local-scope")]
    [InlineData("name-snapshot")]
    [InlineData("range-sheet")]
    [InlineData("time-clock")]
    [InlineData("error-mask")]
    public async Task SchemaValidExpressionChangesFailIndependentIntent(string mutation)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var s = SpreadsheetPrintTests.S; var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
                var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
                switch (mutation)
                {
                    case "snapshot": Bound("H1", "formula1").SetValue("12"); break;
                    case "operator": Helper("H1", "formula1").Value = Helper("H1", "formula1").Value.Replace("+1", "*1", StringComparison.Ordinal); break;
                    case "second-operator": Helper("H10:I10", "formula2").Value = Helper("H10:I10", "formula2").Value.Replace("+100", "-100", StringComparison.Ordinal); break;
                    case "relative-row": Helper("H7:H8", "formula1").Value = Helper("H7:H8", "formula1").Value.Replace("-3", "-2", StringComparison.Ordinal); break;
                    case "local-scope": book.Descendants(s + "definedName").Single(n => n.Value == "'Other'!Shadow" && (string?)n.Attribute("hidden") == "1").SetAttributeValue("localSheetId", "0"); break;
                    case "name-snapshot": book.Descendants(s + "definedName").Single(n => n.Value == "'Other'!Shadow" && (string?)n.Attribute("hidden") == "1").SetValue("40"); break;
                    case "range-sheet": Helper("H11", "formula1").Value = "SUM('Other'!$A$1:$A$2)"; break;
                    case "time-clock": Helper("H13", "formula1").SetValue("TIME(-12,0,0)"); break;
                    case "error-mask": Helper("H1", "formula1").Value = "IFERROR(" + Helper("H1", "formula1").Value + ",0)"; break;
                }
                Replace("xl/workbook.xml", book); Replace("xl/worksheets/sheet1.xml", sheet);
                XElement Bound(string range, string operand) => sheet.Descendants(s + "dataValidation").Single(n => (string?)n.Attribute("sqref") == range).Element(s + operand) ?? throw new InvalidDataException();
                XElement Helper(string range, string operand) => book.Descendants(s + "definedName").Single(n => (string?)n.Attribute("name") == ValidationTestFormula.Name(Bound(range, operand).Value));
                void Replace(string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "validation-expressions"));
        });
    }
}
