using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ParagraphTabTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    internal const string Defaults = "<style:default-style style:family=\"paragraph\"><style:paragraph-properties style:tab-stop-distance=\"0.5in\"/><style:text-properties fo:language=\"en\" fo:country=\"US\"/></style:default-style>";
    private const string GraphicTabStyle = """
        <style:style style:name="LabelBox" style:family="graphic">
          <style:graphic-properties draw:fill="none" draw:stroke="none" fo:padding="0pt"/>
        </style:style>
        """;
    private const string GraphicTabBody = """
        <text:p>A<text:tab/>Body marker</text:p>
        <text:p><draw:rect text:anchor-type="as-char" draw:style-name="LabelBox" svg:width="252pt" svg:height="72pt">
          <text:p>A<text:tab/>Shape marker</text:p>
        </draw:rect></text:p>
        """;

    private const string LateStop = """
        <style:style style:name="Late" style:family="paragraph"><style:paragraph-properties>
          <style:tab-stops><style:tab-stop style:position="7in"/></style:tab-stops>
        </style:paragraph-properties></style:style>
        """;

    [Theory]
    [InlineData("true")]
    [InlineData(" &#x9;0 ")]
    public async Task UnusedTabPoliciesLeaveTheNativeDocumentUnchanged(string value)
    {
        const string body = "<text:p>ordinary text</text:p>";
        using var baseline = Package(Defaults + LateStop, "", body);
        using var input = Package(Defaults + LateStop, "", body);
        AddTabPolicies(input, DocumentSettingsTests.Item("TabOverflow", "boolean", value)
            + DocumentSettingsTests.Item("TabOverMargin", "boolean", value)
            + DocumentSettingsTests.Item("TabOverSpacing", "boolean", value));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Fact]
    public async Task AutomaticTabsAloneDoNotActivateWriterTabOverflow()
    {
        const string body = "<text:p>left<text:tab/>right</text:p>";
        using var baseline = Package(Defaults + LateStop, "", body);
        using var input = Package(Defaults + LateStop, "", body);
        AddTabPolicies(input, DocumentSettingsTests.Item("TabOverflow", "boolean", "true"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Empty(sink.Diagnostics);
    }

    [Theory]
    [InlineData("TabOverMargin", "<text:p>left<text:tab/>right</text:p>")]
    [InlineData("TabOverSpacing", "<text:p>left<text:tab/>right</text:p>")]
    [InlineData("TabOverflow", """<text:p text:style-name="Late">left<text:tab/></text:p>""")]
    [InlineData("TabOverflow", """<text:p text:style-name="Late">editable preset</text:p>""")]
    public async Task ApplicableTabPoliciesKeepTheirDiagnosticsAndRetainNativeStops(string property, string body)
    {
        using var baseline = Package(Defaults + LateStop, "", body);
        using var input = Package(Defaults + LateStop, "", body);
        AddTabPolicies(input, DocumentSettingsTests.Item(property, "boolean", "false"));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.StartsWith(property + " ", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));

        input.Position = 0;
        sink.Diagnostics.Clear();
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline),
            await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData("TabOverflow", "short", "1", false)]
    [InlineData("TabOverMargin", "boolean", "yes", false)]
    [InlineData("TabOverSpacing", "boolean", "false", true)]
    public async Task UnusedTabPoliciesStillRequireOneTypedBoolean(string property, string type, string value, bool duplicate)
    {
        using var input = Package(Defaults, "", "<text:p>ordinary text</text:p>");
        var item = DocumentSettingsTests.Item(property, type, value);
        AddTabPolicies(input, duplicate ? item + item : item);
        await Failure(input, ConversionFailure.InvalidInput);
    }

    private static void AddTabPolicies(MemoryStream input, string items)
        => DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", items));

    [Theory]
    [InlineData("left", "", "left")]
    [InlineData("center", "", "center")]
    [InlineData("right", "", "right")]
    [InlineData("char", " style:char=\".\"", "decimal")]
    public async Task NativeAlignmentsRetainTheAuthoredPosition(string type, string attributes, string alignment)
    {
        using var input = Source("<style:tab-stop style:position=\"2in\" style:type=\"" + type + "\"" + attributes + "/>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(ParagraphTabExpectations.Check(path,
            Intent(2880, alignment, "none"))));
    }

    [Theory]
    [InlineData("style:leader-style=\"dotted\"", "dot")]
    [InlineData("style:leader-style=\"solid\"", "underscore")]
    [InlineData("style:leader-style=\"dash\"", "hyphen")]
    [InlineData("style:leader-text=\".\"", "dot")]
    [InlineData("style:leader-text=\"·\"", "middleDot")]
    [InlineData("style:leader-text=\"_\"", "underscore")]
    [InlineData("style:leader-style=\"wave\" style:leader-type=\"double\" style:leader-text=\".\"", "dot")]
    [InlineData("style:leader-style=\"dotted\" style:leader-type=\"none\"", "none")]
    public async Task TextAndLineLeadersRetainTheirNativePolicyAndPrecedence(string attributes, string leader)
    {
        using var input = Source("<style:tab-stop style:position=\"2in\" " + attributes + "/>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(ParagraphTabExpectations.Check(path, Intent(2880, "left", leader))));
    }

    [Fact]
    public async Task PhysicalUnitsOrderingDuplicatesAndNamespaceAliasesHaveIdenticalBytes()
    {
        using var first = Source("<style:tab-stop style:position=\"2in\"/><style:tab-stop style:position=\"3in\" style:type=\"right\"/>");
        using var second = Source("<style:tab-stop style:position=\"216pt\" style:type=\"right\"/><style:tab-stop xmlns:other=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" other:position=\"144pt\"/><style:tab-stop style:position=\"12pc\"/>");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(first), await TextDocumentConversionTests.ConvertBytes(second));
    }

    [Theory]
    [InlineData("<style:tab-stop/>")]
    [InlineData("<style:tab-stop style:position=\"abcpt\"/>")]
    [InlineData("<style:tab-stop style:position=\"10%\"/>")]
    [InlineData("<style:tab-stop style:position=\"2in\" style:type=\"bogus\"/>")]
    [InlineData("<style:tab-stop style:position=\"2in\" style:char=\"\"/>")]
    [InlineData("<style:tab-stop style:position=\"2in\" style:char=\"ab\"/>")]
    [InlineData("<style:tab-stop style:position=\"2in\" style:leader-text=\"ab\"/>")]
    [InlineData("<style:tab-stop style:position=\"2in\" style:leader-style=\"bogus\"/>")]
    [InlineData("<style:tab-stop style:position=\"2in\" style:leader-type=\"triple\"/>")]
    [InlineData("<style:tab-stop style:position=\"2in\">bad</style:tab-stop>")]
    public async Task MalformedKnownStopValuesFailUnderBothPolicies(string stops)
    { using var input = Source(stops); await Failure(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("2000000in")]
    [InlineData("999999999999999999999999999999999999999999999999pt")]
    public async Task ValidPhysicalPositionsBeyondNativeUnitsAreFormatLimits(string position)
    { using var input = Source("<style:tab-stop style:position=\"" + position + "\"/>"); await Failure(input, ConversionFailure.UnsupportedInput); }

    [Fact]
    public async Task ConflictingPoliciesAtOneRoundedPositionAreNotSilentlyChosen()
    {
        using var input = Source("<style:tab-stop style:position=\"1in\"/><style:tab-stop style:position=\"72pt\" style:type=\"right\"/>");
        await Failure(input, ConversionFailure.UnsupportedInput);
    }

    [Fact]
    public async Task DuplicateSetsAreMalformedAndAnEmptyResetIsSourceValid()
    {
        using var input = Package(Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties><style:tab-stops/><style:tab-stops/></style:paragraph-properties></style:style>", "", "<text:p text:style-name=\"P\">keep</text:p>");
        await Failure(input, ConversionFailure.InvalidInput);
        using var valid = Source(""); await Inspect(await TextDocumentConversionTests.ConvertBytes(valid), _ => { });
    }

    [Theory]
    [InlineData("style:type=\"char\" style:char=\",\"")]
    [InlineData("style:type=\"char\"")]
    [InlineData("style:leader-style=\"long-dash\"")]
    [InlineData("style:leader-style=\"wave\"")]
    [InlineData("style:leader-style=\"solid\" style:leader-type=\"double\"")]
    [InlineData("style:leader-text=\"🧮\"")]
    [InlineData("style:leader-style=\"solid\" style:leader-color=\"#FF0000\"")]
    [InlineData("style:leader-style=\"solid\" style:leader-width=\"2pt\"")]
    public async Task UnrepresentableDelimiterAndLeaderPoliciesNeedDiagnosedLoss(string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("<style:tab-stop style:position=\"2in\" " + attributes + "/>"); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink(); var conversion = TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict) { Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            else { await conversion; Assert.NotEmpty(sink.Diagnostics); await Inspect(output.ToArray(), _ => { }); }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("fr", "FR")]
    [InlineData("", "")]
    public async Task AnUnqualifiedDecimalContextCannotClaimLiteralDotAlignment(string language, string country)
    {
        var locale = language.Length == 0 ? "" : "<style:text-properties fo:language=\"" + language + "\" fo:country=\"" + country + "\"/>";
        using var input = Package("<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties><style:tab-stops><style:tab-stop style:position=\"2in\" style:type=\"char\" style:char=\".\"/></style:tab-stops></style:paragraph-properties>" + locale + "</style:style>", "", "<text:p text:style-name=\"P\">X<text:tab/>12.34</text:p>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("0in", "0pt")]
    [InlineData("0.5in", "18pt")]
    public async Task ADeclaredUnqualifiedAutomaticGridNeedsLossOnlyWhenATabIsUsed(string distance, string left)
    {
        var named = "<style:default-style style:family=\"paragraph\"><style:paragraph-properties style:tab-stop-distance=\"" + distance + "\"/></style:default-style><style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:margin-left=\"" + left + "\"/></style:style>";
        using var unused = Package(named, "", "<text:p text:style-name=\"P\">keep</text:p>"); await Inspect(await TextDocumentConversionTests.ConvertBytes(unused), _ => { });
        using var active = Package(named, "", "<text:p text:style-name=\"P\">X<text:tab/>keep</text:p>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(active, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("-1in", ConversionFailure.InvalidInput)]
    [InlineData("0.0001pt", ConversionFailure.UnsupportedInput)]
    [InlineData("2000000in", ConversionFailure.UnsupportedInput)]
    public async Task DefaultIntervalsRespectTheirNonnegativeDomainAndNativeResolution(string interval, ConversionFailure failure)
    {
        using var input = Package("<style:default-style style:family=\"paragraph\"><style:paragraph-properties style:tab-stop-distance=\"" + interval + "\"/></style:default-style>", "", "<text:p>keep</text:p>");
        await Failure(input, failure);
    }

    [Fact]
    public async Task NondefaultIntervalsCannotOverrideTheDocumentDefault()
    {
        using var input = Package(Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties style:tab-stop-distance=\"3in\"/></style:style>", "", "<text:p text:style-name=\"P\">X<text:tab/>keep</text:p>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(DocumentSettingExpectations.Check(path, JsonSerializer.SerializeToElement(new { defaultTabStop = 720 }))));
    }

    [Theory]
    [InlineData("true", 3600)]
    [InlineData("false", 2880)]
    public async Task Odf14DefaultOriginsCompileToNativeAbsolutePositions(string relative, int position)
    {
        using var original = Package("<style:default-style style:family=\"paragraph\"><style:paragraph-properties style:tab-stop-distance=\"0.5in\" text:relative-tab-stop-position=\"" + relative + "\"/></style:default-style>"
            + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:margin-left=\"36pt\"><style:tab-stops><style:tab-stop style:position=\"2in\"/></style:tab-stops></style:paragraph-properties></style:style>", "", "<text:p text:style-name=\"P\">X<text:tab/>keep</text:p>");
        using var input = OdfVersionTests.Versioned(original.ToArray());
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(ParagraphTabExpectations.Check(path, Intent(position, "left", "none"))));
    }

    [Theory]
    [InlineData("true", 3600)]
    [InlineData("false", 2880)]
    public async Task LegacyConfigurationOriginsApplyWhenNoParagraphOriginWasDeclared(string relative, int position)
    {
        using var input = Package(Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:margin-left=\"36pt\"><style:tab-stops><style:tab-stop style:position=\"2in\"/></style:tab-stops></style:paragraph-properties></style:style>", "", "<text:p text:style-name=\"P\">X<text:tab/>keep</text:p>");
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"TabsRelativeToIndent\" c:type=\"boolean\">" + relative + "</c:config-item></c:config-item-set>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(ParagraphTabExpectations.Check(path, Intent(position, "left", "none"))));
    }

    [Theory]
    [InlineData("true", "false", 3600)]
    [InlineData("false", "true", 2880)]
    public async Task ConflictingOriginsRequireLossAndRetainTheExplicitOdfDeclaration(string declared, string configured, int position)
    {
        using var original = Package("<style:default-style style:family=\"paragraph\"><style:paragraph-properties style:tab-stop-distance=\"0.5in\" text:relative-tab-stop-position=\"" + declared + "\"/></style:default-style>"
            + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:margin-left=\"36pt\"><style:tab-stops><style:tab-stop style:position=\"2in\"/></style:tab-stops></style:paragraph-properties></style:style>", "", "<text:p text:style-name=\"P\">X<text:tab/>keep</text:p>");
        using var input = OdfVersionTests.Versioned(original.ToArray());
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"TabsRelativeToIndent\" c:type=\"boolean\">" + configured + "</c:config-item></c:config-item-set>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var rejected = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(input, rejected, budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        using var retained = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, retained, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        await Inspect(retained.ToArray(), path => Assert.Empty(ParagraphTabExpectations.Check(path, Intent(position, "left", "none"))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("TRUE")]
    [InlineData("yes")]
    public async Task DefaultOriginAttributesRequireOdfBooleans(string relative)
    {
        using var original = Package("<style:default-style style:family=\"paragraph\"><style:paragraph-properties text:relative-tab-stop-position=\"" + relative + "\"/></style:default-style>", "", "<text:p>keep</text:p>");
        using var input = OdfVersionTests.Versioned(original.ToArray()); await Failure(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task AnOriginOnlySourceDoesNotInventANativeSettingsPart()
    {
        using var input = Package("", "", "<text:p>keep</text:p>");
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"TabsRelativeToIndent\" c:type=\"boolean\">false</c:config-item></c:config-item-set>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input); using var zip = new ZipArchive(new MemoryStream(bytes)); Assert.Null(zip.GetEntry("word/settings.xml"));
    }

    [Fact]
    public async Task ACellFamilyDefaultIntervalCannotReplaceTheGlobalParagraphInterval()
    {
        using var input = Package(Defaults + "<style:default-style style:family=\"table-cell\"><style:paragraph-properties style:tab-stop-distance=\"1in\"/></style:default-style>", "", "<text:p>keep</text:p>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("0in")]
    [InlineData(" &#x9;+0.000cm ")]
    [InlineData("-0pt")]
    public async Task ZeroGraphicDefaultUsesTheDocumentInterval(string distance)
    {
        using var baseline = Package(Defaults + GraphicTabDefault(null), GraphicTabStyle, GraphicTabBody);
        using var input = Package(Defaults + GraphicTabDefault(distance), GraphicTabStyle, GraphicTabBody);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), bytes);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml");
        Assert.Equal("720", (string?)Assert.Single(settings.Descendants(W + "defaultTabStop")).Attribute(W + "val"));
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        Assert.Equal("A\tBody marker", TextDocumentConversionTests.Text(document.Descendants(W + "p").First()));
        var label = document.Descendants(W + "txbxContent").First().Element(W + "p") ?? throw new InvalidDataException();
        Assert.Equal("A\tShape marker", TextDocumentConversionTests.Text(label));
    }

    [Theory]
    [InlineData("48pt", true)]
    [InlineData("0.0001pt", true)]
    [InlineData("0in", false)]
    public async Task OtherGraphicTabIntervalsRetainTheirDiagnostic(string distance, bool defaults)
    {
        var style = defaults ? GraphicTabDefault(distance)
            : "<style:style style:name=\"G\" style:family=\"graphic\">" + GraphicTabProperties(distance) + "</style:style>";
        using var input = Package(Defaults + style, GraphicTabStyle, GraphicTabBody);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("tab-stop-distance", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
    }

    [Theory]
    [InlineData("-1pt")]
    [InlineData("0%")]
    [InlineData("in")]
    public async Task GraphicDefaultTabIntervalRequiresANonnegativeLength(string distance)
    {
        using var input = Package(Defaults + GraphicTabDefault(distance), GraphicTabStyle, GraphicTabBody);
        await Failure(input, ConversionFailure.InvalidInput);
    }

    private static string GraphicTabDefault(string? distance) => "<style:default-style style:family=\"graphic\">"
        + (distance is null ? "" : GraphicTabProperties(distance)) + "</style:default-style>";

    private static string GraphicTabProperties(string distance) => $"""
        <style:paragraph-properties xmlns:l="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" l:tab-stop-distance="{distance}"/>
        """;

    [Fact]
    public async Task IdenticalSourceStopsShareOneOf64NativeRecords()
    {
        using var input = Source(Stops(64) + Stop("192pt"));
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var tabs = Assert.Single(document.Descendants(W + "tabs"));
        Assert.Equal(Enumerable.Range(1, 64).Select(index => index * 60), tabs.Elements(W + "tab").Select(Position));
    }

    [Fact]
    public async Task A65thDistinctStopFailsUnderBothConversionPolicies()
    {
        using var input = Source(Stops(65));
        await TabLimit(input, "64 records");
    }

    [Fact]
    public async Task AnInheritedReplacementCanUseTheLastRecord()
    {
        using var input = Replacement(63);
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml");
        var child = styles.Descendants(W + "style").Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Child");
        var stops = child.Descendants(W + "tab").ToArray();
        Assert.Equal(64, stops.Length);
        Assert.All(stops[..63], stop => Assert.Equal("clear", (string?)stop.Attribute(W + "val")));
        Assert.Equal(10000, Position(stops[^1]));
    }

    [Fact]
    public async Task ReplacementClearsCountTowardTheNativeLimit()
    {
        using var input = Replacement(64);
        await TabLimit(input, "64 records");
    }

    [Theory]
    [InlineData("-22in", -31680)]
    [InlineData("22in", 31680)]
    public async Task SignedNativeBoundaryPositionsArePreserved(string inputPosition, int nativePosition)
    {
        using var input = Source(Stop(inputPosition));
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        Assert.Equal(nativePosition, Position(Assert.Single(Assert.Single(document.Descendants(W + "tabs")).Elements(W + "tab"))));
    }

    [Theory]
    [InlineData("-1584.05pt")]
    [InlineData("1584.05pt")]
    public async Task PositionsPastEitherBoundaryAreFormatLimits(string position)
    {
        using var input = Source(Stop(position));
        await TabLimit(input, "22 inches");
    }

    [Fact]
    public async Task TheNativePositionLimitIncludesTheLeadingIndent()
    {
        var style = "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:margin-left=\"1pt\">"
            + TabSet(Stop("22in")) + "</style:paragraph-properties></style:style>";
        using var input = Package(Defaults + style, "", "<text:p text:style-name=\"P\">keep</text:p>");
        await TabLimit(input, "22 inches");
    }

    [Fact]
    public async Task GraphicStopsReplaceInheritedDocumentStopsInTheLabel()
    {
        var named = "<style:default-style style:family=\"paragraph\"><style:paragraph-properties>" + TabSet(Stop("72pt"))
            + "</style:paragraph-properties></style:default-style><style:default-style style:family=\"graphic\"><style:paragraph-properties>"
            + TabSet(Stop("108pt")) + "</style:paragraph-properties></style:default-style>";
        using var input = Package(named, GraphicTabStyle, GraphicTabBody);
        using var zip = new ZipArchive(new MemoryStream(await TextDocumentConversionTests.ConvertBytes(input)));
        var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
        var label = document.Descendants(W + "txbxContent").First().Element(W + "p") ?? throw new InvalidDataException();
        var stops = Assert.Single(label.Descendants(W + "tabs")).Elements(W + "tab").ToArray();
        Assert.Equal(new[] { 1440, 2160 }, stops.Select(Position));
        Assert.Equal(new[] { "clear", "left" }, stops.Select(stop => (string?)stop.Attribute(W + "val")));
    }

    private static MemoryStream Replacement(int inherited)
    {
        var named = "<style:style style:name=\"Parent\" style:family=\"paragraph\"><style:paragraph-properties>" + TabSet(Stops(inherited))
            + "</style:paragraph-properties></style:style><style:style style:name=\"Child\" style:family=\"paragraph\" style:parent-style-name=\"Parent\"><style:paragraph-properties>"
            + TabSet(Stop("500pt")) + "</style:paragraph-properties></style:style>";
        return Package(Defaults + named, "", "<text:p text:style-name=\"Child\">keep</text:p>");
    }

    private static string Stops(int count) => string.Concat(Enumerable.Range(1, count)
        .Select(index => Stop((index * 3).ToString(CultureInfo.InvariantCulture) + "pt")));
    private static string Stop(string position) => "<style:tab-stop style:position=\"" + position + "\"/>";
    private static string TabSet(string contents) => "<style:tab-stops>" + contents + "</style:tab-stops>";
    private static int Position(XElement stop) => (int?)stop.Attribute(W + "pos") ?? throw new InvalidDataException();

    private static async Task TabLimit(MemoryStream input, string boundary)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, policy, new()));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
            Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
            Assert.Contains(boundary, error.Diagnostic.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CustomAndAdditionalListStopsSurviveAndExtraLiveNumberingStopsFailIntent()
    {
        using var input = Package(Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties><style:tab-stops><style:tab-stop style:position=\"2in\"/></style:tab-stops></style:paragraph-properties></style:style>"
            + "<text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"><style:list-level-properties text:list-level-position-and-space-mode=\"label-alignment\"><style:list-level-label-alignment fo:margin-left=\"0.5in\" fo:text-indent=\"-0.25in\" text:label-followed-by=\"listtab\" text:list-tab-stop-position=\"0.5in\"/></style:list-level-properties></text:list-level-style-number></text:list-style>", "", "<text:list text:style-name=\"L\"><text:list-item><text:p text:style-name=\"P\">X<text:tab/>keep</text:p></text:list-item></text:list>");
        using var bytes = new MemoryStream(); bytes.Write(await TextDocumentConversionTests.ConvertBytes(input)); bytes.Position = 0;
        var intent = JsonSerializer.SerializeToElement(new[] { new { index = 0, stops = new[] { new { position = 720, alignment = "left", leader = "none" }, new { position = 3600, alignment = "left", leader = "none" } } } });
        await Inspect(bytes.ToArray(), path => Assert.Empty(ParagraphTabExpectations.Check(path, intent)));
        NativeDocumentMutation.Redirect(bytes, "numbering.xml", "active-numbering.xml", "numbering");
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/active-numbering.xml"); xml.Descendants(W + "tabs").First().Add(new XElement(W + "tab", new XAttribute(W + "val", "left"), new XAttribute(W + "pos", "1000")));
            zip.GetEntry("word/active-numbering.xml")?.Delete(); using var stream = zip.CreateEntry("word/active-numbering.xml").Open(); xml.Save(stream);
        }
        await Inspect(bytes.ToArray(), path => Assert.Contains("Effective paragraph tab stops differ: 0", ParagraphTabExpectations.Check(path, intent)));
    }

    [Fact]
    public async Task TableCellStylesUseTheSameNestedParagraphReaderAndWriter()
    {
        using var input = Package(Defaults + "<style:style style:name=\"Column\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"2in\"/></style:style><style:style style:name=\"Cell\" style:family=\"table-cell\"><style:paragraph-properties><style:tab-stops><style:tab-stop style:position=\"1in\"/></style:tab-stops></style:paragraph-properties></style:style>", "",
            "<table:table table:name=\"T\"><table:table-column table:style-name=\"Column\"/><table:table-row><table:table-cell table:style-name=\"Cell\"><text:p>X<text:tab/>cell</text:p></table:table-cell></table:table-row></table:table>");
        await Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Assert.Empty(ParagraphTabExpectations.Check(path, Intent(1440, "left", "none"))));
    }

    [Fact]
    public async Task CustomSetsClearTheAdditionalNativeHangingIndentStop()
    {
        using var input = Package(Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties fo:margin-left=\"0.5in\" fo:text-indent=\"-0.25in\"><style:tab-stops><style:tab-stop style:position=\"2in\"/></style:tab-stops></style:paragraph-properties></style:style>", "", "<text:p text:style-name=\"P\">X<text:tab/>keep</text:p>");
        var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(bytes, path => Assert.Empty(ParagraphTabExpectations.Check(path, Intent(3600, "left", "none"))));
        using var mutated = new MemoryStream();
        mutated.Write(bytes);
        mutated.Position = 0;
        using (var zip = new ZipArchive(mutated, ZipArchiveMode.Update, true))
        {
            foreach (var part in new[] { "word/document.xml", "word/styles.xml" })
            {
                var xml = TextDocumentConversionTests.Read(zip, part);
                var clears = xml.Descendants(W + "tab").Where(tab => (string?)tab.Attribute(W + "val") == "clear" && (string?)tab.Attribute(W + "pos") == "720").ToArray();
                Assert.NotEmpty(clears);
                foreach (var clear in clears) { clear.Remove(); }
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open();
                xml.Save(stream);
            }
        }
        await Inspect(mutated.ToArray(), path => Assert.Contains("Effective paragraph tab stops differ: 0", ParagraphTabExpectations.Check(path, Intent(3600, "left", "none"))));
    }

    [Fact]
    public async Task AReferencedNoteUsesTheLiveNotePartAndItsParagraphTabStyle()
    {
        using var input = Package(Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties><style:tab-stops><style:tab-stop style:position=\"1in\"/></style:tab-stops></style:paragraph-properties></style:style>", "",
            "<text:p>Call<text:note text:id=\"n\" text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name=\"P\">X<text:tab/>note</text:p></text:note-body></text:note></text:p>");
        await InspectLiveStory(await TextDocumentConversionTests.ConvertBytes(input), "footnotes", "note",
            JsonSerializer.SerializeToElement(new[] { new { index = 0, story = new { kind = "footnote", index = 0 }, stops = new[] { new { position = 1440, alignment = "left", leader = "none" } } } }));
    }

    [Fact]
    public async Task NamedHeaderParagraphTabsFollowTheSectionStoryRelationship()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">body</text:p>", "",
            "<office:styles>" + Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\" style:master-page-name=\"Page\"><style:paragraph-properties><style:tab-stops><style:tab-stop style:position=\"1in\"/></style:tab-stops></style:paragraph-properties></style:style></office:styles>"
            + "<office:automatic-styles><style:page-layout style:name=\"Layout\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\"/></style:page-layout></office:automatic-styles>"
            + "<office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"P\">X<text:tab/>header</text:p></style:header></style:master-page></office:master-styles>");
        await InspectLiveStory(await TextDocumentConversionTests.ConvertBytes(input), "header", "header",
            JsonSerializer.SerializeToElement(new[] { new { index = 0, story = new { kind = "header", index = 0 }, stops = new[] { new { position = 1440, alignment = "left", leader = "none" } } } }));
    }

    private static async Task InspectLiveStory(byte[] originalBytes, string kind, string text, JsonElement intent)
    {
        using var bytes = new MemoryStream();
        bytes.Write(originalBytes);
        bytes.Position = 0;
        string original;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, true))
        {
            var links = TextDocumentConversionTests.Read(zip, "word/_rels/document.xml.rels");
            var id = kind == "header" ? (string?)TextDocumentConversionTests.Read(zip, "word/document.xml")
                .Descendants(W + "sectPr").First().Elements(W + "headerReference").Single(reference => (string?)reference.Attribute(W + "type") == "default")
                .Attribute(XName.Get("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships")) : null;
            original = (string?)links.Root?.Elements().Single(link => id is not null ? (string?)link.Attribute("Id") == id
                : ((string?)link.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true).Attribute("Target") ?? throw new InvalidDataException();
        }
        var active = "active-" + original;
        NativeDocumentMutation.Redirect(bytes, original, active, kind);
        await Inspect(bytes.ToArray(), path => Assert.Empty(ParagraphTabExpectations.Check(path, intent)));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/" + active);
            var paragraph = xml.Descendants(W + "p").Single(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value)).Contains(text, StringComparison.Ordinal));
            var tab = paragraph.Element(W + "pPr")?.Element(W + "tabs")?.Element(W + "tab") ?? throw new InvalidDataException();
            tab.SetAttributeValue(W + "pos", "1500");
            zip.GetEntry("word/" + active)?.Delete();
            using var stream = zip.CreateEntry("word/" + active).Open();
            xml.Save(stream);
        }
        await Inspect(bytes.ToArray(), path => Assert.NotEmpty(ParagraphTabExpectations.Check(path, intent)));
    }

    [Fact]
    public async Task LargeRetainedStopSetsRefundEveryRefusalAndCancellation()
    {
        var names = new[] { "A", "B", "C", "D" };
        var stops = TabSet(Stops(64));
        var named = string.Concat(names.Select(name => $"<style:style style:name=\"{name}\" style:family=\"paragraph\"><style:paragraph-properties>{stops}</style:paragraph-properties></style:style>"));
        var body = string.Concat(names.Select(name => $"<text:p text:style-name=\"{name}\">X<text:tab/>value</text:p>"));
        using var input = Package(Defaults + named, "", body);
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    internal static MemoryStream Source(string stops) => Package(Defaults + "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties><style:tab-stops>" + stops + "</style:tab-stops></style:paragraph-properties></style:style>", "", "<text:p text:style-name=\"P\">X<text:tab/>value</text:p>");
    internal static MemoryStream Package(string named, string automatic, string body) => TextDocumentConversionTests.Package(body, automatic, "<office:styles>" + named + "</office:styles>");
    internal static JsonElement Intent(int position, string alignment, string leader) => JsonSerializer.SerializeToElement(new[] { new { index = 0, stops = new[] { new { position, alignment, leader } } } });
    private static async Task Failure(MemoryStream input, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(failure, error.Failure); Assert.Equal(0, budget.Current);
        }
    }
    internal static async Task Inspect(byte[] bytes, Action<string> check)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); }
        finally { File.Delete(path); }
    }
}

public sealed class ParagraphTabFixture() : SemanticFeatureFixture("custom-tabs.odt.xml", "features/custom-tabs-expectations.json", ["custom-tabs"]) { }

public sealed class ParagraphTabIntentTests(ParagraphTabFixture fixture) : IClassFixture<ParagraphTabFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Fact]
    public async Task DefaultInheritedReplacementAndAutomaticResetSetsMeetIndependentIntent()
    { await fixture.WithCopyAsync((path, expected) => Assert.Empty(ContentExpectations.Check(path, expected, "custom-tabs"))); }

    [Theory]
    [InlineData("position")]
    [InlineData("alignment")]
    [InlineData("leader")]
    [InlineData("reset")]
    [InlineData("interval")]
    public async Task SchemaValidChangesToEachIndependentTabPolicyFailIntent(string mutation)
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var part = mutation == "interval" ? "word/settings.xml" : mutation == "reset" ? "word/styles.xml" : "word/document.xml";
                var xml = TextDocumentConversionTests.Read(zip, part);
                if (mutation == "interval") { xml.Descendants(W + "defaultTabStop").Single().SetAttributeValue(W + "val", "600"); }
                else if (mutation == "reset")
                {
                    var reset = xml.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == "Reset");
                    reset.Descendants(W + "tab").Single(t => (string?)t.Attribute(W + "val") == "clear" && (string?)t.Attribute(W + "pos") == "2880").Remove();
                }
                else
                {
                    var tab = xml.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "tabs")?.Elements(W + "tab").First() ?? throw new InvalidDataException();
                    tab.SetAttributeValue(W + (mutation == "position" ? "pos" : mutation == "alignment" ? "val" : "leader"), mutation == "position" ? "2900" : mutation == "alignment" ? "center" : "none");
                }
                Write(zip, part, xml);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "custom-tabs"));
        });
    }

    [Theory]
    [InlineData("officeDocument", "document.xml", "active-document.xml")]
    [InlineData("styles", "styles.xml", "active-styles.xml")]
    [InlineData("settings", "settings.xml", "active-settings.xml")]
    public async Task IntactCanonicalPartsCannotHideChangedLiveTabBindings(string kind, string original, string active)
    {
        using var bytes = new MemoryStream(); bytes.Write(fixture.CopyOutput()); bytes.Position = 0;
        if (kind == "styles")
        {
            using var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true); var doc = TextDocumentConversionTests.Read(zip, "word/document.xml");
            doc.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "tabs")?.Remove(); Write(zip, "word/document.xml", doc);
        }
        NativeDocumentMutation.Redirect(bytes, original, active, kind);
        var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/custom-tabs-expectations.json");
        await ParagraphTabTests.Inspect(bytes.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, expected, "custom-tabs")));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/" + active);
            if (kind == "officeDocument") { xml.Descendants(W + "p").First().Element(W + "pPr")?.Element(W + "tabs")?.Element(W + "tab")?.SetAttributeValue(W + "pos", "1100"); }
            else if (kind == "styles") { xml.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == "Base").Descendants(W + "tab").Single(t => (string?)t.Attribute(W + "pos") == "2880").SetAttributeValue(W + "pos", "2900"); }
            else { xml.Descendants(W + "defaultTabStop").Single().SetAttributeValue(W + "val", "700"); }
            Write(zip, "word/" + active, xml);
        }
        await ParagraphTabTests.Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, expected, "custom-tabs")));
    }

    [Fact]
    public async Task MovingTabsToANativeParentStyleRetainsTheEffectiveSet()
    {
        await fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml"); var current = styles.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == "Base");
                var tabs = current.Element(W + "pPr")?.Element(W + "tabs") ?? throw new InvalidDataException(); tabs.Remove();
                styles.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "paragraph"), new XAttribute(W + "styleId", "TabParent"), new XElement(W + "name", new XAttribute(W + "val", "Tab parent")), new XElement(W + "pPr", tabs)));
                current.Element(W + "name")?.AddAfterSelf(new XElement(W + "basedOn", new XAttribute(W + "val", "TabParent"))); Write(zip, "word/styles.xml", styles);
                var document = TextDocumentConversionTests.Read(zip, "word/document.xml"); document.Descendants(W + "p").ElementAt(1).Element(W + "pPr")?.Element(W + "tabs")?.Remove(); Write(zip, "word/document.xml", document);
            }
            Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "custom-tabs"));
        });
    }

    [Fact]
    public async Task HeldNativeTabWritesKeepAdmissionUntilCancellationCompletes()
    {
        var source = await FeatureFixtureSource.CreateAsync("custom-tabs.odt.xml"); using var input = new MemoryStream(source.Input); using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await Task.WhenAny(conversion, output.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30)); if (conversion.IsCompleted) { await conversion; }
        var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current);
        input.Position = 0; using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.CopyOutput(), replay.ToArray()); Assert.Equal(0, budget.Current);
    }

    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}
