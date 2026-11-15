using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ComplexFormattingTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/complex-formatting-expectations.json");

    [Fact]
    public async Task IndependentLatinAndComplexFormattingInheritsAndRestoresAcrossNestedSpans()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("complex-formatting.odt.xml");
        await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "complex-formatting")));
    }

    [Fact]
    public async Task NumericNormalAndBoldWeightsAndXmlTokenWhitespaceHaveIdenticalOutput()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("complex-formatting.odt.xml");
        using var input = Copy(fixture.Input);
        foreach (var part in new[] { "content.xml", "styles.xml" })
        {
            Change(input, part, xml =>
            {
                foreach (var attribute in xml.Descendants(Style + "text-properties").Attributes())
                {
                    if (attribute.Name.LocalName.StartsWith("font-weight", StringComparison.Ordinal)) { attribute.Value = attribute.Value == "bold" ? " \t700\n" : " 400 "; }
                    if (attribute.Name.LocalName.StartsWith("font-style", StringComparison.Ordinal)) { attribute.Value = " \t" + attribute.Value + "\n "; }
                }
                xml.Root?.SetAttributeValue(XNamespace.Xmlns + "format", Style.NamespaceName); xml.Root?.Attribute(XNamespace.Xmlns + "style")?.Remove();
            });
        }
        Assert.Equal(fixture.Output, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Theory]
    [InlineData("fo:font-weight")]
    [InlineData("style:font-weight-complex")]
    public async Task NumericWeightTokensMapLikeTheirNamedAliases(string property)
    {
        foreach (var (name, number) in new[] { ("normal", "400"), ("bold", "700") })
        {
            using var named = Package(property + "=\"" + name + "\"");
            using var numeric = Package(property + "=\"" + number + "\"");
            Assert.Equal(await TextDocumentConversionTests.ConvertBytes(named), await TextDocumentConversionTests.ConvertBytes(numeric));
        }
    }

    [Theory]
    [InlineData("18pt")]
    [InlineData(".25in")]
    [InlineData("0.635cm")]
    [InlineData("6.35mm")]
    [InlineData("1.5pc")]
    public async Task PhysicalUnitsUseTheSameHalfPointMappingForComplexText(string size)
    {
        using var input = Package("style:font-size-complex=\"" + size + "\"");
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        Assert.Equal("36", Property(output, "keep", "szCs"));
    }

    [Theory]
    [InlineData("fo:font-weight", "bolder")]
    [InlineData("style:font-weight-complex", "heavy")]
    [InlineData("style:font-weight-complex", "650")]
    [InlineData("fo:font-style", "ITALIC")]
    [InlineData("style:font-style-complex", "slanted")]
    [InlineData("style:font-size-complex", "-1pt")]
    [InlineData("style:font-size-complex", "NaNpt")]
    [InlineData("style:font-size-complex", "12%%")]
    [InlineData("fo:font-size", "x%")]
    public async Task InvalidFontDomainsFailUnderBothPolicies(string name, string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package(name + "=\"" + value + "\"");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Theory]
    [InlineData("fo:font-size", "1%")]
    [InlineData("style:font-size-complex", "1%")]
    [InlineData("style:font-style-complex", "oblique")]
    [InlineData("style:font-weight-complex", "500")]
    public async Task ValidUnmappedPercentagesAndFontFacesRequireDiagnosedLoss(string name, string value)
    {
        using var input = Package(name + "=\"" + value + "\"");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        Assert.Equal("keep", TextDocumentConversionTests.Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        Assert.Empty(Read(zip, "word/document.xml").Descendants(W + "szCs"));
    }

    [Theory]
    [InlineData("0.5pt")]
    [InlineData("1638.5pt")]
    public async Task SizesOutsideTheNativeProfileAreNeverClamped(string value)
    {
        using var input = Package("style:font-size-complex=\"" + value + "\"");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Single(sink.Diagnostics); Assert.Null(Property(output, "keep", "szCs"));
    }

    [Fact]
    public async Task NativeIntegerOverflowIsAFormatLimitUnderBothPolicies()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package("style:font-size-complex=\"3000000000pt\"");
            var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        }
    }

    [Fact]
    public async Task FractionalSizesRoundToTheNearestNativeHalfPoint()
    {
        using var input = Package("style:font-size-complex=\"13.25pt\"");
        Assert.Equal("27", Property(await TextDocumentConversionTests.ConvertBytes(input), "keep", "szCs"));
    }

    [Theory]
    [InlineData("szCs", "38", "complexSize")]
    [InlineData("bCs", "0", "complexBold")]
    [InlineData("iCs", "0", "complexItalic")]
    [InlineData("sz", "22", "size")]
    [InlineData("b", "1", "bold")]
    [InlineData("i", "1", "italic")]
    public async Task SchemaValidMutationsFailTheIndependentFormattingIntent(string name, string value, string property)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("complex-formatting.odt.xml");
        using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml => Run(xml, "Base العربية.").Element(W + "rPr")?.Element(W + name)?.SetAttributeValue(W + "val", value));
        await Inspect(output.ToArray(), path => Assert.Contains("Run formatting differs: " + property, ContentExpectations.CheckNative(path, Expectations, "complex-formatting")));
    }

    [Fact]
    public async Task EquivalentNativeBooleanAndIntegerSpellingsKeepTheirResolvedMeaning()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("complex-formatting.odt.xml");
        using var output = Copy(fixture.Output);
        foreach (var part in new[] { "word/document.xml", "word/styles.xml" })
        {
            Change(output, part, xml =>
            {
                foreach (var element in xml.Descendants().Where(node => node.Name == W + "bCs" || node.Name == W + "iCs"))
                { element.SetAttributeValue(W + "val", (string?)element.Attribute(W + "val") == "1" ? "on" : "off"); }
                foreach (var element in xml.Descendants(W + "szCs")) { element.SetAttributeValue(W + "val", "0" + (string?)element.Attribute(W + "val")); }
            });
        }
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "complex-formatting")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormattingIntentFollowsTheLiveMainPartWithTheCanonicalPartLeftIntact(bool mutate)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("complex-formatting.odt.xml");
        using var output = Copy(fixture.Output);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var live = Read(zip, "word/document.xml");
            if (mutate) { Run(live, "Base العربية.").Element(W + "rPr")?.Element(W + "szCs")?.SetAttributeValue(W + "val", "38"); }
            Write(zip, "word/active.xml", live); Write(zip, "word/_rels/active.xml.rels", Read(zip, "word/_rels/document.xml.rels"));
            AddType(zip, "/word/document.xml", "/word/active.xml");
        }
        Change(output, "_rels/.rels", xml => xml.Descendants().Single(node => ((string?)node.Attribute("Type"))?.EndsWith("/officeDocument", StringComparison.Ordinal) == true).SetAttributeValue("Target", "word/active.xml"));
        await Inspect(output.ToArray(), path =>
        {
            var errors = ContentExpectations.CheckNative(path, Expectations, "complex-formatting");
            if (mutate) { Assert.Contains("Run formatting differs: complexSize", errors); } else { Assert.Empty(errors); }
        });
    }

    [Fact]
    public async Task ComplexSizeInheritanceUsesTheLiveCharacterStyleBeforeTheParagraph()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("complex-formatting.odt.xml");
        using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml =>
        {
            var properties = Run(xml, "Size العربية.").Element(W + "rPr") ?? throw new InvalidDataException();
            properties.Element(W + "szCs")?.Remove(); properties.AddFirst(new XElement(W + "rStyle", new XAttribute(W + "val", "Metric")));
        });
        Change(output, "word/styles.xml", xml => xml.Root?.Add(new XElement(W + "style", new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", "Metric"),
            new XElement(W + "name", new XAttribute(W + "val", "Metric")), new XElement(W + "rPr", new XElement(W + "szCs", new XAttribute(W + "val", "27"))))));
        RelocateStyles(output);
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "complex-formatting")));
        Change(output, "word/active-styles.xml", xml => xml.Descendants(W + "style").Single(node => (string?)node.Attribute(W + "styleId") == "Metric").Descendants(W + "szCs").Single().SetAttributeValue(W + "val", "28"));
        await Inspect(output.ToArray(), path => Assert.Contains("Run formatting differs: complexSize", ContentExpectations.CheckNative(path, Expectations, "complex-formatting")));
    }

    [Fact]
    public async Task DirectNormalResetsOverrideTheComplexScriptToggleChain()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("complex-formatting.odt.xml");
        using var output = Copy(fixture.Output);
        Change(output, "word/styles.xml", xml =>
        {
            foreach (var id in new[] { "Parent", "Child" })
            {
                var style = new XElement(W + "style", new XAttribute(W + "type", "character"), new XAttribute(W + "styleId", id), new XElement(W + "name", new XAttribute(W + "val", id)));
                if (id == "Child") { style.Add(new XElement(W + "basedOn", new XAttribute(W + "val", "Parent"))); }
                style.Add(new XElement(W + "rPr", new XElement(W + "bCs"), new XElement(W + "iCs"))); xml.Root?.Add(style);
            }
        });
        Change(output, "word/document.xml", xml => Run(xml, "reset العربية").Element(W + "rPr")?.Element(W + "rStyle")?.SetAttributeValue(W + "val", "Child"));
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "complex-formatting")));
        foreach (var (name, property) in new[] { ("bCs", "complexBold"), ("iCs", "complexItalic") })
        {
            using var mutated = Copy(output.ToArray());
            Change(mutated, "word/document.xml", xml => Run(xml, "reset العربية").Element(W + "rPr")?.Element(W + name)?.Remove());
            await Inspect(mutated.ToArray(), path => Assert.Contains("Run formatting differs: " + property, ContentExpectations.CheckNative(path, Expectations, "complex-formatting")));
        }
    }

    [Fact]
    public async Task StoriesCellsNotesNumberingAndFieldCachesShareTheFormattingPath()
    {
        using var input = TextDocumentConversionTests.Package("""
            <text:p text:style-name="P">body<text:date style:data-style-name="Date">cache</text:date><text:note text:id="note" text:note-class="footnote"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name="P">note</text:p></text:note-body></text:note></text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table>
            <text:list text:style-name="L"><text:list-item><text:p>item</text:p></text:list-item></text:list>
            """, """
            <text:list-style style:name="L"><text:list-level-style-number text:level="1" style:num-format="1"><style:text-properties style:font-size-complex="17pt" style:font-weight-complex="bold" style:font-style-complex="italic"/></text:list-level-style-number></text:list-style>
            <number:date-style xmlns:number="urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0" style:name="Date" number:language="fr"><number:year/></number:date-style>
            """, """
            <office:styles>
              <style:style style:name="P" style:family="paragraph" style:master-page-name="Page"><style:text-properties style:font-size-complex="16pt" style:font-weight-complex="bold" style:font-style-complex="normal"/></style:style>
              <style:default-style style:family="table-cell"><style:text-properties style:font-size-complex="13pt" style:font-weight-complex="normal" style:font-style-complex="italic"/></style:default-style>
            </office:styles>
            <office:automatic-styles><style:page-layout style:name="Layout"/><style:style style:name="H" style:family="paragraph"><style:text-properties style:font-size-complex="9pt" style:font-weight-complex="normal" style:font-style-complex="italic"/></style:style></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Page" style:page-layout-name="Layout"><style:header><text:p text:style-name="H">header</text:p></style:header></style:master-page></office:master-styles>
            """);
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var (part, text, size, bold, italic) in new[] { ("word/document.xml", "body", "32", "1", "0"), ("word/document.xml", "cache", "32", "1", "0"), ("word/document.xml", "cell", "26", "0", "1"), ("word/footnotes.xml", "note", "32", "1", "0"), ("word/header1.xml", "header", "18", "0", "1") })
        {
            var properties = Run(Read(zip, part), text).Element(W + "rPr");
            Assert.Equal(size, (string?)properties?.Element(W + "szCs")?.Attribute(W + "val"));
            Assert.Equal(bold, (string?)properties?.Element(W + "bCs")?.Attribute(W + "val"));
            Assert.Equal(italic, (string?)properties?.Element(W + "iCs")?.Attribute(W + "val"));
        }
        var id = (string?)Read(zip, "word/document.xml").Descendants(W + "numId").Single().Attribute(W + "val");
        var numbering = Read(zip, "word/numbering.xml"); var instance = numbering.Descendants(W + "num").Single(node => (string?)node.Attribute(W + "numId") == id);
        var pattern = (string?)instance.Element(W + "abstractNumId")?.Attribute(W + "val");
        var label = numbering.Descendants(W + "abstractNum").Single(node => (string?)node.Attribute(W + "abstractNumId") == pattern).Elements(W + "lvl").Single(node => (string?)node.Attribute(W + "ilvl") == "0").Element(W + "rPr");
        Assert.Equal("34", (string?)label?.Element(W + "szCs")?.Attribute(W + "val")); Assert.Equal("1", (string?)label?.Element(W + "bCs")?.Attribute(W + "val")); Assert.Equal("1", (string?)label?.Element(W + "iCs")?.Attribute(W + "val"));
    }

    [Fact]
    public async Task OutstandingFormattingWritesRetainTheirOwnersThroughCancellationAndReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("complex-formatting.odt.xml");
        using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/styles.xml");
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0);
            cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current);
        }
        finally
        {
            output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
        input.Position = 0; using var replay = new MemoryStream();
        await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public async Task AdmissionAndCancellationAcrossFormattingReadsAndWritesRefundTheBorrowedRoot()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("complex-formatting.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static MemoryStream Package(string attributes) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "", "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties " + attributes + "/></style:style></office:styles>");
    private static XElement Run(XDocument xml, string text) => xml.Descendants(W + "r").Single(run => TextDocumentConversionTests.Text(run) == text);
    private static string? Property(byte[] output, string text, string name)
    { using var zip = new ZipArchive(new MemoryStream(output)); return (string?)Run(Read(zip, "word/document.xml"), text).Element(W + "rPr")?.Element(W + name)?.Attribute(W + "val"); }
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
    private static void AddType(ZipArchive zip, string original, string active)
    {
        var types = Read(zip, "[Content_Types].xml"); var type = new XElement(types.Root?.Elements().Single(node => (string?)node.Attribute("PartName") == original) ?? throw new InvalidDataException());
        type.SetAttributeValue("PartName", active); types.Root?.Add(type); Write(zip, "[Content_Types].xml", types);
    }
    private static void RelocateStyles(MemoryStream output)
    {
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true)) { Write(zip, "word/active-styles.xml", Read(zip, "word/styles.xml")); AddType(zip, "/word/styles.xml", "/word/active-styles.xml"); }
        Change(output, "word/_rels/document.xml.rels", xml => xml.Descendants().Single(node => ((string?)node.Attribute("Type"))?.EndsWith("/styles", StringComparison.Ordinal) == true).SetAttributeValue("Target", "active-styles.xml"));
    }
    private static async Task Inspect(byte[] bytes, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx");
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
}
