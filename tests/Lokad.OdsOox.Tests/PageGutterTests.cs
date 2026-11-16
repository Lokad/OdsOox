using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PageGutterFixture() : SemanticFeatureFixture("page-gutters.odt.xml", "features/page-gutters-expectations.json", ["geometry", "content"]) { }

public sealed class PageGutterTests(PageGutterFixture fixture) : IClassFixture<PageGutterFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("width")] [InlineData("missing")] [InlineData("margin")]
    [InlineData("width-lost-same-body")] [InlineData("right")] [InlineData("top")] [InlineData("columns")]
    [InlineData("count")] [InlineData("missing-count")]
    public Task SchemaValidGutterLossFailsIndependentlyOfText(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml"); var section = document.Descendants(W + "sectPr").First();
            var margins = section.Element(W + "pgMar") ?? throw new InvalidDataException();
            switch (mutation)
            {
                case "width": margins.SetAttributeValue(W + "gutter", "180"); break;
                case "missing": margins.Attribute(W + "gutter")?.Remove(); break;
                case "margin": margins.SetAttributeValue(W + "left", "1800"); break;
                case "width-lost-same-body": margins.SetAttributeValue(W + "left", "1800"); margins.SetAttributeValue(W + "gutter", "0"); break;
                case "right": section.Add(new XElement(W + "rtlGutter")); break;
                case "columns": section.Element(W + "cols")?.Elements(W + "col").First().SetAttributeValue(W + "w", "3360"); break;
                case "count": section.Element(W + "cols")?.SetAttributeValue(W + "num", "1"); break;
                case "missing-count": section.Element(W + "cols")?.Attribute(W + "num")?.Remove(); break;
                case "top":
                    var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml"); settings.Descendants(W + "gutterAtTop").Single().SetAttributeValue(W + "val", "true"); Write(zip, "word/settings.xml", settings); break;
            }
            Write(zip, "word/document.xml", document);
        }
        var validation = TargetValidation.Validate(path); Assert.True(validation.Count == 0, string.Join("\n", validation));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "geometry")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        if (mutation is "count" or "missing-count") { Assert.Equal(2, DocumentSections.Read(path)[0].ColumnCount); }
    });

    [Fact]
    public Task ChangedTextFailsWithoutChangingGutterGeometry() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml"); document.Descendants(W + "t").First().Value = "Changed body"; Write(zip, "word/document.xml", document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task LiveMainAndSettingsBindingsControlGeometryWithCanonicalPartsIntact() => fixture.WithCopyAsync((path, expected) =>
    {
        var bytes = fixture.CopyOutput(); using var stream = new MemoryStream(bytes.Length * 2); stream.Write(bytes);
        NativeDocumentMutation.Redirect(stream, "settings.xml", "live-settings.xml", "settings");
        NativeDocumentMutation.Redirect(stream, "document.xml", "live-document.xml", "officeDocument"); File.WriteAllBytes(path, stream.ToArray());
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var settings = TextDocumentConversionTests.Read(zip, "word/live-settings.xml"); settings.Descendants(W + "gutterAtTop").Single().SetAttributeValue(W + "val", "1"); Write(zip, "word/live-settings.xml", settings);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "geometry")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task ExplicitDefaultFlagsAndEquivalentNativeTwipSpellingRetainGeometry() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            foreach (var section in document.Descendants(W + "sectPr")) { section.Add(new XElement(W + "rtlGutter", new XAttribute(W + "val", "off"))); }
            document.Descendants(W + "pgMar").First().SetAttributeValue(W + "gutter", "0360"); Write(zip, "word/document.xml", document);
            var settings = TextDocumentConversionTests.Read(zip, "word/settings.xml"); settings.Descendants(W + "gutterAtTop").Single().SetAttributeValue(W + "val", "off"); Write(zip, "word/settings.xml", settings);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
    });

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class PageGutterConversionTests
{
    [Theory]
    [InlineData("style:margin-gutter=\"18pt\"", null, "left", 360)]
    [InlineData("g:margin-gutter=\"9pt\"", false, "left", 180)]
    [InlineData("style:margin-gutter=\"18pt\"", true, "top", 360)]
    [InlineData("g:margin-gutter=\"18pt\"", true, "top", 360)]
    [InlineData("style:margin-gutter=\"0pt\"", false, "left", 0)]
    [InlineData("style:margin-gutter=\"72pt\"", false, "left", 1440)]
    [InlineData("style:margin-gutter=\"0.025pt\"", false, "left", 1)]
    public async Task GuttersStayInsideTheirPhysicalSourceMargins(string attributes, bool? top, string edge, int width)
    {
        using var input = Source(attributes, top);
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => Check(path, edge, width));
    }

    [Fact]
    public async Task DefaultsMasterChangesAndZeroResetsMeetIndependentIntent()
    {
        var source = await FeatureFixtureSource.CreateAsync("page-gutters.odt.xml");
        await DocumentOutputAssertions.Inspect(source.Output, path =>
        {
            var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/page-gutters-expectations.json");
            Assert.Empty(ContentExpectations.Check(path, expected, "geometry")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        });
    }

    [Fact]
    public async Task EquivalentStandardAndLegacyUnitsAreIndependentOfAttributeOrder()
    {
        using var a = Source("style:margin-gutter=\"0.25in\" g:margin-gutter=\"18pt\"", false);
        using var b = Source("g:margin-gutter=\"0.635cm\" style:margin-gutter=\"18pt\"", false);
        using var c = Source("style:margin-gutter=\"18pt\"", false);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(c), await TextDocumentConversionTests.ConvertBytes(a));
        c.Position = 0; Assert.Equal(await TextDocumentConversionTests.ConvertBytes(c), await TextDocumentConversionTests.ConvertBytes(b));
    }

    [Fact]
    public async Task WritingModeSelectsItsBindingEdgeRegardlessOfAttributeOrder()
    {
        using var a = Source("style:margin-gutter=\"18pt\" style:writing-mode=\"rl-tb\"", false);
        using var b = Source("style:writing-mode=\"rl-tb\" style:margin-gutter=\"18pt\"", false);
        var output = await DocumentInsertionBoundaryTests.Convert(a, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink());
        Assert.Equal(output, await DocumentInsertionBoundaryTests.Convert(b, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        await DocumentOutputAssertions.Inspect(output, path => Check(path, "right", 360));
    }

    [Theory]
    [InlineData("", "right", 360)]
    [InlineData("style:writing-mode=\"lr-tb\"", "left", 360)]
    [InlineData("style:margin-gutter=\"0pt\"", "right", 0)]
    public async Task PageDefaultsInheritWidthAndDirectionWithIndependentResets(string attributes, string edge, int width)
    {
        using var input = Source(attributes, false);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "styles.xml");
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0", style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            xml.Root?.AddFirst(new XElement(office + "styles", new XElement(style + "default-page-layout", new XElement(style + "page-layout-properties", new XAttribute(style + "margin-gutter", "18pt"), new XAttribute(style + "writing-mode", "rl-tb")))));
            zip.GetEntry("styles.xml")?.Delete(); using var output = zip.CreateEntry("styles.xml").Open(); xml.Save(output);
        }
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var converted = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics);
        await DocumentOutputAssertions.Inspect(converted, path => Check(path, edge, width));
    }

    [Theory]
    [InlineData("headers.odt.xml", false)] [InlineData("headers.odt.xml", true)]
    [InlineData("notes.odt.xml", false)] [InlineData("notes.odt.xml", true)]
    [InlineData("variables.odt.xml", false)] [InlineData("variables.odt.xml", true)]
    public async Task HeadersNotesAndVariableSettingsKeepTheirIndependentContentIntent(string fixtureName, bool top)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(fixtureName); using var input = new MemoryStream(); input.Write(fixture.Input);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0", style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            var xml = zip.GetEntry("styles.xml") is null ? new XDocument(new XElement(office + "document-styles", new XAttribute(office + "version", "1.3"))) : TextDocumentConversionTests.Read(zip, "styles.xml");
            var layouts = xml.Descendants(style + "page-layout-properties").ToArray();
            if (layouts.Length == 0)
            {
                var styles = xml.Root?.Element(office + "styles");
                if (styles is null) { styles = new XElement(office + "styles"); xml.Root?.AddFirst(styles); }
                var properties = new XElement(style + "page-layout-properties"); styles.Add(new XElement(style + "default-page-layout", properties)); layouts = [properties];
            }
            foreach (var layout in layouts) { layout.SetAttributeValue(style + "margin-gutter", "18pt"); }
            zip.GetEntry("styles.xml")?.Delete(); using (var stream = zip.CreateEntry("styles.xml").Open()) { xml.Save(stream); }
            XNamespace manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            var inventory = TextDocumentConversionTests.Read(zip, "META-INF/manifest.xml");
            if (!inventory.Descendants(manifest + "file-entry").Any(n => (string?)n.Attribute(manifest + "full-path") == "styles.xml"))
            {
                inventory.Root?.Add(new XElement(manifest + "file-entry", new XAttribute(manifest + "full-path", "styles.xml"), new XAttribute(manifest + "media-type", "text/xml")));
                zip.GetEntry("META-INF/manifest.xml")?.Delete(); using var stream = zip.CreateEntry("META-INF/manifest.xml").Open(); inventory.Save(stream);
            }
        }
        DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"GutterAtTop\" c:type=\"boolean\">" + (top ? "true" : "false") + "</c:config-item></c:config-item-set>");
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(ContentExpectations.CheckNative(path, Path.Combine(AppContext.BaseDirectory, "fixtures/expectations.json"), fixtureName.Split('.')[0]));
            Assert.All(DocumentSections.Read(path), section => Assert.Equal(360, section.Gutter));
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ConflictingNamespaceValuesKeepAnOrderIndependentLossPolicy(bool reverse)
    {
        var attributes = "style:margin-gutter=\"9pt\" g:margin-gutter=\"18pt\"";
        if (reverse) { attributes = "g:margin-gutter=\"18pt\" style:margin-gutter=\"9pt\""; }
        using var input = Source(attributes, false);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("Conflicting", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        await DocumentOutputAssertions.Inspect(output, path => Check(path, "left", 180));
    }

    [Theory]
    [InlineData("-1pt")] [InlineData("")] [InlineData("NaNpt")] [InlineData("1e0pt")]
    public async Task InvalidWidthsFailBothPolicies(string value)
    {
        using var input = Source("style:margin-gutter=\"" + value + "\"", false);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        }
    }

    [Theory]
    [InlineData("1.1in")] [InlineData("23in")] [InlineData("999999999999999999999999999999999999pt")]
    public async Task UnrepresentableGuttersFailWithoutClampingOrChangingBodyGeometry(string value)
    {
        using var input = Source("style:margin-gutter=\"" + value + "\"", false);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        }
    }

    [Theory]
    [InlineData("g:rtl-gutter=\"True\"")] [InlineData("g:rtl-gutter=\"2\"")]
    public async Task ApiPropertyNamesDoNotBecomeInventedXmlMappings(string attributes)
    {
        using var input = Source("style:margin-gutter=\"18pt\" " + attributes, false);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics);
        await DocumentOutputAssertions.Inspect(output, path => Check(path, "left", 360));
    }

    [Fact]
    public async Task UnknownNamespaceAndRelativeLengthsRetainLossDiagnostics()
    {
        foreach (var attributes in new[] { "xmlns:other=\"urn:other\" other:margin-gutter=\"18pt\"", "style:margin-gutter=\"10%\"" })
        {
            using var input = Source(attributes, false);
            Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
            input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics);
            await DocumentOutputAssertions.Inspect(output, path => Check(path, "left", 0));
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AnUnqualifiedWritingModeKeepsItsDiagnosticWhileRetainingTheBindingEdge(bool top)
    {
        using var input = Source("style:margin-gutter=\"18pt\" style:writing-mode=\"rl-tb\"", top);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics);
        await DocumentOutputAssertions.Inspect(output, path => Check(path, top ? "top" : "right", 360));
    }

    [Fact]
    public async Task SourceAdmissionCancellationAndBudgetReuseCoverGutterSettingsAndSections()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("page-gutters.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    internal static MemoryStream Source(string attributes, bool? top)
    {
        var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"A\">Gutter body.</text:p>",
            "<style:style style:name=\"A\" style:family=\"paragraph\" style:master-page-name=\"A\"/>",
            "<office:automatic-styles><style:page-layout style:name=\"Page\"><style:page-layout-properties xmlns:g=\"urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0\" fo:page-width=\"8.5in\" fo:page-height=\"11in\" fo:margin=\"1in\" " + attributes + "/></style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name=\"A\" style:page-layout-name=\"Page\"/></office:master-styles>");
        if (top is { } atTop) { DocumentSettingsTests.AddSettings(input, "<c:config-item-set c:name=\"app:configuration-settings\"><c:config-item c:name=\"GutterAtTop\" c:type=\"boolean\">" + (atTop ? "true" : "false") + "</c:config-item></c:config-item-set>"); }
        return input;
    }

    internal static void Check(string path, string edge, int width)
    {
        var expected = JsonSerializer.SerializeToElement(new[] { new { width, edge, left = 1440, right = 1440, top = 1440, bottom = 1440 } });
        Assert.Empty(PageGutterExpectations.Check(path, expected));
    }
}
