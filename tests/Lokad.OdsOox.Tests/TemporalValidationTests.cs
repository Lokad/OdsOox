using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TemporalValidationTests
{
    [Theory]
    [InlineData("date", "61.25", "+45292.50")]
    [InlineData("time", "-.5", "+1.50")]
    public async Task TemporalBoundsKeepTheirKindSpellingAndExistingInvalidValues(string kind, string lower, string upper)
    {
        using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule(
            "of:cell-content-is-" + kind + "() and cell-content-is-between(" + lower + "," + upper + ")",
            "table:base-cell-address=\"inert literal base\"", ""),
            "<table:table-row><table:table-cell table:content-validation-name=\"Rule\" office:value-type=\"float\" office:value=\"999999\"/></table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; var sheet = SpreadsheetPrintTests.Sheet(zip);
            var rule = Assert.Single(sheet.Descendants(s + "dataValidation"));
            Assert.Equal(kind, (string?)rule.Attribute("type")); Assert.Equal("between", (string?)rule.Attribute("operator"));
            Assert.Equal(lower, ValidationTestFormula.Body(rule.Element(s + "formula1")?.Value ?? "")); Assert.Equal(upper, ValidationTestFormula.Body(rule.Element(s + "formula2")?.Value ?? ""));
            Assert.Equal("999999", Assert.Single(sheet.Descendants(s + "v")).Value);
        });
    }

    [Fact]
    public async Task PreviouslyExcludedLiteralTimeComparisonIsNowNative()
    {
        using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule(
            "of:cell-content-is-time() and cell-content() < 1", "", ""),
            "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal("time", (string?)rule.Attribute("type")); Assert.Equal("lessThan", (string?)rule.Attribute("operator"));
            Assert.Equal("1", ValidationTestFormula.Body(rule.Element(s + "formula1")?.Value ?? ""));
        });
    }

    [Theory]
    [InlineData("date", "61.25")]
    [InlineData("time", ".25")]
    public async Task ComparisonTokenSpacingDoesNotChangeNativeRules(string kind, string bound)
    {
        foreach (var op in new[] { "<", ">", "<=", ">=", "=", "!=" })
        {
            byte[]? baseline = null;
            foreach (var spacing in new[] { "", " " })
            {
                using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule(
                    "of:cell-content-is-" + kind + "() and cell-content()" + spacing + op + spacing + bound, "", ""),
                    "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
                using var output = await SpreadsheetFormulaTests.Convert(input);
                if (baseline is null) { baseline = output.ToArray(); }
                else { Assert.Equal(baseline, output.ToArray()); }
            }
        }
    }

    [Theory]
    [InlineData("cell-content-is-date() and cell-content() = 59")]
    [InlineData("cell-content-is-date() and cell-content() = 60")]
    [InlineData("cell-content-is-date() and cell-content() >= 60.999")]
    [InlineData("cell-content-is-date() and cell-content-is-between(61,60)")]
    [InlineData("cell-content-is-date() and cell-content-is-not-between(60,61)")]
    [InlineData("cell-content-is-date() and cell-content() >= TODAY()+[.B1:.B2]")]
    [InlineData("cell-content-is-time() and cell-content() < \"12:00\"")]
    [InlineData("cell-content-is-date() andcell-content() = 61")]
    public async Task UnqualifiedEpochsAndExpressionOperandsRequireDiagnosedLoss(string condition)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("of:" + condition, "", ""),
                "<table:table-row>" + SpreadsheetValidationTests.Cell + "</table:table-row>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var task = SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => task)).Failure); }
            else
            {
                await task; Assert.Equal(2, sink.Diagnostics.Count); Assert.Equal("A1", sink.Diagnostics[1].Cell);
                output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "dataValidation"));
            }
            Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
        }
    }

    [Theory]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    public async Task MixedAxisTimeIntervalsUseHiddenWholeAxisOwners(bool calc, bool date1904, bool authoredBase,
        bool farther)
    {
        var column = Rule("Column", "time", farther ? "-is-between([.$B2],[.C6])" : "-is-between([.$A3],[.C5])", "false",
            authoredBase ? "$Entry.$D$4" : "$Entry.$E$4");
        var shared = Rule("Shared", "time", farther ? "-is-between([.$B4],[.C8])" : "-is-between([.$A5],[.C7])", "false",
            authoredBase ? "$Entry.$D$6" : "$Entry.$E$6");
        var row = Rule("Row", "time", farther ? "-is-between([.A10],[.C$15])" : "-is-between([.B11],[.C$13])", "true",
            authoredBase ? "$Entry.$D$12" : "$Entry.$E$12");
        var control = Rule("Control", "time", "-is-not-between([.$A6],[.C8])", "false", "$Entry.$D$7");
        var rows = string.Concat(Enumerable.Repeat("<table:table-row/>", 3)) + BoundCell("Column", false)
            + "<table:table-row/>" + BoundCell("Shared", false) + BoundCell("Control", false)
            + string.Concat(Enumerable.Repeat("<table:table-row/>", 4)) + BoundCell("Row", false);
        var calendar = date1904
            ? "<table:calculation-settings><table:null-date table:date-value=\"1904-01-01\"/></table:calculation-settings>"
            : "";
        using var source = SpreadsheetStyleTests.Package("", "", calendar +
            $"<table:content-validations>{column}{shared}{row}{control}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        var generator = calc ? "LibreOffice/26.8.2.2" : "Independent";
        using var input = MetadataTestPackages.WithMetadata(source, $"<meta:generator>{generator}</meta:generator>");
        var tracked = calc && !date1904 && authoredBase;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (tracked)
        {
            using var refused = new MemoryStream(); using var strictBudget = new TrackingBudget(32 * 1024 * 1024);
            var errors = new SpreadsheetConversionTests.DiagnosticSink();
            var exception = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                input, refused, new(UnsupportedContentHandling.Strict), strictBudget, errors, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, exception.Failure);
            Assert.Equal("D4", Assert.Single(errors.Diagnostics).Cell);
            Assert.Equal(0, strictBudget.Current);
            input.Position = 0;
        }
        await SpreadsheetConverter.ConvertAsync(input, output,
            new(tracked ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict),
            budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(tracked ? ["D4", "D6", "D12"] : Array.Empty<string>(), sink.Diagnostics.Select(item => item.Cell));
        Assert.All(sink.Diagnostics, item => Assert.Contains("have not been qualified", item.Message, StringComparison.Ordinal));
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        {
            var ns = SpreadsheetPrintTests.S;
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
            Assert.Equal(["D4", "D6", "D7", "D12"], rules.Select(rule => (string?)rule.Attribute("sqref")));
            Assert.Equal("notBetween", (string?)rules[2].Attribute("operator"));
            Assert.DoesNotContain("_OdsOox.TimeAxis", rules[2].ToString(), StringComparison.Ordinal);
            var names = book.Descendants(ns + "definedName").ToArray();
            if (tracked)
            {
                Assert.Equal(["_OdsOox.TimeAxisColumn", "_OdsOox.TimeAxisRow"], names.Select(name => (string?)name.Attribute("name")));
                Assert.Equal(farther ? ["'Entry'!$B:$B", "'Entry'!$15:$15"] : ["'Entry'!$A:$A", "'Entry'!$13:$13"],
                    names.Select(name => name.Value));
                Assert.All(names, name => Assert.Equal("1", (string?)name.Attribute("hidden")));
                Assert.Equal(rules[0].Element(ns + "formula1")?.Value, rules[1].Element(ns + "formula1")?.Value);
                Assert.Contains("COLUMN(_OdsOox.TimeAxisColumn)", rules[0].Element(ns + "formula1")?.Value ?? "", StringComparison.Ordinal);
                Assert.Contains("ROW(_OdsOox.TimeAxisRow)", rules[3].Element(ns + "formula2")?.Value ?? "", StringComparison.Ordinal);
                Assert.Equal("1", (string?)rules[3].Attribute("allowBlank"));
            }
            else
            {
                Assert.Empty(names);
                Assert.Equal("0", (string?)rules[3].Attribute("allowBlank"));
            }
        }
    }

    [Theory]
    [InlineData("date", "true", "1")]
    [InlineData("time", "false", "0")]
    public async Task ZeroOffsetMixedAxesKeepDistinctBoundTypesAndOneTrackerPerOwnerAxis(string kind, string allow, string flag)
    {
        var row = Rule("Row", kind, "<[.D$1]", allow, "$Entry.$D$2");
        var column = Rule("Column", kind, ">=[.$A3]", allow, "$Entry.$D$3");
        var shared = Rule("Shared", kind, "<[.D$1]", allow, "$Entry.$D$4");
        var rows = "<table:table-row/>" + BoundCell("Row", false) + BoundCell("Column", false) + BoundCell("Shared", false);
        using var input = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{row}{column}{shared}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var owner = SpreadsheetPrintTests.Sheet(zip);
            var validations = owner.Descendants(ns + "dataValidation").ToArray();
            Assert.Equal(["D2", "D3", "D4"], validations.Select(node => (string?)node.Attribute("sqref")));
            Assert.All(validations, node =>
            {
                Assert.Equal(kind, (string?)node.Attribute("type"));
                Assert.Equal(flag, (string?)node.Attribute("allowBlank"));
                Assert.Null(node.Element(ns + "formula2"));
            });
            Assert.Equal(["lessThan", "greaterThanOrEqual", "lessThan"], validations.Select(node => (string?)node.Attribute("operator")));
            var rowBound = "INDEX($A$1:$XFD$1048576,INDIRECT(\"_OdsOoxTemporal!$A$1\"),COLUMN())";
            var columnBound = "INDEX($A$1:$XFD$1048576,ROW(),INDIRECT(\"_OdsOoxTemporal!$A$2\"))";
            const string caller = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            var blankRow = allow == "true" ? "1" : "NA()";
            var blankColumn = allow == "true" ? "0" : "NA()";
            var rowFormula = $"IF(ISBLANK({caller}),{blankRow},IF(ISTEXT({rowBound}),{caller},IFERROR({rowBound},0)))";
            var columnFormula = $"IF(ISBLANK({caller}),{blankColumn},IFERROR({columnBound},0))";
            Assert.Equal([rowFormula, columnFormula, rowFormula], validations.Select(node => node.Element(ns + "formula1")?.Value));
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var helper = book.Descendants(ns + "sheet").Last();
            Assert.Equal("_OdsOoxTemporal", (string?)helper.Attribute("name"));
            Assert.Equal("veryHidden", (string?)helper.Attribute("state"));
            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal(["A1", "A2"], cells.Select(node => (string?)node.Attribute("r")));
            Assert.Equal(["ROW('Entry'!$A$1)", "COLUMN('Entry'!$A$1)"], cells.Select(node => node.Element(ns + "f")?.Value));
            Assert.Equal(["1", "1"], cells.Select(node => node.Element(ns + "v")?.Value));
        });
    }

    [Theory]
    [InlineData("date", "true", "1")]
    [InlineData("date", "false", "0")]
    [InlineData("time", "true", "1")]
    [InlineData("time", "false", "0")]
    public async Task MirroredZeroOffsetComparisonsShareAxesWithTheOriginalOperators(string kind, string allow, string flag)
    {
        var row = Rule("Row", kind, ">=[.D$1]", allow, "$Entry.$D$2");
        var column = Rule("Column", kind, "<[.$A3]", allow, "$Entry.$D$3");
        var sharedRow = Rule("SharedRow", kind, "<[.D$1]", allow, "$Entry.$D$4");
        var sharedColumn = Rule("SharedColumn", kind, ">=[.$A5]", allow, "$Entry.$D$5");
        var rows = "<table:table-row/>" + BoundCell("Row", false) + BoundCell("Column", false)
            + BoundCell("SharedRow", false) + BoundCell("SharedColumn", false);
        using var input = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{row}{column}{sharedRow}{sharedColumn}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var validations = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
            Assert.Equal(["D2", "D3", "D4", "D5"], validations.Select(node => (string?)node.Attribute("sqref")));
            Assert.All(validations, node =>
            {
                Assert.Equal(kind, (string?)node.Attribute("type"));
                Assert.Equal(flag, (string?)node.Attribute("allowBlank"));
                Assert.Null(node.Element(ns + "formula2"));
            });
            Assert.Equal(["greaterThanOrEqual", "lessThan", "lessThan", "greaterThanOrEqual"],
                validations.Select(node => (string?)node.Attribute("operator")));
            var rowBound = """INDEX($A$1:$XFD$1048576,INDIRECT("_OdsOoxTemporal!$A$1"),COLUMN())""";
            var columnBound = """INDEX($A$1:$XFD$1048576,ROW(),INDIRECT("_OdsOoxTemporal!$A$2"))""";
            const string caller = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            var lessBlank = allow == "true" ? "1" : "NA()";
            var greaterBlank = allow == "true" ? "0" : "NA()";
            Assert.Equal(
                [
                    $"IF(ISBLANK({caller}),{greaterBlank},IFERROR({rowBound},0))",
                    $"IF(ISBLANK({caller}),{lessBlank},IF(ISTEXT({columnBound}),{caller},IFERROR({columnBound},0)))",
                    $"IF(ISBLANK({caller}),{lessBlank},IF(ISTEXT({rowBound}),{caller},IFERROR({rowBound},0)))",
                    $"IF(ISBLANK({caller}),{greaterBlank},IFERROR({columnBound},0))"
                ], validations.Select(node => node.Element(ns + "formula1")?.Value));
            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal(["A1", "A2"], cells.Select(node => (string?)node.Attribute("r")));
            Assert.Equal(["ROW('Entry'!$A$1)", "COLUMN('Entry'!$A$1)"], cells.Select(node => node.Element(ns + "f")?.Value));
            Assert.Equal(["1", "1"], cells.Select(node => node.Element(ns + "v")?.Value));
        });
    }

    [Fact]
    public async Task TemporalTrackerDoesNotCaptureAuthoredWorksheetNamesOrDanglingReferences()
    {
        var rules = "<table:content-validations>" + Rule("Mixed", "time", "<[.D$1]", "false", "$Entry.$D$2") + "</table:content-validations>";
        const string witnesses = """
            <table:table-row>
              <table:table-cell table:formula="of:=IFERROR([$_OdsOoxTemporal2.$A$1];-77)" office:value-type="float" office:value="-77"/>
              <table:table-cell office:value-type="string"><text:p><text:a xmlns:xlink="http://www.w3.org/1999/xlink" xlink:type="simple" xlink:href="#%5FOdsOoxTemporal3.A1">Dangling</text:a></text:p></table:table-cell>
            </table:table-row>
            """;
        const string authored = "<table:table table:name=\"_oDSooXTEMPORAL\"><table:table-row><table:table-cell/></table:table-row></table:table>";
        using var input = SpreadsheetStyleTests.Package("", "", rules + SpreadsheetValidationTests.Table(witnesses + BoundCell("Mixed", false)) + authored);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.Equal(["Entry", "_oDSooXTEMPORAL", "_OdsOoxTemporal4"], book.Descendants(ns + "sheet").Select(node => (string?)node.Attribute("name")));
            var owner = SpreadsheetPrintTests.Sheet(zip);
            Assert.Equal("'_OdsOoxTemporal3'!A1", (string?)Assert.Single(owner.Descendants(ns + "hyperlink")).Attribute("location"));
            Assert.Contains("\"_OdsOoxTemporal4!$A$1\"", Assert.Single(owner.Descendants(ns + "formula1")).Value);
        });
    }

    [Theory]
    [InlineData("<[.C$1]", "$Entry.$D$1", "D1")]
    [InlineData(">=[.$A2]", "$Entry.$D$1", "D1")]
    [InlineData(">=[.C$2]", "$Entry.$D$1", "D1")]
    [InlineData("<[.$A2]", "$Entry.$D$1", "D1")]
    [InlineData("<[.D$2]", "$Entry.$D$1", "D1:E1")]
    public async Task UnqualifiedTemporalGeometryKeepsTheExistingNativeRule(string condition, string basis, string area)
    {
        var rule = Rule("Mixed", "time", condition, "true", basis);
        var cells = BoundCell("Mixed", area == "D1:E1");
        using var input = SpreadsheetStyleTests.Package("", "",
            "<table:content-validations>" + rule + "</table:content-validations>" + SpreadsheetValidationTests.Table(cells));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(area, (string?)native.Attribute("sqref"));
            Assert.Equal("0", (string?)native.Attribute("allowBlank"));
            Assert.StartsWith("IF(ISBLANK(D1),", native.Element(ns + "formula1")?.Value ?? "");
            Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
        });
    }

    [Fact]
    public async Task MixedAxisTrackersBelongToTheirAuthoredWorksheet()
    {
        var entry = Rule("Entry", "time", "<[.D$1]", "false", "$Entry.$D$2");
        var peer = Rule("Peer", "time", "<[.D$1]", "false", "$Peer.$D$2");
        var entrySheet = SpreadsheetValidationTests.Table("<table:table-row/>" + BoundCell("Entry", false));
        var peerSheet = SpreadsheetValidationTests.Table("<table:table-row/>" + BoundCell("Peer", false) + BoundCell("Entry", false))
            .Replace("table:name=\"Entry\"", "table:name=\"Peer\"", StringComparison.Ordinal);
        using var input = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{entry}{peer}</table:content-validations>" + entrySheet + peerSheet);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var owner = SpreadsheetPrintTests.Sheet(zip);
            var second = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            Assert.Contains("\"_OdsOoxTemporal!$A$1\"", Assert.Single(owner.Descendants(ns + "formula1")).Value);
            var bounds = second.Descendants(ns + "formula1").Select(node => node.Value).ToArray();
            Assert.Contains("\"_OdsOoxTemporal!$A$2\"", bounds[0]);
            Assert.StartsWith("IF(ISBLANK(D3),NA(),", bounds[1]);
            var helper = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet3.xml");
            Assert.Equal(["ROW('Entry'!$A$1)", "ROW('Peer'!$A$1)"], helper.Descendants(ns + "f").Select(node => node.Value));
        });
    }

    [Theory]
    [InlineData("time", ">", "greaterThan", ".D$2", true, true, "-1", "ROW('Entry'!$A$2)")]
    [InlineData("date", ">", "greaterThan", ".$B4", false, true, "NA()", "COLUMN('Entry'!$B$1)")]
    [InlineData("time", ">", "greaterThan", ".D$2", false, false, "NA()", "")]
    [InlineData("date", "<=", "lessThanOrEqual", ".$B4", true, true, "0", "")]
    public async Task CalcStrictLowerBoundTracksQualifiedSingleAxes(string kind, string symbol, string operation,
        string sourceRef, bool allowEmpty, bool calcProducer, string blankBound, string trackerFormula)
    {
        var rule = Rule("Interval", kind, symbol + $"[{sourceRef}]", allowEmpty ? "true" : "false", "Entry.D4");
        var rows = "<table:table-row table:number-rows-repeated=\"3\"/>" + BoundCell("Interval", false);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{rule}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(kind, (string?)target.Attribute("type"));
            Assert.Equal(operation, (string?)target.Attribute("operator"));
            var formula = Assert.Single(target.Elements(ns + "formula1")).Value;
            if (trackerFormula.Length == 0)
            {
                Assert.DoesNotContain("_OdsOoxTemporal", formula);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }

            Assert.Equal(allowEmpty ? "1" : "0", (string?)target.Attribute("allowBlank"));
            const string caller = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            Assert.StartsWith($"IF(ISBLANK({caller}),{blankBound},IF(ISTEXT(", formula);
            Assert.Contains($",{caller},IFERROR(INDEX(", formula);
            Assert.InRange(formula.Length + 1, 1, 255);
            var helper = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            Assert.Equal(trackerFormula, Assert.Single(helper.Descendants(ns + "f")).Value);
        });
    }

    [Theory]
    [InlineData("time", "=", "equal", ".D$2", true, true, "0", "ROW('Entry'!$A$2)")]
    [InlineData("date", "=", "equal", ".$B4", false, true, "NA()", "COLUMN('Entry'!$B$1)")]
    [InlineData("time", "!=", "notEqual", ".D$2", false, true, "NA()", "ROW('Entry'!$A$2)")]
    [InlineData("date", "!=", "notEqual", ".$B4", true, true, "1", "COLUMN('Entry'!$B$1)")]
    [InlineData("time", "!=", "notEqual", ".D$2", true, false, "1", "")]
    [InlineData("date", "=", "equal", ".C$2", false, true, "NA()", "")]
    public async Task CalcMixedAxisTemporalEqualityKeepsNativeTypeAndTracksTheFixedAxis(string kind,
        string symbol, string operation, string sourceRef, bool allowEmpty, bool calcProducer,
        string blankBound, string trackerFormula)
    {
        var rule = Rule("Comparison", kind, symbol + $"[{sourceRef}]", allowEmpty ? "true" : "false", "Entry.D4");
        var rows = """<table:table-row table:number-rows-repeated="3"/>""" + BoundCell("Comparison", false);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{rule}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(kind, (string?)target.Attribute("type"));
            Assert.Equal(operation, (string?)target.Attribute("operator"));
            var formula = Assert.Single(target.Elements(ns + "formula1")).Value;
            if (trackerFormula.Length == 0)
            {
                Assert.Equal("0", (string?)target.Attribute("allowBlank"));
                Assert.DoesNotContain("_OdsOoxTemporal", formula);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }

            Assert.Equal(allowEmpty ? "1" : "0", (string?)target.Attribute("allowBlank"));
            const string caller = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            const string axis = """INDIRECT("_OdsOoxTemporal!$A$1")""";
            var position = trackerFormula.StartsWith("ROW(", StringComparison.Ordinal)
                ? $"{axis},COLUMN()" : $"ROW(),{axis}";
            var bound = $"INDEX($A$1:$XFD$1048576,{position})";
            Assert.Equal($"IF(ISBLANK({caller}),{blankBound},IF(ISTEXT({bound}),--({caller}=0),IFERROR({bound},0)))", formula);
            Assert.InRange(formula.Length, 1, 255);
            var helper = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
            Assert.Equal(trackerFormula, Assert.Single(helper.Descendants(ns + "f")).Value);
        });
    }

    [Fact]
    public async Task GroupedRelativeTimeIntervalUsesHiddenLiveAddressesOnTheExistingTrackerSheet()
    {
        var interval = Rule("Interval", "time", "-is-between([.A2],[.G6])", "false", "$Entry.$D$4");
        var fixedAxis = Rule("Fixed", "time", "<[.D$1]", "true", "$Entry.$D$6");
        var rows = "<table:table-row table:number-rows-repeated=\"3\"/>"
            + BoundCell("Interval", true) + BoundCell("Interval", true) + BoundCell("Fixed", false);
        using var input = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}{fixedAxis}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
            Assert.Equal(["D4:E5", "D6"], rules.Select(rule => (string?)rule.Attribute("sqref")));
            Assert.Equal("0", (string?)rules[0].Attribute("allowBlank"));
            Assert.Equal("between", (string?)rules[0].Attribute("operator"));
            const string x = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            const string lower = "INDIRECT(_OdsOox.T00001,0)";
            const string upper = "INDIRECT(_OdsOox.T00002,0)";
            var gate = $"IF(ISTEXT({lower})+ISTEXT({upper}),--({x}=0),";
            var operands = $"(IFERROR(0+{lower},0),IFERROR(0+{upper},0)))";
            var formula = Assert.Single(rules[0].Elements(ns + "formula1")).Value;
            Assert.Equal($"IF(ISBLANK({x}),NA(),{gate}MIN{operands})", formula);
            Assert.Equal(255, formula.Length + 1);
            Assert.Equal(gate + "MAX" + operands, Assert.Single(rules[0].Elements(ns + "formula2")).Value);
            Assert.Contains("\"_OdsOoxTemporal!$A$1\"", Assert.Single(rules[1].Elements(ns + "formula1")).Value);

            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var sheets = book.Descendants(ns + "sheet").ToArray();
            Assert.Equal(["Entry", "_OdsOoxTemporal"], sheets.Select(sheet => (string?)sheet.Attribute("name")));
            Assert.Equal("veryHidden", (string?)sheets[1].Attribute("state"));
            var aliases = book.Descendants(ns + "definedName").ToArray();
            Assert.Equal(["_OdsOox.T00001", "_OdsOox.T00002"], aliases.Select(alias => (string?)alias.Attribute("name")));
            Assert.Equal(["'_OdsOoxTemporal'!$C$1", "'_OdsOoxTemporal'!$C$2"], aliases.Select(alias => alias.Value));
            Assert.All(aliases, alias => { Assert.Equal("1", (string?)alias.Attribute("hidden")); Assert.Null(alias.Attribute("localSheetId")); });

            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal(["A1", "C1", "C2"], cells.Select(cell => (string?)cell.Attribute("r")));
            Assert.Equal([null, "str", "str"], cells.Select(cell => (string?)cell.Attribute("t")));
            Assert.Equal(["1", "R[-2]C[-3]", "R[2]C[3]"], cells.Select(cell => cell.Element(ns + "v")?.Value));
            Assert.Equal("\"R[\"&(ROW('Entry'!$A$2)-ROW('Entry'!$D$4))&\"]C[\"&(COLUMN('Entry'!$A$2)-COLUMN('Entry'!$D$4))&\"]\"",
                cells[1].Element(ns + "f")?.Value);
            Assert.Equal("\"R[\"&(ROW('Entry'!$G$6)-ROW('Entry'!$D$4))&\"]C[\"&(COLUMN('Entry'!$G$6)-COLUMN('Entry'!$D$4))&\"]\"",
                cells[2].Element(ns + "f")?.Value);
        });
    }

    [Theory]
    [InlineData("-is-between([.A2],[.G6])", "true", "$Entry.$E$4", true)]
    [InlineData("-is-between([.A2],[.G6])", "true", "$Entry.$D$4", false)]
    [InlineData("-is-not-between([.A2],[.G6])", "false", "$Entry.$D$4", true)]
    [InlineData("-is-between([.A$2],[.G6])", "true", "$Entry.$D$4", true)]
    public async Task UnqualifiedGroupedTimeIntervalsDoNotReserveTrackerStorage(string condition, string allow, string basis, bool multipleRows)
    {
        var interval = Rule("Interval", "time", condition, allow, basis);
        var rows = "<table:table-row table:number-rows-repeated=\"3\"/>" + BoundCell("Interval", true);
        if (multipleRows) { rows += BoundCell("Interval", true); }
        using var input = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.StartsWith("IF(ISBLANK(D4),", Assert.Single(rule.Elements(ns + "formula1")).Value);
            Assert.Empty(SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(ns + "definedName"));
            Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
        });
    }

    [Theory]
    [InlineData("date", ".A2", ".G6", true, true)]
    [InlineData("time", ".A2", ".G6", true, true)]
    [InlineData("date", ".A2", ".G6", false, false)]
    [InlineData("time", ".A2", ".G6", false, false)]
    [InlineData("date", ".G6", ".A2", true, true)]
    [InlineData("time", ".G6", ".A2", true, true)]
    [InlineData("date", ".G6", ".A2", false, false)]
    [InlineData("date", ".G5", ".A2", true, true)]
    [InlineData("date", ".A2", ".G5", true, true)]
    [InlineData("date", ".E5", ".A2", true, false)]
    [InlineData("time", ".E6", ".A2", true, true)]
    [InlineData("time", ".A2", ".E6", true, true)]
    [InlineData("time", ".E6", ".C3", true, false)]
    public async Task BlankDeniedOutsideDiagonalCalcIntervalsKeepBothBoundsLive(string type, string firstBound,
        string secondBound, bool calcProducer, bool tracked)
    {
        var interval = Rule("Interval", type, $"-is-not-between([{firstBound}],[{secondBound}])", "false", "Entry.D4");
        var rows = "<table:table-row table:number-rows-repeated=\"3\"/>" + BoundCell("Interval", true) + BoundCell("Interval", true);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(type, (string?)target.Attribute("type"));
            Assert.Equal("notBetween", (string?)target.Attribute("operator"));
            Assert.Equal("D4:E5", (string?)target.Attribute("sqref"));
            Assert.Equal("0", (string?)target.Attribute("allowBlank"));
            var formulas = target.Elements().Select(f => f.Value).ToArray();
            if (!tracked)
            {
                Assert.StartsWith("IF(ISBLANK(D4),", formulas[0]);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }
            Assert.StartsWith("IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),NA(),", formulas[0]);
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[0]);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[1]);
            Assert.All(formulas, value => Assert.InRange(value.Length + 1, 1, 255));
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            var positiveBound = firstBound == ".A2" ? secondBound : firstBound;
            var expectedOffset = positiveBound switch
            {
                ".G5" => "R[1]C[3]",
                ".E6" => "R[2]C[1]",
                _ => "R[2]C[3]"
            };
            Assert.Equal(["R[-2]C[-3]", expectedOffset], helpers.Select(v => v.Value));
        });
    }

    [Theory]
    [InlineData("date", "between", true, ".G6", true, true)]
    [InlineData("time", "between", true, ".G6", true, true)]
    [InlineData("date", "between", false, ".G6", true, true)]
    [InlineData("time", "between", false, ".G6", true, true)]
    [InlineData("date", "not-between", true, ".G6", true, true)]
    [InlineData("time", "not-between", true, ".G6", true, true)]
    [InlineData("date", "between", true, ".G6", false, false)]
    [InlineData("time", "not-between", true, ".G6", false, false)]
    [InlineData("date", "between", true, ".E6", true, true)]
    [InlineData("date", "between", true, ".E5", true, false)]
    [InlineData("time", "between", false, ".G5", true, true)]
    public async Task ReversedDiagonalCalcIntervalsPreserveTheQualifiedBlankPolicy(string type, string operation,
        bool allow, string firstBound, bool calcProducer, bool tracked)
    {
        var interval = Rule("Interval", type, $"-is-{operation}([{firstBound}],[.A2])", allow ? "true" : "false", "Entry.D4");
        var rows = "<table:table-row table:number-rows-repeated=\"3\"/>" + BoundCell("Interval", true) + BoundCell("Interval", true);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(type, (string?)target.Attribute("type"));
            Assert.Equal(operation == "between" ? operation : "notBetween", (string?)target.Attribute("operator"));
            Assert.Equal("D4:E5", (string?)target.Attribute("sqref"));
            Assert.Equal(tracked && allow ? "1" : "0", (string?)target.Attribute("allowBlank"));
            var formulas = target.Elements().Select(f => f.Value).ToArray();
            if (!tracked)
            {
                Assert.StartsWith("IF(ISBLANK(D4),", formulas[0]);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }
            Assert.StartsWith("IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),", formulas[0]);
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[0]);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[1]);
            Assert.All(formulas, value => Assert.InRange(value.Length + 1, 1, 255));
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            var expectedOffset = firstBound switch
            {
                ".G5" => "R[1]C[3]",
                ".E6" => "R[2]C[1]",
                _ => "R[2]C[3]"
            };
            Assert.Equal(["R[-2]C[-3]", expectedOffset], helpers.Select(v => v.Value));
        });
    }

    [Theory]
    [InlineData("date", "between", true, ".G2", ".B6", true, "R[-2]C[3]", "R[2]C[-2]")]
    [InlineData("time", "not-between", true, ".B6", ".G2", true, "R[-2]C[3]", "R[2]C[-2]")]
    [InlineData("date", "not-between", false, ".B6", ".G2", true, "R[-2]C[3]", "R[2]C[-2]")]
    [InlineData("time", "between", false, ".G2", ".B6", true, "R[-2]C[3]", "R[2]C[-2]")]
    [InlineData("date", "between", false, ".B6", ".G3", true, "R[-1]C[3]", "R[2]C[-2]")]
    [InlineData("time", "not-between", false, ".G2", ".C6", true, "R[-2]C[3]", "R[2]C[-1]")]
    [InlineData("date", "between", true, ".B6", ".E3", true, "", "")]
    [InlineData("time", "not-between", false, ".G2", ".C5", true, "", "")]
    [InlineData("date", "between", true, ".XFD2", ".B6", true, "", "")]
    [InlineData("time", "between", true, ".G2", ".B6", false, "", "")]
    public async Task CrossedCornerCalcIntervalsKeepDisjointBoundsLive(string type, string operation, bool allow,
        string firstBound, string secondBound, bool calcProducer, string firstOffset, string secondOffset)
    {
        var interval = Rule("Interval", type, $"-is-{operation}([{firstBound}],[{secondBound}])", allow ? "true" : "false", "Entry.D4");
        var rows = "<table:table-row table:number-rows-repeated=\"3\"/>" + BoundCell("Interval", true) + BoundCell("Interval", true);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(type, (string?)target.Attribute("type"));
            Assert.Equal(operation == "between" ? operation : "notBetween", (string?)target.Attribute("operator"));
            Assert.Equal("D4:E5", (string?)target.Attribute("sqref"));
            var formulas = target.Elements().Select(f => f.Value).ToArray();
            Assert.Equal(firstOffset.Length != 0 && allow ? "1" : "0", (string?)target.Attribute("allowBlank"));
            if (firstOffset.Length == 0)
            {
                Assert.StartsWith("IF(ISBLANK(D4),", formulas[0]);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }
            Assert.StartsWith("IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),", formulas[0]);
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[0]);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[1]);
            Assert.All(formulas, value => Assert.InRange(value.Length + 1, 1, 255));
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal([firstOffset, secondOffset], helpers.Select(v => v.Value));
        });
    }

    [Theory]
    [InlineData("between", "true", ".D2", ".D3", true)]
    [InlineData("not-between", "false", ".D2", ".D3", true)]
    [InlineData("between", "false", ".D2", ".D3", false)]
    [InlineData("not-between", "true", ".D2", ".D3", false)]
    [InlineData("between", "true", ".D3", ".D2", false)]
    [InlineData("between", "true", ".D2", ".D10", false)]
    public async Task EarlierSameColumnTimeBoundsFollowTheQualifiedGroupedProfile(string operation, string allow,
        string lower, string upper, bool tracked)
    {
        var interval = Rule("Interval", "time", $"-is-{operation}([{lower}],[{upper}])", allow, "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>"
            + BoundCell("Interval", true) + BoundCell("Interval", true);
        using var input = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal("D6:E7", (string?)rule.Attribute("sqref"));
            Assert.Equal(tracked && allow == "true" ? "1" : "0", (string?)rule.Attribute("allowBlank"));
            var first = Assert.Single(rule.Elements(ns + "formula1")).Value;
            var second = Assert.Single(rule.Elements(ns + "formula2")).Value;
            if (!tracked)
            {
                Assert.StartsWith("IF(ISBLANK(D6),", first);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }
            Assert.StartsWith("IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),", first);
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", first);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", second);
            Assert.Equal(allow == "true" ? 252 : 249, first.Length + 1);
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(["R[-4]C[0]", "R[-3]C[0]"], helpers.Select(v => v.Value));
        });
    }

    [Theory]
    [InlineData("date", "between", false, true)]
    [InlineData("date", "not-between", true, true)]
    [InlineData("time", "between", false, true)]
    [InlineData("time", "not-between", true, true)]
    [InlineData("date", "between", false, false)]
    [InlineData("date", "not-between", true, false)]
    [InlineData("time", "between", false, false)]
    [InlineData("time", "not-between", true, false)]
    public async Task EarlierSameColumnCalcBoundsSupportBothGroupedBlankPolicies(string type, string operation,
        bool allow, bool calcProducer)
    {
        var interval = Rule("Interval", type, $"-is-{operation}([.D2],[.D3])", allow ? "true" : "false", "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Interval", true) + BoundCell("Interval", true);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(type, (string?)target.Attribute("type"));
            Assert.Equal("D6:E7", (string?)target.Attribute("sqref"));
            var formulas = target.Elements().Select(f => f.Value).ToArray();
            Assert.Equal(calcProducer && allow ? "1" : "0", (string?)target.Attribute("allowBlank"));
            if (!calcProducer)
            {
                Assert.StartsWith("IF(ISBLANK(D6),", formulas[0]);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }
            Assert.All(formulas, value => Assert.InRange(value.Length + 1, 1, 255));
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[0]);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[1]);
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(["R[-4]C[0]", "R[-3]C[0]"], helpers.Select(v => v.Value));
        });
    }

    [Theory]
    [InlineData("date", "between", true, true, true, ".D9", ".D12", true)]
    [InlineData("date", "not-between", false, false, true, ".D9", ".D12", true)]
    [InlineData("time", "between", true, false, true, ".D9", ".D12", true)]
    [InlineData("time", "not-between", false, true, true, ".D9", ".D12", true)]
    [InlineData("date", "between", false, true, true, ".D9", ".D12", true)]
    [InlineData("date", "not-between", true, true, true, ".D9", ".D12", true)]
    [InlineData("time", "between", false, true, true, ".D9", ".D12", true)]
    [InlineData("time", "not-between", true, true, true, ".D9", ".D12", true)]
    [InlineData("time", "between", true, true, false, ".D9", ".D12", false)]
    [InlineData("date", "between", true, true, true, ".D7", ".D12", false)]
    [InlineData("time", "between", true, true, true, ".D12", ".D9", false)]
    public async Task LaterSameColumnBoundsFollowQualifiedCalcGroups(string type, string operation, bool allow,
        bool wide, bool calcProducer, string firstBound, string secondBound, bool tracked)
    {
        var interval = Rule("Interval", type, $"-is-{operation}([{firstBound}],[{secondBound}])",
            allow ? "true" : "false", "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Interval", wide) + BoundCell("Interval", wide);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(type, (string?)target.Attribute("type"));
            Assert.Equal(wide ? "D6:E7" : "D6:D7", (string?)target.Attribute("sqref"));
            var formulas = target.Elements().Select(f => f.Value).ToArray();
            if (!tracked)
            {
                Assert.StartsWith("IF(ISBLANK(D6),", formulas[0]);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }
            Assert.Equal(allow ? "1" : "0", (string?)target.Attribute("allowBlank"));
            Assert.All(formulas, value => Assert.InRange(value.Length + 1, 1, 255));
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[0]);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[1]);
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(["R[3]C[0]", "R[6]C[0]"], helpers.Select(v => v.Value));
        });
    }

    [Theory]
    [InlineData("between", "true", false)]
    [InlineData("not-between", "false", true)]
    public async Task EarlierSameColumnDateBoundsTrackTheUnroundedSerials(string operation, string allow, bool reversed)
    {
        var interval = Rule("Interval", "date", $"-is-{operation}([.D2],[.D3])", allow, "Entry.D6");
        var firstDate = reversed ? "2024-01-03T06:00:00" : "2024-01-01T18:00:00";
        var secondDate = reversed ? "2024-01-01T18:00:00" : "2024-01-03T06:00:00";
        string BoundsRow(string date) => "<table:table-row><table:table-cell table:number-columns-repeated=\"3\"/>"
            + $"<table:table-cell office:value-type=\"date\" office:date-value=\"{date}\"/></table:table-row>";
        var rows = "<table:table-row/>" + BoundsRow(firstDate) + BoundsRow(secondDate)
            + "<table:table-row table:number-rows-repeated=\"2\"/>" + BoundCell("Interval", true) + BoundCell("Interval", true);
        using var input = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var sheet = SpreadsheetPrintTests.Sheet(zip);
            var rule = Assert.Single(sheet.Descendants(ns + "dataValidation"));
            Assert.Equal("date", (string?)rule.Attribute("type"));
            Assert.Equal("D6:E7", (string?)rule.Attribute("sqref"));
            Assert.Equal(reversed ? "notBetween" : "between", (string?)rule.Attribute("operator"));
            Assert.Equal(reversed ? "0" : "1", (string?)rule.Attribute("allowBlank"));
            Assert.Equal(reversed ? new[] { "45294.25", "45292.75" } : new[] { "45292.75", "45294.25" },
                sheet.Descendants(ns + "v").Select(v => v.Value));
            const string x = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            const string l = "INDIRECT(_OdsOox.T00001,0)";
            const string u = "INDIRECT(_OdsOox.T00002,0)";
            var text = reversed ? x : $"--({x}=0)";
            var condition = $"IF(ISTEXT({l})+ISTEXT({u}),{text},";
            var operands = $"(IFERROR(0+{l},0),IFERROR(0+{u},0)))";
            Assert.Equal($"IF(ISBLANK({x}),{(reversed ? "NA()" : "0")},{condition}MIN{operands})", rule.Element(ns + "formula1")?.Value);
            var upper = condition + "MAX" + operands;
            Assert.Equal(reversed ? upper : $"IF(ISBLANK({x}),0,{upper})", rule.Element(ns + "formula2")?.Value);
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(["R[-4]C[0]", "R[-3]C[0]"], helpers.Select(v => v.Value));
        });
    }

    [Theory]
    [InlineData("between", "true", ".A4", ".G8", true, "R[-2]C[-3]", "R[2]C[3]", 252, 252)]
    [InlineData("between", "false", ".A4", ".G8", true, "R[-2]C[-3]", "R[2]C[3]", 255, 201)]
    [InlineData("not-between", "true", ".A4", ".G8", true, "R[-2]C[-3]", "R[2]C[3]", 246, 246)]
    [InlineData("between", "true", ".A6", ".G6", false, "R[0]C[-3]", "R[0]C[3]", 252, 252)]
    public async Task DateIntervalTrackersFollowQualifiedRowsAndColumns(string operation, string blanks, string lower,
        string upper, bool multiRow, string lowerOffset, string upperOffset, int lowerLength, int upperLength)
    {
        var rule = Rule("Interval", "date", $"-is-{operation}([{lower}],[{upper}])", blanks, "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Interval", true);
        if (multiRow) { rows += BoundCell("Interval", true); }
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{rule}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal("date", (string?)target.Attribute("type"));
            Assert.Equal(operation == "between" ? "between" : "notBetween", (string?)target.Attribute("operator"));
            Assert.Equal(blanks == "true" ? "1" : "0", (string?)target.Attribute("allowBlank"));
            Assert.Equal(multiRow ? "D6:E7" : "D6:E6", (string?)target.Attribute("sqref"));
            var formulas = target.Elements().Select(f => f.Value).ToArray();
            Assert.Equal([lowerLength, upperLength], formulas.Select(f => f.Length + 1));
            Assert.All(formulas, value =>
            {
                Assert.Contains("INDIRECT(_OdsOox.T00001,0)", value);
                Assert.Contains("INDIRECT(_OdsOox.T00002,0)", value);
            });
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal([lowerOffset, upperOffset], helpers.Select(c => c.Element(ns + "v")?.Value));
            Assert.Contains($"ROW('Entry'!${lower[1]}${lower[2..]})", helpers[0].Element(ns + "f")?.Value);
            Assert.Contains($"COLUMN('Entry'!${upper[1]}${upper[2..]})", helpers[1].Element(ns + "f")?.Value);
        });
    }

    [Theory]
    [InlineData(true, true, false, "D6:E6", true)]
    [InlineData(true, true, true, "D6:E7", true)]
    [InlineData(true, false, true, "D6:D7", false)]
    [InlineData(false, true, false, "D6:E6", false)]
    public async Task BlankDeniedSameRowDateBoundsTrackQualifiedCalcGroups(bool calcProducer, bool multiColumn,
        bool multiRow, string range, bool tracked)
    {
        var rule = Rule("Interval", "date", "-is-between([.B6],[.H6])", "false", "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Interval", multiColumn);
        if (multiRow) { rows += BoundCell("Interval", multiColumn); }
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{rule}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(range, (string?)target.Attribute("sqref"));
            Assert.Equal("date", (string?)target.Attribute("type"));
            Assert.Equal("between", (string?)target.Attribute("operator"));
            Assert.Equal("0", (string?)target.Attribute("allowBlank"));
            var lowerFormula = Assert.Single(target.Elements(ns + "formula1")).Value;
            if (!tracked)
            {
                Assert.StartsWith("IF(ISBLANK(D6),NA(),", lowerFormula);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }

            var upperFormula = Assert.Single(target.Elements(ns + "formula2")).Value;
            Assert.StartsWith("IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),NA(),", lowerFormula);
            Assert.Equal(255, lowerFormula.Length + 1);
            Assert.Equal(201, upperFormula.Length + 1);
            Assert.All(new[] { lowerFormula, upperFormula }, formula =>
            {
                Assert.Contains("INDIRECT(_OdsOox.T00001,0)", formula);
                Assert.Contains("INDIRECT(_OdsOox.T00002,0)", formula);
            });
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal(["R[0]C[-2]", "R[0]C[4]"], helpers.Select(q => q.Element(ns + "v")?.Value));
            Assert.Contains("COLUMN('Entry'!$B$6)-COLUMN('Entry'!$D$6)", helpers[0].Element(ns + "f")?.Value);
            Assert.Contains("COLUMN('Entry'!$H$6)-COLUMN('Entry'!$D$6)", helpers[1].Element(ns + "f")?.Value);
        });
    }

    [Fact]
    public async Task SameRowTimeAndDateRulesTrackTheirOwnAdjacentBounds()
    {
        var time = Rule("Time", "time", "-is-between([.B6],[.H6])", "true", "Entry.D6");
        var date = Rule("Date", "date", "-is-between([.A7],[.G7])", "true", "Entry.D7");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Time", true) + BoundCell("Date", true);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{time}{date}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
            Assert.Equal(["D6:E6", "D7:E7"], rules.Select(r => (string?)r.Attribute("sqref")));
            Assert.Equal(["time", "date"], rules.Select(r => (string?)r.Attribute("type")));
            Assert.All(rules, r => Assert.Equal("1", (string?)r.Attribute("allowBlank")));
            foreach (var bound in rules[0].Elements())
            {
                Assert.Equal(252, bound.Value.Length + 1);
                Assert.Contains("INDIRECT(_OdsOox.T00001,0)", bound.Value);
                Assert.Contains("INDIRECT(_OdsOox.T00002,0)", bound.Value);
                Assert.DoesNotContain("_OdsOox.T00003", bound.Value);
            }
            Assert.Contains("INDIRECT(_OdsOox.T00003,0)", rules[1].Value);
            Assert.Contains("INDIRECT(_OdsOox.T00004,0)", rules[1].Value);
            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal(["R[0]C[-2]", "R[0]C[4]", "R[0]C[-3]", "R[0]C[3]"], cells.Select(c => c.Element(ns + "v")?.Value));
            Assert.Contains("COLUMN('Entry'!$B$6)-COLUMN('Entry'!$D$6)", cells[0].Element(ns + "f")?.Value);
            Assert.Contains("COLUMN('Entry'!$H$6)-COLUMN('Entry'!$D$6)", cells[1].Element(ns + "f")?.Value);
        });
    }

    [Fact]
    public async Task SameRowTimeBoundsTrackOneRectangleAcrossTwoRows()
    {
        var time = Rule("Time", "time", "-is-between([.B6],[.H6])", "true", "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Time", true) + BoundCell("Time", true);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{time}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal("D6:E7", (string?)rule.Attribute("sqref"));
            Assert.Equal("time", (string?)rule.Attribute("type"));
            Assert.Equal("between", (string?)rule.Attribute("operator"));
            Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
            const string x = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            const string l = "INDIRECT(_OdsOox.T00001,0)";
            const string u = "INDIRECT(_OdsOox.T00002,0)";
            var conditional = $"IF(ISTEXT({l})+ISTEXT({u}),--({x}=0),";
            var endpoints = $"(IFERROR(0+{l},0),IFERROR(0+{u},0))))";
            Assert.Equal($"IF(ISBLANK({x}),0,{conditional}MIN{endpoints}", rule.Element(ns + "formula1")?.Value);
            Assert.Equal($"IF(ISBLANK({x}),0,{conditional}MAX{endpoints}", rule.Element(ns + "formula2")?.Value);
            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal(["R[0]C[-2]", "R[0]C[4]"], cells.Select(c => c.Element(ns + "v")?.Value));
            Assert.Contains("COLUMN('Entry'!$B$6)-COLUMN('Entry'!$D$6)", cells[0].Element(ns + "f")?.Value);
            Assert.Contains("COLUMN('Entry'!$H$6)-COLUMN('Entry'!$D$6)", cells[1].Element(ns + "f")?.Value);
        });
    }

    [Theory]
    [InlineData(false, false, false, true, true)]
    [InlineData(false, true, false, true, true)]
    [InlineData(true, false, false, true, true)]
    [InlineData(true, true, false, true, true)]
    [InlineData(false, false, true, true, false)]
    [InlineData(true, false, false, false, false)]
    public async Task OpposedSameRowCalcTimeNotBetweenTracksOnlyDisjointBounds(bool allow, bool reversed,
        bool overlap, bool calcProducer, bool tracked)
    {
        var right = overlap ? ".E6" : ".H6";
        var endpoints = reversed ? $"[{right}],[.B6]" : $"[.B6],[{right}]";
        var interval = Rule("Interval", "time", $"-is-not-between({endpoints})", allow ? "true" : "false", "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Interval", true);
        if (allow) { rows += BoundCell("Interval", true); }
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal("time", (string?)target.Attribute("type"));
            Assert.Equal("notBetween", (string?)target.Attribute("operator"));
            Assert.Equal(allow ? "D6:E7" : "D6:E6", (string?)target.Attribute("sqref"));
            Assert.Equal(allow ? "1" : "0", (string?)target.Attribute("allowBlank"));
            var formulas = target.Elements().Select(f => f.Value).ToArray();
            if (!tracked)
            {
                Assert.All(formulas, value => Assert.DoesNotContain("_OdsOox.T", value));
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }
            const string x = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            const string l = "INDIRECT(_OdsOox.T00001,0)";
            const string u = "INDIRECT(_OdsOox.T00002,0)";
            var conditional = $"IF(ISTEXT({l})+ISTEXT({u}),{x},";
            var endpointsFormula = $"(IFERROR(0+{l},0),IFERROR(0+{u},0)))";
            var blank = allow ? "1" : "NA()";
            Assert.Equal($"IF(ISBLANK({x}),{blank},{conditional}MIN{endpointsFormula})", formulas[0]);
            var upper = $"{conditional}MAX{endpointsFormula}";
            Assert.Equal(allow ? $"IF(ISBLANK({x}),1,{upper})" : upper, formulas[1]);
            Assert.All(formulas, value => Assert.InRange(value.Length + 1, 1, 255));
            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal(["R[0]C[-2]", "R[0]C[4]"], cells.Select(c => c.Element(ns + "v")?.Value));
            Assert.Contains("COLUMN('Entry'!$B$6)-COLUMN('Entry'!$D$6)", cells[0].Element(ns + "f")?.Value);
            Assert.Contains("COLUMN('Entry'!$H$6)-COLUMN('Entry'!$D$6)", cells[1].Element(ns + "f")?.Value);
        });
    }

    [Theory]
    [InlineData("E", "G", false, -5, -3)]
    [InlineData("G", "E", true, -5, -3)]
    [InlineData("M", "O", true, 3, 5)]
    [InlineData("O", "M", false, 3, 5)]
    [InlineData("E", "F", false, 0, 0)]
    [InlineData("H", "I", true, 0, 0)]
    public async Task SameSideTimeNotBetweenTracksOnlyDisjointHorizontalBands(string first, string second,
        bool allow, int leftOffset, int rightOffset)
    {
        var time = Rule("Time", "time", $"-is-not-between([.{first}6],[.{second}6])", allow ? "true" : "false", "Entry.J6");
        const string row = """
            <table:table-row>
              <table:table-cell table:number-columns-repeated="9"/>
              <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Time"/>
            </table:table-row>
            """;
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + row + (allow ? row : "");
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{time}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal("time", (string?)target.Attribute("type"));
            Assert.Equal("notBetween", (string?)target.Attribute("operator"));
            Assert.Equal(allow ? "J6:K7" : "J6:K6", (string?)target.Attribute("sqref"));
            Assert.Equal(allow ? "1" : "0", (string?)target.Attribute("allowBlank"));
            if (leftOffset == 0)
            {
                Assert.DoesNotContain("_OdsOox.T", target.Value);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))",
                target.Element(ns + "formula1")?.Value);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))",
                target.Element(ns + "formula2")?.Value);
            Assert.All(target.Elements(), formula => Assert.InRange(formula.Value.Length + 1, 1, 255));
            var cached = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal([$"R[0]C[{leftOffset}]", $"R[0]C[{rightOffset}]"], cached.Select(v => v.Value));
        });
    }

    [Theory]
    [InlineData("G", "E", false, false, -5, -3)]
    [InlineData("O", "M", true, false, 3, 5)]
    [InlineData("H", "I", true, false, 0, 0)]
    public Task CalcSameSideTimeBetweenTracksDisjointBandsInTheDefaultCalendar(string first, string second,
        bool allow, bool date1904, int leftOffset, int rightOffset)
        => CheckSameRowTimeInterval(first, second, allow, date1904, "between", leftOffset, rightOffset);

    [Theory]
    [InlineData("G", "E", false, "between", -5, -3)]
    [InlineData("O", "M", true, "between", 3, 5)]
    public Task CalcSameSideTimeBetweenTracksDisjointBandsInThe1904Calendar(string first, string second,
        bool allow, string operation, int leftOffset, int rightOffset)
        => CheckSameRowTimeInterval(first, second, allow, true, operation, leftOffset, rightOffset);

    [Theory]
    [InlineData("E", "G", false, -5, -3)]
    [InlineData("G", "E", true, -5, -3)]
    [InlineData("M", "O", true, 3, 5)]
    [InlineData("O", "M", false, 3, 5)]
    [InlineData("E", "F", false, 0, 0)]
    [InlineData("I", "O", true, 0, 0)]
    public Task CalcSameSideTimeNotBetweenTracksOnlyDisjointBandsInThe1904Calendar(string first, string second,
        bool allow, int leftOffset, int rightOffset)
        => CheckSameRowTimeInterval(first, second, allow, true, "notBetween", leftOffset, rightOffset);

    [Theory]
    [InlineData("G", "N", false)]
    [InlineData("N", "G", false)]
    [InlineData("G", "O", true)]
    [InlineData("O", "G", true)]
    public Task CalcOpposedTimeNotBetweenTracksDisjointBandsInThe1904Calendar(string first, string second, bool allow)
        => CheckSameRowTimeInterval(first, second, allow, true, "notBetween", -3, allow ? 5 : 4);

    private static async Task CheckSameRowTimeInterval(string first, string second, bool allow, bool date1904,
        string operation, int leftOffset, int rightOffset)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var comparison = operation == "between" ? "between" : "not-between";
        var time = Rule("Time", "time", $"-is-{comparison}([.{first}6],[.{second}6])", allow ? "true" : "false", "Entry.J6");
        const string row = """
            <table:table-row>
              <table:table-cell table:number-columns-repeated="9"/>
              <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Time"/>
            </table:table-row>
            """;
        var rows = """<table:table-row table:number-rows-repeated="5"/>""" + row + (allow ? row : "");
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "")
            + $"<table:content-validations>{time}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal("time", (string?)target.Attribute("type"));
            Assert.Equal(operation, (string?)target.Attribute("operator"));
            Assert.Equal(allow ? "J6:K7" : "J6:K6", (string?)target.Attribute("sqref"));
            Assert.Equal(allow ? "1" : "0", (string?)target.Attribute("allowBlank"));
            if (leftOffset == 0)
            {
                Assert.DoesNotContain("_OdsOox.T", target.Value);
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }

            const string x = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            const string l = "INDIRECT(_OdsOox.T00001,0)";
            const string u = "INDIRECT(_OdsOox.T00002,0)";
            var text = operation == "between" ? $"--({x}=0)" : x;
            var conditional = $"IF(ISTEXT({l})+ISTEXT({u}),{text},";
            var endpoints = $"(IFERROR(0+{l},0),IFERROR(0+{u},0)))";
            var lower = Assert.Single(target.Elements(ns + "formula1")).Value;
            var upper = Assert.Single(target.Elements(ns + "formula2")).Value;
            var blank = operation == "between" ? "0" : "1";
            Assert.Equal($"IF(ISBLANK({x}),{(allow ? blank : "NA()")},{conditional}MIN{endpoints})", lower);
            Assert.Equal(allow ? $"IF(ISBLANK({x}),{blank},{conditional}MAX{endpoints})" : conditional + "MAX" + endpoints, upper);
            Assert.All(target.Elements(), formula => Assert.InRange(formula.Value.Length + 1, 1, 255));
            var cached = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal([$"R[0]C[{leftOffset}]", $"R[0]C[{rightOffset}]"], cached.Select(v => v.Value));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VerticalTimeIntervalTracksBothSameRowBoundsAndKeepsItsBlankPolicy(bool allow)
    {
        var time = Rule("Time", "time", "-is-between([.B6],[.H6])", allow ? "true" : "false", "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Time", false) + BoundCell("Time", false);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{time}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal("D6:D7", (string?)rule.Attribute("sqref"));
            Assert.Equal("time", (string?)rule.Attribute("type"));
            Assert.Equal("between", (string?)rule.Attribute("operator"));
            Assert.Equal(allow ? "1" : "0", (string?)rule.Attribute("allowBlank"));
            const string x = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
            const string l = "INDIRECT(_OdsOox.T00001,0)";
            const string u = "INDIRECT(_OdsOox.T00002,0)";
            var conditional = $"IF(ISTEXT({l})+ISTEXT({u}),--({x}=0),";
            var endpoints = $"(IFERROR(0+{l},0),IFERROR(0+{u},0)))";
            var lower = Assert.Single(rule.Elements(ns + "formula1")).Value;
            var upper = Assert.Single(rule.Elements(ns + "formula2")).Value;
            var empty = allow ? "0" : "NA()";
            Assert.Equal($"IF(ISBLANK({x}),{empty},{conditional}MIN{endpoints})", lower);
            Assert.Equal(allow ? $"IF(ISBLANK({x}),0,{conditional}MAX{endpoints})" : conditional + "MAX" + endpoints, upper);
            Assert.Equal(allow ? 252 : 255, lower.Length + 1);
            Assert.Equal(allow ? 252 : 201, upper.Length + 1);
            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal(["R[0]C[-2]", "R[0]C[4]"], cells.Select(c => c.Element(ns + "v")?.Value));
            Assert.Contains("COLUMN('Entry'!$B$6)-COLUMN('Entry'!$D$6)", cells[0].Element(ns + "f")?.Value);
            Assert.Contains("COLUMN('Entry'!$H$6)-COLUMN('Entry'!$D$6)", cells[1].Element(ns + "f")?.Value);
        });
    }

    [Theory]
    [InlineData(false, false, true, 3, false, true)]
    [InlineData(false, true, true, 3, false, true)]
    [InlineData(true, false, true, 3, false, true)]
    [InlineData(true, true, true, 3, false, true)]
    [InlineData(true, true, true, 1, false, false)]
    [InlineData(true, true, true, 3, true, false)]
    public Task Native1904OneColumnTimeNotBetweenTracksOpposedBounds(bool allow, bool reverse,
        bool date1904, int height, bool sameSide, bool tracked)
        => CheckOneColumnTimeNotBetween(allow, reverse, date1904, height, sameSide, tracked);

    [Theory]
    [InlineData(false, false, 3, false, true)]
    [InlineData(true, true, 3, false, true)]
    [InlineData(true, true, 1, false, false)]
    [InlineData(false, false, 3, true, false)]
    public Task DefaultCalendarOneColumnTimeNotBetweenTracksOpposedBounds(bool allow, bool reverse,
        int height, bool sameSide, bool tracked)
        => CheckOneColumnTimeNotBetween(allow, reverse, false, height, sameSide, tracked);

    private static async Task CheckOneColumnTimeNotBetween(bool allow, bool reverse, bool date1904,
        int height, bool sameSide, bool tracked)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var first = sameSide ? ".A6" : ".B6";
        var second = sameSide ? ".B6" : ".H6";
        var endpoints = reverse ? $"[{second}],[{first}]" : $"[{first}],[{second}]";
        var validation = Rule("Clock", "time", $"-is-not-between({endpoints})", allow ? "true" : "false", "Entry.D6");
        const string leading = """<table:table-row table:number-rows-repeated="5"/>""";
        var rows = leading + string.Concat(Enumerable.Repeat(BoundCell("Clock", false), height));
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "")
            + $"<table:content-validations>{validation}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.Equal(date1904 ? "1" : "0", (string?)book.Descendants(ns + "workbookPr").Single().Attribute("date1904"));
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(height == 1 ? "D6" : "D6:D8", (string?)target.Attribute("sqref"));
            Assert.Equal("time", (string?)target.Attribute("type"));
            Assert.Equal("notBetween", (string?)target.Attribute("operator"));
            Assert.Equal(allow ? "1" : "0", (string?)target.Attribute("allowBlank"));
            var formulas = target.Elements().Select(f => f.Value).ToArray();
            if (!tracked)
            {
                Assert.All(formulas, value => Assert.DoesNotContain("_OdsOox.T", value));
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }

            Assert.Contains(allow ? ",1,IF(ISTEXT" : ",NA(),IF(ISTEXT", formulas[0]);
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[0]);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[1]);
            Assert.All(formulas, f => Assert.InRange(f.Length + 1, 1, 255));
            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(["R[0]C[-2]", "R[0]C[4]"], cells.Select(q => q.Value));
        });
    }

    [Theory]
    [InlineData(true, false, false, 3, true)]
    [InlineData(true, true, true, 3, true)]
    [InlineData(true, true, true, 1, false)]
    public Task OpposedOneColumnDateNotBetweenTracksOnlyNative1904Groups(bool date1904, bool allow,
        bool reverse, int height, bool tracked)
        => CheckOpposedSameRowDateNotBetween(date1904, allow, reverse, height, false, false, tracked);

    [Theory]
    [InlineData(false, false, 3, false, false, true)]
    [InlineData(true, true, 3, false, true, true)]
    [InlineData(true, true, 1, false, true, false)]
    [InlineData(true, false, 3, true, false, true)]
    [InlineData(true, true, 3, true, true, false)]
    [InlineData(false, true, 1, true, false, false)]
    public Task DefaultCalendarOpposedDateNotBetweenTracksDisjointMultiRowGroups(bool allow, bool reverse,
        int height, bool multiColumn, bool adjacent, bool tracked)
        => CheckOpposedSameRowDateNotBetween(false, allow, reverse, height, multiColumn, adjacent, tracked);

    private static async Task CheckOpposedSameRowDateNotBetween(bool date1904, bool allow, bool reverse,
        int height, bool multiColumn, bool adjacent, bool tracked)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string leading = """<table:table-row table:number-rows-repeated="5"/>""";
        var left = adjacent ? "[.C6]" : "[.B6]";
        var right = adjacent ? "[.E6]" : "[.H6]";
        var endpoints = reverse ? $"{right},{left}" : $"{left},{right}";
        var validation = Rule("Interval", "date", $"-is-not-between({endpoints})", allow ? "true" : "false", "Entry.D6");
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "")
            + $"<table:content-validations>{validation}</table:content-validations>"
            + SpreadsheetValidationTests.Table(leading + string.Concat(Enumerable.Repeat(BoundCell("Interval", multiColumn), height))));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            var endColumn = multiColumn ? 'E' : 'D';
            var address = height == 1 && !multiColumn ? "D6" : $"D6:{endColumn}{5 + height}";
            Assert.Equal(address, (string?)target.Attribute("sqref"));
            Assert.Equal("date", (string?)target.Attribute("type"));
            Assert.Equal("notBetween", (string?)target.Attribute("operator"));
            Assert.Equal(tracked && allow ? "1" : "0", (string?)target.Attribute("allowBlank"));
            var formulas = target.Elements().Select(f => f.Value).ToArray();
            if (!tracked)
            {
                Assert.All(formulas, value => Assert.DoesNotContain("_OdsOox.T", value));
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }

            Assert.Contains(allow ? ",1,IF(ISTEXT" : ",NA(),IF(ISTEXT", formulas[0]);
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[0]);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", formulas[1]);
            Assert.All(formulas, f => Assert.InRange(f.Length + 1, 1, 255));
            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(adjacent ? ["R[0]C[-1]", "R[0]C[1]"] : ["R[0]C[-2]", "R[0]C[4]"], cells.Select(q => q.Value));
        });
    }

    [Fact]
    public async Task SameRowDateBoundsRetainFractionalSerialsAcrossTwoRows()
    {
        var date = Rule("Date", "date", "-is-between([.A6],[.G6])", "true", "Entry.D6");
        const string firstRow = """
            <table:table-row>
              <table:table-cell office:value-type="date" office:date-value="2024-01-01T18:00:00"/>
              <table:table-cell table:number-columns-repeated="2"/>
              <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Date"/>
              <table:table-cell/>
              <table:table-cell office:value-type="date" office:date-value="2024-01-03T06:00:00"/>
            </table:table-row>
            """;
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + firstRow + BoundCell("Date", true);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{date}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var sheet = SpreadsheetPrintTests.Sheet(zip);
            var rule = Assert.Single(sheet.Descendants(ns + "dataValidation"));
            Assert.Equal("D6:E7", (string?)rule.Attribute("sqref"));
            Assert.Equal("date", (string?)rule.Attribute("type"));
            Assert.Equal("between", (string?)rule.Attribute("operator"));
            Assert.Equal("1", (string?)rule.Attribute("allowBlank"));
            Assert.Equal(["45292.75", "45294.25"], sheet.Descendants(ns + "v").Select(c => c.Value));
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))",
                rule.Element(ns + "formula1")?.Value);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))",
                rule.Element(ns + "formula2")?.Value);
            var cells = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "c").ToArray();
            Assert.Equal(["R[0]C[-3]", "R[0]C[3]"], cells.Select(c => c.Element(ns + "v")?.Value));
            Assert.Contains("COLUMN('Entry'!$A$6)-COLUMN('Entry'!$D$6)", cells[0].Element(ns + "f")?.Value);
            Assert.Contains("COLUMN('Entry'!$G$6)-COLUMN('Entry'!$D$6)", cells[1].Element(ns + "f")?.Value);
        });
    }

    [Theory]
    [InlineData("date", "not-between", "true", ".A6", ".G6", true, false)]
    [InlineData("date", "between", "false", ".A6", ".G6", true, false)]
    [InlineData("date", "between", "true", ".A6", ".G6", false, true)]
    [InlineData("date", "between", "true", ".A6", ".G6", false, false)]
    [InlineData("date", "between", "true", ".A4", ".G8", true, false)]
    [InlineData("date", "not-between", "false", ".A4", ".G8", true, true)]
    [InlineData("time", "between", "true", ".A6", ".G6", false, false)]
    [InlineData("time", "between", "false", ".A6", ".G6", true, true)]
    [InlineData("time", "not-between", "true", ".A6", ".G6", false, true)]
    [InlineData("time", "between", "true", ".$A6", ".G6", false, true)]
    [InlineData("time", "between", "false", ".A6", ".G6", true, false)]
    [InlineData("time", "not-between", "true", ".A6", ".G6", true, false)]
    public async Task DateTrackerExclusionsKeepOriginalNativeFormulas(string kind, string operation, string blanks,
        string lower, string upper, bool multiColumn, bool multiRow)
    {
        var rule = Rule("Interval", kind, $"-is-{operation}([{lower}],[{upper}])", blanks, "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Interval", multiColumn);
        if (multiRow) { rows += BoundCell("Interval", multiColumn); }
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{rule}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(kind, (string?)target.Attribute("type"));
            Assert.DoesNotContain("_OdsOox.T", target.Value);
            Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
        });
    }

    [Theory]
    [InlineData("1899-12-30", ".A2", ".B10", false)]
    [InlineData("1904-01-01", ".D2", ".D3", true)]
    [InlineData("1904-01-01", ".A6", ".G6", true)]
    public async Task OutsideTheQualifiedDateIntervalProfileKeepsTheOriginalReferences(string epoch, string lower,
        string upper, bool warns)
    {
        var settings = $"<table:calculation-settings><table:null-date table:date-value=\"{epoch}\"/></table:calculation-settings>";
        var interval = Rule("Interval", "date", $"-is-between([{lower}],[{upper}])", "true", "Entry.D6");
        var rows = "<table:table-row table:number-rows-repeated=\"5\"/>" + BoundCell("Interval", true) + BoundCell("Interval", true);
        using var input = SpreadsheetStyleTests.Package("", "", settings + $"<table:content-validations>{interval}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var preserves1904 = epoch == "1904-01-01";
        Assert.Equal(warns && !preserves1904, sink.Diagnostics.Any(d => d.Message.Contains("calculation epoch", StringComparison.Ordinal)));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        Assert.StartsWith("IF(ISBLANK(D6),", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "formula1")).Value);
        Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal(preserves1904 ? "1" : "0", (string?)book.Root?.Element(ns + "workbookPr")?.Attribute("date1904"));
    }

    [Fact]
    public async Task Native1904RetainsDateLiteralsAndBothKindsOfDateScalars()
    {
        const string styles = """
            <office:automatic-styles>
              <number:date-style style:name="Calendar"><number:year number:style="long"/></number:date-style>
              <style:style style:name="ShownDate" style:family="table-cell" style:data-style-name="Calendar"/>
            </office:automatic-styles>
            """;
        const string settings = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rule = Rule("Interval", "date", "-is-between(1.25,4.75)", "true", "Entry.D1");
        using var input = SpreadsheetStyleTests.Package("", styles, settings + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table("""
                <table:table-row>
                  <table:table-cell office:value-type="date" office:date-value="1904-01-02T06:00:00"/>
                  <table:table-cell table:style-name="ShownDate" office:value-type="float" office:value="2.5"/>
                  <table:table-cell table:formula="of:=[.A1]+1.5" office:value-type="date" office:date-value="1904-01-03T18:00:00"/>
                  <table:table-cell table:content-validation-name="Interval"/>
                </table:table-row>
                """));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal("1", (string?)book.Root?.Element(ns + "workbookPr")?.Attribute("date1904"));
        var values = sheet.Descendants(ns + "c").ToDictionary(c => (string?)c.Attribute("r") ?? "", c => c.Element(ns + "v")?.Value);
        Assert.Equal("1.25", values["A1"]);
        Assert.Equal("2.5", values["B1"]);
        Assert.Equal("2.75", values["C1"]);
        Assert.Contains("A1", Assert.Single(sheet.Descendants(ns + "f")).Value, StringComparison.Ordinal);
        var validation = Assert.Single(sheet.Descendants(ns + "dataValidation"));
        Assert.Equal("date", (string?)validation.Attribute("type"));
        Assert.Equal("1.25", validation.Element(ns + "formula1")?.Value);
        Assert.Equal("4.75", validation.Element(ns + "formula2")?.Value);
    }

    [Fact]
    public async Task Native1904StoredFirstDayRetainsDateScalarsAndValidation()
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var interval = Rule("Interval", "date", "-is-between([.B6],[.H6])", "false", "Entry.D6");
        const string rows = """
            <table:table-row table:number-rows-repeated="5"/>
            <table:table-row>
              <table:table-cell office:value-type="date" office:date-value="1904-01-01"/>
              <table:table-cell office:value-type="date" office:date-value="1904-01-01T06:00:00"/>
              <table:table-cell table:formula="of:=[.B6]-[.A6]" office:value-type="float" office:value="0.25"/>
              <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Interval"/>
              <table:table-cell table:number-columns-repeated="2"/>
              <table:table-cell office:value-type="date" office:date-value="1904-01-01T18:00:00"/>
            </table:table-row>
            """;
        using var source = SpreadsheetStyleTests.Package("", "", epoch + $"<table:content-validations>{interval}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.Equal("1", (string?)book.Descendants(ns + "workbookPr").Single().Attribute("date1904"));
            var sheet = SpreadsheetPrintTests.Sheet(zip);
            Assert.Equal(["0", "0.25", "0.25", "0.75"], sheet.Descendants(ns + "v").Select(value => value.Value));
            Assert.Equal("B6-A6", Assert.Single(sheet.Descendants(ns + "f")).Value);
            var target = Assert.Single(sheet.Descendants(ns + "dataValidation"));
            Assert.Equal("D6:E6", (string?)target.Attribute("sqref"));
            Assert.Equal("date", (string?)target.Attribute("type"));
            Assert.Equal("between", (string?)target.Attribute("operator"));
            Assert.Equal("0", (string?)target.Attribute("allowBlank"));
            Assert.All(target.Elements(), f => Assert.InRange(f.Value.Length, 1, 254));
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(["R[0]C[-2]", "R[0]C[4]"], helpers.Select(q => q.Value));
        });
    }

    [Fact]
    public async Task Native1904DateBlankGuardsFollowOnlyQualifiedSingleCells()
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rules = string.Concat(
            Rule("Literal", "date", "-is-not-between(1.25,4.75)", "false", "Entry.D1"),
            Rule("Bounds", "date", "-is-between([$Entry.$A$1],[$Entry.$B$1])", "false", "Entry.D2"),
            Rule("Allow", "date", ">=[$Entry.$A$1]", "true", "Entry.D3"),
            Rule("Deny", "date", ">=[$Entry.$A$1]", "false", "Entry.D4"),
            Rule("AllowedInterval", "date", "-is-between([$Entry.$A$1],[$Entry.$B$1])", "true", "Entry.D5"),
            Rule("Relative", "date", ">=[.A6]", "false", "Entry.D6"),
            Rule("Mixed", "date", "-is-between(1.25,[$Entry.$B$1])", "false", "Entry.D7"),
            Rule("Decimal", "decimal-number", ">=[$Entry.$A$1]", "true", "Entry.D8"),
            Rule("Time", "time", "-is-between(0.25,0.75)", "false", "Entry.D9"),
            Rule("Long", "date", "-is-not-between(1." + new string('0', 220) + ",4.75)", "false", "Entry.D10"),
            Rule("Group", "date", ">=[$Entry.$A$1]", "false", "Entry.D11"));
        var rows = string.Concat(BoundCell("Literal", false), BoundCell("Bounds", false), BoundCell("Allow", false),
            BoundCell("Deny", false), BoundCell("AllowedInterval", false), BoundCell("Relative", false),
            BoundCell("Mixed", false), BoundCell("Decimal", false), BoundCell("Time", false),
            BoundCell("Long", false), BoundCell("Group", true));
        (string Token, string Operator, string AllowedFallback)[] comparisons =
        [
            ("<=", "lessThanOrEqual", "0"),
            (">", "greaterThan", "-1"),
            ("<", "lessThan", "1"),
            ("=", "equal", "0"),
            ("!=", "notEqual", "1")
        ];
        var comparisonRow = 12;
        foreach (var (token, op, _) in comparisons)
        {
            foreach (var allow in new[] { "false", "true" })
            {
                var name = op + allow;
                rules += Rule(name, "date", token + "[$Entry.$A$1]", allow, "Entry.D" + comparisonRow);
                rows += BoundCell(name, false);
                comparisonRow++;
            }
        }
        rules += Rule("OutsideInterval", "date", "-is-not-between([$Entry.$A$1],[$Other.$B$1])", "true", "Entry.D22")
            + Rule("DeniedOutside", "date", "-is-not-between([$Entry.$A$1],[$Other.$B$1])", "false", "Entry.D23");
        rows += BoundCell("OutsideInterval", false) + BoundCell("DeniedOutside", false);
        const string other = """
            <table:table table:name="Other"><table:table-column table:number-columns-repeated="2"/>
            <table:table-row><table:table-cell/><table:table-cell office:value-type="date" office:date-value="2024-01-03"/></table:table-row>
            </table:table>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rules
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var validations = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToDictionary(
            r => (string?)r.Attribute("sqref") ?? "", r => r);
        const string caller = "IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),";
        Assert.Equal(caller + "NA(),1.25)", validations["D1"].Element(ns + "formula1")?.Value);
        Assert.Equal("4.75", validations["D1"].Element(ns + "formula2")?.Value);
        Assert.StartsWith(caller + "NA(),", validations["D2"].Element(ns + "formula1")?.Value);
        Assert.StartsWith(caller + "0,", validations["D3"].Element(ns + "formula1")?.Value);
        Assert.Equal("1", (string?)validations["D3"].Attribute("allowBlank"));
        Assert.StartsWith(caller + "NA(),", validations["D4"].Element(ns + "formula1")?.Value);
        Assert.Equal("0", (string?)validations["D4"].Attribute("allowBlank"));
        Assert.StartsWith(caller + "0,_OdsOox.ValidationRange", validations["D5"].Element(ns + "formula1")?.Value);
        Assert.StartsWith(caller + "0,_OdsOox.ValidationRange", validations["D5"].Element(ns + "formula2")?.Value);
        Assert.Equal("1", (string?)validations["D5"].Attribute("allowBlank"));
        Assert.StartsWith(caller + "1,_OdsOox.ValidationRange", validations["D22"].Element(ns + "formula1")?.Value);
        Assert.StartsWith(caller + "1,_OdsOox.ValidationRange", validations["D22"].Element(ns + "formula2")?.Value);
        Assert.Equal("1", (string?)validations["D22"].Attribute("allowBlank"));
        Assert.StartsWith(caller + "NA(),_OdsOox.ValidationRange", validations["D23"].Element(ns + "formula1")?.Value);
        Assert.StartsWith("_OdsOox.ValidationRange", validations["D23"].Element(ns + "formula2")?.Value);
        Assert.Equal("0", (string?)validations["D23"].Attribute("allowBlank"));
        Assert.Equal(caller + "NA(),1.25)", validations["D7"].Element(ns + "formula1")?.Value);
        Assert.StartsWith("_OdsOox.ValidationRange", validations["D7"].Element(ns + "formula2")?.Value);
        Assert.Equal("0", (string?)validations["D7"].Attribute("allowBlank"));
        foreach (var row in new[] { 6, 8, 9, 10 })
        {
            Assert.StartsWith($"IF(ISBLANK(D{row}),", validations[$"D{row}"].Element(ns + "formula1")?.Value);
            Assert.Equal("0", (string?)validations[$"D{row}"].Attribute("allowBlank"));
        }
        Assert.StartsWith("IF(ISBLANK(D11),", validations["D11:E11"].Element(ns + "formula1")?.Value);
        comparisonRow = 12;
        foreach (var (_, op, fallback) in comparisons)
        {
            var denied = validations["D" + comparisonRow++];
            var allowed = validations["D" + comparisonRow++];
            Assert.Equal(op, (string?)denied.Attribute("operator"));
            Assert.Equal(op, (string?)allowed.Attribute("operator"));
            Assert.Equal("0", (string?)denied.Attribute("allowBlank"));
            Assert.Equal("1", (string?)allowed.Attribute("allowBlank"));
            var deniedFormula = denied.Element(ns + "formula1")?.Value ?? "";
            Assert.StartsWith(caller + "NA(),_OdsOox.ValidationRange", deniedFormula);
            Assert.StartsWith(caller + fallback + ",_OdsOox.ValidationRange", allowed.Element(ns + "formula1")?.Value);
        }
    }

    [Theory]
    [InlineData("-is-between", "between", true, true, "0")]
    [InlineData("-is-between", "between", true, false, "NA()")]
    [InlineData("-is-between", "between", false, true, "0")]
    [InlineData("-is-not-between", "notBetween", true, true, "1")]
    [InlineData("-is-not-between", "notBetween", true, false, "NA()")]
    [InlineData("-is-not-between", "notBetween", false, true, "1")]
    [InlineData("-is-not-between", "notBetween", false, false, "NA()")]
    public async Task Native1904DateIntervalKeepsOneAbsoluteBoundAndOneLiteral(string condition, string operation,
        bool referenceFirst, bool allowBlank, string blankFallback)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string literal = "43831.25";
        const string reference = "[$Entry.$B$1]";
        var bounds = referenceFirst ? $"{reference},{literal}" : $"{literal},{reference}";
        var rule = Rule("Mixed", "date", $"{condition}({bounds})", allowBlank ? "true" : "false", "Entry.D1");
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(BoundCell("Mixed", false)));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        var defined = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName"));
        Assert.Equal("'Entry'!$B$1", defined.Value);
        Assert.Equal("date", (string?)native.Attribute("type"));
        Assert.Equal(operation, (string?)native.Attribute("operator"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native.Attribute("allowBlank"));
        var name = (string?)defined.Attribute("name");
        var first = referenceFirst ? name : literal;
        var second = referenceFirst ? literal : name;
        var guard = $"IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),{blankFallback},";
        Assert.Equal(guard + first + ")", native.Element(ns + "formula1")?.Value);
        Assert.Equal(allowBlank ? guard + second + ")" : second, native.Element(ns + "formula2")?.Value);
    }

    [Theory]
    [InlineData("false", "0", 255, 201)]
    [InlineData("true", "1", 252, 252)]
    public async Task Native1904OpposedDateGroupKeepsTheEpochAndFractionalBounds(string allow, string nativeBlank,
        int lowerLength, int upperLength)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var interval = Rule("Interval", "date", "-is-between([.B6],[.H6])", allow, "Entry.D6");
        const string rows = """
            <table:table-row table:number-rows-repeated="5"/>
            <table:table-row>
              <table:table-cell/>
              <table:table-cell office:value-type="float" office:value="0.75"/>
              <table:table-cell/>
              <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Interval"/>
              <table:table-cell table:number-columns-repeated="2"/>
              <table:table-cell office:value-type="date" office:date-value="1904-01-02T06:00:00"/>
            </table:table-row>
            """;
        using var source = SpreadsheetStyleTests.Package("", "", epoch + $"<table:content-validations>{interval}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.Equal("1", (string?)book.Descendants(ns + "workbookPr").Single().Attribute("date1904"));
            var sheet = SpreadsheetPrintTests.Sheet(zip);
            Assert.Equal(["0.75", "1.25"], sheet.Descendants(ns + "v").Select(value => value.Value));
            var target = Assert.Single(sheet.Descendants(ns + "dataValidation"));
            Assert.Equal("D6:E6", (string?)target.Attribute("sqref"));
            Assert.Equal("date", (string?)target.Attribute("type"));
            Assert.Equal("between", (string?)target.Attribute("operator"));
            Assert.Equal(nativeBlank, (string?)target.Attribute("allowBlank"));
            Assert.Equal([lowerLength, upperLength], target.Elements().Select(f => f.Value.Length + 1));
            Assert.All(target.Elements(), f =>
            {
                Assert.Contains("INDIRECT(_OdsOox.T00001,0)", f.Value);
                Assert.Contains("INDIRECT(_OdsOox.T00002,0)", f.Value);
            });
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(["R[0]C[-2]", "R[0]C[4]"], helpers.Select(q => q.Value));
        });
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public async Task Native1904OpposedDateNotBetweenTracksDisjointBoundBands(bool allow, bool reverse, bool overlap)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var right = overlap ? ".E6" : ".H6";
        var endpoints = reverse ? $"[{right}],[.B6]" : $"[.B6],[{right}]";
        var validation = Rule("Interval", "date", $"-is-not-between({endpoints})", allow ? "true" : "false", "Entry.D6");
        const string rows = """
            <table:table-row table:number-rows-repeated="5"/>
            <table:table-row>
              <table:table-cell/>
              <table:table-cell office:value-type="float" office:value="0.75"/>
              <table:table-cell/>
              <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Interval"/>
              <table:table-cell table:number-columns-repeated="2"/>
              <table:table-cell office:value-type="date" office:date-value="1904-01-02T06:00:00"/>
            </table:table-row>
            """;
        using var source = SpreadsheetStyleTests.Package("", "", epoch + $"<table:content-validations>{validation}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows + (allow ? BoundCell("Interval", true) : "")));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.Equal("1", (string?)book.Descendants(ns + "workbookPr").Single().Attribute("date1904"));
            var sheet = SpreadsheetPrintTests.Sheet(zip);
            Assert.Equal(["0.75", "1.25"], sheet.Descendants(ns + "v").Select(value => value.Value));
            var target = Assert.Single(sheet.Descendants(ns + "dataValidation"));
            Assert.Equal(allow ? "D6:E7" : "D6:E6", (string?)target.Attribute("sqref"));
            Assert.Equal("date", (string?)target.Attribute("type"));
            Assert.Equal("notBetween", (string?)target.Attribute("operator"));
            Assert.Equal(allow && !overlap ? "1" : "0", (string?)target.Attribute("allowBlank"));
            if (overlap)
            {
                Assert.All(target.Elements(), f => Assert.DoesNotContain("_OdsOox.T", f.Value));
                Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
                return;
            }

            var lower = Assert.Single(target.Elements(ns + "formula1")).Value;
            var upper = Assert.Single(target.Elements(ns + "formula2")).Value;
            Assert.Contains(allow ? ",1,IF(ISTEXT" : ",NA(),IF(ISTEXT", lower);
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", lower);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0))", upper);
            Assert.All(target.Elements(), f => Assert.InRange(f.Value.Length + 1, 1, 255));
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(["R[0]C[-2]", "R[0]C[4]"], helpers.Select(q => q.Value));
        });
    }

    [Theory]
    [InlineData("date", false, "between", true, 3, ".J16", ".J6", true)]
    [InlineData("date", true, "notBetween", false, 3, ".J6", ".J16", true)]
    [InlineData("time", false, "notBetween", true, 2, ".J16", ".J6", true)]
    [InlineData("time", true, "between", false, 2, ".J6", ".J16", true)]
    [InlineData("date", true, "notBetween", false, 3, ".J6", ".J12", false)]
    [InlineData("time", false, "between", true, 1, ".J6", ".J16", false)]
    public async Task CalcTemporalIntervalsTrackDisjointBoundsAboveAndBelowTheGroup(string kind, bool date1904,
        string operation, bool allow, int height, string first, string second, bool tracked)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string warning = "validation keeps the bounds above and below the group editable.";
        var predicate = operation == "between" ? "-is-between" : "-is-not-between";
        var rule = Rule("Interval", kind, $"{predicate}([{first}],[{second}])", allow ? "true" : "false", "Entry.J10");
        var rows = $"""
            <table:table-row table:number-rows-repeated="9"/>
            <table:table-row table:number-rows-repeated="{height}">
              <table:table-cell table:number-columns-repeated="9"/>
              <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Interval"/>
            </table:table-row>
            """;
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "") + $"<table:content-validations>{rule}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strict = new MemoryStream();
        var strictRun = SpreadsheetConverter.ConvertAsync(source, strict, new(UnsupportedContentHandling.Strict),
            budget, strictSink, CancellationToken.None);
        if (tracked)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => strictRun);
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Contains(strictSink.Diagnostics, d => d.Cell == "J10" && d.Message.Contains(warning, StringComparison.Ordinal));
        }
        else { await strictRun; }

        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(tracked, sink.Diagnostics.Any(d => d.Cell == "J10" && d.Message.Contains(warning, StringComparison.Ordinal)));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var validation = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal(kind, (string?)validation.Attribute("type"));
        Assert.Equal(operation, (string?)validation.Attribute("operator"));
        if (tracked) { Assert.Equal(allow ? "1" : "0", (string?)validation.Attribute("allowBlank")); }
        Assert.All(validation.Elements(), formula =>
        {
            Assert.Equal(tracked, formula.Value.Contains("_OdsOox.T", StringComparison.Ordinal));
            Assert.InRange(formula.Value.Length + 1, 1, 255);
        });
        if (tracked)
        {
            var helpers = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "v");
            Assert.Equal(["R[-4]C[0]", "R[6]C[0]"], helpers.Select(q => q.Value));
        }
    }

    [Theory]
    [InlineData(".C6", ".G6", false, 3, true)]
    [InlineData(".G6", ".C6", true, 3, true)]
    [InlineData(".R6", ".N6", false, 3, true)]
    [InlineData(".N6", ".R6", true, 3, true)]
    [InlineData(".G6", ".H6", false, 3, false)]
    [InlineData(".C6", ".G6", false, 1, true)]
    public Task Native1904SameRowDateExclusionTracksOnlyDisjointSameSideBands(string first, string second,
        bool allow, int width, bool tracked)
        => VerifySameRowDateInterval(first, second, allow, width, height: 2, tracked, exclusion: true, date1904: true);

    [Theory]
    [InlineData(".C6", ".G6", false, 3, true)]
    [InlineData(".G6", ".C6", true, 3, true)]
    [InlineData(".R6", ".N6", false, 3, true)]
    [InlineData(".N6", ".R6", true, 3, true)]
    [InlineData(".G6", ".H6", false, 3, false)]
    [InlineData(".C6", ".G6", false, 1, true)]
    [InlineData(".L6", ".P6", false, 2, true)]
    public Task Native1904SameRowDateInclusionTracksOnlyDisjointSameSideBands(string first, string second,
        bool allow, int width, bool tracked)
        => VerifySameRowDateInterval(first, second, allow, width, height: 2, tracked, exclusion: false, date1904: true);

    [Theory]
    [InlineData(".C6", ".G6", false, 3, false, true)]
    [InlineData(".G6", ".C6", true, 3, false, true)]
    [InlineData(".R6", ".N6", false, 3, false, true)]
    [InlineData(".N6", ".R6", true, 3, false, true)]
    [InlineData(".C6", ".G6", false, 3, true, true)]
    [InlineData(".G6", ".C6", true, 3, true, true)]
    [InlineData(".R6", ".N6", false, 3, true, true)]
    [InlineData(".N6", ".R6", true, 3, true, true)]
    [InlineData(".E6", ".G6", false, 2, true, true)]
    [InlineData(".G6", ".H6", false, 3, false, false)]
    [InlineData(".C6", ".G6", false, 1, true, true)]
    public Task DefaultCalendarSameRowDateIntervalsTrackOnlyDisjointSameSideBands(string first, string second,
        bool allow, int width, bool exclusion, bool tracked)
        => VerifySameRowDateInterval(first, second, allow, width, height: 2, tracked, exclusion, date1904: false);

    [Theory]
    [InlineData(".G6", ".C6", true, false, 2, true)]
    [InlineData(".R6", ".N6", false, false, 3, true)]
    [InlineData(".N6", ".R6", true, true, 3, true)]
    [InlineData(".C6", ".G6", false, true, 1, false)]
    [InlineData(".N6", ".R6", false, false, 1, false)]
    public Task Native1904SameSideDateIntervalsTrackSingleColumnsWithMultipleRows(string first, string second,
        bool allow, bool exclusion, int height, bool tracked)
        => VerifySameRowDateInterval(first, second, allow, width: 1, height, tracked, exclusion, date1904: true);

    [Theory]
    [InlineData(".C6", ".G6", false, false, 2, true)]
    [InlineData(".N6", ".R6", true, true, 3, true)]
    [InlineData(".R6", ".N6", false, false, 3, true)]
    [InlineData(".C6", ".G6", false, true, 1, false)]
    public Task DefaultCalendarSameSideDateIntervalsTrackSingleColumnsWithMultipleRows(string first, string second,
        bool allow, bool exclusion, int height, bool tracked)
        => VerifySameRowDateInterval(first, second, allow, width: 1, height, tracked, exclusion, date1904: false);

    private static async Task VerifySameRowDateInterval(string first, string second,
        bool allow, int width, int height, bool tracked, bool exclusion, bool date1904)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string limitation = "Excel's validation decisions after edits to the rule or its bounds have not been qualified.";
        var expression = exclusion ? "-is-not-between" : "-is-between";
        var rule = Rule("Interval", "date", $"{expression}([{first}],[{second}])", allow ? "true" : "false", "Entry.J6");
        var rows = $"""
            <table:table-row table:number-rows-repeated="5"/>
            <table:table-row table:number-rows-repeated="{height}">
              <table:table-cell table:number-columns-repeated="9"/>
              <table:table-cell table:number-columns-repeated="{width}" table:content-validation-name="Interval"/>
            </table:table-row>
            """;
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "") + $"<table:content-validations>{rule}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strict = new MemoryStream();
        var strictAttempt = SpreadsheetConverter.ConvertAsync(source, strict, new(UnsupportedContentHandling.Strict),
            budget, strictSink, CancellationToken.None);
        if (tracked)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => strictAttempt);
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Contains(strictSink.Diagnostics, d => d.Cell == "J6" && d.Message.Contains(limitation, StringComparison.Ordinal));
        }
        else { await strictAttempt; }

        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(tracked, sink.Diagnostics.Any(d => d.Cell == "J6" && d.Message.Contains(limitation, StringComparison.Ordinal)));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        Assert.Equal(date1904 ? "1" : "0", (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml")
            .Descendants(ns + "workbookPr").Single().Attribute("date1904"));
        var validation = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        var range = width == 1 && height == 1 ? "J6" : $"J6:{(char)('J' + width - 1)}{5 + height}";
        Assert.Equal(range, (string?)validation.Attribute("sqref"));
        Assert.Equal("date", (string?)validation.Attribute("type"));
        Assert.Equal(exclusion ? "notBetween" : "between", (string?)validation.Attribute("operator"));
        Assert.Equal(allow ? "1" : "0", (string?)validation.Attribute("allowBlank"));
        Assert.All(validation.Elements(), formula =>
        {
            Assert.Equal(tracked, formula.Value.Contains("_OdsOox.T", StringComparison.Ordinal));
            Assert.InRange(formula.Value.Length + 1, 1, 255);
        });
    }

    [Fact]
    public Task Native1904SameRowDateInclusionKeepsItsFallbackWhenABoundTouchesAnotherBinding()
        => VerifySameRowDateIntervalTouchingAnotherBinding(date1904: true, exclusion: false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DefaultCalendarSameRowDateIntervalKeepsItsFallbackWhenABoundTouchesAnotherBinding(bool exclusion)
        => VerifySameRowDateIntervalTouchingAnotherBinding(date1904: false, exclusion);

    private static async Task VerifySameRowDateIntervalTouchingAnotherBinding(bool date1904, bool exclusion)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var operation = exclusion ? "-is-not-between" : "-is-between";
        var rule = Rule("Interval", "date", $"{operation}([.L6],[.P6])", "false", "Entry.J6");
        const string rows = """
            <table:table-row table:number-rows-repeated="5"/>
            <table:table-row>
              <table:table-cell table:number-columns-repeated="9"/>
              <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Interval"/>
              <table:table-cell table:content-validation-name="Interval" office:value-type="float" office:value="45292"/>
            </table:table-row>
            """;
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "") + $"<table:content-validations>{rule}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var validations = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal(["J6:K6", "L6"], validations.Select(v => (string?)v.Attribute("sqref")));
        Assert.All(validations.SelectMany(v => v.Elements()), formula => Assert.Contains("INDEX(", formula.Value, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Native1904DateInclusionChecksTheFullRowExtentOfSameSheetFragments(bool siblingReachesOrigin)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string sibling = """<table:table-cell table:content-validation-name="Interval"/>""";
        const string origin = """
            <table:table-cell table:number-columns-repeated="9"/>
            <table:table-cell table:number-columns-repeated="2" table:content-validation-name="Interval"/>
            """;
        var rule = Rule("Interval", "date", "-is-between([.L6],[.P6])", "false", "Entry.J6");
        var earlier = """<table:table-row table:number-rows-repeated="4"/><table:table-row><table:table-cell table:number-columns-repeated="11"/>"""
            + sibling + "</table:table-row>";
        var entry = SpreadsheetValidationTests.Table(earlier + "<table:table-row>" + origin
            + (siblingReachesOrigin ? sibling : "") + "</table:table-row>");
        var other = SpreadsheetValidationTests.Table("""<table:table-row table:number-rows-repeated="5"/><table:table-row>"""
            + origin + sibling + "</table:table-row>").Replace("table:name=\"Entry\"", "table:name=\"Other\"", StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package("", "", epoch + $"<table:content-validations>{rule}</table:content-validations>"
            + entry + other);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(!siblingReachesOrigin, sink.Diagnostics.Any(d => d.Sheet == "Entry" && d.Cell == "J6"));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var entryBindings = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal([siblingReachesOrigin ? "L5:L6" : "L5", "J6:K6"], entryBindings.Select(v => (string?)v.Attribute("sqref")));
        Assert.All(entryBindings[1].Elements(), formula =>
            Assert.Equal(!siblingReachesOrigin, formula.Value.Contains("_OdsOox.T", StringComparison.Ordinal)));
        var otherBindings = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "dataValidation");
        Assert.Equal(["J6:K6", "L6"], otherBindings.Select(v => (string?)v.Attribute("sqref")));
        Assert.All(otherBindings.SelectMany(v => v.Elements()), formula => Assert.Contains("INDEX(", formula.Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Native1904WorkbookKeepsGroupedTimeBoundsOnTheirExistingTracker()
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rule = Rule("Clock", "time", "-is-between([.C1],[.E1])", "true", "Entry.D1");
        var rows = BoundCell("Clock", false) + BoundCell("Clock", false);
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        var defined = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName").ToArray();
        Assert.Equal(["_OdsOox.T00001", "_OdsOox.T00002"], defined.Select(name => (string?)name.Attribute("name")));
        Assert.Equal("time", (string?)native.Attribute("type"));
        Assert.Equal("D1:D2", (string?)native.Attribute("sqref"));
        Assert.Contains("INDIRECT(_OdsOox.T00001,0)", native.Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        Assert.Contains("INDIRECT(_OdsOox.T00002,0)", native.Element(ns + "formula2")?.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-is-between([.C5],[$Other.$B$1])", "between", true, true, "C", "0")]
    [InlineData("-is-between([$Other.$B$1],[.E5])", "between", false, false, "E", "NA()")]
    [InlineData("-is-not-between([.E5],[$Other.$B$1])", "notBetween", false, true, "E", "NA()")]
    [InlineData("-is-not-between([$Other.$B$1],[.C5])", "notBetween", true, false, "C", "1")]
    public async Task Native1904DateIntervalKeepsTheRecipientNeighborAndItsOrigin(string source,
        string operation, bool allowBlank, bool relativeFirst, string adjacentColumn, string blankValue)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var rule = Rule("Pair", "date", source, allowBlank ? "true" : "false", "Entry.D5");
        var rows = """<table:table-row table:number-rows-repeated="4"><table:table-cell/></table:table-row>"""
            + BoundCell("Pair", false) + BoundCell("Pair", false);
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        var defined = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName").ToArray();
        Assert.Equal(["'Other'!$B$1", $"'Entry'!${adjacentColumn}$5", "'Entry'!$5:$1048576", "'Entry'!$1:$4",
            "'Entry'!$D:$XFD", "'Entry'!$A:$C", "ROW(_OO.MB1)-IFERROR(ROW(INDEX(_OO.MR1,1,1)),ROW(INDEX(_OO.MP1,1,1))+ROWS(_OO.MP1))",
            "COLUMN(_OO.MB1)-IFERROR(COLUMN(INDEX(_OO.MC1,1,1)),COLUMN(INDEX(_OO.MQ1,1,1))+COLUMNS(_OO.MQ1))"],
            defined.Select(name => name.Value));
        Assert.All(defined, name => Assert.Equal("1", (string?)name.Attribute("hidden")));
        Assert.Equal("date", (string?)native.Attribute("type"));
        Assert.Equal(operation, (string?)native.Attribute("operator"));
        Assert.Equal("D5:D6", (string?)native.Attribute("sqref"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native.Attribute("allowBlank"));
        var guard = $"IF(ISBLANK(INDEX(INDIRECT(ADDRESS(ROW(),COLUMN(),4)),1,1)),{blankValue},";
        const string neighbor = "IF(ISREF(_OO.MB1),INDEX(INDIRECT(ADDRESS(ROW()+_OO.MDR1,COLUMN()+_OO.MDC1,4)),1,1),#REF!)";
        const string fixedBound = "_OdsOox.ValidationRange1";
        var upper = relativeFirst ? fixedBound : neighbor;
        Assert.Equal(guard + (relativeFirst ? neighbor : fixedBound) + ")", native.Element(ns + "formula1")?.Value);
        Assert.Equal(allowBlank ? guard + upper + ")" : upper, native.Element(ns + "formula2")?.Value);
    }

    [Theory]
    [InlineData(".B5", "Other", true, true, true, "between", false, true)]
    [InlineData(".N5", "Other", true, true, true, "not-between", false, false)]
    [InlineData(".B5", "Entry", true, true, false, "between", false, true)]
    [InlineData(".B5", "Other", false, true, true, "between", false, true)]
    [InlineData(".N5", "Other", false, true, true, "not-between", false, false)]
    [InlineData(".B5", "Entry", false, true, false, "between", false, true)]
    [InlineData(".N5", "Other", false, true, false, "not-between", true, false)]
    [InlineData(".B5", "Other", true, false, false, "between", false, true)]
    [InlineData(".B5", "Other", true, true, false, "between", true, true)]
    [InlineData(".N5", "Other", true, true, false, "not-between", true, false)]
    public Task Foreign1904DateGroupSortsWiderBlankDeniedBound(string relativeRef, string fixedOwner,
        bool grouped, bool calcProducer, bool tracked, string operation, bool allowBlank, bool relativeFirst)
        => VerifyForeignDateInterval(relativeRef, fixedOwner, grouped, calcProducer, tracked,
            operation, allowBlank, relativeFirst, true);

    [Theory]
    [InlineData(".B5", "Other", true, true, true, "between", false, true)]
    [InlineData(".N5", "Other", true, true, true, "not-between", false, false)]
    [InlineData(".B5", "Entry", true, true, false, "between", false, true)]
    [InlineData(".B5", "Other", false, true, true, "not-between", false, true)]
    [InlineData(".N5", "Other", false, true, true, "between", false, false)]
    [InlineData(".B5", "Entry", false, true, false, "between", false, false)]
    [InlineData(".N5", "Other", false, true, false, "not-between", true, false)]
    [InlineData(".B5", "Other", true, false, false, "not-between", false, false)]
    [InlineData(".B5", "Other", true, true, false, "between", true, true)]
    public Task DefaultDateGroupSortsWiderBlankDeniedForeignBound(string relativeRef, string fixedOwner,
        bool grouped, bool calcProducer, bool tracked, string operation, bool allowBlank, bool relativeFirst)
        => VerifyForeignDateInterval(relativeRef, fixedOwner, grouped, calcProducer, tracked,
            operation, allowBlank, relativeFirst, false);

    [Theory]
    [InlineData(".C5", "Other", true, true, true, "between", false, true)]
    [InlineData(".E5", "Other", true, true, true, "not-between", false, false)]
    [InlineData(".C5", "Entry", true, true, false, "between", false, true)]
    [InlineData(".C5", "Other", false, true, true, "not-between", false, true)]
    [InlineData(".E5", "Other", false, true, true, "between", false, false)]
    [InlineData(".C5", "Entry", false, true, false, "between", false, true)]
    [InlineData(".E5", "Other", false, true, false, "not-between", true, false)]
    [InlineData(".E5", "Other", true, false, false, "not-between", false, false)]
    [InlineData(".E5", "Other", true, true, false, "between", true, false)]
    public Task DefaultDateGroupSortsAdjacentBlankDeniedForeignBound(string relativeRef, string fixedOwner,
        bool grouped, bool calcProducer, bool tracked, string operation, bool allowBlank, bool relativeFirst)
        => VerifyForeignDateInterval(relativeRef, fixedOwner, grouped, calcProducer, tracked,
            operation, allowBlank, relativeFirst, false);

    private static async Task VerifyForeignDateInterval(string relativeRef, string fixedOwner, bool grouped,
        bool calcProducer, bool tracked, string operation, bool allowBlank, bool relativeFirst, bool date1904)
    {
        var epoch = date1904
            ? """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>"""
            : "";
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var local = $"[{relativeRef}]";
        var foreign = $"[${fixedOwner}.$B$1]";
        var (lower, upper) = relativeFirst ? (local, foreign) : (foreign, local);
        var rule = Rule("Interval", "date", $"-is-{operation}({lower},{upper})", allowBlank ? "true" : "false", "Entry.D5");
        var rows = """<table:table-row table:number-rows-repeated="4"><table:table-cell/></table:table-row>""" + BoundCell("Interval", false);
        if (grouped) { rows += BoundCell("Interval", false); }
        using var source = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal(grouped ? "D5:D6" : "D5", (string?)target.Attribute("sqref"));
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.Equal(date1904 ? "1" : "0", (string?)book.Descendants(ns + "workbookPr").Single().Attribute("date1904"));
            var names = book.Descendants(ns + "definedName").ToDictionary(element => (string?)element.Attribute("name") ?? "", element => element.Value);
            var firstFormula = Assert.Single(target.Elements(ns + "formula1")).Value;
            var prefix = !grouped ? date1904 ? "_OO.L" : "_OO.K"
                : !date1904 && (relativeRef is ".C5" or ".E5") ? "_OO.V"
                : "_OO.W";
            if (!tracked)
            {
                Assert.StartsWith(allowBlank
                    ? operation == "between" ? "IF(ISBLANK(D5),0," : "IF(ISBLANK(D5),1,"
                    : "IF(ISBLANK(D5),NA(),", firstFormula);
                Assert.DoesNotContain(names.Keys, name => name.StartsWith(prefix, StringComparison.Ordinal));
                return;
            }

            Assert.Equal(allowBlank ? "1" : "0", (string?)target.Attribute("allowBlank"));
            Assert.Equal(operation == "between" ? "between" : "notBetween", (string?)target.Attribute("operator"));
            var secondFormula = Assert.Single(target.Elements(ns + "formula2")).Value;
            Assert.Contains($"ISTEXT(INDIRECT({prefix}A1,0))+ISTEXT({prefix}F1)", firstFormula);
            Assert.Contains($"MIN(IFERROR(0+INDIRECT({prefix}A1,0),0),IFERROR(0+{prefix}F1,0))", firstFormula);
            Assert.Contains($"MAX(IFERROR(0+INDIRECT({prefix}A1,0),0),IFERROR(0+{prefix}F1,0))", secondFormula);
            Assert.True(firstFormula.Length < 255);
            Assert.True(secondFormula.Length < 255);
            Assert.Equal($"'Entry'!${relativeRef[1]}$5", names[prefix + "B1"]);
            Assert.Contains($"COLUMN({prefix}B1)", names[prefix + "DC1"]);
            Assert.Equal($"\"R[\"&{prefix}DR1&\"]C[\"&{prefix}DC1&\"]\"", names[prefix + "A1"]);
            Assert.Equal("_OdsOox.ValidationRange1", names[prefix + "F1"]);
            Assert.Equal("'Other'!$B$1", names["_OdsOox.ValidationRange1"]);
        });
    }

    [Theory]
    [InlineData(".C6", "Other", false)]
    [InlineData(".$B7", "Other", false)]
    [InlineData(".C7", "Entry", false)]
    [InlineData(".C7", "Other", true)]
    public async Task DefaultDateSingletonKeepsOrdinaryMappingBesideAnUntrackedInterval(string relative, string owner, bool allowBlank)
    {
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var singleton = Rule("Single", "date", "-is-between([.C5],[$Other.$B$1])", "false", "Entry.D5");
        var companion = Rule("Companion", "date", $"-is-between([{relative}],[${owner}.$B$1])",
            allowBlank ? "true" : "false", "Entry.D7");
        var rows = """<table:table-row table:number-rows-repeated="4"><table:table-cell/></table:table-row>"""
            + BoundCell("Single", false) + """<table:table-row><table:table-cell/></table:table-row>"""
            + BoundCell("Companion", false);
        using var source = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + singleton + companion
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var sheet = SpreadsheetPrintTests.Sheet(zip);
            var validations = sheet.Descendants(ns + "dataValidation").ToArray();
            Assert.Equal(["D5", "D7"], validations.Select(rule => (string?)rule.Attribute("sqref")));
            Assert.StartsWith("IF(ISBLANK(D5),NA(),INDEX(", validations[0].Element(ns + "formula1")?.Value);
            Assert.Equal("date", (string?)validations[1].Attribute("type"));
            var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            Assert.DoesNotContain(book.Descendants(ns + "definedName"), name =>
                ((string?)name.Attribute("name"))?.StartsWith("_OO.K", StringComparison.Ordinal) == true);
        });
    }

    [Theory]
    [InlineData("-is-between([.C5],[$Other.$B$1])", "between", true, true, "0")]
    [InlineData("-is-between([$Other.$B$1],[.E5])", "between", false, false, "NA()")]
    [InlineData("-is-not-between([.E5],[$Other.$B$1])", "notBetween", false, true, "NA()")]
    [InlineData("-is-not-between([.C5],[$Other.$B$1])", "notBetween", false, true, "NA()")]
    [InlineData("-is-not-between([$Other.$B$1],[.C5])", "notBetween", false, false, "NA()")]
    [InlineData("-is-not-between([$Other.$B$1],[.E5])", "notBetween", false, false, "NA()")]
    [InlineData("-is-not-between([$Other.$B$1],[.C5])", "notBetween", true, false, "1")]
    public async Task Native1904MixedDateSingletonKeepsIndependentNamesBesideAGroup(string source,
        string operation, bool allowBlank, bool relativeFirst, string blankValue)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var singleton = Rule("Single", "date", source, allowBlank ? "true" : "false", "Entry.D5");
        var group = Rule("Group", "date", "-is-between([.C7],[$Other.$B$1])", "false", "Entry.D7");
        var rows = """<table:table-row table:number-rows-repeated="4"><table:table-cell/></table:table-row>"""
            + BoundCell("Single", false) + """<table:table-row><table:table-cell/></table:table-row>"""
            + BoundCell("Group", false) + BoundCell("Group", false);
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + singleton + group
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal(["D5", "D7:D8"], native.Select(rule => (string?)rule.Attribute("sqref")));
        Assert.Equal(operation, (string?)native[0].Attribute("operator"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native[0].Attribute("allowBlank"));
        const string live = "IF(ISREF(_OO.SB1),INDEX(INDIRECT(ADDRESS(ROW()+_OO.SDR1,COLUMN()+_OO.SDC1,4)),1,1),#REF!)";
        const string fixedBound = "_OdsOox.ValidationRange1";
        var guard = $"IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),{blankValue},";
        var upper = relativeFirst ? fixedBound : live;
        if (!allowBlank && operation == "notBetween")
        {
            var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
            var names = book.Descendants(ns + "definedName")
                .ToDictionary(name => (string)name.Attribute("name")!, name => name.Value, StringComparer.Ordinal);
            Assert.Equal(fixedBound, names["_OO.SF1"]);
            Assert.Equal("\"R[\"&_OO.SDR1&\"]C[\"&_OO.SDC1&\"]\"", names["_OO.SA1"]);
            var lowerFormula = native[0].Element(ns + "formula1")?.Value;
            Assert.StartsWith(guard, lowerFormula, StringComparison.Ordinal);
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OO.SA1,0),0),IFERROR(0+_OO.SF1,0))",
                lowerFormula, StringComparison.Ordinal);
            Assert.Contains("MAX(IFERROR(0+INDIRECT(_OO.SA1,0),0),IFERROR(0+_OO.SF1,0))",
                native[0].Element(ns + "formula2")?.Value, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(guard + (relativeFirst ? live : fixedBound) + ")", native[0].Element(ns + "formula1")?.Value);
            Assert.Equal(allowBlank ? guard + upper + ")" : upper, native[0].Element(ns + "formula2")?.Value);
        }
        Assert.StartsWith("IF(ISBLANK(INDEX(INDIRECT(ADDRESS(ROW(),COLUMN(),4)),1,1)),NA(),IF(ISREF(_OO.MB1)",
            native[1].Element(ns + "formula1")?.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(".B5", "Other", false, false, "between", false, true)]
    [InlineData(".F4", "Other", false, true, "not-between", false, true)]
    [InlineData(".D3", "Other", true, false, "between", false, true)]
    [InlineData(".B5", "Other", true, true, "not-between", false, true)]
    [InlineData(".C5", "Entry", false, false, "between", false, false)]
    [InlineData(".F7", "Other", false, false, "not-between", false, false)]
    [InlineData(".B5", "Other", true, false, "between", true, false)]
    public async Task Native1904EarlierForeignBoundsTrackBothRecipientAxes(
        string relativeRef, string fixedOwner, bool grouped, bool relativeFirst, string operation, bool otherInterval, bool tracked)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var first = relativeFirst ? relativeRef : $"${fixedOwner}.$B$1";
        var second = relativeFirst ? $"${fixedOwner}.$B$1" : relativeRef;
        var prefix = """<table:table-row table:number-rows-repeated="5"><table:table-cell/></table:table-row>""";
        var rows = prefix + BoundCell("Earlier", false);
        if (grouped) { rows += BoundCell("Earlier", false); }
        var rule = Rule("Earlier", "date", $"-is-{operation}([{first}],[{second}])", "false", "Entry.D6");
        var controls = otherInterval
            ? Rule("Below", "date", "-is-between([.B11],[$Other.$B$1])", "true", "Entry.D10") : "";
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule + controls
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        if (relativeRef == ".F7")
        {
            using var strictOutput = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(input, strictOutput, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal("D6", Assert.Single(sink.Diagnostics).Cell);
            return;
        }
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var validation = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal(grouped ? "D6:D7" : "D6", (string?)validation.Attribute("sqref"));
        Assert.Equal("date", (string?)validation.Attribute("type"));
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName")
            .Where(name => (string?)name.Attribute("name") is { } identifier && identifier.StartsWith("_OO.E", StringComparison.Ordinal))
            .ToDictionary(name => (string)name.Attribute("name")!, name => name.Value, StringComparer.Ordinal);
        if (!tracked) { Assert.Empty(names); return; }
        Assert.Equal(9, names.Count);
        Assert.Equal($"'Entry'!${relativeRef[1]}${relativeRef[2..]}", names["_OO.EB1"]);
        Assert.StartsWith("ROW(_OO.EB1)-", names["_OO.EDR1"], StringComparison.Ordinal);
        Assert.StartsWith("COLUMN(_OO.EB1)-", names["_OO.EDC1"], StringComparison.Ordinal);
        Assert.Contains("MIN(IFERROR(0+INDIRECT(_OO.EA1,0),0),IFERROR(0+_OO.EF1,0))",
            validation.Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        Assert.Contains("MAX(IFERROR(0+INDIRECT(_OO.EA1,0),0),IFERROR(0+_OO.EF1,0))",
            validation.Element(ns + "formula2")?.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("local-first", true)]
    [InlineData("foreign-first", true)]
    [InlineData("exclusion-local-first", true)]
    [InlineData("exclusion-foreign-first", true)]
    [InlineData("second-bound-recipient", false)]
    [InlineData("repeated-recipient-row", false)]
    [InlineData("other-row-offset", false)]
    [InlineData("vertical-local-first", true)]
    [InlineData("exclusion-vertical-foreign-first", true)]
    [InlineData("mirrored-foreign-first", true)]
    [InlineData("exclusion-mirrored-local-first", true)]
    public Task Calc1904DateTracksOneBoundBlankDeniedLaterRowInterval(string shape, bool tracked)
        => Assert1904DateLaterRowInterval(shape, tracked, false);

    [Theory]
    [InlineData("inclusion-local-first")]
    [InlineData("inclusion-foreign-first")]
    [InlineData("mirrored-local-first")]
    [InlineData("mirrored-foreign-first")]
    public Task Calc1904DateKeepsNativeBlanksForOneBoundLaterRowInterval(string shape)
        => Assert1904DateLaterRowInterval(shape, true, true);

    [Theory]
    [InlineData("two-rows-left-local-first", true)]
    [InlineData("two-rows-left-foreign-first", true)]
    [InlineData("two-rows-right-local-first", true)]
    [InlineData("two-rows-right-foreign-first", true)]
    [InlineData("three-rows-right-local-first", false)]
    [InlineData("two-rows-one-column-right-local-first", true)]
    [InlineData("two-rows-one-column-right-foreign-first", true)]
    [InlineData("one-row-one-column-right-local-first", false)]
    [InlineData("three-rows-one-column-right-local-first", false)]
    [InlineData("three-rows-left-local-first", false)]
    [InlineData("two-rows-one-column-left-local-first", false)]
    public Task Calc1904DateKeepsNativeBlanksForQualifiedTwoRowOffset(string shape, bool tracked)
        => Assert1904DateLaterRowInterval(shape, tracked, true);

    private static async Task Assert1904DateLaterRowInterval(string shape, bool tracked, bool allowsBlank)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string blank = "<table:table-row><table:table-cell/></table:table-row>";
        const string prefix = """<table:table-row table:number-rows-repeated="7"><table:table-cell/></table:table-row>""";
        var exclusion = shape.StartsWith("exclusion-", StringComparison.Ordinal);
        var operation = exclusion ? "is-not-between" : "is-between";
        var relative = shape.Split('-') switch
        {
            ["vertical", ..] or ["exclusion", "vertical", ..] => "D10",
            ["mirrored", ..] or ["exclusion", "mirrored", ..] => "B9",
            ["two", "rows", "left", ..] => "B10",
            ["three", "rows", "left", ..] => "B11",
            ["two", "rows", "right", ..] => "F10",
            ["three", "rows", "right", ..] => "F11",
            ["one", "row", "one", "column", "right", ..] => "E9",
            ["two", "rows", "one", "column", "right", ..] => "E10",
            ["three", "rows", "one", "column", "right", ..] => "E11",
            ["two", "rows", "one", ..] => "C10",
            _ => "F9"
        };
        var endpoints = shape.EndsWith("foreign-first", StringComparison.Ordinal)
            ? $"[$Other.$B$1],[.{relative}]" : $"[.{relative}],[$Other.$B$1]";
        var formula = $"-{operation}({endpoints})";
        var target = Rule("Target", "date", formula, allowsBlank ? "true" : "false", "Entry.D8");
        var competing = Rule("Competing", "date", "-is-between([.F11],[$Other.$B$1])", "false", "Entry.D10");
        var recipient = BoundCell("Target", false);
        if (shape == "repeated-recipient-row")
        {
            recipient = recipient.Replace("<table:table-row>", """<table:table-row table:number-rows-repeated="2">""", StringComparison.Ordinal);
        }
        var rows = prefix + recipient;
        if (shape == "other-row-offset") { rows += blank + BoundCell("Competing", false); }
        var later = shape == "second-bound-recipient" ? BoundCell("Target", false) : blank;
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + target + competing
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows)
            + $"""<table:table table:name="Other">{later}</table:table>""");
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        if (tracked)
        {
            var diagnostic = Assert.Single(sink.Diagnostics);
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code);
            Assert.Equal("D8", diagnostic.Cell);
            var limit = exclusion
                ? "reject stored errors that Calc accepts outside this DATE interval"
                : "stored errors that Calc accepts in this DATE validation";
            Assert.Contains(limit, diagnostic.Message, StringComparison.Ordinal);
            Assert.Contains(allowsBlank || relative == "F9" ? "logical TRUE" : "logical values",
                diagnostic.Message, StringComparison.Ordinal);
        }
        else { Assert.Empty(sink.Diagnostics); }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var entryValidations = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        string[] entryRanges = shape switch
        {
            "repeated-recipient-row" => ["D8:D9"],
            "other-row-offset" => ["D8", "D10"],
            _ => ["D8"]
        };
        Assert.Equal(entryRanges, entryValidations.Select(rule => (string?)rule.Attribute("sqref")));
        var validation = entryValidations[0];
        var definedNames = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName")
            .ToDictionary(name => (string)name.Attribute("name")!, name => name.Value, StringComparer.Ordinal);
        var trackerNameCount = definedNames.Keys.Count(name => name.StartsWith("_OO.Q", StringComparison.Ordinal));
        var otherValidations = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml")
            .Descendants(ns + "dataValidation");

        if (shape == "second-bound-recipient")
        {
            var otherValidation = Assert.Single(otherValidations);
            Assert.Equal("D1", (string?)otherValidation.Attribute("sqref"));
            AssertOrdinaryInterval(otherValidation, "D1", "+1", "+2", false);
        }
        else { Assert.Empty(otherValidations); }

        if (!tracked)
        {
            Assert.Equal(0, trackerNameCount);
            var (rowOffset, columnOffset) = shape switch
            {
                "three-rows-left-local-first" => ("+3", "-2"),
                "two-rows-one-column-left-local-first" => ("+2", "-1"),
                "three-rows-right-local-first" => ("+3", "+2"),
                "one-row-one-column-right-local-first" => ("+1", "+1"),
                "three-rows-one-column-right-local-first" => ("+3", "+1"),
                _ => ("+1", "+2")
            };
            AssertOrdinaryInterval(validation, "D8", rowOffset, columnOffset, allowsBlank);
            if (shape == "other-row-offset")
            { AssertOrdinaryInterval(entryValidations[1], "D10", "+1", "+2", false); }
            return;
        }

        Assert.Equal("date", (string?)validation.Attribute("type"));
        Assert.Equal(exclusion ? "notBetween" : "between", (string?)validation.Attribute("operator"));
        Assert.Equal(allowsBlank ? "1" : "0", (string?)validation.Attribute("allowBlank"));

        if (allowsBlank)
        {
            Assert.Equal(0, trackerNameCount);
            var mirrored = relative[0] == 'B';
            var rectangle = mirrored ? $"'Entry'!$B$8:$D${relative[1..]}" : $"'Entry'!$D$8:${relative[0]}${relative[1..]}";
            var delta = mirrored ? $"1-COLUMNS({rectangle})" : $"COLUMNS({rectangle})-1";
            var bounds = $"IFERROR(N(INDIRECT(\"R[\"&(ROWS({rectangle})-1)&\"]C[\"&({delta})&\"]\",0)),0),"
                + "IFERROR(N('Other'!$B$1),0)";
            Assert.Equal($"MIN({bounds})", validation.Element(ns + "formula1")?.Value);
            Assert.Equal($"MAX({bounds})", validation.Element(ns + "formula2")?.Value);
            input.Position = 0;
            using var strictOutput = new MemoryStream();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
                input, strictOutput, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            return;
        }
        Assert.Equal(9, trackerNameCount);
        Assert.Equal($"'Entry'!${relative[0]}${relative[1..]}", definedNames["_OO.QB1"]);
        Assert.Contains("MIN(IFERROR(0+INDIRECT(_OO.QA1,0),0),IFERROR(0+_OO.QF1,0))",
            validation.Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        Assert.Contains("MAX(IFERROR(0+INDIRECT(_OO.QA1,0),0),IFERROR(0+_OO.QF1,0))",
            validation.Element(ns + "formula2")?.Value, StringComparison.Ordinal);
        Assert.StartsWith("IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),NA(),", validation.Element(ns + "formula1")?.Value,
            StringComparison.Ordinal);

        void AssertOrdinaryInterval(XElement actual, string recipient, string rowOffset, string columnOffset,
            bool allowBlank)
        {
            Assert.Equal("date", (string?)actual.Attribute("type"));
            Assert.Equal("between", (string?)actual.Attribute("operator"));
            Assert.Equal("0", (string?)actual.Attribute("allowBlank"));
            var lower = Assert.Single(actual.Elements(ns + "formula1")).Value;
            var upper = Assert.Single(actual.Elements(ns + "formula2")).Value;
            var guard = $"IF(ISBLANK({recipient}),{(allowBlank ? "0" : "NA()")},";
            Assert.StartsWith(guard + "INDEX(", lower, StringComparison.Ordinal);
            Assert.Contains($"ROW({recipient}){rowOffset}", lower, StringComparison.Ordinal);
            Assert.Contains($"COLUMN({recipient}){columnOffset}", lower, StringComparison.Ordinal);
            if (allowBlank)
            {
                Assert.StartsWith(guard, upper, StringComparison.Ordinal);
                Assert.EndsWith(")", upper, StringComparison.Ordinal);
                upper = upper[guard.Length..^1];
            }
            Assert.True(definedNames.TryGetValue(upper, out var fixedAddress), $"Missing fixed DATE bound {upper}.");
            Assert.Equal("'Other'!$B$1", fixedAddress);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Native1904MixedDateSingletonKeepsLegacyMappingWithAnEarlierRowDeclaration(bool bindEarlierRow)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var singleton = Rule("Single", "date", "-is-between([.C5],[$Other.$B$1])", "true", "Entry.D5");
        var earlier = Rule("Earlier", "date", "-is-between([.C5],[$Other.$B$1])", "true", "Entry.D6");
        var rows = """<table:table-row table:number-rows-repeated="4"><table:table-cell/></table:table-row>""" + BoundCell("Single", false);
        if (bindEarlierRow) { rows += BoundCell("Earlier", false) + BoundCell("Earlier", false); }
        else { rows += """<table:table-row table:number-rows-repeated="2"/>"""; }
        var wide = Rule("Wide", "date", "-is-not-between([.B8],[$Other.$B$1])", "false", "Entry.D8");
        rows += BoundCell("Wide", false);
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + singleton + earlier + wide
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").First();
        Assert.Equal("D5", (string?)native.Attribute("sqref"));
        Assert.Equal("0", (string?)native.Attribute("allowBlank"));
        Assert.StartsWith("IF(ISBLANK(D5),0,INDEX(", native.Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        var wideNative = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").Last();
        Assert.Equal("D8", (string?)wideNative.Attribute("sqref"));
        Assert.StartsWith("IF(ISBLANK(D8),NA(),INDEX(", wideNative.Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName"),
            name => (string?)name.Attribute("name") is { } identifier
                && (identifier.StartsWith("_OO.S", StringComparison.Ordinal) || identifier.StartsWith("_OO.L", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(false, "[$Entry.$B$3]", "[$Entry.$G$4]", 2, true)]
    [InlineData(true, "[$Entry.$B$3]", "[$Entry.$G$4]", 2, true)]
    [InlineData(false, "[$Entry.$B$3]", "[$Other.$G$4]", 2, true)]
    [InlineData(true, "[$Other.$G$4]", "[$Entry.$B$3]", 2, true)]
    [InlineData(false, "[.$B$3]", "[$Other.$G$4]", 2, false)]
    [InlineData(true, "[$Entry.$B$3]", "[$Other.$G$4]", 1, false)]
    [InlineData(false, "[$Entry.$B$12]", "[$Entry.$G$14]", 2, true)]
    [InlineData(true, "[$Other.$G$4]", "[$Entry.$B$12]", 2, true)]
    [InlineData(false, "[$Entry.$B$3]", "[$Entry.$G$14]", 2, true)]
    [InlineData(true, "[$Entry.$G$14]", "[$Entry.$B$3]", 2, true)]
    [InlineData(true, "[$Entry.$B$9]", "[$Entry.$G$14]", 2, false)]
    [InlineData(false, "[$Entry.$B$3]", "[$Entry.$G$8]", 2, false)]
    public async Task CalcFixedTimeIntervalKeepsDirectExplicitOwnerBoundsInGroups(
        bool date1904, string lower, string upper, int height, bool tracked)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string warning = "Excel's validation decisions after copies or bound edits have not been qualified.";
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var condition = Rule("Interval", "time", $"-is-between({lower},{upper})", "true", "Entry.D8");
        var rows = """<table:table-row table:number-rows-repeated="7"/>"""
            + BoundCell("Interval", false) + (height == 2 ? BoundCell("Interval", false) : "");
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "")
            + $"<table:content-validations>{condition}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows) + other);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strict = new MemoryStream();
        var attempt = SpreadsheetConverter.ConvertAsync(source, strict, new(UnsupportedContentHandling.Strict),
            budget, strictSink, CancellationToken.None);
        if (tracked)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => attempt);
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Contains(warning, Assert.Single(strictSink.Diagnostics).Message, StringComparison.Ordinal);
        }
        else { await attempt; }
        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(tracked, sink.Diagnostics.Any(d => d.Cell == "D8" && d.Message.Contains(warning, StringComparison.Ordinal)));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal(height == 2 ? "D8:D9" : "D8", (string?)rule.Attribute("sqref"));
        Assert.Equal("time", (string?)rule.Attribute("type"));
        Assert.Equal("between", (string?)rule.Attribute("operator"));
        Assert.Equal(tracked ? "1" : "0", (string?)rule.Attribute("allowBlank"));
        Assert.Null(zip.GetEntry("xl/worksheets/sheet3.xml"));
        if (tracked)
        {
            Assert.Equal([QualifiedBound(lower), QualifiedBound(upper)], rule.Elements().Select(q => q.Value));

            static string QualifiedBound(string address) => address switch
            {
                "[$Entry.$B$3]" => "'Entry'!$B$3",
                "[$Entry.$G$4]" => "'Entry'!$G$4",
                "[$Entry.$B$12]" => "'Entry'!$B$12",
                "[$Entry.$G$14]" => "'Entry'!$G$14",
                _ => "'Other'!$G$4"
            };
        }
        else { Assert.All(rule.Elements(), q => Assert.DoesNotContain("_OdsOox.T", q.Value, StringComparison.Ordinal)); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CalcFixedTimeStraddledExclusionKeepsOrdinaryBounds(bool date1904)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var condition = Rule("Interval", "time", "-is-not-between([$Entry.$B$3],[$Entry.$G$14])", "true", "Entry.D8");
        var rows = """<table:table-row table:number-rows-repeated="7"/>""" + BoundCell("Interval", false) + BoundCell("Interval", false);
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "")
            + $"<table:content-validations>{condition}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal("D8:D9", (string?)rule.Attribute("sqref"));
        Assert.Equal("notBetween", (string?)rule.Attribute("operator"));
        Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
        Assert.All(rule.Elements(), bound => Assert.Contains("_OdsOox.ValidationRange", bound.Value, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public async Task CalcFixedForeignTimeIntervalsShareLiveNumericBoundsAndKeepTheDateControl(
        bool date1904, bool calcProducer, bool foreignPair)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string otherSheets = """
            <table:table table:name="Low"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="High"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>
            """;
        const string low = "[$Low.$B$3]";
        var high = foreignPair ? "[$High.$D$4]" : "[$Low.$D$4]";
        var between = Rule("AllowedTime", "time", $"-is-between({low},{high})", "true", "Entry.D1");
        var outside = Rule("DeniedTime", "time", $"-is-not-between({high},{low})", "false", "Entry.D3");
        var date = Rule("Date", "date", "-is-between([$Low.$B$3],[$High.$D$4])", "true", "Entry.D5");
        var rows = BoundCell("AllowedTime", false) + BoundCell("AllowedTime", false)
            + BoundCell("DeniedTime", false) + BoundCell("DeniedTime", false)
            + BoundCell("Date", false) + BoundCell("Date", false);
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "")
            + "<table:content-validations>" + between + outside + date + "</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows) + otherSheets);
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        var selected = calcProducer;
        const string message = "Excel and Calc can disagree on whether a stored error is allowed in a recipient cell of this TIME validation.";
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strict = new MemoryStream();
        var attempt = SpreadsheetConverter.ConvertAsync(source, strict, new(UnsupportedContentHandling.Strict),
            budget, strictSink, CancellationToken.None);
        if (selected)
        {
            Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => attempt)).Failure);
            var first = Assert.Single(strictSink.Diagnostics);
            Assert.Equal(message, first.Message);
            Assert.Equal("D1", first.Cell);
        }
        else
        {
            await attempt;
            Assert.Empty(strictSink.Diagnostics);
        }

        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(selected ? new[] { "D1", "D3" } : [], sink.Diagnostics.Select(d => d.Cell));
        Assert.All(sink.Diagnostics, d => Assert.Equal(message, d.Message));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal(["D1:D2", "D3:D4", "D5:D6"], rules.Select(node => (string?)node.Attribute("sqref")));
        Assert.Equal(["time", "time", "date"], rules.Select(node => (string?)node.Attribute("type")));
        Assert.Equal(["between", "notBetween", "between"], rules.Select(node => (string?)node.Attribute("operator")));
        Assert.Equal(selected ? "1" : "0", (string?)rules[0].Attribute("allowBlank"));
        Assert.Equal("0", (string?)rules[1].Attribute("allowBlank"));
        Assert.DoesNotContain("_OdsOox.T00001", rules[2].Element(ns + "formula1")?.Value);
        if (!selected)
        {
            Assert.Null(zip.GetEntry("xl/worksheets/sheet4.xml"));
            return;
        }

        const string x = "INDEX(INDIRECT(ADDRESS(ROW(),COLUMN(),4)),1,1)";
        var equal = $"IF(_OdsOox.T00001T,--(IFERROR({x},0)=0),";
        var different = $"IF(_OdsOox.T00001T,{x},";
        Assert.Equal($"IF(ISBLANK({x}),0,{equal}_OdsOox.T00001L))", rules[0].Element(ns + "formula1")?.Value);
        Assert.Equal($"IF(ISBLANK({x}),0,{equal}_OdsOox.T00001H))", rules[0].Element(ns + "formula2")?.Value);
        Assert.Equal($"IF(ISBLANK({x}),NA(),{different}_OdsOox.T00001L))", rules[1].Element(ns + "formula1")?.Value);
        Assert.Equal(different + "_OdsOox.T00001H)", rules[1].Element(ns + "formula2")?.Value);
        var helper = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet4.xml");
        var firstBound = foreignPair ? "'High'!$D$4" : "'Low'!$B$3";
        var secondBound = foreignPair ? "'Low'!$B$3" : "'Low'!$D$4";
        var bounds = $"IFERROR(0+{firstBound},0),IFERROR(0+{secondBound},0)";
        Assert.Equal([$"MIN({bounds})", $"MAX({bounds})", $"ISTEXT({firstBound})+ISTEXT({secondBound})"],
            helper.Descendants(ns + "f").Select(node => node.Value));
        var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
        var names = book.Descendants(ns + "definedName")
            .Where(node => ((string?)node.Attribute("name"))?.StartsWith("_OdsOox.T", StringComparison.Ordinal) == true);
        Assert.Equal(["'_OdsOoxTemporal'!$D$1", "'_OdsOoxTemporal'!$E$1", "'_OdsOoxTemporal'!$F$1"],
            names.Select(node => node.Value));
        Assert.All(names, node => Assert.Equal("1", (string?)node.Attribute("hidden")));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task CalcMixedForeignTimeIntervalTracksTheRelativeAndFixedBounds(
        bool date1904, bool calcProducer)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string clock = """
            <table:table table:name="Clock"><table:table-row><table:table-cell/></table:table-row></table:table>
            """;
        const string empty = "<table:table-row><table:table-cell/></table:table-row>";
        var between = Rule("Between", "time", "-is-between([.E3],[$Clock.$B$4])", "false", "Entry.D3");
        var outside = Rule("Outside", "time", "-is-not-between([$Clock.$C$5],[.B5])", "false", "Entry.D5");
        var allowed = Rule("Allowed", "time", "-is-between([.E7],[$Clock.$B$4])", "true", "Entry.D7");
        var singleton = Rule("Single", "time", "-is-not-between([$Clock.$C$5],[.B9])", "false", "Entry.D9");
        var rows = empty + empty
            + BoundCell("Between", false) + BoundCell("Between", false)
            + BoundCell("Outside", false) + BoundCell("Outside", false)
            + BoundCell("Allowed", false) + BoundCell("Allowed", false)
            + BoundCell("Single", false);
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "")
            + "<table:content-validations>" + between + outside + allowed + singleton + "</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows) + clock);
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }

        const string message = "Excel and Calc can disagree on whether a stored error is allowed in a recipient cell of this TIME validation.";
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strict = new MemoryStream();
        var attempt = SpreadsheetConverter.ConvertAsync(source, strict, new(UnsupportedContentHandling.Strict),
            budget, strictSink, CancellationToken.None);
        if (calcProducer)
        {
            Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => attempt)).Failure);
            var first = Assert.Single(strictSink.Diagnostics);
            Assert.Equal(message, first.Message);
            Assert.Equal("D3", first.Cell);
        }
        else
        {
            await attempt;
            Assert.Empty(strictSink.Diagnostics);
        }

        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(calcProducer ? new[] { "D3", "D5" } : [], sink.Diagnostics.Select(warning => warning.Cell));
        Assert.All(sink.Diagnostics, warning => Assert.Equal(message, warning.Message));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal(["D3:D4", "D5:D6", "D7:D8", "D9"], rules.Select(node => (string?)node.Attribute("sqref")));
        Assert.All(rules, node => Assert.Equal("time", (string?)node.Attribute("type")));
        Assert.Equal(["between", "notBetween", "between", "notBetween"], rules.Select(node => (string?)node.Attribute("operator")));
        Assert.All(rules, node => Assert.Equal("0", (string?)node.Attribute("allowBlank")));
        Assert.StartsWith("IF(ISBLANK(D7),0,INDEX(", rules[2].Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        Assert.StartsWith("IF(ISBLANK(D9),NA(),_OdsOox.ValidationRange", rules[3].Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        var defined = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName")
            .ToDictionary(node => (string)node.Attribute("name")!, node => node.Value);
        if (!calcProducer)
        {
            Assert.DoesNotContain(defined.Keys, name => name.StartsWith("_OO.H", StringComparison.Ordinal));
            return;
        }

        const string caller = "INDEX(INDIRECT(ADDRESS(ROW(),COLUMN(),4)),1,1)";
        const string left1 = "INDIRECT(_OO.HA1,0)";
        const string left2 = "INDIRECT(_OO.HA2,0)";
        var betweenGuard = $"IF(ISTEXT({left1})+ISTEXT(_OO.HF1),--(IFERROR({caller},0)=0),";
        var outsideGuard = $"IF(ISTEXT({left2})+ISTEXT(_OO.HF2),{caller},";
        Assert.Equal($"IF(ISBLANK({caller}),NA(),{betweenGuard}MIN(IFERROR(0+{left1},0),IFERROR(0+_OO.HF1,0))))",
            rules[0].Element(ns + "formula1")?.Value);
        Assert.Equal($"{outsideGuard}MAX(IFERROR(0+{left2},0),IFERROR(0+_OO.HF2,0)))",
            rules[1].Element(ns + "formula2")?.Value);
        Assert.Equal("'Entry'!$E$3", defined["_OO.HB1"]);
        Assert.Equal("'Entry'!$B$5", defined["_OO.HB2"]);
        Assert.Equal("'Clock'!$B$4", defined[defined["_OO.HF1"]]);
        Assert.Equal("'Clock'!$C$5", defined[defined["_OO.HF2"]]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CalcAdjacentForeignTimeSingletonSortsOnlyWithCompatibleDeclarations(bool date1904, bool mixed)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string clock = """<table:table table:name="Clock"><table:table-row><table:table-cell/></table:table-row></table:table>""";
        const string prefix = """<table:table-row table:number-rows-repeated="4"><table:table-cell/></table:table-row>""";
        const string gap = """<table:table-row><table:table-cell/></table:table-row>""";
        var first = Rule("Inside", "time", "-is-between([$Clock.$B$4],[.C5])", "false", "Entry.D5");
        var second = Rule("Outside", "time", "-is-not-between([.E6],[$Clock.$B$4])", "false", "Entry.D6");
        var group = Rule("Group", "time", "-is-between([.C8],[$Clock.$B$4])", "false", "Entry.D8");
        var held = mixed ? Rule("Held", "time", "-is-between([.F10],[$Clock.$B$4])", "true", "Entry.D10") : "";
        var rows = prefix + BoundCell("Inside", false) + BoundCell("Outside", false) + gap
            + BoundCell("Group", false) + BoundCell("Group", false) + (mixed ? BoundCell("Held", false) : "");
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "") + "<table:content-validations>"
            + first + second + group + held + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + clock);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(mixed ? ["D8"] : new[] { "D5", "D6", "D8" }, sink.Diagnostics.Select(warning => warning.Cell));
        Assert.All(sink.Diagnostics, warning => Assert.Equal(
            "Excel and Calc can disagree on whether a stored error is allowed in a recipient cell of this TIME validation.", warning.Message));

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var validations = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal(mixed ? ["D5", "D6", "D8:D9", "D10"] : new[] { "D5", "D6", "D8:D9" },
            validations.Select(rule => (string?)rule.Attribute("sqref")));
        Assert.All(validations, rule => Assert.Equal("time", (string?)rule.Attribute("type")));
        var named = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName")
            .ToDictionary(name => (string)name.Attribute("name")!, name => name.Value, StringComparer.Ordinal);
        Assert.Equal("'Entry'!$C$8", named["_OO.HB1"]);
        if (mixed)
        {
            Assert.DoesNotContain(named.Keys, key => key.StartsWith("_OO.U", StringComparison.Ordinal));
            return;
        }

        Assert.Equal("'Entry'!$C$5", named["_OO.UB1"]);
        Assert.Equal("'Entry'!$E$6", named["_OO.UB2"]);
        Assert.Equal("'Clock'!$B$4", named[named["_OO.UF1"]]);
        Assert.Equal("'Clock'!$B$4", named[named["_OO.UF2"]]);
        Assert.Contains("MIN(IFERROR(0+INDIRECT(_OO.UA1,0),0),IFERROR(0+_OO.UF1,0))",
            validations[0].Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        Assert.Contains("MAX(IFERROR(0+INDIRECT(_OO.UA2,0),0),IFERROR(0+_OO.UF2,0))",
            validations[1].Element(ns + "formula2")?.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task CalcAdjacentTimeSingletonTracksDefaultCalendarBoundsBesideLegacyDateDeclarations(
        bool date1904, bool bindDates)
        => AssertCalcAdjacentTimeSingletonBounds(date1904, bindDates, null);

    [Theory]
    [InlineData("covered")]
    [InlineData("repeated")]
    public Task Calc1904AdjacentTimeSingletonHoldsForLegacyDateBoundOnALaterSheet(string laterDateBinding)
        => AssertCalcAdjacentTimeSingletonBounds(true, false, laterDateBinding);

    private static async Task AssertCalcAdjacentTimeSingletonBounds(
        bool date1904, bool bindDates, string? laterDateBinding)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string prefix = """<table:table-row table:number-rows-repeated="4"><table:table-cell/></table:table-row>""";
        const string gap = """<table:table-row><table:table-cell/></table:table-row>""";
        var clockRows = laterDateBinding switch
        {
            "covered" => """
                <table:table-row><table:table-cell table:number-columns-spanned="2"/>
                <table:covered-table-cell table:content-validation-name="OffsetDate"/></table:table-row>
                """,
            "repeated" => """
                <table:table-row table:number-rows-repeated="2">
                <table:table-cell table:number-columns-repeated="2" table:content-validation-name="OffsetDate"/>
                </table:table-row>
                """,
            _ => gap
        };
        var clock = $"""<table:table table:name="Clock">{clockRows}</table:table>""";
        var first = Rule("Inside", "time", "-is-between([$Clock.$B$4],[.C5])", "false", "Entry.D5");
        var nearest = Rule("NearestDate", "date", "-is-not-between([$Clock.$B$7],[.E7])", "true", "Entry.D7");
        var offset = Rule("OffsetDate", "date", "-is-between([.F9],[$Clock.$B$8])", "true", "Entry.D8");
        var unused = Rule("UnusedDate", "date", "-is-between([.F11],[$Clock.$B$9])", "true", "Entry.D9");
        var group = Rule("Group", "time", "-is-between([.C10],[$Clock.$B$4])", "false", "Entry.D10");
        var dates = bindDates ? BoundCell("NearestDate", false) + BoundCell("OffsetDate", false) : gap + gap;
        var rows = prefix + BoundCell("Inside", false) + gap + dates + gap
            + BoundCell("Group", false) + BoundCell("Group", false);
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "") + "<table:content-validations>"
            + first + nearest + unused + offset + group + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + clock);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal(bindDates ? ["D5", "D7", "D8", "D10:D11"] : new[] { "D5", "D10:D11" },
            rules.Select(rule => (string?)rule.Attribute("sqref")));
        Assert.Equal("time", (string?)rules[0].Attribute("type"));
        var singleton = rules[0].Element(ns + "formula1")!.Value;
        var tracked = !date1904 || !bindDates && laterDateBinding is null;
        if (!tracked)
        {
            Assert.DoesNotContain("_OO.U", singleton, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("MIN(IFERROR(0+INDIRECT(_OO.UA1,0),0),IFERROR(0+_OO.UF1,0))",
                singleton, StringComparison.Ordinal);
        }
        if (laterDateBinding is not null)
        {
            var laterRules = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "dataValidation");
            var laterRule = Assert.Single(laterRules);
            Assert.Equal("date", (string?)laterRule.Attribute("type"));
            Assert.Equal(laterDateBinding == "covered" ? "B1" : "A1:B2", (string?)laterRule.Attribute("sqref"));
        }
        Assert.Contains("MIN(IFERROR(0+INDIRECT(_OO.HA1,0),0),IFERROR(0+_OO.HF1,0))",
            rules[^1].Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        if (bindDates)
        {
            var adjacentDate = rules[1];
            var laterDate = rules[2];
            Assert.Equal("date", (string?)adjacentDate.Attribute("type"));
            Assert.Equal("notBetween", (string?)adjacentDate.Attribute("operator"));
            Assert.Equal("date", (string?)laterDate.Attribute("type"));
            Assert.Equal("between", (string?)laterDate.Attribute("operator"));
            AssertFallbackDate(adjacentDate);
            if (date1904)
            {
                Assert.Equal("1", (string?)laterDate.Attribute("allowBlank"));
                const string rectangle = "'Entry'!$D$8:$F$9";
                var bounds = $"IFERROR(N(INDIRECT(\"R[\"&(ROWS({rectangle})-1)&\"]C[\"&(COLUMNS({rectangle})-1)&\"]\",0)),0),"
                    + "IFERROR(N('Clock'!$B$8),0)";
                Assert.Equal($"MIN({bounds})", laterDate.Element(ns + "formula1")?.Value);
                Assert.Equal($"MAX({bounds})", laterDate.Element(ns + "formula2")?.Value);
            }
            else { AssertFallbackDate(laterDate); }
        }
        var dateWarnings = sink.Diagnostics.Where(diagnostic => diagnostic.Cell is "D7" or "D8");
        if (date1904 && bindDates)
        {
            var warning = Assert.Single(dateWarnings);
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, warning.Code);
            Assert.Equal("D8", warning.Cell);
            Assert.Contains("logical TRUE and stored errors", warning.Message, StringComparison.Ordinal);
            Assert.Contains("first day of the 1904 date system", warning.Message, StringComparison.Ordinal);
        }
        else { Assert.Empty(dateWarnings); }

        static void AssertFallbackDate(XElement rule)
        {
            Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
            Assert.All(rule.Elements(), formula =>
            {
                Assert.StartsWith("IF(ISBLANK(", formula.Value, StringComparison.Ordinal);
                Assert.DoesNotContain("_OO.U", formula.Value, StringComparison.Ordinal);
            });
        }

        var named = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName")
            .ToDictionary(name => (string)name.Attribute("name")!, name => name.Value, StringComparer.Ordinal);
        Assert.Equal("'Entry'!$C$10", named["_OO.HB1"]);
        if (!tracked)
        {
            Assert.DoesNotContain(named.Keys, name => name.StartsWith("_OO.U", StringComparison.Ordinal));
            Assert.DoesNotContain(sink.Diagnostics, diagnostic => diagnostic.Cell == "D5"
                && diagnostic.Message.Contains("stored error", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal("'Entry'!$C$5", named["_OO.UB1"]);
            Assert.Equal("'Clock'!$B$4", named[named["_OO.UF1"]]);
            Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Cell == "D5"
                && diagnostic.Message.Contains("stored error", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task CalcMixedForeignTimeRectanglesTrackOnlyDisjointBounds(
        bool date1904, bool calcProducer)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string clock = """
            <table:table table:name="Clock"><table:table-row><table:table-cell/></table:table-row></table:table>
            """;
        const string empty = "<table:table-row><table:table-cell/></table:table-row>";
        var between = Rule("Between", "time", "-is-between([.A3],[$Clock.$B$4])", "false", "Entry.D3");
        var outside = Rule("Outside", "time", "-is-not-between([$Clock.$C$5],[.G5])", "false", "Entry.D5");
        var overlap = Rule("Overlap", "time", "-is-between([.E7],[$Clock.$B$4])", "false", "Entry.D7");
        var allowed = Rule("Allowed", "time", "-is-not-between([$Clock.$C$5],[.A9])", "true", "Entry.D9");
        var horizontal = Rule("OneRow", "time", "-is-between([.A11],[$Clock.$B$4])", "false", "Entry.D11");
        var oneColumn = Rule("OneColumn", "time", "-is-between([.E12],[$Clock.$B$4])", "false", "Entry.D12");
        var rows = empty + empty
            + BoundCell("Between", true) + BoundCell("Between", true)
            + BoundCell("Outside", true) + BoundCell("Outside", true)
            + BoundCell("Overlap", true) + BoundCell("Overlap", true)
            + BoundCell("Allowed", true) + BoundCell("Allowed", true) + BoundCell("OneRow", true)
            + BoundCell("OneColumn", false) + BoundCell("OneColumn", false);
        using var source = SpreadsheetStyleTests.Package("", "", (date1904 ? epoch : "")
            + "<table:content-validations>" + between + outside + overlap + allowed + horizontal + oneColumn
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + clock);
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }

        const string message = "Excel can reject logical FALSE or stored errors that Calc accepts in this TIME validation. Calc can make different decisions in the converted workbook immediately after a fixed foreign bound is deleted and before reopening.";
        const string oneColumnMessage = "Excel and Calc can disagree on whether a stored error is allowed in a recipient cell of this TIME validation.";
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        using var strict = new MemoryStream();
        var attempt = SpreadsheetConverter.ConvertAsync(source, strict, new(UnsupportedContentHandling.Strict),
            budget, strictSink, CancellationToken.None);
        if (calcProducer)
        {
            Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => attempt)).Failure);
            var first = Assert.Single(strictSink.Diagnostics);
            Assert.Equal(("D3", message), (first.Cell, first.Message));
        }
        else
        {
            await attempt;
            Assert.Empty(strictSink.Diagnostics);
        }

        source.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(calcProducer ? new[] { "D3", "D5", "D12" } : [], sink.Diagnostics.Select(warning => warning.Cell));
        Assert.Equal(calcProducer ? new[] { message, message, oneColumnMessage } : [],
            sink.Diagnostics.Select(warning => warning.Message));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal(["D3:E4", "D5:E6", "D7:E8", "D9:E10", "D11:E11", "D12:D13"],
            rules.Select(node => (string?)node.Attribute("sqref")));
        Assert.All(rules, node => Assert.Equal("time", (string?)node.Attribute("type")));
        Assert.All(rules, node => Assert.Equal("0", (string?)node.Attribute("allowBlank")));
        var formulas = rules.Select(node => node.Element(ns + "formula1")!.Value).ToArray();
        var defined = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName")
            .ToDictionary(node => (string)node.Attribute("name")!, node => node.Value);
        if (!calcProducer)
        {
            Assert.DoesNotContain(defined.Keys, name => name.StartsWith("_OO.", StringComparison.Ordinal));
            return;
        }

        const string caller = "INDEX(INDIRECT(ADDRESS(ROW(),COLUMN(),4)),1,1)";
        const string local1 = "INDIRECT(_OO.JA1,0)";
        const string local2 = "INDIRECT(_OO.JA2,0)";
        Assert.Equal($"IF(ISBLANK({caller}),NA(),IF(ISTEXT({local1})+ISTEXT(_OO.JF1),--(IFERROR({caller},0)=0),MIN(IFERROR(0+{local1},0),IFERROR(0+_OO.JF1,0))))", formulas[0]);
        var useLogical = $"IF(ISLOGICAL(_OO.JV1),NOT(_OO.JV1)*ISBLANK({local1})*ISNUMBER(_OO.JF1),0)";
        var upper = $"IF(ISTEXT({local1})+ISTEXT(_OO.JF1),--(IFERROR(_OO.JV1,0)=0),IF({useLogical},_OO.JV1,MAX(IFERROR(0+{local1},0),IFERROR(0+_OO.JF1,0))))";
        Assert.Equal(upper, rules[0].Element(ns + "formula2")?.Value);
        Assert.True(upper.Length + 1 <= 255);
        Assert.Equal(caller, defined["_OO.JV1"]);
        const string numericLocal = $"IFERROR(0+{local2},0)";
        const string numericForeign = "IFERROR(0+_OO.JF2,0)";
        Assert.Equal($"IF(ISBLANK({caller}),NA(),IF(ISTEXT({local2})+ISTEXT(_OO.JF2),{caller},MIN({numericLocal},{numericForeign})))",
            formulas[1]);
        var within = $"IF(ISLOGICAL(_OO.JV2),SIGN({numericLocal}-_OO.JV2)*SIGN({numericForeign}-_OO.JV2)<=0,0)";
        Assert.Equal($"IF(ISTEXT({local2})+ISTEXT(_OO.JF2)+{within},_OO.JV2,MAX({numericLocal},{numericForeign}))",
            rules[1].Element(ns + "formula2")?.Value);
        Assert.Equal(caller, defined["_OO.JV2"]);
        Assert.All(formulas[2..5], value => Assert.DoesNotContain("_OO.J", value));
        Assert.Contains("_OO.HA1", formulas[5], StringComparison.Ordinal);
        Assert.Equal("'Entry'!$A$3", defined["_OO.JB1"]);
        Assert.Equal("'Entry'!$G$5", defined["_OO.JB2"]);
        Assert.Equal("'Clock'!$B$4", defined[defined["_OO.JF1"]]);
        Assert.Equal("'Clock'!$C$5", defined[defined["_OO.JF2"]]);
    }

    [Theory]
    [InlineData("[$Entry.$B$4]")]
    [InlineData("[$Clock.$B$3]")]
    public async Task ForeignTimeIntervalsKeepRecipientAndIdenticalEndpointFallbacks(string second)
    {
        const string clock = """
            <table:table table:name="Clock"><table:table-row><table:table-cell/></table:table-row></table:table>
            """;
        var bounds = Rule("ClockRange", "time", $"-is-between([$Clock.$B$3],{second})", "true", "Entry.D1");
        var rows = BoundCell("ClockRange", true) + BoundCell("ClockRange", true);
        using var source = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{bounds}</table:content-validations>"
            + SpreadsheetValidationTests.Table(rows) + clock);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var ns = SpreadsheetPrintTests.S;
            var target = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
            Assert.Equal("time", (string?)target.Attribute("type"));
            Assert.Equal("0", (string?)target.Attribute("allowBlank"));
            Assert.DoesNotContain("_OdsOox.T", target.Value);
            Assert.Null(zip.GetEntry("xl/worksheets/sheet3.xml"));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Native1904SameSideColumnDateIntervalsKeepDisjointRectangles(bool calcProducer)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var definitions = Rule("Above", "date", "-is-not-between([.D5],[.D2])", "true", "Entry.D8")
            + Rule("Below", "date", "-is-not-between([.D18],[.D15])", "false", "Entry.D12")
            + Rule("Near", "date", "-is-not-between([.D19],[.D17])", "true", "Entry.D20")
            + Rule("Inside", "date", "-is-between([.D24],[.D27])", "true", "Entry.D30");
        var rows = EmptyRows(7) + BoundCell("Above", true) + BoundCell("Above", true)
            + EmptyRows(2) + BoundCell("Below", false) + BoundCell("Below", false)
            + EmptyRows(6) + BoundCell("Near", true) + BoundCell("Near", true)
            + EmptyRows(8) + BoundCell("Inside", false) + BoundCell("Inside", false);
        using var source = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + definitions
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        if (calcProducer)
        {
            MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        }
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal(["D8:E9", "D12:D13", "D20:E21", "D30:D31"], rules.Select(node => (string?)node.Attribute("sqref")));
        Assert.Equal(["notBetween", "notBetween", "notBetween", "between"], rules.Select(node => (string?)node.Attribute("operator")));
        Assert.Equal(calcProducer ? ["1", "0", "0", "0"] : ["0", "0", "0", "0"], rules.Select(node => (string?)node.Attribute("allowBlank")));
        Assert.All(rules, node => Assert.Equal("date", (string?)node.Attribute("type")));
        var formulas = rules.Select(node => node.Element(ns + "formula1")?.Value).ToArray();
        Assert.DoesNotContain("_OdsOox.T", formulas[2]);
        Assert.DoesNotContain("_OdsOox.T", formulas[3]);
        if (!calcProducer)
        {
            Assert.Null(zip.GetEntry("xl/worksheets/sheet2.xml"));
            Assert.All(formulas, value => Assert.DoesNotContain("_OdsOox.T", value));
            return;
        }
        Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00001,0),0),IFERROR(0+INDIRECT(_OdsOox.T00002,0),0)", formulas[0]);
        Assert.Contains("MIN(IFERROR(0+INDIRECT(_OdsOox.T00003,0),0),IFERROR(0+INDIRECT(_OdsOox.T00004,0),0)", formulas[1]);
        var helper = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
        Assert.Equal(["R[-6]C[0]", "R[-3]C[0]", "R[3]C[0]", "R[6]C[0]"],
            helper.Descendants(ns + "v").Select(value => value.Value));

        static string EmptyRows(int count)
            => $"""<table:table-row table:number-rows-repeated="{count}"><table:table-cell/></table:table-row>""";
    }

    [Fact]
    public async Task CalcFixedForeignTimeRectangleUsesTheCurrentCellAndKeepsSingleRowFallback()
    {
        const string otherSheets = """
            <table:table table:name="Low"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>
            <table:table table:name="High"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>
            """;
        const string absolutePair = "-is-not-between([$High.$D$4],[$Low.$B$3])";
        var rectangle = Rule("Rectangle", "time", absolutePair, "true", "Entry.D1");
        var singleRow = Rule("Horizontal", "time", absolutePair, "true", "Entry.D3");
        var rows = BoundCell("Rectangle", true) + BoundCell("Rectangle", true) + BoundCell("Horizontal", true);
        using var source = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + rectangle + singleRow
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + otherSheets);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        const string message = "Excel and Calc can disagree on whether a stored error is allowed in a recipient cell of this TIME validation.";
        using var strict = new MemoryStream();
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, strict,
            new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(message, Assert.Single(strictSink.Diagnostics).Message);

        source.Position = 0;
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("D1", warning.Cell);
        Assert.Equal(message, warning.Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var rules = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToArray();
        Assert.Equal(["D1:E2", "D3:E3"], rules.Select(node => (string?)node.Attribute("sqref")));
        Assert.Equal(["1", "0"], rules.Select(node => (string?)node.Attribute("allowBlank")));
        Assert.All(rules, node =>
        {
            Assert.Equal("time", (string?)node.Attribute("type"));
            Assert.Equal("notBetween", (string?)node.Attribute("operator"));
        });
        const string caller = "INDEX(INDIRECT(ADDRESS(ROW(),COLUMN(),4)),1,1)";
        const string text = "_OdsOox.T00001T";
        Assert.Equal($"IF(ISBLANK({caller}),1,IF({text},{caller},_OdsOox.T00001L))", rules[0].Element(ns + "formula1")?.Value);
        Assert.Equal($"IF(ISBLANK({caller}),1,IF({text},{caller},_OdsOox.T00001H))", rules[0].Element(ns + "formula2")?.Value);
        Assert.StartsWith("IF(ISBLANK(D3),1,_OdsOox.ValidationRange", rules[1].Element(ns + "formula1")?.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-is-between([$Entry.$A$1],[$Other.$B$1])", "between", true, false, "0")]
    [InlineData("-is-between([$Other.$B$1],[$Entry.$A$1])", "between", false, true, "NA()")]
    [InlineData("-is-not-between([$Entry.$A$1],[$Other.$B$1])", "notBetween", false, false, "NA()")]
    [InlineData("-is-not-between([$Other.$B$1],[$Entry.$A$1])", "notBetween", true, true, "1")]
    public async Task DefaultDateAbsolutePairChecksBlanksAtTheRecipient(string source, string operation,
        bool allowBlank, bool grouped, string blankValue)
    {
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var rule = Rule("Pair", "date", source, allowBlank ? "true" : "false", "Entry.D1");
        var rows = BoundCell("Pair", false) + (grouped ? BoundCell("Pair", false) : "");
        using var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal(grouped ? "D1:D2" : "D1", (string?)native.Attribute("sqref"));
        Assert.Equal(operation, (string?)native.Attribute("operator"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native.Attribute("allowBlank"));
        const string destination = "INDIRECT(ADDRESS(ROW(),COLUMN(),4))";
        var caller = grouped ? "INDEX(" + destination + ",1,1)" : destination;
        var guard = $"IF(ISBLANK({caller}),{blankValue},";
        Assert.Equal(guard + "_OdsOox.ValidationRange1)", native.Element(ns + "formula1")?.Value);
        Assert.Equal(allowBlank ? guard + "_OdsOox.ValidationRange2)" : "_OdsOox.ValidationRange2",
            native.Element(ns + "formula2")?.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DefaultDateAbsolutePairPreservesPriorMappingWhenARelativeIntervalIsDeclared(bool bindRelative)
    {
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var pair = Rule("Pair", "date", "-is-between([$Entry.$A$1],[$Other.$B$1])", "true", "Entry.D1");
        var relative = Rule("Relative", "date", "-is-between([.C2],[.E2])", "true", "Entry.D2");
        var rows = BoundCell("Pair", false) + (bindRelative ? BoundCell("Relative", false) : "");
        using var input = SpreadsheetStyleTests.Package("", "", "<table:content-validations>" + pair + relative
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").First();
        Assert.Equal("D1", (string?)native.Attribute("sqref"));
        Assert.Equal("0", (string?)native.Attribute("allowBlank"));
        Assert.Equal("IF(ISBLANK(D1),0,_OdsOox.ValidationRange1)", native.Element(ns + "formula1")?.Value);
        Assert.Equal("IF(ISBLANK(D1),0,_OdsOox.ValidationRange2)", native.Element(ns + "formula2")?.Value);
    }

    [Theory]
    [InlineData("-is-between([$Entry.$A$1],[$Other.$B$1])", "between", true, "'Entry'!$A$1", "'Other'!$B$1", "0")]
    [InlineData("-is-between([$Other.$B$1],[$Entry.$A$1])", "between", false, "'Other'!$B$1", "'Entry'!$A$1", "NA()")]
    [InlineData("-is-not-between([$Entry.$A$2],[$Entry.$A$1])", "notBetween", true, "'Entry'!$A$2", "'Entry'!$A$1", "1")]
    [InlineData("-is-not-between([$Entry.$A$1],[$Other.$B$1])", "notBetween", false, "'Entry'!$A$1", "'Other'!$B$1", "NA()")]
    public async Task Native1904DateIntervalKeepsBothAbsoluteBoundsAcrossGroupedCells(string source,
        string operation, bool allowBlank, string lower, string upper, string blankValue)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string other = """<table:table table:name="Other"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>""";
        var rule = Rule("Pair", "date", source, allowBlank ? "true" : "false", "Entry.D1");
        var rows = BoundCell("Pair", true) + BoundCell("Pair", true);
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + other);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        var defined = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName").ToArray();
        Assert.Equal([lower, upper], defined.Select(name => name.Value));
        Assert.All(defined, name => Assert.Equal("1", (string?)name.Attribute("hidden")));
        Assert.Equal("date", (string?)native.Attribute("type"));
        Assert.Equal(operation, (string?)native.Attribute("operator"));
        Assert.Equal("D1:E2", (string?)native.Attribute("sqref"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native.Attribute("allowBlank"));
        var guard = $"IF(ISBLANK(INDEX(INDIRECT(ADDRESS(ROW(),COLUMN(),4)),1,1)),{blankValue},";
        Assert.Equal(guard + "_OdsOox.ValidationRange1)", native.Element(ns + "formula1")?.Value);
        Assert.Equal(allowBlank ? guard + "_OdsOox.ValidationRange2)" : "_OdsOox.ValidationRange2",
            native.Element(ns + "formula2")?.Value);
    }

    [Theory]
    [InlineData("-is-between([$Entry.$B$1],1.25)", "between", true, "_OdsOox.ValidationRange1", "1.25", "0")]
    [InlineData("-is-between(1,[$Entry.$B$1])", "between", false, "1", "_OdsOox.ValidationRange1", "NA()")]
    [InlineData("-is-not-between([$Entry.$B$1],43831.25)", "notBetween", false, "_OdsOox.ValidationRange1", "43831.25", "NA()")]
    [InlineData("-is-not-between(1.5,[$Entry.$B$1])", "notBetween", true, "1.5", "_OdsOox.ValidationRange1", "1")]
    public async Task Native1904DateLaterIntervalKeepsItsAbsoluteBoundAcrossGroupedCells(string source,
        string operation, bool allowBlank, string lower, string upper, string blankValue)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rule = Rule("Mixed", "date", source, allowBlank ? "true" : "false", "Entry.D1");
        var rows = BoundCell("Mixed", true) + BoundCell("Mixed", true);
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        var defined = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName"));
        Assert.Equal("'Entry'!$B$1", defined.Value);
        Assert.Equal("date", (string?)native.Attribute("type"));
        Assert.Equal(operation, (string?)native.Attribute("operator"));
        Assert.Equal("D1:E2", (string?)native.Attribute("sqref"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native.Attribute("allowBlank"));
        var guard = $"IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),{blankValue},";
        Assert.Equal(guard + lower + ")", native.Element(ns + "formula1")?.Value);
        Assert.Equal(allowBlank ? guard + upper + ")" : upper, native.Element(ns + "formula2")?.Value);
    }

    [Fact]
    public async Task Native1904DateIntervalKeepsTheOriginalGuardOutsideTheMixedBoundLimit()
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string guard = "IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),0,";
        var exact = "1." + new string('0', 255 - guard.Length - 4) + "5";
        var tooLong = exact + "0";
        var rules = string.Concat(
            Rule("Exact", "date", "-is-between([$Entry.$A$1]," + exact + ")", "true", "Entry.D1"),
            Rule("TooLong", "date", "-is-between([$Entry.$A$1]," + tooLong + ")", "true", "Entry.D2"),
            Rule("Implicit", "date", "-is-between([.$A$1],1.25)", "true", "Entry.D3"),
            Rule("Grouped", "date", "-is-between([$Entry.$A$1]," + tooLong + ")", "true", "Entry.D4"),
            Rule("DatesOnlyDeny", "date", "-is-between(43830.75,43832.25)", "false", "Entry.D5"),
            Rule("DatesOnlyAllow", "date", "-is-between(43830.75,43832.25)", "true", "Entry.D6"));
        var rows = string.Concat(BoundCell("Exact", false), BoundCell("TooLong", false),
            BoundCell("Implicit", false), BoundCell("Grouped", true),
            BoundCell("DatesOnlyDeny", false), BoundCell("DatesOnlyAllow", false));
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rules
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var validations = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").ToDictionary(
            r => (string?)r.Attribute("sqref") ?? "", r => r);
        var formula = validations["D1"].Element(ns + "formula2")?.Value ?? "";
        Assert.Equal(255, formula.Length);
        Assert.Equal(guard + exact + ")", formula);
        Assert.Equal("IF(ISBLANK(D2),0," + tooLong + ")", validations["D2"].Element(ns + "formula2")?.Value);
        Assert.Equal("0", (string?)validations["D2"].Attribute("allowBlank"));
        Assert.Equal("IF(ISBLANK(D3),0,1.25)", validations["D3"].Element(ns + "formula2")?.Value);
        Assert.Equal("IF(ISBLANK(D4),0," + tooLong + ")", validations["D4:E4"].Element(ns + "formula2")?.Value);
        Assert.Equal("0", (string?)validations["D4:E4"].Attribute("allowBlank"));
        Assert.Equal("IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),NA(),43830.75)", validations["D5"].Element(ns + "formula1")?.Value);
        Assert.Equal("43832.25", validations["D5"].Element(ns + "formula2")?.Value);
        Assert.Equal("43830.75", validations["D6"].Element(ns + "formula1")?.Value);
        Assert.Equal("1", (string?)validations["D6"].Attribute("allowBlank"));
    }

    [Theory]
    [InlineData("=0", "equal", false, "0")]
    [InlineData(">0.5", "greaterThan", false, "0.5")]
    [InlineData("<=0.5", "lessThanOrEqual", true, "0.5")]
    [InlineData(">=43831.25", "greaterThanOrEqual", false, "43831.25")]
    public async Task Native1904DateLiteralComparisonKeepsItsBlankGuardOnTheCaller(string source, string operation,
        bool allowBlank, string threshold)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rule = Rule("Epoch", "date", source, allowBlank ? "true" : "false", "Entry.D1");
        var rows = BoundCell("Epoch", true) + BoundCell("Epoch", true);
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal("1", (string?)SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml")
            .Descendants(ns + "workbookPr").Single().Attribute("date1904"));
        Assert.Equal("date", (string?)native.Attribute("type"));
        Assert.Equal(operation, (string?)native.Attribute("operator"));
        Assert.Equal("D1:E2", (string?)native.Attribute("sqref"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native.Attribute("allowBlank"));
        var formula = allowBlank ? threshold : $"IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),NA(),{threshold})";
        Assert.Equal(formula, native.Element(ns + "formula1")?.Value);
    }

    [Fact]
    public async Task Native1904DateFirstDayBlankGuardFitsTheNativeLimit()
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string guard = "IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),NA(),";
        var literal = "0.5" + new string('0', 255 - guard.Length - 4);
        var rules = Rule("Exact", "date", "=" + literal, "false", "Entry.D1")
            + Rule("Overlong", "date", "=" + literal + "0", "false", "Entry.D2");
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rules
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(BoundCell("Exact", false) + BoundCell("Overlong", false)));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Cell == "D2");
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal("D1", (string?)native.Attribute("sqref"));
        var formula = native.Element(ns + "formula1")?.Value ?? "";
        Assert.Equal(255, formula.Length);
        Assert.Equal(guard + literal + ")", formula);
    }

    [Theory]
    [InlineData("0.75,0.125", "between", false, "0.125", "0.75")]
    [InlineData("0.25,1.5", "between", true, "0.25", "1.5")]
    [InlineData("0.75,-0", "notBetween", false, "-0", "0.75")]
    [InlineData("+0,-0", "notBetween", true, "+0", "-0")]
    public async Task Native1904DateFirstDayIntervalKeepsBothBoundsAcrossGroupedCells(string bounds, string operation,
        bool allowBlank, string lower, string upper)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var stem = operation == "between" ? "-is-between(" : "-is-not-between(";
        var rule = Rule("Epoch", "date", stem + bounds + ")", allowBlank ? "true" : "false", "Entry.D1");
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(BoundCell("Epoch", true) + BoundCell("Epoch", true)));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal("date", (string?)native.Attribute("type"));
        Assert.Equal(operation, (string?)native.Attribute("operator"));
        Assert.Equal("D1:E2", (string?)native.Attribute("sqref"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native.Attribute("allowBlank"));
        var formula = allowBlank ? lower : $"IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),NA(),{lower})";
        Assert.Equal(formula, native.Element(ns + "formula1")?.Value);
        Assert.Equal(upper, native.Element(ns + "formula2")?.Value);
    }

    [Theory]
    [InlineData("-is-between(0.5,[$Entry.$B$1])", "between", false, "0.5", "_OdsOox.ValidationRange1", "NA()")]
    [InlineData("-is-between([$Entry.$B$1],+0)", "between", true, "_OdsOox.ValidationRange1", "+0", "0")]
    [InlineData("-is-not-between(-0,[$Entry.$B$1])", "notBetween", true, "-0", "_OdsOox.ValidationRange1", "1")]
    [InlineData("-is-not-between([$Entry.$B$1],0.5)", "notBetween", false, "_OdsOox.ValidationRange1", "0.5", "NA()")]
    public async Task Native1904DateFirstDayIntervalKeepsAnAbsoluteBoundAndCaller(string source, string operation,
        bool allowBlank, string lower, string upper, string blankValue)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rule = Rule("Epoch", "date", source, allowBlank ? "true" : "false", "Entry.D1");
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(BoundCell("Epoch", true) + BoundCell("Epoch", true)));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        var defined = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName"));
        Assert.Equal("'Entry'!$B$1", defined.Value);
        Assert.Equal("1", (string?)defined.Attribute("hidden"));
        Assert.Equal("date", (string?)native.Attribute("type"));
        Assert.Equal(operation, (string?)native.Attribute("operator"));
        Assert.Equal("D1:E2", (string?)native.Attribute("sqref"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native.Attribute("allowBlank"));
        var guard = $"IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),{blankValue},";
        Assert.Equal(guard + lower + ")", native.Element(ns + "formula1")?.Value);
        Assert.Equal(allowBlank ? guard + upper + ")" : upper, native.Element(ns + "formula2")?.Value);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("0")]
    public async Task Native1904DateIntervalRetainsUnsupportedFirstDayAndEarlierLiteral(string threshold)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rule = Rule("Epoch", "date", "-is-between(" + threshold + ",1)", "true", "Entry.D1");
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(BoundCell("Epoch", false)));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("literals starting at 1 (1904-01-02)", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Relative1904DateComparisonDiagnosesOnlyActiveExplicitSingletons()
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rules = string.Concat(
            Rule("Absolute", "date", ">=[$Entry.$A$1]", "false", "Entry.D1"),
            Rule("Relative", "date", ">=[Entry.A2]", "false", "Entry.D2"),
            Rule("Mixed", "date", ">=[$Entry.$A3]", "true", "Entry.D3"),
            Rule("SheetRelative", "date", ">=[Entry.$A$1]", "true", "Entry.D4"),
            Rule("Implicit", "date", ">=[.A5]", "false", "Entry.D5"),
            Rule("OtherOperator", "date", ">[$Entry.A6]", "false", "Entry.D6"),
            Rule("Grouped", "date", ">=[$Entry.A7]", "false", "Entry.D7"),
            Rule("Unused", "date", ">=[$Entry.A1]", "false", "Entry.D8"));
        var rows = string.Concat(BoundCell("Absolute", false), BoundCell("Relative", false), BoundCell("Mixed", false),
            BoundCell("SheetRelative", false), BoundCell("Implicit", false), BoundCell("OtherOperator", false),
            BoundCell("Grouped", false), BoundCell("Grouped", false));
        var body = "<table:content-validations>" + rules + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows);
        using var strict = SpreadsheetStyleTests.Package("", "", epoch + body);
        using var strictOutput = new MemoryStream();
        using var strictBudget = new TrackingBudget(8 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(strict, strictOutput,
            new(UnsupportedContentHandling.Strict), strictBudget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("D2", Assert.Single(strictSink.Diagnostics).Cell);

        using var input = SpreadsheetStyleTests.Package("", "", epoch + body);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(["D2", "D3", "D4"], sink.Diagnostics.Select(d => d.Cell));
        Assert.All(sink.Diagnostics, diagnostic =>
        {
            Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal("Entry", diagnostic.Sheet);
            Assert.Contains("relative 1904 DATE bound", diagnostic.Message, StringComparison.Ordinal);
        });
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        Assert.Equal(["D1", "D2", "D3", "D4", "D5", "D6", "D7:D8"],
            SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation").Select(rule => (string?)rule.Attribute("sqref")));

        using var defaultCalendar = SpreadsheetStyleTests.Package("", "", body);
        using var defaultOutput = await SpreadsheetFormulaTests.Convert(defaultCalendar);
        await SpreadsheetFormulaTests.Validate(defaultOutput);
    }

    [Theory]
    [InlineData("Entry.A1", false, false, false)]
    [InlineData("$Entry.A1", true, false, false)]
    [InlineData("Entry.$A1", false, true, false)]
    [InlineData("$Entry.$A1", true, true, false)]
    [InlineData("Entry.A$1", false, false, true)]
    [InlineData("$Entry.A$1", true, false, true)]
    public async Task Calc1904DateComparisonTracksEachAuthoredRelativeAxis(string bound, bool ownerSheet,
        bool fixedColumn, bool fixedRow)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rule = Rule("Tracked", "date", ">=[" + bound + "]", ownerSheet ? "true" : "false", "Entry.D1");
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(BoundCell("Tracked", false)));
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var name = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName")
            .ToDictionary(n => (string?)n.Attribute("name") ?? "");
        const string target = "_OO.B1";
        Assert.Equal("'Entry'!$A$1", name[target].Value);
        Assert.Equal(fixedRow, !name.ContainsKey("_OO.R1"));
        Assert.Equal(fixedColumn, !name.ContainsKey("_OO.C1"));
        if (!fixedRow) { Assert.Equal("'Entry'!$1:$1048576", name["_OO.R1"].Value); }
        Assert.False(name.ContainsKey("_OO.P1"));
        if (!fixedColumn)
        {
            Assert.Equal("'Entry'!$D:$XFD", name["_OO.C1"].Value);
            Assert.Equal("'Entry'!$A:$C", name["_OO.Q1"].Value);
        }
        Assert.All(name.Values, item => Assert.Equal("1", (string?)item.Attribute("hidden")));
        var validation = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal(ownerSheet ? "1" : "0", (string?)validation.Attribute("allowBlank"));
        Assert.Equal("greaterThanOrEqual", (string?)validation.Attribute("operator"));
        Assert.Equal("date", (string?)validation.Attribute("type"));
        const string relativeRow = "ROW()-IFERROR(ROW(_OO.R1),1)";
        const string relativeColumn = "COLUMN()-IFERROR(COLUMN(_OO.C1),IFERROR(COLUMN(_OO.Q1)+COLUMNS(_OO.Q1),1))";
        var row = fixedRow ? "0" : relativeRow;
        var column = fixedColumn ? "0" : relativeColumn;
        var tracked = ownerSheet ? $"OFFSET({target},{row},{column})"
            : $"INDIRECT(ADDRESS(ROW({target}){(fixedRow ? "" : "+" + row)},COLUMN({target}){(fixedColumn ? "" : "+" + column)},4))";
        var formula = validation.Element(ns + "formula1")?.Value ?? "";
        Assert.Equal($"IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),{(ownerSheet ? "0" : "NA()")},{tracked})", formula);
        Assert.InRange(formula.Length, 1, 255);
    }

    [Fact]
    public async Task Calc1904DateComparisonTracksOnlyItsAuthoredSingletonBinding()
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rules = string.Concat(
            Rule("Shared", "date", ">=[$Entry.A1]", "false", "Entry.D1"),
            Rule("Grouped", "date", ">=[$Entry.A4]", "false", "Entry.D4"),
            Rule("SheetOnly", "date", ">=[Entry.$A$1]", "true", "Entry.D5"),
            Rule("Unused", "date", ">=[$Entry.A6]", "false", "Entry.D6"));
        var rows = string.Concat(BoundCell("Shared", false), "<table:table-row/>", BoundCell("Shared", false),
            BoundCell("Grouped", true), BoundCell("SheetOnly", false));
        var foreign = """
            <table:table table:name="Other"><table:table-column table:number-columns-repeated="4"/>
            <table:table-row><table:table-cell table:number-columns-repeated="3"/><table:table-cell table:content-validation-name="Shared"/></table:table-row>
            </table:table>
            """;
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rules
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows) + foreign);
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal([("Entry", "D3"), ("Entry", "D5"), ("Other", "D1")], sink.Diagnostics.Select(d => (d.Sheet, d.Cell)));
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName")
            .ToDictionary(n => (string?)n.Attribute("name") ?? "");
        Assert.Equal("'Entry'!$A$1", names["_OO.B1"].Value);
        Assert.Contains("INDEX(", names["_OdsOox.ValidationRange1"].Value, StringComparison.Ordinal);
        Assert.False(names.ContainsKey("_OO.B2"));
        Assert.False(names.ContainsKey("_OO.B3"));
        Assert.False(names.ContainsKey("_OO.B4"));
        var validators = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation")
            .ToDictionary(n => (string?)n.Attribute("sqref") ?? "");
        Assert.Contains("OFFSET(_OO.B1,", validators["D1"].Element(ns + "formula1")?.Value, StringComparison.Ordinal);
        Assert.Equal("IF(ISBLANK(D3),NA(),_OdsOox.ValidationRange1)", validators["D3"].Element(ns + "formula1")?.Value);
        var other = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet2.xml").Descendants(ns + "dataValidation"));
        Assert.Equal("IF(ISBLANK(D1),NA(),_OdsOox.ValidationRange1)", other.Element(ns + "formula1")?.Value);
    }

    [Theory]
    [InlineData("<=", "lessThanOrEqual", false, "NA()")]
    [InlineData("<=", "lessThanOrEqual", true, "0")]
    [InlineData(">", "greaterThan", false, "NA()")]
    [InlineData(">", "greaterThan", true, "-1")]
    [InlineData("<", "lessThan", false, "NA()")]
    [InlineData("<", "lessThan", true, "1")]
    [InlineData("=", "equal", false, "NA()")]
    [InlineData("=", "equal", true, "0")]
    [InlineData("!=", "notEqual", false, "NA()")]
    [InlineData("!=", "notEqual", true, "1")]
    public async Task Calc1904DateComparisonKeepsItsOperatorAndBlankBehavior(string source, string operation, bool allowBlank,
        string blankBound)
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        var rule = Rule("Tracked", "date", source + "[$Entry.$A1]", allowBlank ? "true" : "false", "Entry.D1");
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rule
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(BoundCell("Tracked", false)));
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var native = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation"));
        Assert.Equal("date", (string?)native.Attribute("type"));
        Assert.Equal(operation, (string?)native.Attribute("operator"));
        Assert.Equal(allowBlank ? "1" : "0", (string?)native.Attribute("allowBlank"));
        const string reference = "OFFSET(_OO.B1,ROW()-IFERROR(ROW(_OO.R1),1),0)";
        Assert.Equal($"IF(ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4))),{blankBound},{reference})", native.Element(ns + "formula1")?.Value);
    }

    [Fact]
    public async Task Calc1904DateComparisonRetainsTheDiagnosticWhenTheLiveFormulaExceeds255Characters()
    {
        const string epoch = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        const string condition = ">=[Entry.A2]";
        var leading = string.Concat(Enumerable.Range(1, 99).Select(i => Rule("Unused" + i, "date", condition, "false", "Entry.D2")));
        var intervening = string.Concat(Enumerable.Range(101, 899).Select(i => Rule("Unused" + i, "date", condition, "false", "Entry.D2")));
        var rules = leading + Rule("Limit", "date", condition, "false", "Entry.D2") + intervening
            + Rule("Overflow", "date", ">=[Entry.A3]", "false", "Entry.D3");
        var rows = "<table:table-row/>" + BoundCell("Limit", false) + BoundCell("Overflow", false);
        using var input = SpreadsheetStyleTests.Package("", "", epoch + "<table:content-validations>" + rules
            + "</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        MetadataTestPackages.WithMetadata(input, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal("D3", Assert.Single(sink.Diagnostics).Cell);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var rulesByCell = SpreadsheetPrintTests.Sheet(zip).Descendants(ns + "dataValidation")
            .ToDictionary(n => (string?)n.Attribute("sqref") ?? "");
        var limit = rulesByCell["D2"].Element(ns + "formula1")?.Value ?? "";
        Assert.Equal(255, limit.Length);
        Assert.Contains("_OO.B100", limit, StringComparison.Ordinal);
        Assert.Equal("IF(ISBLANK(D3),NA(),_OdsOox.ValidationRange1000)", rulesByCell["D3"].Element(ns + "formula1")?.Value);
        var nativeNames = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(ns + "definedName");
        Assert.DoesNotContain(nativeNames, name => (string?)name.Attribute("name") == "_OO.B1000");
    }

    [Theory]
    [InlineData("1903-12-31")]
    public async Task ADateBeforeTheNative1904RangeKeepsTheOriginalLossPolicy(string date)
    {
        const string settings = """<table:calculation-settings><table:null-date table:date-value="1904-01-01"/></table:calculation-settings>""";
        using var input = SpreadsheetStyleTests.Package("", "", settings + SpreadsheetValidationTests.Table($$"""
            <table:table-row><table:table-cell office:value-type="date" office:date-value="2024-01-01"/></table:table-row>
            <table:table-row><table:table-cell office:value-type="date" office:date-value="{{date}}"/></table:table-row>
            """));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("calculation epoch", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var ns = SpreadsheetPrintTests.S;
        var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml");
        Assert.Equal("0", (string?)book.Root?.Element(ns + "workbookPr")?.Attribute("date1904"));
    }

    [Theory]
    [InlineData(UnsupportedContentHandling.Strict)]
    [InlineData(UnsupportedContentHandling.AllowLossy)]
    public async Task EarlierCalendarValueStillRequiresDateSystemAwareValidation(UnsupportedContentHandling policy)
    {
        var interval = Rule("Interval", "date", "-is-between([.D2],[.D3])", "true", "Entry.D6");
        const string early = "<table:table-row><table:table-cell table:number-columns-repeated=\"3\"/>"
            + "<table:table-cell office:value-type=\"date\" office:date-value=\"1900-02-28\"/></table:table-row>";
        var rows = "<table:table-row/>" + early + "<table:table-row table:number-rows-repeated=\"3\"/>"
            + BoundCell("Interval", true) + BoundCell("Interval", true);
        using var input = SpreadsheetStyleTests.Package("", "",
            $"<table:content-validations>{interval}</table:content-validations>" + SpreadsheetValidationTests.Table(rows));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("date-system-aware", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
    }

    private static string Rule(string name, string kind, string condition, string allow, string basis)
        => SpreadsheetValidationTests.Rule($"of:cell-content-is-{kind}() and cell-content{(condition.StartsWith('-') ? "" : "()")}{condition}",
            $"table:base-cell-address=\"{basis}\" table:allow-empty-cell=\"{allow}\"", "")
            .Replace("table:name=\"Rule\"", $"table:name=\"{name}\"", StringComparison.Ordinal);

    private static string BoundCell(string name, bool repeated)
        => "<table:table-row><table:table-cell table:number-columns-repeated=\"3\"/>" +
            (repeated ? "<table:table-cell table:number-columns-repeated=\"2\" " : "<table:table-cell ") +
            $"table:content-validation-name=\"{name}\"/></table:table-row>";

    [Theory]
    [InlineData("TODAY()")]
    [InlineData("TODAY()+[.B1]")]
    [InlineData("1+100")]
    public async Task CalculatedDateBoundsRequireTheDefaultEpoch(string bound)
    {
        const string settings = "<table:calculation-settings><table:null-date table:date-value=\"1904-01-01\"/></table:calculation-settings>";
        var rule = SpreadsheetValidationTests.Rule("of:cell-content-is-date() and cell-content()>=" + bound, "", "");
        using var input = SpreadsheetStyleTests.Package("", "", settings + "<table:content-validations>" + rule + "</table:content-validations>"
            + SpreadsheetValidationTests.Table("<table:table-row><table:table-cell table:content-validation-name=\"Rule\" office:value-type=\"float\" office:value=\"50000\"/></table:table-row>"));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(sink.Diagnostics, warning => warning.Message.Contains("date calculation settings", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetPrintTests.Sheet(zip); var s = SpreadsheetPrintTests.S;
        Assert.Empty(sheet.Descendants(s + "dataValidation"));
        Assert.Equal("50000", Assert.Single(sheet.Descendants(s + "v")).Value);
    }
}

public sealed class TemporalValidationIntentFixture() : SemanticFeatureFixture(
    "temporal-validation.ods.xml", "features/temporal-validation-expectations.json", ["temporal-validation"]) { }

public sealed class TemporalValidationIntentTests(TemporalValidationIntentFixture fixture) : IClassFixture<TemporalValidationIntentFixture>
{
    [Theory]
    [InlineData("date-kind")]
    [InlineData("time-kind")]
    [InlineData("date-first")]
    [InlineData("time-first")]
    [InlineData("date-second")]
    [InlineData("time-second")]
    [InlineData("operator")]
    [InlineData("binding")]
    [InlineData("date-system")]
    [InlineData("source-value")]
    public async Task SchemaValidTemporalChangesFailIndependentIntent(string mutation)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var s = SpreadsheetPrintTests.S; var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
                var date = sheet.Descendants(s + "dataValidation").Single(n => (string?)n.Attribute("sqref") == "A7");
                var time = sheet.Descendants(s + "dataValidation").Single(n => (string?)n.Attribute("sqref") == "B7");
                switch (mutation)
                {
                    case "date-kind": date.SetAttributeValue("type", "time"); break;
                    case "time-kind": time.SetAttributeValue("type", "date"); break;
                    case "date-first": date.Element(s + "formula1")?.SetValue("45292"); break;
                    case "time-first": time.Element(s + "formula1")?.SetValue("0.5"); break;
                    case "date-second": date.Element(s + "formula2")?.SetValue("45293"); break;
                    case "time-second": time.Element(s + "formula2")?.SetValue("1"); break;
                    case "operator": date.SetAttributeValue("operator", "notBetween"); break;
                    case "binding": date.SetAttributeValue("sqref", "C7"); break;
                    case "source-value": sheet.Descendants(s + "c").Single(n => (string?)n.Attribute("r") == "A1").Element(s + "v")?.SetValue("45292.75"); break;
                    case "date-system":
                        var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
                        book.Root?.Element(s + "workbookPr")?.SetAttributeValue("date1904", "1"); Replace("xl/workbook.xml", book); break;
                }
                Replace("xl/worksheets/sheet1.xml", sheet);
                void Replace(string part, XDocument xml)
                { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "temporal-validation"));
        });
    }
}
