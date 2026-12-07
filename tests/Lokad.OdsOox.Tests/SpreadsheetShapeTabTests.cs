using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetShapeTabTests
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Fact]
    public async Task InheritedStopsApplyToShapesAndInsertionAndLocalListsReplaceThem()
    {
        using var source = Sheets("""
            <style:style style:name="Graphic" style:family="graphic">
              <style:paragraph-properties><style:tab-stops>
                <style:tab-stop style:position="2in" style:type="right"/>
                <style:tab-stop style:position="96px" style:leader-style="none"/>
              </style:tab-stops></style:paragraph-properties>
            </style:style>
            <style:style style:name="Inherited" style:family="graphic" style:parent-style-name="Graphic"/>
            <style:style style:name="Replace" style:family="paragraph">
              <style:paragraph-properties><style:tab-stops>
                <style:tab-stop style:position="1.5in" style:type="center"/>
              </style:tab-stops></style:paragraph-properties>
            </style:style>
            <style:style style:name="Clear" style:family="paragraph" style:parent-style-name="Replace">
              <style:paragraph-properties><style:tab-stops/></style:paragraph-properties>
            </style:style>
            """, """
            <table:shapes>
              <draw:frame draw:style-name="Inherited" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
                <draw:text-box>
                  <text:p>A<text:tab/>B<text:tab/>C</text:p>
                  <text:p text:style-name="Replace">D<text:tab/>E</text:p>
                  <text:p text:style-name="Clear">F<text:tab/>G</text:p>
                </draw:text-box>
              </draw:frame>
              <draw:frame draw:style-name="Inherited" svg:x="1in" svg:y="2in" svg:width="4in" svg:height="1in">
                <draw:text-box/>
              </draw:frame>
            </table:shapes>
            <table:table-row/>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var paragraphs = drawing.Descendants(A + "pPr").ToArray();
        Assert.Equal(4, paragraphs.Length);
        Assert.Empty(drawing.Descendants(A + "defPPr").Elements(A + "tabLst"));
        Assert.Equal([(914400, "l"), (1828800, "r")], Stops(paragraphs[0]));
        Assert.Equal([(1371600, "ctr")], Stops(paragraphs[1]));
        Assert.Empty(Stops(paragraphs[2]));
        Assert.Equal(Stops(paragraphs[0]), Stops(paragraphs[3]));
        Assert.Equal(["A\tB\tC", "D\tE", "F\tG"], drawing.Descendants(A + "t").Select(t => t.Value));

        static (int, string?)[] Stops(XElement paragraph) => paragraph.Elements(A + "tabLst").Elements(A + "tab")
            .Select(tab => ((int)tab.Attribute("pos")!, (string?)tab.Attribute("algn"))).ToArray();
    }

    [Fact]
    public async Task DirectAutomaticDefaultIntervalsStayLocalAndCoexistWithExplicitStops()
    {
        using var source = Sheets("", """
            <table:shapes>
              <draw:frame svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
                <draw:text-box><text:p text:style-name="Later">Later</text:p></draw:text-box>
              </draw:frame>
              <draw:frame svg:x="1in" svg:y="2in" svg:width="4in" svg:height="1in">
                <draw:text-box><text:p text:style-name="Mixed">A<text:tab/>B<text:tab/>C</text:p></draw:text-box>
              </draw:frame>
            </table:shapes>
            <table:table-row/>
            """, contentStyles: """
            <office:automatic-styles xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0">
              <style:style style:name="Later" style:family="paragraph">
                <style:paragraph-properties loext:tab-stop-distance="48pt"/>
              </style:style>
              <style:style style:name="Mixed" style:family="paragraph">
                <style:paragraph-properties loext:tab-stop-distance="60pt"><style:tab-stops>
                  <style:tab-stop style:position="72pt"/>
                </style:tab-stops></style:paragraph-properties>
              </style:style>
            </office:automatic-styles>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var paragraphs = drawing.Descendants(A + "pPr").ToArray();
        Assert.Equal([609600, 762000], paragraphs.Select(p => (int)p.Attribute("defTabSz")!));
        Assert.Empty(drawing.Descendants(A + "defPPr").Attributes("defTabSz"));
        Assert.Equal(914400, (int?)Assert.Single(paragraphs[1].Descendants(A + "tab")).Attribute("pos"));
        Assert.Equal(["Later", "A\tB\tC"], drawing.Descendants(A + "t").Select(t => t.Value));
    }

    [Fact]
    public async Task TwoExplicitDefaultIntervalsStayOnTheirOwnParagraphs()
    {
        using var source = Sheets("", """
            <table:shapes><draw:frame svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
                <draw:text-box>
                  <text:p text:style-name="First">A<text:tab/>B</text:p>
                  <text:p text:style-name="Second">C<text:tab/>D</text:p>
                </draw:text-box>
            </draw:frame></table:shapes>
            <table:table-row/>
            """, contentStyles: """
            <office:automatic-styles xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0">
              <style:style style:name="First" style:family="paragraph">
                <style:paragraph-properties loext:tab-stop-distance="48pt"/>
              </style:style>
              <style:style style:name="Second" style:family="paragraph">
                <style:paragraph-properties loext:tab-stop-distance="60pt"/>
              </style:style>
            </office:automatic-styles>
            """);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var paragraphs = drawing.Descendants(A + "p").ToArray();
        Assert.Equal([609600, 762000], paragraphs.Select(p => (int)p.Element(A + "pPr")!.Attribute("defTabSz")!));
        Assert.Empty(drawing.Descendants(A + "defPPr").Attributes("defTabSz"));
        Assert.Equal(["A\tB", "C\tD"], paragraphs.Select(p => Assert.Single(p.Descendants(A + "t")).Value));
    }

    [Theory]
    [InlineData("cell")]
    [InlineData("note")]
    [InlineData("partially-styled-box")]
    public async Task DirectIntervalWarnsWhenANonlocalUseCannotBePreserved(string otherUse)
    {
        var multiParagraph = otherUse == "partially-styled-box";
        var secondParagraph = multiParagraph ? """<text:p>Second</text:p>""" : "";
        var cells = otherUse switch
        {
            "cell" => """<table:table-cell office:value-type="string"><text:p text:style-name="Local">Cell</text:p></table:table-cell>""",
            "note" => """<table:table-cell><office:annotation draw:text-style-name="Local"><text:p>Note</text:p></office:annotation></table:table-cell>""",
            _ => ""
        };
        using var source = Sheets("", $"""
            <table:shapes><draw:frame svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
                <draw:text-box><text:p text:style-name="Local">Box</text:p>{secondParagraph}</draw:text-box>
            </draw:frame></table:shapes>
            <table:table-row>{cells}</table:table-row>
            """, contentStyles: """
            <office:automatic-styles xmlns:loext="urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0">
              <style:style style:name="Local" style:family="paragraph">
                <style:paragraph-properties loext:tab-stop-distance="48pt"/>
              </style:style>
            </office:automatic-styles>
            """);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal(0, budget.Current);
        source.Position = 0;
        output.SetLength(0);
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        var warning = Assert.Single(lossy.Diagnostics, entry => entry.Message.Contains("}tab-stop-distance", StringComparison.Ordinal));
        var error = Assert.Single(strict.Diagnostics);
        if (otherUse == "cell")
        {
            Assert.Equal(2, lossy.Diagnostics.Count);
            Assert.Contains("}style-name", error.Message);
            Assert.Equal("A1", error.Cell);
        }
        else
        {
            Assert.Single(lossy.Diagnostics);
            Assert.Equal(warning.Message, error.Message);
        }
        Assert.Equal("content.xml", warning.Part);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var intervals = drawing.Descendants(A + "pPr").Attributes("defTabSz");
        if (multiParagraph) { Assert.Empty(intervals); }
        else { Assert.Equal("609600", Assert.Single(intervals).Value); }
        Assert.Contains("Box", drawing.Descendants(A + "t").Select(t => t.Value));
        if (otherUse == "note")
        {
            var notes = SpreadsheetCommentTests.Notes(zip);
            var ns = notes.Root!.Name.Namespace;
            var note = Assert.Single(notes.Descendants(ns + "comment"));
            Assert.Equal("A1", (string?)note.Attribute("ref"));
            Assert.Equal("Note", Assert.Single(note.Descendants(ns + "t")).Value);
        }
    }

    [Theory]
    [InlineData("""style:type="char" style:char="/" """, "delimiter", "dec")]
    [InlineData("""style:leader-style="dotted" """, "leaders", "l")]
    public async Task UnsupportedFormattingPreservesTabTextAndPositionInLossyMode(string attributes, string loss, string alignment)
    {
        using var source = Sheets("", ShapeWithTab, GraphicTabs("<style:tab-stop style:position=\"72pt\" " + attributes + "/>"));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal(0, budget.Current);
        source.Position = 0;
        output.SetLength(0);
        sink = new();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(loss, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var stop = Assert.Single(drawing.Descendants(A + "tab"));
        Assert.Equal(914400, (int?)stop.Attribute("pos"));
        Assert.Equal(alignment, (string?)stop.Attribute("algn"));
        Assert.Equal("A\tB", Assert.Single(drawing.Descendants(A + "t")).Value);
    }

    [Fact]
    public async Task NativeLimitAcceptsThirtyTwoDistinctPositions()
    {
        var entries = Enumerable.Range(1, 33)
            .Select(index => $"<style:tab-stop style:position=\"{index}pt\"/>").ToArray();
        using var source = Sheets("", ShapeWithTab, GraphicTabs(string.Concat(entries[..32])));
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(32, SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml").Descendants(A + "tab").Count());

        using var overflow = Sheets("", ShapeWithTab, GraphicTabs(string.Concat(entries)));
        using var empty = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(overflow, empty, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, failure.Failure);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, Assert.Single(sink.Diagnostics).Code);
        Assert.Equal(0, budget.Current);
    }

    private const string ShapeWithTab = """
        <table:shapes><draw:rect svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in"><text:p>A<text:tab/>B</text:p></draw:rect></table:shapes>
        <table:table-row/>
        """;

    private static string GraphicTabs(string stops) =>
        "<style:paragraph-properties><style:tab-stops>" + stops + "</style:tab-stops></style:paragraph-properties>";

    private static MemoryStream Sheets(string styles, string table, string graphicDefaults = "", string contentStyles = "") => SpreadsheetStyleTests.Package($"""
        <office:styles xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
          <style:default-style style:family="graphic">
            <style:graphic-properties draw:fill="none" draw:stroke="none" fo:wrap-option="wrap"/>
            {graphicDefaults}
          </style:default-style>
          {styles}
        </office:styles>
        """, contentStyles, $"""
        <table:table table:name="Tabs" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0"
            xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0">{table}</table:table>
        """);
}
