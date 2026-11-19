namespace Lokad.OdsOox.Tests;

public sealed class WorkdayFixture() : SemanticFeatureFixture(
    "workday.ods.xml", "features/workday-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetWorkdayIntentTests(WorkdayFixture fixture) : IClassFixture<WorkdayFixture>
{
    [Theory]
    [InlineData("E3", "TRUNC(_xlpm.o.rawOffset)", "INT(_xlpm.o.rawOffset)", "calculations")]
    [InlineData("E6", "TRUNC($D$5:$D$6*1)", "INT($D$5:$D$6*1)", "calculations")]
    [InlineData("E7", "IF(_xlpm.o.targetEarly,61,60)", "IF(_xlpm.o.targetEarly,61,61)", "calculations")]
    [InlineData("E8", "IF(_xlpm.o.targetEarly,61,60)", "IF(_xlpm.o.targetEarly,60,60)", "calculations")]
    [InlineData("E7", "987.875", "65", "content")]
    public Task DirectionRoundingAndCacheHaveSeparateIntents(string address, string authored, string replacement, string affected)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, address, authored, replacement, affected);
}

public sealed class SpreadsheetWorkdayTests
{
    [Fact]
    public async Task ComposedOffsetsRefundStorageAfterRefusalAndCancellation()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=WORKDAY(EOMONTH(45351;0)+1;NETWORKDAYS(45351;45352);[.B2:.C5];[.D1:.J1])", "float", "987.125"), "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("WORKDAY(45351;)", ConversionFailure.InvalidInput)]
    [InlineData("WORKDAY(45351;[.B1:.B2])", ConversionFailure.UnsupportedContent)]
    public async Task MissingOrNonscalarOffsetsAreDiagnosed(string expression, ConversionFailure failure)
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "567"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }
}
