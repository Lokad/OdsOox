using System.Text;
using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentKeepLinesTests
{
    private const string Named = """
        <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
        <style:style style:name="Owner" style:family="paragraph">
            <style:paragraph-properties fo:keep-together="always" fo:keep-with-next="auto"
                fo:line-height="18pt" fo:orphans="0" fo:widows="0"/>
        </style:style>
        <style:style style:name="Outside" style:family="paragraph">
            <style:paragraph-properties fo:keep-together="auto"/>
        </style:style>
        """;

    [Fact]
    public async Task BodyParagraphsAndImmediateChildStyleKeepTheNamedOwnerEditable()
    {
        const string body = """
            <text:p text:style-name="Owner">owner</text:p>
            <text:p text:style-name="Child">child</text:p>
            <text:p text:style-name="LocalKeep">fixed</text:p>
            <text:p text:style-name="LocalSplit">reset</text:p>
            <text:h text:style-name="Child" text:outline-level="1">heading</text:h>
            """;
        const string overrides = """
            <style:style style:name="LocalKeep" style:family="paragraph" style:parent-style-name="Outside">
                <style:paragraph-properties fo:keep-together="always"/>
            </style:style>
            <style:style style:name="LocalSplit" style:family="paragraph" style:parent-style-name="Outside">
                <style:paragraph-properties fo:keep-together="auto"/>
            </style:style>
            """;
        using var source = Package(body, overrides, Styles(Named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        Assert.Equal("1", Value(owner, "keepLines"));
        Assert.Null(Value(child, "keepLines"));
        Assert.Equal(Id(owner), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), Value(Paragraph(document, "owner"), "pStyle"));
        Assert.Equal(Id(child), Value(Paragraph(document, "child"), "pStyle"));
        Assert.Null(Value(Paragraph(document, "owner"), "keepLines"));
        var inheriting = Paragraph(document, "child");
        Assert.Null(Value(inheriting, "keepLines"));
        Assert.Equal("0", Value(inheriting, "widowControl"));
        Assert.Equal("0", Value(inheriting, "keepNext"));
        Assert.Equal("1", Value(Paragraph(document, "fixed"), "keepLines"));
        Assert.Equal("0", Value(Paragraph(document, "reset"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "heading"), "keepLines"));
    }

    [Fact]
    public async Task BodyParagraphInheritsKeepLinesThroughAnUnappliedPlainNamedIntermediate()
    {
        const string named = """
            <style:style style:name="Grandchild" style:family="paragraph" style:parent-style-name="Child"/>
            <style:style style:name="Deeper" style:family="paragraph" style:parent-style-name="Grandchild"/>
            """;
        const string body = """
            <text:p text:style-name="Grandchild">grandchild</text:p>
            <text:p text:style-name="Deeper">deeper</text:p>
            """;
        using var source = Package(body, "", Styles(Named + named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var intermediate = Style(styles, "Child");
        var grandchild = Style(styles, "Grandchild");
        var paragraph = Paragraph(document, "grandchild");
        Assert.Equal("1", Value(owner, "keepLines"));
        Assert.Equal(Id(owner), (string?)intermediate.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(intermediate), (string?)grandchild.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(grandchild), Value(paragraph, "pStyle"));
        Assert.Null(Value(intermediate, "keepLines"));
        Assert.Null(Value(grandchild, "keepLines"));
        Assert.Null(Value(paragraph, "keepLines"));
        Assert.Equal("0", Value(paragraph, "widowControl"));
        Assert.Equal("0", Value(paragraph, "keepNext"));
        Assert.Equal("1", Value(Style(styles, "Deeper"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "deeper"), "keepLines"));
    }

    [Fact]
    public async Task SharedNamedOwnerKeepsBothPaginationFlagsThroughOnePlainIntermediate()
    {
        const string grandchild = """
            <style:style style:name="Grandchild" style:family="paragraph" style:parent-style-name="Child"/>
            """;
        const string grandchildParagraph = """<text:p text:style-name="Grandchild">grandchild</text:p>""";
        using var source = Package(BodyWithOwnerAndChild + grandchildParagraph, "", Styles(WithBothKeeps(Named) + grandchild));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        Assert.Equal("1", Value(owner, "keepNext"));
        Assert.Equal("1", Value(owner, "keepLines"));
        AssertKeepPath(styles, Paragraph(document, "owner"), owner, []);
        AssertKeepPath(styles, Paragraph(document, "child"), owner, ["Child"]);
        AssertKeepPath(styles, Paragraph(document, "grandchild"), owner, ["Child", "Grandchild"]);
    }

    private const string DeepStyleChain = """
        <style:style style:name="Intermediate" style:family="paragraph" style:parent-style-name="Child"/>
        <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Intermediate"/>
        """;

    [Fact]
    public async Task SharedNamedOwnerKeepsBothPaginationFlagsThroughTwoPlainIntermediates()
    {
        using var source = Package("""<text:p text:style-name="Deep">deep</text:p>""", "", Styles(WithBothKeeps(Named) + DeepStyleChain));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var paragraph = Paragraph(Read(zip, "word/document.xml"), "deep");
        var owner = Style(styles, "Owner");
        Assert.Equal("1", Value(owner, "keepNext"));
        Assert.Equal("1", Value(owner, "keepLines"));
        AssertKeepPath(styles, paragraph, owner, ["Child", "Intermediate", "Deep"]);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(12, false)]
    [InlineData(2, true)]
    [InlineData(12, true)]
    public async Task SharedNamedOwnerPreservesBothPaginationFlagsThroughPlainPaths(int intermediates, bool localMargin)
    {
        var (chain, path) = PlainKeepPath(intermediates - 1);
        if (localMargin)
        {
            chain = WithIntermediateProperties(chain, "fo:margin-left=\"0.2in\"");
        }
        using var source = Package("""<text:p text:style-name="Deep">deep</text:p>""", "", Styles(WithBothKeeps(Named) + chain));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var paragraph = Paragraph(Read(zip, "word/document.xml"), "deep");
        var styles = Read(zip, "word/styles.xml");
        if (localMargin) { AssertOnlyIntermediateOwnsLeftIndent(styles, paragraph, path); }
        AssertKeepPath(styles, paragraph, Style(styles, "Owner"), new[] { "Child" }.Concat(path));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    [InlineData(true, 12)]
    [InlineData(false, 12)]
    public async Task AdjacentNamedOwnersPreserveIndependentPaginationOnQualifiedPlainPaths(bool nextFar, int intermediates)
    {
        const string body = """<text:p text:style-name="Deep">deep</text:p>""";
        var (chain, path) = PlainKeepPath(intermediates);
        using var source = Package(body, "", Styles(SplitKeeps(nextFar) + chain));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var paragraph = Paragraph(Read(zip, "word/document.xml"), "deep");
        var far = Style(styles, "Owner");
        var near = Style(styles, "Child");
        Assert.Equal("1", Value(far, nextFar ? "keepNext" : "keepLines"));
        Assert.Null(Value(far, nextFar ? "keepLines" : "keepNext"));
        Assert.Equal("1", Value(near, nextFar ? "keepLines" : "keepNext"));
        Assert.Null(Value(near, nextFar ? "keepNext" : "keepLines"));
        Assert.Equal(Id(far), (string?)near.Element(W + "basedOn")?.Attribute(W + "val"));
        AssertKeepPath(styles, paragraph, near, path);
        Assert.Equal("0", Value(paragraph, "widowControl"));
    }

    private static (string Styles, List<string> Path) PlainKeepPath(int intermediates)
    {
        var chain = DeepStyleChain;
        var path = new List<string> { "Intermediate" };
        for (var index = 2; index <= intermediates; index++)
        {
            var parentName = path[^1];
            var name = $"Intermediate{index}";
            chain = chain.Replace($"""style:parent-style-name="{parentName}"/>""",
                $"""style:parent-style-name="{name}"/>""", StringComparison.Ordinal);
            chain += $"""<style:style style:name="{name}" style:family="paragraph" style:parent-style-name="{parentName}"/>""";
            path.Add(name);
        }
        path.Add("Deep");
        return (chain, path);
    }

    private static void AssertKeepPath(XDocument styles, XElement paragraph, XElement parent, IEnumerable<string> path)
    {
        foreach (var name in path)
        {
            var child = Style(styles, name);
            Assert.Equal(Id(parent), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
            Assert.Null(Value(child, "keepNext"));
            Assert.Null(Value(child, "keepLines"));
            parent = child;
        }
        Assert.Equal(Id(parent), Value(paragraph, "pStyle"));
        Assert.Null(Value(paragraph, "keepNext"));
        Assert.Null(Value(paragraph, "keepLines"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SplitPaginationAndAnIntermediateLeftIndentStayIndependent(bool nextFar)
    {
        const string body = """<text:p text:style-name="Deep">deep</text:p>""";
        var (chain, path) = PlainKeepPath(3);
        chain = WithIntermediateProperties(chain, "fo:margin-left=\"0.2in\"");
        using var source = Package(body, "", Styles(SplitKeeps(nextFar) + chain));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var paragraph = Paragraph(Read(zip, "word/document.xml"), "deep");
        AssertKeepPath(styles, paragraph, Style(styles, "Child"), path);
        AssertOnlyIntermediateOwnsLeftIndent(styles, paragraph, path);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task APlainNamedChildRetainsEditablePaginationWhenAppliedLater(bool nextFar, bool localRightMargin)
    {
        const string body = """<text:p text:style-name="Deep">deep</text:p>""";
        var (chain, _) = PlainKeepPath(3);
        chain = WithIntermediateProperties(chain, "fo:margin-left=\"0.2in\"");
        var local = localRightMargin ? """<style:paragraph-properties fo:margin-right="0.1in"/>""" : "";
        var unused = $"""<style:style style:name="Later" style:family="paragraph" style:parent-style-name="Deep">{local}</style:style>""";
        using var source = Package(body, "", Styles(SplitKeeps(nextFar) + chain + unused));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var later = Style(styles, "Later");
        Assert.Equal(Id(Style(styles, "Deep")), (string?)later.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Null(Value(later, "keepNext"));
        Assert.Null(Value(later, "keepLines"));
        var ind = later.Element(W + "pPr")?.Element(W + "ind");
        Assert.Null((string?)ind?.Attribute(W + "left"));
        Assert.Equal(localRightMargin ? "144" : null, (string?)ind?.Attribute(W + "right"));
        Assert.Equal(Id(Style(styles, "Deep")), Value(Paragraph(Read(zip, "word/document.xml"), "deep"), "pStyle"));
    }

    [Theory]
    [InlineData(null, "0.1in", null, "144", null)]
    [InlineData(null, "-0.05in", null, null, "72")]
    [InlineData("0.25in", "-0.05in", "360", null, "72")]
    [InlineData("-0.15in", null, "-216", null, null)]
    [InlineData("-0.25in", "-0.05in", "-360", null, "72")]
    [InlineData("0.25in", "0in", "360", "0", null)]
    [InlineData("0in", null, "0", null, null)]
    [InlineData("0in", "0in", "0", "0", null)]
    [InlineData("0.25in", "0.05in", "360", "72", null)]
    public async Task LaterAppliedNamedChildKeepsFixedLocalIndentsAndInheritedPagination(
        string? right, string? firstLine, string? nativeRight, string? nativeFirst, string? nativeHanging)
    {
        var rightProperty = right is null ? "" : $""" fo:margin-right="{right}" """;
        var firstProperty = firstLine is null ? "" : $""" fo:text-indent="{firstLine}" style:auto-text-indent="false" """;
        var later = await LaterAppliedStyleProperties(rightProperty + firstProperty);
        Assert.Null(Value(later, "keepNext"));
        Assert.Null(Value(later, "keepLines"));
        var ind = later.Element(W + "pPr")?.Element(W + "ind");
        Assert.NotNull(ind);
        Assert.Null((string?)ind.Attribute(W + "left"));
        Assert.Equal(nativeRight, (string?)ind.Attribute(W + "right"));
        Assert.Equal(nativeFirst, (string?)ind.Attribute(W + "firstLine"));
        Assert.Equal(nativeHanging, (string?)ind.Attribute(W + "hanging"));
    }

    [Theory]
    [InlineData("0in", "0", false)]
    [InlineData("0.2in", "288", true)]
    [InlineData("-0.15in", "-216", false)]
    [InlineData("0.3in", "432", true)]
    public async Task LaterAppliedNamedChildKeepsExplicitLocalLeftAndInheritedPagination(
        string left, string nativeLeft, bool localRightAndHanging)
    {
        var otherIndents = localRightAndHanging ? """ fo:margin-right="-0.25in" fo:text-indent="-0.05in" """ : "";
        var later = await LaterAppliedStyleProperties($"""fo:margin-left="{left}"{otherIndents}""");
        Assert.Null(Value(later, "keepNext"));
        Assert.Null(Value(later, "keepLines"));
        var ind = later.Element(W + "pPr")?.Element(W + "ind");
        Assert.NotNull(ind);
        Assert.Equal(nativeLeft, (string?)ind.Attribute(W + "left"));
        Assert.Equal(localRightAndHanging ? "-360" : null, (string?)ind.Attribute(W + "right"));
        Assert.Equal(localRightAndHanging ? "72" : null, (string?)ind.Attribute(W + "hanging"));
    }

    [Fact]
    public async Task LaterAppliedNamedChildKeepsAutomaticIndentFallbackWithLocalLeft()
    {
        var later = await LaterAppliedStyleProperties("""fo:margin-left="0in" style:auto-text-indent="true" """);
        Assert.Equal("1", Value(later, "keepNext"));
        Assert.Equal("1", Value(later, "keepLines"));
        var ind = later.Element(W + "pPr")?.Element(W + "ind");
        Assert.NotNull(ind);
        Assert.Equal("0", (string?)ind.Attribute(W + "left"));
        Assert.Equal("200", (string?)ind.Attribute(W + "firstLineChars"));
    }

    [Theory]
    [InlineData("""fo:margin-right="0.15in" fo:text-indent="0in" style:auto-text-indent="true" """)]
    [InlineData("""fo:margin-right="-0.15in" fo:text-indent="0in" style:auto-text-indent="true" """)]
    [InlineData("""fo:margin-right="0.15in" fo:text-indent="0.05in" fo:margin-top="0.05in" """)]
    [InlineData("""fo:margin-right="0.15in" fo:text-indent="0.05in" fo:margin-top="0.05in" fo:margin-bottom="0in" style:contextual-spacing="false" fo:line-height="normal" """)]
    [InlineData("""fo:margin-right="0.15in" fo:text-indent="0.05in" fo:margin-top="0.05in" fo:margin-bottom="0in" style:contextual-spacing="false" fo:line-height="49.8%" """)]
    public async Task LaterAppliedNamedChildKeepsFallbackForAutomaticIndentOrCompetingSpacing(string properties)
    {
        var later = await LaterAppliedStyleProperties(properties);
        Assert.Equal("1", Value(later, "keepNext"));
        Assert.Equal("1", Value(later, "keepLines"));
        var ind = later.Element(W + "pPr")?.Element(W + "ind");
        Assert.Equal("288", (string?)ind?.Attribute(W + "left"));
        var expectedRight = properties.Contains("margin-right=\"-", StringComparison.Ordinal) ? "-216" : "216";
        Assert.Equal(expectedRight, (string?)ind?.Attribute(W + "right"));
    }

    [Theory]
    [InlineData("0.1in", "0in", false, false, "144", "0")]
    [InlineData("0in", "0.15in", false, false, "0", "216")]
    [InlineData("0in", "0in", false, false, "0", "0")]
    [InlineData("0.1in", "0.15in", false, true, "144", "216")]
    [InlineData("0.1in", "0.15in", true, true, "144", "216")]
    public async Task LaterAppliedNamedChildKeepsPairedLocalSpacingAndInheritedPagination(
        string before, string after, bool contextual, bool fixedIndents, string nativeBefore, string nativeAfter)
    {
        var spacing = $"""fo:margin-top="{before}" fo:margin-bottom="{after}" style:contextual-spacing="{(contextual ? "true" : "false")}" """;
        var indents = fixedIndents ? """fo:margin-right="0.25in" fo:text-indent="-0.05in" style:auto-text-indent="false" """ : "";
        var later = await LaterAppliedStyleProperties(spacing + indents);
        Assert.Null(Value(later, "keepNext"));
        Assert.Null(Value(later, "keepLines"));
        Assert.Equal(contextual ? "1" : "0", Value(later, "contextualSpacing"));
        var properties = later.Element(W + "pPr");
        var spacingProperties = properties?.Element(W + "spacing");
        Assert.Equal(nativeBefore, (string?)spacingProperties?.Attribute(W + "before"));
        Assert.Equal(nativeAfter, (string?)spacingProperties?.Attribute(W + "after"));
        var ind = properties?.Element(W + "ind");
        Assert.Null((string?)ind?.Attribute(W + "left"));
        Assert.Equal(fixedIndents ? "360" : null, (string?)ind?.Attribute(W + "right"));
        Assert.Equal(fixedIndents ? "72" : null, (string?)ind?.Attribute(W + "hanging"));
    }

    [Theory]
    [InlineData("0.2in", false, "288")]
    [InlineData("0.3in", true, "432")]
    public Task LaterAppliedNamedChildKeepsLocalExactHeightAndInheritedPagination(
        string height, bool localGeometry, string nativeHeight)
        => AssertLaterAppliedLocalHeight("fo:line-height", height, "exact", localGeometry, nativeHeight);

    [Theory]
    [InlineData("0.2in", false, "288")]
    [InlineData("0.25in", true, "360")]
    public Task LaterAppliedNamedChildKeepsLocalMinimumHeightAndInheritedPagination(
        string height, bool localGeometry, string nativeHeight)
        => AssertLaterAppliedLocalHeight("style:line-height-at-least", height, "atLeast", localGeometry, nativeHeight);

    [Theory]
    [InlineData("50%", false, "120")]
    [InlineData("80%", false, "192")]
    [InlineData("100%", true, "240")]
    [InlineData("120%", false, "288")]
    [InlineData("150%", true, "360")]
    public Task LaterAppliedNamedChildKeepsLocalProportionalHeightAndInheritedPagination(
        string height, bool localGeometry, string nativeHeight)
        => AssertLaterAppliedLocalHeight("fo:line-height", height, "auto", localGeometry, nativeHeight);

    private static async Task AssertLaterAppliedLocalHeight(
        string sourceProperty, string height, string nativeRule, bool localGeometry, string nativeHeight)
    {
        const string geometry = """ fo:margin-right="0.25in" fo:text-indent="-0.05in" style:auto-text-indent="false" fo:margin-top="0.1in" fo:margin-bottom="0.15in" style:contextual-spacing="true" """;
        var line = $$"""{{sourceProperty}}="{{height}}" """;
        var later = await LaterAppliedStyleProperties(line + (localGeometry ? geometry : ""));
        Assert.Null(Value(later, "keepNext"));
        Assert.Null(Value(later, "keepLines"));
        Assert.Equal(localGeometry ? "1" : null, Value(later, "contextualSpacing"));
        var properties = later.Element(W + "pPr");
        var spacing = properties?.Element(W + "spacing");
        Assert.Equal(nativeRule, (string?)spacing?.Attribute(W + "lineRule"));
        Assert.Equal(nativeHeight, (string?)spacing?.Attribute(W + "line"));
        Assert.Equal(localGeometry ? "144" : null, (string?)spacing?.Attribute(W + "before"));
        Assert.Equal(localGeometry ? "216" : null, (string?)spacing?.Attribute(W + "after"));
        var ind = properties?.Element(W + "ind");
        Assert.Null((string?)ind?.Attribute(W + "left"));
        Assert.Equal(localGeometry ? "360" : null, (string?)ind?.Attribute(W + "right"));
        Assert.Equal(localGeometry ? "72" : null, (string?)ind?.Attribute(W + "hanging"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NamedPaginationKeepsAuthoredLatinSizeAndDirectOverridesIndependent(bool explicitSizeOwner)
    {
        const string body = """
            <text:p text:style-name="Deep">Plain <text:span text:style-name="Equal">EqualSize</text:span>
              <text:span text:style-name="Large">LargeSize</text:span>
              <text:span text:style-name="Face">FaceOnly</text:span></text:p>
            <text:p>DefaultText</text:p>
            """;
        const string automatic = """
            <style:style style:name="Equal" style:family="text"><style:text-properties fo:font-size="12pt"/></style:style>
            <style:style style:name="Large" style:family="text"><style:text-properties fo:font-size="16pt"/></style:style>
            <style:style style:name="Face" style:family="text"><style:text-properties fo:font-family="Liberation Mono"/></style:style>
            """;
        const string later = """
            <style:style style:name="LaterExact" style:family="paragraph" style:parent-style-name="Deep">
              <style:paragraph-properties fo:line-height="0.2in"/>
            </style:style>
            <style:style style:name="LaterMinimum" style:family="paragraph" style:parent-style-name="Deep">
              <style:paragraph-properties style:line-height-at-least="0.2in"/>
            </style:style>
            """;
        var keepStyles = SplitKeeps(nextFar: true);
        if (explicitSizeOwner)
        {
            keepStyles = keepStyles.Replace("fo:widows=\"0\"/>", """
                fo:widows="0"/><style:text-properties fo:font-size="12pt"/>
                """, StringComparison.Ordinal);
        }
        var (chain, _) = PlainKeepPath(3);
        chain = WithIntermediateProperties(chain, "fo:margin-left=\"0.2in\"");
        using var source = Package(body, automatic, Styles(keepStyles + chain + later));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");

        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var story = Read(zip, "word/document.xml");
        string? Size(XElement node) => (string?)node.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");
        XElement Run(string token) => Assert.Single(story.Descendants(W + "r"),
            run => run.Element(W + "t")?.Value.Trim() == token);

        Assert.Equal("24", Size(Style(styles, "Owner")));
        foreach (var style in new[] { "Intermediate", "Deep", "LaterExact", "LaterMinimum" })
        { Assert.Equal(explicitSizeOwner ? null : "24", Size(Style(styles, style))); }
        Assert.Equal(explicitSizeOwner ? null : "24", Size(Run("Plain")));
        Assert.Equal("24", Size(Run("EqualSize")));
        Assert.Equal("32", Size(Run("LargeSize")));
        Assert.Equal(explicitSizeOwner ? null : "24", Size(Run("FaceOnly")));
        Assert.Equal("Liberation Mono", (string?)Run("FaceOnly").Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii"));
        Assert.Equal("24", Size(Run("DefaultText")));
        Assert.Equal("exact", (string?)Style(styles, "LaterExact").Descendants(W + "spacing").Single().Attribute(W + "lineRule"));
        Assert.Equal("atLeast", (string?)Style(styles, "LaterMinimum").Descendants(W + "spacing").Single().Attribute(W + "lineRule"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NamedPaginationUsesNativeNormalForWriterDefaultLatinSize(bool contextualSibling)
        => AssertWriterDefaultLatinSize(contextualSibling, hasAuthoredNormal: false);

    [Fact]
    public Task ContextualWriterPaginationKeepsCustomStandardWhenNormalAlreadyExists()
        => AssertWriterDefaultLatinSize(contextualSibling: true, hasAuthoredNormal: true);

    private static async Task AssertWriterDefaultLatinSize(bool contextualSibling, bool hasAuthoredNormal)
    {
        const string body = """
            <text:p text:style-name="Standard">EarlyDefaultPeer <text:span text:style-name="Explicit">EarlyExplicitSize</text:span>
              <text:span text:style-name="Face">EarlyFaceOnly</text:span></text:p>
            <text:p text:style-name="Deep">Plain <text:span text:style-name="Explicit">ExplicitSize</text:span></text:p>
            <text:p text:style-name="Standard">DefaultPeer</text:p>
            """;
        const string automatic = """
            <style:style style:name="Explicit" style:family="text"><style:text-properties fo:font-size="12pt"/></style:style>
            <style:style style:name="Face" style:family="text"><style:text-properties fo:font-family="Liberation Mono"/></style:style>
            """;
        const string standard = """
            <style:default-style style:family="paragraph"><style:text-properties fo:font-size="12pt"/></style:default-style>
            <style:style style:name="Standard" style:family="paragraph" style:class="text"/>
            """;
        const string later = """
            <style:style style:name="LaterMinimum" style:family="paragraph" style:parent-style-name="Deep">
              <style:paragraph-properties style:line-height-at-least="0.2in"/>
            </style:style>
            """;
        const string contextual = """
            <style:style style:name="Contextual" style:family="paragraph" style:parent-style-name="Deep">
              <style:paragraph-properties style:contextual-spacing="true"/>
            </style:style>
            """;
        var keepStyles = SplitKeeps(nextFar: true).Replace("style:name=\"Owner\" style:family=\"paragraph\"",
            "style:name=\"Owner\" style:family=\"paragraph\" style:parent-style-name=\"Standard\"", StringComparison.Ordinal);
        var (chain, _) = PlainKeepPath(3);
        chain = WithIntermediateProperties(chain, "fo:margin-left=\"0.2in\"");
        const string authoredNormal = """
            <style:style style:name="Normal" style:family="paragraph">
              <style:text-properties fo:font-size="19pt"/>
            </style:style>
            """;
        var layout = Styles(standard + keepStyles + chain + later + (contextualSibling ? contextual : "")
            + (hasAuthoredNormal ? authoredNormal : ""));
        using var source = Package(body, automatic, layout.Replace("<office:master-styles/>",
            "<office:automatic-styles/><office:master-styles/>", StringComparison.Ordinal));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");

        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(source, output,
            new(contextualSibling ? UnsupportedContentHandling.AllowLossy : UnsupportedContentHandling.Strict),
            budget, sink, CancellationToken.None);
        if (contextualSibling) { Assert.Contains("class", Assert.Single(sink.Diagnostics).Message); }
        else { Assert.Empty(sink.Diagnostics); }
        Assert.Equal(0, budget.Current);
        output.Position = 0;
        using var zip = new ZipArchive(output);
        var styles = Read(zip, "word/styles.xml");
        var story = Read(zip, "word/document.xml");
        string? Size(XElement node) => (string?)node.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");
        XElement Run(string token) => Assert.Single(story.Descendants(W + "r"),
            run => run.Element(W + "t")?.Value.Trim() == token);
        var normal = Style(styles, hasAuthoredNormal ? "Standard" : "Normal");
        Assert.Equal("24", Size(normal));
        Assert.Equal(Id(normal), (string?)Style(styles, "Owner").Element(W + "basedOn")?.Attribute(W + "val"));
        foreach (var name in new[] { "Owner", "Deep", "LaterMinimum" })
        { Assert.Equal(hasAuthoredNormal ? "24" : null, Size(Style(styles, name))); }
        Assert.Equal(hasAuthoredNormal ? "24" : null, Size(Run("Plain")));
        if (hasAuthoredNormal) { Assert.Equal("38", Size(Style(styles, "Normal"))); }
        Assert.Equal("24", Size(Run("ExplicitSize")));
        var peerSize = contextualSibling && !hasAuthoredNormal ? null : "24";
        Assert.Equal(peerSize, Size(Run("EarlyDefaultPeer")));
        Assert.Equal(peerSize, Size(Run("EarlyFaceOnly")));
        Assert.Equal("Liberation Mono", (string?)Run("EarlyFaceOnly").Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii"));
        Assert.Equal("24", Size(Run("EarlyExplicitSize")));
        Assert.Equal(peerSize, Size(Run("DefaultPeer")));
    }

    private static async Task<XElement> LaterAppliedStyleProperties(string properties)
    {
        const string body = """<text:p text:style-name="Deep">deep</text:p>""";
        var (chain, _) = PlainKeepPath(3);
        chain = WithIntermediateProperties(chain, "fo:margin-left=\"0.2in\"");
        var unused = $"""<style:style style:name="Later" style:family="paragraph" style:parent-style-name="Deep"><style:paragraph-properties {properties}/></style:style>""";
        using var source = Package(body, "", Styles(SplitKeeps(nextFar: true) + chain + unused));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        return Style(styles, "Later");
    }

    private static void AssertOnlyIntermediateOwnsLeftIndent(XDocument styles, XElement paragraph, IEnumerable<string> path)
    {
        foreach (var name in path)
        {
            var indent = Style(styles, name).Element(W + "pPr")?.Element(W + "ind");
            Assert.Equal(name == "Intermediate" ? "288" : null, (string?)indent?.Attribute(W + "left"));
        }
        Assert.Null(paragraph.Element(W + "pPr")?.Element(W + "ind"));
    }

    [Theory]
    [InlineData(true, "fo:margin-right=\"0.2in\"", "1", "1")]
    [InlineData(false, "fo:margin-right=\"0.2in\"", "1", "1")]
    [InlineData(true, "fo:keep-with-next=\"auto\"", "0", "1")]
    [InlineData(false, "fo:keep-together=\"auto\"", "1", "0")]
    public async Task ALocallyFormattedSplitOwnerPathRetainsDirectPagination(
        bool nextFar, string local, string nextValue, string linesValue)
    {
        const string body = """<text:p text:style-name="Deep">deep</text:p>""";
        var chain = WithIntermediateProperties(DeepStyleChain, local);
        using var source = Package(body, "", Styles(SplitKeeps(nextFar) + chain));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var paragraph = Paragraph(Read(zip, "word/document.xml"), "deep");
        Assert.Equal(nextValue, Value(paragraph, "keepNext"));
        Assert.Equal(linesValue, Value(paragraph, "keepLines"));
    }

    private static string WithIntermediateProperties(string chain, string properties) =>
        chain.Replace(
            """style:name="Intermediate" style:family="paragraph" style:parent-style-name="Child"/>""",
            $"""
            style:name="Intermediate" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties {properties}/>
            </style:style>
            """, StringComparison.Ordinal);

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public Task DirectNamedChildKeepsLiveWidowAndWesternSizeOwnership(bool attachChild, bool writerProfile)
        => AssertDirectNamedWidowOwnership(attachChild, writerProfile, ownerCount: 0, trailing: null, hanging: null, contextualUse: null, ownerLine: "18pt", ownerLeading: null);

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public Task DirectNamedChildKeepsQualifiedPairedWidowCountsEditable(bool attachChild, int ownerCount)
        => AssertDirectNamedWidowOwnership(attachChild, writerProfile: true, ownerCount, trailing: null, hanging: null, contextualUse: null, ownerLine: "18pt", ownerLeading: null);

    [Theory]
    [InlineData(true, -120)]
    [InlineData(true, 160)]
    [InlineData(false, -120)]
    [InlineData(true, 0)]
    public Task DirectNamedWidowChildKeepsTheEntireIndentGroupWithNamedOwners(bool attachChild, int trailing)
        => AssertDirectNamedWidowOwnership(attachChild, writerProfile: true, ownerCount: 2, trailing, hanging: null, contextualUse: null, ownerLine: "18pt", ownerLeading: null);

    [Theory]
    [InlineData(true, -120, 200, -80)]
    [InlineData(true, 160, 240, -120)]
    [InlineData(false, -120, 200, -80)]
    [InlineData(true, -120, 200, -240)]
    public Task DirectNamedWidowChildKeepsLocalLeadingAndHangingIndents(bool attachChild, int trailing, int left, int firstLine)
        => AssertDirectNamedWidowOwnership(attachChild, writerProfile: true, ownerCount: 2, trailing, (left, firstLine), contextualUse: null, ownerLine: "18pt", ownerLeading: null);

    [Theory]
    [InlineData("authored")]
    [InlineData("automatic")]
    [InlineData("next")]
    [InlineData("unrelated")]
    public Task DirectNamedWidowChildPreservesContextualGrouping(string contextualUse)
        => AssertDirectNamedWidowOwnership(attachChild: true, writerProfile: true, ownerCount: 2,
            trailing: -120, hanging: (200, -80), contextualUse, ownerLine: "18pt", ownerLeading: null);

    [Theory]
    [InlineData(true, "125%", "authored")]
    [InlineData(true, "125%", "automatic")]
    [InlineData(true, "125%", "next")]
    [InlineData(true, "125%", "unrelated")]
    [InlineData(false, "125%", "authored")]
    [InlineData(true, "100%", "authored")]
    [InlineData(true, "80%", "authored")]
    public Task DirectNamedWidowChildPreservesProportionalLineOwnership(bool attachChild, string ownerLine, string contextualUse)
        => AssertDirectNamedWidowOwnership(attachChild, writerProfile: true, ownerCount: 2,
            trailing: -120, hanging: null, contextualUse, ownerLine, ownerLeading: null);

    [Theory]
    [InlineData(true, "authored")]
    [InlineData(true, "automatic")]
    [InlineData(true, "next")]
    [InlineData(true, "unrelated")]
    [InlineData(false, "authored")]
    public Task DirectNamedWidowChildPreservesMinimumLineOwnership(bool attachChild, string contextualUse)
        => AssertDirectNamedWidowOwnership(attachChild, writerProfile: true, ownerCount: 2,
            trailing: -120, hanging: null, contextualUse, ownerLine: "minimum", ownerLeading: null);

    [Theory]
    [InlineData("minimum", -120, 240, -80, "authored")]
    [InlineData("125%", 160, 240, -120, "authored")]
    [InlineData("minimum", -120, 240, -280, "authored")]
    [InlineData("125%", -120, 240, -80, "automatic")]
    public Task DirectNamedWidowChildPreservesLineSpacingWithLocalHangingIndents(
        string ownerLine, int trailing, int left, int firstLine, string contextualUse)
        => AssertDirectNamedWidowOwnership(attachChild: true, writerProfile: true, ownerCount: 2,
            trailing, hanging: (left, firstLine), contextualUse, ownerLine, ownerLeading: null);

    [Theory]
    [InlineData("18pt", -120, 240, -80)]
    [InlineData("minimum", -120, 240, -80)]
    [InlineData("125%", -120, 240, -80)]
    [InlineData("minimum", -120, 240, -280)]
    public Task DirectNamedWidowChildPreservesHangingIndentWithInheritedLeadingIndent(
        string ownerLine, int trailing, int ownerLeading, int firstLine)
        => AssertDirectNamedWidowOwnership(attachChild: true, writerProfile: true, ownerCount: 2,
            trailing, hanging: (null, firstLine), contextualUse: "authored", ownerLine, ownerLeading);

    [Theory]
    [InlineData("18pt", -120, null)]
    [InlineData("minimum", 160, 0)]
    [InlineData("125%", -120, 120)]
    public Task DirectNamedWidowChildKeepsLeadingIndentWithLocalFirstLine(
        string ownerLine, int trailing, int? firstLine)
        => AssertDirectNamedWidowOwnership(attachChild: true, writerProfile: true, ownerCount: 2,
            trailing, firstLine is { } first ? (null, first) : null, contextualUse: "authored",
            ownerLine, ownerLeading: 240);

    private static string? Line(XElement node) => (string?)node.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line");
    private static XElement? Indent(XElement node) => node.Element(W + "pPr")?.Element(W + "ind");
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NamedWidowPathKeepsContextualMarginsAndFirstLineWithTheChild(bool contextual)
    {
        var flag = contextual ? "true" : "false";
        using var source = Package("""
            <text:p text:style-name="Child">first</text:p>
            <text:p text:style-name="Child">second</text:p>
            """, "", Styles($"""
            <style:style style:name="Base" style:family="paragraph"/>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:keep-with-next="always" fo:orphans="2" fo:widows="2" fo:margin-left="12pt" fo:line-height="24pt"/>
              <style:text-properties fo:font-size="21pt"/>
            </style:style>
            <style:style style:name="Trailing" style:family="paragraph" style:parent-style-name="Owner">
              <style:paragraph-properties fo:margin-right="-6pt"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Trailing">
              <style:paragraph-properties fo:keep-together="always" fo:text-indent="4pt" style:auto-text-indent="false"
                fo:margin-top="9pt" fo:margin-bottom="5pt" style:contextual-spacing="{flag}"/>
            </style:style>
            """));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");

        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var definitions = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(definitions, "Owner");
        var trailing = Style(definitions, "Trailing");
        var child = Style(definitions, "Child");
        Assert.Equal("42", Size(owner));
        Assert.Equal("1", Value(owner, "widowControl"));
        Assert.Equal(240, (int?)Indent(owner)?.Attribute(W + "left"));
        Assert.Equal(Id(owner), (string?)trailing.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(-120, (int?)Indent(trailing)?.Attribute(W + "right"));
        Assert.Equal(Id(trailing), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(80, (int?)Indent(child)?.Attribute(W + "firstLine"));
        var properties = child.Element(W + "pPr");
        var margin = properties?.Element(W + "spacing");
        Assert.Equal(180, (int?)margin?.Attribute(W + "before"));
        Assert.Equal(100, (int?)margin?.Attribute(W + "after"));
        Assert.Equal(contextual ? "1" : "0", Value(child, "contextualSpacing"));
        Assert.Null(Value(child, "widowControl"));
        Assert.Null(Size(child));
        foreach (var text in new[] { "first", "second" })
        {
            var paragraph = Paragraph(document, text);
            var direct = paragraph.Element(W + "pPr");
            Assert.Equal(Id(child), Value(paragraph, "pStyle"));
            Assert.Null(direct?.Element(W + "spacing"));
            Assert.Null(direct?.Element(W + "contextualSpacing"));
            Assert.Null(Indent(paragraph));
            Assert.Null(Value(paragraph, "widowControl"));
        }
    }

    [Theory]
    [InlineData(18, 0, true)]
    [InlineData(7, 0, false)]
    [InlineData(18, 5, false)]
    public Task DirectBeforeMarginCanShareNamedWidowAndIndentOwners(int before, int after, bool sharesOwner)
        => AssertDirectMarginWithNamedWidowOwners(before, after, namedBefore: 7, namedAfter: after, sharesOwner);

    [Theory]
    [InlineData(0, 18, true)]
    [InlineData(0, 7, false)]
    [InlineData(5, 18, false)]
    public Task DirectAfterMarginCanShareNamedWidowAndIndentOwners(int before, int after, bool sharesOwner)
        => AssertDirectMarginWithNamedWidowOwners(before, after, namedBefore: before, namedAfter: 7, sharesOwner);

    [Theory]
    [InlineData(15, 18, true)]
    [InlineData(9, 18, false)]
    [InlineData(15, 7, false)]
    public Task DirectMarginPairCanShareNamedWidowAndIndentOwners(int before, int after, bool sharesOwner)
        => AssertDirectMarginWithNamedWidowOwners(before, after, namedBefore: 9, namedAfter: 7, sharesOwner);

    private static async Task AssertDirectMarginWithNamedWidowOwners(int before, int after, int namedBefore, int namedAfter, bool sharesOwner)
    {
        using var source = Package("""
            <text:p text:style-name="Child">named</text:p>
            <text:p text:style-name="Direct">local margin</text:p>
            """, $"""
            <style:style style:name="Direct" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties fo:margin-top="{before}pt" fo:margin-bottom="{after}pt" style:contextual-spacing="false"/>
            </style:style>
            """, Styles($"""
            <style:style style:name="Base" style:family="paragraph"/>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:keep-with-next="always" fo:orphans="2" fo:widows="2" fo:margin-left="12pt" fo:line-height="24pt"/>
              <style:text-properties fo:font-size="21pt"/>
            </style:style>
            <style:style style:name="Trailing" style:family="paragraph" style:parent-style-name="Owner">
              <style:paragraph-properties fo:margin-right="-6pt"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Trailing">
              <style:paragraph-properties fo:keep-together="always" fo:margin-top="{namedBefore}pt" fo:margin-bottom="{namedAfter}pt"
                style:contextual-spacing="false"/>
            </style:style>
            """));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");

        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var definitions = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var named = Paragraph(document, "named");
        var direct = Paragraph(document, "local margin");
        var child = Style(definitions, "Child");
        Assert.Equal(Id(child), Value(named, "pStyle"));
        Assert.Null(named.Element(W + "pPr")?.Element(W + "spacing"));
        if (sharesOwner)
        {
            Assert.Equal(Id(child), Value(direct, "pStyle"));
            var spacing = direct.Element(W + "pPr")?.Element(W + "spacing");
            Assert.Equal(20 * before, (int?)spacing?.Attribute(W + "before"));
            Assert.Equal(20 * after, (int?)spacing?.Attribute(W + "after"));
            Assert.Null(Line(direct));
            Assert.Null(Indent(direct));
            Assert.Null(Value(direct, "widowControl"));
            Assert.Null(Size(child));
            Assert.Equal("42", Size(Style(definitions, "Owner")));
            Assert.Equal("480", Line(Style(definitions, "Owner")));
            Assert.Equal(-120, (int?)Indent(Style(definitions, "Trailing"))?.Attribute(W + "right"));
            Assert.Empty(direct.Descendants(W + "sz"));
        }
        else
        {
            Assert.Equal(Id(Style(definitions, "Direct")), Value(direct, "pStyle"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedContextualSiblingsKeepIndependentWidowAndIndentOwners(bool includeContextualReset)
    {
        const string body = """
            <text:p text:style-name="FirstChild">first named</text:p>
            <text:p text:style-name="FirstLocal">first automatic</text:p>
            <text:p text:style-name="SecondChild">second named</text:p>
            <text:p text:style-name="SecondLocal">second automatic</text:p>
            """;
        const string contextualReset = """
            <text:p text:style-name="FirstReset">first reset</text:p>
            """;
        const string resetStyle = """
            <style:style style:name="FirstReset" style:family="paragraph" style:parent-style-name="FirstChild">
              <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="5pt" style:contextual-spacing="false"/>
            </style:style>
            """;
        using var source = Package(body + (includeContextualReset ? contextualReset : ""),
            Local("First", 11, 5) + Local("Second", 10, 4) + (includeContextualReset ? resetStyle : ""),
            Styles("""<style:style style:name="Base" style:family="paragraph"/>"""
                + NamedChain("First", 21, 12, -6, 9, 5, 4)
                + NamedChain("Second", 17, 10, 6, 7, 4, 3)));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");

        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var definitions = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        CheckChain("Second", "second", 34, 200, 120, 60, 200, 80);
        if (!includeContextualReset)
        {
            CheckChain("First", "first", 42, 240, -120, 80, 220, 100);
        }
        else
        {
            var named = Paragraph(document, "first named");
            var automatic = Paragraph(document, "first automatic");
            var reset = Paragraph(document, "first reset");
            Assert.Equal(Value(named, "pStyle"), Value(automatic, "pStyle"));
            Assert.NotEqual(Id(Style(definitions, "FirstChild")), Value(named, "pStyle"));
            Assert.NotEqual(Value(named, "pStyle"), Value(reset, "pStyle"));
            Assert.Equal("0", Value(reset, "contextualSpacing"));
            Assert.Equal(240, (int?)Indent(named)?.Attribute(W + "left"));
        }

        void CheckChain(string prefix, string marker, int size, int leading, int trailing, int firstLine, int before, int after)
        {
            var owner = Style(definitions, prefix + "Owner");
            var spacer = Style(definitions, prefix + "Spacer");
            var child = Style(definitions, prefix + "Child");
            Assert.Equal(size, (int?)owner.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val"));
            Assert.Equal(leading, (int?)Indent(owner)?.Attribute(W + "left"));
            Assert.Equal(Id(owner), (string?)spacer.Element(W + "basedOn")?.Attribute(W + "val"));
            Assert.Equal(trailing, (int?)Indent(spacer)?.Attribute(W + "right"));
            Assert.Equal(Id(spacer), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
            Assert.Equal(firstLine, (int?)Indent(child)?.Attribute(W + "firstLine"));
            Assert.Equal("1", Value(child, "contextualSpacing"));
            var named = Paragraph(document, marker + " named");
            var automatic = Paragraph(document, marker + " automatic");
            foreach (var paragraph in new[] { named, automatic })
            {
                Assert.Equal(Id(child), Value(paragraph, "pStyle"));
                Assert.Null(Indent(paragraph));
                Assert.Null(Value(paragraph, "widowControl"));
                Assert.Null(Line(paragraph));
                Assert.Empty(paragraph.Descendants(W + "sz"));
            }
            Assert.Null(Value(named, "contextualSpacing"));
            Assert.Null(named.Element(W + "pPr")?.Element(W + "spacing"));
            Assert.Equal("1", Value(automatic, "contextualSpacing"));
            var margins = automatic.Element(W + "pPr")?.Element(W + "spacing");
            Assert.Equal(before, (int?)margins?.Attribute(W + "before"));
            Assert.Equal(after, (int?)margins?.Attribute(W + "after"));
        }

        static string Local(string prefix, int before, int after) => $"""
            <style:style style:name="{prefix}Local" style:family="paragraph" style:parent-style-name="{prefix}Child">
              <style:paragraph-properties fo:margin-top="{before}pt" fo:margin-bottom="{after}pt" style:contextual-spacing="true"/>
            </style:style>
            """;

        static string NamedChain(string prefix, int size, int left, int right, int before, int after, int firstLine) => $"""
            <style:style style:name="{prefix}Owner" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:keep-with-next="always" fo:orphans="2" fo:widows="2" fo:margin-left="{left}pt" fo:line-height="24pt"/>
              <style:text-properties fo:font-size="{size}pt"/>
            </style:style>
            <style:style style:name="{prefix}Spacer" style:family="paragraph" style:parent-style-name="{prefix}Owner">
              <style:paragraph-properties fo:margin-right="{right}pt"/>
            </style:style>
            <style:style style:name="{prefix}Child" style:family="paragraph" style:parent-style-name="{prefix}Spacer">
              <style:paragraph-properties fo:keep-together="always" fo:text-indent="{firstLine}pt" style:auto-text-indent="false"
                fo:margin-top="{before}pt" fo:margin-bottom="{after}pt" style:contextual-spacing="true"/>
            </style:style>
            """;
    }

    private static string? Size(XElement node) => (string?)node.Element(W + "rPr")?.Element(W + "sz")?.Attribute(W + "val");

    [Theory]
    [InlineData(1, "18pt", false)]
    [InlineData(1, "minimum", true)]
    [InlineData(2, "125%", false)]
    public async Task NamedWidowAndIndentOwnerRemainsLiveThroughPlainIntermediateStyles(
        int intermediateCount, string spacing, bool intermediateOwnsLeading)
    {
        var line = spacing == "minimum" ? """style:line-height-at-least="28pt" """ : $"""fo:line-height="{spacing}" """;
        var intermediates = new StringBuilder();
        var parent = "Owner";
        for (var i = 0; i < intermediateCount; i++)
        {
            var name = $"Intermediate{i}";
            var local = intermediateOwnsLeading ? """<style:paragraph-properties fo:margin-left="10pt"/>""" : "";
            intermediates.Append($"""
                <style:style style:name="{name}" style:family="paragraph" style:parent-style-name="{parent}">{local}</style:style>
                """);
            parent = name;
        }
        using var source = Package("""
            <text:p text:style-name="Used">first</text:p>
            <text:p text:style-name="Deep">inherits</text:p>
            """, "", Styles($"""
            <style:style style:name="Base" style:family="paragraph"/>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:keep-with-next="always" fo:orphans="2" fo:widows="2" fo:margin-left="12pt" {line}/>
              <style:text-properties fo:font-size="19pt"/>
            </style:style>
            {intermediates}
            <style:style style:name="Used" style:family="paragraph" style:parent-style-name="{parent}">
              <style:paragraph-properties fo:keep-together="always" fo:margin-right="-6pt" fo:text-indent="4pt" style:auto-text-indent="false"/>
            </style:style>
            <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Used">
              <style:paragraph-properties fo:line-height="80%"/>
            </style:style>
            """));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");

        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var definitions = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(definitions, "Owner");
        var nativeParent = owner;
        Assert.Equal(240, (int?)Indent(owner)?.Attribute(W + "left"));
        Assert.Equal("1", Value(owner, "widowControl"));
        Assert.Equal("38", Size(owner));
        for (var i = 0; i < intermediateCount; i++)
        {
            var intermediate = Style(definitions, $"Intermediate{i}");
            Assert.Equal(Id(nativeParent), (string?)intermediate.Element(W + "basedOn")?.Attribute(W + "val"));
            Assert.Equal(intermediateOwnsLeading ? 200 : null, (int?)Indent(intermediate)?.Attribute(W + "left"));
            Assert.Equal(intermediateOwnsLeading ? "1" : null, Value(intermediate, "widowControl"));
            Assert.Equal(intermediateOwnsLeading ? "38" : null, Size(intermediate));
            if (!intermediateOwnsLeading) { Assert.Null(Line(intermediate)); }
            nativeParent = intermediate;
        }
        var child = Style(definitions, "Used");
        Assert.Equal(Id(nativeParent), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(-120, (int?)Indent(child)?.Attribute(W + "right"));
        Assert.Equal(80, (int?)Indent(child)?.Attribute(W + "firstLine"));
        var first = Paragraph(document, "first");
        Assert.Equal(intermediateOwnsLeading ? 200 : null, (int?)Indent(first)?.Attribute(W + "left"));
        Assert.Equal(intermediateOwnsLeading ? "1" : null, Value(first, "widowControl"));
        Assert.Equal(intermediateOwnsLeading ? "38" : null, Size(first.Elements(W + "r").Single()));
        Assert.Equal("192", Line(Style(definitions, "Deep")));
    }

    [Theory]
    [InlineData("18pt", -6, 4, false, false)]
    [InlineData("minimum", 9, -4, false, false)]
    [InlineData("125%", -6, 6, true, false)]
    [InlineData("minimum", 9, -4, false, true)]
    [InlineData("minimum", 9, -11, false, true)]
    [InlineData("18pt", 9, -4, false, true)]
    public Task NamedWidowAndIndentOwnersKeepThreeIndependentBindings(
        string spacing, int trailing, int firstLine, bool plainIntermediate, bool mixedIntermediate)
        => AssertNamedWidowAndIndentOwners(spacing, trailing, firstLine, plainIntermediate, mixedIntermediate ? 10 : null,
            ownerHasLeading: true, intermediateFirstLine: null, expectLiveIndents: null, hasNamedDescendant: true, localLine: "", localLineValue: null);

    [Fact]
    public Task NamedWidowAndIndentOwnersKeepBothSidesWithoutARootIndent()
        => AssertNamedWidowAndIndentOwners("minimum", 9, -4, plainIntermediate: false, mixedLeading: 10, ownerHasLeading: false,
            intermediateFirstLine: null, expectLiveIndents: null, hasNamedDescendant: true, localLine: "", localLineValue: null);

    [Theory]
    [InlineData(true, 5)]
    [InlineData(false, 5)]
    [InlineData(true, -4)]
    [InlineData(true, 0)]
    public Task NamedWidowOutdentRequiresAnIndentedFirstLine(
        bool ownerHasLeading, int firstLine)
        => AssertNamedWidowAndIndentOwners("minimum", 9, firstLine, plainIntermediate: false, mixedLeading: -6, ownerHasLeading,
            intermediateFirstLine: null, expectLiveIndents: null, hasNamedDescendant: true, localLine: "", localLineValue: null);

    [Theory]
    [InlineData(true, "minimum", 12, 0, true)]
    [InlineData(false, "minimum", 12, 0, true)]
    [InlineData(true, "minimum", 0, 0, false)]
    [InlineData(true, "minimum", -12, 0, false)]
    [InlineData(true, "minimum", 12, 4, false)]
    [InlineData(true, "18pt", 12, 0, false)]
    public Task NamedWidowOutdentKeepsAZeroResetOfAPositiveParentFirstLine(
        bool ownerHasLeading, string spacing, int intermediateFirstLine, int firstLine, bool expectLiveIndents)
        => AssertNamedWidowAndIndentOwners(spacing, 9, firstLine, plainIntermediate: false, mixedLeading: -6,
            ownerHasLeading, intermediateFirstLine, expectLiveIndents, hasNamedDescendant: true, localLine: "", localLineValue: null);

    [Theory]
    [InlineData(true, "minimum", 36, true)]
    [InlineData(false, "minimum", 36, true)]
    [InlineData(true, "minimum", 28, false)]
    public Task NamedWidowOutdentKeepsADistinctLocalMinimum(bool ownerHasLeading, string rule, int points, bool live)
        => AssertNamedWidowAndIndentOwners("minimum", 9, 5, plainIntermediate: false, mixedLeading: -6,
            ownerHasLeading, intermediateFirstLine: null, expectLiveIndents: live, hasNamedDescendant: true,
            localLine: rule == "minimum" ? $"""style:line-height-at-least="{points}pt" """ : $"""fo:line-height="{points}pt" """,
            localLineValue: points * 20);

    [Theory]
    [InlineData(true, 36, true)]
    [InlineData(false, 36, true)]
    [InlineData(true, 28, false)]
    public Task NamedWidowOutdentKeepsADistinctLocalFixedHeight(bool ownerHasLeading, int points, bool live)
        => AssertNamedWidowAndIndentOwners("minimum", 9, 5, plainIntermediate: false, mixedLeading: -6,
            ownerHasLeading, intermediateFirstLine: null, expectLiveIndents: live, hasNamedDescendant: true,
            localLine: $"""fo:line-height="{points}pt" """, localLineValue: points * 20);

    [Theory]
    [InlineData(true, -5, 36, false, true)]
    [InlineData(false, -5, 36, false, true)]
    [InlineData(true, -5, 28, false, false)]
    [InlineData(true, -16, 36, false, false)]
    [InlineData(true, -5, 36, true, false)]
    public Task NamedWidowHangingIndentKeepsADistinctLocalFixedHeight(
        bool ownerHasLeading, int firstLine, int points, bool hasNamedDescendant, bool live)
        => AssertNamedWidowAndIndentOwners("minimum", 9, firstLine, plainIntermediate: false, mixedLeading: 15,
            ownerHasLeading, intermediateFirstLine: null, expectLiveIndents: live, hasNamedDescendant,
            localLine: $"""fo:line-height="{points}pt" """, localLineValue: points * 20);

    private static async Task AssertNamedWidowAndIndentOwners(string spacing, int trailing, int firstLine,
        bool plainIntermediate, int? mixedLeading, bool ownerHasLeading, int? intermediateFirstLine, bool? expectLiveIndents,
        bool hasNamedDescendant, string localLine, int? localLineValue)
    {
        var ownerLeading = ownerHasLeading ? """fo:margin-left="12pt" """ : "";
        var line = spacing == "minimum"
            ? """style:line-height-at-least="28pt" """ : $"""fo:line-height="{spacing}" """;
        var intermediateLeading = mixedLeading is null ? "" : $"""fo:margin-left="{mixedLeading}pt" """;
        var intermediateOffset = intermediateFirstLine is { } offset
            ? $"""fo:text-indent="{offset}pt" style:auto-text-indent="false" """
            : "";
        var usesNamedIndents = expectLiveIndents ?? (mixedLeading is null || spacing == "minimum"
            && (mixedLeading < 0 ? firstLine > 0 : firstLine >= -mixedLeading));
        var intermediate = plainIntermediate
            ? """<style:style style:name="Intermediate" style:family="paragraph" style:parent-style-name="Trailing"/>""" : "";
        var parent = plainIntermediate ? "Intermediate" : "Trailing";
        var ratioParent = hasNamedDescendant ? "Used" : parent;
        using var source = Package("""
            <text:p text:style-name="Used">first</text:p>
            <text:p text:style-name="Deep">inherits</text:p>
            """, "", Styles($"""
            <style:style style:name="Base" style:family="paragraph"/>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:keep-with-next="always" fo:orphans="2" fo:widows="2" {ownerLeading}{line}/>
              <style:text-properties fo:font-size="19pt"/>
            </style:style>
            <style:style style:name="Trailing" style:family="paragraph" style:parent-style-name="Owner">
              <style:paragraph-properties {intermediateLeading}{intermediateOffset}fo:margin-right="{trailing}pt"/>
            </style:style>
            {intermediate}
            <style:style style:name="Used" style:family="paragraph" style:parent-style-name="{parent}">
              <style:paragraph-properties fo:keep-together="always" fo:text-indent="{firstLine}pt" style:auto-text-indent="false" {localLine}/>
            </style:style>
            <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="{ratioParent}">
              <style:paragraph-properties fo:line-height="80%"/>
            </style:style>
            """));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");

        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var definitions = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(definitions, "Owner");
        var trailingOwner = Style(definitions, "Trailing");
        var firstLineOwner = Style(definitions, "Used");
        Assert.Equal(ownerHasLeading ? 240 : null, (int?)Indent(owner)?.Attribute(W + "left"));
        Assert.Equal("38", Size(owner));
        Assert.Equal("1", Value(owner, "widowControl"));
        Assert.Null(Indent(owner)?.Attribute(W + "right"));

        Assert.Equal(trailing * 20, (int?)Indent(trailingOwner)?.Attribute(W + "right"));
        Assert.Equal(mixedLeading * 20, (int?)Indent(trailingOwner)?.Attribute(W + "left"));
        var intermediateFirst = intermediateFirstLine < 0 ? "hanging" : "firstLine";
        Assert.Equal(intermediateFirstLine is { } points ? Math.Abs(points) * 20 : (int?)null,
            (int?)Indent(trailingOwner)?.Attribute(W + intermediateFirst));
        Assert.Equal(usesNamedIndents ? null : "38", Size(trailingOwner));
        Assert.Equal(Id(owner), BasedOn(trailingOwner));
        if (plainIntermediate) { Assert.Equal(Id(trailingOwner), BasedOn(Style(definitions, "Intermediate"))); }

        Assert.Equal(Id(Style(definitions, parent)), BasedOn(firstLineOwner));
        Assert.Equal(usesNamedIndents ? null : trailing * 20, (int?)Indent(firstLineOwner)?.Attribute(W + "right"));
        Assert.Equal(Math.Abs(firstLine) * 20, (int?)Indent(firstLineOwner)?.Attribute(W + (firstLine < 0 ? "hanging" : "firstLine")));
        Assert.Equal(usesNamedIndents ? null : "1", Value(firstLineOwner, "widowControl"));
        Assert.Equal(usesNamedIndents ? null : "38", Size(firstLineOwner));
        var first = Paragraph(document, "first");
        if (localLineValue is { } ownLine) { Assert.Equal(ownLine, (int?)firstLineOwner.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line")); }
        if (usesNamedIndents)
        {
            if (localLineValue is not null)
            {
                var rule = localLine.StartsWith("style:line-height-at-least", StringComparison.Ordinal) ? "atLeast" : "exact";
                Assert.Equal(rule, (string?)firstLineOwner.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "lineRule"));
                Assert.Null(Line(trailingOwner));
                Assert.Null(Line(first));
            }
            Assert.Null(Indent(first));
            Assert.Null(Value(first, "widowControl"));
            Assert.Null(Size(first.Elements(W + "r").Single()));
        }
        Assert.Equal("192", Line(Style(definitions, "Deep")));

        static string? BasedOn(XElement node) => (string?)node.Element(W + "basedOn")?.Attribute(W + "val");
    }

    private static async Task AssertDirectNamedWidowOwnership(bool attachChild, bool writerProfile, int ownerCount,
        int? trailing, (int? Left, int FirstLine)? hanging, string? contextualUse, string ownerLine, int? ownerLeading)
    {
        var right = trailing is { } twips
            ? FormattableString.Invariant($" fo:margin-right=\"{twips / 20}pt\"") : "";
        var ownerIndent = Leading(ownerLeading);
        var fixedGeometry = hanging is { } own
            ? Leading(own.Left) + FormattableString.Invariant($" fo:text-indent=\"{own.FirstLine / 20}pt\" style:auto-text-indent=\"false\"") : "";
        var context = contextualUse is null ? "" : """ style:contextual-spacing="true" """;
        var next = contextualUse == "next" ? """ style:next-style-name="LocalIndent" """ : "";
        var peerContextual = contextualUse == "unrelated" ? context : "";
        var ownerLineAttribute = ownerLine == "minimum"
            ? """style:line-height-at-least="28pt" """ : $"""fo:line-height="{ownerLine}" """;
        var styles = $"""
            <style:style style:name="Base" style:family="paragraph"/>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:keep-with-next="always" fo:orphans="{ownerCount}" fo:widows="{ownerCount}"{ownerIndent} {ownerLineAttribute}/>
              <style:text-properties fo:font-size="19pt"/>
            </style:style>
            <style:style style:name="Used" style:family="paragraph" style:parent-style-name="Owner">
              <style:paragraph-properties fo:keep-together="always"{right}{fixedGeometry}/>
            </style:style>
            <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Used">
              <style:paragraph-properties fo:margin-left="0.2in" fo:line-height="80%"/>
            </style:style>
            <style:style style:name="LocalIndent" style:family="paragraph" style:parent-style-name="Deep"{next}>
              <style:paragraph-properties fo:margin-right="-18pt" fo:text-indent="-3.6pt" style:auto-text-indent="false"{context}/>
            </style:style>
            <style:style style:name="Peer" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:orphans="0" fo:widows="0"{peerContextual}/>
              <style:text-properties fo:font-size="12pt"/>
            </style:style>
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Deep">
              <style:paragraph-properties fo:orphans="2" fo:widows="2"/>
              <style:text-properties fo:font-size="19pt"/>
            </style:style>
            """;
        var automatic = """
            <style:style style:name="Equal" style:family="text">
              <style:text-properties fo:font-size="19pt"/>
            </style:style>
            """;
        var additional = "";
        if (contextualUse is "automatic" or "unrelated")
        {
            var aliasParent = contextualUse == "automatic" ? "LocalIndent" : "Peer";
            automatic += $"""
                <style:style style:name="AliasUser" style:family="paragraph" style:parent-style-name="{aliasParent}">
                  <style:paragraph-properties style:contextual-spacing="true"/>
                </style:style>
                """;
            additional = """<text:p text:style-name="AliasUser">alias user</text:p>""";
        }
        var first = attachChild ? "Used" : "Owner";
        using var source = Package($"""
            <text:p text:style-name="{first}">first</text:p>
            <text:p text:style-name="Deep">inherits<text:line-break/><text:span text:style-name="Equal">explicit</text:span></text:p>
            <text:p text:style-name="LocalIndent">local geometry</text:p>
            <text:p text:style-name="Local">local</text:p>
            <text:p text:style-name="Peer">peer</text:p>
            {additional}
            """, automatic, Styles(styles));
        if (writerProfile) { MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>"); }

        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var definitions = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var child = Style(definitions, "Used");
        var deep = Style(definitions, "Deep");
        var recipient = Paragraph(document, "inherits");
        var live = attachChild && writerProfile && ownerCount is 0 or 2 && trailing != 0
            && (hanging is not { } group || group.FirstLine >= -(group.Left ?? ownerLeading))
            && contextualUse is not ("automatic" or "next") && ownerLine is "18pt" or "125%" or "minimum";
        var ownerWidow = ownerCount == 2 ? "1" : "0";
        Assert.Equal(live ? null : ownerWidow, Value(child, "widowControl"));
        Assert.Equal(live ? null : ownerWidow, Value(deep, "widowControl"));
        Assert.Equal(live ? null : ownerWidow, Value(recipient, "widowControl"));
        Assert.Equal(ownerWidow, Value(Style(definitions, "Owner"), "widowControl"));
        if (ownerLeading is { } leading)
        {
            Assert.Equal(leading, (int?)Indent(Style(definitions, "Owner"))?.Attribute(W + "left"));
            Assert.Equal(live ? null : leading, (int?)Indent(Paragraph(document, "first"))?.Attribute(W + "left"));
        }
        if (ownerLeading is not null || ownerLine is "125%" or "minimum")
        {
            var (ownerSpacing, lineRule) = ownerLine switch
            {
                "minimum" => ("560", "atLeast"),
                "18pt" => ("360", "exact"),
                _ => ("300", "auto")
            };
            Assert.Equal(ownerSpacing, Line(Style(definitions, "Owner")));
            Assert.Equal(lineRule,
                (string?)Style(definitions, "Owner").Descendants(W + "spacing").Single().Attribute(W + "lineRule"));
            Assert.Equal(live ? null : ownerSpacing, Line(child));
            if (attachChild) { Assert.Equal(live ? null : ownerSpacing, Line(Paragraph(document, "first"))); }
            Assert.Equal("192", Line(Style(definitions, "LocalIndent")) ?? Line(deep));
        }
        Assert.Equal(Id(deep), Value(recipient, "pStyle"));
        Assert.Equal("192", (string?)deep.Descendants(W + "spacing").Single().Attribute(W + "line"));
        Assert.Equal("288", (string?)deep.Descendants(W + "ind").Single().Attribute(W + "left"));
        if (trailing is { } indent)
        {
            Assert.Equal(indent, (int?)Indent(child)?.Attribute(W + "right"));
            Assert.Equal(live ? null : indent, (int?)Indent(deep)?.Attribute(W + "right"));
            Assert.Equal(live ? null : indent, (int?)Indent(recipient)?.Attribute(W + "right"));
            Assert.Equal(live ? null : 288, (int?)Indent(recipient)?.Attribute(W + "left"));
            Assert.Equal(live || !attachChild ? null : indent, (int?)Indent(Paragraph(document, "first"))?.Attribute(W + "right"));
            var localGeometry = Style(definitions, "LocalIndent");
            Assert.Equal(-360, (int?)Indent(localGeometry)?.Attribute(W + "right"));
            Assert.Equal(72, (int?)Indent(localGeometry)?.Attribute(W + "hanging"));
            Assert.Equal(live ? null : -360, (int?)Indent(Paragraph(document, "local geometry"))?.Attribute(W + "right"));
            if (hanging is { } local)
            {
                Assert.Equal(local.Left ?? (live ? null : ownerLeading), (int?)Indent(child)?.Attribute(W + "left"));
                var attribute = W + (local.FirstLine < 0 ? "hanging" : "firstLine");
                var amount = Math.Abs(local.FirstLine);
                Assert.Equal(amount, (int?)Indent(child)?.Attribute(attribute));
                Assert.Equal(live ? null : amount, (int?)Indent(deep)?.Attribute(attribute));
                Assert.Equal(live ? null : amount, (int?)Indent(recipient)?.Attribute(attribute));
            }
        }

        var runs = recipient.Elements(W + "r").ToArray();
        Assert.Equal(3, runs.Length);
        Assert.Equal(live ? null : "38", Size(runs[0]));
        Assert.NotNull(runs[1].Element(W + "br"));
        Assert.Equal(live ? null : "38", Size(runs[1]));
        Assert.Equal("38", Size(runs[2]));
        Assert.Equal("38", Size(Paragraph(document, "local").Elements(W + "r").Single()));
        Assert.Equal("1", Value(Paragraph(document, "local"), "widowControl"));
        Assert.Equal("0", Value(Paragraph(document, "peer"), "widowControl"));
        Assert.Equal("24", Size(Paragraph(document, "peer").Elements(W + "r").Single()));

        if (contextualUse is not null)
        {
            var styleId = Id(Style(definitions, "LocalIndent"));
            Assert.Equal(live ? styleId : "C" + styleId, Value(Paragraph(document, "local geometry"), "pStyle"));
            if (contextualUse is "automatic" or "unrelated")
            {
                var parentName = contextualUse == "automatic" ? "LocalIndent" : "Peer";
                Assert.Equal("C" + Id(Style(definitions, parentName)), Value(Paragraph(document, "alias user"), "pStyle"));
            }
        }

        static string Leading(int? twips) => twips is { } value
            ? FormattableString.Invariant($" fo:margin-left=\"{value / 20}pt\"") : "";
    }

    private static string SplitKeeps(bool nextFar)
    {
        var far = nextFar ? "fo:keep-with-next" : "fo:keep-together";
        var near = nextFar ? "fo:keep-together" : "fo:keep-with-next";
        return $"""
            <style:style style:name="Owner" style:family="paragraph">
                <style:paragraph-properties {far}="always" fo:line-height="18pt" fo:orphans="0" fo:widows="0"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner">
                <style:paragraph-properties {near}="always"/>
            </style:style>
            """;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DistinctOwnersAndDescendantKeepNextOverridesKeepLinesDirect(bool separateOwners)
    {
        const string plainChild = """<style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>""";
        const string childWithKeepNext = """
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner">
                <style:paragraph-properties fo:keep-with-next="always"/>
            </style:style>
            """;
        const string keepNextReset = """
            <style:style style:name="Reset" style:family="paragraph" style:parent-style-name="Owner">
                <style:paragraph-properties fo:keep-with-next="auto"/>
            </style:style>
            """;
        var named = separateOwners
            ? Named.Replace(plainChild, childWithKeepNext, StringComparison.Ordinal)
                .Replace(" fo:keep-with-next=\"auto\"", "", StringComparison.Ordinal)
            : WithBothKeeps(Named) + keepNextReset;
        using var source = Package(BodyWithOwnerAndChild, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        Assert.Equal("1", Value(Style(Read(zip, "word/styles.xml"), "Child"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(Read(zip, "word/document.xml"), "child"), "keepLines"));
    }

    [Theory]
    [InlineData(true, "always", "1")]
    [InlineData(false, "auto", "0")]
    public async Task AuthoredNamedAndAutomaticOverridesKeepTheirOwnBranch(bool named, string setting, string value)
    {
        var local = $"""
            <style:style style:name="Override" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties fo:keep-together="{setting}"/>
            </style:style>
            """;
        using var source = Package(BodyWithOwnerAndChild + """<text:p text:style-name="Override">override</text:p>""",
            named ? "" : local, Styles(named ? Named + local : Named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        Assert.Equal("1", Value(Style(styles, "Child"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "owner"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "child"), "keepLines"));
        Assert.Equal(value, Value(Paragraph(document, "override"), "keepLines"));
    }

    [Theory]
    [InlineData("fo:orphans=\"0\" fo:widows=\"0\"", "fo:orphans=\"2\" fo:widows=\"2\"")]
    [InlineData("fo:line-height=\"18pt\"", "fo:line-height=\"120%\"")]
    public async Task UnqualifiedPaginationKeepsItsDirectValues(string from, string to)
    {
        using var source = Package(BodyWithOwnerAndChild, "", Styles(Named.Replace(from, to, StringComparison.Ordinal)));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        Assert.Equal("1", Value(Style(Read(zip, "word/styles.xml"), "Child"), "keepLines"));
        var document = Read(zip, "word/document.xml");
        Assert.Equal("1", Value(Paragraph(document, "owner"), "keepLines"));
        Assert.Equal("1", Value(Paragraph(document, "child"), "keepLines"));
    }

    private const string BodyWithOwnerAndChild = """
        <text:p text:style-name="Owner">owner</text:p>
        <text:p text:style-name="Child">child</text:p>
        """;

    private static string WithBothKeeps(string named)
        => named.Replace("fo:keep-with-next=\"auto\"", "fo:keep-with-next=\"always\"", StringComparison.Ordinal);

    [Theory]
    [InlineData("independent", true)]
    [InlineData("automatic reset", false)]
    [InlineData("next style", false)]
    [InlineData("proportional parent", false)]
    public async Task IsolatedContextualParagraphKeepsItsOwnIdentity(string scenario, bool usesAuthoredStyle)
    {
        const string body = """
            <text:p text:style-name="Fixed">fixed owner</text:p>
            <text:p text:style-name="Deep">inherits fixed height</text:p>
            <text:p text:style-name="Context">first contextual</text:p>
            <text:p text:style-name="Plain">noncontextual sibling</text:p>
            <text:p text:style-name="Context">second contextual</text:p>
            """;
        const string reset = """
            <style:style style:name="Reset" style:family="paragraph" style:parent-style-name="Context">
              <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="5pt" style:contextual-spacing="false"/>
            </style:style>
            """;
        var usesReset = scenario == "automatic reset";
        var next = scenario == "next style" ? " style:next-style-name=\"Context\"" : "";
        var height = scenario == "proportional parent" ? "125%" : "36pt";
        using var source = Package(body + (usesReset ? """<text:p text:style-name="Reset">automatic reset</text:p>""" : ""),
            usesReset ? reset : "", Styles($"""
            <style:style style:name="Base" style:family="paragraph"/>
            <style:style style:name="Fixed" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:keep-together="always" fo:margin-left="15pt" fo:margin-right="9pt"
                fo:line-height="{height}" fo:text-indent="-5pt" style:auto-text-indent="false"/>
            </style:style>
            <style:style style:name="Bridge" style:family="paragraph" style:parent-style-name="Fixed"/>
            <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Bridge"/>
            <style:style style:name="Context" style:family="paragraph" style:parent-style-name="Deep">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" style:contextual-spacing="true"
                fo:margin-right="-18pt" fo:text-indent="-4pt" style:auto-text-indent="false" fo:line-height="100%"/>
            </style:style>
            <style:style style:name="Plain" style:family="paragraph" style:parent-style-name="Deep"{next}>
              <style:paragraph-properties fo:margin-top="3pt" fo:margin-bottom="6pt" style:contextual-spacing="false"/>
            </style:style>
            """));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var definitions = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var context = Style(definitions, "Context");
        var plain = Style(definitions, "Plain");
        var contextId = Id(context);
        var alias = definitions.Descendants(W + "style").SingleOrDefault(s => Id(s) == "C" + contextId);
        Assert.Equal(usesAuthoredStyle, alias is null);
        var nativeId = alias is null ? contextId : Id(alias);
        Assert.Equal(nativeId, Value(Paragraph(document, "first contextual"), "pStyle"));
        Assert.Equal(nativeId, Value(Paragraph(document, "second contextual"), "pStyle"));
        Assert.Equal(Id(plain), Value(Paragraph(document, "noncontextual sibling"), "pStyle"));
        Assert.Equal("1", Value(context, "contextualSpacing"));
        Assert.Equal("0", Value(plain, "contextualSpacing"));
        Assert.Equal("100", Before(context));
        Assert.Equal("60", Before(plain));
        Assert.Equal(Id(Style(definitions, "Deep")), (string?)context.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(Style(definitions, "Deep")), Value(Paragraph(document, "inherits fixed height"), "pStyle"));
        if (usesReset)
        {
            var paragraph = Paragraph(document, "automatic reset");
            Assert.NotEqual(nativeId, Value(paragraph, "pStyle"));
            Assert.Equal("0", Value(paragraph, "contextualSpacing"));
        }
        if (scenario == "next style")
        { Assert.Equal(nativeId, (string?)plain.Element(W + "next")?.Attribute(W + "val")); }

        static string? Before(XElement style) => (string?)style.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "before");
    }

    [Theory]
    [InlineData("one sibling", true)]
    [InlineData("equal direct indent", false)]
    [InlineData("different direct indent", false)]
    [InlineData("named predecessor indent", false)]
    [InlineData("second incoming edge", false)]
    [InlineData("different parent", false)]
    [InlineData("marked predecessor use", false)]
    [InlineData("marked recipient use", false)]
    [InlineData("incoming page break", false)]
    [InlineData("inherited relative tab", false)]
    public async Task ContextualFollowStyleKeepsOnlyQualifiedNamedGeometry(string scenario, bool authored)
    {
        var local = scenario switch
        {
            "equal direct indent" => "-5pt",
            "different direct indent" => "-7pt",
            _ => null
        };
        var predecessor = local is null ? "Predecessor" : "Direct";
        const string marker = """
             xmlns:lo="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0" lo:marker-style-name="Marker"
            """;
        var markedPredecessor = scenario == "marked predecessor use"
            ? $"""<text:p text:style-name="Predecessor" {marker}>marked predecessor</text:p>""" : "";
        var recipientMarker = scenario == "marked recipient use" ? marker : "";
        var pageBoundary = scenario == "incoming page break"
            ? """<text:p text:style-name="BreakAfter">page boundary</text:p>""" : "";
        var body = $"""
            <text:p text:style-name="Fixed">fixed owner</text:p>
            <text:p text:style-name="Deep">independent fixed branch</text:p>
            <text:p text:style-name="Context" {recipientMarker}>named contextual recipient</text:p>
            {pageBoundary}
            <text:p text:style-name="{predecessor}">ordinary predecessor</text:p>
            {markedPredecessor}
            """;
        var automatic = local is null ? "" : $"""
            <style:style style:name="Direct" style:family="paragraph" style:parent-style-name="Predecessor">
              <style:paragraph-properties fo:text-indent="{local}" style:auto-text-indent="false"/>
            </style:style>
            """;
        var alternate = scenario == "different parent"
            ? """<style:style style:name="Alternate" style:family="paragraph" style:parent-style-name="Deep"/>"""
            : "";
        var parent = scenario == "different parent" ? "Alternate" : "Deep";
        var competing = scenario == "second incoming edge" ? """
            <style:style style:name="Second" style:family="paragraph" style:parent-style-name="Deep" style:next-style-name="Context">
              <style:paragraph-properties fo:line-height="80%"/>
            </style:style>
            """ : "";
        if (scenario is "marked predecessor use" or "marked recipient use")
        {
            automatic += """
                <style:style style:name="Marker" style:family="text">
                  <style:text-properties fo:font-weight="bold"/>
                </style:style>
                """;
        }
        var breakStyle = scenario == "incoming page break" ? """
            <style:style style:name="BreakAfter" style:family="paragraph">
              <style:paragraph-properties fo:break-after="page"/>
            </style:style>
            """ : "";
        var ownGeometry = scenario == "named predecessor indent" ? " fo:margin-right=\"8pt\"" : "";
        var tabs = scenario == "inherited relative tab" ? """
            <style:tab-stops><style:tab-stop style:position="36pt" style:type="left"/></style:tab-stops>
            """ : "";
        using var source = Package(body, automatic, Styles($"""
            <style:style style:name="Base" style:family="paragraph"/>
            <style:style style:name="Fixed" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:keep-together="always" fo:keep-with-next="always" fo:widows="2" fo:orphans="2"
                fo:margin-left="15pt" fo:margin-right="9pt" fo:line-height="36pt" fo:text-indent="-5pt" style:auto-text-indent="false">
                {tabs}
              </style:paragraph-properties>
            </style:style>
            <style:style style:name="Bridge" style:family="paragraph" style:parent-style-name="Fixed"/>
            <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Bridge"/>
            <style:style style:name="Context" style:family="paragraph" style:parent-style-name="Deep">
              <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" style:contextual-spacing="true"
                fo:margin-right="-18pt" fo:text-indent="-4pt" style:auto-text-indent="false" fo:line-height="100%"/>
            </style:style>
            <style:style style:name="Predecessor" style:family="paragraph" style:parent-style-name="{parent}" style:next-style-name="Context">
              <style:paragraph-properties fo:line-height="80%"{ownGeometry}/>
            </style:style>
            {alternate}
            {competing}
            {breakStyle}
            """));
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var definitions = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var context = Style(definitions, "Context");
        var nativeId = Id(context);
        var alias = definitions.Descendants(W + "style").SingleOrDefault(s => Id(s) == "C" + nativeId);
        Assert.Equal(authored, alias is null);
        var effective = alias is null ? nativeId : Id(alias);
        Assert.Equal(effective, (string?)Style(definitions, "Predecessor").Element(W + "next")?.Attribute(W + "val"));
        var recipient = Paragraph(document, "named contextual recipient");
        Assert.Equal(effective, Value(recipient, "pStyle"));
        Assert.Equal("1", Value(context, "contextualSpacing"));
        Assert.Equal("100", Property(context, "spacing", "before"));
        Assert.Equal("140", Property(context, "spacing", "after"));
        Assert.Equal("80", Property(context, "ind", "hanging"));
        var preceding = Paragraph(document, "ordinary predecessor");
        if (authored)
        {
            Assert.Null(recipient.Element(W + "pPr")?.Element(W + "ind"));
            Assert.Null(recipient.Element(W + "pPr")?.Element(W + "spacing"));
            Assert.Null(Value(recipient, "contextualSpacing"));
            Assert.Null(preceding.Element(W + "pPr")?.Element(W + "ind"));
            Assert.Equal("100", Property(Style(definitions, "Predecessor"), "ind", "hanging"));
        }
        else
        {
            Assert.Equal("80", Property(recipient, "ind", "hanging"));
            Assert.Equal("1", Value(recipient, "contextualSpacing"));
            Assert.Equal(local == "-7pt" ? "140" : "100", Property(preceding, "ind", "hanging"));
        }

        if (scenario == "named predecessor indent")
        {
            Assert.Equal("160", Property(preceding, "ind", "right"));
            Assert.Equal("160", Property(Style(definitions, "Predecessor"), "ind", "right"));
        }
        if (scenario is "marked predecessor use" or "marked recipient use")
        {
            var marked = scenario == "marked predecessor use" ? Paragraph(document, "marked predecessor") : recipient;
            Assert.Equal("1", (string?)marked.Element(W + "pPr")?.Element(W + "rPr")?
                .Element(W + "b")?.Attribute(W + "val"));
            Assert.Equal(scenario == "marked predecessor use" ? "100" : "80", Property(marked, "ind", "hanging"));
        }
        if (scenario == "incoming page break")
        {
            Assert.Equal("1", Value(preceding, "pageBreakBefore"));
        }
        if (scenario == "inherited relative tab")
        {
            var stop = Assert.Single(recipient.Descendants(W + "tab"), tab => (string?)tab.Attribute(W + "val") == "left");
            Assert.Equal("1020", (string?)stop.Attribute(W + "pos"));
        }

        var fixedBranch = Paragraph(document, "independent fixed branch");
        var deep = Style(definitions, "Deep");
        var bridge = Style(definitions, "Bridge");
        var fixedOwner = Style(definitions, "Fixed");
        Assert.Equal(Id(deep), Value(fixedBranch, "pStyle"));
        Assert.Equal(Id(bridge), (string?)deep.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(fixedOwner), (string?)bridge.Element(W + "basedOn")?.Attribute(W + "val"));
        XElement[] chain = [fixedBranch, deep, bridge, fixedOwner];
        Assert.Equal("720", Effective("spacing", "line"));
        Assert.Equal("exact", Effective("spacing", "lineRule"));
        Assert.Equal("300", Effective("ind", "left"));
        Assert.Equal("180", Effective("ind", "right"));
        Assert.Equal("100", Effective("ind", "hanging"));

        string? Effective(string group, string attribute)
            => chain.Select(node => Property(node, group, attribute)).FirstOrDefault(value => value is not null);

        static string? Property(XElement x, string group, string attribute)
            => (string?)x.Element(W + "pPr")?.Element(W + group)?.Attribute(W + attribute);
    }

    private static string Styles(string named) => "<office:styles>" + named + "</office:styles><office:master-styles/>";
    private static XElement Style(XDocument styles, string name) =>
        styles.Root!.Elements(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == name);
    private static XElement Paragraph(XDocument document, string text) =>
        document.Descendants(W + "p").Single(p => p.Descendants(W + "t").Any(t => t.Value == text));
    private static string? Value(XElement node, string key) => (string?)node.Element(W + "pPr")?.Element(W + key)?.Attribute(W + "val");
    private static string? Id(XElement style) => (string?)style.Attribute(W + "styleId");
}
