using System.IO.Compression;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentHiddenTextLineHeightTests
{
    private const string Setting = "IgnoreHiddenCharsForLineCalculation";
    private const string Break = "<text:line-break/>";
    private const string Styles = """
        <office:styles>
          <style:default-style style:family="paragraph"><style:text-properties fo:font-family="Arial" fo:font-size="12pt"/></style:default-style>
          <style:style style:name="Tall" style:family="text"><style:text-properties fo:font-size="40pt" text:display="none"/></style:style>
          <style:style style:name="Normal" style:family="text"><style:text-properties text:display="none"/></style:style>
          <style:style style:name="Small" style:family="text"><style:text-properties fo:font-size="6pt" text:display="none"/></style:style>
          <style:style style:name="Visible" style:family="text"><style:text-properties text:display="true"/></style:style>
        </office:styles>
        """;

    [Theory]
    [InlineData("unused-styles", true, true)]
    [InlineData("visible-reset", true, true)]
    [InlineData("mixed", false, true)]
    [InlineData("leading", false, true)]
    [InlineData("trailing", false, true)]
    [InlineData("hidden-break", false, true)]
    [InlineData("hidden-tab", false, true)]
    [InlineData("smaller-mixed", true, true)]
    [InlineData("matching-blank", true, true)]
    [InlineData("tall-blank", false, false)]
    [InlineData("small-blank", false, false)]
    [InlineData("blank-with-spaces", false, true)]
    [InlineData("matching-terminal", true, true)]
    [InlineData("tall-terminal", false, false)]
    [InlineData("fully-hidden-paragraph", false, false)]
    public async Task HiddenRunsUseNativeWordFormattingWhereTheirLineMetricsMatch(string shape, bool allowFalse, bool allowTrue)
    {
        var tall = Hidden("Tall", "secret");
        var normal = Hidden("Normal", "secret");
        var small = Hidden("Small", "secret");
        var content = shape switch
        {
            "unused-styles" => "<text:p>ordinary text</text:p>",
            "visible-reset" => Paragraph(Hidden("Tall", "<text:span text:style-name=\"Visible\">shown</text:span>")),
            "leading" => Paragraph("before" + Break + tall + " visible" + Break + "after"),
            "trailing" => Paragraph("before" + Break + "visible" + tall + Break + "after"),
            "hidden-break" => Paragraph("left" + Hidden("Tall", "se" + Break + "cret") + "right"),
            "hidden-tab" => Paragraph("left" + Hidden("Tall", "se<text:tab/>cret") + "right"),
            "smaller-mixed" => Paragraph("left" + small + "right"),
            "matching-blank" => Paragraph("before" + Break + normal + Break + "after"),
            "tall-blank" => Paragraph("before" + Break + tall + Break + "after"),
            "small-blank" => Paragraph("before" + Break + small + Break + "after"),
            "blank-with-spaces" => Paragraph("before" + Break + "<text:s text:c=\"3\"/>" + tall + Break + "after"),
            "matching-terminal" => Paragraph("before" + Break + normal) + Paragraph("after"),
            "tall-terminal" => Paragraph("before" + Break + tall) + Paragraph("after"),
            "fully-hidden-paragraph" => Paragraph("before") + Paragraph(normal) + Paragraph("after"),
            _ => Paragraph("left" + tall + "right")
        };
        using var control = Source(content, "");
        var expected = await ConvertBytes(control);
        using var archive = new ZipArchive(new MemoryStream(expected));
        var runs = Read(archive, "word/document.xml").Descendants(W + "r");
        var hidden = runs.Where(run => (string?)run.Element(W + "rPr")?.Element(W + "vanish")?.Attribute(W + "val") == "1").ToArray();
        if (shape is "unused-styles" or "visible-reset") { Assert.Empty(hidden); }
        else { Assert.Equal("secret", string.Concat(hidden.SelectMany(run => run.Elements(W + "t")).Select(text => text.Value))); }
        if (shape == "hidden-break") { Assert.Single(hidden.SelectMany(run => run.Elements(W + "br"))); }
        if (shape == "hidden-tab") { Assert.Single(hidden.SelectMany(run => run.Elements(W + "tab"))); }

        foreach (var (flag, qualified) in new[] { ("false", allowFalse), ("true", allowTrue) })
        {
            using var input = Source(content, Item(Setting, "boolean", flag));
            if (qualified) { Assert.Equal(expected, await ConvertBytes(input)); continue; }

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
    public async Task TheLineHeightFlagRequiresAValidBoolean(string type, string value)
    {
        using var input = Source(Paragraph("plain text"), Item(Setting, type, value));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static string Hidden(string style, string text) => $"<text:span text:style-name=\"{style}\">{text}</text:span>";
    private static string Paragraph(string text) => $"<text:p>{text}</text:p>";

    private static MemoryStream Source(string body, string flag)
    {
        var source = Package(body, "", Styles);
        AddSettings(source, Group("configuration-settings", Item("AddExternalLeading", "boolean", "true") + flag));
        return source;
    }
}
