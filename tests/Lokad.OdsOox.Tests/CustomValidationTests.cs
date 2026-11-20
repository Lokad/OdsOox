using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CustomValidationTests
{
    [Theory]
    [InlineData("TRUE()")]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("\"TRUE\"")]
    [InlineData("NA()")]
    [InlineData("[.A1]>0")]
    [InlineData("[.A1]>=TODAY()")]
    [InlineData("AND([.A1]>0;[.A1]<10)")]
    [InlineData("IF([.A1]=\"a;b)\";TRUE();FALSE())")]
    [InlineData("COUNTIFS([$Entry.$A$1:$Entry.$A$3];1;[$Entry.$B$1:$Entry.$B$3];\"red\")>0")]
    [InlineData("SUMIFS([$Entry.$C$1:$Entry.$C$3];[$Entry.$A$1:$Entry.$A$3];1;[$Entry.$B$1:$Entry.$B$3];\"red\")>0")]
    [InlineData("AVERAGEIF([$Entry.$A$1:$Entry.$A$3];1;[$Entry.$C$1:$Entry.$C$3])>0")]
    [InlineData("AVERAGEIFS([$Entry.$C$1:$Entry.$C$3];[$Entry.$A$1:$Entry.$A$3];1;[$Entry.$B$1:$Entry.$B$3];\"red\")>0")]
    [InlineData("COM.MICROSOFT.MAXIFS([$Entry.$C$1:$Entry.$C$3];[$Entry.$A$1:$Entry.$A$3];1)>0")]
    public async Task ScalarPredicatesUseTheSharedCompilerWithoutChangingExistingValues(string expression)
    {
        using var input = Source("is-true-formula(" + expression + ")");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S; var rule = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
            Assert.Equal("custom", (string?)rule.Attribute("type")); Assert.Null(rule.Attribute("operator")); Assert.Null(rule.Element(s + "formula2"));
            var name = rule.Element(s + "formula1")?.Value;
            var helper = Assert.Single(SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName"), n => (string?)n.Attribute("name") == name);
            Assert.Contains("IFERROR(IF(", helper.Value, StringComparison.Ordinal); Assert.Contains(",TRUE(),FALSE()),FALSE())", helper.Value, StringComparison.Ordinal);
            Assert.Equal("0", (string?)rule.Attribute("allowBlank"));
            Assert.Equal("999", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "v")).Value);
        });
    }

    [Theory]
    [InlineData("is-true-formula()")]
    [InlineData("is-true-formula(1")]
    [InlineData("is-true-formula(1;2)")]
    [InlineData("is-true-formula(1,2)")]
    [InlineData("is-true-formula(1;2;3)")]
    [InlineData("is-true-formula([.A1]+)")]
    public async Task MalformedCustomConditionsNeverBecomeApparentlySuccessfulRules(string condition)
    {
        foreach (var policy in Policies)
        {
            using var source = Source(condition); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("[.A1:.A2]")]
    [InlineData("[.A1]~[.B1]")]
    [InlineData("IF(TRUE();[.A1:.A2];0)")]
    [InlineData("SUM(ABS([.A1:.A2]))")]
    [InlineData("UNSUPPORTED([.A1])")]
    [InlineData("COUNTIFS([.A1:.A3];1;[.B1:.B3];\"red\")>0")]
    [InlineData("SUMIFS([.C1:.C3];[.A1:.A3];1;[.B1:.B3];\"red\")>0")]
    [InlineData("AVERAGEIF([.A1:.A3];1)>0")]
    [InlineData("AVERAGEIFS([.C1:.C3];[.A1:.A3];1)>0")]
    public async Task UnsupportedScalarContextsKeepStrictFailureAndLossyBindingOmission(string expression)
    {
        foreach (var policy in Policies)
        {
            using var source = Source("is-true-formula(" + expression + ")"); using var output = new MemoryStream();
            using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var operation = SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict)
            { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
            else
            {
                await operation; output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "dataValidation"));
                Assert.Equal("999", Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "v")).Value);
            }
            Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(61, true)] [InlineData(62, true)]
    [InlineData(61, false)] [InlineData(62, false)]
    public async Task LogicalNormalizationSharesNativeNestingBounds(int functions, bool allowEmpty)
    {
        var expression = string.Concat(Enumerable.Repeat("ABS(", functions)) + "1" + new string(')', functions);
        using var input = Source("is-true-formula(" + expression + ")", allowEmpty); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var operation = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        if (functions == 62)
        { Assert.Equal(ConversionFailure.UnsupportedInput, (await Assert.ThrowsAsync<ConversionException>(() => operation)).Failure); }
        else { await operation; }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CustomHelpersRefundRefusedAndCanceledAdmissions(bool cancel)
    {
        using var input = Source("is-true-formula(AND([.A1]>0;COUNT([.A1:.B1])=2))");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, cancel, 8 * 1024 * 1024);
    }

    [Fact]
    public async Task UnusedPredicatesDoNotInventNativeNamesOrCalculationOverrides()
    {
        using var input = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("of:is-true-formula([.A1]>0)", "", ""),
            "<table:table-row><table:table-cell office:value-type=\"float\" office:value=\"999\"/></table:table-row>");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml"); var s = SpreadsheetPrintTests.S;
            Assert.Empty(book.Descendants(s + "definedName")); Assert.Null(book.Root?.Element(s + "calcPr"));
            Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(s + "dataValidation"));
        });
    }

    private static readonly UnsupportedContentHandling[] Policies = [UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy];
    private static MemoryStream Source(string condition) => Source(condition, true);
    private static MemoryStream Source(string condition, bool allowEmpty) => SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("of:" + condition, allowEmpty ? "" : "table:allow-empty-cell=\"false\"", ""),
        "<table:table-row><table:table-cell table:content-validation-name=\"Rule\" office:value-type=\"float\" office:value=\"999\"/></table:table-row>");
}

public sealed class CustomValidationFixture() : SemanticFeatureFixture("custom-validation.ods.xml", "features/custom-validation-expectations.json", ["entry-content", "other-content", "predicates"]);

public sealed class CustomValidationIntentTests(CustomValidationFixture fixture) : IClassFixture<CustomValidationFixture>
{
    [Theory]
    [InlineData("comparison")] [InlineData("truth")] [InlineData("error")] [InlineData("unguarded")]
    [InlineData("snapshot")] [InlineData("axis")] [InlineData("scope")] [InlineData("kind")] [InlineData("live-sheet")]
    [InlineData("missing-sheet")]
    [InlineData("native-blank")]
    [InlineData("blank-guard")]
    [InlineData("nonblank-guard")] [InlineData("modulo")]
    public Task SchemaValidPolicyAndDependencyChangesFailWithoutReadingCellCaches(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var s = SpreadsheetPrintTests.S; var book = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
            var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var address = mutation switch { "blank-guard" => "A1", "nonblank-guard" => "A8", "modulo" => "A3", _ => "A2" };
            var rule = sheet.Descendants(s + "dataValidation").Single(n => (string?)n.Attribute("sqref") == address);
            var helper = book.Descendants(s + "definedName").Single(n => (string?)n.Attribute("name") == rule.Element(s + "formula1")?.Value);
            switch (mutation)
            {
                case "modulo": helper.Value = helper.Value.Replace("_xlpm.m.draw,2,", "_xlpm.m.draw,3,", StringComparison.Ordinal); break;
                case "comparison": helper.Value = helper.Value.Replace(">0", "<0", StringComparison.Ordinal); break;
                case "truth": helper.Value = helper.Value.Replace(",TRUE(),FALSE())", ",FALSE(),TRUE())", StringComparison.Ordinal); break;
                case "error": helper.Value = WithCast(helper.Value, Cast(helper.Value)[..^8] + "TRUE())"); break;
                case "unguarded": helper.Value = WithCast(helper.Value, "IF(" + Body(helper.Value) + ",TRUE(),FALSE())"); break;
                case "snapshot": helper.Value = WithCast(helper.Value, "IFERROR(IF(999>0,TRUE(),FALSE()),FALSE())"); break;
                case "axis": helper.Value = helper.Value.Replace("COLUMN(!A$1)", "COLUMN(!B$1)", StringComparison.Ordinal); break;
                case "missing-sheet": helper.Value = helper.Value.Replace("!", "", StringComparison.Ordinal); break;
                case "scope": book.Descendants(s + "definedName").Single(n => n.Value == "'Other'!Limit" && (string?)n.Attribute("localSheetId") == "1").SetAttributeValue("localSheetId", "0"); break;
                case "kind": rule.SetAttributeValue("type", "whole"); break;
                case "native-blank": rule.SetAttributeValue("allowBlank", "1"); break;
                case "blank-guard": case "nonblank-guard": helper.Value = Cast(helper.Value); break;
                case "live-sheet": rule.Element(s + "formula1")?.SetValue("TRUE()"); break;
            }
            Replace("xl/workbook.xml", book);
            if (mutation == "live-sheet") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/active.xml", "worksheet", sheet); }
            else { Replace("xl/worksheets/sheet1.xml", sheet); }
            void Replace(string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "entry-content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "other-content")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "predicates"));
    });

    [Fact]
    public Task ChangedStoredValuesFailOnlyTheirContentIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var s = SpreadsheetPrintTests.S; var sheet = SpreadsheetConversionTests.ReadXml(zip, part);
            sheet.Descendants(s + "c").Single(n => (string?)n.Attribute("r") == "A1").Element(s + "v")?.SetValue("998");
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); sheet.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "predicates"));
        Assert.Empty(ContentExpectations.Check(path, expected, "other-content")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "entry-content"));
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task EquivalentLogicalCastsRetainLivePredicateMeaning(bool numeric) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/workbook.xml"; var s = SpreadsheetPrintTests.S; var book = SpreadsheetConversionTests.ReadXml(zip, part);
            foreach (var helper in book.Descendants(s + "definedName").Where(n => n.Value.Contains("IFERROR(IF(", StringComparison.Ordinal)))
            {
                var body = Body(helper.Value);
                helper.Value = WithCast(helper.Value, numeric ? "IFERROR(IF(" + body + ",1,0),0)" : "IFERROR(NOT(NOT(" + body + ")),FALSE())");
            }
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); book.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "predicates"));
        Assert.Empty(ContentExpectations.Check(path, expected, "entry-content")); Assert.Empty(ContentExpectations.Check(path, expected, "other-content"));
    });

    private static string Body(string expression)
    {
        expression = Cast(expression);
        const string prefix = "IFERROR(IF("; const string suffix = ",TRUE(),FALSE()),FALSE())";
        Assert.StartsWith(prefix, expression, StringComparison.Ordinal); Assert.EndsWith(suffix, expression, StringComparison.Ordinal);
        return expression[prefix.Length..^suffix.Length];
    }

    private static string Cast(string expression) => expression[expression.IndexOf("IFERROR(IF(", StringComparison.Ordinal)..^1];
    private static string WithCast(string expression, string cast) => expression[..expression.IndexOf("IFERROR(IF(", StringComparison.Ordinal)] + cast + ")";
}
