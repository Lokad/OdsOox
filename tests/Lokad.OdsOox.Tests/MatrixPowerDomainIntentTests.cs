namespace Lokad.OdsOox.Tests;

public sealed class MatrixPowerDomainFixture() : SemanticFeatureFixture("power-matrix-domains.ods.xml",
    "features/power-matrix-domains-expectations.json", ["content", "calculations"]);

public sealed class MatrixPowerDomainIntentTests(MatrixPowerDomainFixture fixture) : IClassFixture<MatrixPowerDomainFixture>
{
    [Theory]
    [InlineData("C2", "-1,#NUM!", "-1,-1")]
    [InlineData("D3", "NA()", "1/0")]
    [InlineData("D5", "POWER(2,53)", "POWER(2,52)")]
    public Task MatrixPowerChecksDetectWrongDomains(string cell, string token, string replacement)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, cell, token, replacement, "calculations");
}
