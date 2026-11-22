using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ReferencePredicateFixture() : SemanticFeatureFixture("reference-predicates.ods.xml",
    "features/reference-predicates-expectations.json", ["content", "named-inputs", "calculations"]);

public sealed class ReferencePredicateIntentTests(ReferencePredicateFixture fixture) : IClassFixture<ReferencePredicateFixture>
{
    [Theory]
    [InlineData("B1", "f", "ISREF(A1)", "calculations")]
    [InlineData("B2", "f", "NOT(ISREF(A2))", "calculations")]
    [InlineData("B15", "f", "NOT(ISBLANK(A4))", "calculations")]
    [InlineData("B28", "f", "IFERROR(_xlfn.ISFORMULA(A1),_xlfn.ISFORMULA(A2))", "calculations")]
    [InlineData("B35", "f", "AND(ISREF(PlainNumber),ISNUMBER(D1),_xlfn.ISFORMULA(A1))", "calculations")]
    [InlineData("B42", "f", "A1=A2", "calculations")]
    [InlineData("B1", "v", "1", "content")]
    public Task ReferencePredicatesSeparateLiveBehaviorAndSavedBooleans(string address, string field, string expression, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, address, field, expression, intent));

    [Fact]
    public Task LosingCaseSensitivityChangesOnlyLiveResults()
        => fixture.WithCopyAsync((path, expectations) =>
        {
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            string formula;
            using (var zip = ZipFile.OpenRead(path))
            {
                formula = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet1.xml").Descendants(s + "c")
                    .Single(cell => (string?)cell.Attribute("r") == "B45").Element(s + "f")?.Value
                    ?? throw new InvalidDataException("The shared text comparison is missing.");
            }

            var mutation = formula.Replace("EXACT(_xlpm.scl,_xlpm.scr)", "(_xlpm.scl=_xlpm.scr)", StringComparison.Ordinal);
            Assert.NotEqual(formula, mutation);
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, "B45", "f", mutation, "calculations");
        });

    [Fact]
    public Task RedirectingAComparisonIndexChangesOnlyLiveResults()
        => fixture.WithCopyAsync((path, expectations) =>
        {
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XElement actual;
            using (var zip = ZipFile.OpenRead(path))
            {
                actual = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet1.xml").Descendants(s + "c")
                    .Single(cell => (string?)cell.Attribute("r") == "B44").Element(s + "f")
                    ?? throw new InvalidDataException("The shared comparison is missing.");
            }

            Assert.Equal("array", (string?)actual.Attribute("t"));
            Assert.Equal("B44", (string?)actual.Attribute("ref"));
            var mutation = actual.Value.Replace("INDEX(_xlpm.sco,6)", "INDEX(_xlpm.sco,5)", StringComparison.Ordinal);
            Assert.NotEqual(actual.Value, mutation);
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, "B44", "f", mutation, "calculations");
            Assert.Equal(["B44 operand-edit probe: recalculated value differs from independent source intent."],
                ContentExpectations.Check(path, expectations, "calculations"));
        });

    [Fact]
    public Task AcceptingAnOutOfRangeIndexFailsTheOperandEditProbe()
        => fixture.WithCopyAsync((path, expectations) =>
        {
            XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            string formula;
            using (var zip = ZipFile.OpenRead(path))
            {
                formula = SpreadsheetFormulaTests.Read(zip, "xl/worksheets/sheet1.xml").Descendants(s + "c")
                    .Single(cell => (string?)cell.Attribute("r") == "B22").Element(s + "f")?.Value
                    ?? throw new InvalidDataException("The live INDEX predicate has no formula.");
            }

            var mutation = formula.Replace(",NOT(", ",ISNUMBER(", StringComparison.Ordinal);
            Assert.NotEqual(formula, mutation);
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, "B22", "f", mutation, "calculations");
            Assert.Equal(["B22 operand-edit probe: recalculated value differs from independent source intent."],
                ContentExpectations.Check(path, expectations, "calculations"));
            Assert.Empty(ContentExpectations.Check(path, expectations, "named-inputs"));
        });

    [Fact]
    public Task ReplacingTheReferencedFormulaWithItsCachedNumberFailsOnlyCalculations()
        => fixture.WithCopyAsync((path, expectations) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                const string original = "xl/worksheets/sheet1.xml";
                var worksheet = SpreadsheetFormulaTests.Read(zip, original);
                worksheet.Descendants(s + "c").Single(cell => (string?)cell.Attribute("r") == "A1").Element(s + "f")?.Remove();
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/workbook.xml", original, "xl/worksheets/edited.xml", "worksheet", worksheet);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expectations, "content"));
            Assert.Empty(ContentExpectations.Check(path, expectations, "named-inputs"));
            Assert.Contains("B1: recalculated value differs from independent source intent.",
                ContentExpectations.Check(path, expectations, "calculations"));
        });
}
