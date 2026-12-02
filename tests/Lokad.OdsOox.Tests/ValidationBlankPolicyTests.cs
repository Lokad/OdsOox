using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ValidationBlankPolicyFixture() : SemanticFeatureFixture("validation-blanks.ods.xml", "features/validation-blanks-expectations.json", ["entry-content", "other-content", "policies"]);

public sealed class ValidationBlankPolicyTests(ValidationBlankPolicyFixture fixture) : IClassFixture<ValidationBlankPolicyFixture>
{
    [Fact]
    public async Task BlankOnlyFullGridUsesOneRuleWithoutCreatingCellsOrNames()
    {
        using var source = SpreadsheetValidationTests.Source(SpreadsheetValidationTests.Rule("", "table:allow-empty-cell=\"false\"", ""),
            "<table:table-row table:number-rows-repeated=\"1048576\"><table:table-cell table:number-columns-repeated=\"16384\" table:content-validation-name=\"Rule\"/></table:table-row>");
        await SpreadsheetCommentTests.Check(source, zip =>
        {
            var s = SpreadsheetPrintTests.S; var sheet = SpreadsheetPrintTests.Sheet(zip); var rule = Assert.Single(sheet.Descendants(s + "dataValidation"));
            Assert.Equal("custom", (string?)rule.Attribute("type")); Assert.Equal("A1:XFD1048576", (string?)rule.Attribute("sqref"));
            Assert.Equal("NOT(ISBLANK(A1))", rule.Element(s + "formula1")?.Value); Assert.Empty(sheet.Descendants(s + "c"));
            var book = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml"); Assert.Empty(book.Descendants(s + "definedName")); Assert.Null(book.Root?.Element(s + "calcPr"));
        });
    }

    [Fact]
    public Task TypedKindsBlankOnlyRulesRepeatedBindingsAndQuotedNameScopesRemainLive() => fixture.WithCopyAsync(CheckAll);

    [Theory]
    [InlineData("ISBLANK(INDIRECT(ADDRESS(ROW(),COLUMN(),4)))", "1", "INDEX($A$1:$XFD$1048576,ROW(),COLUMN())")]
    [InlineData("ISBLANK('D''Angelo),2026'!A1)", "IF(A1=0,\"),\",2)", "'D''Angelo),2026'!B1")]
    public void BlankGuardMutationsKeepCompleteBranches(string condition, string whenBlank, string body)
    {
        var formula = $"IF({condition},{whenBlank},{body})";
        Assert.Equal(body, ValidationTestFormula.Body(formula));
        Assert.Equal($"IF({condition},{whenBlank},$B$2)", ValidationTestFormula.WithBody(formula, "$B$2"));
        Assert.Equal($"IF(NOT({condition}),{body},{whenBlank})", ValidationTestFormula.InvertBlankGuard(formula));
    }

    [Theory]
    [InlineData("guard-delete")] [InlineData("guard-other")] [InlineData("guard-accept")] [InlineData("guard-always")]
    [InlineData("guard-fixed")] [InlineData("guard-row")] [InlineData("guard-column")]
    [InlineData("typed-allow")] [InlineData("accept-guard-delete")] [InlineData("upper-guard-delete")] [InlineData("upper-snapshot")]
    [InlineData("scope")] [InlineData("wrong-blank-value")]
    [InlineData("blank-only-drop")] [InlineData("blank-only-self")] [InlineData("live-sheet")]
    public Task SchemaValidPolicyChangesFailWithoutConsultingStoredValues(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var s = SpreadsheetPrintTests.S; var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            var range = mutation switch
            {
                "guard-fixed" or "guard-row" or "guard-column" => "A38:C39",
                "typed-allow" => "A22", "accept-guard-delete" or "wrong-blank-value" => "A4",
                "upper-guard-delete" or "upper-snapshot" => "A40", "scope" => "A36",
                "blank-only-drop" or "blank-only-self" => "A31", _ => "A1"
            };
            var rule = sheet.Descendants(s + "dataValidation").Single(n => (string?)n.Attribute("sqref") == range);
            var operand = Assert.Single(rule.Elements(s + (mutation.StartsWith("upper-", StringComparison.Ordinal) ? "formula2" : "formula1")));
            switch (mutation)
            {
                case "guard-delete": case "live-sheet": operand.Value = ValidationTestFormula.Body(operand.Value); break;
                case "guard-other": operand.Value = operand.Value.Replace("ISBLANK(A1)", "ISBLANK(B1)", StringComparison.Ordinal); break;
                case "guard-accept": operand.Value = operand.Value.Replace("NA()", "100", StringComparison.Ordinal); break;
                case "guard-always": operand.Value = operand.Value.Replace("ISBLANK(A1)", "TRUE()", StringComparison.Ordinal); break;
                case "guard-fixed": operand.Value = operand.Value.Replace("A38", "$A$38", StringComparison.Ordinal); break;
                case "guard-row": operand.Value = operand.Value.Replace("A38", "A$38", StringComparison.Ordinal); break;
                case "guard-column": operand.Value = operand.Value.Replace("A38", "$A38", StringComparison.Ordinal); break;
                case "typed-allow": rule.SetAttributeValue("allowBlank", "1"); break;
                case "accept-guard-delete": case "upper-guard-delete": operand.Value = ValidationTestFormula.Body(operand.Value); break;
                case "upper-snapshot": operand.Value = "10"; break;
                case "scope": operand.Value = ValidationTestFormula.WithBody(operand.Value, "'Entry'!" + ValidationTestFormula.Name(operand.Value)); break;
                case "wrong-blank-value": operand.Value = operand.Value.Replace("ISBLANK(A4),1,", "ISBLANK(A4),-1,", StringComparison.Ordinal); break;
                case "blank-only-drop": operand.Value = "TRUE()"; break;
                case "blank-only-self": operand.Value = operand.Value.Replace("A31", "A32", StringComparison.Ordinal); break;
            }
            if (mutation == "live-sheet") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/worksheets/live-policy.xml", "worksheet", sheet); }
            else { Replace(zip, "xl/worksheets/sheet1.xml", sheet); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "entry-content"));
        Assert.Empty(ContentExpectations.Check(path, expected, "other-content")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "policies"));
    });

    [Theory]
    [InlineData("A1")] [InlineData("B2")]
    public Task StoredInputAndThresholdEditsAffectOnlyTheirContentIntent(string address) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var s = SpreadsheetPrintTests.S; var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            Assert.Single(sheet.Descendants(s + "c"), n => (string?)n.Attribute("r") == address).Element(s + "v")?.SetValue("998"); Replace(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "policies"));
        Assert.Empty(ContentExpectations.Check(path, expected, "other-content")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "entry-content"));
    });

    [Theory]
    [InlineData("inverted-guard")] [InlineData("blank-only-if")]
    [InlineData("different-blank-bound")] [InlineData("zero-reject-bound")]
    [InlineData("explicit-literal-blank")]
    public Task EquivalentNativePolicyExpressionsPass(string representation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var s = SpreadsheetPrintTests.S; var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
            if (representation is "explicit-literal-blank" or "different-blank-bound")
            {
                var rule = sheet.Descendants(s + "dataValidation").Single(n => (string?)n.Attribute("sqref") == "A2");
                var bound = Assert.Single(rule.Elements(s + "formula1")); rule.SetAttributeValue("allowBlank", "0");
                bound.Value = "IF(ISBLANK(A2)," + (representation == "different-blank-bound" ? "100" : "1") + "," + bound.Value + ")";
            }
            foreach (var operand in sheet.Descendants(s + "dataValidation").SelectMany(n => n.Elements().Where(n => n.Name == s + "formula1" || n.Name == s + "formula2")))
            {
                var source = operand.Value;
                if (representation == "inverted-guard") { operand.Value = ValidationTestFormula.InvertBlankGuard(source); }
                else if (representation == "blank-only-if" && source == "NOT(ISBLANK(A31))") { operand.Value = "IF(ISBLANK(A31),FALSE(),TRUE())"; }
                else if (representation == "different-blank-bound") { operand.Value = source.Replace("ISBLANK(A2),1,", "ISBLANK(A2),100,", StringComparison.Ordinal); }
                else if (representation == "zero-reject-bound") { operand.Value = source.Replace("ISBLANK(A1),NA(),", "ISBLANK(A1),0,", StringComparison.Ordinal); }
            }
            Replace(zip, "xl/worksheets/sheet1.xml", sheet);
        }
        CheckAll(path, expected);
    });

    private static void CheckAll(string path, string expected)
    {
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "entry-content", "other-content", "policies" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    }
    private static void Replace(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}
