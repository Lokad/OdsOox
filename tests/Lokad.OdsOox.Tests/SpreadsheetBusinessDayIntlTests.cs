using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class BusinessDayIntlFixture() : SemanticFeatureFixture(
    "business-day-intl.ods.xml", "features/business-day-intl-expectations.json", ["content", "calculations"]);

public sealed class SpreadsheetBusinessDayIntlIntentTests(BusinessDayIntlFixture fixture) : IClassFixture<BusinessDayIntlFixture>
{
    [Theory]
    [InlineData("F1", "INT(_xlpm.o.rawOffset)", "TRUNC(_xlpm.o.rawOffset)", "calculations")]
    [InlineData("F8", "{\"\"}", "{0}", "calculations")]
    [InlineData("F11", "rawWeek,D11,", "rawWeek,D26,", "calculations")]
    [InlineData("F13", "WORKDAY.INTL(_xlpm.o.origin,_xlpm.o.remaining,_xlpm.o.week)", "WORKDAY.INTL(_xlpm.o.origin,_xlpm.o.remaining,1)", "calculations")]
    [InlineData("F10", "754.25", "-1", "content")]
    public Task AliasesCheckRoundingRangedInputsAndCachesIndependently(string address, string authored, string replacement, string affected)
        => NativeDocumentMutation.CheckSpreadsheetFormulaMutation(fixture, address, authored, replacement, affected);
}

public sealed class SpreadsheetBusinessDayIntlTests
{
    [Fact]
    public async Task RefusalAndCancellationRefundStorageForComposedAliases()
    {
        using var source = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell(
            "of:=COM.MICROSOFT.WORKDAY.INTL(EOMONTH(45351;0)+1;COM.MICROSOFT.NETWORKDAYS.INTL(45351;45352);[.D1];[.B2:.C5])",
            "float", "987.125"), "");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("COM.MICROSOFT.WORKDAY.INTL(45351;1;{0;0;0;0;0;1;1})")]
    [InlineData("COM.MICROSOFT.NETWORKDAYS.INTL(45351;45355;[.B1:.B2])")]
    [InlineData("COM.MICROSOFT.WORKDAY.INTL(45351;1;1;{\"3/1/2024\"})")]
    public async Task UnqualifiedInputsRequireLossPermission(string expression)
    {
        using var input = SpreadsheetFormulaTests.Input(SpreadsheetFormulaTests.Cell("of:=" + expression, "float", "567"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);

        input.Position = 0; output.SetLength(0); sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        using var zip = new ZipArchive(output);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Empty(sheet.Descendants(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("567", Assert.Single(sheet.Descendants(SpreadsheetPrintTests.S + "v")).Value);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
    }
}
