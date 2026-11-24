using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeaderFooterTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentHeaderSpacingTests
{
    private const string Setting = "HeaderSpacingBelowLastPara";
    private const string Margin = "fo:margin-bottom=\"10pt\"";
    private const string First = "<text:p text:style-name=\"Gap\">First</text:p>";
    private const string Last = "<text:p text:style-name=\"Gap\">Last</text:p>";

    [Theory]
    [InlineData("header", null, "0")]
    [InlineData("footer", "0", "0")]
    [InlineData("footer", "true", null)]
    public async Task SuppressionAppliesOnlyToTheFinalParagraphAndKeepsTheNamedStyle(string kind, string? flag, string? after)
    {
        var section = "<text:section text:name=\"Tail\">" + Last + "</text:section>";
        using var source = Source(kind, First + section, Margin, flag, false);
        using var package = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var story = Read(package, "word/" + kind + "1.xml");
        Assert.Null(After(Paragraph(story, "First")));
        Assert.Equal(after, After(Paragraph(story, "Last")));
        var style = Paragraph(story, "First").Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val");
        Assert.NotNull(style);
        Assert.Equal(style.Value, (string?)Paragraph(story, "Last").Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        var named = Assert.Single(Read(package, "word/styles.xml").Descendants(W + "style"), el => (string?)el.Attribute(W + "styleId") == style.Value);
        Assert.Equal("200", After(named));
        Assert.Null(After(Paragraph(Read(package, "word/document.xml"), "Body margin")));
    }

    [Theory]
    [InlineData("<text:p/>")]
    [InlineData("<table:table><table:table-column/><table:table-row><table:table-cell><text:p text:style-name=\"Gap\">Cell</text:p></table:table-cell></table:table-row></table:table>")]
    public async Task AnEmptyParagraphOrTableCanFollowAnUnchangedSpacedParagraph(string ending)
    {
        using var source = Source("header", First + ending, Margin, "false", false);
        using var package = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var story = Read(package, "word/header1.xml");
        Assert.Null(After(Paragraph(story, "First")));
        if (ending.StartsWith("<table:", StringComparison.Ordinal)) { Assert.Null(After(Paragraph(story, "Cell"))); }
    }

    [Theory]
    [InlineData("fo:line-height=\"200%\"", "1", "480", "614")]
    [InlineData("fo:line-height=\"150.5%\"", "true", "361", "411")]
    [InlineData("fo:line-height=\"200%\"", "false", "480", "0")]
    [InlineData("fo:line-height=\"36pt\"", "true", "720", null)]
    [InlineData("style:line-height-at-least=\"36pt\"", "true", "720", null)]
    public async Task OnlyEnabledProportionalLeadingAddsToTheFinalMargin(string lineHeight, string flag, string line, string? after)
    {
        using var source = Source("header", First + Last, Margin + " " + lineHeight, flag, true);
        using var package = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var story = Read(package, "word/header1.xml");
        Assert.Null(After(Paragraph(story, "First")));
        var last = Paragraph(story, "Last");
        Assert.Equal(after, After(last));
        Assert.Equal(line, (string?)last.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line"));
    }

    [Fact]
    public async Task MissingFontSizeRequiresLossPermissionForEnabledProportionalLeading()
    {
        using var source = Source("header", Last, Margin + " fo:line-height=\"200%\"", "true", false);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains(Setting, error.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var sink = new DiagnosticSink();
        using var package = new ZipArchive(new MemoryStream(await Convert(source, UnsupportedContentHandling.AllowLossy, sink)));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Null(After(Paragraph(Read(package, "word/header1.xml"), "Last")));
    }

    [Theory]
    [InlineData("string", "false", false)]
    [InlineData("boolean", "no", false)]
    [InlineData("boolean", "false", true)]
    public async Task TheSettingRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        using var source = Package("<text:p/>", "", "");
        var item = Item(Setting, type, value);
        AddSettings(source, Group("configuration-settings", duplicate ? item + Item(Setting, "boolean", "true") : item));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => Convert(source, UnsupportedContentHandling.AllowLossy, new DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
    }

    private static XElement Paragraph(XDocument document, string text) => Assert.Single(document.Descendants(W + "p"), element => element.Descendants(W + "t").Any(run => run.Value == text));

    private static string? After(XElement node) => (string?)node.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "after");

    private static MemoryStream Source(string kind, string story, string properties, string? flag, bool explicitFontSize)
    {
        var font = explicitFontSize ? "<style:text-properties fo:font-size=\"18pt\"/>" : "";
        var named = "<office:styles><style:style style:family=\"paragraph\" style:name=\"Gap\"><style:paragraph-properties " + properties
            + "/>" + font + "</style:style></office:styles>";
        var source = Package("<text:p text:style-name=\"A\">Body</text:p><text:p text:style-name=\"Gap\">Body margin</text:p>", BodyStyles,
            named + Styles("<style:" + kind + ">" + story + "</style:" + kind + ">", "", ""));
        if (flag is not null) { AddSettings(source, Group("configuration-settings", Item(Setting, "boolean", flag))); }
        return source;
    }
}
