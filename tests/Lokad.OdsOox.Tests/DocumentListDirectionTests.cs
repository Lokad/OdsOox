using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentListDirectionTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private const string Flag = "ListLabelAlignmentIgnoresDirection";
    private const string Modern = "label-alignment";
    private const string MixedWarning = "A list level with physical label alignment uses both paragraph directions.";
    private const string OlderWriter = "LibreOffice/26.2.7.2$Windows_X86_64 LibreOffice_project/example";

    [Theory]
    [InlineData("true", "start", "right")]
    [InlineData("1", "end", "left")]
    [InlineData("0", "start", null)]
    [InlineData("true", "center", null)]
    public async Task OverridesApplyOnlyToTheRightToLeftInstance(string value, string alignment, string? expected)
    {
        using var input = Package(List("Rtl", "Rtl") + List("Ltr", "Ltr"), alignment, Modern, Settings(value));
        await DocumentLayoutSettingsTests.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var ids = NumberingIds(zip);
            Assert.Equal(ids[0], ids[1]); Assert.Equal(ids[2], ids[3]); Assert.NotEqual(ids[0], ids[2]);
            var rtl = Instance(zip, ids[0]);
            var ltr = Instance(zip, ids[2]);
            Assert.Equal((string?)rtl.Element(W + "abstractNumId")?.Attribute(W + "val"), (string?)ltr.Element(W + "abstractNumId")?.Attribute(W + "val"));
            var direction = LevelOverride(rtl, "0");
            Assert.Equal(expected, (string?)direction?.Element(W + "lvlJc")?.Attribute(W + "val"));
            if (direction is not null) { Assert.Equal("4", (string?)direction.Element(W + "start")?.Attribute(W + "val")); }
            Assert.Null(LevelOverride(ltr, "0"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedDirectionsDiagnoseOnceWithoutBreakingTheNativeSequence(bool rightToLeftFirst)
    {
        var body = rightToLeftFirst ? List("Rtl", "Ltr", "Rtl", "Ltr") : List("Ltr", "Rtl", "Ltr", "Rtl");
        using var input = Package(body, "start", Modern, Settings("true"));
        using var control = Package(body, "start", Modern, Settings("false"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("content.xml", failure.Diagnostic.Part);
        Assert.StartsWith(MixedWarning, failure.Diagnostic.Message);

        input.Position = 0; sink = new();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.StartsWith(MixedWarning, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(control), bytes);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Single(NumberingIds(zip).Distinct());
    }

    [Theory]
    [InlineData("label-width-and-position")]
    [InlineData(null)]
    public async Task LegacyAndUnspecifiedPositioningKeepTheirOutput(string? positioning)
    {
        var body = List("Rtl", "Ltr", "Rtl");
        using var input = Package(body, "start", positioning, Settings("true"));
        using var control = Package(body, "start", positioning, Settings("false"));
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(control), await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task LegacyGapAndSignedPositionStayNativeAcrossUniformDirections()
    {
        using var input = Package(List("Ltr", "Ltr") + List("Rtl", "Rtl"), "start", "label-width-and-position", Settings("false"),
            "text:space-before=\"-12pt\" text:min-label-width=\"24pt\" text:min-label-distance=\"6pt\"");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var ids = NumberingIds(zip);
        Assert.Equal(ids[0], ids[1]);
        Assert.Equal(ids[2], ids[3]);
        Assert.NotEqual(ids[0], ids[2]);
        Assert.Null(LevelOverride(Instance(zip, ids[0]), "0"));
        var rtl = Assert.IsType<XElement>(LevelOverride(Instance(zip, ids[2]), "0"));
        Assert.Equal("4", (string?)rtl.Element(W + "start")?.Attribute(W + "val"));
        Assert.Equal("right", (string?)rtl.Element(W + "lvlJc")?.Attribute(W + "val"));
        var numbering = TextDocumentConversionTests.Read(zip, "word/numbering.xml");
        Assert.All(numbering.Descendants(W + "legacy"), legacy =>
        {
            Assert.Equal("0", (string?)legacy.Attribute(W + "legacyIndent"));
            Assert.Equal("120", (string?)legacy.Attribute(W + "legacySpace"));
        });
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var indents = document.Descendants(W + "pPr").Elements(W + "ind").ToArray();
        Assert.Equal(new[] { "240", "240", "480", "480" }, indents.Select(ind => (string?)ind.Attribute(W + "hanging")));
        Assert.All(indents, ind => Assert.Equal("240", (string?)ind.Attribute(W + "left")));
        Assert.Empty(document.Descendants(W + "ptab"));
    }

    [Fact]
    public async Task MixedLegacyDirectionsKeepOneNumberingInstanceWithADiagnostic()
    {
        using var input = Package(List("Ltr", "Rtl", "Ltr"), "end", "label-width-and-position", Settings("false"),
            "text:min-label-width=\"24pt\"");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.StartsWith(MixedWarning, error.Diagnostic.Message);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.StartsWith(MixedWarning, Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var id = Assert.Single(NumberingIds(zip).Distinct());
        Assert.Null(LevelOverride(Instance(zip, id), "0"));
    }

    [Fact]
    public async Task NestedLevelsResolveDirectionIndependentlyWithinOneList()
    {
        using var input = Package("""
            <text:list text:style-name="L"><text:list-item text:start-value="4"><text:p text:style-name="Rtl">Parent</text:p>
              <text:list><text:list-item><text:p text:style-name="Ltr">Child</text:p></text:list-item></text:list>
            </text:list-item></text:list>
            """, "start", Modern, Settings("true"));
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var id = Assert.Single(NumberingIds(zip).Distinct());
        var instance = Instance(zip, id);
        Assert.Equal("right", (string?)LevelOverride(instance, "0")?.Element(W + "lvlJc")?.Attribute(W + "val"));
        Assert.Null(LevelOverride(instance, "1"));
    }

    [Theory]
    [InlineData(OlderWriter, true, null, "right")]
    [InlineData(OlderWriter, true, "false", null)]
    [InlineData(OlderWriter, false, null, null)]
    [InlineData("LibreOffice/26.8.2.2$Windows_X86_64 LibreOffice_project/example", true, null, null)]
    [InlineData("LibreOffice/26.2.7.2$Windows_X86_64 LibreOffice_project", true, null, null)]
    [InlineData("OpenOffice.org/3.3$Windows_X86 OpenOffice.org_project/330m20$Build-9567", true, null, "right")]
    [InlineData("OpenOffice/4.1.15$Windows_X86 Apache_OpenOffice/415m5$Build-9813", true, null, null)]
    public async Task AnOmittedFlagUsesTheRecognizedProducerDefault(string generator, bool configuration, string? value, string? expected)
    {
        using var input = Package(List("Rtl", "Rtl"), "start", Modern, configuration ? Settings(value) : null);
        MetadataTestPackages.WithMetadata(input, $"<meta:generator>{generator}</meta:generator>");
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var direction = LevelOverride(Instance(zip, NumberingIds(zip)[0]), "0");
        Assert.Equal(expected, (string?)direction?.Element(W + "lvlJc")?.Attribute(W + "val"));
    }

    private static string[] NumberingIds(ZipArchive zip) => TextDocumentConversionTests.Read(zip, "word/document.xml")
        .Descendants(W + "numId").Select(node => (string?)node.Attribute(W + "val") ?? throw new InvalidDataException()).ToArray();

    private static XElement Instance(ZipArchive zip, string id) => TextDocumentConversionTests.Read(zip, "word/numbering.xml")
        .Descendants(W + "num").Single(node => (string?)node.Attribute(W + "numId") == id);

    private static XElement? LevelOverride(XElement instance, string index) => instance.Elements(W + "lvlOverride")
        .Single(node => (string?)node.Attribute(W + "ilvl") == index).Element(W + "lvl");

    private static string Settings(string? value) => DocumentSettingsTests.Group("configuration-settings", value is null
        ? DocumentSettingsTests.Item("SaveGlobalDocumentLinks", "boolean", "false") : DocumentSettingsTests.Item(Flag, "boolean", value));

    private static string List(params string[] directions) => "<text:list text:style-name=\"L\">" + string.Concat(directions.Select((direction, index) =>
        $"<text:list-item{(index == 0 ? " text:start-value=\"4\"" : "")}><text:p text:style-name=\"{direction}\">{direction}{index}</text:p></text:list-item>")) + "</text:list>";

    private static MemoryStream Package(string body, string alignment, string? positioning, string? settings, string legacy = "")
    {
        const string modern = "<style:list-level-label-alignment fo:margin-left=\"30pt\" fo:text-indent=\"-18pt\" text:label-followed-by=\"space\"/>";
        var layout = positioning is null ? "" : $"""
            <style:list-level-properties fo:text-align="{alignment}" text:list-level-position-and-space-mode="{positioning}" {legacy}>
              {(positioning == Modern ? modern : "")}
            </style:list-level-properties>
            """;
        var input = TextDocumentConversionTests.Package(body, "", $"""
            <office:styles>
              <style:style style:name="Ltr" style:family="paragraph"><style:paragraph-properties style:writing-mode="lr-tb"/></style:style>
              <style:style style:name="Rtl" style:family="paragraph"><style:paragraph-properties style:writing-mode="rl-tb"/></style:style>
              <text:list-style style:name="L">
                <text:list-level-style-number text:level="1" style:num-format="1" style:num-suffix=")">{layout}</text:list-level-style-number>
                <text:list-level-style-number text:level="2" style:num-format="1" style:num-suffix=".">{layout}</text:list-level-style-number>
              </text:list-style>
            </office:styles>
            """);
        if (settings is not null) { DocumentSettingsTests.AddSettings(input, settings); }
        return input;
    }
}
