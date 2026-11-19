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
    [InlineData("cell-content-is-date() and cell-content() >= DATE(2024;1;1)")]
    [InlineData("cell-content-is-date() and cell-content() >= TODAY()+[.B1:.B2]")]
    [InlineData("cell-content-is-date() and cell-content() >= TODAY()+[.B1]+1")]
    [InlineData("cell-content-is-date() and cell-content() >= TODAY()*0")]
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
    [InlineData("TODAY()")]
    [InlineData("TODAY()+[.B1]")]
    public async Task ClockBoundsRequireTheDefaultEpoch(string bound)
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
    [Fact]
    public async Task AuthoredTemporalKindsAllOperatorsAndOriginalScalarsPassIndependentIntent()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "temporal-validation"))); }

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
