using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PictureTransformTests
{
    [Theory]
    [InlineData("ods")]
    [InlineData("odt")]
    public async Task FixedPictureTransformsRetainLivePlacementAndMedia(string family)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("picture-transform." + family + ".xml");
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/picture-transform-expectations.json");
        void Inspect(string path) => Assert.Empty(ContentExpectations.CheckNative(path, expected, "picture-transform"));
        if (family == "odt") { await DocumentOutputAssertions.Inspect(fixture.Output, Inspect); }
        else { await SpreadsheetOutputAssertions.Inspect(fixture.Output, Inspect); }
    }

    [Theory]
    [InlineData("rotate(NaN)", ConversionFailure.InvalidInput)]
    [InlineData("rotate(0 1)", ConversionFailure.InvalidInput)]
    [InlineData("translate(1cm,)", ConversionFailure.InvalidInput)]
    [InlineData("rotate(0.3) scale(2)", ConversionFailure.UnsupportedContent)]
    [InlineData("translate(100000000cm)", ConversionFailure.UnsupportedInput)]
    public async Task InvalidOrUnrepresentedTransformReportsItsFailure(string transform, ConversionFailure failure)
    {
        using var input = FixedSheetPicture(" draw:transform=\"" + transform + "\"");
        await SpreadsheetPrintTests.Reject(input, failure);
    }

    [Fact]
    public async Task MixedUnmappedTransformLeavesTheOriginalPictureWithLossPermission()
    {
        using var plain = FixedSheetPicture("");
        using var input = FixedSheetPicture(" draw:transform=\"translate(3cm) scale(2)\"");
        using var baseline = await SpreadsheetFormulaTests.Convert(plain);
        using var actual = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, actual, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(diagnostics.Diagnostics).Severity);
        Assert.Equal(baseline.ToArray(), actual.ToArray());
        Assert.Equal(0, budget.Current);
    }

    private static MemoryStream FixedSheetPicture(string attributes)
    {
        var drawing = SpreadsheetImageTests.Frame("svg:x=\"1cm\" svg:y=\"2cm\" svg:width=\"4cm\" svg:height=\"2cm\"" + attributes);
        return SpreadsheetImageTests.Source(SpreadsheetImageTests.Table("<table:shapes>" + drawing + "</table:shapes>"),
            "", TextDocumentImageTests.Png, "image/png");
    }
}
