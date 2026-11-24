using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentWhitespaceLineHeightTests
{
    private const string Setting = "IgnoreTabsAndBlanksForLineCalculation";
    private const string InlineEquation = """
        <draw:frame text:anchor-type="as-char"><draw:object><math xmlns="http://www.w3.org/1998/Math/MathML"><mi>x</mi></math></draw:object></draw:frame>
        """;
    private const string Styles = """
        <style:style style:name="Tall" style:family="text"><style:text-properties fo:font-size="40pt"/></style:style>
        <style:style style:name="Blue" style:family="text"><style:text-properties fo:color="#0000ff"/></style:style>
        <style:style style:name="Tabs" style:family="paragraph"><style:paragraph-properties>
          <style:tab-stops><style:tab-stop style:position="2in"/></style:tab-stops>
        </style:paragraph-properties></style:style>
        """;

    [Theory]
    [InlineData("Caf&#233; text<text:s text:c=\"3\"/><text:span text:style-name=\"Blue\">still blue</text:span>", false)]
    [InlineData("start<text:line-break/><text:s/><text:tab/><text:line-break/>end", false)]
    [InlineData("x<text:span text:style-name=\"Tall\">&#xA0;&#x2009;</text:span>y", false)]
    [InlineData("x<text:span text:style-name=\"Tall\">   </text:span>", false)]
    [InlineData("x<text:span text:style-name=\"Tall\"><text:s/></text:span>y", true)]
    [InlineData("x<text:span text:style-name=\"Tall\"> </text:span>y", true)]
    [InlineData("x<text:span text:style-name=\"Tall\">&#x2002;&#x2003;&#x2005;</text:span>y", true)]
    [InlineData("x<text:span text:style-name=\"Tall\"><text:tab/></text:span>y", true)]
    [InlineData("start<text:line-break/><text:span text:style-name=\"Tall\"><text:s/></text:span><text:line-break/>end", true)]
    [InlineData("Latin &#x4E16;&#x754C;", true)]
    [InlineData("ordinary spaces<text:line-break/>" + InlineEquation, true)]
    [InlineData(InlineEquation + "<text:line-break/>ordinary spaces", true)]
    [InlineData("before it<text:line-break/>" + InlineEquation + "<text:line-break/>after it", true)]
    [InlineData("ordinary spaces<text:line-break/><text:span text:style-name=\"Tall\">TallWord</text:span>", false)]
    [InlineData("<text:span text:style-name=\"Tall\">TallWord</text:span><text:line-break/>ordinary spaces", false)]
    [InlineData("ordinary spaces<text:line-break/><text:span text:style-name=\"Tall\">TallWord</text:span><text:line-break/>ordinary spaces", false)]
    [InlineData("ordinary spaces<text:line-break/>&#x4E16;&#x754C;", false)]
    [InlineData("ordinary spaces<text:span text:style-name=\"Tall\"><text:line-break/></text:span>TallWord", true)]
    [InlineData("before it " + InlineEquation + "<text:line-break/>after it", true)]
    [InlineData("before it<text:line-break/>" + InlineEquation + " after it", true)]
    [InlineData("ordinary spaces<text:span text:style-name=\"Tall\"><text:line-break/></text:span>" + InlineEquation, true)]
    [InlineData("ordinary spaces<text:line-break/>" + InlineEquation + "<text:tab/>right", true)]
    public async Task ExplicitFlagsDistinguishInactiveAndLayoutSensitiveParagraphs(string text, bool diagnose)
    {
        using var baseline = Source(text, "");
        var expected = await ConvertBytes(baseline);
        foreach (var flag in new[] { "false", "true" })
        {
            using var input = Source(text, Item(Setting, "boolean", flag));
            if (!diagnose)
            {
                Assert.Equal(expected, await ConvertBytes(input));
                continue;
            }

            var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal("settings.xml", error.Diagnostic.Part);
            Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);
            input.Position = 0;
            var sink = new DiagnosticSink();
            Assert.Equal(expected, await Convert(input, UnsupportedContentHandling.AllowLossy, sink));
            Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        }
    }

    [Theory]
    [InlineData("string", "true")]
    [InlineData("boolean", "on")]
    public async Task InactiveFlagsStillRequireAValidBoolean(string type, string value)
    {
        using var input = Source("plain text", Item(Setting, type, value));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static MemoryStream Source(string text, string policy)
    {
        var source = Package($"<text:p text:style-name=\"Tabs\">{text}</text:p>", Styles, "");
        AddSettings(source, Group("configuration-settings", Item("AddExternalLeading", "boolean", "true") + policy));
        return source;
    }
}
