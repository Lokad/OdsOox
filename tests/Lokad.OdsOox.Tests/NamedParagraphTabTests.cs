using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class NamedParagraphTabTests
{
    private const string Stops = """
        <style:tab-stops><style:tab-stop style:position="72pt" style:type="left"/>
          <style:tab-stop style:position="168pt" style:type="right"/></style:tab-stops>
        """;

    private const string OwnerAndChild = """
        <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
        <style:style style:name="Owner" style:family="paragraph">
            <style:paragraph-properties>
        """ + Stops + """
            </style:paragraph-properties>
        </style:style>
        """;

    private const string FixedCellTabStyles = """
        <style:default-style style:family="paragraph">
          <style:paragraph-properties text:relative-tab-stop-position="false"/>
        </style:default-style>
        <style:style style:name="Standard" style:family="paragraph"/>
        <style:style style:name="Indents" style:family="paragraph" style:parent-style-name="Standard">
          <style:paragraph-properties fo:margin-left="36pt" fo:margin-right="18pt" fo:text-indent="9pt"/>
        </style:style>
        <style:style style:name="Bridge" style:family="paragraph" style:parent-style-name="Indents"/>
        <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="Bridge">
          <style:paragraph-properties><style:tab-stops>
            <style:tab-stop style:position="72pt"/>
            <style:tab-stop style:position="168pt" style:type="center" style:leader-text="."/>
          </style:tab-stops></style:paragraph-properties>
        </style:style>
        <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
        """;

    private const string Body = """
        <text:p text:style-name="Owner">owner<text:tab/>right</text:p>
        <text:p text:style-name="Child">child<text:tab/>right</text:p>
        """;

    [Fact]
    public async Task NamedStopsFollowTheOwnerAndImmediateChildInOrdinaryBodyOnly()
    {
        const string outside = """
            <style:style style:name="Outside" style:family="paragraph">
                <style:paragraph-properties>
            """ + Stops + """
                </style:paragraph-properties>
            </style:style>
            """;
        const string nearby = """
            <text:p text:style-name="Outside">outside<text:tab/>right</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell>
                <text:p text:style-name="Child">cell<text:tab/>right</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        const string pageDirection = """
            <style:default-style style:family="paragraph">
                <style:paragraph-properties style:writing-mode="page"/>
            </style:default-style>
            """;
        using var source = Package(Body + nearby, "", Named(pageDirection + OwnerAndChild + outside));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        Assert.Equal(new[] { "left:1440", "right:3360" }, TabStops(owner));
        Assert.Empty(TabStops(child));
        Assert.Equal(Id(owner), Val(child.Element(W + "basedOn")));
        Assert.Equal(Id(owner), Binding(Paragraph(doc, "owner")));
        Assert.Equal(Id(child), Binding(Paragraph(doc, "child")));
        Assert.Empty(TabStops(Paragraph(doc, "owner")));
        Assert.Empty(TabStops(Paragraph(doc, "child")));
        Assert.Equal(new[] { "left:1440", "right:3360" }, TabStops(Paragraph(doc, "outside")));
        Assert.Equal(new[] { "left:1440", "right:3360" }, TabStops(Paragraph(doc, "cell")));
    }

    [Theory]
    [InlineData("footnote", "1", "inherited", true)]
    [InlineData("endnote", "i", "inherited", true)]
    [InlineData("footnote", "1", "unindented", false)]
    [InlineData("endnote", "i", "multiple", false)]
    [InlineData("footnote", "1", "relative", false)]
    [InlineData("footnote", "1", "two-bridges", true)]
    [InlineData("endnote", "i", "two-bridges", true)]
    [InlineData("footnote", "1", "masked-bridge", false)]
    [InlineData("endnote", "i", "three-bridges", false)]
    [InlineData("footnote", "1", "paired-three-bridges", true)]
    [InlineData("endnote", "i", "paired-three-bridges", true)]
    [InlineData("footnote", "1", "paired-three-combined", true)]
    [InlineData("endnote", "i", "paired-three-combined-zero", true)]
    [InlineData("footnote", "1", "paired-three-masked", false)]
    [InlineData("endnote", "i", "paired-four-bridges", false)]
    [InlineData("footnote", "1", "paired", true)]
    [InlineData("endnote", "i", "paired", true)]
    [InlineData("footnote", "1", "paired-child-first", true)]
    [InlineData("footnote", "1", "paired-three-fixed-first", true)]
    [InlineData("endnote", "i", "paired-three-minimum-trailing", true)]
    [InlineData("footnote", "1", "paired-three-fixed-both", true)]
    [InlineData("endnote", "i", "paired-three-minimum-both", true)]
    [InlineData("footnote", "1", "paired-fixed-both-zero-first", false)]
    [InlineData("endnote", "i", "paired-minimum-both-zero-trailing", false)]
    [InlineData("endnote", "i", "paired-minimum-both-past-stop", false)]
    [InlineData("footnote", "1", "paired-fixed-line", true)]
    [InlineData("endnote", "i", "paired-fixed-line", true)]
    [InlineData("footnote", "1", "paired-minimum-line", true)]
    [InlineData("endnote", "i", "paired-minimum-line", true)]
    [InlineData("endnote", "i", "paired-fixed-competing", false)]
    [InlineData("footnote", "1", "single-fixed-line", false)]
    [InlineData("endnote", "i", "paired-fixed-tight", false)]
    [InlineData("footnote", "1", "paired-trailing-local", true)]
    [InlineData("endnote", "i", "paired-trailing-zero", true)]
    [InlineData("footnote", "1", "paired-trailing-past-stop", false)]
    [InlineData("endnote", "i", "paired-trailing-combined", true)]
    [InlineData("footnote", "1", "paired-combined-zero", true)]
    [InlineData("endnote", "i", "paired-combined-zero-trailing", true)]
    [InlineData("footnote", "1", "paired-combined-zero-firstline", true)]
    [InlineData("endnote", "i", "paired-combined-past-stop", false)]
    [InlineData("footnote", "1", "paired-combined-equal-firstline", false)]
    [InlineData("endnote", "i", "paired-child-zero", true)]
    [InlineData("footnote", "1", "paired-child-past-stop", false)]
    [InlineData("endnote", "i", "paired-child-replacement", false)]
    [InlineData("footnote", "1", "paired-right", false)]
    [InlineData("endnote", "i", "paired-unled", false)]
    [InlineData("footnote", "1", "paired-three", false)]
    public async Task NoteContinuationKeepsItsNamedAbsoluteTabAndCompleteInheritedIndents(
        string kind, string citation, string profile, bool inherits)
    {
        const string left = """<style:tab-stop style:position="72pt"/>""";
        const string centerDot = """<style:tab-stop style:position="168pt" style:type="center" style:leader-text="."/>""";
        var paired = profile.StartsWith("paired", StringComparison.Ordinal);
        var stops = profile switch
        {
            "multiple" => Stops,
            "paired-right" => $"<style:tab-stops>{left}{centerDot.Replace("center", "right", StringComparison.Ordinal)}</style:tab-stops>",
            "paired-unled" => $"<style:tab-stops>{left}" + """<style:tab-stop style:position="168pt" style:type="center"/></style:tab-stops>""",
            "paired-three" => $"<style:tab-stops>{left}{centerDot}" + """<style:tab-stop style:position="240pt"/></style:tab-stops>""",
            _ when paired => $"<style:tab-stops>{left}{centerDot}</style:tab-stops>",
            _ => $"<style:tab-stops>{left}</style:tab-stops>",
        };
        var group = profile == "unindented" ? ""
            : """<style:paragraph-properties fo:margin-left="36pt" fo:margin-right="18pt" fo:text-indent="9pt"/>""";
        var ownerParent = "Bridge";
        var extra = "";
        if (paired || profile is "two-bridges" or "masked-bridge" or "three-bridges")
        {
            ownerParent = "Near";
            var patch = profile == "masked-bridge" ? """<style:paragraph-properties fo:margin-right="27pt"/>""" : "";
            extra = $"""<style:style style:name="Near" style:family="paragraph" style:parent-style-name="Bridge">{patch}</style:style>""";
            if (profile is "three-bridges" or "paired-three-bridges" or "paired-three-combined"
                or "paired-three-combined-zero" or "paired-three-masked" or "paired-four-bridges"
                or "paired-three-fixed-first" or "paired-three-minimum-trailing"
                or "paired-three-fixed-both" or "paired-three-minimum-both")
            {
                ownerParent = "Third";
                var third = profile == "paired-three-masked" ? """<style:paragraph-properties fo:margin-right="27pt"/>""" : "";
                extra += $"""<style:style style:name="Third" style:family="paragraph" style:parent-style-name="Near">{third}</style:style>""";
                if (profile == "paired-four-bridges")
                {
                    ownerParent = "Fourth";
                    extra += """<style:style style:name="Fourth" style:family="paragraph" style:parent-style-name="Third"/>""";
                }
            }
        }
        var childIndent = profile switch
        {
            "paired-child-first" or "paired-child-replacement" or "paired-trailing-combined"
                or "paired-combined-zero-trailing" or "paired-combined-past-stop" or "paired-three-combined"
                or "paired-three-fixed-first" or "paired-three-fixed-both" or "paired-three-minimum-both"
                or "paired-minimum-both-zero-trailing" or "paired-minimum-both-past-stop" => 12,
            "paired-child-zero" or "paired-combined-zero" or "paired-combined-zero-firstline" or "paired-three-combined-zero"
                or "paired-fixed-both-zero-first" => 0,
            "paired-combined-equal-firstline" => 9,
            "paired-child-past-stop" => 60,
            _ => (int?)null,
        };
        var localTabs = profile == "paired-child-replacement"
            ? """<style:tab-stops><style:tab-stop style:position="84pt"/></style:tab-stops>""" : "";
        var childTrailing = profile switch
        {
            "paired-trailing-local" or "paired-trailing-combined" or "paired-combined-zero-firstline"
                or "paired-combined-equal-firstline" or "paired-three-combined" or "paired-three-minimum-trailing"
                or "paired-three-fixed-both" or "paired-three-minimum-both" or "paired-fixed-both-zero-first" => 45,
            "paired-trailing-zero" or "paired-combined-zero" or "paired-combined-zero-trailing" or "paired-three-combined-zero"
                or "paired-minimum-both-zero-trailing" => 0,
            "paired-trailing-past-stop" or "paired-combined-past-stop" or "paired-minimum-both-past-stop" => 100,
            _ => (int?)null,
        };
        var firstAttribute = childIndent is { } firstIndent
            ? $""" fo:text-indent="{firstIndent}pt" style:auto-text-indent="false" """ : "";
        var rightAttribute = childTrailing is { } trailing ? $""" fo:margin-right="{trailing}pt" """ : "";
        var minimum = profile is "paired-minimum-line" or "paired-three-minimum-trailing" or "paired-three-minimum-both"
            or "paired-minimum-both-zero-trailing" or "paired-minimum-both-past-stop";
        var linePoints = minimum || profile is "paired-fixed-line" or "paired-fixed-competing"
            or "single-fixed-line" or "paired-fixed-tight" or "paired-three-fixed-first"
            or "paired-three-fixed-both" or "paired-fixed-both-zero-first"
            ? (kind == "footnote" ? 18 : 24) : (int?)null;
        var lineAttribute = linePoints is { } points
            ? minimum ? $""" style:line-height-at-least="{points}pt" """
                : $""" fo:line-height="{points}pt" """
            : "";
        var marginAttribute = profile == "paired-fixed-competing" ? """ fo:margin-top="6pt" """ : "";
        var childProperties = childIndent is not null || childTrailing is not null || linePoints is not null
            ? $"""<style:paragraph-properties{firstAttribute}{rightAttribute}{lineAttribute}{marginAttribute}>{localTabs}</style:paragraph-properties>""" : "";
        var named = $"""
            <style:default-style style:family="paragraph">
              <style:paragraph-properties text:relative-tab-stop-position="{(profile == "relative" ? "true" : "false")}"/>
            </style:default-style>
            <style:style style:name="Standard" style:family="paragraph"/>
            <style:style style:name="Indents" style:family="paragraph" style:parent-style-name="Standard">{group}</style:style>
            <style:style style:name="Bridge" style:family="paragraph" style:parent-style-name="Indents"/>
            {extra}
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="{ownerParent}">
              <style:paragraph-properties>{stops}</style:paragraph-properties>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner">{childProperties}</style:style>
            """;
        const string noteBody = """
            <text:p text:style-name="Owner">citation<text:tab/>right</text:p>
            <text:p text:style-name="Owner">owner<text:tab/>right</text:p>
            <text:p text:style-name="Child">child<text:tab/>right</text:p>
            """;
        var content = paired ? noteBody.Replace("<text:tab/>right", "<text:tab/>mid<text:tab/>right", StringComparison.Ordinal) : noteBody;
        var note = TextDocumentNoteTests.Note(kind, citation, content, "");
        var pageWidth = profile == "paired-fixed-tight" ? 260 : 360;
        var page = $"""
            <office:automatic-styles><style:page-layout style:name="Page">
              <style:page-layout-properties fo:page-width="{pageWidth}pt" fo:page-height="612pt" fo:margin="48pt"/>
            </style:page-layout></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Standard" style:page-layout-name="Page"/></office:master-styles>
            """;
        var stylesPart = childTrailing is null && linePoints is null ? Named(named) : "<office:styles>" + named + "</office:styles>" + page;
        using var source = Package("<text:p>call" + note + "</text:p>", "", stylesPart);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var story = Read(zip, $"word/{kind}s.xml");
        var ancestor = Style(styles, "Indents");
        var bridge = Style(styles, "Bridge");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        string[] positions = profile switch
        {
            "multiple" or "paired-right" => ["left:1440", "right:3360"],
            "paired-three" => ["left:1440", "center:3360", "left:4800"],
            "relative" => ["left:2160"],
            _ when paired => ["left:1440", "center:3360"],
            _ => ["left:1440"],
        };
        Assert.Equal(positions, TabStops(owner));
        Assert.Equal(Id(ancestor), Val(bridge.Element(W + "basedOn")));
        Assert.Equal(Id(Style(styles, ownerParent)), Val(owner.Element(W + "basedOn")));
        Assert.Equal(Id(owner), Val(child.Element(W + "basedOn")));
        var first = NoteParagraph("citation");
        Assert.Equal(positions, TabStops(first));
        var ownerParagraph = NoteParagraph("owner");
        var childParagraph = NoteParagraph("child");
        if (profile == "paired")
        {
            var centered = Assert.Single(owner.Descendants(W + "tab"), tab => Val(tab) == "center");
            Assert.Equal("dot", (string?)centered.Attribute(W + "leader"));
        }
        Assert.Equal(Id(owner), Binding(ownerParagraph));
        Assert.Equal(Id(child), Binding(childParagraph));
        var replacement = profile == "paired-child-replacement";
        Assert.Equal(inherits ? [] : replacement ? ["clear:1440", "left:1680", "clear:3360"] : positions, TabStops(child));
        var ownerInherits = inherits || profile is "paired-child-past-stop" or "paired-trailing-past-stop"
            or "paired-combined-past-stop" or "paired-combined-equal-firstline"
            or "paired-minimum-line" or "paired-fixed-competing" or "single-fixed-line" or "paired-fixed-tight"
            or "paired-fixed-both-zero-first" or "paired-minimum-both-zero-trailing" or "paired-minimum-both-past-stop";
        Assert.Equal(ownerInherits ? [] : positions, TabStops(ownerParagraph));
        Assert.Equal(inherits ? [] : replacement ? ["left:1680"] : positions, TabStops(childParagraph));
        if (inherits)
        {
            Assert.Equal("720", (string?)Indent(ancestor)?.Attribute(W + "left"));
            Assert.Equal("360", (string?)Indent(ancestor)?.Attribute(W + "right"));
            Assert.Equal("180", (string?)Indent(ancestor)?.Attribute(W + "firstLine"));
            Assert.Equal("720", (string?)Indent(first)?.Attribute(W + "left"));
            Assert.All(new[] { bridge, owner, ownerParagraph, childParagraph }, node => Assert.Null(Indent(node)));
            if (childIndent is not null || childTrailing is not null)
            {
                var indentation = Assert.IsType<XElement>(Indent(child));
                Assert.Equal(childIndent is { } firstPoints ? Twips(firstPoints) : null, (string?)indentation.Attribute(W + "firstLine"));
                Assert.Equal(childTrailing is { } right ? Twips(right) : null, (string?)indentation.Attribute(W + "right"));
                Assert.Equal(childIndent is not null && childTrailing is not null ? 2 : 1, indentation.Attributes().Count());
            }
            else { Assert.Null(Indent(child)); }
            if (ownerParent is "Near" or "Third")
            {
                var near = Style(styles, "Near");
                Assert.Equal(Id(bridge), Val(near.Element(W + "basedOn")));
                Assert.Null(Indent(near));
                if (ownerParent == "Third")
                {
                    var third = Style(styles, "Third");
                    Assert.Equal(Id(near), Val(third.Element(W + "basedOn")));
                    Assert.Null(Indent(third));
                }
            }
        }

        else if (childTrailing is not null)
        {
            Assert.NotNull(Indent(childParagraph)?.Attribute(W + "left"));
            Assert.NotNull(Indent(childParagraph)?.Attribute(W + "right"));
            Assert.NotNull(Indent(childParagraph)?.Attribute(W + "firstLine"));
        }

        if (linePoints is { } localLine)
        {
            var styleSpacing = Assert.IsType<XElement>(Spacing(child));
            Assert.Equal(Twips(localLine), (string?)styleSpacing.Attribute(W + "line"));
            var rule = minimum ? "atLeast" : "exact";
            Assert.Equal(rule, (string?)styleSpacing.Attribute(W + "lineRule"));
            var direct = Spacing(childParagraph);
            Assert.Equal(inherits ? null : Twips(localLine), (string?)direct?.Attribute(W + "line"));
            Assert.Equal(inherits ? null : rule, (string?)direct?.Attribute(W + "lineRule"));
            Assert.Null(Spacing(first)?.Attribute(W + "line"));
        }

        static XElement? Spacing(XElement node) => node.Element(W + "pPr")?.Element(W + "spacing");
        XElement NoteParagraph(string label) => story.Descendants(W + "p").Single(p => Text(p) == label + (paired ? "\tmid\tright" : "\tright"));
        static string Twips(int points) => (points * 20).ToString(System.Globalization.CultureInfo.InvariantCulture);
        static XElement? Indent(XElement node) => node.Element(W + "pPr")?.Element(W + "ind");
    }

    [Theory]
    [InlineData("footnote", "1", 45, true)]
    [InlineData("endnote", "i", 45, true)]
    [InlineData("footnote", "1", 0, false)]
    [InlineData("endnote", "i", 100, false)]
    public async Task NoteTabOwnerKeepsItsOwnTrailingIndentAndIndependentInheritedIndents(
        string kind, string citation, int trailing, bool inherits)
    {
        var named = $"""
            <style:default-style style:family="paragraph">
              <style:paragraph-properties text:relative-tab-stop-position="false"/>
            </style:default-style>
            <style:style style:name="Standard" style:family="paragraph"/>
            <style:style style:name="Indents" style:family="paragraph" style:parent-style-name="Standard">
              <style:paragraph-properties fo:margin-left="36pt" fo:margin-right="18pt" fo:text-indent="9pt"/>
            </style:style>
            <style:style style:name="Bridge" style:family="paragraph" style:parent-style-name="Indents"/>
            <style:style style:name="Near" style:family="paragraph" style:parent-style-name="Bridge"/>
            <style:style style:name="Third" style:family="paragraph" style:parent-style-name="Near"/>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="Third">
              <style:paragraph-properties fo:margin-right="{trailing}pt">
                <style:tab-stops>
                  <style:tab-stop style:position="72pt"/>
                  <style:tab-stop style:position="168pt" style:type="center" style:leader-text="."/>
                </style:tab-stops>
              </style:paragraph-properties>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            """;
        const string page = """
            <office:automatic-styles><style:page-layout style:name="Page">
              <style:page-layout-properties fo:page-width="360pt" fo:page-height="612pt" fo:margin="48pt"/>
            </style:page-layout></office:automatic-styles>
            <office:master-styles><style:master-page style:name="Standard" style:page-layout-name="Page"/></office:master-styles>
            """;
        const string noteBody = """
            <text:p text:style-name="Owner">citation<text:tab/>mid<text:tab/>right</text:p>
            <text:p text:style-name="Owner">owner<text:tab/>mid<text:tab/>right</text:p>
            <text:p text:style-name="Child">child<text:tab/>mid<text:tab/>right</text:p>
            """;
        var note = TextDocumentNoteTests.Note(kind, citation, noteBody, "");
        using var source = Package("<text:p>call" + note + "</text:p>", "", "<office:styles>" + named + "</office:styles>" + page);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var story = Read(zip, $"word/{kind}s.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var original = Style(styles, "Indents");
        var sections = new[] { "Indents", "Bridge", "Near", "Third", "Owner", "Child" };
        for (var index = 1; index < sections.Length; index++)
        {
            var parent = Style(styles, sections[index - 1]);
            var descendant = Style(styles, sections[index]);
            Assert.Equal(Id(parent), Val(descendant.Element(W + "basedOn")));
        }
        var tabStops = new[] { "left:1440", "center:3360" };
        Assert.Equal(tabStops, TabStops(owner));
        Assert.Equal("dot", (string?)Assert.Single(owner.Descendants(W + "tab"), n => Val(n) == "center").Attribute(W + "leader"));
        var first = NoteParagraph("citation");
        Assert.Equal(tabStops, TabStops(first));
        Assert.Equal("720", (string?)Indent(first)?.Attribute(W + "left"));
        var ownerParagraph = NoteParagraph("owner");
        var childParagraph = NoteParagraph("child");
        Assert.Equal(Id(owner), Binding(ownerParagraph));
        Assert.Equal(Id(child), Binding(childParagraph));
        Assert.Equal(inherits ? [] : tabStops, TabStops(ownerParagraph));
        Assert.Equal(inherits ? [] : tabStops, TabStops(childParagraph));
        Assert.Equal(inherits ? [] : tabStops, TabStops(child));
        var twips = (trailing * 20).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(twips, (string?)Indent(first)?.Attribute(W + "right"));
        Assert.Equal(twips, (string?)Indent(owner)?.Attribute(W + "right"));
        if (inherits)
        {
            Assert.Equal("720", (string?)Indent(original)?.Attribute(W + "left"));
            Assert.Equal("360", (string?)Indent(original)?.Attribute(W + "right"));
            Assert.Equal("180", (string?)Indent(original)?.Attribute(W + "firstLine"));
            Assert.Equal(W + "right", Assert.Single(Assert.IsType<XElement>(Indent(owner)).Attributes()).Name);
            Assert.All(sections[1..4], name => Assert.Null(Indent(Style(styles, name))));
            Assert.All(new[] { child, ownerParagraph, childParagraph }, node => Assert.Null(Indent(node)));
        }
        else
        {
            Assert.Equal(twips, (string?)Indent(childParagraph)?.Attribute(W + "right"));
        }

        XElement NoteParagraph(string label) => story.Descendants(W + "p").Single(p => Text(p) == label + "\tmid\tright");
        static XElement? Indent(XElement node) => node.Element(W + "pPr")?.Element(W + "ind");
    }

    [Theory]
    [InlineData("left", 300, true)]
    [InlineData("right", 300, false)]
    [InlineData("left", 150, false)]
    public async Task FittingAbsoluteTabsAndIndentsStayEditableInLeadingFixedCells(string alignment, int width, bool inherits)
    {
        const string body = """
            <table:table table:style-name="Fixed"><table:table-column table:style-name="Column"/>
              <table:table-row><table:table-cell><text:p text:style-name="Owner">owner<text:tab/>right</text:p></table:table-cell></table:table-row>
              <table:table-row><table:table-cell><text:p text:style-name="Child">child<text:tab/>right</text:p></table:table-cell></table:table-row>
            </table:table>
            """;
        var table = $"""
            <style:style style:name="Fixed" style:family="table">
              <style:table-properties table:align="{alignment}" style:width="{width}pt"/>
            </style:style>
            <style:style style:name="Column" style:family="table-column">
              <style:table-column-properties style:column-width="{width}pt"/>
            </style:style>
            """;
        using var source = Package(body, table, Named(FixedCellTabStyles));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var ancestor = Style(styles, "Indents");
        var bridge = Style(styles, "Bridge");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        Assert.Equal(Id(ancestor), Val(bridge.Element(W + "basedOn")));
        Assert.Equal(Id(bridge), Val(owner.Element(W + "basedOn")));
        Assert.Equal(Id(owner), Val(child.Element(W + "basedOn")));
        string[] stops = ["left:1440", "center:3360"];
        Assert.Equal(stops, TabStops(owner));
        Assert.Equal("dot", (string?)Assert.Single(owner.Descendants(W + "tab"), n => Val(n) == "center").Attribute(W + "leader"));
        Assert.Equal("720", (string?)Indent(ancestor)?.Attribute(W + "left"));
        Assert.Equal("360", (string?)Indent(ancestor)?.Attribute(W + "right"));
        Assert.Equal("180", (string?)Indent(ancestor)?.Attribute(W + "firstLine"));
        var ownerParagraph = Paragraph(doc, "owner");
        var childParagraph = Paragraph(doc, "child");
        Assert.Equal(Id(owner), Binding(ownerParagraph));
        Assert.Equal(Id(child), Binding(childParagraph));
        Assert.All(new[] { child, ownerParagraph, childParagraph }, node => Assert.Equal(inherits ? [] : stops, TabStops(node)));
        Assert.All(new[] { bridge, owner, child, ownerParagraph, childParagraph }, node =>
        {
            if (inherits) { Assert.Null(Indent(node)); }
            else { Assert.Equal("180", (string?)Indent(node)?.Attribute(W + "firstLine")); }
        });

        static XElement? Indent(XElement node) => node.Element(W + "pPr")?.Element(W + "ind");
    }

    [Fact]
    public Task FixedGridKeepsNamedTabsOnlyInTheFittingCell() => AssertFixedGrid("left", 300, true);

    [Theory]
    [InlineData(300, true)]
    [InlineData(500, false)]
    public Task CenteredFixedGridKeepsNamedTabsWhenTheTableAndCellFit(int wideWidth, bool inherits) =>
        AssertFixedGrid("center", wideWidth, inherits);

    private static async Task AssertFixedGrid(string alignment, int wideWidth, bool inherits)
    {
        const string body = """
            <table:table table:style-name="Fixed">
              <table:table-column table:style-name="Wide"/>
              <table:table-column table:style-name="Narrow"/>
              <table:table-row>
                <table:table-cell><text:p text:style-name="Child">wide<text:tab/>right</text:p></table:table-cell>
                <table:table-cell><text:p text:style-name="Child">narrow<text:tab/>right</text:p></table:table-cell>
              </table:table-row>
            </table:table>
            """;
        var table = $"""
            <style:style style:name="Fixed" style:family="table">
              <style:table-properties table:align="{alignment}" style:width="{wideWidth + 150}pt"/>
            </style:style>
            <style:style style:name="Wide" style:family="table-column">
              <style:table-column-properties style:column-width="{wideWidth}pt"/>
            </style:style>
            <style:style style:name="Narrow" style:family="table-column">
              <style:table-column-properties style:column-width="150pt"/>
            </style:style>
            """;
        using var source = Package(body, table, Named(FixedCellTabStyles));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var child = Style(styles, "Child");
        var wide = Paragraph(doc, "wide");
        var narrow = Paragraph(doc, "narrow");
        Assert.Equal(Id(child), Binding(wide));
        Assert.Equal(Id(child), Binding(narrow));
        string[] stops = ["left:1440", "center:3360"];
        Assert.Equal(inherits ? [] : stops, TabStops(child));
        Assert.Equal(inherits ? [] : stops, TabStops(wide));
        Assert.Equal(inherits ? null : "180", (string?)wide.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "firstLine"));
        Assert.Equal(stops, TabStops(narrow));
        Assert.Equal("180", (string?)narrow.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "firstLine"));
    }

    private const string TabEmphasisStyles = """
        <style:style style:name="Emphasis" style:family="paragraph" style:parent-style-name="Owner">
          <style:text-properties fo:font-weight="bold" fo:font-style="italic" fo:color="#9e184d"/>
        </style:style>
        <style:style style:name="Size" style:family="paragraph" style:parent-style-name="Owner">
          <style:text-properties fo:font-weight="bold" fo:font-size="14pt"/>
        </style:style>
        """;

    [Fact]
    public async Task FixedCellKeepsLocalEmphasisOnItsChildAndGeometryOnItsNamedOwners()
    {
        const string body = """
            <table:table table:style-name="Fixed"><table:table-column table:style-name="Column"/>
              <table:table-row><table:table-cell><text:p text:style-name="Emphasis">emphasis<text:tab/>right</text:p></table:table-cell></table:table-row>
              <table:table-row><table:table-cell><text:p text:style-name="Size">size<text:tab/>right</text:p></table:table-cell></table:table-row>
            </table:table>
            """;
        const string table = """
            <style:style style:name="Fixed" style:family="table">
              <style:table-properties table:align="left" style:width="300pt"/>
            </style:style>
            <style:style style:name="Column" style:family="table-column">
              <style:table-column-properties style:column-width="300pt"/>
            </style:style>
            """;
        using var source = Package(body, table, Named(FixedCellTabStyles + TabEmphasisStyles));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var emphasis = Style(styles, "Emphasis");
        var run = emphasis.Element(W + "rPr");
        Assert.Equal("1", Val(run?.Element(W + "b")));
        Assert.Equal("1", Val(run?.Element(W + "i")));
        Assert.Equal("9E184D", Val(run?.Element(W + "color")));
        Assert.Equal(Id(owner), Val(emphasis.Element(W + "basedOn")));
        Assert.Empty(TabStops(emphasis));
        var paragraph = Paragraph(doc, "emphasis");
        Assert.Equal(Id(emphasis), Binding(paragraph));
        Assert.Empty(TabStops(paragraph));
        Assert.Null(paragraph.Element(W + "pPr")?.Element(W + "ind"));

        var direct = Paragraph(doc, "size");
        Assert.Equal(["left:1440", "center:3360"], TabStops(direct));
        Assert.Equal("180", (string?)direct.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "firstLine"));
    }

    [Theory]
    [InlineData("footnote", "footnotes")]
    [InlineData("endnote", "endnotes")]
    public async Task NoteContinuationKeepsLocalEmphasisAndUsesTheNamedTabAndIndentOwners(string kind, string part)
    {
        const string noteBody = """
            <text:p text:style-name="Emphasis">numbered<text:tab/>right</text:p>
            <text:p text:style-name="Emphasis">continuation <text:span text:style-name="Matching">fixed</text:span> tail <text:span text:style-name="Reset">reset</text:span><text:tab/>right</text:p>
            <text:p text:style-name="Size">size<text:tab/>right</text:p>
            """;
        const string directText = """
            <style:style style:name="Matching" style:family="text">
              <style:text-properties fo:font-weight="bold" fo:font-style="italic" fo:color="#9e184d"/>
            </style:style>
            <style:style style:name="Reset" style:family="text">
              <style:text-properties fo:font-weight="normal" fo:font-style="normal" fo:color="#284329"/>
            </style:style>
            """;
        var note = TextDocumentNoteTests.Note(kind, "1", noteBody, "");
        using var source = Package("<text:p>call" + note + "</text:p>", directText, Named(FixedCellTabStyles + TabEmphasisStyles));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var emphasis = Style(styles, "Emphasis");
        var story = Read(zip, $"word/{part}.xml");
        var continuation = Assert.Single(story.Descendants(W + "p"),
            paragraph => paragraph.Descendants(W + "t").Any(text => text.Value.Trim() == "continuation"));
        Assert.Equal(Id(emphasis), Binding(continuation));
        Assert.Empty(TabStops(emphasis));
        Assert.Empty(TabStops(continuation));
        Assert.Null(continuation.Element(W + "pPr")?.Element(W + "ind"));

        foreach (var token in new[] { "continuation", "tail", "right" })
        {
            var properties = Properties(continuation, token);
            Assert.Null(properties.Element(W + "b"));
            Assert.Null(properties.Element(W + "i"));
            Assert.Null(properties.Element(W + "color"));
        }
        CheckEmphasis(emphasis.Element(W + "rPr")!, "1", "9E184D");
        CheckEmphasis(Properties(continuation, "fixed"), "1", "9E184D");
        CheckEmphasis(Properties(continuation, "reset"), "0", "284329");
        CheckEmphasis(Properties(Paragraph(story, "numbered"), "numbered"), "1", "9E184D");

        foreach (var direct in new[] { Paragraph(story, "numbered"), Paragraph(story, "size") })
        {
            Assert.Equal(["left:1440", "center:3360"], TabStops(direct));
            Assert.Equal("180", (string?)direct.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "firstLine"));
        }

        static XElement Properties(XElement paragraph, string token) =>
            Assert.Single(paragraph.Elements(W + "r"), run => run.Element(W + "t")?.Value.Trim() == token).Element(W + "rPr")!;

        static void CheckEmphasis(XElement properties, string enabled, string color)
        {
            Assert.Equal(enabled, (string?)properties.Element(W + "b")?.Attribute(W + "val"));
            Assert.Equal(enabled, (string?)properties.Element(W + "i")?.Attribute(W + "val"));
            Assert.Equal(color, (string?)properties.Element(W + "color")?.Attribute(W + "val"));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NamedEmptyResetAndAutomaticReplacementBlockTheInheritedBranch(bool reset)
    {
        var local = """
            <style:style style:name="Local" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties><style:tab-stops>
            """ + (reset ? "" : """<style:tab-stop style:position="91pt"/>""") + """
                </style:tab-stops></style:paragraph-properties>
            </style:style>
            """;
        using var source = Package(Body + """<text:p text:style-name="Local">local<text:tab/>right</text:p>""",
            reset ? "" : local, Named(reset ? local + OwnerAndChild : OwnerAndChild));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        Assert.Equal(new[] { "left:1440", "right:3360" }, TabStops(Style(styles, "Child")));
        Assert.Equal(new[] { "left:1440", "right:3360" }, TabStops(Paragraph(doc, "owner")));
        Assert.Equal(new[] { "left:1440", "right:3360" }, TabStops(Paragraph(doc, "child")));
        Assert.Equal(reset ? new[] { "clear:1440", "clear:3360" }
            : new[] { "clear:1440", "left:1820", "clear:3360" }, TabStops(Style(styles, "Local")));
    }

    [Theory]
    [InlineData("""fo:margin-left="5pt" """, false, "left:1540")]
    [InlineData("""style:contextual-spacing="true" """, false, "left:1440")]
    [InlineData("", true, "left:1440")]
    [InlineData("""style:writing-mode="rl-tb" """, false, "left:1440")]
    public async Task IndentedContextualAndDefaultStopsRetainDirectValues(string attributes, bool defaultSet, string position)
    {
        var named = OwnerAndChild.Replace("<style:paragraph-properties>", "<style:paragraph-properties " + attributes + ">",
            StringComparison.Ordinal);
        if (defaultSet)
        {
            named = """
                <style:default-style style:family="paragraph"><style:paragraph-properties>
                    <style:tab-stops><style:tab-stop style:position="36pt"/></style:tab-stops>
                </style:paragraph-properties></style:default-style>
                """ + named;
        }
        using var source = Package(Body, "", Named(named));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var doc = Read(zip, "word/document.xml");
        Assert.Contains(position, TabStops(Paragraph(doc, "owner")));
        Assert.Contains(position, TabStops(Paragraph(doc, "child")));
    }

    [Fact]
    public async Task UnmappedContainingPageDirectionRetainsDirectTabsAndDiagnostic()
    {
        const string directions = """
            <style:default-style style:family="paragraph">
                <style:paragraph-properties style:writing-mode="page"/>
            </style:default-style>
            """;
        var named = "<office:styles>" + directions + OwnerAndChild + "</office:styles>" + """
            <office:automatic-styles>
              <style:page-layout style:name="Layout">
                <style:page-layout-properties style:writing-mode="tb-lr"/>
              </style:page-layout>
            </office:automatic-styles>
            <office:master-styles><style:master-page style:name="Standard" style:page-layout-name="Layout"/></office:master-styles>
            """;
        using var source = Package(Body, "", named);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var result = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains("page writing mode", Assert.Single(sink.Diagnostics).Message);
        using var zip = new ZipArchive(new MemoryStream(result));
        var doc = Read(zip, "word/document.xml");
        Assert.Equal(new[] { "left:1440", "right:3360" }, TabStops(Paragraph(doc, "owner")));
        Assert.Equal(new[] { "left:1440", "right:3360" }, TabStops(Paragraph(doc, "child")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeepNamedTabsFollowPlainBranchesUnlessAnAuthoredResetBlocksTheOwner(bool reset)
    {
        const string branches = """
            <style:style style:name="Bridge" style:family="paragraph" style:parent-style-name="Child"/>
            <style:style style:name="Leaf" style:family="paragraph" style:parent-style-name="Bridge"/>
            <style:style style:name="Peer" style:family="paragraph" style:parent-style-name="Bridge"/>
            <style:style style:name="StyledBridge" style:family="paragraph" style:parent-style-name="Bridge">
                <style:paragraph-properties fo:margin-top="5pt"/>
            </style:style>
            <style:style style:name="StyledLeaf" style:family="paragraph" style:parent-style-name="StyledBridge"/>
            """;
        const string resetStyle = """
            <style:style style:name="Reset" style:family="paragraph" style:parent-style-name="Leaf">
                <style:paragraph-properties><style:tab-stops/></style:paragraph-properties>
            </style:style>
            """;
        const string body = """
            <text:p text:style-name="Leaf">leaf<text:tab/>right</text:p>
            <text:p text:style-name="StyledLeaf">styled<text:tab/>right</text:p>
            <text:h text:style-name="Leaf" text:outline-level="1">heading<text:tab/>right</text:h>
            <table:table><table:table-column/><table:table-row><table:table-cell>
                <text:p text:style-name="Child">cell<text:tab/>right</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        using var source = Package(body, "", Named(OwnerAndChild + branches + (reset ? resetStyle : "")));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        string[] stops = ["left:1440", "right:3360"];
        Assert.Equal(stops, TabStops(Style(styles, "Owner")));
        Chain("Owner", "Child", "Bridge", "Leaf");
        Chain("Bridge", "Peer");
        Chain("Bridge", "StyledBridge", "StyledLeaf");
        foreach (var name in new[] { "Child", "Bridge", "Leaf", "Peer" })
        {
            Assert.Equal(reset ? stops : [], TabStops(Style(styles, name)));
        }
        var leaf = Paragraph(doc, "leaf");
        Assert.Equal(Id(Style(styles, "Leaf")), Binding(leaf));
        Assert.Equal(reset ? stops : [], TabStops(leaf));
        foreach (var name in new[] { "StyledBridge", "StyledLeaf" })
        {
            Assert.Equal(stops, TabStops(Style(styles, name)));
        }
        foreach (var name in new[] { "styled", "heading", "cell" })
        {
            Assert.Equal(stops, TabStops(Paragraph(doc, name)));
        }
        if (reset) { Assert.Equal(new[] { "clear:1440", "clear:3360" }, TabStops(Style(styles, "Reset"))); }

        void Chain(params string[] names)
        {
            for (var index = 1; index < names.Length; index++)
            {
                Assert.Equal(Id(Style(styles, names[index - 1])), Val(Style(styles, names[index]).Element(W + "basedOn")));
            }
        }
    }

    [Theory]
    [InlineData("center", "", true, false)]
    [InlineData("left", ".", true, false)]
    [InlineData("center", ".", true, false)]
    [InlineData("left", "-", false, false)]
    [InlineData("char", ".", false, false)]
    [InlineData("center", ".", false, true)]
    public async Task CenteredOrDottedNamedStopsStayEditableWithinTheQualifiedGraph(
        string alignment, string fill, bool inherits, bool partialReplacement)
    {
        var leader = fill == "" ? "" : $"""style:leader-text="{fill}" """;
        var named = $"""
            <style:style style:name="Owner" style:family="paragraph">
              <style:paragraph-properties><style:tab-stops>
                <style:tab-stop style:position="72pt" style:type="{alignment}" style:char="." {leader}/>
                <style:tab-stop style:position="168pt" style:type="right" {leader}/>
              </style:tab-stops></style:paragraph-properties>
              <style:text-properties fo:language="en" fo:country="US"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            <style:style style:name="Leaf" style:family="paragraph" style:parent-style-name="Child"/>
            """;
        const string replacement = """
            <style:style style:name="Partial" style:family="paragraph" style:parent-style-name="Leaf">
              <style:paragraph-properties><style:tab-stops>
                <style:tab-stop style:position="102pt" style:type="left"/>
              </style:tab-stops></style:paragraph-properties>
            </style:style>
            """;
        const string body = """
            <text:p text:style-name="Leaf">leaf<text:tab/>right</text:p>
            <text:h text:style-name="Leaf" text:outline-level="1">heading<text:tab/>right</text:h>
            """;
        using var source = Package(body, "", Named(named + (partialReplacement ? replacement : "")));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var leaf = Style(styles, "Leaf");
        var paragraph = Paragraph(doc, "leaf");
        Assert.Equal(Id(owner), Val(child.Element(W + "basedOn")));
        Assert.Equal(Id(child), Val(leaf.Element(W + "basedOn")));
        Assert.Equal(Id(leaf), Binding(paragraph));
        var nativeAlignment = alignment == "char" ? "decimal" : alignment;
        string? nativeLeader = fill switch { "." => "dot", "-" => "hyphen", _ => null };
        AssertStops(owner);
        AssertStops(Paragraph(doc, "heading"));
        foreach (var node in new[] { child, leaf, paragraph })
        {
            if (inherits) { Assert.Empty(TabStops(node)); }
            else { AssertStops(node); }
        }
        if (partialReplacement)
        {
            Assert.Equal(new[] { "clear:1440", "left:2040", "clear:3360" }, TabStops(Style(styles, "Partial")));
        }

        void AssertStops(XElement node)
        {
            Assert.Equal(new[] { nativeAlignment + ":1440", "right:3360" }, TabStops(node));
            var tabs = node.Element(W + "pPr")?.Element(W + "tabs")?.Elements(W + "tab") ?? [];
            Assert.All(tabs, tab => Assert.Equal(nativeLeader, (string?)tab.Attribute(W + "leader")));
        }
    }

    [Theory]
    [InlineData("direct", false, true)]
    [InlineData("ancestor", false, true)]
    [InlineData("ancestor", true, false)]
    [InlineData("root", false, false)]
    [InlineData("reset", false, false)]
    public async Task MarginRelativeTabsKeepTheNamedIndentGroupEditable(
        string ownership, bool relativeToIndent, bool inherits)
    {
        var rootIndent = ownership == "root" ? """<style:paragraph-properties fo:margin-left="36pt"/>""" : "";
        var parent = ownership is "direct" or "root" ? "Standard" : "IndentOwner";
        var local = ownership switch
        {
            "direct" => """fo:margin-left="36pt" fo:margin-right="0pt" fo:text-indent="0pt" """,
            "reset" => """fo:margin-right="0pt" fo:text-indent="0pt" """,
            _ => ""
        };
        var named = $"""
            <style:style style:name="Standard" style:family="paragraph">{rootIndent}</style:style>
            <style:style style:name="IndentOwner" style:family="paragraph" style:parent-style-name="Standard">
              <style:paragraph-properties fo:margin-left="36pt"/>
            </style:style>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="{parent}">
              <style:paragraph-properties {local}>{Stops}</style:paragraph-properties>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            <style:style style:name="Leaf" style:family="paragraph" style:parent-style-name="Child"/>
            <style:style style:name="Mask" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties fo:margin-left="36pt"/>
            </style:style>
            """;
        const string body = Body + """
            <text:p text:style-name="Leaf">leaf<text:tab/>right</text:p>
            <text:p text:style-name="Mask">mask<text:tab/>right</text:p>
            <text:h text:style-name="Leaf" text:outline-level="1">heading<text:tab/>right</text:h>
            """;
        using var source = Package(body, "", Named(named));
        var origin = relativeToIndent ? "true" : "false";
        DocumentSettingsTests.AddSettings(source, $"""
            <c:config-item-set c:name="app:configuration-settings">
              <c:config-item c:name="TabsRelativeToIndent" c:type="boolean">{origin}</c:config-item>
            </c:config-item-set>
            """);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var leaf = Style(styles, "Leaf");
        Assert.Equal(Id(Style(styles, parent)), Val(owner.Element(W + "basedOn")));
        Assert.Equal(Id(owner), Val(child.Element(W + "basedOn")));
        Assert.Equal(Id(child), Val(leaf.Element(W + "basedOn")));
        string[] stops = relativeToIndent ? ["left:2160", "right:4080"] : ["left:1440", "right:3360"];
        Assert.Equal(stops, TabStops(owner));
        Assert.Equal(ownership == "ancestor" && inherits ? null : "720", Left(owner));
        foreach (var node in new[] { child, leaf, Paragraph(doc, "owner"), Paragraph(doc, "child"), Paragraph(doc, "leaf") })
        {
            Assert.Equal(inherits ? [] : stops, TabStops(node));
            if (inherits) { Assert.Null(node.Element(W + "pPr")?.Element(W + "ind")); }
            else { Assert.Equal("720", Left(node)); }
        }
        foreach (var node in new[] { Style(styles, "Mask"), Paragraph(doc, "mask"), Paragraph(doc, "heading") })
        {
            Assert.Equal(stops, TabStops(node));
            Assert.Equal("720", Left(node));
        }

        static string? Left(XElement node) => (string?)node.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "left");
    }

    [Theory]
    [InlineData("-", "hyphen", false)]
    [InlineData("_", "underscore", false)]
    [InlineData("·", "middleDot", false)]
    [InlineData("-", "hyphen", true)]
    [InlineData("_", "underscore", true)]
    [InlineData("·", "middleDot", true)]
    public async Task NativeLeadersFollowTheNamedAbsoluteTabOwnerWhileCellFormattingStaysDirect(
        string fill, string leader, bool relativeToIndent)
    {
        var named = $"""
            <style:style style:name="Standard" style:family="paragraph"/>
            <style:style style:name="IndentOwner" style:family="paragraph" style:parent-style-name="Standard">
              <style:paragraph-properties fo:margin-left="36pt"/>
            </style:style>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="IndentOwner">
              <style:paragraph-properties><style:tab-stops>
                <style:tab-stop style:position="144pt" style:type="center" style:leader-text="{fill}"/>
                <style:tab-stop style:position="288pt" style:type="right" style:leader-text="{fill}"/>
              </style:tab-stops></style:paragraph-properties>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            <style:style style:name="Leaf" style:family="paragraph" style:parent-style-name="Child"/>
            """;
        const string body = """
            <text:p text:style-name="Leaf">body<text:tab/>right</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell>
                <text:p text:style-name="Leaf">cell<text:tab/>right</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        using var source = Package(body, "", Named(named));
        var origin = relativeToIndent ? "true" : "false";
        DocumentSettingsTests.AddSettings(source, $"""
            <c:config-item-set c:name="app:configuration-settings">
              <c:config-item c:name="TabsRelativeToIndent" c:type="boolean">{origin}</c:config-item>
            </c:config-item-set>
            """);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var leaf = Style(styles, "Leaf");
        Assert.Equal(Id(Style(styles, "IndentOwner")), Val(owner.Element(W + "basedOn")));
        Assert.Equal(Id(owner), Val(child.Element(W + "basedOn")));
        Assert.Equal(Id(child), Val(leaf.Element(W + "basedOn")));
        Assert.Equal(Id(leaf), Binding(Paragraph(doc, "body")));
        Assert.Equal(Id(leaf), Binding(Paragraph(doc, "cell")));
        AssertNativeStops(owner);
        AssertNativeStops(Paragraph(doc, "cell"));
        Assert.Equal("720", Left(Paragraph(doc, "cell")));
        foreach (var node in new[] { owner, child, leaf, Paragraph(doc, "body") })
        {
            if (relativeToIndent)
            {
                AssertNativeStops(node);
                Assert.Equal("720", Left(node));
            }
            else
            {
                if (node != owner) { Assert.Empty(TabStops(node)); }
                Assert.Null(node.Element(W + "pPr")?.Element(W + "ind"));
            }
        }

        void AssertNativeStops(XElement node)
        {
            string[] stops = relativeToIndent ? ["center:3600", "right:6480"] : ["center:2880", "right:5760"];
            Assert.Equal(stops, TabStops(node));
            var tabs = node.Element(W + "pPr")?.Element(W + "tabs")?.Elements(W + "tab") ?? [];
            Assert.All(tabs, tab => Assert.Equal(leader, (string?)tab.Attribute(W + "leader")));
        }

        static string? Left(XElement node) => (string?)node.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "left");
    }

    [Theory]
    [InlineData("direct", 9, true)]
    [InlineData("ancestor", 9, true)]
    [InlineData("partial", 9, true)]
    [InlineData("reset-right", 9, true)]
    [InlineData("partial-right", 9, true)]
    [InlineData("partial-first", 9, true)]
    [InlineData("partial-both", 9, true)]
    [InlineData("right-zero-with-first", 9, true)]
    [InlineData("first-zero-with-right", 9, true)]
    [InlineData("both-zero", 9, true)]
    [InlineData("bridge", 9, true)]
    [InlineData("bridge-twice", 9, true)]
    [InlineData("bridge-overrides", 9, true)]
    [InlineData("bridge-thrice", 9, true)]
    [InlineData("bridge-four", 9, true)]
    [InlineData("bridge-color", 9, true)]
    [InlineData("bridge-translucent", 9, false)]
    [InlineData("child-color", 9, true)]
    [InlineData("bridge-italic", 9, true)]
    [InlineData("child-bold", 9, true)]
    [InlineData("bridge-emphasis-color", 9, true)]
    [InlineData("bridge-emphasis-reset", 9, true)]
    [InlineData("bridge-mask", 9, false)]
    [InlineData("ancestor", -9, false)]
    [InlineData("ancestor", null, false)]
    [InlineData("relative", 9, false)]
    public async Task AbsoluteNamedTabsInheritCompleteNonhangingIndentGroups(string ownership, int? firstLine, bool inherits)
    {
        var firstLineProperty = firstLine is { } first ? $"""fo:text-indent="{first}pt" """ : "";
        var completeGroup = $"""fo:margin-left="36pt" fo:margin-right="18pt" {firstLineProperty}""";
        var parentGroup = ownership == "direct" ? """fo:margin-left="36pt" """ : completeGroup;
        int? localRight = ownership switch
        {
            "partial-right" or "partial-both" or "first-zero-with-right" => 25,
            "reset-right" or "right-zero-with-first" or "both-zero" or "bridge-overrides" => 0,
            _ => null
        };
        int? localFirst = ownership switch
        {
            "partial-first" or "partial-both" or "right-zero-with-first" or "bridge-overrides" => 13,
            "partial" or "first-zero-with-right" or "both-zero" => 0,
            _ => null
        };
        var rightProperty = localRight is { } right ? $"""fo:margin-right="{right}pt" """ : "";
        var firstProperty = localFirst is { } indent ? $"""fo:text-indent="{indent}pt" """ : "";
        var localGroup = ownership == "direct" ? completeGroup : rightProperty + firstProperty;
        const string color = """<style:text-properties fo:color="#9f2155" loext:opacity="100%" xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"/>""";
        const string bold = """<style:text-properties fo:font-weight="bold"/>""";
        const string italic = """<style:text-properties fo:font-style="italic"/>""";
        const string reset = """<style:text-properties fo:font-weight="normal" fo:font-style="normal"/>""";
        var childFormatting = ownership switch { "child-color" => color, "child-bold" => bold, _ => "" };
        var parentFormatting = ownership == "bridge-emphasis-reset"
            ? """<style:text-properties fo:font-weight="bold" fo:font-style="italic"/>""" : "";
        var bridges = ownership switch
        {
            "bridge-twice" => 2,
            "bridge-thrice" => 3,
            "bridge-four" => 4,
            _ when ownership.StartsWith("bridge", StringComparison.Ordinal) => 1,
            _ => 0
        };
        var parent = "IndentOwner";
        var intermediates = new System.Text.StringBuilder();
        for (var index = 1; index <= bridges; index++)
        {
            var name = $"Between{index}";
            var properties = ownership switch
            {
                "bridge-mask" => """<style:paragraph-properties fo:margin-right="12pt"/>""",
                "bridge-color" => color,
                "bridge-translucent" => color.Replace("100%", "70%", StringComparison.Ordinal),
                "bridge-italic" => italic,
                "bridge-emphasis-color" => color[..^2] + """ fo:font-weight="bold" fo:font-style="italic"/>""",
                "bridge-emphasis-reset" => reset,
                _ => ""
            };
            intermediates.Append($"""
                <style:style style:name="{name}" style:family="paragraph" style:parent-style-name="{parent}">{properties}</style:style>
                """);
            parent = name;
        }
        var named = $"""
            <style:style style:name="Standard" style:family="paragraph"/>
            <style:style style:name="IndentOwner" style:family="paragraph" style:parent-style-name="Standard">
              <style:paragraph-properties {parentGroup}/>{parentFormatting}
            </style:style>
            {intermediates}
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="{parent}">
              <style:paragraph-properties {localGroup}>{Stops}</style:paragraph-properties>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner">{childFormatting}</style:style>
            <style:style style:name="Leaf" style:family="paragraph" style:parent-style-name="Child"/>
            """;
        const string body = Body + """
            <text:p text:style-name="Leaf">leaf<text:tab/>right</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell>
                <text:p text:style-name="Leaf">cell<text:tab/>right</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        using var source = Package(body, "", Named(named));
        var origin = ownership == "relative" ? "true" : "false";
        DocumentSettingsTests.AddSettings(source, $"""
            <c:config-item-set c:name="app:configuration-settings">
              <c:config-item c:name="TabsRelativeToIndent" c:type="boolean">{origin}</c:config-item>
            </c:config-item-set>
            """);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var leaf = Style(styles, "Leaf");
        Assert.Equal(Id(Style(styles, parent)), Val(owner.Element(W + "basedOn")));
        for (var index = 1; index <= bridges; index++)
        {
            var bridge = Style(styles, $"Between{index}");
            Assert.Equal(Id(Style(styles, index == 1 ? "IndentOwner" : $"Between{index - 1}")), Val(bridge.Element(W + "basedOn")));
            if (inherits) { Assert.Null(Indent(bridge)); }
            else { AssertIndent(bridge); }
        }
        Assert.Equal(Id(owner), Val(child.Element(W + "basedOn")));
        Assert.Equal(Id(child), Val(leaf.Element(W + "basedOn")));
        Assert.Equal(Id(leaf), Binding(Paragraph(doc, "leaf")));
        Assert.Equal(Id(leaf), Binding(Paragraph(doc, "cell")));
        AssertStops(owner);
        if (localRight is not null || localFirst is not null)
        {
            var element = Assert.IsType<XElement>(Indent(owner));
            Assert.Equal(Twips(localRight), (string?)element.Attribute(W + "right"));
            Assert.Equal(Twips(localFirst), (string?)element.Attribute(W + "firstLine"));
            Assert.Null(element.Attribute(W + "left"));
            Assert.Null(element.Attribute(W + "hanging"));
        }
        else if (inherits && ownership != "direct") { Assert.Null(Indent(owner)); }
        else { AssertIndent(owner); }
        foreach (var node in new[] { child, leaf, Paragraph(doc, "owner"), Paragraph(doc, "leaf") })
        {
            if (inherits)
            {
                Assert.Empty(TabStops(node));
                Assert.Null(Indent(node));
            }
            else
            {
                AssertStops(node);
                AssertIndent(node);
            }
        }
        AssertStops(Paragraph(doc, "cell"));
        AssertIndent(Paragraph(doc, "cell"));
        if (ownership is "bridge-color" or "bridge-translucent" or "child-color" or "bridge-emphasis-color")
        {
            var paintedStyle = ownership == "child-color" ? child : Style(styles, "Between1");
            Assert.Equal("9F2155", Val(paintedStyle.Element(W + "rPr")?.Element(W + "color")));
            Assert.Equal("9F2155", Val(Paragraph(doc, "leaf").Element(W + "r")?.Element(W + "rPr")?.Element(W + "color")));
        }

        if (ownership is "bridge-italic" or "child-bold" or "bridge-emphasis-color" or "bridge-emphasis-reset")
        {
            var styled = ownership == "child-bold" ? child : Style(styles, "Between1");
            var local = styled.Element(W + "rPr");
            var run = Paragraph(doc, "leaf").Element(W + "r")?.Element(W + "rPr");
            var expected = ownership == "bridge-emphasis-reset" ? "0" : "1";
            if (ownership != "bridge-italic")
            {
                Assert.Equal(expected, Val(local?.Element(W + "b")));
                Assert.Equal(expected, Val(run?.Element(W + "b")));
            }
            if (ownership != "child-bold")
            {
                Assert.Equal(expected, Val(local?.Element(W + "i")));
                Assert.Equal(expected, Val(run?.Element(W + "i")));
            }
        }

        void AssertStops(XElement node)
        {
            var tabs = TabStops(node);
            Assert.Contains(ownership == "relative" ? "left:2160" : "left:1440", tabs);
            Assert.Contains(ownership == "relative" ? "right:4080" : "right:3360", tabs);
        }

        void AssertIndent(XElement node)
        {
            var element = Indent(node);
            Assert.Equal("720", (string?)element?.Attribute(W + "left"));
            Assert.Equal(Twips(localRight ?? (ownership == "bridge-mask" ? 12 : 18)), (string?)element?.Attribute(W + "right"));
            var expected = localFirst ?? firstLine;
            Assert.Equal(expected is < 0 ? "180" : null, (string?)element?.Attribute(W + "hanging"));
            Assert.Equal(expected is >= 0 ? Twips(expected) : null, (string?)element?.Attribute(W + "firstLine"));
        }

        static string? Twips(int? points) => (points * 20)?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        static XElement? Indent(XElement node) => node.Element(W + "pPr")?.Element(W + "ind");
    }

    [Theory]
    [InlineData(".", "en", "US", false, true)]
    [InlineData(".", "en", "US", true, false)]
    [InlineData(",", "en", "US", false, false)]
    [InlineData(".", "de", "DE", false, false)]
    public async Task NamedAbsoluteDecimalTabsFollowQualifiedDotEnUsOwner(
        string delimiter, string language, string country, bool relative, bool inherits)
    {
        var named = $"""
            <style:style style:name="Standard" style:family="paragraph"/>
            <style:style style:name="IndentOwner" style:family="paragraph" style:parent-style-name="Standard">
              <style:paragraph-properties fo:margin-left="36pt" fo:margin-right="18pt" fo:text-indent="9pt"/>
            </style:style>
            <style:style style:name="Owner" style:family="paragraph" style:parent-style-name="IndentOwner">
              <style:paragraph-properties><style:tab-stops>
                <style:tab-stop style:type="char" style:char="{delimiter}" style:position="72pt" style:leader-text="-"/>
                <style:tab-stop style:type="right" style:position="168pt" style:leader-text="-"/>
              </style:tab-stops></style:paragraph-properties>
              <style:text-properties fo:language="{language}" fo:country="{country}"/>
            </style:style>
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
            <style:style style:name="Leaf" style:family="paragraph" style:parent-style-name="Child"/>
            """;
        const string body = Body + """
            <text:p text:style-name="Leaf">decimal<text:tab/>right</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell>
                <text:p text:style-name="Leaf">cell<text:tab/>right</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        using var source = Package(body, "", Named(named));
        var origin = relative ? "true" : "false";
        DocumentSettingsTests.AddSettings(source, $"""
            <c:config-item-set c:name="app:configuration-settings">
              <c:config-item c:name="TabsRelativeToIndent" c:type="boolean">{origin}</c:config-item>
            </c:config-item-set>
            """);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var result = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        if (delimiter != "." || language != "en")
        {
            Assert.NotEmpty(sink.Diagnostics);
            Assert.All(sink.Diagnostics, diagnostic => Assert.Contains("dot/en-US", diagnostic.Message));
            source.Position = 0;
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, new()));
            Assert.Contains("dot/en-US", failure.Diagnostic.Message);
        }
        else { Assert.Empty(sink.Diagnostics); }

        using var zip = new ZipArchive(new MemoryStream(result));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        var owner = Style(styles, "Owner");
        var child = Style(styles, "Child");
        var leaf = Style(styles, "Leaf");
        Assert.Equal(Id(Style(styles, "IndentOwner")), Val(owner.Element(W + "basedOn")));
        Assert.Equal(Id(owner), Val(child.Element(W + "basedOn")));
        Assert.Equal(Id(child), Val(leaf.Element(W + "basedOn")));
        var paragraph = Paragraph(doc, "decimal");
        var cell = Paragraph(doc, "cell");
        Assert.Equal(Id(leaf), Binding(paragraph));
        Assert.Equal(Id(leaf), Binding(cell));
        string[] stops = relative ? ["decimal:2160", "right:4080"] : ["decimal:1440", "right:3360"];
        Assert.Equal(stops, TabStops(owner));
        Assert.Equal(stops, TabStops(cell));
        foreach (var node in new[] { child, leaf, paragraph })
        {
            Assert.Equal(inherits ? [] : stops, TabStops(node));
            Assert.Equal(inherits ? null : "180", (string?)node.Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "firstLine"));
        }
    }

    private static string Named(string content) => "<office:styles>" + content + "</office:styles><office:master-styles/>";

    private static XElement Style(XDocument styles, string name) =>
        styles.Descendants(W + "style").Single(s => Val(s.Element(W + "name")) == name);

    private static XElement Paragraph(XDocument main, string left) =>
        main.Descendants(W + "p").Single(p => Text(p) == left + "\tright");

    private static string? Id(XElement style) => (string?)style.Attribute(W + "styleId");

    private static string? Binding(XElement paragraph) => Val(paragraph.Element(W + "pPr")?.Element(W + "pStyle"));

    private static string? Val(XElement? node) => (string?)node?.Attribute(W + "val");

    private static IEnumerable<string> TabStops(XElement node) => (node.Element(W + "pPr")?.Element(W + "tabs")?.Elements(W + "tab") ?? [])
        .Select(stop => Val(stop) + ":" + (string?)stop.Attribute(W + "pos"));
}
