using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentListTests
{
    internal const string Numbers = """
        <text:list-style style:name="N"><text:list-level-style-number text:level="1" style:num-format="1" style:num-suffix="."/>
        <text:list-level-style-number text:level="2" style:num-format="a" style:num-suffix=")" text:display-levels="2"/></text:list-style>
        """;

    [Theory]
    [InlineData("image/png")]
    [InlineData("image/jpeg")]
    public async Task ImageListLevelsReuseMediaAndKeepIndependentNativeSizesWithLossPermission(string media)
    {
        var image = media == "image/png" ? TextDocumentImageTests.Png : TextDocumentImageTests.Jpeg;
        using var input = PictureList(image, media, "fo:height=\"9pt\"");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var strict = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("styles.xml", strict.Diagnostic.Part);

        input.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(3, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic => Assert.Contains("change its size and vertical position", diagnostic.Message, StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var numbering = Read(zip, "word/numbering.xml");
        XNamespace vml = "urn:schemas-microsoft-com:vml";
        XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var bullets = numbering.Descendants(W + "numPicBullet").ToArray();
        Assert.Equal(new[] { "0", "1" }, bullets.Select(b => (string?)b.Attribute(W + "numPicBulletId")));
        Assert.Equal(new[] { "width:12pt;height:9pt", "width:18pt;height:9pt" }, bullets.Select(b => (string?)b.Descendants(vml + "shape").Single().Attribute("style")));
        var relationship = Assert.Single(Read(zip, "word/_rels/numbering.xml.rels").Root?.Elements() ?? []);
        Assert.All(bullets, bullet => Assert.Equal((string?)relationship.Attribute("Id"),
            (string?)bullet.Descendants(vml + "imagedata").Single().Attribute(rel + "id")));
        Assert.Equal(rel.NamespaceName + "/image", (string?)relationship.Attribute("Type"));
        var target = (string?)relationship.Attribute("Target") ?? throw new InvalidDataException("Missing image target.");
        using var mediaPart = (zip.GetEntry("word/" + target) ?? throw new InvalidDataException("Missing image part.")).Open();
        using var copied = new MemoryStream();
        await mediaPart.CopyToAsync(copied);
        Assert.Equal(image, copied.ToArray());

        var levels = numbering.Descendants(W + "abstractNum").Single().Elements(W + "lvl").Take(3);
        Assert.Equal(new[] { "0", "1", "0" }, levels.Select(level => Val(level, "lvlPicBulletId")));
        Assert.Equal(new[] { "one", "two", "three", "plain" }, Read(zip, "word/document.xml").Descendants(W + "t").Select(t => t.Value));
    }

    [Fact]
    public async Task ImageListLevelsWithoutExplicitHeightKeepTheDiagnosedTextFallback()
    {
        using var input = PictureList(TextDocumentImageTests.Png, "image/png", "");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(3, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic => Assert.Contains("has no preservation mapping", diagnostic.Message, StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Null(zip.GetEntry("word/_rels/numbering.xml.rels"));
        Assert.Equal(new[] { "one", "two", "three", "plain" }, Read(zip, "word/document.xml").Descendants(W + "t").Select(t => t.Value));
    }

    private static MemoryStream PictureList(byte[] picture, string media, string height)
    {
        const string body = """
            <text:list text:style-name="Images"><text:list-item><text:p>one</text:p>
            <text:list><text:list-item><text:p>two</text:p>
            <text:list><text:list-item><text:p>three</text:p></text:list-item></text:list>
            </text:list-item></text:list></text:list-item></text:list><text:p>plain</text:p>
            """;
        var styles = "<office:styles><text:list-style style:name=\"Images\">" + Level(1, 12) + Level(2, 18)
            + Level(3, 12) + "</text:list-style></office:styles>";
        return TextDocumentImageTests.ImagePackage(body, "", styles, picture, media);

        string Level(int index, int width) => $"""
            <text:list-level-style-image text:level="{index}" xlink:href="Pictures/image.png" xlink:type="simple" xlink:show="embed" xlink:actuate="onLoad">
            <style:list-level-properties fo:width="{width}pt" {height} style:vertical-rel="line" style:vertical-pos="middle"/>
            </text:list-level-style-image>
            """;
    }

    [Theory]
    [InlineData("<text:list-level-style-number text:level=\"10\" style:num-format=\"1\"/>")]
    [InlineData("<text:list-level-style-bullet text:level=\"10\" text:bullet-char=\"•\"/>")]
    public async Task ExtraDefinitionsRequireLossPermissionAndKeepNativeNumbering(string level)
    {
        const string body = "<text:list text:style-name=\"N\"><text:list-item><text:p>First</text:p></text:list-item><text:list-item><text:p>Second</text:p></text:list-item></text:list>";
        using var baseline = Package(body, "", "<office:styles>" + Numbers + "</office:styles>");
        var extended = Numbers.Replace("</text:list-style>", level + "</text:list-style>", StringComparison.Ordinal);
        using var input = Package(body, "", "<office:styles>" + extended + "</office:styles>");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var strict = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, strict.Failure);
        Assert.Equal("styles.xml", strict.Diagnostic.Part);
        Assert.Contains("definitions above level nine", strict.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        sink.Diagnostics.Clear();
        var converted = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("definitions above level nine", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(await ConvertBytes(baseline), converted);
    }

    [Theory]
    [InlineData(null, "480")]
    [InlineData("false", "480")]
    [InlineData(" &#x9;1 ", "0")]
    [InlineData("omitted", "0")]
    [InlineData("wrap", "480")]
    public async Task WriterFirstLinePolicyAppliesOnlyToNumberedParagraphs(string? mode, string indent)
    {
        const string list = """
            <text:list-style style:name="N"><text:list-level-style-number text:level="1" style:num-format="1">
            <style:list-level-properties text:list-level-position-and-space-mode="label-alignment">
            <style:list-level-label-alignment fo:margin-left="24pt" fo:text-indent="-18pt" text:label-followed-by="space"/>
            </style:list-level-properties></text:list-level-style-number></text:list-style>
            """;
        const string style = """
            <style:style style:name="P" style:family="paragraph"><style:paragraph-properties fo:text-indent="24pt"/></style:style>
            """;
        using var input = Package("""
            <text:p text:style-name="P">plain</text:p><text:list text:style-name="N"><text:list-item>
            <text:p text:style-name="P">numbered</text:p><text:p text:style-name="P">continuation</text:p>
            </text:list-item></text:list>
            """, list + style, "");
        if (mode is not null)
        {
            var setting = mode switch
            {
                "omitted" => DocumentSettingsTests.Item("SaveGlobalDocumentLinks", "boolean", "false"),
                "wrap" => DocumentSettingsTests.Item("ConsiderTextWrapOnObjPos", "boolean", "false"),
                _ => DocumentSettingsTests.Item("IgnoreFirstLineIndentInNumbering", "boolean", mode)
            };
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", setting));
        }
        var bytes = await ConvertBytes(input);
        using var package = new ZipArchive(new MemoryStream(bytes));
        var document = Read(package, "word/document.xml");
        Assert.Equal(new[] { "480", indent, "480" }, document.Descendants(W + "ind").Select(p => (string?)p.Attribute(W + "firstLine")));
    }

    [Theory]
    [InlineData("true", "hanging", "360")]
    [InlineData("false", "firstLine", "120")]
    public async Task LegacyLabelPaddingKeepsTheContinuationIndent(string mode, string lineProperty, string lineValue)
    {
        const string list = """
            <text:list-style style:name="N"><text:list-level-style-number text:level="1" style:num-format="1">
            <style:list-level-properties text:space-before="6pt" text:min-label-width="18pt"/>
            </text:list-level-style-number></text:list-style>
            <style:style style:name="P" style:family="paragraph"><style:paragraph-properties fo:margin-left="30pt" fo:text-indent="24pt"/></style:style>
            """;
        using var input = Package("""
            <text:list text:style-name="N"><text:list-item><text:p text:style-name="P">first<text:line-break/>next</text:p></text:list-item></text:list>
            """, list, "");
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings",
            DocumentSettingsTests.Item("IgnoreFirstLineIndentInNumbering", "boolean", mode)));
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (mode == "false")
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            Assert.Equal("content.xml", error.Diagnostic.Part);
            Assert.Contains("body-position mapping", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
            input.Position = 0;
            sink.Diagnostics.Clear();
        }
        var bytes = await DocumentSettingsTests.Convert(input, mode == "true" ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy, sink);
        using var package = new ZipArchive(new MemoryStream(bytes));
        var paragraph = Assert.Single(Read(package, "word/document.xml").Descendants(W + "p"));
        var ind = Assert.Single(paragraph.Descendants(W + "ind"));
        Assert.Equal("1080", (string?)ind.Attribute(W + "left"));
        Assert.Equal(lineValue, (string?)ind.Attribute(W + lineProperty));
        var level = Assert.Single(Read(package, "word/numbering.xml").Descendants(W + "lvl"),
            level => (string?)level.Attribute(W + "ilvl") == "0");
        var legacy = Assert.IsType<XElement>(level.Element(W + "legacy"));
        Assert.Equal("1", (string?)legacy.Attribute(W + "legacy"));
        Assert.Equal("120", (string?)legacy.Attribute(W + "legacyIndent"));
        Assert.Equal("0", (string?)legacy.Attribute(W + "legacySpace"));
        Assert.Empty(paragraph.Descendants(W + "ptab"));
        Assert.Equal(new[] { "first", "next" }, paragraph.Descendants(W + "t").Select(run => run.Value));
        Assert.Single(paragraph.Descendants(W + "br"));
        Assert.Empty(paragraph.Descendants(W + "tab"));
        Assert.Equal(mode == "true" ? 0 : 1, sink.Diagnostics.Count);
    }

    [Fact]
    public async Task FeatureSourcePreservesNativeListLabelsTextOrderFormattingAndRelationships()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var directory = Path.Combine(Path.GetTempPath(), "OdsOox-lists-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var source = Path.Combine(directory, "lists.odt");
            var target = Path.Combine(directory, "lists.docx");
            FixturePackaging.Create(Path.Combine(fixtures, "features", "lists.odt.xml"), source);
            using var input = File.OpenRead(source);
            var bytes = await ConvertBytes(input);
            await File.WriteAllBytesAsync(target, bytes);
            Assert.Empty(TargetValidation.Validate(target));
            Assert.Empty(ContentExpectations.Check(target, Path.Combine(fixtures, "expectations.json"), "lists"));
            using var zip = new ZipArchive(new MemoryStream(bytes));
            var document = Read(zip, "word/document.xml");
            var paragraphs = document.Descendants(W + "p").ToArray();
            Assert.Null(paragraphs[1].Element(W + "pPr")?.Element(W + "numPr"));
            Assert.Null(paragraphs[3].Element(W + "pPr")?.Element(W + "numPr"));
            Assert.Equal("360", (string?)paragraphs[3].Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "left"));
            Assert.Equal(Id(paragraphs[2]), Id(paragraphs[4]));
            Assert.Equal(Id(paragraphs[8]), Id(paragraphs[11]));
            Assert.Equal(Id(paragraphs[12]), Id(paragraphs[13]));
            Assert.NotEqual(Id(paragraphs[2]), Id(paragraphs[8]));
            var numbering = Read(zip, "word/numbering.xml");
            var bullet = numbering.Descendants(W + "lvl").First(l => Val(l, "lvlText") == "[•]");
            Assert.Equal("[•]", Val(bullet, "lvlText"));
            Assert.Equal("1", Val(bullet.Element(W + "rPr"), "b"));
            Assert.Equal("13579B", Val(bullet.Element(W + "rPr"), "color"));
            Assert.Equal("20", Val(bullet.Element(W + "rPr"), "sz"));
            Assert.Equal("Liberation Serif", (string?)bullet.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii"));
            Assert.Equal("720", (string?)numbering.Descendants(W + "lvl").First(l => (string?)l.Attribute(W + "ilvl") == "1").Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "left"));
            Assert.Contains(Read(zip, "word/_rels/document.xml.rels").Root?.Elements() ?? [], e => (string?)e.Attribute("Target") == "numbering.xml");
            foreach (var mutation in new[] { "start", "level", "format", "tab" })
            {
                using var storage = new MemoryStream();
                storage.Write(bytes);
                using (var altered = new ZipArchive(storage, ZipArchiveMode.Update, true))
                {
                    var part = mutation is "level" or "tab" ? "word/document.xml" : "word/numbering.xml";
                    var xml = Read(altered, part);
                    if (mutation == "start") { xml.Descendants(W + "startOverride").First().SetAttributeValue(W + "val", "3"); }
                    else if (mutation == "level") { xml.Descendants(W + "ilvl").First().SetAttributeValue(W + "val", "1"); }
                    else if (mutation == "format") { xml.Descendants(W + "numFmt").First().SetAttributeValue(W + "val", "lowerRoman"); }
                    else { xml.Descendants(W + "r").Elements(W + "tab").First().Remove(); }
                    altered.GetEntry(part)?.Delete();
                    using var stream = altered.CreateEntry(part).Open();
                    xml.Save(stream);
                }
                await File.WriteAllBytesAsync(target, storage.ToArray());
                Assert.Empty(TargetValidation.Validate(target));
                Assert.NotEmpty(ContentExpectations.Check(target, Path.Combine(fixtures, "expectations.json"), "lists"));
            }
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyAndUnboundedListConversionsHaveIdenticalBytes()
    {
        using var original = Package("<text:list text:style-name=\"N\"><text:list-item><text:p>x</text:p></text:list-item><text:list-item text:start-value=\"7\"><text:p>y</text:p></text:list-item></text:list>", Numbers, "");
        var bytes = original.ToArray();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var source = new YieldingInputStream(new MemoryStream(bytes));
            using var storage = new MemoryStream();
            using var destination = new AsyncOnlyStream(storage, false);
            await Convert(source, destination, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.False(source.Disposed);
            Assert.False(destination.Disposed);
            return storage.ToArray();
        }));
        Assert.All(results, r => Assert.Equal(results[0], r));
        using var unbounded = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        using var input = new MemoryStream(bytes);
        using var output = new MemoryStream();
        await Convert(input, output, unbounded, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(results[0], output.ToArray());
        Assert.Equal(0, budget.Current);
        Assert.Equal(0, unbounded.LiveBytes);
    }

    [Theory]
    [InlineData("<text:list-style style:name=\"N\" text:consecutive-numbering=\"true\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"/></text:list-style>")]
    [InlineData("<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"a\" style:num-letter-sync=\"true\"/></text:list-style>")]
    [InlineData("<text:list-style style:name=\"N\"><text:list-level-style-number text:level=\"1\" style:num-format=\"unsupported\"/></text:list-style>")]
    public async Task UnrepresentedNumberingBehaviorFailsStrictlyAndLossyModeRetainsTextWithWarnings(string definition)
    {
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item><text:p>retained</text:p></text:list-item></text:list>", definition, "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        Assert.NotEmpty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("retained", Text(Read(zip, "word/document.xml").Descendants(W + "p").Single()));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ChildRestartsBindPrintedAncestorValuesWithoutInventingParagraphs()
    {
        using var input = Package("""
            <text:list text:style-name="N"><text:list-item><text:p>one</text:p></text:list-item>
            <text:list-item><text:p>two</text:p><text:list><text:list-item text:start-value="5"><text:p>e</text:p></text:list-item><text:list-item><text:p>f</text:p></text:list-item></text:list></text:list-item>
            <text:list-item><text:p>three</text:p></text:list-item></text:list>
            """, Numbers, "");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var document = Read(zip, "word/document.xml");
        var numbering = Read(zip, "word/numbering.xml");
        Assert.Equal(5, document.Descendants(W + "p").Count());
        Assert.Equal(new[] { "1.", "2.", "2.e)", "2.f)", "3." }, DocumentNumbering.Labels(document, numbering));
        Assert.Contains(numbering.Descendants(W + "lvlOverride").Elements(W + "lvl"), l => Val(l, "lvlText") == "2.%2)");
    }

    [Fact]
    public async Task NamedStylesAliasesAndParagraphInferenceUseTheirDeclaringPart()
    {
        using var input = Package("""
            <text:list><text:list-item><text:p>before</text:p></text:list-item><text:list-item><text:p text:style-name="P">after</text:p></text:list-item></text:list>
            """, """
            <text:list-style style:name="N"><text:list-level-style-number text:level="1" style:num-format="i"/></text:list-style>
            """, """
            <office:font-face-decls><style:font-face style:name="F" svg:font-family="'Liberation Serif'"/></office:font-face-decls>
            <office:styles><style:style style:name="Base" style:family="paragraph" style:list-style-name="N"/>
            <style:style style:name="P" style:family="paragraph" style:parent-style-name="Base"/>
            <text:list-style style:name="N"><text:list-level-style-number text:level="1" style:num-format="1" style:num-suffix="."><style:text-properties style:font-name="F"/></text:list-level-style-number></text:list-style>
            </office:styles>
            """);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var numbering = Read(zip, "word/numbering.xml");
        Assert.Equal(new[] { "1.", "2." }, DocumentNumbering.Labels(Read(zip, "word/document.xml"), numbering));
        Assert.Contains(numbering.Descendants(W + "rFonts"), f => (string?)f.Attribute(W + "ascii") == "Liberation Serif");
    }

    [Theory]
    [InlineData("<text:list text:style-name=\"missing\"/>", "", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<text:list text:continue-list=\"missing\"/>", "", ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<text:list text:style-name=\"N\"><text:list-item text:start-value=\"-1\"><text:p>x</text:p></text:list-item></text:list>", Numbers, ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<text:list text:style-name=\"N\"><text:list-item text:start-value=\"2147483648\"><text:p>x</text:p></text:list-item></text:list>", Numbers, ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit)]
    [InlineData("<text:list text:style-name=\"N\"><text:list-item/></text:list>", Numbers, ConversionFailure.InvalidInput, ConversionDiagnosticCode.InvalidContent)]
    [InlineData("<text:list text:consecutive-numbering=\"true\"/>", "", ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent)]
    public async Task InvalidAndUnsupportedListStructuresAreDiagnosed(string content, string definitions, ConversionFailure failure, ConversionDiagnosticCode code)
    {
        using var input = Package(content, definitions, "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(failure, error.Failure);
        Assert.Equal(code, error.Diagnostic.Code);
        Assert.Equal("content.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task NineLevelsSucceedAndTenExceedNativeNumberingCapacity()
    {
        for (var depth = 9; depth <= 10; depth++)
        {
            var content = string.Concat(Enumerable.Repeat("<text:list text:style-name=\"N\"><text:list-item>", depth)) + "<text:p>x</text:p>"
                + string.Concat(Enumerable.Repeat("</text:list-item></text:list>", depth));
            using var input = Package(content, Numbers, "");
            if (depth == 9)
            {
                using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
                Assert.Equal("8", Val(Read(zip, "word/document.xml").Descendants(W + "p").Single().Element(W + "pPr")?.Element(W + "numPr"), "ilvl"));
            }
            else
            {
                using var output = new MemoryStream();
                using var budget = new TrackingBudget(32 * 1024 * 1024);
                var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
                Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
                Assert.Equal(0, budget.Current);
            }
        }
    }

    private static string? Id(XElement paragraph) => Val(paragraph.Element(W + "pPr")?.Element(W + "numPr"), "numId");
    private static string? Val(XElement? element, string name) => (string?)element?.Element(W + name)?.Attribute(W + "val");
}
