using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetShapeUnderlineTests
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private const string Solid = """style:text-underline-style="solid" """;
    private const string Double = """style:text-underline-style="solid" style:text-underline-type="double" """;
    private const string ThreeRuns = """
        <table:shapes><draw:frame draw:style-name="Shape" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
          <draw:text-box><text:p>Before<text:span text:style-name="Untyped">Untyped</text:span>After</text:p></draw:text-box>
        </draw:frame></table:shapes>
        """;
    private const string HeavyFrame = """
        <table:shapes><draw:frame draw:style-name="HeavyGraphic" draw:text-style-name="HeavyInsertion"
          svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
          <draw:text-box><text:p text:style-name="HeavyParagraph">Graphic style label</text:p></draw:text-box>
        </draw:frame></table:shapes>
        """;
    private const string FrameBase = """
        <office:styles xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
          <style:style style:name="FrameBase" style:family="graphic">
            <style:graphic-properties draw:fill="none" draw:stroke="none" fo:wrap-option="wrap"/>
            <style:text-properties fo:color="#14328c"/>
          </style:style>
        </office:styles>
        """;
    private const string NamedFrame = """
        <table:shapes><draw:frame draw:style-name="Binding" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
          <draw:text-box><text:p>Named shape label</text:p></draw:text-box>
        </draw:frame></table:shapes>
        """;
    private const string NamedFrameBinding = """
        <style:style style:name="Binding" style:family="graphic" style:parent-style-name="NamedHeavy"/>
        """;
    private const string Shapes = """
        <table:shapes><draw:frame draw:style-name="Shape" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="2in">
          <draw:text-box>
            <text:p text:style-name="Inherited">Red<text:span text:style-name="Follow">Follow</text:span>Back</text:p>
            <text:p text:style-name="ParagraphReset">Cleared<text:span text:style-name="Equal">Equal</text:span></text:p>
          </draw:text-box>
        </draw:frame></table:shapes>
        """;
    private const string Styles = """
        <office:styles xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
          <style:style style:name="Shape" style:family="graphic">
            <style:graphic-properties draw:fill="none" draw:stroke="none" fo:wrap-option="wrap"/>
            <style:text-properties fo:color="#14328c" style:text-underline-style="solid" style:text-underline-color="#cc2222"/>
          </style:style>
          <style:style style:name="Inherited" style:family="paragraph">
            <style:text-properties fo:font-size="16pt"/>
          </style:style>
          <style:style style:name="ParagraphReset" style:family="paragraph">
            <style:text-properties style:text-underline-color="font-color"/>
          </style:style>
          <style:style style:name="Follow" style:family="text">
            <style:text-properties style:text-underline-color="font-color"/>
          </style:style>
          <style:style style:name="Equal" style:family="text">
            <style:text-properties fo:color="#14328c" style:text-underline-style="solid" style:text-underline-color="#14328c"/>
          </style:style>
        </office:styles>
        """;

    [Fact]
    public Task FixedAndFollowTextColorsStayDistinctAcrossShapeInheritance() => VerifyShapeColors(Styles, "sng");

    [Fact]
    public Task DoubleUnderlinePreservesFixedAndFollowTextColorsAcrossShapeInheritance() => VerifyShapeColors(Styles
        .Replace(Solid, Double, StringComparison.Ordinal)
        .Replace("""fo:font-size="16pt"/>""", """fo:font-size="16pt" style:text-underline-style="solid" style:text-underline-type="double"/>""",
            StringComparison.Ordinal), "dbl");

    private static async Task VerifyShapeColors(string styles, string nativeType)
    {
        using var source = Package(styles, Shapes, "");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = Drawing(package);

        Assert.Equal("CC2222", Fill(drawing.Descendants(A + "defPPr").Single().Element(A + "defRPr")));
        var paragraphs = drawing.Descendants(A + "p").ToArray();
        Assert.Equal(2, paragraphs.Length);
        Assert.Equal("CC2222", Fill(paragraphs[0].Element(A + "pPr")?.Element(A + "defRPr")));
        Assert.Equal("follow", Fill(paragraphs[1].Element(A + "pPr")?.Element(A + "defRPr")));
        Assert.Equal(
            [("Red", "CC2222"), ("Follow", "follow"), ("Back", "CC2222"), ("Cleared", null), ("Equal", "14328C")],
            drawing.Descendants(A + "r").Select(run => (run.Element(A + "t")!.Value, Fill(run.Element(A + "rPr")))));
        Assert.All(drawing.Descendants(A + "rPr"), properties =>
        {
            Assert.Equal(nativeType, (string?)properties.Attribute("u"));
            Assert.Equal("14328C", (string?)properties.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        });
    }

    [Theory]
    [InlineData("#33CC44", "33CC44")]
    [InlineData("font-color", "follow")]
    public async Task AutomaticSpanWithItsOwnColorSelectorUsesSingleOverAnInheritedDouble(string selector, string fill)
    {
        using var source = Package(Styles.Replace(Solid, Double, StringComparison.Ordinal), ThreeRuns, "", $"""
            <office:automatic-styles>
              <style:style style:name="Untyped" style:family="text">
                <style:text-properties style:text-underline-style="solid" style:text-underline-color="{selector}"/>
              </style:style>
            </office:automatic-styles>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var runs = Drawing(package).Descendants(A + "r").ToArray();
        Assert.Equal([("Before", "dbl", "CC2222"), ("Untyped", "sng", fill), ("After", "dbl", "CC2222")],
            runs.Select(run => (run.Element(A + "t")!.Value, (string?)run.Element(A + "rPr")?.Attribute("u"), Fill(run.Element(A + "rPr")))));
    }

    [Theory]
    [InlineData("#33CC44", "33CC44")]
    [InlineData("font-color", "follow")]
    public async Task DirectBoldSpanKeepsItsOwnLineWeightAndColorSelector(string selector, string fill)
    {
        using var source = Package(Styles, ThreeRuns, "", BoldSpan(selector));
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var properties = Drawing(package).Descendants(A + "rPr").ToArray();
        Assert.Equal([("sng", "CC2222"), ("heavy", fill), ("sng", "CC2222")],
            properties.Select(node => ((string?)node.Attribute("u"), Fill(node))));
        Assert.All(properties, node => Assert.Equal("0", (string?)node.Attribute("b")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoldSpanInAnotherStoryKeepsTheOriginalWidthDiagnostic(bool note)
    {
        const string span = """<text:p><text:span text:style-name="Untyped">Separate story</text:span></text:p>""";
        var cell = note
            ? "<table:table-cell><office:annotation>" + span + "</office:annotation></table:table-cell>"
            : """<table:table-cell office:value-type="string">""" + span + "</table:table-cell>";
        using var source = Package(Styles, ThreeRuns, cell, BoldSpan("font-color"));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var first = Assert.Single(strict.Diagnostics);
        Assert.StartsWith("Explicit underline thickness has no preservation mapping", first.Message);
        Assert.Equal("content.xml", first.Part);
        Assert.Null(first.Sheet);
        Assert.Equal(0, budget.Current);
        source.Position = 0;
        output.SetLength(0);
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(first.Message, Assert.Single(lossy.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.All(Drawing(package).Descendants(A + "rPr"), node => Assert.Equal("sng", (string?)node.Attribute("u")));
        Assert.Contains("Separate story", note ? SpreadsheetCommentTests.Notes(package).Root!.Value : SpreadsheetPrintTests.Sheet(package).Value);
    }

    private static string BoldSpan(string selector) => $"""
        <office:automatic-styles>
          <style:style style:name="Untyped" style:family="text">
            <style:text-properties style:text-underline-style="solid" style:text-underline-width="bold" style:text-underline-color="{selector}"/>
          </style:style>
        </office:automatic-styles>
        """;

    [Theory]
    [InlineData("#cc2222", false, "CC2222")]
    [InlineData("font-color", false, null)]
    [InlineData("font-color", true, null)]
    public async Task AutomaticFrameDefaultsAndParagraphKeepTheirOwnUnderlineWeight(string selector, bool reset, string? fill)
    {
        using var source = Package(FrameBase, HeavyFrame, "", HeavyFrameStyles(selector, reset));
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var fonts = Drawing(package).Descendants().Where(node => node.Attribute("u") is not null).ToArray();
        var activeWeight = reset ? "sng" : "heavy";
        Assert.Equal([("defRPr", "heavy", fill), ("defRPr", activeWeight, fill), ("rPr", activeWeight, fill), ("endParaRPr", activeWeight, fill)],
            fonts.Select(node => (node.Name.LocalName, (string?)node.Attribute("u"), Fill(node))));
        Assert.All(fonts, node => Assert.Equal("0", (string?)node.Attribute("b")));
        Assert.Equal("Graphic style label", Assert.Single(Drawing(package).Descendants(A + "t")).Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SharedOrEmptyFrameStyleRetainsDeclarationTimeUnderlineDiagnostic(bool shared)
    {
        var frame = shared ? HeavyFrame : HeavyFrame.Replace("Graphic style label", "", StringComparison.Ordinal);
        var cell = shared ? """
            <table:table-cell office:value-type="string"><text:p text:style-name="HeavyParagraph">Shared cell paragraph</text:p></table:table-cell>
            """ : "";
        using var source = Package(FrameBase, frame, cell, HeavyFrameStyles("font-color", false));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        var first = Assert.Single(strict.Diagnostics);
        Assert.StartsWith("Explicit underline thickness has no preservation mapping", first.Message);
        Assert.Equal("content.xml", first.Part);
        Assert.Null(first.Sheet);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var sourceLosses = lossy.Diagnostics.Where(d => d.Sheet is null).ToArray();
        Assert.Equal(shared ? 1 : 3, sourceLosses.Length);
        Assert.All(sourceLosses, diagnostic => Assert.Equal(first.Message, diagnostic.Message));
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = Drawing(package);
        Assert.All(drawing.Descendants(A + "endParaRPr"), node => Assert.Equal("sng", (string?)node.Attribute("u")));
        if (shared) { Assert.Contains("Shared cell paragraph", SpreadsheetPrintTests.Sheet(package).Value); }
        else { Assert.Empty(drawing.Descendants(A + "t")); }
    }

    private static string HeavyFrameStyles(string selector, bool reset) => $"""
        <office:automatic-styles>
          <style:style style:name="HeavyGraphic" style:family="graphic" style:parent-style-name="FrameBase">
            <style:text-properties style:text-underline-style="solid" style:text-underline-width="bold" style:text-underline-color="{selector}"/>
          </style:style>
          <style:style style:name="HeavyParagraph" style:family="paragraph">
            <style:text-properties style:text-underline-style="solid" style:text-underline-width="{(reset ? "auto" : "bold")}"
              style:text-underline-color="{selector}"/>
          </style:style>
          <style:style style:name="HeavyInsertion" style:family="paragraph">
            <style:text-properties style:text-underline-style="solid" style:text-underline-width="bold" style:text-underline-color="{selector}"/>
          </style:style>
        </office:automatic-styles>
        """;

    [Theory]
    [InlineData("none")]
    [InlineData("double")]
    public Task NamedHeavyWidthUsesSingleLineInItsExclusiveFixedFrame(string parentType)
    {
        var type = $""" style:text-underline-style="solid" style:text-underline-type="{parentType}" """;
        var styles = FrameBase.Replace("fo:color=\"#14328c\"/>", "fo:color=\"#14328c\"" + type + "/>", StringComparison.Ordinal);
        return VerifyNamedHeavyFrame(NamedHeavyStyles(styles), "CC2222");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NamedHeavyFollowTextClearsAnyInheritedFixedPaint(bool coloredAncestor)
    {
        var styles = coloredAncestor ? FrameBase.Replace("fo:color=\"#14328c\"/>", """
            fo:color="#14328c" style:text-underline-style="solid" style:text-underline-type="double" style:text-underline-color="#4422cc"/>
            """, StringComparison.Ordinal) : FrameBase;
        return VerifyNamedHeavyFrame(NamedHeavyStyles(styles, "", "font-color"), null);
    }

    private static async Task VerifyNamedHeavyFrame(string styles, string? fill)
    {
        using var source = Package(styles, NamedFrame, "", "<office:automatic-styles>" + NamedFrameBinding + "</office:automatic-styles>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = Drawing(package);
        var fonts = drawing.Descendants().Where(node => node.Attribute("u") is not null).ToArray();
        Assert.Equal(4, fonts.Length);
        Assert.All(fonts, font =>
        {
            Assert.Equal("heavy", (string?)font.Attribute("u"));
            Assert.Equal(fill, Fill(font));
            Assert.Equal("0", (string?)font.Attribute("b"));
        });
        Assert.Equal("Named shape label", Assert.Single(drawing.Descendants(A + "t")).Value);
    }

    [Fact]
    public async Task ALocalOrdinaryResetKeepsTheNamedHeavyFollowTextDiagnostic()
    {
        var frame = NamedFrame.Replace("draw:style-name=\"Binding\"", "draw:style-name=\"Binding\" draw:text-style-name=\"Plain\"", StringComparison.Ordinal)
            .Replace("<text:p>", "<text:p text:style-name=\"Plain\">", StringComparison.Ordinal);
        const string ordinary = """
            <style:text-properties style:text-underline-style="solid" style:text-underline-width="auto" style:text-underline-color="font-color"/>
            """;
        using var source = Package(NamedHeavyStyles(FrameBase, "", "font-color"), frame, "", $"""
            <office:automatic-styles>
              <style:style style:name="Binding" style:family="graphic" style:parent-style-name="NamedHeavy">{ordinary}</style:style>
              <style:style style:name="Plain" style:family="paragraph">{ordinary}</style:style>
            </office:automatic-styles>
            """);
        await AssertFirstNamedStyleDiagnostic(source, "Explicit underline thickness has no preservation mapping");
    }

    [Theory]
    [InlineData("note")]
    [InlineData("shadow")]
    [InlineData("named-child")]
    public async Task ASecondGraphicUseKeepsTheNamedWidthDiagnostic(string use)
    {
        var frame = use == "shadow" ? NamedFrame.Replace("\"Binding\"", "\"NamedHeavy\"", StringComparison.Ordinal) : NamedFrame;
        var cell = use == "note" ? """
            <table:table-cell><office:annotation draw:style-name="Binding"><text:p>Shared note</text:p></office:annotation></table:table-cell>
            """ : "";
        var automatic = NamedFrameBinding + (use == "shadow" ? """
            <style:style style:name="NamedHeavy" style:family="graphic" style:parent-style-name="FrameBase"/>
            """ : "");
        var extra = use == "named-child" ? """
            <style:style style:name="UnusedChild" style:family="graphic" style:parent-style-name="NamedHeavy"/>
            """ : "";
        using var source = Package(NamedHeavyStyles(FrameBase, extra), frame, cell, "<office:automatic-styles>" + automatic + "</office:automatic-styles>");
        await AssertFirstNamedStyleDiagnostic(source, "Explicit underline thickness has no preservation mapping");
    }

    [Fact]
    public async Task AnEarlierStyleDiagnosticStillComesBeforeTheNamedHeavyDeclaration()
    {
        using var source = NamedOutlineBeforeHeavy();
        await AssertFirstNamedStyleDiagnostic(source, "}text-outline on element");
    }

    [Fact]
    public async Task APreflightMemoryRefusalStopsBeforeTheOriginalStylesRead()
    {
        using var source = NamedOutlineBeforeHeavy();
        using var first = new MemoryStream();
        using var tracking = new TrackingBudget(32 * 1024 * 1024);
        var usual = new SpreadsheetConversionTests.DiagnosticSink();
        await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, first, new(UnsupportedContentHandling.Strict), tracking, usual, CancellationToken.None));
        Assert.Contains("}text-outline on element", Assert.Single(usual.Diagnostics).Message);
        // The last two XML readers before the style error are the ownership census and the original style read.
        var readers = tracking.Requests.Select((bytes, index) => (bytes, index))
            .Where(item => item.bytes == 128 * 1024).TakeLast(2).ToArray();
        Assert.Equal(2, readers.Length);
        var refusedAt = readers[0].index + 1;

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024) { RefuseAt = refusedAt };
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.ResourceLimit, error.Failure);
        Assert.Equal(refusedAt, budget.Admissions);
        Assert.Equal(0, budget.Current);
        var refusal = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(ConversionDiagnosticCode.MemoryRefused, refusal.Code);
        Assert.Equal("styles.xml", refusal.Part);
        Assert.Equal(refusal, error.Diagnostic);
    }

    [Fact]
    public async Task LaterMalformedXmlDoesNotDisplaceTheNamedWidthDiagnostic()
    {
        var malformed = NamedHeavyStyles(FrameBase) + "<unfinished";
        using var source = Package(malformed, NamedFrame, "", "<office:automatic-styles>" + NamedFrameBinding + "</office:automatic-styles>");
        await AssertFirstNamedStyleDiagnostic(source, "Explicit underline thickness has no preservation mapping");
    }

    private static MemoryStream NamedOutlineBeforeHeavy()
    {
        var styles = FrameBase.Replace("fo:color=\"#14328c\"", "fo:color=\"#14328c\" style:text-outline=\"true\"", StringComparison.Ordinal);
        return Package(NamedHeavyStyles(styles), NamedFrame, "", "<office:automatic-styles>" + NamedFrameBinding + "</office:automatic-styles>");
    }

    private static string NamedHeavyStyles(string styles, string extra = "") => NamedHeavyStyles(styles, extra, "#cc2222");

    private static string NamedHeavyStyles(string styles, string extra, string selector) => styles.Replace("</office:styles>", $"""
        <style:style style:name="NamedHeavy" style:family="graphic" style:parent-style-name="FrameBase">
          <style:text-properties style:text-underline-style="solid" style:text-underline-width="bold" style:text-underline-color="{selector}"/>
        </style:style>
        """ + extra + "</office:styles>", StringComparison.Ordinal);

    private static async Task AssertFirstNamedStyleDiagnostic(MemoryStream source, string message)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Contains(message, diagnostic.Message);
        Assert.Equal("styles.xml", diagnostic.Part);
        Assert.Null(diagnostic.Sheet);
    }

    [Theory]
    [InlineData(true, "#4422CC", "4422CC")]
    [InlineData(false, "#4422CC", "4422CC")]
    [InlineData(false, "font-color", null)]
    public async Task ShapeStyleKeepsItsOwnSingleUnderlineAcrossADoubleParent(bool named, string selector, string? fill)
    {
        var styles = Styles.Replace(Solid, Double, StringComparison.Ordinal);
        const string typed = """
            <style:style style:name="TypedAgain" style:family="graphic" style:parent-style-name="Local">
              <style:text-properties style:text-underline-style="solid" style:text-underline-type="double"/>
            </style:style>
            """;
        var local = $"""
            <style:style style:name="Local" style:family="graphic" style:parent-style-name="Shape">
              <style:text-properties style:text-underline-style="solid" style:text-underline-color="{selector}"/>
            </style:style>
            """;
        if (named) { styles = styles.Replace("</office:styles>", local + typed + "</office:styles>", StringComparison.Ordinal); }
        var automatic = named ? """
            <style:style style:name="Binding" style:family="graphic" style:parent-style-name="Local"/>
            """ : local + $"""
            <style:style style:name="Paragraph" style:family="paragraph">
              <style:text-properties style:text-underline-style="solid" style:text-underline-color="{selector}"/>
            </style:style>
            """;
        var shapeStyle = named ? "Binding" : "Local";
        var paragraphStyle = named ? "" : """ text:style-name="Paragraph" """;
        var second = named ? """
            <draw:frame draw:style-name="TypedAgain" svg:x="1in" svg:y="3in" svg:width="4in" svg:height="1in">
              <draw:text-box><text:p>Typed double</text:p></draw:text-box>
            </draw:frame>
            """ : "";
        using var source = Package(styles, $"""
            <table:shapes>
              <draw:frame draw:style-name="{shapeStyle}" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
                <draw:text-box><text:p{paragraphStyle}>Derived single</text:p></draw:text-box>
              </draw:frame>
              {second}
            </table:shapes>
            """, "", "<office:automatic-styles>" + automatic + "</office:automatic-styles>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var paragraphs = Drawing(package).Descendants(A + "p").ToArray();
        Assert.Equal(named ? 2 : 1, paragraphs.Length);
        var properties = paragraphs[0].Descendants().Where(node => node.Attribute("u") is not null).ToArray();
        Assert.Equal(3, properties.Length);
        Assert.All(properties, node =>
        {
            Assert.Equal("sng", (string?)node.Attribute("u"));
            Assert.Equal(fill, Fill(node));
        });
        Assert.Equal("Derived single", Assert.Single(paragraphs[0].Descendants(A + "t")).Value);
        if (named)
        {
            var run = Assert.Single(paragraphs[1].Descendants(A + "rPr"));
            Assert.Equal("dbl", (string?)run.Attribute("u"));
            Assert.Equal(fill, Fill(run));
        }
    }

    [Theory]
    [InlineData("named")]
    [InlineData("inherited-color")]
    public async Task InheritedDoubleTypeWithAnUntypedSolidSpanStillNeedsLossPermission(string boundary)
    {
        var named = boundary == "named";
        var color = named ? """ style:text-underline-color="#CC2222" """ : "";
        var child = $"""
            <style:style style:name="Untyped" style:family="text">
              <style:text-properties style:text-underline-style="solid"{color}/>
            </style:style>
            """;
        var styles = Styles.Replace(Solid, Double, StringComparison.Ordinal);
        if (named) { styles = styles.Replace("</office:styles>", child + "</office:styles>", StringComparison.Ordinal); }
        using var source = Package(styles, ThreeRuns, "", named ? "" : "<office:automatic-styles>" + child + "</office:automatic-styles>");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains("requires a qualified single or double underline", Assert.Single(diagnostics.Diagnostics).Message);
        await SpreadsheetFormulaTests.Validate(output);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var runs = Drawing(package).Descendants(A + "r").ToArray();
        Assert.Equal([("Before", "CC2222"), ("Untyped", "follow"), ("After", "CC2222")],
            runs.Select(run => (run.Element(A + "t")!.Value, Fill(run.Element(A + "rPr")))));
        Assert.All(runs, run => Assert.Equal("dbl", (string?)run.Element(A + "rPr")?.Attribute("u")));
    }

    [Theory]
    [InlineData(false, "worksheet cells")]
    [InlineData(true, "Excel notes")]
    public async Task AStyleSharedWithNonShapeTextKeepsTheNativeShapeAndDiagnosesTheOtherUse(bool note, string story)
    {
        const string span = """<text:p><text:span text:style-name="Equal">Keep</text:span></text:p>""";
        var cell = note
            ? "<table:table-cell><office:annotation>" + span + "</office:annotation></table:table-cell>"
            : """<table:table-cell office:value-type="string">""" + span + "</table:table-cell>";
        using var source = Package(Styles, Shapes, cell);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains("Separate underline color in " + story, Assert.Single(diagnostics.Diagnostics).Message);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains("Keep", note ? SpreadsheetConversionTests.ReadXml(package, "xl/comments1.xml").Root!.Value
            : SpreadsheetPrintTests.Sheet(package).Value);
        Assert.Contains(Drawing(package).Descendants(A + "uFill"), fill => (string?)fill.Descendants(A + "srgbClr").Single().Attribute("val") == "14328C");
    }

    [Fact]
    public async Task EmptyLabelRetainsTheExistingUnderlineFallback()
    {
        using var source = Package(Styles, """
            <table:shapes><draw:frame draw:style-name="Shape" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
              <draw:text-box><text:p/></draw:text-box>
            </draw:frame></table:shapes>
            """, "");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains("requires a qualified single or double underline on editable label text", Assert.Single(diagnostics.Diagnostics).Message);
        using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = Drawing(package);
        Assert.Empty(drawing.Descendants(A + "uFill"));
        var paragraphFont = drawing.Descendants(A + "endParaRPr").Single();
        Assert.Equal("sng", (string?)paragraphFont.Attribute("u"));
        Assert.Empty(drawing.Descendants(A + "t"));
    }

    private static MemoryStream Package(string styles, string shapes, string cell) => Package(styles, shapes, cell, "");

    private static MemoryStream Package(string styles, string shapes, string cell, string automaticStyles) => SpreadsheetStyleTests.Package(styles, automaticStyles, $"""
        <table:table table:name="Shapes" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
          {shapes}<table:table-row>{cell}</table:table-row>
        </table:table>
        """);

    private static XDocument Drawing(ZipArchive package) => SpreadsheetConversionTests.ReadXml(package, "xl/drawings/drawing1.xml");

    private static string? Fill(XElement? properties) => properties?.Element(A + "uFillTx") is not null ? "follow"
        : (string?)properties?.Element(A + "uFill")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val");
}
