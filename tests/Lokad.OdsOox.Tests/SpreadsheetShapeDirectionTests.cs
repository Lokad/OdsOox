using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ShapeDirectionFixture() : SemanticFeatureFixture("shape-direction.ods.xml", "features/shape-direction-expectations.json", ["geometry", "content"]);

public sealed class ShapeDirectionIntentTests(ShapeDirectionFixture fixture) : IClassFixture<ShapeDirectionFixture>
{
    private static readonly XNamespace X = SpreadsheetImageTests.D;
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Theory]
    [InlineData("orientation")] [InlineData("columns")] [InlineData("paragraph")]
    [InlineData("defaults")] [InlineData("alignment")] [InlineData("live-drawing")]
    public Task IndependentDirectionMutationsLeaveLabelsGeometryAndCellsIntact(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var name = mutation == "orientation" ? "tb-rl" : "rl-tb";
            var shape = xml.Descendants(X + "sp").Single(s => (string?)s.Element(X + "nvSpPr")?.Element(X + "cNvPr")?.Attribute("name") == name);
            var body = shape.Element(X + "txBody") ?? throw new InvalidDataException();
            if (mutation == "orientation") { body.Element(A + "bodyPr")?.SetAttributeValue("vert", "vert"); }
            else if (mutation == "columns") { body.Element(A + "bodyPr")?.SetAttributeValue("rtlCol", "0"); }
            else if (mutation == "defaults") { body.Element(A + "lstStyle")?.Element(A + "defPPr")?.SetAttributeValue("rtl", "0"); }
            else { body.Elements(A + "p").First().Element(A + "pPr")?.SetAttributeValue(mutation == "alignment" ? "algn" : "rtl", mutation == "alignment" ? "r" : "0"); }
            if (mutation == "live-drawing") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/active.xml", "drawing", xml); }
            else { Write(zip, xml); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        var doc = JsonNode.Parse(File.ReadAllBytes(expected)) ?? throw new InvalidDataException();
        var geometry = doc["spreadsheets"]?["geometry"] ?? throw new InvalidDataException();
        foreach (var node in geometry["shapes"]?.AsArray() ?? throw new InvalidDataException())
        {
            var shape = node?.AsObject() ?? throw new InvalidDataException();
            shape.Remove("orientation"); shape.Remove("rightToLeftColumns"); shape.Remove("defaultRightToLeft");
            foreach (var paragraph in shape["paragraphs"]?.AsArray() ?? throw new InvalidDataException())
            {
                var spec = paragraph?.AsObject() ?? throw new InvalidDataException(); spec.Remove("rightToLeft");
                if (mutation == "alignment" && shape["name"]?.GetValue<string>() == "rl-tb" && ReferenceEquals(paragraph, shape["paragraphs"]?[0])) { spec["alignment"] = "r"; }
            }
        }
        Assert.Empty(SpreadsheetShapes.Check(path, JsonSerializer.SerializeToElement(geometry)));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "geometry"));
    });

    [Fact]
    public Task NativeInitialLeftDirectionsAndBooleanSpellingsAreEquivalent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            foreach (var node in xml.Descendants(A + "bodyPr")) { if ((string?)node.Attribute("vert") == "horz") { node.Attribute("vert")?.Remove(); } }
            foreach (var attr in xml.Descendants().Attributes().Where(a => a.Name.LocalName is "rtl" or "rtlCol").ToArray())
            {
                var inheritedRight = (string?)attr.Parent?.Ancestors(X + "txBody").SingleOrDefault()?.Element(A + "lstStyle")?.Element(A + "defPPr")?.Attribute("rtl") is "1" or "true";
                if (attr.Value == "0" && (attr.Parent?.Name != A + "pPr" || !inheritedRight)) { attr.Remove(); }
                else { attr.Value = attr.Value == "0" ? "false" : "true"; }
            }
            Write(zip, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "geometry"));
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsResolvedStyleAndDrawingStorage()
    {
        var source = await FeatureFixtureSource.CreateAsync("shape-direction.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static void Write(ZipArchive zip, XDocument xml)
    { const string part = "xl/drawings/drawing1.xml"; zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class ShapeDirectionConversionTests
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;
    private const string Label = "אבג ABC 123 漢字";

    [Theory]
    [InlineData("lr-tb", "horz", false)] [InlineData("lr", "horz", false)]
    [InlineData("rl-tb", "horz", true)] [InlineData("rl", "horz", true)]
    [InlineData("tb-rl", "eaVert", false)] [InlineData("tb", "eaVert", false)]
    [InlineData("tb-lr", "mongolianVert", false)] [InlineData("sideways-rl", "vert", false)] [InlineData("sideways-lr", "vert270", false)]
    public async Task GraphicFlowAndParagraphBaseDirectionUseSeparateNativeProperties(string mode, string orientation, bool right)
    {
        using var source = Source(mode, "", Label); using var output = await SpreadsheetFormulaTests.Convert(source); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Equal(orientation, (string?)xml.Descendants(A + "bodyPr").Single().Attribute("vert"));
        Assert.Equal(right ? "1" : "0", (string?)xml.Descendants(A + "pPr").Single().Attribute("rtl"));
        Assert.Equal(right ? "r" : "l", (string?)xml.Descendants(A + "pPr").Single().Attribute("algn"));
        Assert.Equal(Label, string.Concat(xml.Descendants(A + "t").Select(t => t.Value)));
    }

    [Theory]
    [InlineData("")] [InlineData("RTL")] [InlineData("lr_tb")] [InlineData("\u00a0rl\u00a0")]
    public async Task InvalidKnownWritingModesFailBothPoliciesEvenWhenUnused(string mode)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = Source(mode, "", Label, false, "graphic-properties", ""); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("graphic-properties")] [InlineData("paragraph-properties")]
    public async Task DeclarationGroupsAndLexicalAliasesRetainNativeBytes(string group)
    {
        using var a = Source("rl-tb", "", Label); using var b = Source(" &#x9;rl&#xA; ", "", Label, true, group, "");
        using var x = await SpreadsheetFormulaTests.Convert(a); using var y = await SpreadsheetFormulaTests.Convert(b); Assert.Equal(x.ToArray(), y.ToArray());
    }

    [Theory]
    [InlineData("tb-rl")] [InlineData("sideways-lr")] [InlineData("rl-tb")]
    public async Task EmptyShapesRetainTextInsertionPolicyWithoutInventingLabelCharacters(string mode)
    {
        using var source = Source(mode, "", ""); using var output = await SpreadsheetFormulaTests.Convert(source); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Empty(xml.Descendants(A + "t")); Assert.Single(xml.Descendants(A + "bodyPr")); Assert.Single(xml.Descendants(A + "p"));
        Assert.Equal(mode == "rl-tb" ? "1" : "0", (string?)xml.Descendants(A + "defPPr").Single().Attribute("rtl"));
        Assert.Equal(mode == "rl-tb" ? "r" : "l", (string?)xml.Descendants(A + "defPPr").Single().Attribute("algn"));
    }

    [Theory]
    [InlineData("start", "r")] [InlineData("end", "l")] [InlineData("left", "l")] [InlineData("right", "r")]
    public async Task RelativeAlignmentUsesParagraphDirectionRatherThanShapeFlow(string alignment, string native)
    {
        var extra = "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties style:writing-mode=\"rl-tb\" fo:text-align=\"" + alignment + "\"/></style:style>";
        using var source = Source("lr-tb", extra, Label, true, "graphic-properties", "P"); using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Equal("0", (string?)xml.Descendants(A + "bodyPr").Single().Attribute("rtlCol"));
        Assert.Equal("1", (string?)xml.Descendants(A + "pPr").Single().Attribute("rtl")); Assert.Equal(native, (string?)xml.Descendants(A + "pPr").Single().Attribute("algn"));
    }

    [Theory]
    [InlineData("false")] [InlineData("0")]
    public async Task ExplicitLeftAndFixedModeResetInheritedRightAndAutomaticMode(string fixedMode)
    {
        var common = "<office:styles><style:default-style style:family=\"graphic\"><style:graphic-properties xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" draw:fill=\"none\" draw:stroke=\"none\"/></style:default-style><style:style style:name=\"Parent\" style:family=\"paragraph\"><style:paragraph-properties style:writing-mode=\"rl\" style:writing-mode-automatic=\"true\"/></style:style></office:styles>";
        var automatic = "<office:automatic-styles><style:style style:name=\"P\" style:family=\"paragraph\" style:parent-style-name=\"Parent\"><style:paragraph-properties style:writing-mode=\"lr\" style:writing-mode-automatic=\"" + fixedMode + "\"/></style:style></office:automatic-styles>";
        var shape = SpreadsheetShapeConversionTests.Rectangle(Label).Replace(" draw:style-name=\"G\"", " draw:text-style-name=\"P\"", StringComparison.Ordinal);
        using var source = SpreadsheetStyleTests.Package(common, automatic, "<table:table xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" table:name=\"Modes\"><table:shapes>" + shape + "</table:shapes><table:table-row/></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(source); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); Assert.Equal("0", (string?)xml.Descendants(A + "pPr").Single().Attribute("rtl")); Assert.Equal("0", (string?)xml.Descendants(A + "defPPr").Single().Attribute("rtl"));
    }

    [Theory]
    [InlineData("tb-lr", "mongolianVert")] [InlineData("sideways-rl", "vert")]
    public async Task UniformParagraphOnlyVerticalModesAndEmptyInsertionStylesHaveNativeBodies(string mode, string native)
    {
        foreach (var label in new[] { Label, "" })
        {
            var extra = "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties style:writing-mode=\"" + mode + "\"/></style:style>";
            var shape = SpreadsheetShapeConversionTests.Rectangle(label).Replace("draw:style-name=\"G\"", "draw:style-name=\"G\" draw:text-style-name=\"P\"", StringComparison.Ordinal);
            if (label.Length == 0) { shape = shape.Replace("<text:p></text:p>", "", StringComparison.Ordinal); }
            using var source = SpreadsheetShapeConversionTests.Source(shape, extra, false); using var output = await SpreadsheetFormulaTests.Convert(source); await SpreadsheetFormulaTests.Validate(output);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal(native, (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "bodyPr").Single().Attribute("vert"));
        }
    }

    [Fact]
    public async Task ConflictingGraphicDeclarationGroupsAreInvalidUnderBothPolicies()
    {
        var extra = "<style:paragraph-properties style:writing-mode=\"lr-tb\"/>";
        var style = "<style:style style:name=\"Unused\" style:family=\"graphic\"><style:graphic-properties style:writing-mode=\"rl-tb\"/>" + extra + "</style:style>";
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = SpreadsheetShapeConversionTests.Source(SpreadsheetShapeConversionTests.Rectangle(Label), style, false); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public async Task PageFlowUsesThePhysicalPageOrContainingCellIndependentlyOfWorksheetView(bool inCell, bool tableRight)
    {
        const string common = "<office:styles><style:style style:name=\"G\" style:family=\"graphic\"><style:graphic-properties xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" draw:fill=\"none\" draw:stroke=\"none\" style:writing-mode=\"page\"/></style:style></office:styles><office:automatic-styles><style:page-layout style:name=\"Page\"><style:page-layout-properties style:writing-mode=\"rl-tb\"/></style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name=\"Master\" style:page-layout-name=\"Page\"/></office:master-styles>";
        var automatic = "<office:automatic-styles><style:style style:name=\"T\" style:family=\"table\" style:master-page-name=\"Master\"><style:table-properties style:writing-mode=\"" + (tableRight ? "rl-tb" : "lr-tb") + "\"/></style:style></office:automatic-styles>";
        var shape = SpreadsheetShapeConversionTests.Rectangle(Label);
        var children = inCell ? "<table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:number-columns-repeated=\"2\"><text:p>keep " + shape + "</text:p></table:table-cell></table:table-row>" : "<table:shapes>" + shape + "</table:shapes><table:table-row/>";
        using var source = SpreadsheetStyleTests.Package(common, automatic, "<table:table xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" table:name=\"Shapes\" table:style-name=\"T\">" + children + "</table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(source); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml"); Assert.Equal(inCell ? 4 : 1, xml.Descendants(A + "bodyPr").Count());
        Assert.All(xml.Descendants(A + "bodyPr"), body => Assert.Equal(inCell ? "0" : "1", (string?)body.Attribute("rtlCol")));
        Assert.Equal(tableRight, (string?)SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "sheetView").Single().Attribute("rightToLeft") is "1" or "true");
    }

    [Theory]
    [InlineData("writing-mode-automatic", "true")] [InlineData("writing-mode", "lr-tb")]
    [InlineData("punctuation-wrap", "simple")]
    public async Task RecognizedParagraphPoliciesUsedOutsideShapesKeepTheirLossDiagnostic(string attribute, string value)
    {
        var common = "<office:styles><style:default-style style:family=\"paragraph\"><style:paragraph-properties style:" + attribute + "=\"" + value + "\"/></style:default-style></office:styles>";
        using var source = SpreadsheetStyleTests.Package(common, "", "<table:table table:name=\"Cells\"><table:table-row><table:table-cell office:value-type=\"string\"><text:p>keep</text:p></table:table-cell></table:table-row></table:table>");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent); source.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Contains("worksheet cell", Assert.Single(sink.Diagnostics).Message); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("yes")] [InlineData("")] [InlineData("\u00a0false\u00a0")]
    public async Task InvalidUnusedAutomaticDirectionSelectorsAreInvalidInput(string value)
    {
        var extra = "<style:style style:name=\"Unused\" style:family=\"paragraph\"><style:paragraph-properties style:writing-mode-automatic=\"" + value + "\"/></style:style>";
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var source = Source("lr-tb", extra, Label); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None)); Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        }
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, true)]
    public async Task ParagraphFamilyDefaultsFollowTheGraphicDeclarationChain(bool graphicDeclaration, bool paragraphRight)
    {
        const string defaults = "<style:default-style style:family=\"graphic\"><style:graphic-properties xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" draw:fill=\"none\" draw:stroke=\"none\" style:writing-mode=\"rl-tb\"/></style:default-style><style:default-style style:family=\"paragraph\"><style:paragraph-properties style:writing-mode=\"lr-tb\"/></style:default-style>";
        var graphic = "<style:style style:name=\"G\" style:family=\"graphic\"><style:graphic-properties" + (graphicDeclaration ? " style:writing-mode=\"rl-tb\"" : "") + "/></style:style>";
        using var source = SpreadsheetStyleTests.Package("<office:styles>" + defaults + graphic + "</office:styles>", "", "<table:table xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" table:name=\"Shapes\"><table:shapes>" + SpreadsheetShapeConversionTests.Rectangle(Label) + "</table:shapes><table:table-row/></table:table>");
        using var output = await SpreadsheetFormulaTests.Convert(source); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var xml = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        Assert.Equal("1", (string?)xml.Descendants(A + "bodyPr").Single().Attribute("rtlCol")); Assert.Equal(paragraphRight ? "1" : "0", (string?)xml.Descendants(A + "pPr").Single().Attribute("rtl"));
    }

    [Theory]
    [InlineData("note")] [InlineData("header")]
    public async Task AppliedDirectionInNotesAndPrintStoriesRetainsTextWithADiagnostic(string scope)
    {
        const string style = "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties style:writing-mode=\"rl-tb\"/></style:style>";
        var common = "<office:styles>" + style + "</office:styles>";
        var body = "<table:table table:name=\"Notes\"><table:table-row><table:table-cell>" + SpreadsheetCommentTests.Note("<text:p text:style-name=\"P\">keep</text:p>", "") + "</table:table-cell></table:table-row></table:table>";
        if (scope == "header")
        {
            common += "<office:automatic-styles><style:page-layout style:name=\"Page\"><style:page-layout-properties/><style:header-style><style:header-footer-properties svg:height=\"1cm\"/></style:header-style></style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name=\"Master\" style:page-layout-name=\"Page\"><style:header><text:p text:style-name=\"P\">keep</text:p></style:header></style:master-page></office:master-styles>";
            body = "<table:table table:name=\"Notes\"><table:table-row/></table:table>";
        }
        using var source = SpreadsheetStyleTests.Package(common, "", body); await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent); source.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
        output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Contains("keep", scope == "note" ? SpreadsheetCommentTests.Notes(zip).Root?.Value : SpreadsheetPrintTests.Sheet(zip).Element(SpreadsheetPrintTests.S + "headerFooter")?.Value);
    }

    [Fact]
    public async Task AShapeOnALaterSheetUsesItsOwnMasterPageDirection()
    {
        var source = await FeatureFixtureSource.CreateAsync("shape-direction.ods.xml"); using var input = new MemoryStream(); input.Write(source.Input);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            const string part = "content.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0", style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            var second = new XElement(xml.Descendants(table + "table").Single()); second.SetAttributeValue(table + "name", "Later"); second.SetAttributeValue(table + "style-name", "LaterTable");
            xml.Descendants(office + "spreadsheet").Single().Add(second);
            xml.Descendants(office + "automatic-styles").Single().Add(new XElement(style + "style", new XAttribute(style + "name", "LaterTable"), new XAttribute(style + "family", "table"), new XAttribute(style + "master-page-name", "LeftMaster")));
            zip.GetEntry(part)?.Delete(); using (var stream = zip.CreateEntry(part).Open()) { xml.Save(stream); }
            const string styles = "styles.xml"; var definitions = SpreadsheetConversionTests.ReadXml(zip, styles);
            definitions.Descendants(office + "automatic-styles").Single().Add(new XElement(style + "page-layout", new XAttribute(style + "name", "LeftPage"), new XElement(style + "page-layout-properties", new XAttribute(style + "writing-mode", "lr-tb"))));
            definitions.Descendants(office + "master-styles").Single().Add(new XElement(style + "master-page", new XAttribute(style + "name", "LeftMaster"), new XAttribute(style + "page-layout-name", "LeftPage")));
            zip.GetEntry(styles)?.Delete(); using (var stream = zip.CreateEntry(styles).Open()) { definitions.Save(stream); }
        }
        input.Position = 0; using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var package = new ZipArchive(output, ZipArchiveMode.Read, true);
        foreach (var (part, right) in new[] { ("xl/drawings/drawing1.xml", "1"), ("xl/drawings/drawing2.xml", "0") })
        {
            var shape = SpreadsheetConversionTests.ReadXml(package, part).Descendants(SpreadsheetImageTests.D + "sp").Single(s => (string?)s.Element(SpreadsheetImageTests.D + "nvSpPr")?.Element(SpreadsheetImageTests.D + "cNvPr")?.Attribute("name") == "page");
            Assert.Equal(right, (string?)shape.Descendants(A + "bodyPr").Single().Attribute("rtlCol"));
        }
    }

    [Theory]
    [InlineData("<style:paragraph-properties style:writing-mode=\"rl-tb\" style:writing-mode-automatic=\"true\"/>", "Automatic")]
    [InlineData("<style:paragraph-properties style:writing-mode=\"tb-lr\"/>", "Mixed")]
    public async Task UnrepresentableEditingOrMixedOrientationsRequireLossPermission(string properties, string message)
    {
        var paragraph = "<style:style style:name=\"P\" style:family=\"paragraph\">" + properties + "</style:style>";
        using var source = Source("tb-rl", paragraph, Label, true, "graphic-properties", "P"); await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent); source.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.Equal(0, budget.Current);
        Assert.Contains(sink.Diagnostics, d => d.Message.Contains(message, StringComparison.Ordinal)); output.Position = 0; using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(Label, string.Concat(SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "t").Select(t => t.Value)));
    }

    private static MemoryStream Source(string mode, string extra, string label) => Source(mode, extra, label, true, "graphic-properties", "");
    private static MemoryStream Source(string mode, string extra, string label, bool used, string group, string paragraph)
    {
        var style = "<style:style style:name=\"Mode\" style:family=\"graphic\" style:parent-style-name=\"G\"><style:" + group + " style:writing-mode=\"" + mode + "\"/></style:style>";
        var shape = SpreadsheetShapeConversionTests.Rectangle(label).Replace("style-name=\"G\"", "style-name=\"" + (used ? "Mode" : "G") + "\"", StringComparison.Ordinal);
        if (label.Length == 0) { shape = shape.Replace("<text:p></text:p>", "", StringComparison.Ordinal); }
        if (paragraph.Length != 0) { shape = shape.Replace("<text:p>", "<text:p text:style-name=\"" + paragraph + "\">", StringComparison.Ordinal); }
        return SpreadsheetShapeConversionTests.Source(shape, style + extra, false);
    }
}
