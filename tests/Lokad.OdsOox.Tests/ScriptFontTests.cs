using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ScriptFontTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/script-font-expectations.json");

    [Fact]
    public async Task AuthoredThreeScriptSelectionsAndNestedRestorationMeetIndependentIntent()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("script-fonts.odt.xml");
        await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "script-fonts")));
    }

    [Fact]
    public async Task EquivalentFamilyQuotingAndNamespacePrefixesKeepIdenticalBytes()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("script-fonts.odt.xml");
        using var input = Copy(fixture.Input);
        Change(input, "content.xml", xml =>
        {
            foreach (var attribute in xml.Descendants(Style + "text-properties").Attributes().Where(attribute => attribute.Name.LocalName.StartsWith("font-family", StringComparison.Ordinal)))
            { attribute.Value = " " + attribute.Value.Trim('\'') + " "; }
            xml.Root?.SetAttributeValue(XNamespace.Xmlns + "faces", Style.NamespaceName);
            xml.Root?.Attribute(XNamespace.Xmlns + "style")?.Remove();
        });
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task LiteralNameIntentWithoutHintsDoesNotRequireAnInventedFontTable()
    {
        using var input = Package("font-family-asian", "Arial", "");
        using var output = Copy(await TextDocumentConversionTests.ConvertBytes(input));
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true)) { Assert.Null(zip.GetEntry("word/fontTable.xml")); }
        var expectations = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await File.WriteAllTextAsync(expectations, """
                {"documents":{"literal":{"paragraphs":["keep"],"fontFaces":[{"text":"keep","script":"asian","font":"Arial"}]}}}
                """);
            await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, expectations, "literal")));
            Change(output, "word/document.xml", xml => xml.Descendants(W + "rFonts").First().SetAttributeValue(W + "eastAsia", "Courier New"));
            await Inspect(output.ToArray(), path => Assert.Contains("A run's live font name differs.", ContentExpectations.CheckNative(path, expectations, "literal")));
        }
        finally { File.Delete(expectations); }
    }

    [Fact]
    public async Task MixedScriptTextActivatesComplexFormattingOnlyOnItsOwnRuns()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">Left نص Right</text:p>", """
            <style:style style:name="P" style:family="paragraph"><style:text-properties
              fo:font-family="Times New Roman" fo:font-weight="bold" fo:font-size="11pt"
              style:font-family-complex="Arial" style:font-size-complex="18pt" style:font-style-complex="italic"
              style:language-complex="ar" style:country-complex="SA"/></style:style>
            """, "");
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            using var zip = ZipFile.OpenRead(path);
            var runs = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "r").ToArray();
            Assert.Equal(new[] { "Left ", "نص ", "Right" }, runs.Select(r => (string?)r.Element(W + "t")));
            var complex = Assert.Single(runs, r => r.Element(W + "rPr")?.Element(W + "cs") is not null);
            Assert.Same(runs[1], complex);
            var properties = Assert.IsType<XElement>(complex.Element(W + "rPr"));
            Assert.Equal("Arial", (string?)properties.Element(W + "rFonts")?.Attribute(W + "cs"));
            Assert.Equal("36", (string?)properties.Element(W + "szCs")?.Attribute(W + "val"));
            Assert.Null(properties.Element(W + "bCs"));
            Assert.Equal("1", (string?)properties.Element(W + "iCs")?.Attribute(W + "val"));
            Assert.Equal("ar-SA", (string?)properties.Element(W + "lang")?.Attribute(W + "bidi"));
            Assert.Null(properties.Element(W + "rtl"));
        });
    }

    [Fact]
    public async Task ADeclaredComplexFaceKeepsTheIndependentDefaultSize()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">A نص</text:p>", """
            <style:style style:name="P" style:family="paragraph"><style:text-properties
              fo:font-size="25pt" style:font-family-complex="Arial"/></style:style>
            """, "");
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        using var zip = new ZipArchive(new MemoryStream(output));
        var runs = TextDocumentConversionTests.Read(zip, "word/document.xml").Descendants(W + "r").ToArray();
        Assert.Equal(new[] { "A ", "نص" }, runs.Select(r => (string?)r.Element(W + "t")));
        Assert.Equal("50", (string?)runs[0].Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
        Assert.Equal("24", (string?)runs[1].Element(W + "rPr")?.Element(W + "szCs")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("font-name", "ascii")]
    [InlineData("font-name-asian", "eastAsia")]
    [InlineData("font-name-complex", "cs")]
    public async Task DeclaringPartAliasesTakePrecedenceOverCommonDeclarations(string property, string attribute)
    {
        using var input = Package(property, "Shared", Face("Shared", "Arial"));
        Change(input, "content.xml", xml => xml.Root?.AddFirst(new XElement(Office + "font-face-decls", new XElement(Style + "font-face", new XAttribute(Style + "name", "Shared"), new XAttribute(Svg + "font-family", "Courier New")))));
        Assert.Equal("Courier New", Selected(await TextDocumentConversionTests.ConvertBytes(input), "keep", attribute));
    }

    [Theory]
    [InlineData("font-name", "ascii")]
    [InlineData("font-name-asian", "eastAsia")]
    [InlineData("font-name-complex", "cs")]
    public async Task ContentAutomaticStylesCanUseCommonDeclarationsWhenNoLocalAliasExists(string property, string attribute)
    {
        using var input = Package(property, "Shared", Face("Shared", "Arial"));
        Assert.Equal("Arial", Selected(await TextDocumentConversionTests.ConvertBytes(input), "keep", attribute));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData(null, "Arial")]
    [InlineData("  ", "Arial")]
    public async Task UnboundLocalFaceKeepsDirectOrInheritedSelection(string? family, string? direct)
    {
        const string body = "<text:p text:style-name=\"P\">نص</text:p>";
        const string start = "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties";
        const string end = "/></style:style>";
        var common = "<office:font-face-decls>" + Face("Shared", "Calibri") + "</office:font-face-decls>"
            + "<office:styles><style:default-style style:family=\"paragraph\"><style:text-properties style:font-family-complex=\"Courier New\"/></style:default-style></office:styles>";
        var properties = direct is null ? "" : " style:font-family-complex=\"" + direct + "\"";
        using var baseline = TextDocumentConversionTests.Package(body, start + properties + end, common);
        using var input = TextDocumentConversionTests.Package(body, start + properties + " style:font-name-complex=\"Shared\"" + end, common);
        Change(input, "content.xml", xml =>
        {
            var face = new XElement(Style + "font-face", new XAttribute(Style + "name", "Shared"));
            face.SetAttributeValue(Svg + "font-family", family);
            if (family == "  ") { face.Value = ""; }
            xml.Root?.AddFirst(new XElement(Office + "font-face-decls", face));
        });

        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("no named family", error.Diagnostic.Message, StringComparison.Ordinal);

        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(baseline), output);
    }

    [Theory]
    [InlineData("font-name")]
    [InlineData("font-name-asian")]
    [InlineData("font-name-complex")]
    public async Task CommonStylesNeverBorrowAContentLocalDeclaration(string property)
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "", "<office:styles>" + ParagraphStyle(property + "=\"Shared\"") + "</office:styles>");
        Change(input, "content.xml", xml => xml.Root?.AddFirst(new XElement(Office + "font-face-decls", new XElement(Style + "font-face", new XAttribute(Style + "name", "Shared"), new XAttribute(Svg + "font-family", "Arial")))));
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("styles.xml", error.Diagnostic.Part);
    }

    [Theory]
    [InlineData("asian", "eastAsia")]
    [InlineData("complex", "cs")]
    public async Task AliasesOverrideLiteralFamiliesIndependentlyOfAttributeOrder(string script, string attribute)
    {
        byte[]? baseline = null;
        foreach (var properties in new[] { "font-name-" + script + "=\"Shared\" style:font-family-" + script + "=\"'Comic Sans MS'\"", "font-family-" + script + "=\"'Comic Sans MS'\" style:font-name-" + script + "=\"Shared\"" })
        {
            using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", ParagraphStyle(properties), "<office:font-face-decls>" + Face("Shared", "Arial") + "</office:font-face-decls>");
            var output = await TextDocumentConversionTests.ConvertBytes(input);
            Assert.Equal("Arial", Selected(output, "keep", attribute));
            if (baseline is null) { baseline = output; } else { Assert.Equal(baseline, output); }
        }
    }

    [Theory]
    [InlineData("ascii")]
    [InlineData("hAnsi")]
    [InlineData("eastAsia")]
    [InlineData("cs")]
    public async Task SchemaValidChangesToEachLiteralSlotFailTheIndependentIntent(string attribute)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("script-fonts.odt.xml");
        using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => xml.Descendants(W + "rFonts").First().SetAttributeValue(W + attribute, "Papyrus"));
        await Inspect(output.ToArray(), path => Assert.Contains("A run's live font name differs.", ContentExpectations.CheckNative(path, Expectations, "script-fonts")));
    }

    [Theory]
    [InlineData("asciiTheme", "majorAscii")]
    [InlineData("hAnsiTheme", "majorHAnsi")]
    [InlineData("eastAsiaTheme", "majorEastAsia")]
    [InlineData("cstheme", "majorBidi")]
    public async Task AThemeOverrideCannotPassAsTheUnchangedLiteralFont(string attribute, string value)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("script-fonts.odt.xml");
        using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => xml.Descendants(W + "rFonts").First().SetAttributeValue(W + attribute, value));
        await Inspect(output.ToArray(), path => Assert.Contains("A run's live font name differs.", ContentExpectations.CheckNative(path, Expectations, "script-fonts")));
    }

    [Fact]
    public async Task MissingSelectionsCannotBeRecoveredFromAnUnusedCanonicalPart()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("script-fonts.odt.xml");
        using var output = Copy(fixture.Output);
        NativeDocumentMutation.Redirect(output, "styles.xml", "active-styles.xml", "styles");
        foreach (var part in new[] { "word/document.xml", "word/active-styles.xml" })
        { Change(output, part, xml => { foreach (var font in xml.Descendants(W + "rFonts")) { font.Attribute(W + "eastAsia")?.Remove(); } }); }
        await Inspect(output.ToArray(), path => Assert.Contains("A run's live font name differs.", ContentExpectations.CheckNative(path, Expectations, "script-fonts")));
    }

    [Fact]
    public async Task NativeSlotInheritanceUsesTheLiveStyleWhileOtherDirectSlotsRemainPresent()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("script-fonts.odt.xml");
        using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml =>
        {
            var properties = xml.Descendants(W + "r").Single(run => TextDocumentConversionTests.Text(run).Contains("Base 中文", StringComparison.Ordinal))
                .Element(W + "rPr") ?? throw new InvalidDataException();
            properties.Element(W + "rFonts")?.Attribute(W + "eastAsia")?.Remove();
            properties.AddFirst(new XElement(W + "rStyle", new XAttribute(W + "val", "ScriptControl")));
        });
        Change(output, "word/styles.xml", xml => xml.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", "ScriptControl"),
            new XElement(W + "name", new XAttribute(W + "val", "Script control")), new XElement(W + "rPr", new XElement(W + "rFonts", new XAttribute(W + "eastAsia", "Arial"))))));
        NativeDocumentMutation.Redirect(output, "styles.xml", "active-styles.xml", "styles");
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "script-fonts")));
        Change(output, "word/active-styles.xml", xml => xml.Descendants(W + "style").Single(style => (string?)style.Attribute(W + "styleId") == "ScriptControl").Descendants(W + "rFonts").Single().SetAttributeValue(W + "eastAsia", "Papyrus"));
        await Inspect(output.ToArray(), path => Assert.NotEmpty(ContentExpectations.CheckNative(path, Expectations, "script-fonts")));
    }

    [Fact]
    public async Task AllScriptSlotsUseTheSameAliasPathInHeadersNotesAndTableDefaults()
    {
        using var input = TextDocumentConversionTests.Package("""
            <text:p text:style-name="P">body<text:note text:id="note" text:note-class="footnote"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name="P">note</text:p></text:note-body></text:note></text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table>
            """, "", """
            <office:font-face-decls>
              <style:font-face style:name="Latin" svg:font-family="Arial"/><style:font-face style:name="Asian" svg:font-family="'Courier New'"/><style:font-face style:name="Complex" svg:font-family="'Times New Roman'"/>
            </office:font-face-decls>
            <office:styles>
              <style:style style:name="P" style:family="paragraph" style:master-page-name="Page"><style:text-properties style:font-name="Latin" style:font-name-asian="Asian" style:font-name-complex="Complex"/></style:style>
              <style:default-style style:family="table-cell"><style:text-properties style:font-name="Latin" style:font-name-asian="Asian" style:font-name-complex="Complex"/></style:default-style>
            </office:styles>
            <office:automatic-styles><style:page-layout style:name="Layout"/><style:style style:name="H" style:family="paragraph"><style:text-properties style:font-name="Latin" style:font-name-asian="Asian" style:font-name-complex="Complex"/></style:style></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Page" style:page-layout-name="Layout"><style:header><text:p text:style-name="H">header</text:p></style:header></style:master-page></office:master-styles>
            """);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var (part, text) in new[] { ("word/document.xml", "body"), ("word/document.xml", "cell"), ("word/footnotes.xml", "note"), ("word/header1.xml", "header") })
        {
            var fonts = Read(zip, part).Descendants(W + "r").Single(run => TextDocumentConversionTests.Text(run) == text).Element(W + "rPr")?.Element(W + "rFonts");
            Assert.Equal("Arial", (string?)fonts?.Attribute(W + "ascii"));
            Assert.Equal("Courier New", (string?)fonts?.Attribute(W + "eastAsia"));
            Assert.Equal("Times New Roman", (string?)fonts?.Attribute(W + "cs"));
        }
    }

    [Fact]
    public async Task AListsLegacyLatinAliasCombinesWithIndependentScriptAliases()
    {
        using var input = TextDocumentConversionTests.Package("<text:list text:style-name=\"L\"><text:list-item><text:p>item</text:p></text:list-item></text:list>", """
            <text:list-style style:name="L"><text:list-level-style-number text:level="1" style:num-format="1"><style:list-level-properties style:font-name="Latin"/><style:text-properties style:font-name-asian="Asian" style:font-name-complex="Complex"/></text:list-level-style-number></text:list-style>
            """, "<office:font-face-decls>" + Face("Latin", "Arial") + Face("Asian", "Courier New") + Face("Complex", "Times New Roman") + "</office:font-face-decls>");
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var id = (string?)Read(zip, "word/document.xml").Descendants(W + "numId").Single().Attribute(W + "val");
        var numbering = Read(zip, "word/numbering.xml");
        var instance = numbering.Descendants(W + "num").Single(node => (string?)node.Attribute(W + "numId") == id);
        var patternId = (string?)instance.Element(W + "abstractNumId")?.Attribute(W + "val");
        var level = instance.Elements(W + "lvlOverride").SingleOrDefault(node => (string?)node.Attribute(W + "ilvl") == "0")?.Element(W + "lvl")
            ?? numbering.Descendants(W + "abstractNum").Single(node => (string?)node.Attribute(W + "abstractNumId") == patternId).Elements(W + "lvl").Single(node => (string?)node.Attribute(W + "ilvl") == "0");
        var fonts = level.Element(W + "rPr")?.Element(W + "rFonts") ?? throw new InvalidDataException();
        Assert.Equal("Arial", (string?)fonts.Attribute(W + "ascii"));
        Assert.Equal("Courier New", (string?)fonts.Attribute(W + "eastAsia"));
        Assert.Equal("Times New Roman", (string?)fonts.Attribute(W + "cs"));
    }

    [Fact]
    public async Task ATemporalFieldPatchDoesNotResetTheParagraphsScriptFonts()
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">before<text:date style:data-style-name=\"Date\">cache</text:date>after</text:p>",
            "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties fo:font-family=\"Arial\" style:font-family-asian=\"'Courier New'\" style:font-family-complex=\"'Times New Roman'\"/></style:style>"
            + "<number:date-style xmlns:number=\"urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0\" style:name=\"Date\" number:language=\"fr\"><number:year/></number:date-style>", "");
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        using var zip = new ZipArchive(new MemoryStream(output));
        var runs = Read(zip, "word/document.xml").Descendants(W + "r").Where(run => run.Element(W + "t") is not null).ToArray();
        Assert.Equal(new[] { "before", "cache", "after" }, runs.Select(TextDocumentConversionTests.Text));
        Assert.All(runs, run =>
        {
            Assert.Equal("Arial", (string?)run.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii"));
            Assert.Equal("Courier New", (string?)run.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "eastAsia"));
            Assert.Equal("Times New Roman", (string?)run.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "cs"));
        });
    }

    [Theory]
    [InlineData("font-name-asian", "")]
    [InlineData("font-name-complex", "Missing")]
    [InlineData("font-family-asian", "")]
    [InlineData("font-family-complex", "   ")]
    [InlineData("font-family-asian", "'unclosed")]
    [InlineData("font-family-complex", "'Arial' trailing")]
    public async Task MissingAliasesAndMalformedFamiliesFailUnderBothPolicies(string property, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package(property, value, "");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Theory]
    [InlineData("asian", "eastAsia")]
    [InlineData("complex", "cs")]
    public async Task AFontFallbackListRequiresExplicitLossAndRetainsItsFirstFamily(string script, string attribute)
    {
        using var input = Package("font-family-" + script, "'Arial', 'Courier New'", "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("font fallback list", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal("Arial", Selected(output, "keep", attribute));
    }

    [Fact]
    public async Task OutstandingScriptFontWritesRemainOwnedThroughCancellationAndPermitReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("script-fonts.odt.xml");
        using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/styles.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var held = budget.Current; Assert.True(held > 0); cancellation.Cancel();
            Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current);
        }
        finally
        {
            output.Release.TrySetResult();
            try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        input.Position = 0; using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public async Task AdmissionAndCancellationAcrossAllScriptSlotsRefundTheBorrowedRoot()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("script-fonts.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static string ParagraphStyle(string attributes) => "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties style:" + attributes + "/></style:style>";
    private static string Face(string name, string family) => "<style:font-face style:name=\"" + name + "\" svg:font-family=\"'" + family + "'\"/>";
    private static MemoryStream Package(string property, string value, string faces) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", ParagraphStyle(property + "=\"" + value + "\""), faces.Length == 0 ? "" : "<office:font-face-decls>" + faces + "</office:font-face-decls>");
    private static string? Selected(byte[] output, string text, string attribute)
    {
        using var zip = new ZipArchive(new MemoryStream(output));
        var run = Read(zip, "word/document.xml").Descendants(W + "r").Single(run => TextDocumentConversionTests.Text(run) == text);
        return (string?)run.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + attribute);
    }
    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); }
        finally { Assert.Equal(0, budget.Current); }
    }
    private static MemoryStream Copy(byte[] bytes) { var output = new MemoryStream(); output.Write(bytes); output.Position = 0; return output; }
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static void Change(MemoryStream input, string part, Action<XDocument> change)
    { using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true)) { var xml = Read(zip, part); change(xml); Write(zip, part, xml); } input.Position = 0; }

    private static async Task Inspect(byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
}
