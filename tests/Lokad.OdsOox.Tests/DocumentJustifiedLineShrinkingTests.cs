using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentJustifiedLineShrinkingTests
{
    private const string Setting = "JustifyLinesWithShrinking";
    private const string JustifiedBody = """<text:p text:style-name="J">Able Baker Charlie Delta Echo Foxtrot Golf Hotel</text:p>""";
    private const string JustifiedStyle = """
        <style:style style:name="J" style:family="paragraph">
          <style:paragraph-properties fo:text-align="justify"/>
        </style:style>
        """;
    private const string JustifiedDefault = """<style:default-style style:family="paragraph"><style:paragraph-properties fo:text-align="justify"/></style:default-style>""";

    [Theory]
    [InlineData("automatic", true, true)]
    [InlineData("automatic", false, false)]
    [InlineData("unused-automatic", true, false)]
    [InlineData("unused-named", true, true)]
    [InlineData("default", true, true)]
    public async Task ShrinkingSelectsTheNativeModeForRetainedJustification(string scope, bool shrink, bool modern)
    {
        var automatic = scope is "automatic" or "unused-automatic" ? JustifiedStyle : "";
        var named = scope == "unused-named" ? JustifiedStyle : scope == "default" ? JustifiedDefault : "";
        var body = scope == "automatic" ? JustifiedBody : "<text:p>Body stays editable</text:p>";
        var styles = named.Length == 0 ? "" : "<office:styles>" + named + "</office:styles>";
        using var control = Package(body, automatic, styles);
        using var input = Package(body, automatic, styles);
        AddSettings(control, Group("configuration-settings", ""));
        AddSettings(input, Group("configuration-settings", Flag(shrink)));
        var withoutPolicy = await ConvertBytes(control);
        var bytes = await ConvertBytes(input);
        if (!modern)
        {
            Assert.Equal(withoutPolicy, bytes);
            return;
        }

        using var output = new ZipArchive(new MemoryStream(bytes));
        using var baseline = new ZipArchive(new MemoryStream(withoutPolicy));
        AssertMode15(output);
        Assert.True(XNode.DeepEquals(Read(baseline, "word/document.xml"), Read(output, "word/document.xml")));
        Assert.True(XNode.DeepEquals(Read(baseline, "word/styles.xml"), Read(output, "word/styles.xml")));
        Assert.Single(Read(output, "word/_rels/document.xml.rels").Root?.Elements() ?? [],
            element => (string?)element.Attribute("Target") == "settings.xml");
    }

    [Theory]
    [InlineData("AddExternalLeading", "false")]
    [InlineData("AddParaTableSpacingAtStart", "true")]
    public async Task ShrinkingKeepsLegacyParagraphLayoutWhenTheModesConflict(string name, string value)
    {
        using var control = Package(JustifiedBody, JustifiedStyle, "");
        using var input = Package(JustifiedBody, JustifiedStyle, "");
        var otherSetting = Item(name, "boolean", value);
        AddSettings(control, Group("configuration-settings", otherSetting));
        AddSettings(input, Group("configuration-settings", otherSetting + Flag(true)));
        await AssertLayoutConflict(input, control, true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InlineDrawingsWithVariableLineHeightKeepTheLegacyMode(bool fixedHeight)
    {
        const string picture = """
            <draw:rect draw:name="Box" draw:style-name="G" text:anchor-type="as-char" svg:width="12pt" svg:height="6pt"/>
            """;
        var body = JustifiedBody.Replace("</text:p>", picture + "</text:p>", StringComparison.Ordinal);
        var styles = JustifiedStyle.Replace("fo:text-align=\"justify\"", fixedHeight
            ? "fo:text-align=\"justify\" fo:line-height=\"18pt\"" : "fo:text-align=\"justify\"", StringComparison.Ordinal)
            + """
                <style:style style:name="G" style:family="graphic">
                  <style:graphic-properties style:vertical-rel="baseline" style:vertical-pos="bottom" draw:fill="solid"
                    draw:fill-color="#22cc55" draw:stroke="none"/>
                </style:style>
                """;
        using var control = Package(body, styles, "");
        using var input = Package(body, styles, "");
        AddSettings(control, Group("configuration-settings", ""));
        AddSettings(input, Group("configuration-settings", Flag(true)));
        if (!fixedHeight)
        {
            await AssertLayoutConflict(input, control, true);
            return;
        }

        using var output = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        AssertMode15(output);
        Assert.Single(Read(output, "word/document.xml").Descendants(W + "drawing"));
    }

    [Fact]
    public async Task ShrinkingCannotOverrideNativeAlignmentForAConfinedFloatingDrawing()
    {
        const string placement = """
            style:horizontal-rel="paragraph" style:vertical-rel="paragraph" style:flow-with-text="true" style:wrap="run-through" style:run-through="background"
            """;
        var styles = JustifiedStyle + DocumentDrawingPageCaptureTests.GraphicProperties(placement) + """
            <style:style style:name="Row" style:family="table-row"><style:table-row-properties style:row-height="140pt"/></style:style>
            <style:style style:name="Col" style:family="table-column"><style:table-column-properties style:column-width="200pt"/></style:style>
            <style:style style:name="Cell" style:family="table-cell"><style:table-cell-properties style:vertical-align="middle"/></style:style>
            """;
        var body = JustifiedBody + """
            <table:table><table:table-column table:style-name="Col"/><table:table-row table:style-name="Row"><table:table-cell table:style-name="Cell">
            """ + DocumentDrawingPageCaptureTests.Place("paragraph", 35, 6, false) + "</table:table-cell></table:table-row></table:table>";
        var flags = Item("UseFormerObjectPositioning", "boolean", "false") + Item("DoNotCaptureDrawObjsOnPage", "boolean", "true")
            + Item("ConsiderTextWrapOnObjPos", "boolean", "true") + Item("ForceTopAlignmentInCellWithFloatingAnchor", "boolean", "true");
        using var control = Package(body, styles, "");
        using var input = Package(body, styles, "");
        AddSettings(control, Group("configuration-settings", flags));
        AddSettings(input, Group("configuration-settings", flags + Flag(true)));
        await AssertLayoutConflict(input, control, true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoundaryHyphenationKeepsItsModernMode(bool shrink)
    {
        using var control = Package(JustifiedBody, JustifiedStyle, DocumentDrawingPageCaptureTests.Mode15);
        using var input = Package(JustifiedBody, JustifiedStyle, DocumentDrawingPageCaptureTests.Mode15);
        AddSettings(control, Group("configuration-settings", ""));
        AddSettings(input, Group("configuration-settings", Flag(shrink)));
        if (!shrink)
        {
            await AssertLayoutConflict(input, control, false);
            return;
        }

        var bytes = await ConvertBytes(input);
        Assert.Equal(await ConvertBytes(control), bytes);
        using var output = new ZipArchive(new MemoryStream(bytes));
        AssertMode15(output);
    }

    private static string Flag(bool shrink) => Item(Setting, "boolean", shrink ? "true" : "false");

    private static void AssertMode15(ZipArchive output)
    {
        var mode = Assert.Single(Read(output, "word/settings.xml").Descendants(W + "compatSetting"),
            element => (string?)element.Attribute(W + "name") == "compatibilityMode");
        Assert.Equal("15", (string?)mode.Attribute(W + "val"));
    }

    private static async Task AssertLayoutConflict(MemoryStream input, MemoryStream control, bool shrink)
    {
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting + (shrink ? "=true" : "=false"), error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        var notes = new DiagnosticSink();
        var bytes = await Convert(input, UnsupportedContentHandling.AllowLossy, notes);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(notes.Diagnostics));
        Assert.Equal(await ConvertBytes(control), bytes);
    }
}
