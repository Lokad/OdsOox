using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentStyleIndentTests
{
    private const string Parent = """
        <style:style style:name="Parent" style:family="paragraph">
          <style:paragraph-properties fo:margin-left="18pt" fo:margin-right="30pt" fo:text-indent="12pt"/>
        </style:style>
        """;

    [Fact]
    public async Task OrdinaryParagraphsUseLocalStyleAxesAndKeepOtherProperties()
    {
        using var source = Source();
        using var zip = Open(await ConvertBytes(source));
        var styles = Read(zip, "word/styles.xml");
        var parent = FindStyle(styles, "Parent");
        AssertIndent(parent, "360", "600", "240", null);
        var parentId = Id(parent);
        var doc = Read(zip, "word/document.xml");
        Assert.Null(Paragraph(doc, "parent").Element(W + "pPr")?.Element(W + "ind"));
        Assert.Equal(parentId, Binding(Paragraph(doc, "parent")));

        foreach (var (name, text, left, right, first, hanging) in new (string, string, string?, string?, string?, string?)[]
        {
            ("Margin", "margin", null, null, null, null), ("Equal", "equal", "360", null, null, null),
            ("Zero", "zero", null, null, "0", null), ("Hanging", "hanging", null, null, null, "80"),
            ("Right", "right", null, "140", null, null), ("Aligned", "aligned", null, null, null, null)
        })
        {
            var definition = FindStyle(styles, name);
            Assert.Equal(parentId, (string?)definition.Element(W + "basedOn")?.Attribute(W + "val"));
            AssertIndent(definition, left, right, first, hanging);
            var p = Paragraph(doc, text);
            Assert.Equal(Id(definition), Binding(p));
            Assert.Null(p.Element(W + "pPr")?.Element(W + "ind"));
        }

        Assert.Equal("140", (string?)FindStyle(styles, "Margin").Descendants(W + "spacing").Single().Attribute(W + "before"));
        Assert.Equal("end", (string?)FindStyle(styles, "Aligned").Descendants(W + "jc").Single().Attribute(W + "val"));
        AssertIndent(Paragraph(doc, "cell"), "360", "600", "240", null);
        AssertIndent(Paragraph(doc, "named child"), "360", "600", "240", null);
        AssertIndent(FindStyle(styles, "NamedChild"), "360", "600", "240", null);
    }

    [Fact]
    public async Task NamedDescendantsKeepOnlyAuthoredAxesThroughTheParentChain()
    {
        var named = """
            <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Unset"/>
            <style:style style:name="Unset" style:family="paragraph" style:parent-style-name="Parent"/>
            <style:style style:name="Bold" style:family="paragraph" style:parent-style-name="Parent">
              <style:text-properties fo:font-weight="bold"/>
            </style:style>
            <style:style style:name="BlockedDepth" style:family="paragraph" style:parent-style-name="Blocked"/>
            """ + Parent + Auto("Empty", "") + Auto("Top", """fo:margin-top="5pt" """)
            + Auto("EqualLeft", """fo:margin-left="18pt" """) + Auto("EqualRight", """fo:margin-right="30pt" """)
            + Auto("EqualFirst", """fo:text-indent="12pt" """) + Auto("ZeroLeft", """fo:margin-left="0pt" """)
            + Auto("ZeroRight", """fo:margin-right="0pt" """) + Auto("ZeroFirst", """fo:text-indent="0pt" """)
            + Auto("Hanging", """fo:text-indent="-4pt" """)
            + Auto("ExplicitAll", """fo:margin-left="18pt" fo:margin-right="30pt" fo:text-indent="12pt" """)
            + Auto("Blocked", """fo:margin-bottom="5pt" """);
        var rows = new (string Name, string Parent, string? Left, string? Right, string? First, string? Hanging)[]
        {
            ("Deep", "Unset", null, null, null, null),
            ("Unset", "Parent", null, null, null, null), ("Empty", "Parent", null, null, null, null),
            ("Top", "Parent", null, null, null, null), ("Bold", "Parent", null, null, null, null),
            ("EqualLeft", "Parent", "360", null, null, null), ("EqualRight", "Parent", null, "600", null, null),
            ("EqualFirst", "Parent", null, null, "240", null),
            ("ZeroLeft", "Parent", "0", null, null, null), ("ZeroRight", "Parent", null, "0", null, null),
            ("ZeroFirst", "Parent", null, null, "0", null), ("Hanging", "Parent", null, null, null, "80"),
            ("ExplicitAll", "Parent", "360", "600", "240", null)
        };
        var body = string.Concat(rows.Select(row => $"<text:p text:style-name=\"{row.Name}\">{row.Name}</text:p>")) + """
            <text:p text:style-name="BlockedDepth">blocked</text:p>
            <text:p text:style-name="Automatic">automatic</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell>
              <text:p text:style-name="Deep">cell</text:p>
            </table:table-cell></table:table-row></table:table>
            """;
        const string automatic = """
            <style:style style:name="Automatic" style:family="paragraph" style:parent-style-name="Unset">
              <style:paragraph-properties fo:margin-left="20pt"/>
            </style:style>
            """;
        using var source = Package(body, automatic, "<office:styles>" + named + "</office:styles><office:master-styles/>");
        using var zip = Open(await ConvertBytes(source));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        foreach (var row in rows)
        {
            var definition = FindStyle(styles, row.Name);
            Assert.Equal(Id(FindStyle(styles, row.Parent)), (string?)definition.Element(W + "basedOn")?.Attribute(W + "val"));
            AssertIndent(definition, row.Left, row.Right, row.First, row.Hanging);
            var paragraph = Paragraph(doc, row.Name);
            Assert.Equal(Id(definition), Binding(paragraph));
            AssertIndent(paragraph, null, null, null, null);
        }
        Assert.Equal("100", (string?)FindStyle(styles, "Top").Descendants(W + "spacing").Single().Attribute(W + "before"));
        Assert.NotEmpty(FindStyle(styles, "Bold").Descendants(W + "b"));
        AssertIndent(Paragraph(doc, "blocked"), "360", "600", "240", null);
        AssertIndent(FindStyle(styles, "BlockedDepth"), "360", "600", "240", null);
        AssertIndent(Paragraph(doc, "automatic"), "400", "600", "240", null);
        AssertIndent(FindStyle(styles, "Automatic"), "400", "600", "240", null);
        AssertIndent(Paragraph(doc, "cell"), "360", "600", "240", null);
    }

    [Fact]
    public async Task NamedTableParagraphsUseTheirStylesAndRetainGenuineCellFallbacks()
    {
        const string body = """
            <table:table table:style-name="Fixed">
              <table:table-column table:style-name="Column"/>
              <table:table-header-rows><table:table-row><table:table-cell>
                <text:p text:style-name="Child">header</text:p>
              </table:table-cell></table:table-row></table:table-header-rows>
              <table:table-row><table:table-cell table:style-name="Padded">
                <text:p text:style-name="Child">child</text:p>
                <text:p text:style-name="Deep">deep</text:p>
                <text:p text:style-name="Equal">equal</text:p>
                <text:p text:style-name="Automatic">automatic</text:p>
              </table:table-cell></table:table-row>
              <table:table-row><table:table-cell table:style-name="CellText">
                <text:p text:style-name="Child">mixed</text:p>
              </table:table-cell></table:table-row>
              <table:table-row><table:table-cell table:style-name="Fallback">
                <text:p>fallback</text:p>
                <text:p text:style-name="Child">overlap</text:p>
              </table:table-cell></table:table-row>
              <table:table-row table:number-rows-repeated="2"><table:table-cell>
                <text:p text:style-name="Deep">repeated</text:p>
              </table:table-cell></table:table-row>
              <table:table-row><table:table-cell table:number-rows-spanned="2">
                <text:p text:style-name="Deep">merge</text:p>
              </table:table-cell></table:table-row>
              <table:table-row><table:covered-table-cell/></table:table-row>
            </table:table>
            """;
        const string automatic = """
            <style:style style:name="Fixed" style:family="table">
              <style:table-properties style:width="360pt" table:align="center"/>
            </style:style>
            <style:style style:name="Column" style:family="table-column">
              <style:table-column-properties style:column-width="360pt"/>
            </style:style>
            <style:style style:name="Padded" style:family="table-cell">
              <style:table-cell-properties fo:padding-left="11pt" fo:padding-right="17pt"/>
            </style:style>
            <style:style style:name="CellText" style:family="table-cell">
              <style:text-properties fo:font-weight="bold"/>
            </style:style>
            <style:style style:name="Fallback" style:family="table-cell">
              <style:paragraph-properties fo:margin-left="7pt" fo:margin-right="9pt" fo:text-indent="-4pt"/>
            </style:style>
            <style:style style:name="Automatic" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties fo:margin-left="20pt"/>
            </style:style>
            """;
        var named = Parent + Auto("Child", "") + Auto("Equal", """fo:margin-right="30pt" """) + """
            <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Child"/>
            """;
        using var source = Package(body, automatic, "<office:styles>" + named + "</office:styles><office:master-styles/>");
        using var zip = Open(await ConvertBytes(source));
        var styles = Read(zip, "word/styles.xml");
        var doc = Read(zip, "word/document.xml");
        foreach (var (label, style) in new[] { ("child", "Child"), ("deep", "Deep"), ("equal", "Equal") })
        {
            var paragraph = Paragraph(doc, label);
            Assert.Equal(Id(FindStyle(styles, style)), Binding(paragraph));
            AssertIndent(paragraph, null, null, null, null);
        }
        Assert.Equal(Id(FindStyle(styles, "Child")), (string?)FindStyle(styles, "Deep").Element(W + "basedOn")?.Attribute(W + "val"));
        AssertIndent(FindStyle(styles, "Equal"), null, "600", null, null);
        var cellMargins = Paragraph(doc, "child").Parent?.Element(W + "tcPr")?.Element(W + "tcMar");
        Assert.Equal("220", (string?)cellMargins?.Element(W + "left")?.Attribute(W + "w"));
        Assert.Equal("340", (string?)cellMargins?.Element(W + "right")?.Attribute(W + "w"));
        foreach (var label in new[] { "header", "mixed", "overlap", "merge" })
        { AssertIndent(Paragraph(doc, label), "360", "600", "240", null); }
        var repeated = doc.Descendants(W + "p").Where(p => Text(p) == "repeated").ToArray();
        Assert.Equal(2, repeated.Length);
        Assert.All(repeated, p => AssertIndent(p, "360", "600", "240", null));
        AssertIndent(Paragraph(doc, "automatic"), "400", "600", "240", null);
        AssertIndent(Paragraph(doc, "fallback"), "140", "180", null, "80");
    }

    [Fact]
    public async Task NamedTableParagraphsUseExactFixedTwoColumnGrid()
    {
        await CheckAsync("""style:column-width="204pt" """, "center", "4080", true, true);
        await CheckAsync("""style:column-width="203pt" """, "center", "4060", false, true);
        await CheckAsync("""style:rel-column-width="1*" """, "center", "4080", false, true);
        await CheckAsync("""style:column-width="204pt" """, "left", "4080", true, true);
        await CheckAsync("""style:column-width="204pt" """, "right", "4080", true, true);
        await CheckAsync("""style:column-width="204pt" """, "center", "4080", true, false);

        static async Task CheckAsync(string secondColumn, string alignment, string rightWidth, bool completeGrid, bool hasMasterStyles)
        {
            const string body = """
                <table:table table:style-name="Fixed">
                  <table:table-column table:style-name="First"/>
                  <table:table-column table:style-name="Second"/>
                  <table:table-row>
                    <table:table-cell><text:p text:style-name="Child">first</text:p></table:table-cell>
                    <table:table-cell table:style-name="Padded">
                      <text:p text:style-name="Deep">second</text:p>
                      <text:p text:style-name="AutoTop">auto top</text:p>
                      <text:p text:style-name="AutoDeep">auto deep</text:p>
                      <text:p text:style-name="AutoBoth">auto both</text:p>
                    </table:table-cell>
                  </table:table-row>
                  <table:table-row>
                    <table:table-cell table:style-name="Fallback">
                      <text:p>fallback</text:p><text:p text:style-name="Child">overlap</text:p>
                      <text:p text:style-name="AutoTop">auto overlap</text:p>
                      <text:p text:style-name="AutoDeep">deep overlap</text:p>
                      <text:p text:style-name="AutoBoth">both overlap</text:p>
                    </table:table-cell>
                    <table:table-cell><text:p>plain</text:p></table:table-cell>
                  </table:table-row>
                </table:table>
                <text:p text:style-name="AutoDeep">deep body</text:p>
                <text:p text:style-name="AutoBoth">both body</text:p>
                <text:p text:style-name="AutoBottom">bottom body</text:p>
                <text:p text:style-name="AutoBothLocal">both local left</text:p>
                """;
            var automatic = $"""
                <style:style style:name="Fixed" style:family="table">
                  <style:table-properties style:width="384pt" table:align="{alignment}"/>
                </style:style>
                <style:style style:name="First" style:family="table-column">
                  <style:table-column-properties style:column-width="180pt"/>
                </style:style>
                <style:style style:name="Second" style:family="table-column">
                  <style:table-column-properties {secondColumn}/>
                </style:style>
                <style:style style:name="Padded" style:family="table-cell">
                  <style:table-cell-properties fo:padding-left="11pt" fo:padding-right="17pt"/>
                </style:style>
                <style:style style:name="Fallback" style:family="table-cell">
                  <style:paragraph-properties fo:margin-left="7pt" fo:margin-right="9pt" fo:text-indent="-4pt"/>
                </style:style>
                <style:style style:name="AutoDeep" style:family="paragraph" style:parent-style-name="Child">
                  <style:paragraph-properties fo:margin-top="5pt"/>
                </style:style>
                <style:style style:name="AutoBoth" style:family="paragraph" style:parent-style-name="Child">
                  <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt"/>
                </style:style>
                <style:style style:name="AutoBottom" style:family="paragraph" style:parent-style-name="Child">
                  <style:paragraph-properties fo:margin-bottom="7pt"/>
                </style:style>
                <style:style style:name="AutoBothLocal" style:family="paragraph" style:parent-style-name="Child">
                  <style:paragraph-properties fo:margin-top="5pt" fo:margin-bottom="7pt" fo:margin-left="18pt"/>
                </style:style>
                """ + Auto("AutoTop", """fo:margin-top="5pt" """);
            var named = Parent + Auto("Child", "") + """
                <style:style style:name="Deep" style:family="paragraph" style:parent-style-name="Child">
                  <style:paragraph-properties fo:margin-right="30pt"/>
                </style:style>
                """;
            var master = hasMasterStyles ? "<office:master-styles/>" : "";
            using var source = Package(body, automatic, "<office:styles>" + named + "</office:styles>" + master);
            using var zip = Open(await ConvertBytes(source));
            var doc = Read(zip, "word/document.xml");
            var styles = Read(zip, "word/styles.xml");
            Assert.Equal(new[] { "3600", rightWidth }, doc.Descendants(W + "gridCol").Select(col => (string?)col.Attribute(W + "w")));
            var second = Paragraph(doc, "second");
            var margins = second.Parent?.Element(W + "tcPr")?.Element(W + "tcMar");
            Assert.Equal("220", (string?)margins?.Element(W + "left")?.Attribute(W + "w"));
            Assert.Equal("340", (string?)margins?.Element(W + "right")?.Attribute(W + "w"));
            foreach (var (label, style) in new[] { ("first", "Child"), ("second", "Deep"), ("auto top", "AutoTop"),
                ("auto deep", "AutoDeep"), ("auto both", "AutoBoth") })
            {
                var paragraph = Paragraph(doc, label);
                Assert.Equal(Id(FindStyle(styles, style)), Binding(paragraph));
                var styleOwned = completeGrid && (hasMasterStyles || style == "AutoTop");
                AssertIndent(paragraph, styleOwned ? null : "360", styleOwned ? null : "600", styleOwned ? null : "240", null);
            }
            AssertIndent(FindStyle(styles, "Deep"), hasMasterStyles ? null : "360", "600", hasMasterStyles ? null : "240", null);
            var autoTop = FindStyle(styles, "AutoTop");
            Assert.Equal(Id(FindStyle(styles, "Parent")), (string?)autoTop.Element(W + "basedOn")?.Attribute(W + "val"));
            Assert.Equal("100", (string?)autoTop.Descendants(W + "spacing").Single().Attribute(W + "before"));
            AssertIndent(autoTop, null, null, null, null);
            AssertIndent(Paragraph(doc, "fallback"), "140", "180", null, "80");
            AssertIndent(Paragraph(doc, "overlap"), "360", "600", "240", null);
            AssertIndent(Paragraph(doc, "auto overlap"), "360", "600", "240", null);
            AssertIndent(Paragraph(doc, "deep overlap"), "360", "600", "240", null);
            var autoDeep = FindStyle(styles, "AutoDeep");
            Assert.Equal(Id(FindStyle(styles, "Child")), (string?)autoDeep.Element(W + "basedOn")?.Attribute(W + "val"));
            Assert.Equal("100", (string?)autoDeep.Descendants(W + "spacing").Single().Attribute(W + "before"));
            AssertIndent(autoDeep, hasMasterStyles ? null : "360", hasMasterStyles ? null : "600", hasMasterStyles ? null : "240", null);
            AssertIndent(Paragraph(doc, "deep body"), hasMasterStyles ? null : "360", hasMasterStyles ? null : "600", hasMasterStyles ? null : "240", null);

            var autoBoth = FindStyle(styles, "AutoBoth");
            Assert.Equal(Id(FindStyle(styles, "Child")), (string?)autoBoth.Element(W + "basedOn")?.Attribute(W + "val"));
            var spacing = autoBoth.Descendants(W + "spacing").Single();
            Assert.Equal("100", (string?)spacing.Attribute(W + "before"));
            Assert.Equal("140", (string?)spacing.Attribute(W + "after"));
            var bothBody = Paragraph(doc, "both body");
            Assert.Equal(Id(autoBoth), Binding(bothBody));
            Assert.Null(bothBody.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "before"));
            Assert.Null(bothBody.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "after"));
            AssertIndent(autoBoth, hasMasterStyles ? null : "360", hasMasterStyles ? null : "600", hasMasterStyles ? null : "240", null);
            AssertIndent(bothBody, hasMasterStyles ? null : "360", hasMasterStyles ? null : "600", hasMasterStyles ? null : "240", null);
            AssertIndent(Paragraph(doc, "both overlap"), "360", "600", "240", null);
            foreach (var (label, style) in new[] { ("bottom body", "AutoBottom"), ("both local left", "AutoBothLocal") })
            {
                var definition = FindStyle(styles, style);
                var paragraph = Paragraph(doc, label);
                Assert.Equal(Id(definition), Binding(paragraph));
                AssertIndent(definition, "360", "600", "240", null);
                AssertIndent(paragraph, "360", "600", "240", null);
            }
        }
    }

    [Fact]
    public async Task NamedTableParagraphsUseCompleteFixedAbsoluteGrids()
    {
        await CheckAsync(["132pt", "148pt", "152pt"], 432, "center", null, true);
        await CheckAsync(["108pt", "100pt", "104pt", "120pt"], 432, "center", null, true);
        await CheckAsync(["132pt", "148pt", "151pt"], 432, "center", null, false);
        await CheckAsync(["132pt", "148pt", "152pt"], 432, "left", null, true);
        await CheckAsync(["132pt", "148pt", "152pt"], 432, "left", 24, true);
        await CheckAsync(["132pt", "148pt", "152pt"], 432, "left", 48, false);
        await CheckAsync(["132pt", "148pt", "152pt"], 432, "left", -1, false);
        await CheckAsync(["132pt", "148pt", "152pt"], 432, "right", null, true);
        await CheckAsync(["132pt", "148pt", "152pt"], 432, "right", 0, true);
        await CheckAsync(["132pt", "148pt", "152pt"], 432, "right", 24, false);
        await CheckAsync(["150pt", "150pt", "180pt"], 480, "right", null, false);
        await CheckAsync(["108pt", "100pt", "104pt", "1*"], 432, "center", null, false);

        static async Task CheckAsync(string[] columnWidths, int tableWidth, string alignment, int? inset, bool styleOwned)
        {
            var columns = string.Concat(columnWidths.Select((_, index) =>
                $"<table:table-column table:style-name='Column{index}'/>"));
            var cells = string.Concat(columnWidths.Select((_, index) =>
                $"<table:table-cell><text:p text:style-name='Child'>named{index}</text:p></table:table-cell>"));
            var columnStyles = string.Concat(columnWidths.Select((width, index) =>
            {
                var property = width.EndsWith('*') ? "rel-column-width" : "column-width";
                return $"""
                    <style:style style:name="Column{index}" style:family="table-column">
                      <style:table-column-properties style:{property}="{width}"/>
                    </style:style>
                    """;
            }));
            var tableInset = inset is { } points ? $""" fo:margin-left="{points}pt" """ : "";
            var tableFormat = $"""
                <style:style style:name="Fixed" style:family="table">
                  <style:table-properties style:width="{tableWidth}pt" table:align="{alignment}"{tableInset}/>
                </style:style>
                """;
            var body = $"""
                <table:table table:style-name="Fixed">{columns}
                  <table:table-row>{cells}</table:table-row>
                </table:table>
                """;
            var named = Parent + Auto("Child", """fo:margin-left="18pt" """);
            const string page = """
                <office:automatic-styles>
                  <style:page-layout style:name="BodyPage">
                    <style:page-layout-properties fo:page-width="8.5in" fo:page-height="11in" fo:margin="1in"/>
                  </style:page-layout>
                </office:automatic-styles>
                <office:master-styles><style:master-page style:name="Body" style:page-layout-name="BodyPage"/></office:master-styles>
                """;
            using var source = Package(body, tableFormat + columnStyles, "<office:styles>" + named + "</office:styles>" + page);
            using var zip = Open(await ConvertBytes(source));
            var document = Read(zip, "word/document.xml");
            var child = FindStyle(Read(zip, "word/styles.xml"), "Child");
            AssertIndent(child, "360", null, null, null);
            Assert.Equal(columnWidths.Length, document.Descendants(W + "gridCol").Count());
            Assert.Equal(inset * 20, (int?)document.Descendants(W + "tblInd").SingleOrDefault()?.Attribute(W + "w"));
            for (var index = 0; index < columnWidths.Length; index++)
            {
                var paragraph = Paragraph(document, $"named{index}");
                Assert.Equal(Id(child), Binding(paragraph));
                AssertIndent(paragraph, styleOwned ? null : "360", styleOwned ? null : "600", styleOwned ? null : "240", null);
            }
        }
    }

    [Fact]
    public async Task DiagnosedExtraLeadingKeepsTheMaterializedChildAxes()
    {
        using var source = Package(
            """
            <text:p text:style-name="Parent">parent</text:p>
            <text:p text:style-name="Margin">margin</text:p>
            """, Auto("Margin", """fo:margin-top="7pt" style:line-spacing="6pt" """),
            "<office:styles>" + Parent + "</office:styles>");
        var strictSink = new DiagnosticSink();
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Contains("Extra inter-line spacing", Assert.Single(strictSink.Diagnostics).Message);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        var lossySink = new DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossySink, CancellationToken.None);
        Assert.Equal(error.Diagnostic.Message, Assert.Single(lossySink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var zip = Open(output.ToArray());
        var doc = Read(zip, "word/document.xml");
        Assert.Null(Paragraph(doc, "parent").Element(W + "pPr")?.Element(W + "ind"));
        AssertIndent(Paragraph(doc, "margin"), "360", "600", "240", null);
        AssertIndent(FindStyle(Read(zip, "word/styles.xml"), "Margin"), "360", "600", "240", null);
    }

    [Fact]
    public async Task InheritedIndentAdmissionAndCancellationRefundTheRoot()
    {
        using var source = Source();
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), Convert, 32 * 1024 * 1024);
    }

    private static MemoryStream Source() => Package(
        """
        <text:p text:style-name="Parent">parent</text:p>
        <text:p text:style-name="Margin">margin</text:p>
        <text:p text:style-name="Equal">equal</text:p>
        <text:p text:style-name="Zero">zero</text:p>
        <text:p text:style-name="Hanging">hanging</text:p>
        <text:p text:style-name="Right">right</text:p>
        <text:p text:style-name="Aligned">aligned</text:p>
        <text:p text:style-name="NamedChild">named child</text:p>
        <table:table><table:table-column/><table:table-row><table:table-cell>
          <text:p text:style-name="Margin">cell</text:p>
        </table:table-cell></table:table-row></table:table>
        """,
        Auto("Margin", """fo:margin-top="7pt" """) + Auto("Equal", """fo:margin-left="18pt" """)
        + Auto("Zero", """fo:text-indent="0pt" """) + Auto("Hanging", """fo:text-indent="-4pt" """)
        + Auto("Right", """fo:margin-right="7pt" """) + Auto("Aligned", """fo:text-align="end" """),
        "<office:styles>" + Parent + Auto("NamedChild", """fo:margin-top="5pt" """) + "</office:styles>");

    private static string Auto(string name, string attributes) =>
        $"""
        <style:style style:name="{name}" style:family="paragraph" style:parent-style-name="Parent">
          <style:paragraph-properties {attributes}/>
        </style:style>
        """;

    private static ZipArchive Open(byte[] bytes) => new(new MemoryStream(bytes));
    private static XElement FindStyle(XDocument styles, string name) =>
        Assert.Single(styles.Descendants(W + "style"), s => (string?)s.Element(W + "name")?.Attribute(W + "val") == name);
    private static XElement Paragraph(XDocument body, string label) =>
        Assert.Single(body.Descendants(W + "p"), p => Text(p) == label);
    private static string? Id(XElement definition) => (string?)definition.Attribute(W + "styleId");
    private static string? Binding(XElement paragraph) => (string?)paragraph.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val");

    private static void AssertIndent(XElement paragraphOrStyle, string? left, string? right, string? first, string? hanging)
    {
        var indent = paragraphOrStyle.Element(W + "pPr")?.Element(W + "ind");
        if (left is null && right is null && first is null && hanging is null) { Assert.Null(indent); return; }
        Assert.NotNull(indent);
        Assert.Equal(left, (string?)indent.Attribute(W + "left"));
        Assert.Equal(right, (string?)indent.Attribute(W + "right"));
        Assert.Equal(first, (string?)indent.Attribute(W + "firstLine"));
        Assert.Equal(hanging, (string?)indent.Attribute(W + "hanging"));
    }
}
