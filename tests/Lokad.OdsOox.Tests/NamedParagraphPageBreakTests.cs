using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class NamedParagraphPageBreakTests
{
    private const string Styles = """
        <office:styles>
          <style:style style:name="Owner" style:family="paragraph">
            <style:paragraph-properties fo:break-before="page"/>
          </style:style>
          <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Owner"/>
          <style:style style:name="Reset" style:family="paragraph" style:parent-style-name="Owner">
            <style:paragraph-properties fo:break-before="auto" fo:break-after="auto"/>
          </style:style>
        </office:styles><office:master-styles/>
        """;

    private const string Body = """
        <text:p text:style-name="Owner">first owner</text:p>
        <text:p text:style-name="Owner">later owner</text:p>
        <text:p text:style-name="Child">child</text:p>
        <text:p text:style-name="Reset">reset</text:p>
        <text:p>tail</text:p>
        """;

    [Fact]
    public async Task NamedPageBreakAndExplicitResetStayOnTheirStyles()
    {
        using var source = Package(Body, "", Styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        Assert.Equal("1", Value(owner, "pageBreakBefore"));
        Assert.Null(Value(child, "pageBreakBefore"));
        Assert.Equal("0", Value(reset, "pageBreakBefore"));
        foreach (var style in new[] { child, reset })
        {
            Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)style.Element(W + "basedOn")?.Attribute(W + "val"));
        }
        foreach (var (text, style) in new[] { ("first owner", owner), ("later owner", owner), ("child", child), ("reset", reset) })
        {
            var paragraph = Paragraph(document, text);
            Assert.Equal((string?)style.Attribute(W + "styleId"), Value(paragraph, "pStyle"));
            Assert.Null(Value(paragraph, "pageBreakBefore"));
        }
        Assert.Single(document.Descendants(W + "sectPr"));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task NamedPageBreakTransfersOnlyInsidePlainSingleColumnSection(int columns, bool startsWithBreak)
    {
        var lead = startsWithBreak ? "" : "<text:p>section lead</text:p>";
        var automatic = $"""
            <style:style style:name="Columns" style:family="section">
              <style:section-properties><style:columns fo:column-count="{columns}" fo:column-gap="0in"/></style:section-properties>
            </style:style>
            """;
        var body = $"""
            <text:p>lead</text:p>
            <text:section text:name="Interior" text:style-name="Columns">
              {lead}
              <text:p text:style-name="Owner">owner</text:p>
              <text:p text:style-name="Child">child</text:p>
              <text:p text:style-name="Reset">reset</text:p>
              <text:p>section tail</text:p>
            </text:section>
            <text:p>tail</text:p>
            """;
        using var source = Package(body, automatic, Styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        var transfers = columns == 1;
        Assert.Equal(transfers ? "1" : null, Value(owner, "pageBreakBefore"));
        Assert.Null(Value(child, "pageBreakBefore"));
        Assert.Equal(transfers ? "0" : null, Value(reset, "pageBreakBefore"));
        Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal(transfers ? null : "1", Value(Paragraph(document, "owner"), "pageBreakBefore"));
        Assert.Equal(transfers ? null : "1", Value(Paragraph(document, "child"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "reset"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "lead"), "pageBreakBefore"));
        Assert.Equal(columns == 1 ? 1 : 3, document.Descendants(W + "sectPr").Count());
    }

    [Theory]
    [InlineData("", "Owner", true)]
    [InlineData("<text:p/>", "Owner", true)]
    [InlineData("<text:p>lead</text:p>", "Reset", false)]
    public async Task SectionEntryNeedsAnActiveBreakAfterAnAuthoredBlock(string predecessor, string entryStyle, bool transfers)
    {
        var body = $"""
            {predecessor}
            <text:section text:name="Interior">
              <text:p text:style-name="{entryStyle}">entry</text:p>
              <text:p text:style-name="Owner">owner</text:p>
              <text:p text:style-name="Child">child</text:p>
              <text:p text:style-name="Reset">reset</text:p>
            </text:section>
            <text:p>tail</text:p>
            """;
        using var source = Package(body, "", Styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        Assert.Equal(transfers ? "1" : null, Value(owner, "pageBreakBefore"));
        Assert.Null(Value(child, "pageBreakBefore"));
        Assert.Equal(transfers ? "0" : null, Value(reset, "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "entry"), "pageBreakBefore"));
        Assert.Equal(transfers ? null : "1", Value(Paragraph(document, "owner"), "pageBreakBefore"));
        Assert.Equal(transfers ? null : "1", Value(Paragraph(document, "child"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "reset"), "pageBreakBefore"));
        Assert.Single(document.Descendants(W + "sectPr"));
    }

    [Fact]
    public async Task FirstSectionBreakWithoutAnActiveLaterUseRemainsDormant()
    {
        const string body = """
            <text:section text:name="Leading">
              <text:p text:style-name="Child">entry</text:p>
              <text:p text:style-name="Reset">reset</text:p>
              <text:p>tail</text:p>
            </text:section>
            <text:p text:style-name="Fixed">independent</text:p>
            """;
        const string fixedStyle = """
            <style:style style:name="Fixed" style:family="paragraph">
              <style:paragraph-properties fo:break-before="page"/>
            </style:style>
            """;
        using var source = Package(body, "", Styles.Replace("</office:styles>", fixedStyle + "</office:styles>", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        Assert.All(new[] { owner, child, reset }, style => Assert.Null(Value(style, "pageBreakBefore")));
        var entry = Paragraph(document, "entry");
        Assert.Equal((string?)child.Attribute(W + "styleId"), Value(entry, "pStyle"));
        Assert.Null(Value(entry, "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "reset"), "pageBreakBefore"));
        Assert.Equal("1", Value(Paragraph(document, "independent"), "pageBreakBefore"));
    }

    [Theory]
    [InlineData("plain", true)]
    [InlineData("nested", true)]
    [InlineData("columns", false)]
    [InlineData("protected", false)]
    public async Task NamedPageBreakTransfersAcrossTransparentSiblingSections(string secondLayout, bool transfers)
    {
        const string automatic = """
            <style:style style:name="Columns" style:family="section">
              <style:section-properties><style:columns fo:column-count="2" fo:column-gap="0in"/></style:section-properties>
            </style:style>
            """;
        var sectionAttributes = secondLayout switch
        {
            "columns" => """ text:style-name="Columns" """,
            "protected" => """ text:protected="true" """,
            _ => ""
        };
        var second = $"""
            <text:section text:name="Second"{sectionAttributes}>
              <text:p text:style-name="Child">second opening</text:p>
              <text:p text:style-name="Reset">second reset</text:p>
            </text:section>
            """;
        var nested = secondLayout == "nested";
        var body = $"""
            <text:p>lead</text:p>
            <text:section text:name="First">
              <text:p text:style-name="Owner">first opening</text:p>
              <text:p text:style-name="Child">first child</text:p>
              <text:p text:style-name="Reset">first reset</text:p>
              {(nested ? second : "")}
            </text:section>
            <text:p>between</text:p>
            {(nested ? "" : second)}
            <text:p>tail</text:p>
            """;
        using var source = Package(body, automatic, Styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        Assert.Equal(transfers ? "1" : null, Value(owner, "pageBreakBefore"));
        Assert.Null(Value(child, "pageBreakBefore"));
        Assert.Equal(transfers ? "0" : null, Value(reset, "pageBreakBefore"));
        foreach (var text in new[] { "first opening", "first child" })
        {
            Assert.Equal(transfers ? null : "1", Value(Paragraph(document, text), "pageBreakBefore"));
        }
        var changesGeometry = secondLayout is "columns" or "protected";
        Assert.Equal(transfers || changesGeometry ? null : "1", Value(Paragraph(document, "second opening"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "second reset"), "pageBreakBefore"));
        Assert.Equal(changesGeometry ? 3 : 1, document.Descendants(W + "sectPr").Count());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeadingNestedSectionNeedsALaterActiveBreakFromTheSameOwner(bool activeLater)
    {
        var laterStyle = activeLater ? "Owner" : "Standard";
        var body = $"""
            <text:section text:name="Outer">
              <text:section text:name="Inner">
                <text:p text:style-name="Child">entry</text:p>
                <text:p text:style-name="{laterStyle}">later</text:p>
                <text:p text:style-name="Reset">reset</text:p>
              </text:section>
              <text:p>outer tail</text:p>
            </text:section>
            <text:section text:name="Peer">
              <text:p text:style-name="Fixed">independent</text:p>
            </text:section>
            """;
        const string extraStyles = """
            <style:style style:name="Standard" style:family="paragraph"/>
            <style:style style:name="Fixed" style:family="paragraph">
              <style:paragraph-properties fo:break-before="page"/>
            </style:style>
            """;
        using var source = Package(body, "", Styles.Replace("</office:styles>", extraStyles + "</office:styles>", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        Assert.Equal(activeLater ? "1" : null, Value(owner, "pageBreakBefore"));
        Assert.Null(Value(child, "pageBreakBefore"));
        Assert.Equal(activeLater ? "0" : null, Value(reset, "pageBreakBefore"));
        foreach (var text in new[] { "entry", "later", "reset" })
        {
            Assert.Null(Value(Paragraph(document, text), "pageBreakBefore"));
        }
        var fixedStyle = Style(Read(zip, "word/styles.xml"), "Fixed");
        Assert.Null(Value(fixedStyle, "pageBreakBefore"));
        Assert.Equal("1", Value(Paragraph(document, "independent"), "pageBreakBefore"));
        Assert.Equal(new[] { "Outer", "Inner", "Peer" },
            document.Descendants(W + "bookmarkStart").Select(element => (string?)element.Attribute(W + "name")));
        Assert.Single(document.Descendants(W + "sectPr"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<text:p>preceding body</text:p>")]
    public async Task NamedPageBreakTransfersThroughOneThreeLevelSectionChain(string predecessor)
    {
        var body = $"""
            {predecessor}
            <text:section text:name="Outer">
              <text:section text:name="Inner">
                <text:section text:name="Deep">
                  <text:p text:style-name="Child">entry</text:p>
                  <text:p text:style-name="Owner">later</text:p>
                </text:section>
                <text:p text:style-name="Reset">reset</text:p>
              </text:section>
              <text:p>outer tail</text:p>
            </text:section>
            <text:section text:name="Peer">
              <text:p>independent</text:p>
            </text:section>
            """;
        using var source = Package(body, "", Styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        Assert.Equal("1", Value(owner, "pageBreakBefore"));
        Assert.Null(Value(child, "pageBreakBefore"));
        Assert.Equal("0", Value(reset, "pageBreakBefore"));
        Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        foreach (var (text, style) in new[] { ("entry", child), ("later", owner), ("reset", reset) })
        {
            var paragraph = Paragraph(document, text);
            Assert.Equal((string?)style.Attribute(W + "styleId"), Value(paragraph, "pStyle"));
            Assert.Null(Value(paragraph, "pageBreakBefore"));
        }
        Assert.Equal(new[] { "Outer", "Inner", "Deep", "Peer" },
            document.Descendants(W + "bookmarkStart").Select(element => (string?)element.Attribute(W + "name")));
        Assert.Single(document.Descendants(W + "sectPr"));
    }

    [Theory]
    [InlineData("<text:section text:name=\"Deep\"><text:section text:name=\"Fourth\"><text:p>fourth</text:p></text:section></text:section>")]
    [InlineData("</text:section><text:section text:name=\"Other\"><text:p>other</text:p>")]
    public async Task MoreThanOneNestedRegionKeepsTheOriginalBreakOwnership(string extra)
    {
        var body = Body + $"""
            <text:section text:name="Outer"><text:section text:name="Inner">
              <text:p>inner</text:p>
              {extra}
            </text:section></text:section>
            """;
        using var source = Package(body, "", Styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        AssertMaterialized(zip);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ParallelNestedSectionsRequireIndependentNamedBreakOwners(bool firstActive, bool sharedOwner)
    {
        const string other = """
            <style:style style:name="OtherOwner" style:family="paragraph">
              <style:paragraph-properties fo:break-before="page"/>
            </style:style>
            <style:style style:name="OtherChild" style:family="paragraph" style:parent-style-name="OtherOwner"/>
            <style:style style:name="OtherReset" style:family="paragraph" style:parent-style-name="OtherOwner">
              <style:paragraph-properties fo:break-before="auto" fo:break-after="auto"/>
            </style:style>
            """;
        var firstLater = firstActive ? """<text:p text:style-name="Owner">first later</text:p>""" : "<text:p>first later</text:p>";
        var otherChild = sharedOwner ? "Child" : "OtherChild";
        var otherOwner = sharedOwner ? "Owner" : "OtherOwner";
        var otherReset = sharedOwner ? "Reset" : "OtherReset";
        const string firstEntry = """<text:p text:style-name="Child">first entry</text:p>""";
        var body = sharedOwner
            ? """<text:p text:style-name="Child">leading body</text:p>"""
                + ParallelSections("<text:p>first entry</text:p>", firstLater, otherChild, otherOwner, otherReset)
            : ParallelSections(firstEntry, firstLater, otherChild, otherOwner, otherReset);
        using var source = Package(body, "", Styles.Replace("</office:styles>", other + "</office:styles>", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        var styles = Read(zip, "word/styles.xml");
        Assert.Equal(firstActive && !sharedOwner ? "1" : null, Value(owner, "pageBreakBefore"));
        Assert.Null(Value(child, "pageBreakBefore"));
        Assert.Equal(firstActive && !sharedOwner ? "0" : null, Value(reset, "pageBreakBefore"));
        Assert.Equal(sharedOwner ? null : "1", Value(Style(styles, "OtherOwner"), "pageBreakBefore"));
        Assert.Null(Value(Style(styles, "OtherChild"), "pageBreakBefore"));
        Assert.Equal(sharedOwner ? null : "0", Value(Style(styles, "OtherReset"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "first entry"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "first later"), "pageBreakBefore"));
        Assert.Equal(sharedOwner ? "1" : null, Value(Paragraph(document, "other entry"), "pageBreakBefore"));
        Assert.Equal(sharedOwner ? "1" : null, Value(Paragraph(document, "other later"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "first reset"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "other reset"), "pageBreakBefore"));
        Assert.Single(document.Descendants(W + "sectPr"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParallelNestedSectionsWithActiveBreaksCanShareOneNamedOwner(bool competingOwner)
    {
        const string competitor = """
            <style:style style:name="Competitor" style:family="paragraph">
              <style:paragraph-properties fo:break-before="page"/>
            </style:style>
            """;
        const string firstLater = """<text:p text:style-name="Owner">first later</text:p>""";
        const string firstEntry = """<text:p text:style-name="Child">first entry</text:p>""";
        var body = ParallelSections(firstEntry, firstLater, "Child", competingOwner ? "Competitor" : "Owner", "Reset");
        using var source = Package(body, "", Styles.Replace("</office:styles>", competitor + "</office:styles>", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        Assert.Equal(competingOwner ? null : "1", Value(owner, "pageBreakBefore"));
        Assert.Null(Value(child, "pageBreakBefore"));
        Assert.Equal(competingOwner ? null : "0", Value(reset, "pageBreakBefore"));
        Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Null(Value(Paragraph(document, "first entry"), "pageBreakBefore"));
        foreach (var text in new[] { "first later", "other entry", "other later" })
        {
            Assert.Equal(competingOwner ? "1" : null, Value(Paragraph(document, text), "pageBreakBefore"));
        }
        foreach (var text in new[] { "first reset", "other reset" })
        {
            var paragraph = Paragraph(document, text);
            Assert.Equal((string?)reset.Attribute(W + "styleId"), Value(paragraph, "pStyle"));
            Assert.Null(Value(paragraph, "pageBreakBefore"));
        }
        Assert.Equal(new[] { "FirstOuter", "FirstInner", "OtherOuter", "OtherInner" },
            document.Descendants(W + "bookmarkStart").Select(element => (string?)element.Attribute(W + "name")));
        Assert.Single(document.Descendants(W + "sectPr"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DormantFirstNestedBreakRequiresALiveBreakInTheSecondChain(bool secondActive)
    {
        const string neutral = """<style:style style:name="Flow" style:family="paragraph"/>""";
        const string firstEntry = """<text:p text:style-name="Child">first entry</text:p>""";
        var body = ParallelSections(firstEntry, "<text:p>first later</text:p>",
            secondActive ? "Child" : "Flow", secondActive ? "Owner" : "Flow", "Reset")
            + """<text:p text:style-name="Owner">outside owner</text:p>""";
        using var source = Package(body, "", Styles.Replace("</office:styles>", neutral + "</office:styles>", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var (owner, child, reset, document) = Properties(zip);
        Assert.Equal(secondActive ? "1" : null, Value(owner, "pageBreakBefore"));
        Assert.Null(Value(child, "pageBreakBefore"));
        Assert.Equal(secondActive ? "0" : null, Value(reset, "pageBreakBefore"));
        Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
        Assert.Equal((string?)child.Attribute(W + "styleId"), Value(Paragraph(document, "first entry"), "pStyle"));
        Assert.Null(Value(Paragraph(document, "first entry"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "other entry"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "other later"), "pageBreakBefore"));
        Assert.Equal(secondActive ? null : "1", Value(Paragraph(document, "outside owner"), "pageBreakBefore"));
        foreach (var text in new[] { "first reset", "other reset" })
        {
            var paragraph = Paragraph(document, text);
            Assert.Equal((string?)reset.Attribute(W + "styleId"), Value(paragraph, "pStyle"));
            Assert.Null(Value(paragraph, "pageBreakBefore"));
        }
        Assert.Single(document.Descendants(W + "sectPr"));
    }

    [Theory]
    [InlineData("ABC", "active", true)]
    [InlineData("ABA", "active", true)]
    [InlineData("ABCA", "active", true)]
    [InlineData("ABA", "dormant", true)]
    [InlineData("ABC", "outside", false)]
    [InlineData("ABC", "competing", false)]
    [InlineData("ABC", "last-reset-only", false)]
    public async Task MultipleNestedChaptersUseOnlyTheirOwnPlannedPageBreaks(string ownerOrder, string profile, bool transfers)
    {
        const string extraStyles = """
            <style:style style:name="Flow" style:family="paragraph"/>
            <style:style style:name="BOwner" style:family="paragraph">
              <style:paragraph-properties fo:break-before="page"/>
            </style:style>
            <style:style style:name="BChild" style:family="paragraph" style:parent-style-name="BOwner"/>
            <style:style style:name="BReset" style:family="paragraph" style:parent-style-name="BOwner">
              <style:paragraph-properties fo:break-before="auto" fo:break-after="auto"/>
            </style:style>
            <style:style style:name="COwner" style:family="paragraph">
              <style:paragraph-properties fo:break-before="page"/>
            </style:style>
            <style:style style:name="CChild" style:family="paragraph" style:parent-style-name="COwner"/>
            <style:style style:name="CReset" style:family="paragraph" style:parent-style-name="COwner">
              <style:paragraph-properties fo:break-before="auto" fo:break-after="auto"/>
            </style:style>
            """;
        var firstDormant = profile is "dormant" or "outside";
        var body = string.Concat(ownerOrder.Select((owner, index) =>
        {
            var prefix = owner == 'A' ? "" : owner.ToString();
            var lastResetOnly = index == ownerOrder.Length - 1 && profile == "last-reset-only";
            var entryStyle = lastResetOnly ? "Flow" : prefix + "Child";
            var laterStyle = index == 0 && firstDormant || lastResetOnly ? "Flow"
                : index == 1 && profile == "competing" ? "COwner" : prefix + "Owner";
            return $"""
                <text:section text:name="Outer{index}">
                  <text:section text:name="Inner{index}">
                    <text:p text:style-name="{entryStyle}">entry {index}</text:p>
                    <text:p text:style-name="{laterStyle}">later {index}</text:p>
                    <text:p text:style-name="{prefix}Reset">reset {index}</text:p>
                  </text:section>
                </text:section>
                <text:p>between {index}</text:p>
                """;
        }));
        if (profile == "outside") { body += """<text:p text:style-name="Owner">outside use</text:p>"""; }
        using var source = Package(body, "", Styles.Replace("</office:styles>", extraStyles + "</office:styles>", StringComparison.Ordinal));
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        var styles = Read(zip, "word/styles.xml");
        var document = Read(zip, "word/document.xml");
        for (var index = 0; index < ownerOrder.Length; index++)
        {
            var prefix = ownerOrder[index] == 'A' ? "" : ownerOrder[index].ToString();
            var owner = Style(styles, prefix + "Owner");
            var child = Style(styles, prefix + "Child");
            var reset = Style(styles, prefix + "Reset");
            Assert.Equal(transfers ? "1" : null, Value(owner, "pageBreakBefore"));
            Assert.Null(Value(child, "pageBreakBefore"));
            Assert.Equal(transfers ? "0" : null, Value(reset, "pageBreakBefore"));
            Assert.Equal((string?)owner.Attribute(W + "styleId"), (string?)child.Element(W + "basedOn")?.Attribute(W + "val"));
            var entry = Paragraph(document, $"entry {index}");
            var lastResetOnly = index == ownerOrder.Length - 1 && profile == "last-reset-only";
            var entryStyle = lastResetOnly ? Style(styles, "Flow") : child;
            Assert.Equal((string?)entryStyle.Attribute(W + "styleId"), Value(entry, "pStyle"));
            Assert.Equal(!transfers && index > 0 && !lastResetOnly ? "1" : null, Value(entry, "pageBreakBefore"));
            Assert.Equal(!transfers && (index > 0 || !firstDormant) && !lastResetOnly ? "1" : null,
                Value(Paragraph(document, $"later {index}"), "pageBreakBefore"));
            Assert.Null(Value(Paragraph(document, $"reset {index}"), "pageBreakBefore"));
        }
        if (profile == "outside") { Assert.Equal("1", Value(Paragraph(document, "outside use"), "pageBreakBefore")); }
        Assert.Equal(ownerOrder.Length * 2, document.Descendants(W + "bookmarkStart").Count());
        Assert.Single(document.Descendants(W + "sectPr"));
    }

    private static string ParallelSections(string firstEntry, string firstLater, string otherChild, string otherOwner, string otherReset) => $"""
            <text:section text:name="FirstOuter">
              <text:section text:name="FirstInner">
                {firstEntry}
                {firstLater}
                <text:p text:style-name="Reset">first reset</text:p>
              </text:section>
            </text:section>
            <text:p>between</text:p>
            <text:section text:name="OtherOuter">
              <text:section text:name="OtherInner">
                <text:p text:style-name="{otherChild}">other entry</text:p>
                <text:p text:style-name="{otherOwner}">other later</text:p>
                <text:p text:style-name="{otherReset}">other reset</text:p>
              </text:section>
            </text:section>
            """;
    [Fact]
    public async Task AutomaticResetPreventsTransferringTheSharedNamedGraph()
    {
        const string automatic = """
            <style:style style:name="Auto" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties fo:break-before="auto" fo:break-after="auto"/>
            </style:style>
            """;
        using var source = Package(Body + """<text:p text:style-name="Auto">local reset</text:p>""", automatic, Styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        AssertMaterialized(zip);
    }

    [Theory]
    [InlineData("<text:h text:outline-level=\"1\">heading</text:h>")]
    [InlineData("<table:table><table:table-column/><table:table-row><table:table-cell><text:p>cell</text:p></table:table-cell></table:table-row></table:table>")]
    [InlineData("<text:section text:name=\"Protected\" text:protected=\"true\"><text:p>protected</text:p></text:section>")]
    public async Task StructureOutsideOrdinaryBodyParagraphsKeepsTheOriginalBreakOwnership(string extra)
    {
        using var source = Package(Body + extra, "", Styles);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        AssertMaterialized(zip);
    }

    private static void AssertMaterialized(ZipArchive zip)
    {
        var (owner, child, reset, document) = Properties(zip);
        Assert.All(new[] { owner, child, reset }, style => Assert.Null(Value(style, "pageBreakBefore")));
        Assert.Equal("1", Value(Paragraph(document, "later owner"), "pageBreakBefore"));
        Assert.Equal("1", Value(Paragraph(document, "child"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "first owner"), "pageBreakBefore"));
        Assert.Null(Value(Paragraph(document, "reset"), "pageBreakBefore"));
    }

    private static (XElement Owner, XElement Child, XElement Reset, XDocument Document) Properties(ZipArchive zip)
    {
        var styles = Read(zip, "word/styles.xml");
        return (Style(styles, "Owner"), Style(styles, "Child"), Style(styles, "Reset"), Read(zip, "word/document.xml"));
    }

    private static XElement Style(XDocument styles, string name) =>
        styles.Descendants(W + "style").Single(s => (string?)s.Element(W + "name")?.Attribute(W + "val") == name);

    private static XElement Paragraph(XDocument document, string text) =>
        document.Descendants(W + "p").Single(p => p.Descendants(W + "t").Any(t => t.Value == text));

    private static string? Value(XElement item, string property) =>
        (string?)item.Element(W + "pPr")?.Element(W + property)?.Attribute(W + "val");
}
