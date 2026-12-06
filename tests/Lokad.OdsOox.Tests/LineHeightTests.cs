using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class LineHeightTests
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/line-height-expectations.json");

    [Fact]
    public async Task DefaultsCommonParentsAutomaticOverridesAndNormalResetsMeetIndependentIntent()
    { var fixture = await FeatureFixtureSource.CreateAsync("line-height.odt.xml"); await Inspect(fixture.Output, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "line-height"))); }

    [Theory]
    [InlineData("normal", "auto", "240")]
    [InlineData("100%", "auto", "240")]
    [InlineData("115%", "auto", "276")]
    [InlineData("150%", "auto", "360")]
    [InlineData("115.25%", "auto", "277")]
    [InlineData("24pt", "exact", "480")]
    [InlineData("1in", "exact", "1440")]
    [InlineData("2.54cm", "exact", "1440")]
    [InlineData("25.4mm", "exact", "1440")]
    [InlineData("2pc", "exact", "480")]
    [InlineData("12.025pt", "exact", "241")]
    public async Task SourceModesAndUnitsMapWithoutConflatingRules(string value, string rule, string units)
    {
        using var input = Package("fo:line-height=\"" + value + "\""); var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { }); AssertNamedLineSpacing(output, rule, units, value != "normal");
    }

    [Theory]
    [InlineData("18pt", "360")]
    [InlineData("0.5in", "720")]
    [InlineData("12.025pt", "241")]
    public async Task MinimumHeightUsesPhysicalUnitsInsteadOfProportionalOrExactSpacing(string value, string units)
    {
        using var input = Package("style:line-height-at-least=\"" + value + "\""); var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { }); AssertNamedLineSpacing(output, "atLeast", units, true);
    }

    [Fact]
    public async Task MinimumHeightKeepsLocalAndIndirectFloorOwnership()
    {
        using var input = TextDocumentConversionTests.Package(
            """
            <text:p text:style-name="Floor">named</text:p>
            <text:p text:style-name="EqualLocal">equal local</text:p>
            <text:p text:style-name="HigherLocal">higher local</text:p>
            <text:p text:style-name="Child">indirect</text:p>
            """,
            """
            <style:style style:name="EqualLocal" style:family="paragraph" style:parent-style-name="Floor">
              <style:paragraph-properties style:line-height-at-least="24pt"/>
            </style:style>
            <style:style style:name="HigherLocal" style:family="paragraph" style:parent-style-name="Floor">
              <style:paragraph-properties style:line-height-at-least="30pt"/>
            </style:style>
            """,
            """
            <office:styles>
              <style:style style:name="Floor" style:family="paragraph">
                <style:paragraph-properties style:line-height-at-least="24pt"/>
              </style:style>
              <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Floor"/>
            </office:styles>
            """);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        var styles = Read(zip, "word/styles.xml");
        var named = FindStyle(styles, "Floor");
        Assert.Equal((string?)named.Attribute(W + "styleId"),
            (string?)paragraphs[0].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        var namedFloor = Assert.Single(named.Descendants(W + "spacing"));
        Assert.Equal("480", (string?)namedFloor.Attribute(W + "line"));
        Assert.Equal("atLeast", (string?)namedFloor.Attribute(W + "lineRule"));
        var local = paragraphs.Select(p => p.Element(W + "pPr")?.Element(W + "spacing")).ToArray();
        Assert.Equal([null, "480", "600", "480"], local.Select(s => (string?)s?.Attribute(W + "line")));
        Assert.Equal([null, "atLeast", "atLeast", "atLeast"], local.Select(s => (string?)s?.Attribute(W + "lineRule")));
    }

    [Fact]
    public async Task PlainNamedMinimumChildKeepsOneEditableEdgeOnlyInOrdinaryBody()
    {
        using var input = TextDocumentConversionTests.Package(
            """
            <text:p text:style-name="Child">inherits</text:p>
            <text:p text:style-name="Equal">authored equal floor</text:p>
            <text:p text:style-name="Grandchild">two named links</text:p>
            """, "",
            """
            <office:styles>
              <style:style style:name="Floor" style:family="paragraph">
                <style:paragraph-properties style:line-height-at-least="24pt"/>
              </style:style>
              <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Floor"/>
              <style:style style:name="Equal" style:family="paragraph" style:parent-style-name="Floor">
                <style:paragraph-properties style:line-height-at-least="24pt"/>
              </style:style>
              <style:style style:name="Grandchild" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties fo:margin-top="5pt"/>
              </style:style>
            </office:styles>
            <office:automatic-styles>
              <style:page-layout style:name="Layout">
                <style:page-layout-properties fo:page-width="8.5in" fo:page-height="11in"/>
              </style:page-layout>
            </office:automatic-styles>
            <office:master-styles>
              <style:master-page style:name="Page" style:page-layout-name="Layout">
                <style:header><text:p text:style-name="Child">header keeps its direct floor</text:p></style:header>
              </style:master-page>
            </office:master-styles>
            """);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var styles = Read(zip, "word/styles.xml");
        var parent = FindStyle(styles, "Floor");
        var child = FindStyle(styles, "Child");
        Assert.Equal((string?)parent.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Null(Spacing(child));
        AssertFloor(parent);
        AssertFloor(FindStyle(styles, "Equal"));
        AssertFloor(FindStyle(styles, "Grandchild"));

        var body = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal((string?)child.Attribute(W + "styleId"),
            (string?)body[0].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        Assert.Null(Spacing(body[0]));
        Assert.Null(Spacing(body[1]));
        AssertFloor(body[2]);
        var header = Assert.Single(Read(zip, "word/header1.xml").Descendants(W + "p"),
            paragraph => TextDocumentConversionTests.Text(paragraph) == "header keeps its direct floor");
        AssertFloor(header);

        static XElement? Spacing(XElement owner) => owner.Element(W + "pPr")?.Element(W + "spacing");
        static void AssertFloor(XElement owner)
        {
            var spacing = Spacing(owner);
            Assert.Equal("480", (string?)spacing?.Attribute(W + "line"));
            Assert.Equal("atLeast", (string?)spacing?.Attribute(W + "lineRule"));
        }
    }

    [Fact]
    public async Task PlainTwoHopMinimumUsesForwardStyleReferencesAndPreservesThreeHopFloor()
    {
        using var input = TextDocumentConversionTests.Package(
            """
            <text:p text:style-name="Leaf">two links</text:p>
            <text:p text:style-name="Deep">three links</text:p>
            <text:p text:style-name="Equal">authored equal floor</text:p>
            """, "",
            """
            <office:styles>
              <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Leaf"/>
              <style:style style:name="Leaf" style:family="paragraph" style:parent-style-name="Mid"/>
              <style:style style:name="Equal" style:family="paragraph" style:parent-style-name="Mid">
                <style:paragraph-properties style:line-height-at-least="24pt"/>
              </style:style>
              <style:style style:name="Mid" style:family="paragraph" style:parent-style-name="Root"/>
              <style:style style:name="Root" style:family="paragraph">
                <style:paragraph-properties style:line-height-at-least="24pt"/>
              </style:style>
            </office:styles>
            <office:automatic-styles>
              <style:page-layout style:name="Layout">
                <style:page-layout-properties fo:page-width="8.5in" fo:page-height="11in"/>
              </style:page-layout>
            </office:automatic-styles>
            <office:master-styles>
              <style:master-page style:name="Page" style:page-layout-name="Layout"/>
            </office:master-styles>
            """);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var styles = Read(zip, "word/styles.xml");
        var root = FindStyle(styles, "Root");
        var mid = FindStyle(styles, "Mid");
        var leaf = FindStyle(styles, "Leaf");
        var deep = FindStyle(styles, "Deep");
        var equal = FindStyle(styles, "Equal");
        AssertLink(mid, root);
        AssertLink(leaf, mid);
        AssertLink(deep, leaf);
        AssertLink(equal, mid);
        Assert.Null(Spacing(mid));
        Assert.Null(Spacing(leaf));
        AssertFloor(root);
        AssertFloor(deep);
        AssertFloor(equal);

        var body = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal((string?)leaf.Attribute(W + "styleId"),
            (string?)body[0].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        Assert.Null(Spacing(body[0]));
        AssertFloor(body[1]);
        Assert.Null(Spacing(body[2]));

        static XElement? Spacing(XElement owner) => owner.Element(W + "pPr")?.Element(W + "spacing");
        static void AssertLink(XElement child, XElement parent) =>
            Assert.Equal((string?)parent.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        static void AssertFloor(XElement owner)
        {
            var spacing = Spacing(owner);
            Assert.Equal("480", (string?)spacing?.Attribute(W + "line"));
            Assert.Equal("atLeast", (string?)spacing?.Attribute(W + "lineRule"));
        }
    }

    [Fact]
    public async Task TheFormer115PercentPaginationExclusionPreservesBothControls()
    {
        using var input = Package("fo:orphans=\"2\" fo:widows=\"2\"");
        Change(input, "styles.xml", xml => xml.Descendants(XName.Get("paragraph-properties", "urn:oasis:names:tc:opendocument:xmlns:style:1.0")).Single().SetAttributeValue(XName.Get("line-height", "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"), "115%"));
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output)); var document = Read(zip, "word/document.xml");
        Assert.Equal("1", (string?)Assert.Single(document.Descendants(W + "widowControl")).Attribute(W + "val"));
        AssertNamedLineSpacing(output, "auto", "276", true);
    }

    [Theory]
    [InlineData("normal", "auto", "240")]
    [InlineData("150%", "auto", "360")]
    [InlineData("24pt", "exact", "480")]
    public async Task LocalPrimaryDeclarationOverridesSecondaryDeclarationsInEitherAttributeOrder(string height, string rule, string units)
    {
        var first = "fo:line-height=\"" + height + "\""; const string rest = "style:line-height-at-least=\"30pt\" style:line-spacing=\"6pt\"";
        using var a = Package(first + " " + rest); using var b = Package(rest + " " + first); var output = await TextDocumentConversionTests.ConvertBytes(a);
        Assert.Equal(output, await TextDocumentConversionTests.ConvertBytes(b)); await Inspect(output, _ => { });
        AssertNamedLineSpacing(output, rule, units, height != "normal");
    }

    [Theory]
    [InlineData("0pt")]
    [InlineData("0cm")]
    [InlineData("0mm")]
    [InlineData("0in")]
    [InlineData("0pc")]
    [InlineData("00.000pt")]
    [InlineData(".0pt")]
    [InlineData("0.pt")]
    [InlineData("-0pt")]
    [InlineData("0px")]
    public async Task ZeroExtraLeadingIsAnExplicitNormalResetAgainstAProportionalParent(string length)
    {
        using var literal = Source($"""style:line-spacing="{length}" """);
        using var equivalent = Source("""fo:line-height="normal" """);
        var output = await TextDocumentConversionTests.ConvertBytes(literal);
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(equivalent), output);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var styles = Read(zip, "word/styles.xml");
        var parent = FindStyle(styles, "Lead");
        var reset = FindStyle(styles, "Reset");
        Assert.Equal((string?)parent.Attribute(W + "styleId"), (string?)reset.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal("360", (string?)parent.Descendants(W + "spacing").Single().Attribute(W + "line"));
        Assert.Equal("240", (string?)reset.Descendants(W + "spacing").Single().Attribute(W + "line"));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        var parentProperties = Assert.Single(paragraphs[0].Elements(W + "pPr"));
        Assert.Equal((string?)parent.Attribute(W + "styleId"), (string?)parentProperties.Element(W + "pStyle")?.Attribute(W + "val"));
        Assert.Empty(parentProperties.Elements(W + "spacing"));
        Assert.Equal([null, "240", "240"], paragraphs.Select(p => (string?)p.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line")));
        Assert.Equal([null, "auto", "auto"], paragraphs.Select(p => (string?)p.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "lineRule")));

        static MemoryStream Source(string declaration) => TextDocumentConversionTests.Package(
            """
            <text:p text:style-name="Lead">A1<text:line-break/>A2</text:p>
            <text:p text:style-name="Reset">Z1<text:line-break/>Z2</text:p>
            <text:p text:style-name="Reset"/>
            """, "",
            $"""
            <office:styles>
              <style:style style:name="Lead" style:family="paragraph">
                <style:paragraph-properties fo:line-height="150%"/>
              </style:style>
              <style:style style:name="Reset" style:family="paragraph" style:parent-style-name="Lead">
                <style:paragraph-properties {declaration}/>
              </style:style>
            </office:styles>
            """);
    }

    [Theory]
    [InlineData("style:line-spacing=\"0.0000000000000000000000000000000000000000001pt\"", "Extra inter-line spacing", null)]
    [InlineData("style:line-height-at-least=\"24pt\" style:line-spacing=\"0pt\"", "Concurrent minimum height and extra line spacing", "480")]
    [InlineData("style:line-spacing=\"0.001px\"", "Extra inter-line spacing", null)]
    [InlineData("style:line-spacing=\"0..0pt\"", "Extra inter-line spacing", null)]
    [InlineData("style:line-spacing=\"+0pt\"", "Extra inter-line spacing", null)]
    public async Task UnqualifiedLeadingDoesNotBecomeAZeroReset(string declaration, string expectedMessage, string? minimum)
    {
        using var input = Package(declaration);
        var rejected = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.UnsupportedContent, rejected.Failure);
        Assert.Contains(expectedMessage, rejected.Diagnostic.Message);
        input.Position = 0;
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(expectedMessage, Assert.Single(sink.Diagnostics).Message);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var spacing = Read(zip, "word/document.xml").Descendants(W + "spacing").SingleOrDefault();
        Assert.Equal(minimum, (string?)spacing?.Attribute(W + "line"));
        Assert.Equal(minimum is null ? null : "atLeast", (string?)spacing?.Attribute(W + "lineRule"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("NORMAL")]
    [InlineData("1e2%")]
    [InlineData("+100%")]
    [InlineData("115%%")]
    [InlineData("2em")]
    [InlineData("-1pt")]
    [InlineData("12.0.5pt")]
    [InlineData("+12pt")]
    public async Task MalformedPrimaryValuesFailUnderEitherLossPolicy(string value)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        { using var input = Package("fo:line-height=\"" + value + "\""); var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.InvalidInput, error.Failure); }
    }

    [Theory]
    [InlineData("fo:line-height=\"0%\"")]
    [InlineData("fo:line-height=\"-10%\"")]
    [InlineData("fo:line-height=\"0.1%\"")]
    [InlineData("fo:line-height=\"0pt\"")]
    [InlineData("fo:line-height=\"0.001pt\"")]
    [InlineData("style:line-height-at-least=\"0pt\"")]
    [InlineData("fo:line-height=\"99999999999999999999999999999999999%\"")]
    [InlineData("fo:line-height=\"1000000000%\"")]
    [InlineData("fo:line-height=\"2147483648pt\"")]
    public async Task UnrepresentableOrUnqualifiedUnitsFailWithoutClamping(string attributes)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        { using var input = Package(attributes); var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PixelLengthsAndExtraLeadingKeepExplicitLossBoundaries(bool minimum)
    {
        foreach (var attributes in new[] { (minimum ? "style:line-height-at-least" : "fo:line-height") + "=\"24px\"", minimum ? "style:line-height-at-least=\"24pt\" style:line-spacing=\"6pt\"" : "style:line-spacing=\"6pt\"" })
        {
            using var input = Package(attributes); var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink())); Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics); await Inspect(output, _ => { });
        }
    }

    [Theory]
    [InlineData("line", "481")]
    [InlineData("lineRule", "atLeast")]
    public async Task SchemaValidChangesToEitherNativeComponentFailIntent(string attribute, string value)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("line-height.odt.xml"); using var output = Copy(fixture.Output);
        Change(output, "word/document.xml", xml =>
        {
            var properties = Assert.Single(xml.Descendants(W + "p").ElementAt(1).Elements(W + "pPr"));
            var style = Assert.Single(properties.Elements(W + "pStyle"));
            style.AddAfterSelf(new XElement(W + "spacing", new XAttribute(W + attribute, value)));
        });
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph line spacing differs.", ContentExpectations.CheckNative(path, Expectations, "line-height")));
    }

    [Fact]
    public async Task AttributeInheritanceFollowsTheActiveStylePartWhileCanonicalPartsStayIntact()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("line-height.odt.xml"); using var output = Copy(fixture.Output);
        NativeDocumentMutation.Redirect(output, "styles.xml", "active-styles.xml", "styles"); await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "line-height")));
        Change(output, "word/active-styles.xml", xml => xml.Descendants(W + "style").Single(x => (string?)x.Element(W + "name")?.Attribute(W + "val") == "Fixed").Descendants(W + "spacing").Single().SetAttributeValue(W + "line", "481"));
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph line spacing differs.", ContentExpectations.CheckNative(path, Expectations, "line-height")));
    }

    [Fact]
    public async Task ActiveMainPartMutationsCannotBeHiddenByCanonicalParagraphs()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("line-height.odt.xml"); using var output = Copy(fixture.Output); NativeDocumentMutation.Redirect(output, "document.xml", "active-document.xml", "officeDocument");
        Change(output, "word/active-document.xml", xml =>
        {
            var properties = Assert.Single(xml.Descendants(W + "p").ElementAt(3).Elements(W + "pPr"));
            var style = Assert.Single(properties.Elements(W + "pStyle"));
            Assert.Empty(properties.Elements(W + "spacing"));
            style.AddAfterSelf(new XElement(W + "spacing", new XAttribute(W + "lineRule", "exact")));
        });
        await Inspect(output.ToArray(), path => Assert.Contains("Paragraph line spacing differs.", ContentExpectations.CheckNative(path, Expectations, "line-height")));
    }

    [Fact]
    public Task AuthoredEqualOverrideAndNormalResetKeepTheirLineSpacingAndMargins() =>
        AssertInheritedSpacingAsync("fo:line-height=\"24pt\"", "exact", "480", true);

    [Theory]
    [InlineData("24pt", "exact", "480", true)]
    [InlineData("115%", "auto", "276", false)]
    public async Task DualMarginsKeepOnlyFixedLineHeightInheritedInOrdinaryBody(
        string height, string rule, string units, bool inherited)
    {
        const string content = """
            <text:p text:style-name="Dual">body<text:line-break/>next line</text:p>
            <text:p text:style-name="Equal">authored equal<text:line-break/>next line</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell>
              <text:p text:style-name="Dual">cell<text:line-break/>next line</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        const string margins = """fo:margin-top="5pt" fo:margin-bottom="7pt" """;
        var automatic = $"""
            <style:style style:name="Dual" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties {margins}/>
            </style:style>
            <style:style style:name="Equal" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties {margins} fo:line-height="{height}"/>
            </style:style>
            """;
        var named = $"""
            <office:styles>
              <style:style style:name="Base" style:family="paragraph">
                <style:paragraph-properties fo:line-height="{height}"/>
              </style:style>
            </office:styles>
            """;
        using var input = TextDocumentConversionTests.Package(content, automatic, named);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var targetStyles = Read(zip, "word/styles.xml");
        var parent = FindStyle(targetStyles, "Base");
        var dual = FindStyle(targetStyles, "Dual");
        var equal = FindStyle(targetStyles, "Equal");
        Assert.Equal((string?)parent.Attribute(W + "styleId"), (string?)dual.Element(W + "basedOn")?.Attribute(W + "val"));
        AssertSpacing(parent.Element(W + "pPr"), units, rule);
        foreach (var style in new[] { dual, equal })
        {
            var properties = style.Element(W + "pPr");
            var spacing = Assert.Single(properties!.Elements(W + "spacing"));
            Assert.Equal("100", (string?)spacing.Attribute(W + "before"));
            Assert.Equal("140", (string?)spacing.Attribute(W + "after"));
            var live = inherited && style == dual;
            AssertSpacing(properties, live ? null : units, live ? null : rule);
        }

        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(3, paragraphs.Length);
        Assert.Equal((string?)dual.Attribute(W + "styleId"),
            (string?)paragraphs[0].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        AssertSpacing(paragraphs[0].Element(W + "pPr"), inherited ? null : units, inherited ? null : rule);
        AssertSpacing(paragraphs[1].Element(W + "pPr"), units, rule);
        AssertSpacing(paragraphs[2].Element(W + "pPr"), units, rule);

        static void AssertSpacing(XElement? properties, string? units, string? rule)
        {
            var spacing = properties?.Element(W + "spacing");
            Assert.Equal(units, (string?)spacing?.Attribute(W + "line"));
            Assert.Equal(rule, (string?)spacing?.Attribute(W + "lineRule"));
        }
    }

    [Fact]
    public Task NamedProportionalSpacingStaysEditableWithAnOrdinaryMarginChild() =>
        AssertInheritedSpacingAsync("fo:line-height=\"150%\"", "auto", "360", true);

    [Fact]
    public async Task AboveSingleProportionalSpacingStaysEditableWithPairedMarginsAndContextualReset()
    {
        const string body = """
            <text:p text:style-name="Pair">paired margins</text:p>
            <text:p text:style-name="Local">local height</text:p>
            <text:p text:style-name="NoReset">no contextual reset</text:p>
            <text:p text:style-name="SinglePair">single spacing</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell>
              <text:p text:style-name="Pair">cell</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        const string automaticStyles = """
            <style:style style:name="Pair" style:family="paragraph" style:parent-style-name="Lead">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" style:contextual-spacing="false"/>
            </style:style>
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Lead">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" style:contextual-spacing="false" fo:line-height="125%"/>
            </style:style>
            <style:style style:name="NoReset" style:family="paragraph" style:parent-style-name="Lead">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt"/>
            </style:style>
            <style:style style:name="SinglePair" style:family="paragraph" style:parent-style-name="Single">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" style:contextual-spacing="false"/>
            </style:style>
            """;
        const string namedStyles = """
            <office:styles>
              <style:style style:name="Lead" style:family="paragraph"><style:paragraph-properties fo:line-height="150%"/></style:style>
              <style:style style:name="Single" style:family="paragraph"><style:paragraph-properties fo:line-height="100%"/></style:style>
            </office:styles>
            """;
        using var input = TextDocumentConversionTests.Package(body, automaticStyles, namedStyles);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var styles = Read(zip, "word/styles.xml");
        var lead = FindStyle(styles, "Lead");
        var pair = FindStyle(styles, "Pair");
        Assert.Equal("360", Line(lead));
        Assert.Equal((string?)lead.Attribute(W + "styleId"), (string?)pair.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal("100", (string?)Spacing(pair)?.Attribute(W + "before"));
        Assert.Equal("140", (string?)Spacing(pair)?.Attribute(W + "after"));
        Assert.Equal("0", (string?)pair.Element(W + "pPr")?.Element(W + "contextualSpacing")?.Attribute(W + "val"));
        Assert.Null(Line(pair));
        Assert.Null((string?)Spacing(pair)?.Attribute(W + "lineRule"));
        Assert.Equal("300", Line(FindStyle(styles, "Local")));
        Assert.Equal("360", Line(FindStyle(styles, "NoReset")));
        Assert.Equal("240", Line(FindStyle(styles, "SinglePair")));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p");
        Assert.Equal(new[] { null, "300", "360", "240", "360" }, paragraphs.Select(Line));

        static XElement? Spacing(XElement owner) => owner.Element(W + "pPr")?.Element(W + "spacing");
        static string? Line(XElement owner) => (string?)Spacing(owner)?.Attribute(W + "line");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NamedFixedLineHeightFollowsTheWholeDeclaredChain(bool hasMasterStyles)
    {
        const string body = """
            <text:p text:style-name="Leaf">leaf<text:line-break/>next line</text:p>
            <text:p text:style-name="Equal">equal</text:p>
            <text:p text:style-name="Local">local</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell>
              <text:p text:style-name="Leaf">cell</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        const string automaticStyles = """
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Leaf">
              <style:paragraph-properties fo:line-height="28pt"/>
            </style:style>
            """;
        const string namedStyles = """
            <office:styles>
              <style:style style:name="Root" style:family="paragraph">
                <style:paragraph-properties fo:line-height="24pt"/>
              </style:style>
              <style:style style:name="Middle" style:family="paragraph" style:parent-style-name="Root"/>
              <style:style style:name="Leaf" style:family="paragraph" style:parent-style-name="Middle">
                <style:paragraph-properties fo:margin-top="0pt" fo:margin-bottom="7pt" style:contextual-spacing="false"/>
              </style:style>
              <style:style style:name="Future" style:family="paragraph" style:parent-style-name="Leaf"/>
              <style:style style:name="Equal" style:family="paragraph" style:parent-style-name="Root">
                <style:paragraph-properties fo:line-height="24pt"/>
              </style:style>
            </office:styles>
            """;
        const string masterStyles = """
            <office:automatic-styles><style:page-layout style:name="Layout"/></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Page" style:page-layout-name="Layout"/></office:master-styles>
            """;
        using var input = TextDocumentConversionTests.Package(body, automaticStyles, namedStyles + (hasMasterStyles ? masterStyles : ""));
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var styles = Read(zip, "word/styles.xml");
        var root = FindStyle(styles, "Root");
        var middle = FindStyle(styles, "Middle");
        var leaf = FindStyle(styles, "Leaf");
        var future = FindStyle(styles, "Future");
        Assert.Equal("480", Line(root));
        Assert.Equal("480", Line(FindStyle(styles, "Equal")));
        Assert.Equal("560", Line(FindStyle(styles, "Local")));
        Assert.Equal("140", (string?)leaf.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "after"));
        Assert.Equal((string?)root.Attribute(W + "styleId"), BasedOn(middle));
        Assert.Equal((string?)middle.Attribute(W + "styleId"), BasedOn(leaf));
        Assert.Equal((string?)leaf.Attribute(W + "styleId"), BasedOn(future));
        foreach (var style in new[] { middle, leaf, future })
        { Assert.Equal(hasMasterStyles ? null : "480", Line(style)); }
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new[] { hasMasterStyles ? null : "480", null, "560", "480" }, paragraphs.Select(Line));

        static string? Line(XElement owner) => (string?)owner.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line");
        static string? BasedOn(XElement owner) => (string?)owner.Element(W + "basedOn")?.Attribute(W + "val");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NamedExactHeightFollowsTheStyleInFixedWidthCells(bool fixedWidth)
    {
        const string body = """
            <text:p text:style-name="Pitch">body owner<text:line-break/>body next</text:p>
            <table:table table:style-name="Grid">
              <table:table-column table:style-name="Column"/><table:table-column table:style-name="Column"/>
              <table:table-row>
                <table:table-cell>
                  <text:p text:style-name="Pitch">cell owner<text:line-break/>owner next</text:p>
                  <text:p text:style-name="Child">cell child</text:p>
                  <text:p text:style-name="MarginChild">child margin</text:p>
                </table:table-cell>
                <table:table-cell>
                  <text:p text:style-name="Peer">cell peer</text:p>
                  <text:p text:style-name="Equal">explicit equal</text:p>
                  <text:p text:style-name="Normal">explicit reset</text:p>
                </table:table-cell>
              </table:table-row>
            </table:table>
            """;
        var grid = fixedWidth ? """style:width="4in" table:align="center" """ : """style:width="4in" table:align="margins" """;
        var column = fixedWidth ? """style:column-width="2in" """ : """style:column-width="2in" style:rel-column-width="1*" """;
        using var source = TextDocumentConversionTests.Package(body, $"""
            <style:style style:name="Grid" style:family="table"><style:table-properties {grid}/></style:style>
            <style:style style:name="Column" style:family="table-column"><style:table-column-properties {column}/></style:style>
            <style:style style:name="Equal" style:family="paragraph" style:parent-style-name="Pitch">
              <style:paragraph-properties fo:line-height="24pt"/>
            </style:style>
            <style:style style:name="Normal" style:family="paragraph" style:parent-style-name="Pitch">
              <style:paragraph-properties fo:line-height="100%"/>
            </style:style>
            """, """
            <office:styles>
              <style:style style:name="Pitch" style:family="paragraph">
                <style:paragraph-properties fo:line-height="24pt"/>
              </style:style>
              <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Pitch"/>
              <style:style style:name="MarginChild" style:family="paragraph" style:parent-style-name="Pitch">
                <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="0pt" style:contextual-spacing="false"/>
              </style:style>
              <style:style style:name="Peer" style:family="paragraph">
                <style:paragraph-properties fo:line-height="30pt"/>
              </style:style>
            </office:styles>
            <office:automatic-styles>
              <style:page-layout style:name="Layout">
                <style:page-layout-properties fo:page-width="8.5in" fo:page-height="11in"
                    fo:margin-left="1in" fo:margin-right="1in"/>
              </style:page-layout>
            </office:automatic-styles>
            <office:master-styles><style:master-page style:name="Page" style:page-layout-name="Layout"/></office:master-styles>
            """);
        var output = await TextDocumentConversionTests.ConvertBytes(source);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var styles = Read(zip, "word/styles.xml");
        var owner = FindStyle(styles, "Pitch");
        var child = FindStyle(styles, "Child");
        var peer = FindStyle(styles, "Peer");
        var marginChild = FindStyle(styles, "MarginChild").Element(W + "pPr");
        Assert.Equal("100", (string?)marginChild?.Element(W + "spacing")?.Attribute(W + "before"));
        Assert.Equal("0", (string?)marginChild?.Element(W + "spacing")?.Attribute(W + "after"));
        Assert.Equal("0", (string?)marginChild?.Element(W + "contextualSpacing")?.Attribute(W + "val"));
        Assert.Equal("480", Line(owner));
        Assert.Null(Line(child));
        Assert.Equal("600", Line(peer));
        Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));

        var document = Read(zip, "word/document.xml");
        var selected = document.Descendants(W + "p").Where(p => p.Descendants(W + "t").Any()).ToArray();
        Assert.Equal(new[] { null, fixedWidth ? null : "480", fixedWidth ? null : "480", fixedWidth ? null : "480", fixedWidth ? null : "600", "480", "240" },
            selected.Select(Line));
        Assert.Equal((string?)child.Attribute(W + "styleId"), (string?)selected[2].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        Assert.Equal(fixedWidth ? null : "0",
            (string?)selected[3].Element(W + "pPr")?.Element(W + "contextualSpacing")?.Attribute(W + "val"));
        Assert.Equal("auto", (string?)selected[^1].Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "lineRule"));

        static string? Line(XElement owner) => (string?)owner.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line");
    }

    [Theory]
    [InlineData("footnote", "footnotes")]
    [InlineData("endnote", "endnotes")]
    public Task NamedExactHeightRemainsEditableInDirectNoteContinuations(string note, string part) =>
        AssertNamedNoteHeight(note, part, "fo:line-height", "exact");

    [Theory]
    [InlineData("footnote", "footnotes")]
    [InlineData("endnote", "endnotes")]
    public Task NamedMinimumHeightRemainsEditableInDirectNoteContinuations(string note, string part) =>
        AssertNamedNoteHeight(note, part, "style:line-height-at-least", "atLeast");

    private static async Task AssertNamedNoteHeight(string note, string part, string attribute, string rule)
    {
        using var input = TextDocumentConversionTests.Package($"""
            <text:p>call<text:note text:note-class="{note}"><text:note-citation>1</text:note-citation>
              <text:note-body>
                <text:p text:style-name="Fixed">marked paragraph</text:p>
                <text:p text:style-name="Fixed">owner<text:line-break/>next line</text:p>
                <text:p text:style-name="Child">child<text:line-break/>next line</text:p>
                <text:p text:style-name="MarginChild">child margin<text:line-break/>next line</text:p>
                <text:p text:style-name="MarginLocal">masked margin</text:p>
                <text:p text:style-name="Grandchild">grandchild</text:p>
                <text:p text:style-name="GreatGrandchild">great grandchild</text:p>
                <text:p text:style-name="Local">local override</text:p>
                <text:p text:style-name="Proportional">proportional</text:p>
                <text:p text:style-name="DeepMargin">deep margin<text:line-break/>next line</text:p>
                <text:p text:style-name="DeepMarginLocal">deep local override</text:p>
              </text:note-body></text:note></text:p>
            """, "",
            $"""
            <office:styles>
              <style:style style:name="Fixed" style:family="paragraph">
                <style:paragraph-properties {attribute}="18pt"/>
              </style:style>
              <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Fixed"/>
              <style:style style:name="MarginChild" style:family="paragraph" style:parent-style-name="Fixed">
                <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="0pt" style:contextual-spacing="false"/>
              </style:style>
              <style:style style:name="MarginLocal" style:family="paragraph" style:parent-style-name="Fixed">
                <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="0pt" style:contextual-spacing="false" {attribute}="21pt"/>
              </style:style>
              <style:style style:name="Grandchild" style:family="paragraph" style:parent-style-name="Child"/>
              <style:style style:name="GreatGrandchild" style:family="paragraph" style:parent-style-name="Grandchild"/>
              <style:style style:name="DeepMargin" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="0pt" style:contextual-spacing="false"/>
              </style:style>
              <style:style style:name="DeepMarginLocal" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="0pt" style:contextual-spacing="false" {attribute}="21pt"/>
              </style:style>
              <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Fixed">
                <style:paragraph-properties {attribute}="21pt"/>
              </style:style>
              <style:style style:name="Proportional" style:family="paragraph">
                <style:paragraph-properties fo:line-height="125%"/>
              </style:style>
            </office:styles>
            <office:automatic-styles><style:page-layout style:name="Layout"/></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Page" style:page-layout-name="Layout"/></office:master-styles>
            """);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var styles = Read(zip, "word/styles.xml");
        var owner = FindStyle(styles, "Fixed");
        var child = FindStyle(styles, "Child");
        var marginChild = FindStyle(styles, "MarginChild");
        var grandchild = FindStyle(styles, "Grandchild");
        var deepMargin = FindStyle(styles, "DeepMargin");
        var ownerId = (string?)owner.Attribute(W + "styleId");
        var childId = (string?)child.Attribute(W + "styleId");
        Assert.Equal(ownerId, (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal("360", Line(owner, "line"));
        Assert.Equal(rule, Line(owner, "lineRule"));
        Assert.Null(Line(child, "line"));
        Assert.Null(Line(grandchild, "line"));
        Assert.Equal(childId, (string?)grandchild.Element(W + "basedOn")?.Attribute(W + "val"));

        Assert.Equal(ownerId, (string?)marginChild.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Null(Line(marginChild, "line"));
        Assert.Equal("160", Line(marginChild, "before"));
        Assert.Equal("0", (string?)marginChild.Element(W + "pPr")?.Element(W + "contextualSpacing")?.Attribute(W + "val"));
        Assert.Equal(childId, (string?)deepMargin.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal("160", Line(deepMargin, "before"));
        Assert.Equal("0", Line(deepMargin, "after"));
        Assert.Null(Line(deepMargin, "line"));
        Assert.Equal("0", (string?)deepMargin.Element(W + "pPr")?.Element(W + "contextualSpacing")?.Attribute(W + "val"));

        var story = Assert.Single(Read(zip, $"word/{part}.xml").Descendants(W + note), n => n.Attribute(W + "type") is null);
        var paragraphs = story.Elements(W + "p").ToArray();
        Assert.Equal([ownerId, childId], paragraphs.Skip(1).Take(2)
            .Select(p => (string?)p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val")));
        var grandchildLine = rule == "atLeast" ? null : "360";
        Assert.Equal(["360", null, null, null, "420", grandchildLine, "360", "420", "300", grandchildLine, "420"],
            paragraphs.Select(p => Line(p, "line")));
        Assert.Equal([rule, null, null, null, rule, grandchildLine is null ? null : rule, rule, rule, "auto",
            grandchildLine is null ? null : rule, rule], paragraphs.Select(p => Line(p, "lineRule")));
        Assert.All(paragraphs.Skip(1).Take(3), paragraph => Assert.Single(paragraph.Descendants(W + "br")));
        Assert.Equal((string?)marginChild.Attribute(W + "styleId"),
            (string?)paragraphs[3].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        Assert.Null(paragraphs[3].Element(W + "pPr")?.Element(W + "spacing"));
        Assert.Null(paragraphs[3].Element(W + "pPr")?.Element(W + "contextualSpacing"));
        Assert.Equal("0", (string?)paragraphs[4].Element(W + "pPr")?.Element(W + "contextualSpacing")?.Attribute(W + "val"));
        Assert.Equal((string?)deepMargin.Attribute(W + "styleId"),
            (string?)paragraphs[9].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        if (rule == "atLeast")
        {
            Assert.Null(paragraphs[9].Element(W + "pPr")?.Element(W + "spacing"));
            Assert.Null(paragraphs[9].Element(W + "pPr")?.Element(W + "contextualSpacing"));
        }

        static string? Line(XElement item, string attribute) =>
            (string?)item.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + attribute);
    }

    [Theory]
    [InlineData("fo:line-height=\"50%\"", "120", true)]
    [InlineData("fo:line-height=\"80%\"", "192", true)]
    [InlineData("fo:line-height=\"100%\"", "240", true)]
    [InlineData("fo:line-height=\"49.8%\"", "120", false)]
    [InlineData("fo:line-height=\"49.99999999999999999999999999999999%\"", "120", false)]
    [InlineData("fo:line-height=\"100.00000000000000000000000000000001%\"", "240", false)]
    [InlineData("fo:line-height=\"normal\"", "240", false)]
    [InlineData("style:line-spacing=\"0pt\"", "240", false)]
    public Task HalfToSingleInheritanceDependsOnTheAuthoredHeight(string declaration, string value, bool inherited) =>
        AssertInheritedSpacingAsync(declaration, "auto", value, inherited);

    private static async Task AssertInheritedSpacingAsync(string declaration, string rule, string value, bool inherited)
    {
        const string content = """
            <text:p text:style-name="Fixed">inherits<text:line-break/>next line</text:p>
            <text:p text:style-name="Equal">equal override</text:p>
            <text:p text:style-name="Reset">reset</text:p>
            <text:p text:style-name="MarginOnly">margin only</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell>
              <text:p text:style-name="MarginOnly">cell</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        var automaticStyles = $"""
            <style:style style:name="Equal" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties {declaration} fo:margin-top="6pt"/>
            </style:style>
            <style:style style:name="Reset" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:line-height="normal"/>
            </style:style>
            <style:style style:name="MarginOnly" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:margin-top="8pt"/>
            </style:style>
            """;
        var styles = $"""
            <office:styles>
              <style:style style:name="Fixed" style:family="paragraph">
                <style:paragraph-properties {declaration} fo:margin-top="6pt"/>
              </style:style>
            </office:styles>
            """;
        using var input = TextDocumentConversionTests.Package(content, automaticStyles, styles);
        var output = await TextDocumentConversionTests.ConvertBytes(input);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var properties = Read(zip, "word/document.xml").Descendants(W + "pPr").ToArray();
        Assert.Equal(5, properties.Length);

        var targetStyles = Read(zip, "word/styles.xml");
        var named = FindStyle(targetStyles, "Fixed");
        Assert.Equal((string?)named.Attribute(W + "styleId"), (string?)properties[0].Element(W + "pStyle")?.Attribute(W + "val"));
        var namedSpacing = Assert.Single(named.Descendants(W + "spacing"));
        Assert.Equal("120", (string?)namedSpacing.Attribute(W + "before"));
        Assert.Equal(value, (string?)namedSpacing.Attribute(W + "line"));
        Assert.Equal(rule, (string?)namedSpacing.Attribute(W + "lineRule"));
        var equal = Assert.Single(properties[1].Elements(W + "spacing"));
        Assert.Equal(value, (string?)equal.Attribute(W + "line"));
        Assert.Equal(rule, (string?)equal.Attribute(W + "lineRule"));
        Assert.Equal(value, (string?)Assert.Single(FindStyle(targetStyles, "Equal").Descendants(W + "spacing")).Attribute(W + "line"));
        var reset = Assert.Single(properties[2].Elements(W + "spacing"));
        Assert.Equal("240", (string?)reset.Attribute(W + "line"));
        Assert.Equal("auto", (string?)reset.Attribute(W + "lineRule"));
        Assert.Equal("240", (string?)Assert.Single(FindStyle(targetStyles, "Reset").Descendants(W + "spacing")).Attribute(W + "line"));
        var marginOnly = FindStyle(targetStyles, "MarginOnly");
        Assert.Equal((string?)named.Attribute(W + "styleId"), (string?)marginOnly.Element(W + "basedOn")?.Attribute(W + "val"));
        var margin = Assert.Single(marginOnly.Descendants(W + "spacing"));
        Assert.Equal("160", (string?)margin.Attribute(W + "before"));
        Assert.Equal(inherited ? null : value, (string?)margin.Attribute(W + "line"));
        Assert.Equal(inherited ? null : rule, (string?)margin.Attribute(W + "lineRule"));
        Assert.Equal((string?)marginOnly.Attribute(W + "styleId"), (string?)properties[3].Element(W + "pStyle")?.Attribute(W + "val"));
        foreach (var paragraph in new[] { properties[0], properties[3] })
        {
            var spacing = paragraph.Element(W + "spacing");
            Assert.Equal(inherited ? null : value, (string?)spacing?.Attribute(W + "line"));
            Assert.Equal(inherited ? null : rule, (string?)spacing?.Attribute(W + "lineRule"));
        }
        var cell = Assert.Single(properties[4].Elements(W + "spacing"));
        Assert.Equal(value, (string?)cell.Attribute(W + "line"));
        Assert.Equal(rule, (string?)cell.Attribute(W + "lineRule"));
    }

    [Theory]
    [InlineData("fo:line-height=\"24px\"")]
    [InlineData("style:line-spacing=\"6pt\"")]
    public Task DiagnosedLineSpacingDeclarationsKeepTheirInheritedFixedFallback(string declaration) =>
        AssertDiagnosedInheritedFallbackAsync(declaration, "24pt", "exact", "480");

    [Fact]
    public Task DiagnosedExtraLeadingKeepsTheMaterializedProportionalFallback() =>
        AssertDiagnosedInheritedFallbackAsync("style:line-spacing=\"6pt\"", "150%", "auto", "360");

    private static async Task AssertDiagnosedInheritedFallbackAsync(string declaration, string height, string rule, string value)
    {
        using var input = TextDocumentConversionTests.Package("<text:p text:style-name=\"Margin\">fallback</text:p>",
            $"""
            <style:style style:name="Margin" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:margin-top="8pt" {declaration}/>
            </style:style>
            """,
            $"""
            <office:styles><style:style style:name="Fixed" style:family="paragraph">
              <style:paragraph-properties fo:line-height="{height}"/>
            </style:style></office:styles>
            """);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Single(sink.Diagnostics);
        await Inspect(output, _ => { });
        using var zip = new ZipArchive(new MemoryStream(output));
        var margin = Assert.Single(FindStyle(Read(zip, "word/styles.xml"), "Margin").Descendants(W + "spacing"));
        Assert.Equal("160", (string?)margin.Attribute(W + "before"));
        var direct = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "spacing"));
        foreach (var spacing in new[] { margin, direct })
        {
            Assert.Equal(value, (string?)spacing.Attribute(W + "line"));
            Assert.Equal(rule, (string?)spacing.Attribute(W + "lineRule"));
        }
    }

    [Fact]
    public async Task FixedParagraphFrameKeepsDirectlyNamedFixedLineHeightInherited()
    {
        const string body = """
            <text:p text:style-name="Fixed">body</text:p>
            <text:p><draw:frame draw:style-name="Floating" text:anchor-type="paragraph"
                svg:x="5mm" svg:y="15mm" svg:width="58mm" svg:height="42mm">
              <draw:text-box><text:p text:style-name="Fixed">fixed frame</text:p></draw:text-box>
            </draw:frame></text:p>
            <text:p><draw:frame draw:style-name="Floating" text:anchor-type="paragraph"
                svg:x="5mm" svg:y="63mm" svg:width="58mm" svg:height="42mm">
              <draw:text-box><text:p text:style-name="Local">local height</text:p></draw:text-box>
            </draw:frame></text:p>
            <text:p><draw:frame draw:style-name="Floating" text:anchor-type="paragraph"
                svg:x="5mm" svg:y="111mm" svg:width="58mm">
              <draw:text-box fo:min-height="0mm"><text:p text:style-name="Fixed">content height</text:p></draw:text-box>
            </draw:frame></text:p>
            <text:p><draw:frame text:anchor-type="as-char" svg:width="58mm" svg:height="42mm">
              <draw:text-box><text:p text:style-name="Fixed">inline frame</text:p></draw:text-box>
            </draw:frame></text:p>
            """;
        const string automatic = """
            <style:style style:name="Floating" style:family="graphic">
              <style:graphic-properties style:wrap="run-through" style:run-through="foreground"
                  style:horizontal-pos="from-left" style:horizontal-rel="paragraph"
                  style:vertical-pos="from-top" style:vertical-rel="paragraph"/>
            </style:style>
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:line-height="20pt"/>
            </style:style>
            """;
        const string named = """
            <office:styles>
              <style:default-style style:family="graphic">
                <style:graphic-properties fo:wrap-option="wrap"/>
                <style:paragraph-properties fo:line-height="100%"/>
              </style:default-style>
              <style:style style:name="Fixed" style:family="paragraph">
                <style:paragraph-properties fo:line-height="24pt"/>
              </style:style>
            </office:styles>
            """;
        using var source = TextDocumentConversionTests.Package(body, automatic, named);
        var target = await TextDocumentConversionTests.ConvertBytes(source);
        await Inspect(target, _ => { });
        using var zip = new ZipArchive(new MemoryStream(target));
        var styles = Read(zip, "word/styles.xml");
        var style = FindStyle(styles, "Fixed");
        var id = (string?)style.Attribute(W + "styleId");
        var document = Read(zip, "word/document.xml");
        var bodyParagraph = Assert.Single(document.Descendants(W + "body").Elements(W + "p"),
            p => TextDocumentConversionTests.Text(p) == "body");
        Assert.Equal(id, (string?)bodyParagraph.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        Assert.Null(bodyParagraph.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line"));

        var frames = document.Descendants(W + "txbxContent").Elements(W + "p").ToArray();
        Assert.Equal(4, frames.Length);
        Assert.Equal(id, (string?)frames[0].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        foreach (var (paragraph, expected) in frames.Zip(new string?[] { null, "400", "480", "480" }))
        {
            var spacing = paragraph.Element(W + "pPr")?.Element(W + "spacing");
            Assert.Equal(expected, (string?)spacing?.Attribute(W + "line"));
            Assert.Equal(expected is null ? null : "exact", (string?)spacing?.Attribute(W + "lineRule"));
        }
    }

    [Fact]
    public async Task ContextualMarginResetPreservesNamedFixedLineHeightInFixedFrame()
    {
        const string automatic = """
            <style:style style:name="Floating" style:family="graphic">
              <style:graphic-properties style:wrap="run-through" style:run-through="foreground"
                  style:horizontal-pos="from-left" style:horizontal-rel="paragraph"
                  style:vertical-pos="from-top" style:vertical-rel="paragraph"/>
            </style:style>
            <style:style style:name="Margins" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" style:contextual-spacing="false"/>
            </style:style>
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="11pt"
                  style:contextual-spacing="false" fo:line-height="24pt"/>
            </style:style>
            """;
        const string named = """
            <office:styles>
              <style:style style:name="Fixed" style:family="paragraph">
                <style:paragraph-properties fo:line-height="24pt"/>
              </style:style>
            </office:styles>
            """;
        const string fixedHeight = """ svg:height="42mm" """;
        using var source = TextDocumentConversionTests.Package(Frame("Margins", fixedHeight, 15, "inherited")
            + Frame("Local", fixedHeight, 63, "authored equal") + Frame("Margins", "", 111, "content height"), automatic, named);
        var target = await TextDocumentConversionTests.ConvertBytes(source);
        await Inspect(target, _ => { });
        using var zip = new ZipArchive(new MemoryStream(target));
        var styles = Read(zip, "word/styles.xml");
        var parent = FindStyle(styles, "Fixed");
        var local = FindStyle(styles, "Margins");
        var id = (string?)local.Attribute(W + "styleId");
        Assert.Equal((string?)parent.Attribute(W + "styleId"), (string?)local.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal("480", (string?)parent.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line"));
        var spacing = local.Element(W + "pPr")?.Element(W + "spacing");
        Assert.Equal("100", (string?)spacing?.Attribute(W + "before"));
        Assert.Equal("140", (string?)spacing?.Attribute(W + "after"));
        Assert.Null(spacing?.Attribute(W + "line"));
        Assert.Equal("0", (string?)local.Element(W + "pPr")?.Element(W + "contextualSpacing")?.Attribute(W + "val"));
        var frames = Read(zip, "word/document.xml").Descendants(W + "txbxContent").Elements(W + "p").ToArray();
        Assert.Equal(3, frames.Length);
        foreach (var (paragraph, expected) in frames.Zip(new string?[] { null, "480", "480" }))
        {
            var props = Assert.Single(paragraph.Elements(W + "pPr"));
            Assert.Equal(expected, (string?)props.Element(W + "spacing")?.Attribute(W + "line"));
            Assert.Equal(expected is null ? null : "exact", (string?)props.Element(W + "spacing")?.Attribute(W + "lineRule"));
            Assert.Equal("0", (string?)props.Element(W + "contextualSpacing")?.Attribute(W + "val"));
        }
        Assert.Equal(id, (string?)frames[0].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));

        static string Frame(string style, string height, int top, string text) => $"""
            <text:p><draw:frame draw:style-name="Floating" text:anchor-type="paragraph"
                svg:x="5mm" svg:y="{top}mm" svg:width="58mm"{height}>
              <draw:text-box><text:p text:style-name="{style}">{text}</text:p></draw:text-box>
            </draw:frame></text:p>
            """;
    }

    [Fact]
    public async Task InlinePairedMarginsKeepNamedPitchWithBottomAlignmentAndOrdinaryOwner()
    {
        const string automatic = """
            <style:style style:name="Bottom" style:family="graphic">
              <style:graphic-properties style:vertical-pos="bottom" style:vertical-rel="baseline"/>
            </style:style>
            <style:style style:name="Top" style:family="graphic">
              <style:graphic-properties style:vertical-pos="top" style:vertical-rel="baseline"/>
            </style:style>
            <style:style style:name="Inset" style:family="graphic">
              <style:graphic-properties fo:margin-bottom="2pt" style:vertical-pos="bottom" style:vertical-rel="baseline"/>
            </style:style>
            <style:style style:name="Margins" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" style:contextual-spacing="false"/>
            </style:style>
            """;
        const string named = """
            <office:styles>
              <style:style style:name="Fixed" style:family="paragraph">
                <style:paragraph-properties fo:line-height="24pt"/>
              </style:style>
            </office:styles>
            """;
        const string fixedHeight = """ svg:height="42mm" """;
        var body = Frame("Bottom", fixedHeight, "Margins", "", "paired")
            + Frame("Top", fixedHeight, "Margins", "", "raised")
            + Frame("Inset", fixedHeight, "Margins", "", "outer margin")
            + Frame("Bottom", "", "Margins", "", "content height")
            + Frame("Bottom", fixedHeight, "Margins", """ text:style-name="Fixed" """, "fixed owner")
            + Frame("Bottom", fixedHeight, "Fixed", "", "direct named style");
        using var source = TextDocumentConversionTests.Package(body, automatic, named);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var target = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("Inline text frame margins", Assert.Single(sink.Diagnostics).Message);
        await Inspect(target, _ => { });
        using var zip = new ZipArchive(new MemoryStream(target));
        var styles = Read(zip, "word/styles.xml");
        var paired = FindStyle(styles, "Margins");
        var fixedId = (string?)FindStyle(styles, "Fixed").Attribute(W + "styleId");
        Assert.Equal(fixedId, (string?)paired.Element(W + "basedOn")?.Attribute(W + "val"));
        var spacing = paired.Element(W + "pPr")?.Element(W + "spacing");
        Assert.Equal("100", (string?)spacing?.Attribute(W + "before"));
        Assert.Equal("140", (string?)spacing?.Attribute(W + "after"));
        var frames = Read(zip, "word/document.xml").Descendants(W + "txbxContent").Elements(W + "p").ToArray();
        Assert.Equal(6, frames.Length);
        Assert.Equal((string?)paired.Attribute(W + "styleId"),
            (string?)frames[0].Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val"));
        foreach (var (paragraph, expected) in frames.Zip(new string?[] { null, "480", "480", "480", "480", "480" }))
        {
            var actual = paragraph.Element(W + "pPr")?.Element(W + "spacing");
            Assert.Equal(expected, (string?)actual?.Attribute(W + "line"));
            Assert.Equal(expected is null ? null : "exact", (string?)actual?.Attribute(W + "lineRule"));
        }

        static string Frame(string graphic, string height, string local, string owner, string text) => $"""
            <text:p{owner}><draw:frame draw:style-name="{graphic}" text:anchor-type="as-char" svg:width="58mm"{height}>
              <draw:text-box><text:p text:style-name="{local}">{text}</text:p></draw:text-box>
            </draw:frame></text:p>
            """;
    }

    [Fact]
    public async Task TopInlineFrameKeepsItsPeerBaselineAndIndependentLineHeight()
    {
        const string automatic = """
            <style:style style:name="Top" style:family="graphic">
              <style:graphic-properties fo:margin-top="0pt" fo:margin-bottom="0pt" fo:margin-left="0pt" fo:margin-right="0pt"
                  style:vertical-pos="top" style:vertical-rel="baseline"/>
            </style:style>
            <style:style style:name="Relative" style:family="graphic">
              <style:graphic-properties fo:margin-top="0pt" fo:margin-bottom="0pt" fo:margin-left="0pt" fo:margin-right="0pt"
                  style:vertical-pos="top" style:vertical-rel="line"/>
            </style:style>
            <style:style style:name="Margins" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" style:contextual-spacing="false"/>
            </style:style>
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Fixed">
              <style:paragraph-properties fo:line-height="20pt"/>
            </style:style>
            """;
        const string named = """
            <office:styles>
              <style:style style:name="Fixed" style:family="paragraph">
                <style:paragraph-properties fo:line-height="24pt"/>
              </style:style>
            </office:styles>
            """;
        const string fixedHeight = """ svg:height="42mm" """;
        var body = Frame("Top", fixedHeight, "Margins", "", "paired")
            + Frame("Top", fixedHeight, "Local", "", "authored pitch")
            + Frame("Relative", fixedHeight, "Margins", "", "different reference")
            + Frame("Top", fixedHeight, "Margins", """ text:style-name="Fixed" """, "fixed owner")
            + Frame("Top", "", "Margins", "", "content height");
        using var source = TextDocumentConversionTests.Package(body, automatic, named);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var target = await Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, d => d.Message.Contains("inline text frame vertical reference", StringComparison.Ordinal));
        Assert.Contains(sink.Diagnostics, d => d.Message.Contains("inline text frame with dynamic height", StringComparison.Ordinal));
        await Inspect(target, _ => { });
        using var zip = new ZipArchive(new MemoryStream(target));
        var frames = Read(zip, "word/document.xml").Descendants(W + "txbxContent").Elements(W + "p").ToArray();
        Assert.Equal(5, frames.Length);
        var expected = new (string? Line, string? Position)[] { (null, null), ("400", null), ("480", "-238"), ("480", "-238"), ("480", null) };
        foreach (var (paragraph, item) in frames.Zip(expected))
        {
            var spacing = paragraph.Element(W + "pPr")?.Element(W + "spacing");
            Assert.Equal(item.Line, (string?)spacing?.Attribute(W + "line"));
            Assert.Equal(item.Line is null ? null : "exact", (string?)spacing?.Attribute(W + "lineRule"));
            var run = paragraph.Ancestors(W + "drawing").Single().Ancestors(W + "r").First();
            Assert.Equal(item.Position, (string?)run.Element(W + "rPr")?.Element(W + "position")?.Attribute(W + "val"));
        }

        static string Frame(string graphic, string height, string local, string owner, string text) => $"""
            <text:p{owner}>before <draw:frame draw:style-name="{graphic}" text:anchor-type="as-char" svg:width="58mm"{height}>
              <draw:text-box><text:p text:style-name="{local}">{text}</text:p></draw:text-box>
            </draw:frame> after</text:p>
            """;
    }

    [Fact]
    public async Task StoryCellNoteAndListParagraphsUseTheSameMinimumHeight()
    {
        using var input = TextDocumentConversionTests.Package("<table:table><table:table-column/><table:table-row><table:table-cell><text:p text:style-name=\"P\">cell<text:note text:note-class=\"footnote\"><text:note-citation>1</text:note-citation><text:note-body><text:p text:style-name=\"P\">note</text:p></text:note-body></text:note></text:p></table:table-cell></table:table-row></table:table><text:list><text:list-item><text:p text:style-name=\"P\">list</text:p></text:list-item></text:list>", "", "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties style:line-height-at-least=\"24pt\"/></style:style></office:styles><office:automatic-styles><style:page-layout style:name=\"Layout\"><style:page-layout-properties fo:page-width=\"8.5in\" fo:page-height=\"11in\"/></style:page-layout></office:automatic-styles><office:master-styles><style:master-page style:name=\"Page\" style:page-layout-name=\"Layout\"><style:header><text:p text:style-name=\"P\">header</text:p></style:header></style:master-page></office:master-styles>");
        var output = await TextDocumentConversionTests.ConvertBytes(input); await Inspect(output, _ => { }); using var zip = new ZipArchive(new MemoryStream(output));
        foreach (var (part, text) in new[] { ("word/document.xml", "list"), ("word/header1.xml", "header"), ("word/footnotes.xml", "note") })
        { var paragraph = Assert.Single(Read(zip, part).Descendants(W + "p"), p => TextDocumentConversionTests.Text(p) == text); var spacing = paragraph.Element(W + "pPr")?.Element(W + "spacing"); Assert.Equal("480", (string?)spacing?.Attribute(W + "line")); Assert.Equal("atLeast", (string?)spacing?.Attribute(W + "lineRule")); }
        var cell = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "tc")).Element(W + "p")?.Element(W + "pPr")?.Element(W + "spacing");
        Assert.Equal("480", (string?)cell?.Attribute(W + "line")); Assert.Equal("atLeast", (string?)cell?.Attribute(W + "lineRule"));
    }

    [Fact]
    public async Task PendingStyleOutputRetainsAdmissionThroughCancellationAndReplay()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("line-height.odt.xml"); using var input = Copy(fixture.Input); using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/styles.xml"); using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var operation = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try { await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 0); cancellation.Cancel(); Assert.False(operation.IsCompleted); Assert.Equal(held, budget.Current); }
        finally { output.Release.TrySetResult(); try { await operation; } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { } }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation); Assert.Equal(0, budget.Current); input.Position = 0; using var replay = new MemoryStream(); await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); Assert.Equal(fixture.Output, replay.ToArray());
    }

    [Fact]
    public async Task AdmissionAndCancellationAcrossLineHeightResolutionRefundTheRoot()
    { var fixture = await FeatureFixtureSource.ReadInputAsync("line-height.odt.xml"); await ConversionAdmissionAssertions.SweepAsync(fixture, TextDocumentConversionTests.Convert, 32 * 1024 * 1024); }

    private static void AssertNamedLineSpacing(byte[] output, string rule, string units, bool inherited)
    {
        using var zip = new ZipArchive(new MemoryStream(output));
        var properties = Assert.Single(Read(zip, "word/document.xml").Descendants(W + "pPr"));
        var spacing = properties.Element(W + "spacing");
        if (inherited)
        {
            Assert.Null(spacing);
            var id = (string?)Assert.Single(properties.Elements(W + "pStyle")).Attribute(W + "val");
            var named = Assert.Single(Read(zip, "word/styles.xml").Descendants(W + "style"), s => (string?)s.Attribute(W + "styleId") == id);
            spacing = Assert.Single(named.Descendants(W + "spacing"));
        }
        Assert.Equal(rule, (string?)spacing?.Attribute(W + "lineRule"));
        Assert.Equal(units, (string?)spacing?.Attribute(W + "line"));
    }

    private static MemoryStream Package(string attributes) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>", "", "<office:styles><style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties " + attributes + "/></style:style></office:styles>");
    private static XDocument Read(ZipArchive zip, string part) => TextDocumentConversionTests.Read(zip, part);
    private static XElement FindStyle(XDocument styles, string name) =>
        Assert.Single(styles.Descendants(W + "style"), s => (string?)s.Element(W + "name")?.Attribute(W + "val") == name);
    private static MemoryStream Copy(byte[] bytes) { var stream = new MemoryStream(); stream.Write(bytes); stream.Position = 0; return stream; }
    private static void Change(MemoryStream stream, string part, Action<XDocument> change) { using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true)) { var xml = Read(zip, part); change(xml); Write(zip, part, xml); } stream.Position = 0; }
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
    private static async Task<byte[]> Convert(Stream input, UnsupportedContentHandling policy, SpreadsheetConversionTests.DiagnosticSink sink)
    { using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); try { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None); return output.ToArray(); } finally { Assert.Equal(0, budget.Current); } }
    private static async Task Inspect(byte[] bytes, Action<string> check)
    { var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx"); try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); check(path); } finally { File.Delete(path); } }
}
