namespace Lokad.OdsOox.Tests;

public sealed class ConditionalBranchesFixture() : SemanticFeatureFixture("conditional-branches.ods.xml",
    "features/conditional-branches-expectations.json", ["content", "calculations"]);

public sealed class ConditionalBranchesIntentTests(ConditionalBranchesFixture fixture) : IClassFixture<ConditionalBranchesFixture>
{
    [Theory]
    [InlineData("A1", "f", """IF('Inputs O''Brien'!A1>=8,"high","low")""", "calculations")]
    [InlineData("A2", "f", """_xlfn.SWITCH('Inputs O''Brien'!B1,"BLUE",9,"blue",2,"red",4,7)""", "calculations")]
    [InlineData("A5", "f", """IFERROR(_xlfn.IFS('Inputs O''Brien'!A1>0,1/0,TRUE(),'Inputs O''Brien'!C1),0)""", "calculations")]
    [InlineData("A3", "v", "3", "content")]
    public Task BranchSelectionAndSavedValuesHaveIndependentChecks(string address, string field, string replacement, string affectedIntent) =>
        fixture.WithCopyAsync((path, expectations) =>
            SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(path, expectations, address, field, replacement, affectedIntent));

    [Fact]
    public Task NumericSwitchDefaultHasAnIndependentCalculationCheck() =>
        fixture.WithCopyAsync((path, expectations) => SpreadsheetFormulaTests.AssertMutationFailsOnlyIntent(
            path, expectations, "A4", "f", formula => formula[..^1] + ",\"none\")", "calculations"));
}
