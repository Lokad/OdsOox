using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class ProducerStyleCompatibilityTests
{
    [Theory]
    [InlineData("header", "<style:background-image/>")]
    [InlineData("header", "<style:background-image></style:background-image>")]
    [InlineData("footer", "<style:background-image/>")]
    [InlineData("footer", "<style:background-image></style:background-image>")]
    public async Task EmptyPrintBackgroundsKeepTheExactNativePackageWithoutWarnings(string kind, string background)
    {
        using var plain = Header(kind, "");
        using var reset = Header(kind, background);
        using var expected = await SpreadsheetFormulaTests.Convert(plain);
        using var actual = await SpreadsheetFormulaTests.Convert(reset);
        Assert.Equal(expected.ToArray(), actual.ToArray());
        await SpreadsheetFormulaTests.Validate(actual);
        using var zip = new ZipArchive(actual, ZipArchiveMode.Read, true);
        var sheet = SpreadsheetPrintTests.Sheet(zip);
        Assert.Equal(SpreadsheetHeaderTests.Prefix + "keep", sheet.Descendants(SpreadsheetPrintTests.S + (kind == "header" ? "oddHeader" : "oddFooter")).Single().Value);
        Assert.Equal("body", sheet.Descendants(SpreadsheetPrintTests.S + "t").Single().Value);
    }

    [Theory]
    [InlineData("<style:background-image xlink:href=\"https://example.invalid/background.png\"/>")]
    [InlineData("<style:background-image><office:binary-data>AA==</office:binary-data></style:background-image>")]
    [InlineData("<style:background-image style:repeat=\"stretch\"/>")]
    public async Task BackgroundImageContentAndControlsRequireAnExplicitLossDiagnostic(string background)
    {
        using var input = Header("header", background);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, warning.Code);
        Assert.Equal("styles.xml", warning.Part);
        Assert.Equal("Print header/footer background images or image controls have no preservation mapping and are omitted.", warning.Message);
        output.Position = 0;
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(SpreadsheetHeaderTests.Prefix + "keep", SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "oddHeader").Single().Value);
    }

    [Theory]
    [InlineData("<style:background-image/><style:background-image/>")]
    [InlineData("bad")]
    [InlineData("<style:background-image>bad</style:background-image>")]
    public async Task MalformedPrintBackgroundStructureFailsEvenWithLossPermission(string background)
    {
        using var input = Header("header", background);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.InvalidContent, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task OmittedNonnativeOutlineDefinitionsDoNotChangeNativeHeadingCountersOrBodyText()
    {
        using var input = Package("<text:h text:outline-level=\"1\">one</text:h><text:h text:outline-level=\"1\">two</text:h><text:p>keep</text:p>", "", Outline(true));
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal("Outline numbering definitions above level nine have no native DOCX mapping and are omitted.", warning.Message);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path =>
        {
            Assert.Equal(new[] { "1.", "2.", null }, DocumentNumbering.Labels(path));
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(new[] { "one", "two", "keep" }, Read(zip, "word/document.xml").Descendants(W + "p").Select(Text));
        });
    }

    [Fact]
    public async Task AppliedWriterHeadingsInheritTheNamedWesternFaceWhileKeepingLocalHeadingAndSpanFormats()
    {
        const string styles = """
            <office:styles>
              <style:style style:name="Standard" style:family="paragraph"/>
              <style:style style:name="Text_20_body" style:display-name="Text body" style:family="paragraph"
                           style:parent-style-name="Standard"/>
              <style:style style:name="Heading" style:family="paragraph" style:parent-style-name="Standard"
                           style:next-style-name="Text_20_body">
                <style:text-properties fo:font-family="Arial" fo:font-size="14pt" style:font-family-asian="DejaVu Sans"/>
              </style:style>
              <style:style style:name="Heading_20_1" style:display-name="Heading 1" style:family="paragraph"
                           style:parent-style-name="Heading" style:next-style-name="Text_20_body" style:default-outline-level="1">
                <style:text-properties fo:font-size="18pt" fo:font-weight="bold"/>
              </style:style>
              <style:style style:name="Heading_20_8" style:display-name="Heading 8" style:family="paragraph"
                           style:parent-style-name="Heading" style:next-style-name="Text_20_body" style:default-outline-level="8">
                <style:text-properties fo:font-family="DejaVu Serif" fo:font-size="10pt"/>
              </style:style>
            </office:styles>
            """;
        const string spans = """
            <style:style style:name="T1" style:family="text">
              <style:text-properties fo:font-family="Liberation Mono" fo:font-size="13pt"/>
            </style:style>
            """;
        using var source = Package("""
            <text:h text:outline-level="1" text:style-name="Heading_20_1">inherited <text:span text:style-name="T1">direct</text:span></text:h>
            <text:h text:outline-level="8" text:style-name="Heading_20_8">local</text:h>
            """, spans, styles);
        MetadataTestPackages.WithMetadata(source, WriterGenerator);
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var definitions = Read(zip, "word/styles.xml").Descendants(W + "style").ToArray();
            var owner = definitions.Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Heading");
            var child = definitions.Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Heading 1");
            Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
            AssertFace(owner, "Arial", "DejaVu Sans");
            AssertFace(child, null, "DejaVu Sans");
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(new[] { "inherited direct", "local" }, paragraphs.Select(Text));
            Assert.Equal(new[] { "0", "7" }, paragraphs.Select(paragraph =>
                (string?)paragraph.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val")));
            var runs = paragraphs.SelectMany(paragraph => paragraph.Elements(W + "r")).ToArray();
            Assert.Collection(runs,
                run => { AssertFace(run, null, "DejaVu Sans"); AssertSize(run, "36"); },
                run => { AssertFace(run, "Liberation Mono", "DejaVu Sans"); AssertSize(run, "26"); },
                run => { AssertFace(run, "DejaVu Serif", "DejaVu Sans"); AssertSize(run, "20"); });
        });

        static void AssertFace(XElement carrier, string? western, string asian)
        {
            var fonts = carrier.Element(W + "rPr")?.Element(W + "rFonts");
            Assert.Equal(western, (string?)fonts?.Attribute(W + "ascii"));
            Assert.Equal(western, (string?)fonts?.Attribute(W + "hAnsi"));
            Assert.Equal(asian, (string?)fonts?.Attribute(W + "eastAsia"));
        }

        static void AssertSize(XElement run, string halfPoints)
            => Assert.Equal(halfPoints, (string?)run.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "DejaVu Serif")]
    public async Task CenteredWriterTitleRolesInheritHeadingFaceUnlessTheSubtitleOwnsIt(bool localSubtitle, string? subtitleFace)
    {
        var local = localSubtitle ? " fo:font-family=\"DejaVu Serif\"" : "";
        var styles = $$"""
            <office:styles>
              <style:style style:name="Standard" style:family="paragraph"/>
              <style:style style:name="Heading" style:family="paragraph" style:parent-style-name="Standard"
                           style:next-style-name="Text_20_body">
                <style:text-properties fo:font-family="Arial" fo:font-size="14pt" style:font-family-asian="DejaVu Sans"/>
              </style:style>
              <style:style style:name="Text_20_body" style:display-name="Text body" style:family="paragraph"
                           style:parent-style-name="Standard"/>
              <style:style style:name="Title" style:family="paragraph" style:parent-style-name="Heading"
                           style:next-style-name="Text_20_body">
                <style:paragraph-properties fo:text-align="center"/>
                <style:text-properties fo:font-size="28pt" fo:font-weight="bold"/>
              </style:style>
              <style:style style:name="Subtitle" style:family="paragraph" style:parent-style-name="Heading"
                           style:next-style-name="Text_20_body">
                <style:paragraph-properties fo:text-align="center" fo:margin-top="3pt"/>
                <style:text-properties fo:font-size="18pt"{{local}}/>
              </style:style>
            </office:styles>
            """;
        const string spans = """
            <style:style style:name="T1" style:family="text">
              <style:text-properties fo:font-family="Liberation Mono" fo:font-size="13pt"/>
            </style:style>
            """;
        using var source = Package("""
            <text:p text:style-name="Title">Heading face <text:span text:style-name="T1">direct</text:span></text:p>
            <text:p text:style-name="Subtitle">Subtitle face</text:p>
            """, spans, styles);
        MetadataTestPackages.WithMetadata(source, WriterGenerator);
        await TextDocumentHeadingTests.Inspect(await ConvertBytes(source), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var definitions = Read(zip, "word/styles.xml").Descendants(W + "style").ToArray();
            var heading = definitions.Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Heading");
            var title = definitions.Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Title");
            var subtitle = definitions.Single(style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Subtitle");
            foreach (var role in new[] { title, subtitle })
            {
                Assert.Equal((string?)heading.Attribute(W + "styleId"), (string?)role.Element(W + "basedOn")?.Attribute(W + "val"));
                Assert.Equal("center", (string?)role.Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val"));
            }
            Assert.Equal("60", (string?)subtitle.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "before"));
            AssertFont(title, null, "56");
            AssertFont(subtitle, subtitleFace, "36");
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(new[] { "Heading face direct", "Subtitle face" }, paragraphs.Select(Text));
            Assert.Collection(paragraphs.SelectMany(paragraph => paragraph.Elements(W + "r")),
                run => AssertFont(run, null, "56"),
                run => AssertFont(run, "Liberation Mono", "26"),
                run => AssertFont(run, subtitleFace, "36"));
        });

        static void AssertFont(XElement carrier, string? western, string halfPoints)
        {
            var run = carrier.Element(W + "rPr");
            var fonts = run?.Element(W + "rFonts");
            Assert.Equal(western, (string?)fonts?.Attribute(W + "ascii"));
            Assert.Equal(western, (string?)fonts?.Attribute(W + "hAnsi"));
            Assert.Equal("DejaVu Sans", (string?)fonts?.Attribute(W + "eastAsia"));
            Assert.Equal(halfPoints, (string?)run?.Element(W + "sz")?.Attribute(W + "val"));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("""<text:h text:outline-level="10" text:style-name="Heading_20_10">tenth</text:h>""")]
    [InlineData("""<text:p text:style-name="Heading_20_10">tenth</text:p>""")]
    [InlineData("""<text:p text:style-name="Inherited10">tenth</text:p>""")]
    public async Task WriterHeadingTenDeclarationKeepsNamedStyleWithoutAdmittingAnActiveTenthHeading(string active)
    {
        const string styles = """
            <office:styles>
              <style:style style:name="Heading" style:family="paragraph" style:class="chapter"/>
              <style:style style:name="Text_20_body" style:display-name="Text body" style:family="paragraph"/>
              <style:style style:name="Heading_20_10" style:display-name="Heading 10" style:family="paragraph"
                           style:parent-style-name="Heading" style:next-style-name="Text_20_body"
                           style:default-outline-level="10" style:class="chapter">
                <style:text-properties fo:font-family="DejaVu Serif" fo:font-size="13pt" fo:color="#336799"/>
              </style:style>
              <style:style style:name="Inherited10" style:family="paragraph" style:parent-style-name="Heading_20_10"/>
            </office:styles>
            """;
        using var source = Package(
            """
            <text:h text:outline-level="1">first</text:h><text:h text:outline-level="9">ninth</text:h>
            """ + active, "", styles);
        MetadataTestPackages.WithMetadata(source, WriterGenerator);
        await TextDocumentTableEdgeTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var options = new TextDocumentConversionOptions(UnsupportedContentHandling.AllowLossy);
        if (active.Length != 0)
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() =>
                TextDocumentConverter.ConvertAsync(source, output, options, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
            Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
            Assert.Equal(0, output.Length);
        }
        else
        {
            await TextDocumentConverter.ConvertAsync(source, output, options, budget, sink, CancellationToken.None);
            using var zip = new ZipArchive(new MemoryStream(output.ToArray()));
            var style = Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"),
                value => (string?)value.Element(W + "name")?.Attribute(W + "val") == "Heading 10");
            var run = style.Element(W + "rPr");
            Assert.Equal("9", (string?)style.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val"));
            Assert.Equal("DejaVu Serif", (string?)run?.Element(W + "rFonts")?.Attribute(W + "ascii"));
            Assert.Equal("26", (string?)run?.Element(W + "sz")?.Attribute(W + "val"));
            Assert.Equal("336799", (string?)run?.Element(W + "color")?.Attribute(W + "val"));
            var headings = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(new[] { "first", "ninth" }, headings.Select(Text));
            Assert.Equal(new[] { "0", "8" }, headings.Select(p =>
                (string?)p.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val")));
        }
        Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("named Heading 10", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActiveHeadingTenIsNeverLoweredOrOmittedInLossyMode(bool extraDefinition)
    {
        using var input = Package("<text:h text:outline-level=\"10\">retain-or-fail</text:h>", "", Outline(extraDefinition));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(extraDefinition ? 2 : 1, sink.Diagnostics.Count);
        Assert.Same(error.Diagnostic, sink.Diagnostics[^1]);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-10")]
    [InlineData("ten")]
    public async Task OutlineDefinitionsStillRequirePositiveIntegerLevels(string level)
    {
        using var input = Package("<text:p>keep</text:p>", "", "<office:styles><text:outline-style style:name=\"O\"><text:outline-level-style text:level=\"" + level + "\" style:num-format=\"1\"/></text:outline-style></office:styles>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    private const string WriterGenerator = "<meta:generator>LibreOffice/26.8.2.2</meta:generator>";

    [Fact]
    public async Task CanonicalWriterClassesKeepNativeNamesAndParagraphBindings()
    {
        const string definitions = """
            <office:styles>
              <style:style style:name="Heading" style:display-name="Heading" style:family="paragraph" style:class="chapter"/>
              <style:style style:name="List" style:family="paragraph" style:class="list"/>
              <style:style style:name="Caption" style:family="paragraph" style:class="extra"/>
              <style:style style:name="Index" style:family="paragraph" style:class="index"/>
            </office:styles>
            """;
        const string body = """
            <text:p text:style-name="Heading">heading</text:p>
            <text:p text:style-name="List">list</text:p>
            <text:p text:style-name="Caption">caption</text:p>
            <text:p text:style-name="Index">index</text:p>
            """;
        using var plain = Package(body, "", definitions.Replace(" style:class=\"chapter\"", "", StringComparison.Ordinal)
            .Replace(" style:class=\"list\"", "", StringComparison.Ordinal)
            .Replace(" style:class=\"extra\"", "", StringComparison.Ordinal).Replace(" style:class=\"index\"", "", StringComparison.Ordinal));
        MetadataTestPackages.WithMetadata(plain, WriterGenerator);
        using var typed = Package(body, "", definitions);
        MetadataTestPackages.WithMetadata(typed, WriterGenerator);
        var bytes = await ConvertBytes(typed);
        Assert.Equal(await ConvertBytes(plain), bytes);
        await TextDocumentHeadingTests.Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var styles = Read(zip, "word/styles.xml").Descendants(W + "style").ToDictionary(
                style => style.Attribute(W + "styleId")!.Value, style => style.Element(W + "name")!.Attribute(W + "val")!.Value);
            var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
            Assert.Equal(["Heading", "List", "Caption", "Index"], paragraphs.Select(p =>
                styles[p.Element(W + "pPr")!.Element(W + "pStyle")!.Attribute(W + "val")!.Value]));
            Assert.Equal(["heading", "list", "caption", "index"], paragraphs.Select(Text));
        });
    }

    [Theory]
    [InlineData("style:name=\"Probe\" style:family=\"paragraph\"", "extra", "named")]
    [InlineData("style:name=\"Caption\" style:family=\"paragraph\"", "text", "named")]
    [InlineData("style:name=\"Heading\" style:display-name=\"Other Heading\" style:family=\"paragraph\"", "chapter", "named")]
    [InlineData("style:name=\"Standard\" style:family=\"paragraph\"", "text", "named")]
    [InlineData("style:name=\"Text_20_body\" style:display-name=\"Text body\" style:family=\"paragraph\"", "text", "named")]
    [InlineData("style:name=\"Text_20_body\" style:family=\"paragraph\"", "text", "named")]
    [InlineData("style:name=\"Heading\" style:family=\"text\"", "chapter", "named")]
    [InlineData("style:name=\"Heading\" style:family=\"paragraph\"", "chapter", "content")]
    [InlineData("style:name=\"Heading\" style:family=\"paragraph\"", "chapter", "automatic")]
    [InlineData("style:family=\"paragraph\"", "text", "default")]
    [InlineData("style:name=\"Heading\" style:family=\"paragraph\"", "chapter", "unknown producer")]
    [InlineData("style:name=\"Heading\" style:family=\"paragraph\"", "chapter", "foreign producer")]
    public async Task UnqualifiedParagraphClassesStillRequireLossPermission(string attributes, string category, string scope)
    {
        var node = scope == "default" ? "default-style" : "style";
        var part = scope == "content" ? "content.xml" : "styles.xml";
        var container = scope == "automatic" ? "office:automatic-styles" : "office:styles";
        using var input = Sample($" style:class=\"{category}\"");
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(part, error.Diagnostic.Part);
        Assert.Contains("}class on element", error.Diagnostic.Message, StringComparison.Ordinal);
        using var plain = Sample("");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        input.Position = 0;
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(await ConvertBytes(plain), output.ToArray());

        MemoryStream Sample(string hint)
        {
            var definition = $"<style:{node} {attributes}{hint}/>";
            var sample = scope == "content" ? Package("<text:p>keep</text:p>", definition, "")
                : Package("<text:p>keep</text:p>", "", $"<{container}>{definition}</{container}>");
            if (scope != "unknown producer")
            {
                MetadataTestPackages.WithMetadata(sample, scope == "foreign producer"
                    ? "<meta:generator>Other producer</meta:generator>" : WriterGenerator);
            }
            return sample;
        }
    }

    private const string BodyText = """
        <style:style style:name="Text_20_body" style:display-name="Text body" style:family="paragraph"
            style:parent-style-name="Standard" style:class="text"/>
        """;
    private const string Standard = """<style:style style:name="Standard" style:family="paragraph"/>""";
    private const string AutomaticBody = """
        <style:style style:name="Automatic" style:family="paragraph" style:parent-style-name="Text_20_body"/>
        """;

    [Theory]
    [InlineData("destination collision")]
    [InlineData("source collision")]
    [InlineData("styles automatic")]
    [InlineData("content automatic")]
    [InlineData("contextual")]
    public async Task UnqualifiedWriterBodyGraphsKeepTheClassWarningAndOriginalPackage(string exclusion)
    {
        using var input = MakeBodyClassPackage(BodyText);
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
        Assert.Contains("}class on element", error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(sink.Diagnostics).Message);
        using var control = MakeBodyClassPackage(BodyText.Replace(" style:class=\"text\"", "", StringComparison.Ordinal));
        Assert.Equal(await ConvertBytes(control), output.ToArray());

        MemoryStream MakeBodyClassPackage(string bodyDefinition)
        {
            var companion = exclusion switch
            {
                "destination collision" => """<style:style style:name="Owner" style:display-name="body text" style:family="paragraph"/>""",
                "source collision" => """<style:style style:name="Owner" style:display-name="text body" style:family="paragraph"/>""",
                "contextual" => """
                    <style:style style:name="Context" style:family="paragraph">
                      <style:paragraph-properties style:contextual-spacing="true"/>
                    </style:style>
                    """,
                _ => ""
            };
            var named = "<office:styles>" + Standard + bodyDefinition + companion + "</office:styles>";
            if (exclusion == "styles automatic") { named += "<office:automatic-styles>" + AutomaticBody + "</office:automatic-styles>"; }
            var content = exclusion == "content automatic" ? AutomaticBody : "";
            var part = Package("<text:p text:style-name=\"Text_20_body\">keep</text:p>", content, named);
            MetadataTestPackages.WithMetadata(part, WriterGenerator);
            return part;
        }
    }

    [Fact]
    public async Task AWriterBodyClassKeepsItsPositionWhenALaterDeclarationBlocksIt()
    {
        using var input = Sample("");
        var strict = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Contains("}class on element", strict.Diagnostic.Message, StringComparison.Ordinal);
        using var earlier = Sample(" style:earlier=\"true\"");
        var early = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(earlier));
        Assert.Contains("}earlier on element", early.Diagnostic.Message, StringComparison.Ordinal);
        earlier.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(earlier, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Collection(sink.Diagnostics,
            item => Assert.Contains("}earlier on element", item.Message, StringComparison.Ordinal),
            item =>
            {
                Assert.Equal("styles.xml", item.Part);
                Assert.Equal(strict.Diagnostic.Message, item.Message);
            },
            item => Assert.Contains("}later on element", item.Message, StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);

        static MemoryStream Sample(string earlyAttribute)
        {
            var standard = $"<style:style style:name=\"Standard\" style:family=\"paragraph\"{earlyAttribute}/>";
            var collision = """<style:style style:name="Owner" style:display-name="Body Text" style:family="paragraph" style:later="false"/>""";
            var input = Package("<text:p>keep</text:p>", "", "<office:styles>" + standard + BodyText + collision + "</office:styles>");
            MetadataTestPackages.WithMetadata(input, WriterGenerator);
            return input;
        }
    }

    [Theory]
    [InlineData(false, "S1")]
    [InlineData(true, "S0")]
    public async Task CanonicalCaptionClassKeepsDuplicateNameDiagnosticsAndBindings(bool aliasFirst, string aliasId)
    {
        using var source = Sample(" style:class=\"extra\"");
        var strict = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Contains("share a declared text style name", strict.Diagnostic.Message, StringComparison.Ordinal);
        source.Position = 0;
        var (actual, sink) = await ConvertLossy(source);
        using var omitted = Sample("");
        var (expected, control) = await ConvertLossy(omitted);
        Assert.Equal(Assert.Single(control.Diagnostics), Assert.Single(sink.Diagnostics));
        Assert.Equal(expected, actual);
        await TextDocumentHeadingTests.Inspect(actual, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            var names = Read(zip, "word/styles.xml").Descendants(W + "name").Select(n => (string?)n.Attribute(W + "val"));
            Assert.Contains("Caption", names);
            Assert.Contains("Caption (" + aliasId + ")", names);
        });

        MemoryStream Sample(string hint)
        {
            var caption = $"<style:style style:name=\"Caption\" style:family=\"paragraph\"{hint}/>";
            const string alias = "<style:style style:name=\"Alias\" style:family=\"paragraph\" style:display-name=\"Caption\"/>";
            var input = Package("<text:p text:style-name=\"Caption\">canonical</text:p><text:p text:style-name=\"Alias\">alias</text:p>",
                "", "<office:styles>" + (aliasFirst ? alias + caption : caption + alias) + "</office:styles>");
            MetadataTestPackages.WithMetadata(input, WriterGenerator);
            return input;
        }

        static async Task<(byte[] Bytes, SpreadsheetConversionTests.DiagnosticSink Sink)> ConvertLossy(MemoryStream input)
        {
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
            return (output.ToArray(), diagnostics);
        }
    }

    [Fact]
    public async Task AppliedWriterQuotationsInheritWesternFaceAndSizeFromNormal()
    {
        using var source = Package(
            """
            <text:p text:style-name="Quotations">keep <text:span text:style-name="Explicit">direct</text:span></text:p>
            <text:p text:style-name="Peer">peer</text:p>
            """,
            """
            <style:style style:name="Explicit" style:family="text">
              <style:text-properties fo:font-family="DejaVu Serif" fo:font-size="13pt"/>
            </style:style>
            """,
            """
            <office:styles>
              <style:default-style style:family="paragraph">
                <style:text-properties fo:font-family="Times New Roman" fo:font-size="12pt"/>
              </style:default-style>
              <style:style style:name="Standard" style:family="paragraph" style:class="text"/>
              <style:style style:name="Quotations" style:family="paragraph" style:parent-style-name="Standard">
                <style:paragraph-properties fo:margin-left="0.3937in" fo:margin-right="0.3937in"
                    fo:margin-bottom="0.1965in" fo:text-indent="0in"/>
              </style:style>
              <style:style style:name="Peer" style:family="paragraph" style:parent-style-name="Standard">
                <style:text-properties fo:font-family="Times New Roman" fo:font-size="12pt"/>
              </style:style>
            </office:styles>
            <office:automatic-styles><style:page-layout style:name="pm"/></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Standard" style:page-layout-name="pm"/></office:master-styles>
            """);
        MetadataTestPackages.WithMetadata(source, WriterGenerator);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml").Descendants(W + "style").ToArray();
        var normal = Assert.Single(styles, style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Normal");
        var quote = Assert.Single(styles, style => (string?)style.Element(W + "name")?.Attribute(W + "val") == "Quotations");
        Assert.Equal((string?)normal.Attribute(W + "styleId"), (string?)quote.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Null(quote.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii"));
        Assert.Null(quote.Element(W + "rPr")?.Element(W + "sz"));
        Assert.Equal("567", (string?)quote.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "left"));
        var runs = Read(zip, "word/document.xml").Descendants(W + "r").ToArray();
        var inherited = Assert.Single(runs, run => ((string?)run.Element(W + "t"))?.Trim() == "keep");
        Assert.Null(inherited.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii"));
        Assert.Null(inherited.Element(W + "rPr")?.Element(W + "sz"));
        var direct = Assert.Single(runs, run => (string?)run.Element(W + "t") == "direct");
        Assert.Equal("DejaVu Serif", (string?)direct.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii"));
        Assert.Equal("26", (string?)direct.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
        var peer = Assert.Single(runs, run => (string?)run.Element(W + "t") == "peer");
        Assert.Equal("Times New Roman", (string?)peer.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii"));
        Assert.Equal("24", (string?)peer.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
    }

    private static MemoryStream Header(string kind, string background)
    {
        var geometry = "<style:" + kind + "-style><style:header-footer-properties svg:height=\"0.5in\" fo:" + (kind == "header" ? "margin-bottom" : "margin-top")
            + "=\"0.1in\" style:dynamic-spacing=\"false\">" + background + "</style:header-footer-properties></style:" + kind + "-style>";
        return SpreadsheetHeaderTests.Source("<style:" + kind + "><text:p>keep</text:p></style:" + kind + ">", geometry, "");
    }

    private static string Outline(bool extraDefinition) => "<office:styles><text:outline-style style:name=\"O\"><text:outline-level-style text:level=\"1\" style:num-format=\"1\" style:num-suffix=\".\"/>"
        + (extraDefinition ? "<text:outline-level-style text:level=\"10\" style:num-format=\"1\"/>" : "") + "</text:outline-style></office:styles>";
}
