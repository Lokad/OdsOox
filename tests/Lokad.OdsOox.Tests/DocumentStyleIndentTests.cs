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
