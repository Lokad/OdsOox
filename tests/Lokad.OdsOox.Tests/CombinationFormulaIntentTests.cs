namespace Lokad.OdsOox.Tests;

public sealed class CombinationFormulaFixture() : SemanticFeatureFixture("combination-permutation-formulas.ods.xml",
    "features/combination-permutation-formulas-expectations.json", ["content", "calculations"]);

public sealed class CombinationFormulaIntentTests(CombinationFormulaFixture fixture) : IClassFixture<CombinationFormulaFixture>
{
    [Theory]
    [InlineData("C1", "f", "COMBIN(5,B1)", "calculations")]
    [InlineData("D1", "f", "_xlfn.COMBINA(A1,3)", "calculations")]
    [InlineData("E4", "f", "PRODUCT(_xlfn.SEQUENCE(B4,1,A4,-1))+1", "calculations")]
    [InlineData("C1", "v", "10", "content")]
    public Task SavedValuesAndOperandsHaveIndependentChecks(string cell, string field, string replacement, string intent)
        => fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, cell, field, replacement, intent));

    [Fact]
    public async Task ADefinedNameAndAValidationLimitShareTheScalarCombinationTranslation()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:content-validations>
              <table:content-validation table:name="Capacity" table:base-cell-address="$Choices.$D$1"
                table:condition="of:cell-content-is-whole-number() and cell-content()&lt;=COMBIN([.$A$1];[.$B$1])"/>
            </table:content-validations>
            <table:table table:name="Choices"><table:table-row>
              <table:table-cell office:value-type="float" office:value="5"/>
              <table:table-cell office:value-type="float" office:value="3"/>
              <table:table-cell table:formula="of:=ChoiceCount" office:value-type="float" office:value="10"/>
              <table:table-cell table:content-validation-name="Capacity" office:value-type="float" office:value="9"/>
            </table:table-row></table:table>
            <table:named-expressions>
              <table:named-expression table:name="ChoiceCount" table:base-cell-address="$Choices.$C$1"
                table:expression="of:=COMBIN([.$A$1];[.$B$1])"/>
            </table:named-expressions>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetPrintTests.S;
            var names = SpreadsheetFormulaTests.Read(zip, "xl/workbook.xml").Descendants(s + "definedName").ToArray();
            var authored = Assert.Single(names, name => (string?)name.Attribute("name") == "ChoiceCount");
            var hidden = Assert.Single(names, name => (string?)name.Attribute("hidden") == "1");
            Assert.Equal(authored.Value, hidden.Value);
            Assert.Contains("$A$1", authored.Value, StringComparison.Ordinal);
            Assert.Contains("$B$1", authored.Value, StringComparison.Ordinal);
            var sheet = SpreadsheetPrintTests.Sheet(zip);
            var formula = Assert.Single(sheet.Descendants(s + "f"));
            var rule = Assert.Single(sheet.Descendants(s + "dataValidation"));
            Assert.Equal("ChoiceCount", formula.Value);
            Assert.Null(formula.Attribute("t"));
            Assert.Equal("D1", (string?)rule.Attribute("sqref"));
            Assert.Contains((string?)hidden.Attribute("name") ?? "", rule.Element(s + "formula1")?.Value, StringComparison.Ordinal);
        });
    }
}
