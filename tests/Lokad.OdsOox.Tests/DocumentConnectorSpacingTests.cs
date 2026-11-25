namespace Lokad.OdsOox.Tests;

public sealed class DocumentConnectorSpacingTests
{
    private const string Spacing = """
        draw:start-line-spacing-horizontal="2.5cm" draw:start-line-spacing-vertical="-1mm"
        draw:end-line-spacing-horizontal=".5px" draw:end-line-spacing-vertical="0.pt"
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectorSpacingDoesNotAffectOrdinaryStraightLines(bool defaultStyle)
    {
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var control = Input(defaultStyle, "", "");
        using var configured = Input(defaultStyle, Spacing, "");
        var expected = await DocumentSettingsTests.Convert(control, UnsupportedContentHandling.Strict, diagnostics);
        var actual = await DocumentSettingsTests.Convert(configured, UnsupportedContentHandling.Strict, diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("+2cm")]
    [InlineData("1em")]
    [InlineData(".mm")]
    [InlineData("1e2pt")]
    public async Task InvalidConnectorSpacingFailsUnderBothPolicies(string distance)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            using var input = Input(true, $"draw:end-line-spacing-vertical=\"{distance}\"", "");
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, policy, diagnostics));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Contains("connector spacing distance", error.Diagnostic.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AConnectorStillRequiresLossPermission()
    {
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        using var control = Input(true, Spacing, "");
        using var input = Input(true, Spacing, """
            <draw:connector text:anchor-type="paragraph" svg:x1="1cm" svg:y1="2cm" svg:x2="3cm" svg:y2="4cm"
              svg:viewBox="0 0 2000 2000"/>
            """);
        var error = await Assert.ThrowsAsync<ConversionException>(
            () => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, diagnostics));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Contains("saved connector route has no qualified native geometry", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        diagnostics.Diagnostics.Clear();
        input.Position = 0;
        var fallback = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, diagnostics);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(diagnostics.Diagnostics).Message);
        var expected = await DocumentSettingsTests.Convert(control, UnsupportedContentHandling.Strict, new());
        Assert.Equal(expected, fallback);
    }

    private static MemoryStream Input(bool defaultStyle, string spacing, string extra)
    {
        const string line = """
            <draw:line text:anchor-type="paragraph" draw:style-name="Line"
              svg:x1="1cm" svg:y1="2cm" svg:x2="3cm" svg:y2="4cm"/>
            """;
        var scope = defaultStyle ? $"<office:styles><style:default-style style:family=\"graphic\"><style:graphic-properties {spacing}/></style:default-style></office:styles>" : "";
        var properties = defaultStyle ? "" : spacing;
        var style = $"""
            <style:style style:name="Line" style:family="graphic">
              <style:graphic-properties draw:stroke="solid" svg:stroke-color="#000000" {properties}/>
            </style:style>
            """;
        return TextDocumentConversionTests.Package("<text:p>Line" + line + extra + "</text:p>", style, scope);
    }
}
