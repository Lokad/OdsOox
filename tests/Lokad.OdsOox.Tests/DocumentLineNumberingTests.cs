using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.DocumentOutputAssertions;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentLineNumberingTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public async Task ActiveConfigurationCreatesASectionWithoutOtherPageSettings()
    {
        using var source = Package("text:increment=\"5\" text:offset=\"0.1in\" text:restart-on-page=\"true\"", "");
        var output = await TextDocumentConversionTests.ConvertBytes(source);
        await Inspect(output, path => Assert.Empty(LineNumberingExpectations.Check(path, JsonSerializer.SerializeToElement(new { lineNumbering = new { sections = new[] { new { enabled = true, countBy = 5, distance = 144, restart = "newPage" } } } }))));
    }

    [Theory]
    [InlineData(true, false, "Liberation Sans", "30", "2255AA")]
    [InlineData(true, true, "Tahoma", "22", "114477")]
    [InlineData(false, false, "Liberation Serif", "24", "000000")]
    public async Task ActiveEmptyWriterBuiltInLineStyleUsesParagraphDocumentDefaults(bool writer, bool explicitFormatting,
        string face, string halfPoints, string color)
    {
        var local = explicitFormatting
            ? """<style:text-properties fo:font-family="Tahoma" fo:font-size="11pt" fo:color="#114477"/>"""
            : "";
        using var source = TextDocumentConversionTests.Package("<text:p>Keep</text:p>", "",
            """
            <office:styles>
              <style:default-style style:family="paragraph">
                <style:text-properties fo:font-family="Liberation Sans" fo:font-size="15pt" fo:color="#2255AA"/>
              </style:default-style>
              <style:style style:name="Line_20_numbering" style:display-name="Line numbering" style:family="text">
            """ + local + """
              </style:style>
              <text:linenumbering-configuration text:offset="0.1in" text:style-name="Line_20_numbering"/>
            </office:styles>
            """);
        if (writer) { MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }
        var output = await TextDocumentConversionTests.ConvertBytes(source);
        using var zip = new ZipArchive(new MemoryStream(output));
        var marker = Assert.Single(TextDocumentConversionTests.Read(zip, "word/styles.xml").Descendants(W + "style"),
            style => (string?)style.Attribute(W + "styleId") == "LineNumber");
        var run = Assert.IsType<XElement>(marker.Element(W + "rPr"));
        Assert.Equal(face, (string?)run.Element(W + "rFonts")?.Attribute(W + "ascii"));
        Assert.Equal(face, (string?)run.Element(W + "rFonts")?.Attribute(W + "hAnsi"));
        Assert.Equal(halfPoints, (string?)run.Element(W + "sz")?.Attribute(W + "val"));
        Assert.Equal(color, (string?)run.Element(W + "color")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("1", 1)] [InlineData("005", 5)] [InlineData(" +005 ", 5)] [InlineData("100", 100)]
    public async Task NativeIncrementsRetainTheirDeclaredValue(string increment, int expected)
    {
        using var source = Package("text:offset=\"0.1in\" text:increment=\"" + increment + "\"", ""); var output = await TextDocumentConversionTests.ConvertBytes(source);
        await Inspect(output, path => Assert.Empty(LineNumberingExpectations.Check(path, JsonSerializer.SerializeToElement(new { lineNumbering = new { sections = new[] { new { enabled = true, countBy = expected, restart = "continuous" } } } }))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("text:number-lines=\"true\" ")]
    [InlineData("text:number-lines=\"1\" ")]
    public async Task ActiveNumberingUsesWritersDefaultWhenTheIncrementIsOmitted(string activation)
    {
        const string offset = "text:offset=\"0.1in\"";
        using var implicitFive = Package(activation + offset, "");
        using var explicitFive = Package(activation + offset + " text:increment=\"5\"", "");
        using var explicitOne = Package(activation + offset + " text:increment=\"1\"", "");
        var output = await TextDocumentConversionTests.ConvertBytes(implicitFive);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(explicitFive), output);
        Assert.NotEqual(await TextDocumentConversionTests.ConvertBytes(explicitOne), output);
    }

    [Theory]
    [InlineData("0", ConversionFailure.UnsupportedInput)] [InlineData("101", ConversionFailure.UnsupportedInput)]
    [InlineData("-0", ConversionFailure.UnsupportedInput)]
    [InlineData("999999999999999999999999", ConversionFailure.UnsupportedInput)]
    [InlineData("-1", ConversionFailure.InvalidInput)] [InlineData("1.5", ConversionFailure.InvalidInput)]
    public async Task IncrementBoundsAndInvalidValuesFailUnderBothPolicies(string increment, ConversionFailure failure)
    { await Fails("text:increment=\"" + increment + "\"", "", failure); }

    [Theory]
    [InlineData("text:number-lines=\"maybe\"")] [InlineData("text:count-empty-lines=\"maybe\"")]
    [InlineData("text:count-in-text-boxes=\"maybe\"")] [InlineData("text:restart-on-page=\"maybe\"")]
    [InlineData("text:number-position=\"middle\"")] [InlineData("style:num-letter-sync=\"maybe\"")]
    [InlineData("text:style-name=\"Missing\"")]
    public Task KnownInvalidFlagsAndStyleReferencesRemainErrors(string attributes) => Fails(attributes, "", ConversionFailure.InvalidInput);

    [Theory]
    [InlineData("text:number-position=\"right\"")] [InlineData("text:number-position=\"outer\"")]
    [InlineData("text:count-empty-lines=\"false\"")] [InlineData("text:count-in-text-boxes=\"true\"")]
    [InlineData("style:num-format=\"I\"")] [InlineData("style:num-letter-sync=\"true\"")]
    public async Task UnmappedPoliciesAreDiagnosedAndKeepTheQualifiedFallback(string attributes)
    {
        using var source = Package("text:offset=\"0.1in\" " + attributes, ""); var (output, sink) = await Lossy(source); Assert.Single(sink.Diagnostics);
        await Inspect(output, path => Assert.Empty(LineNumberingExpectations.Check(path, JsonSerializer.SerializeToElement(new { lineNumbering = new { sections = new[] { new { enabled = true, countBy = 5, restart = "continuous" } } } }))));
        source.Position = 0; await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(source));
    }

    [Theory]
    [InlineData("false")] [InlineData("0")] [InlineData(" \tfalse&#xA; ")]
    public async Task DisabledNumberingWithoutOtherParametersHasNoNativeConfiguration(string flag)
    {
        using var source = Package("xmlns:n=\"urn:unused\" text:number-lines=\"" + flag + "\"", "");
        using var control = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">Keep</text:p>", "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties/></style:style>", "");
        var (output, sink) = await Lossy(source);
        Assert.Contains("inactive native parameter storage", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(control), output);

        source.Position = 0;
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("text:number-lines=\"true\" text:increment=\"1\"")]
    public async Task EnabledNumberingWithOmittedOffsetRequiresLossPermission(string attributes)
    {
        using var source = Package(attributes, "");
        using var control = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">Keep</text:p>", "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties/></style:style>", "");
        var (output, sink) = await Lossy(source);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("styles.xml", diagnostic.Part);
        Assert.Contains("hides labels in Writer", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(control), output);

        source.Position = 0;
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
    }

    [Fact]
    public async Task AnUnmappedExplicitOffsetKeepsDiagnosedAutomaticDistance()
    {
        using var source = Package("text:offset=\"1px\" text:increment=\"5\"", "");
        var (output, sink) = await Lossy(source);
        Assert.Contains("unsupported text lengths", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(output));
        var numbering = Assert.Single(TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "lnNumType"));
        Assert.Equal("5", (string?)numbering.Attribute(W + "countBy"));
        Assert.Null(numbering.Attribute(W + "distance"));
    }

    [Theory]
    [InlineData("0in")]
    [InlineData("0.001pt")]
    public async Task OffsetsThatRoundToZeroRequireLossPermissionAndUseOneTwip(string offset)
    {
        using var source = Package("text:offset=\"" + offset + "\"", "");
        using var minimum = Package("text:offset=\"0.05pt\"", "");
        var (output, sink) = await Lossy(source);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("styles.xml", diagnostic.Part);
        Assert.Contains("offset of one twip", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(minimum), output);

        source.Position = 0;
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
    }

    [Theory]
    [InlineData("5")] [InlineData("0")] [InlineData("999999999999999999999999999999")]
    public async Task InactiveParametersRequireLossPermissionWithoutEnablingNumbers(string increment)
    {
        using var source = Package("text:number-lines=\"false\" text:increment=\"" + increment + "\" text:offset=\"22.01in\"", ""); var (output, sink) = await Lossy(source);
        Assert.Single(sink.Diagnostics); Assert.Contains("inactive", sink.Diagnostics[0].Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(new MemoryStream(output)); Assert.Empty(TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "lnNumType"));
    }

    [Theory]
    [InlineData("writer-default.odt")]
    [InlineData("writer-odf13.odt")]
    public async Task DormantWriterSettingsKeepIndependentCaptionAndIndexExclusions(string sourceName)
    {
        using var source = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName));
        var (output, sink) = await Lossy(source);
        var fallback = Assert.Single(sink.Diagnostics, item => item.Message.Contains("Clear line-number suppression on Normal", StringComparison.Ordinal));
        Assert.Equal("styles.xml", fallback.Part);
        using var zip = new ZipArchive(new MemoryStream(output));
        var section = Assert.Single(TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "lnNumType"));
        Assert.Equal("5", (string?)section.Attribute(W + "countBy"));
        Assert.Equal("283", (string?)section.Attribute(W + "distance"));
        Assert.Equal("continuous", (string?)section.Attribute(W + "restart"));

        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml").Descendants(W + "style").ToArray();
        XElement Named(string name) => Assert.Single(styles, style => Property(style, "name") == name);
        static string? Property(XElement style, string name) => (string?)style.Element(W + name)?.Attribute(W + "val");
        static string? Suppression(XElement style) => Property(Assert.IsType<XElement>(style.Element(W + "pPr")), "suppressLineNumbers");
        var normal = Named("Normal");
        var bridge = Named("Line Number Eligible Base");
        var marker = Assert.IsType<XElement>(Named("Line Number").Element(W + "rPr"));
        var fonts = Assert.IsType<XElement>(marker.Element(W + "rFonts"));
        Assert.Equal("Times New Roman", (string?)fonts.Attribute(W + "ascii"));
        Assert.Equal("Times New Roman", (string?)fonts.Attribute(W + "hAnsi"));
        Assert.Equal("24", Property(marker, "sz"));
        Assert.Equal("auto", Property(marker, "color"));
        Assert.Equal("1", Suppression(normal));
        Assert.Equal("0", Suppression(bridge));
        Assert.Equal((string?)normal.Attribute(W + "styleId"), Property(bridge, "basedOn"));
        foreach (var name in new[] { "Caption", "Index" })
        {
            var exclusion = Named(name);
            Assert.Equal((string?)bridge.Attribute(W + "styleId"), Property(exclusion, "basedOn"));
            Assert.Equal("1", Suppression(exclusion));
        }
    }

    [Theory]
    [InlineData("text:number-lines=\"true\" text:line-number=\"0\"")]
    [InlineData("text:line-number=\"41\" text:number-lines=\"1\"")]
    public async Task ParagraphLocalRestartsRequireLossPermissionEvenAtZero(string attributes)
    {
        using var source = Package("text:offset=\"0.1in\"", attributes); var (_, sink) = await Lossy(source); Assert.Single(sink.Diagnostics);
        source.Position = 0; await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(source));
    }

    [Theory]
    [InlineData("text:line-number=\"41\"")]
    [InlineData("text:line-number=\"-000\"")]
    [InlineData("text:number-lines=\"false\" text:line-number=\"9999999999999999999999999999999\"")]
    public async Task AStartValueWithoutAnEnabledFlagOnTheSamePropertyGroupIsIgnored(string attributes)
    {
        using var source = Package("text:offset=\"0.1in\"", attributes); var output = await TextDocumentConversionTests.ConvertBytes(source);
        await Inspect(output, path => { });
    }

    [Theory]
    [InlineData("text:line-number=\"-1\"")] [InlineData("text:line-number=\"1.5\"")]
    public Task MalformedIgnoredStartValuesAreStillInvalid(string attributes) => Fails("", attributes, ConversionFailure.InvalidInput);

    [Fact]
    public async Task DuplicateGlobalConfigurationsAreInvalid()
    {
        using var source = TextDocumentConversionTests.Package("<text:p>Keep</text:p>", "", "<office:styles><text:linenumbering-configuration/><text:linenumbering-configuration/></office:styles>");
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        { source.Position = 0; await Fails(source, policy, ConversionFailure.InvalidInput); }
    }

    [Fact]
    public async Task ActiveLineNumberDistanceKeepsTheNativePhysicalBound()
    { await Fails("text:offset=\"22.01in\"", "", ConversionFailure.UnsupportedInput); await Fails("text:offset=\"-1in\"", "", ConversionFailure.InvalidInput); }

    [Fact]
    public async Task ACollidingSourceCharacterStyleRequiresLossPermissionAndKeepsOneNativeRole()
    {
        using var source = TextDocumentConversionTests.Package("<text:p>Keep</text:p>", "", "<office:styles><style:style style:name=\"Existing\" style:display-name=\"Line Number\" style:family=\"text\"><style:text-properties fo:font-family=\"Tahoma\" fo:font-size=\"12pt\"/></style:style><text:linenumbering-configuration text:offset=\"0.1in\"/></office:styles>");
        var (output, sink) = await Lossy(source); Assert.Single(sink.Diagnostics); Assert.Contains("collides", sink.Diagnostics[0].Message, StringComparison.Ordinal); Assert.Equal("styles.xml", sink.Diagnostics[0].Part);
        await Inspect(output, path => { using var zip = ZipFile.OpenRead(path); Assert.Single(TextDocumentConversionTests.Read(zip, "word/styles.xml").Descendants(W + "style"), style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Line Number"); });
        source.Position = 0; await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(source));
    }

    [Fact]
    public async Task AnInheritedEnabledFlagDoesNotActivateAChildPropertyGroupsStartValue()
    {
        using var source = TextDocumentConversionTests.Package("<text:p text:style-name=\"Child\">Keep</text:p>",
            "<style:style style:name=\"Child\" style:family=\"paragraph\" style:parent-style-name=\"Parent\"><style:paragraph-properties text:line-number=\"41\"/></style:style>",
            "<office:styles><style:style style:name=\"Parent\" style:family=\"paragraph\"><style:paragraph-properties text:number-lines=\"true\"/></style:style><text:linenumbering-configuration text:offset=\"0.1in\"/></office:styles>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(source), path => Assert.Empty(ParagraphFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { index = 0, suppressLineNumbers = false } }))));
    }

    [Fact]
    public async Task AdmissionAndCancellationRefundLineNumberConfigurationAndStyleStorage()
    { var fixture = await FeatureFixtureSource.ReadInputAsync("document-line-numbers.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(fixture, TextDocumentConversionTests.Convert, 32 * 1024 * 1024); }

    private static MemoryStream Package(string attributes, string paragraphProperties)
        => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">Keep</text:p>", "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties " + paragraphProperties + "/></style:style>",
            "<office:styles><text:linenumbering-configuration " + attributes + "/></office:styles>");
    private static async Task<(byte[] Output, SpreadsheetConversionTests.DiagnosticSink Sink)> Lossy(Stream input)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Equal(0, budget.Current); return (output.ToArray(), sink);
    }
    private static async Task Fails(string configuration, string paragraph, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        { using var input = Package(configuration, paragraph); await Fails(input, policy, failure); }
    }
    private static async Task Fails(Stream input, UnsupportedContentHandling policy, ConversionFailure failure)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(failure, error.Failure); Assert.Equal(0, budget.Current);
    }
}
