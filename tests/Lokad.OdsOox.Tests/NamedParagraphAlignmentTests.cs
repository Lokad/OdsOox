using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class NamedParagraphAlignmentTests
{
    private const string Named = """
        <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
        <style:style style:name="Owner" style:family="paragraph">
            <style:paragraph-properties fo:text-align="center" fo:line-height="18pt"/>
        </style:style>
        """;

    [Fact]
    public async Task CenteredBodyParagraphsAndTheirPlainChildStyleUseNativeInheritance()
    {
        const string body = Body + """<text:h text:style-name="Child" text:outline-level="1">heading</text:h>""";
        using var source = Package(body, "", Styles(Named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        Assert.Equal("center", Value(owner, "jc"));
        Assert.Null(Value(child, "jc"));
        Assert.Equal(Id(owner), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), Value(Paragraph(document, "owner"), "pStyle"));
        Assert.Equal(Id(child), Value(Paragraph(document, "child"), "pStyle"));
        Assert.Null(Value(Paragraph(document, "owner"), "jc"));
        Assert.Null(Value(Paragraph(document, "child"), "jc"));
        Assert.Equal("center", Value(Paragraph(document, "heading"), "jc"));
        Assert.Equal("360", (string?)owner.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task JustifiedBodyParagraphsKeepTheirNamedOwnerWithAPlainChild(bool masked, bool rightToLeft)
    {
        var alignment = "fo:text-align=\"justify\"" + (rightToLeft ? " style:writing-mode=\"rl-tb\"" : "");
        var named = Named.Replace("fo:text-align=\"center\" fo:line-height=\"18pt\"", alignment, StringComparison.Ordinal);
        if (masked)
        {
            named = named.Replace("""style:parent-style-name="Owner"/>""", """
                style:parent-style-name="Owner"><style:paragraph-properties fo:text-align="center"/></style:style>
                """, StringComparison.Ordinal);
        }
        const string body = Body + """<text:h text:style-name="Child" text:outline-level="1">heading</text:h>""";
        using var source = Package(body, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var childAlign = masked ? "center" : rightToLeft ? "both" : null;
        Assert.Equal("both", Value(owner, "jc"));
        Assert.Equal(Id(owner), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), Value(Paragraph(document, "owner"), "pStyle"));
        Assert.Equal(Id(child), Value(Paragraph(document, "child"), "pStyle"));
        Assert.Equal(childAlign, Value(child, "jc"));
        Assert.Equal(childAlign, Value(Paragraph(document, "child"), "jc"));
        Assert.Equal(masked || rightToLeft ? "both" : null, Value(Paragraph(document, "owner"), "jc"));
        Assert.Equal(masked ? "center" : "both", Value(Paragraph(document, "heading"), "jc"));
    }

    [Theory]
    [InlineData("center", "0pt", true)]
    [InlineData("right", "0pt", true)]
    [InlineData("center", "6pt", true)]
    [InlineData("right", "6pt", true)]
    [InlineData("center", "-6pt", true)]
    [InlineData("center", "-30pt", false)]
    public async Task PhysicalAlignmentAndNamedSideMarginsShareTheOwner(string alignment, string firstLine, bool inherits)
    {
        var named = Named.Replace("fo:text-align=\"center\"", $"""
            fo:text-align="{alignment}" style:writing-mode="lr-tb"
            fo:margin-left="24pt" fo:margin-right="12pt" fo:text-indent="{firstLine}"
            """, StringComparison.Ordinal);
        const string body = Body + """<text:h text:style-name="Child" text:outline-level="1">heading</text:h>""";
        using var source = Package(body, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        Assert.Equal(alignment, Value(owner, "jc"));
        Assert.Equal(Id(owner), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), Value(Paragraph(doc, "owner"), "pStyle"));
        Assert.Equal(Id(child), Value(Paragraph(doc, "child"), "pStyle"));
        AssertIndent(owner);
        foreach (var node in new[] { child, Paragraph(doc, "owner"), Paragraph(doc, "child") })
        {
            Assert.Equal(inherits ? null : alignment, Value(node, "jc"));
            if (inherits) { Assert.Null(node.Element(W + "pPr")?.Element(W + "ind")); }
            else { AssertIndent(node); }
        }
        Assert.Equal(alignment, Value(Paragraph(doc, "heading"), "jc"));
        AssertIndent(Paragraph(doc, "heading"));

        void AssertIndent(XElement node)
        {
            var indent = node.Element(W + "pPr")?.Element(W + "ind");
            Assert.Equal("480", (string?)indent?.Attribute(W + "left"));
            Assert.Equal("240", (string?)indent?.Attribute(W + "right"));
            var (offset, attribute) = firstLine switch
            {
                "-30pt" => ("600", "hanging"),
                "-6pt" => ("120", "hanging"),
                "0pt" => ("0", "firstLine"),
                _ => ("120", "firstLine")
            };
            Assert.Equal(offset, (string?)indent?.Attribute(W + attribute));
        }
    }

    [Theory]
    [InlineData("center", true, false)]
    [InlineData("center", false, false)]
    [InlineData("center", true, true)]
    [InlineData("right", false, false)]
    public async Task PlainGrandchildSharesAlignmentIndentsAndDirection(string alignment, bool writesMiddle, bool masksFirstLine)
    {
        var named = Named.Replace("fo:text-align=\"center\"", $"""
            fo:text-align="{alignment}" style:writing-mode="lr-tb"
            fo:margin-left="24pt" fo:margin-right="12pt" fo:text-indent="6pt"
            """, StringComparison.Ordinal);
        if (masksFirstLine)
        {
            named = named.Replace("""style:parent-style-name="Owner"/>""", """
                style:parent-style-name="Owner">
                    <style:paragraph-properties fo:text-indent="0pt"/>
                </style:style>
                """, StringComparison.Ordinal);
        }
        named += """
            <style:style style:name="Grandchild" style:family="paragraph" style:parent-style-name="Child"/>
            <style:style style:name="NamedLtr" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties style:writing-mode="lr-tb"/>
            </style:style>
            <style:style style:name="NamedRtl" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties style:writing-mode="rl-tb"/>
            </style:style>
            """;
        const string automatic = """
            <style:style style:name="LocalRtl" style:family="paragraph" style:parent-style-name="Grandchild">
                <style:paragraph-properties style:writing-mode="rl-tb"/>
            </style:style>
            """;
        var body = (writesMiddle ? Body : """<text:p text:style-name="Owner">owner</text:p>""") + """
            <text:p text:style-name="Grandchild">grandchild</text:p>
            <text:p text:style-name="NamedLtr">named ltr</text:p>
            <text:p text:style-name="NamedRtl">named rtl</text:p>
            <text:p text:style-name="LocalRtl">local rtl</text:p>
            <table:table table:name="Boundary">
                <table:table-column/>
                <table:table-row><table:table-cell><text:p text:style-name="Grandchild">cell</text:p></table:table-cell></table:table-row>
            </table:table>
            """;
        using var source = Package(body, automatic, Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var middle = Style(styles, "Child");
        var grandchild = Style(styles, "Grandchild");
        Assert.Equal(Id(owner), (string?)middle.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(middle), (string?)grandchild.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal("0", Value(owner, "bidi"));
        Assert.Equal("120", Indent(owner)?.Attribute(W + "firstLine")?.Value);
        var usesGraph = !masksFirstLine;
        var inheritsDirection = usesGraph && alignment == "center";
        CheckInheritance(middle, usesGraph);
        CheckInheritance(grandchild, usesGraph);
        CheckInheritance(Paragraph(doc, "owner"), !masksFirstLine);
        if (writesMiddle) { CheckInheritance(Paragraph(doc, "child"), !masksFirstLine); }
        CheckInheritance(Paragraph(doc, "grandchild"), usesGraph);
        Assert.Equal(Id(grandchild), Value(Paragraph(doc, "grandchild"), "pStyle"));

        Assert.Equal("0", Value(Style(styles, "NamedLtr"), "bidi"));
        Assert.Equal("1", Value(Style(styles, "NamedRtl"), "bidi"));
        Assert.Equal("0", Value(Paragraph(doc, "named ltr"), "bidi"));
        Assert.Equal("1", Value(Paragraph(doc, "named rtl"), "bidi"));
        Assert.Equal("1", Value(Paragraph(doc, "local rtl"), "bidi"));

        var cell = Paragraph(doc, "cell");
        Assert.Equal("0", Value(cell, "bidi"));
        Assert.Equal(alignment, Value(cell, "jc"));
        Assert.Equal(masksFirstLine ? "0" : "120", Indent(cell)?.Attribute(W + "firstLine")?.Value);

        void CheckInheritance(XElement paragraph, bool inheritsGeometry)
        {
            Assert.Equal(inheritsGeometry ? null : alignment, Value(paragraph, "jc"));
            Assert.Equal(inheritsDirection ? null : "0", Value(paragraph, "bidi"));
            if (inheritsGeometry) { Assert.Null(Indent(paragraph)); }
            else { Assert.NotNull(Indent(paragraph)); }
        }

        static XElement? Indent(XElement paragraph) => paragraph.Element(W + "pPr")?.Element(W + "ind");
    }

    [Theory]
    [InlineData(4, true, false)]
    [InlineData(20, false, false)]
    [InlineData(5, true, true)]
    public async Task PlainCenteredAncestryKeepsIndependentBranchesAndStoryOverrides(int depth, bool writesBridge, bool masksBridge)
    {
        var named = Named.Replace("fo:text-align=\"center\"", """
            fo:text-align="center" style:writing-mode="lr-tb"
            fo:margin-left="24pt" fo:margin-right="12pt" fo:text-indent="6pt"
            """, StringComparison.Ordinal);
        var parentA = "Child";
        var parentB = "Owner";
        for (var level = 1; level <= depth; level++)
        {
            var a = $"A{level}";
            var b = $"B{level}";
            var local = masksBridge && level == 2 ? """<style:paragraph-properties fo:text-indent="0pt"/>""" : "";
            named += $"""
                <style:style style:name="{a}" style:family="paragraph" style:parent-style-name="{parentA}">{local}</style:style>
                <style:style style:name="{b}" style:family="paragraph" style:parent-style-name="{parentB}"/>
                """;
            parentA = a;
            parentB = b;
        }
        named += $"""
            <style:style style:name="MaskLtr" style:family="paragraph" style:parent-style-name="{parentB}">
                <style:paragraph-properties style:writing-mode="lr-tb"/>
            </style:style>
            """;
        var automatic = $"""
            <style:style style:name="MaskRtl" style:family="paragraph" style:parent-style-name="{parentB}">
                <style:paragraph-properties style:writing-mode="rl-tb"/>
            </style:style>
            """;
        var bridge = writesBridge ? """<text:p text:style-name="A2">bridge</text:p>""" : "";
        var body = Body + bridge + $"""
            <text:p text:style-name="{parentA}">leaf A</text:p>
            <text:p text:style-name="{parentB}">leaf B</text:p>
            <text:p text:style-name="MaskLtr">named ltr</text:p>
            <text:p text:style-name="MaskRtl">local rtl</text:p>
            <text:p>call<text:note text:id="n" text:note-class="footnote"><text:note-citation>1</text:note-citation>
                <text:note-body><text:p text:style-name="{parentB}">note</text:p></text:note-body>
                </text:note></text:p>
            <table:table table:name="Boundary"><table:table-column/><table:table-row><table:table-cell>
                <text:p text:style-name="{parentB}">cell</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        using var source = Package(body, automatic, Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        AssertDirect(Style(styles, "Owner"), "120");
        for (var level = 1; level <= depth; level++)
        {
            var a = Style(styles, $"A{level}");
            var b = Style(styles, $"B{level}");
            Assert.Equal(Id(Style(styles, level == 1 ? "Child" : $"A{level - 1}")), BasedOn(a));
            Assert.Equal(Id(Style(styles, level == 1 ? "Owner" : $"B{level - 1}")), BasedOn(b));
            if (masksBridge && level >= 2) { AssertDirect(a, "0"); }
            else { AssertInherited(a); }
            AssertInherited(b);
        }

        AssertInherited(Paragraph(doc, "owner"));
        AssertInherited(Paragraph(doc, "leaf B"));
        if (masksBridge)
        {
            AssertDirect(Paragraph(doc, "leaf A"), "0");
            AssertDirect(Paragraph(doc, "bridge"), "0");
        }
        else
        {
            AssertInherited(Paragraph(doc, "leaf A"));
            if (writesBridge) { AssertInherited(Paragraph(doc, "bridge")); }
        }

        Assert.Equal("0", Value(Style(styles, "MaskLtr"), "bidi"));
        Assert.Equal("0", Value(Paragraph(doc, "named ltr"), "bidi"));
        Assert.Equal("1", Value(Paragraph(doc, "local rtl"), "bidi"));
        AssertDirect(Paragraph(doc, "cell"), "120");
        AssertDirect(Paragraph(Read(zip, "word/footnotes.xml"), "note"), "120");

        static string? BasedOn(XElement style) => (string?)style.Element(W + "basedOn")?.Attribute(W + "val");

        static XElement? Indent(XElement paragraph) => paragraph.Element(W + "pPr")?.Element(W + "ind");

        static void AssertInherited(XElement paragraph)
        {
            Assert.Null(Value(paragraph, "jc"));
            Assert.Null(Value(paragraph, "bidi"));
            Assert.Null(Indent(paragraph));
        }

        static void AssertDirect(XElement paragraph, string first)
        {
            Assert.Equal("center", Value(paragraph, "jc"));
            Assert.Equal("0", Value(paragraph, "bidi"));
            Assert.Equal(first, (string?)Indent(paragraph)?.Attribute(W + "firstLine"));
        }
    }

    [Theory]
    [InlineData(4, true, false)]
    [InlineData(20, false, true)]
    public async Task RightAlignedParagraphsInheritDeepGeometryAndKeepExplicitDirection(int depth, bool writesBridge, bool masksBridge)
    {
        var named = Named.Replace("fo:text-align=\"center\"", """
            fo:text-align="right" style:writing-mode="lr-tb"
            fo:margin-left="24pt" fo:margin-right="12pt" fo:text-indent="6pt"
            """, StringComparison.Ordinal);
        var parentA = "Child";
        var parentB = "Owner";
        for (var level = 1; level <= depth; level++)
        {
            var a = $"A{level}";
            var b = $"B{level}";
            var local = masksBridge && level == 2 ? """<style:paragraph-properties fo:text-indent="0pt"/>""" : "";
            named += $"""
                <style:style style:name="{a}" style:family="paragraph" style:parent-style-name="{parentA}">{local}</style:style>
                <style:style style:name="{b}" style:family="paragraph" style:parent-style-name="{parentB}"/>
                """;
            parentA = a;
            parentB = b;
        }
        var root = writesBridge ? Body + """<text:p text:style-name="A2">bridge</text:p>"""
            : """<text:p text:style-name="Owner">owner</text:p>""";
        var body = root + $"""
            <text:p text:style-name="{parentA}">leaf A</text:p>
            <text:p text:style-name="{parentB}">leaf B</text:p>
            <table:table table:name="Boundary"><table:table-column/><table:table-row><table:table-cell>
                <text:p text:style-name="{parentB}">cell</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        using var source = Package(body, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        CheckGeometry(Style(styles, "Owner"), "120");
        CheckGeometry(Style(styles, "Child"), null);
        for (var level = 1; level <= depth; level++)
        {
            var a = Style(styles, $"A{level}");
            var b = Style(styles, $"B{level}");
            Assert.Equal(Id(Style(styles, level == 1 ? "Child" : $"A{level - 1}")), BasedOn(a));
            Assert.Equal(Id(Style(styles, level == 1 ? "Owner" : $"B{level - 1}")), BasedOn(b));
            CheckGeometry(a, masksBridge && level >= 2 ? "0" : null);
            CheckGeometry(b, null);
        }
        CheckGeometry(Paragraph(doc, "owner"), null);
        if (writesBridge) { CheckGeometry(Paragraph(doc, "bridge"), null); }
        CheckGeometry(Paragraph(doc, "leaf A"), masksBridge ? "0" : null);
        CheckGeometry(Paragraph(doc, "leaf B"), null);
        CheckGeometry(Paragraph(doc, "cell"), "120");

        static string? BasedOn(XElement style) => (string?)style.Element(W + "basedOn")?.Attribute(W + "val");

        static void CheckGeometry(XElement paragraph, string? first)
        {
            Assert.Equal("0", Value(paragraph, "bidi"));
            Assert.Equal(first is null ? null : "right", Value(paragraph, "jc"));
            var indent = paragraph.Element(W + "pPr")?.Element(W + "ind");
            if (first is null) { Assert.Null(indent); }
            else { Assert.Equal(first, (string?)indent?.Attribute(W + "firstLine")); }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhysicalRightAlignmentKeepsTheNamedBranchUnlessADescendantOverridesIt(bool equalOverride)
    {
        var named = Named.Replace("center", "right", StringComparison.Ordinal);
        var body = Body;
        if (equalOverride)
        {
            named += """
                <style:style style:name="Override" style:family="paragraph" style:parent-style-name="Child">
                  <style:paragraph-properties fo:text-align="right"/>
                </style:style>
                """;
            body += """<text:p text:style-name="Override">override</text:p>""";
        }
        using var source = Package(body, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var direct = equalOverride ? "right" : null;
        Assert.Equal("right", Value(owner, "jc"));
        Assert.Equal(direct, Value(child, "jc"));
        Assert.Equal(Id(owner), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), Value(Paragraph(document, "owner"), "pStyle"));
        Assert.Equal(Id(child), Value(Paragraph(document, "child"), "pStyle"));
        Assert.Equal(direct, Value(Paragraph(document, "owner"), "jc"));
        Assert.Equal(direct, Value(Paragraph(document, "child"), "jc"));
        if (equalOverride)
        {
            Assert.Equal("right", Value(Style(styles, "Override"), "jc"));
            Assert.Equal("right", Value(Paragraph(document, "override"), "jc"));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CenteredBodyParagraphsKeepIndependentNamedSpacing(bool contextual, bool masked)
    {
        const string centered = """
            <style:style style:name="Owner" style:family="paragraph">
              <style:paragraph-properties fo:text-align="center" style:writing-mode="lr-tb"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            """;
        var parent = masked ? """style:parent-style-name="Owner" """ : "";
        var named = centered + $"""
            <style:style style:name="Spaced" style:family="paragraph" style:parent-style-name="Owner">
              <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="5pt" style:contextual-spacing="{(contextual ? "true" : "false")}"/>
            </style:style>
            <style:style style:name="Left" style:family="paragraph" {parent}>
              <style:paragraph-properties fo:text-align="left"/>
            </style:style>
            """;
        const string body = Body + """
            <text:p text:style-name="Spaced">spaced</text:p>
            <text:p text:style-name="Left">left control</text:p>
            """;
        using var source = Package(body, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var spaced = Style(styles, "Spaced");
        var left = Style(styles, "Left");
        var paragraph = Paragraph(doc, "spaced");
        var local = spaced.Element(W + "pPr");
        Assert.Equal("center", Value(owner, "jc"));
        Assert.Equal("left", Value(left, "jc"));
        Assert.Equal(Id(left), Value(Paragraph(doc, "left control"), "pStyle"));
        Assert.Equal("left", Value(Paragraph(doc, "left control"), "jc"));
        Assert.Equal(Id(owner), (string?)spaced.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal("160", (string?)local?.Element(W + "spacing")?.Attribute(W + "before"));
        Assert.Equal("100", (string?)local?.Element(W + "spacing")?.Attribute(W + "after"));
        Assert.Equal(contextual ? "1" : "0", Value(spaced, "contextualSpacing"));
        var inherits = !contextual && !masked;
        Assert.Equal(inherits ? null : "center", Value(spaced, "jc"));
        Assert.Equal(inherits ? null : "center", Value(paragraph, "jc"));
        if (!contextual)
        {
            Assert.Equal(Id(spaced), Value(paragraph, "pStyle"));
            Assert.Equal(inherits ? null : "0", Value(paragraph, "contextualSpacing"));
        }
    }

    [Theory]
    [InlineData("left", false, false, true)]
    [InlineData("left", false, true, true)]
    [InlineData("left", true, false, false)]
    [InlineData("right", false, false, false)]
    public async Task NamedPhysicalRightKeepsLocalSpacingAndIndependentLeftReset(
        string resetAlignment, bool contextual, bool childFirst, bool inherits)
    {
        const string prefix = """
            <style:style style:name="Owner" style:family="paragraph">
              <style:paragraph-properties fo:text-align="right" style:writing-mode="lr-tb"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            """;
        var named = prefix + $"""
            <style:style style:name="Spaced" style:family="paragraph" style:parent-style-name="Owner">
              <style:paragraph-properties fo:margin-top="8pt" fo:margin-bottom="5pt" style:contextual-spacing="{(contextual ? "true" : "false")}"/>
            </style:style>
            <style:style style:name="Reset" style:family="paragraph" style:parent-style-name="Owner">
              <style:paragraph-properties fo:text-align="{resetAlignment}"/>
            </style:style>
            <style:style style:name="ResetChild" style:family="paragraph" style:parent-style-name="Reset"/>
            """;
        const string spacedText = """<text:p text:style-name="Spaced">spaced</text:p>""";
        const string resetText = """<text:p text:style-name="ResetChild">reset child</text:p>""";
        var body = childFirst ? spacedText + resetText + Body : Body + resetText + spacedText;
        using var source = Package(body, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var spaced = Style(styles, "Spaced");
        var reset = Style(styles, "Reset");
        var resetChild = Style(styles, "ResetChild");
        var local = spaced.Element(W + "pPr");
        Assert.Equal("right", Value(owner, "jc"));
        Assert.Equal(resetAlignment, Value(reset, "jc"));
        Assert.Equal(Id(owner), Parent(child));
        Assert.Equal(Id(owner), Parent(spaced));
        Assert.Equal(Id(owner), Parent(reset));
        Assert.Equal(Id(reset), Parent(resetChild));
        Assert.Equal("160", (string?)local?.Element(W + "spacing")?.Attribute(W + "before"));
        Assert.Equal("100", (string?)local?.Element(W + "spacing")?.Attribute(W + "after"));
        Assert.Equal(contextual ? "1" : "0", Value(spaced, "contextualSpacing"));
        Assert.All(new[] { child, spaced, Paragraph(doc, "owner"), Paragraph(doc, "child"), Paragraph(doc, "spaced") },
            node => Assert.Equal(inherits ? null : "right", Value(node, "jc")));
        if (!contextual)
        {
            Assert.Equal(Id(spaced), Value(Paragraph(doc, "spaced"), "pStyle"));
            Assert.Equal(inherits ? null : "0", Value(Paragraph(doc, "spaced"), "contextualSpacing"));
        }
        Assert.Equal(Id(resetChild), Value(Paragraph(doc, "reset child"), "pStyle"));
        if (resetAlignment == "left") { Assert.Null(Value(Paragraph(doc, "reset child"), "jc")); }

        static string? Parent(XElement style) => (string?)style.Element(W + "basedOn")?.Attribute(W + "val");
    }

    [Theory]
    [InlineData("right", false, true)]
    [InlineData("right", true, false)]
    [InlineData("end", false, false)]
    [InlineData("left", false, false)]
    public async Task LeftResetOverPhysicalRightKeepsItsOwnNamedInheritance(string ancestorAlignment, bool localOverride, bool transfers)
    {
        var named = $"""
            <style:style style:name="Ancestor" style:family="paragraph">
              <style:paragraph-properties fo:text-align="{ancestorAlignment}" fo:line-height="18pt"/>
            </style:style>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="Ancestor">
              <style:paragraph-properties fo:text-align="left"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            """;
        var body = Body + """<text:p text:style-name="Ancestor">ancestor</text:p>""";
        if (localOverride)
        {
            named += """
                <style:style style:name="Override" style:family="paragraph" style:parent-style-name="Child">
                  <style:paragraph-properties fo:text-align="left"/>
                </style:style>
                """;
            body += """<text:p text:style-name="Override">override</text:p>""";
        }

        using var source = Package(body, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var ancestor = Style(styles, "Ancestor");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var direct = transfers ? null : "left";
        Assert.Equal(ancestorAlignment, Value(ancestor, "jc"));
        Assert.Equal(ancestorAlignment, Value(Paragraph(document, "ancestor"), "jc"));
        Assert.Equal("left", Value(owner, "jc"));
        Assert.Equal(direct, Value(child, "jc"));
        Assert.Equal(Id(ancestor), (string?)owner.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), Value(Paragraph(document, "owner"), "pStyle"));
        Assert.Equal(Id(child), Value(Paragraph(document, "child"), "pStyle"));
        Assert.Equal(direct, Value(Paragraph(document, "owner"), "jc"));
        Assert.Equal(direct, Value(Paragraph(document, "child"), "jc"));
        if (localOverride) { Assert.Equal("left", Value(Paragraph(document, "override"), "jc")); }
    }

    [Theory]
    [InlineData(1, false, true)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    public async Task LeftResetCanOwnItsChildAcrossPlainBridges(int bridgeCount, bool bridgeOverride, bool transfers)
    {
        const string ancestor = """
            <style:style style:name="Ancestor" style:family="paragraph">
              <style:paragraph-properties fo:text-align="right" fo:line-height="18pt"/>
            </style:style>
            """;
        var bridgeProperties = bridgeOverride ? """<style:paragraph-properties fo:text-align="right"/>""" : "";
        var named = ancestor + $"""
            <style:style style:name="Bridge1" style:family="paragraph" style:parent-style-name="Ancestor">
              {bridgeProperties}
            </style:style>
            """;
        if (bridgeCount == 2)
        {
            named += """<style:style style:name="Bridge2" style:family="paragraph" style:parent-style-name="Bridge1"/>""";
        }
        named += $"""
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="Bridge{bridgeCount}">
              <style:paragraph-properties fo:text-align="left"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            """;
        var body = Body + $"""<text:p text:style-name="Bridge{bridgeCount}">bridge</text:p>""";
        using var source = Package(body, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var bridge = Style(styles, $"Bridge{bridgeCount}");
        Assert.Equal("left", Value(owner, "jc"));
        Assert.Equal(Id(bridge), (string?)owner.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        var direct = transfers ? null : "left";
        Assert.Equal(direct, Value(child, "jc"));
        Assert.Equal(Id(owner), Value(Paragraph(document, "owner"), "pStyle"));
        Assert.Equal(Id(child), Value(Paragraph(document, "child"), "pStyle"));
        Assert.Equal(direct, Value(Paragraph(document, "owner"), "jc"));
        Assert.Equal(direct, Value(Paragraph(document, "child"), "jc"));
        Assert.Equal("right", Value(Paragraph(document, "bridge"), "jc"));
    }

    [Theory]
    [InlineData(true, "center")]
    [InlineData(false, "left")]
    public async Task EqualAndResetOverridesKeepTheirOwnBranch(bool named, string alignment)
    {
        var local = $"""
            <style:style style:name="Override" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties fo:text-align="{alignment}"/>
            </style:style>
            """;
        const string body = Body + """<text:p text:style-name="Override">override</text:p>""";
        using var source = Package(body, named ? "" : local, Styles(named ? Named + local : Named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        Assert.Equal("center", Value(Style(Read(zip, "word/styles.xml"), "Child"), "jc"));
        var document = Read(zip, "word/document.xml");
        Assert.Equal("center", Value(Paragraph(document, "owner"), "jc"));
        Assert.Equal("center", Value(Paragraph(document, "child"), "jc"));
        Assert.Equal(alignment, Value(Paragraph(document, "override"), "jc"));
    }

    [Theory]
    [InlineData("start", "lr-tb", "0")]
    [InlineData("end", "lr-tb", "0")]
    [InlineData("start", "rl-tb", "1")]
    [InlineData("end", "rl-tb", "1")]
    public async Task LogicalAlignmentAndDirectionFollowTheirNamedOwner(string align, string direction, string bidi)
    {
        var named = Named.Replace("fo:text-align=\"center\"", $"fo:text-align=\"{align}\" style:writing-mode=\"{direction}\"",
            StringComparison.Ordinal);
        named += """
            <style:style style:name="DirectionOnly" style:family="paragraph" style:parent-style-name="Owner">
              <style:paragraph-properties style:writing-mode="lr-tb"/>
            </style:style>
            """;
        const string body = Body + """
            <text:p text:style-name="DirectionOnly">local direction</text:p>
            <text:h text:style-name="Child" text:outline-level="1">heading</text:h>
            """;
        using var source = Package(body, "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        Assert.Equal(align, Value(owner, "jc"));
        Assert.Equal(bidi, Value(owner, "bidi"));
        Assert.Equal(Id(owner), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(Id(owner), Value(Paragraph(document, "owner"), "pStyle"));
        Assert.Equal(Id(child), Value(Paragraph(document, "child"), "pStyle"));
        foreach (var node in new[] { child, Paragraph(document, "owner"), Paragraph(document, "child") })
        {
            Assert.Null(Value(node, "jc"));
            Assert.Null(Value(node, "bidi"));
        }
        foreach (var node in new[] { Style(styles, "DirectionOnly"), Paragraph(document, "local direction") })
        {
            Assert.Equal(align, Value(node, "jc"));
            Assert.Equal("0", Value(node, "bidi"));
        }
        var heading = Paragraph(document, "heading");
        Assert.Equal(align, Value(heading, "jc"));
        Assert.Equal(bidi, Value(heading, "bidi"));
    }

    [Theory]
    [InlineData("start", "lr-tb", "0", true, false)]
    [InlineData("end", "lr-tb", "0", false, false)]
    [InlineData("start", "rl-tb", "1", true, true)]
    [InlineData("end", "rl-tb", "1", false, false)]
    public async Task DeepLogicalAncestryKeepsAlignmentAndDirectionWithTheNamedOwner(
        string align, string direction, string bidi, bool writesChild, bool masksBridge)
    {
        var named = Named.Replace("fo:text-align=\"center\"", $"fo:text-align=\"{align}\" style:writing-mode=\"{direction}\"",
            StringComparison.Ordinal);
        var oppositeDirection = bidi == "0" ? "rl-tb" : "lr-tb";
        var oppositeBidi = bidi == "0" ? "1" : "0";
        var parentA = "Child";
        var parentB = "Owner";
        var depth = writesChild ? 4 : 20;
        for (var level = 1; level <= depth; level++)
        {
            var a = $"A{level}";
            var b = $"B{level}";
            var mask = masksBridge && level == 2 ? $"<style:paragraph-properties style:writing-mode=\"{oppositeDirection}\"/>" : "";
            named += $"""
                <style:style style:name="{a}" style:family="paragraph" style:parent-style-name="{parentA}">{mask}</style:style>
                <style:style style:name="{b}" style:family="paragraph" style:parent-style-name="{parentB}"/>
                """;
            parentA = a;
            parentB = b;
        }
        var automatic = $"""
            <style:style style:name="Mask" style:family="paragraph" style:parent-style-name="{parentB}">
                <style:paragraph-properties style:writing-mode="{oppositeDirection}"/>
            </style:style>
            """;
        var body = (writesChild ? Body : """<text:p text:style-name="Owner">owner</text:p>""") + $"""
            <text:p text:style-name="{parentA}">leaf A</text:p>
            <text:p text:style-name="{parentB}">leaf B</text:p>
            <text:p text:style-name="Mask">local direction</text:p>
            <text:h text:style-name="{parentB}" text:outline-level="1">heading</text:h>
            """;
        using var source = Package(body, automatic, Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        Check(Style(styles, "Owner"), align, bidi);
        Check(Style(styles, "Child"), null, null);
        for (var level = 1; level <= depth; level++)
        {
            var a = Style(styles, $"A{level}");
            var b = Style(styles, $"B{level}");
            Assert.Equal(Id(Style(styles, level == 1 ? "Child" : $"A{level - 1}")), BasedOn(a));
            Assert.Equal(Id(Style(styles, level == 1 ? "Owner" : $"B{level - 1}")), BasedOn(b));
            if (masksBridge && level >= 2) { Check(a, align, oppositeBidi); }
            else { Check(a, null, null); }
            Check(b, null, null);
        }
        Check(Paragraph(doc, "owner"), null, null);
        if (writesChild) { Check(Paragraph(doc, "child"), null, null); }
        Check(Paragraph(doc, "leaf A"), masksBridge ? align : null, masksBridge ? oppositeBidi : null);
        Check(Paragraph(doc, "leaf B"), null, null);
        Check(Paragraph(doc, "local direction"), align, oppositeBidi);
        Check(Paragraph(doc, "heading"), align, bidi);

        static string? BasedOn(XElement style) => (string?)style.Element(W + "basedOn")?.Attribute(W + "val");

        static void Check(XElement paragraph, string? alignment, string? direction)
        {
            Assert.Equal(alignment, Value(paragraph, "jc"));
            Assert.Equal(direction, Value(paragraph, "bidi"));
        }
    }

    [Fact]
    public async Task ExplicitEqualLogicalOverrideKeepsTheOriginalSerialization()
    {
        const string local = """
            <style:style style:name="Override" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties fo:text-align="end"/>
            </style:style>
            """;
        var named = Named.Replace("fo:text-align=\"center\"", "fo:text-align=\"end\" style:writing-mode=\"rl-tb\"",
            StringComparison.Ordinal) + local;
        using var source = Package(Body + """<text:p text:style-name="Override">override</text:p>""", "", Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var document = Read(zip, "word/document.xml");
        foreach (var text in new[] { "owner", "child", "override" })
        {
            Assert.Equal("end", Value(Paragraph(document, text), "jc"));
            Assert.Equal("1", Value(Paragraph(document, text), "bidi"));
        }
        Assert.Equal("end", Value(Style(Read(zip, "word/styles.xml"), "Child"), "jc"));
    }

    [Theory]
    [InlineData("fo:text-align=\"end\"", "end")]
    [InlineData("fo:text-align=\"left\"", "left")]
    [InlineData("fo:text-align=\"right\" style:writing-mode=\"rl-tb\"", "start")]
    [InlineData("fo:text-align=\"right\" fo:margin-left=\"5pt\"", "right")]
    [InlineData("fo:text-align=\"center\" style:writing-mode=\"rl-tb\"", "center")]
    [InlineData("fo:text-align=\"center\" fo:margin-left=\"5pt\"", "center")]
    public async Task OtherAlignmentOrGeometryKeepsDirectValues(string properties, string native)
    {
        using var source = Package(Body, "", Styles(Named.Replace("fo:text-align=\"center\"", properties, StringComparison.Ordinal)));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        Assert.Equal(native, Value(Style(Read(zip, "word/styles.xml"), "Child"), "jc"));
        var document = Read(zip, "word/document.xml");
        Assert.Equal(native, Value(Paragraph(document, "owner"), "jc"));
        Assert.Equal(native, Value(Paragraph(document, "child"), "jc"));
    }

    private const string Body = """
        <text:p text:style-name="Owner">owner</text:p>
        <text:p text:style-name="Child">child</text:p>
        """;

    [Theory]
    [InlineData("start", "lr-tb", "0")]
    [InlineData("end", "rl-tb", "1")]
    public async Task PairedLocalVerticalMarginsKeepTheNamedLogicalAlignmentAndDirection(string alignment, string direction, string bidi)
    {
        var named = $"""
            <style:style style:name="Owner" style:family="paragraph">
              <style:paragraph-properties fo:text-align="{alignment}" style:writing-mode="{direction}"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            <style:style style:name="Grandchild" style:family="paragraph" style:parent-style-name="Child"/>
            """;
        const string margins = """fo:margin-top="6pt" fo:margin-bottom="9pt" style:contextual-spacing="false" """;
        var opposite = direction == "lr-tb" ? "rl-tb" : "lr-tb";
        var automatic = $"""
            <style:style style:name="Pair" style:family="paragraph" style:parent-style-name="Grandchild">
              <style:paragraph-properties {margins}/>
            </style:style>
            <style:style style:name="DirectionMask" style:family="paragraph" style:parent-style-name="Grandchild">
              <style:paragraph-properties {margins} style:writing-mode="{direction}"/>
            </style:style>
            <style:style style:name="OppositeDirectionMask" style:family="paragraph" style:parent-style-name="Grandchild">
              <style:paragraph-properties {margins} style:writing-mode="{opposite}"/>
            </style:style>
            <style:style style:name="Single" style:family="paragraph" style:parent-style-name="Grandchild">
              <style:paragraph-properties fo:margin-top="6pt" style:writing-mode="{direction}"/>
            </style:style>
            <style:style style:name="HeadingPair" style:family="paragraph" style:parent-style-name="Grandchild">
              <style:paragraph-properties {margins}/>
            </style:style>
            """;
        const string body = """
            <text:p text:style-name="Pair">body pair</text:p>
            <text:p text:style-name="DirectionMask">local direction</text:p>
            <text:p text:style-name="OppositeDirectionMask">opposite local direction</text:p>
            <text:h text:style-name="DirectionMask" text:outline-level="1">shared local direction heading</text:h>
            <text:p text:style-name="Single">single margin</text:p>
            <text:h text:style-name="HeadingPair" text:outline-level="1">separate heading pair</text:h>
            <text:h text:style-name="Pair" text:outline-level="1">shared heading pair</text:h>
            """;
        using var source = Package(body, automatic, Styles(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        var child = Style(styles, "Child");
        var grandchild = Style(styles, "Grandchild");
        var pair = Style(styles, "Pair");
        var paragraph = Paragraph(document, "body pair");
        Assert.Equal(Id(Style(styles, "Owner")), Parent(child));
        Assert.Equal(Id(child), Parent(grandchild));
        Assert.Equal(Id(grandchild), Parent(pair));
        Assert.Equal(Id(pair), Value(paragraph, "pStyle"));
        Assert.Equal("120", Spacing(pair, "before"));
        Assert.Equal("180", Spacing(pair, "after"));
        foreach (var node in new[] { child, grandchild, pair, paragraph })
        {
            Assert.Null(Value(node, "jc"));
            Assert.Null(Value(node, "bidi"));
        }
        AssertDirectionMask("DirectionMask", "local direction", bidi);
        AssertDirectionMask("OppositeDirectionMask", "opposite local direction", bidi == "0" ? "1" : "0");
        foreach (var node in new[]
        {
            Style(styles, "Single"), Style(styles, "HeadingPair"), Paragraph(document, "shared local direction heading"),
            Paragraph(document, "single margin"),
            Paragraph(document, "separate heading pair"), Paragraph(document, "shared heading pair")
        })
        {
            Assert.Equal(alignment, Value(node, "jc"));
            Assert.Equal(bidi, Value(node, "bidi"));
        }

        void AssertDirectionMask(string styleName, string text, string expectedDirection)
        {
            var mask = Style(styles, styleName);
            var bodyMask = Paragraph(document, text);
            Assert.Equal(Id(grandchild), Parent(mask));
            Assert.Equal(Id(mask), Value(bodyMask, "pStyle"));
            Assert.Equal("120", Spacing(mask, "before"));
            Assert.Equal("180", Spacing(mask, "after"));
            foreach (var node in new[] { mask, bodyMask })
            {
                Assert.Null(Value(node, "jc"));
                Assert.Equal(expectedDirection, Value(node, "bidi"));
            }
        }

        static string? Parent(XElement style) => (string?)style.Element(W + "basedOn")?.Attribute(W + "val");
        static string? Spacing(XElement node, string key) => (string?)node.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + key);
    }

    private static string Styles(string named) => "<office:styles>" + named + "</office:styles><office:master-styles/>";
    private static XElement Style(XDocument styles, string name) =>
        styles.Root!.Elements(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == name);
    private static XElement Paragraph(XDocument document, string text) =>
        document.Descendants(W + "p").Single(p => p.Descendants(W + "t").Any(t => t.Value == text));
    private static string? Value(XElement node, string key) => (string?)node.Element(W + "pPr")?.Element(W + key)?.Attribute(W + "val");
    private static string? Id(XElement style) => (string?)style.Attribute(W + "styleId");
}
