using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetLayoutTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public async Task HardLineBreaksEnableWrappingWithoutChangingOtherCellsOrRepeatingFormats()
    {
        await WithOutput("", "", """
            <table:table table:name="Multiline"><table:table-row table:number-rows-repeated="2">
            <table:table-cell office:value-type="string"><text:p>head</text:p><text:p>tail</text:p></table:table-cell>
            <table:table-cell office:value-type="string"><text:p>single line</text:p></table:table-cell>
            <table:table-cell office:value-type="string" office:string-value="one&#10;two" table:number-columns-repeated="2"/>
            </table:table-row></table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var styles = Read(zip, "xl/styles.xml");
            var cells = sheet.Descendants(Main + "c").ToArray();
            Assert.Equal(8, cells.Length);
            Assert.Equal("head\ntail", Assert.Single(cells[0].Descendants(Main + "t")).Value);
            Assert.Equal("one\ntwo", Assert.Single(cells[2].Descendants(Main + "t")).Value);
            Assert.Equal(2, styles.Root?.Element(Main + "cellXfs")?.Elements().Count());
            foreach (var cell in cells)
            {
                var singleLine = cell.Attribute("r")?.Value.StartsWith('B') == true;
                Assert.Equal(singleLine ? "0" : "1", Format(styles, cell).Element(Main + "alignment")?.Attribute("wrapText")?.Value);
                Assert.Equal(singleLine ? "0" : "1", cell.Attribute("s")?.Value);
            }
            Assert.All(sheet.Descendants(Main + "row"), row =>
            {
                Assert.Null(row.Attribute("ht"));
                Assert.Null(row.Attribute("customHeight"));
            });
        });
    }

    [Fact]
    public async Task MultilineFormatsRetainPerColumnFontsAndRichRuns()
    {
        await WithOutput("", """
            <office:automatic-styles>
            <style:style style:name="Bold" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style>
            <style:style style:name="Italic" style:family="table-cell"><style:text-properties fo:font-style="italic"/></style:style>
            <style:style style:name="Under" style:family="text"><style:text-properties style:text-underline-style="solid"/></style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Inherited"><table:table-column table:default-cell-style-name="Bold"/>
            <table:table-column table:default-cell-style-name="Italic"/>
            <table:table-row><table:table-cell office:value-type="string" table:number-columns-repeated="2"><text:p>a<text:span text:style-name="Under">b<text:line-break/>c</text:span>d</text:p></table:table-cell></table:table-row>
            </table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var styles = Read(zip, "xl/styles.xml");
            var cells = sheet.Descendants(Main + "c").ToArray();
            Assert.Equal(2, cells.Length);
            Assert.All(cells, cell =>
            {
                Assert.Equal("1", Format(styles, cell).Element(Main + "alignment")?.Attribute("wrapText")?.Value);
                Assert.Equal("ab\ncd", string.Concat(cell.Descendants(Main + "t").Select(t => t.Value)));
            });
            Assert.All(cells[0].Descendants(Main + "rPr"), run => Assert.Equal("1", run.Element(Main + "b")?.Attribute("val")?.Value));
            Assert.All(cells[1].Descendants(Main + "rPr"), run => Assert.Equal("1", run.Element(Main + "i")?.Attribute("val")?.Value));
            Assert.Equal(new[] { "none", "single", "none" }, cells[0].Descendants(Main + "rPr").Select(run => run.Element(Main + "u")?.Attribute("val")?.Value));
        });
    }

    [Fact]
    public async Task ParagraphXmlWhitespaceCollapsesAcrossSpansWithoutCreatingHardBreaks()
    {
        await WithOutput("", """
            <office:automatic-styles><style:style style:name="Bold" style:family="text"><style:text-properties fo:font-weight="bold"/></style:style></office:automatic-styles>
            """, """
            <table:table table:name="Whitespace"><table:table-row><table:table-cell office:value-type="string"><text:p>
              <text:span text:style-name="Bold"> alpha
                <text:span> &#9; </text:span>
              </text:span> beta   <![CDATA[ gamma
            ]]></text:p></table:table-cell></table:table-row></table:table>
            """, zip =>
        {
            var cell = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c"));
            var runs = cell.Descendants(Main + "r").ToArray();
            Assert.Equal("alpha beta gamma", string.Concat(cell.Descendants(Main + "t").Select(t => t.Value)));
            Assert.Equal("alpha ", runs[0].Element(Main + "t")?.Value);
            Assert.Equal("1", runs[0].Element(Main + "rPr")?.Element(Main + "b")?.Attribute("val")?.Value);
            Assert.Equal("beta gamma", runs[1].Element(Main + "t")?.Value);
            Assert.Equal("0", runs[1].Element(Main + "rPr")?.Element(Main + "b")?.Attribute("val")?.Value);
            Assert.Equal("0", Format(Read(zip, "xl/styles.xml"), cell).Element(Main + "alignment")?.Attribute("wrapText")?.Value);
        });
    }

    [Fact]
    public async Task ExplicitWhitespaceTokensRemainSignificantBesideRawWhitespaceAndAtParagraphEdges()
    {
        await WithOutput("", "", """
            <table:table table:name="Tokens"><table:table-row><table:table-cell office:value-type="string"><text:p>  <text:s text:c="2"/> &#9; A   <text:s/>
             B <text:tab/> C <text:line-break/> D  </text:p></table:table-cell>
            <table:table-cell office:value-type="string"><text:p>&#160;  keep  &#160;</text:p></table:table-cell>
            <table:table-cell office:value-type="string"><text:p>  &#9; </text:p><text:p>   </text:p></table:table-cell>
            </table:table-row></table:table>
            """, zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            Assert.Equal(new[] { "   A   B \t C \n D", "\u00a0 keep \u00a0", "\n" }, cells.Select(cell => string.Concat(cell.Descendants(Main + "t").Select(t => t.Value))));
        });
    }

    [Fact]
    public async Task ScalarStringsPreserveLiteralCrAndEscapePatterns()
    {
        await WithOutput("", "", """
            <table:table table:name="Scalar"><table:table-row><table:table-cell office:value-type="string" office:string-value="_x0041_&#13;value"/></table:table-row></table:table>
            """, zip =>
        {
            var text = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "t")).Value;
            Assert.Equal("_x005F_x0041__x000D_value", text);
            Assert.Equal("_x0041_\rvalue", System.Xml.XmlConvert.DecodeName(text));
        });
    }

    [Fact]
    public async Task WhitespaceCollapseStreamsAcrossXmlChunksAndUsesTheResultingTextBound()
    {
        var rawSpaces = new string(' ', 100000);
        await WithOutput("", "", "<table:table table:name=\"Chunks\"><table:table-row><table:table-cell office:value-type=\"string\"><text:p>"
            + rawSpaces + "a" + rawSpaces + "b" + rawSpaces + "</text:p></table:table-cell></table:table-row></table:table>", zip =>
        {
            var cell = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c"));
            Assert.Equal("a b", Assert.Single(cell.Descendants(Main + "t")).Value);
        });
    }

    [Fact]
    public async Task AutomaticRowHeightPreservesCachedSizesAndInheritanceIncludingDefaults()
    {
        await WithOutput("""
            <office:styles>
            <style:default-style style:family="table-row"><style:table-row-properties style:row-height="9pt" style:use-optimal-row-height="true"/></style:default-style>
            <style:style style:name="Parent" style:family="table-row"><style:table-row-properties style:row-height="36pt"/></style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
            <style:style style:name="Auto" style:family="table-row" style:parent-style-name="Parent"/>
            <style:style style:name="Fixed" style:family="table-row"><style:table-row-properties style:row-height="24pt" style:use-optimal-row-height="false"/></style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Heights"><table:table-row table:style-name="Auto"><table:table-cell office:value-type="string"><text:p>one<text:line-break/>two</text:p></table:table-cell></table:table-row>
            <table:table-row table:style-name="Fixed" table:number-rows-repeated="2"/>
            <table:table-row><table:table-cell office:value-type="string"><text:p>default</text:p></table:table-cell></table:table-row></table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var defaults = Assert.Single(sheet.Descendants(Main + "sheetFormatPr"));
            Assert.Equal("9", defaults.Attribute("defaultRowHeight")?.Value);
            Assert.Equal("0", defaults.Attribute("customHeight")?.Value);
            var rows = sheet.Descendants(Main + "row").ToArray();
            Assert.Equal(new[] { "36", "24", "24", null }, rows.Select(row => row.Attribute("ht")?.Value));
            Assert.Equal(new[] { "0", "1", "1", null }, rows.Select(row => row.Attribute("customHeight")?.Value));
        });
    }

    [Fact]
    public async Task RepeatedOptimalHeightRowsMatchIndividuallyWrittenGroupedRows()
    {
        const string styles = """
            <office:automatic-styles>
              <style:style style:name="Optimal" style:family="table-row">
                <style:table-row-properties style:row-height="21.25pt" style:use-optimal-row-height="true"/>
              </style:style>
            </office:automatic-styles>
            """;
        const string start = """<table:table table:name="Heights"><table:table-row-group>""";
        const string end = """
            </table:table-row-group>
            <table:table-row><table:table-cell office:value-type="float" office:value="7"/></table:table-row>
            </table:table>
            """;
        const string repeated = """<table:table-row table:style-name="Optimal" table:number-rows-repeated="128"/>""";
        const string single = """<table:table-row table:style-name="Optimal"/>""";
        var batch = await ConvertGroupedRows(styles, start + repeated + end);
        var individual = await ConvertGroupedRows(styles, start + string.Concat(Enumerable.Repeat(single, 128)) + end);

        Assert.Equal(individual, batch);
    }

    [Fact]
    public async Task RepeatedHiddenAndOutlineRowsMatchIndividualRows()
    {
        const string styles = """
            <office:automatic-styles>
              <style:style style:name="Fixed" style:family="table-row">
                <style:table-row-properties style:row-height="21pt" style:use-optimal-row-height="false"/>
              </style:style>
              <style:style style:name="Sizing" style:family="table-row">
                <style:table-row-properties style:use-optimal-row-height="false"/>
              </style:style>
            </office:automatic-styles>
            """;
        const string start = """<table:table table:name="Rows"><table:table-row-group>""";
        const string end = """
            </table:table-row-group>
            <table:table-row><table:table-cell office:value-type="float" office:value="7"/></table:table-row>
            </table:table>
            """;
        const int count = 128;
        string[] properties =
        [
            """ table:visibility="collapse" """,
            """ table:visibility="collapse" table:style-name="Fixed" """,
            """ table:style-name="Sizing" """,
            ""
        ];
        var repeated = string.Concat(properties.Select(value => $"<table:table-row{value} table:number-rows-repeated=\"{count}\"/>"));
        var individual = string.Concat(properties.SelectMany(value => Enumerable.Repeat($"<table:table-row{value}/>", count)));

        Assert.Equal(await ConvertGroupedRows(styles, start + individual + end), await ConvertGroupedRows(styles, start + repeated + end));
    }

    private static async Task<byte[]> ConvertGroupedRows(string styles, string content)
    {
        using var source = SpreadsheetStyleTests.Package("", styles, content);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink,
            CancellationToken.None);
        Assert.Contains("Row outlines", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);

        using var workbook = new ZipArchive(output, ZipArchiveMode.Read);
        using var worksheet = Assert.IsType<ZipArchiveEntry>(workbook.GetEntry("xl/worksheets/sheet1.xml")).Open();
        using var xml = new MemoryStream();
        await worksheet.CopyToAsync(xml);
        return xml.ToArray();
    }

    [Theory]
    [InlineData("true", "0")]
    [InlineData("false", "1")]
    public async Task ExplicitRowSizingFlagsWithoutCachedHeightsAreRetained(string optimal, string custom)
    {
        await WithOutput("", "<office:automatic-styles><style:style style:name=\"Sizing\" style:family=\"table-row\"><style:table-row-properties style:use-optimal-row-height=\""
            + optimal + "\"/></style:style></office:automatic-styles>",
            "<table:table table:name=\"Sizing\"><table:table-row table:style-name=\"Sizing\"/></table:table>", zip =>
        {
            var row = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "row"));
            Assert.Null(row.Attribute("ht"));
            Assert.Equal(custom, row.Attribute("customHeight")?.Value);
        });
    }

    [Fact]
    public async Task ExplicitNoWrapIsDiagnosedBeforePreservingMultilineDisplayInLossyMode()
    {
        const string styles = "<office:automatic-styles><style:style style:name=\"NoWrap\" style:family=\"table-cell\"><style:table-cell-properties fo:wrap-option=\"no-wrap\"/></style:style></office:automatic-styles>";
        const string table = "<table:table table:name=\"Conflict\"><table:table-row table:number-rows-repeated=\"2\"><table:table-cell table:style-name=\"NoWrap\" office:value-type=\"string\" table:number-columns-repeated=\"2\"><text:p>first<text:line-break/>last</text:p></table:table-cell></table:table-row></table:table>";
        using var input = SpreadsheetStyleTests.Package("", styles, table);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("A1", error.Diagnostic.Cell);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var styleTable = Read(zip, "xl/styles.xml");
        Assert.All(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c"), cell =>
        {
            Assert.Equal("first\nlast", Assert.Single(cell.Descendants(Main + "t")).Value);
            Assert.Equal("1", Format(styleTable, cell).Element(Main + "alignment")?.Attribute("wrapText")?.Value);
        });
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MultilineStyleGrowthRefusalAndCancellationReleaseTheRoot(bool cancel)
    {
        var definitions = "<office:automatic-styles>" + string.Concat(Enumerable.Range(0, 40).Select(index =>
            "<style:style style:name=\"S" + index + "\" style:family=\"table-cell\"><style:text-properties fo:font-size=\""
            + (10 + index).ToString(CultureInfo.InvariantCulture) + "pt\"/></style:style>")) + "</office:automatic-styles>";
        var table = "<table:table table:name=\"Growth\"><table:table-row>" + string.Concat(Enumerable.Range(0, 40).Select(index =>
            "<table:table-cell table:style-name=\"S" + index + "\" office:value-type=\"string\"><text:p>one<text:line-break/>two</text:p></table:table-cell>"))
            + "</table:table-row></table:table>";
        using var input = SpreadsheetStyleTests.Package("", definitions, table);
        var admissions = await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, cancel, 16 * 1024 * 1024);
        Assert.True(admissions > 20);
    }

    private static XDocument Read(ZipArchive zip, string path) => SpreadsheetConversionTests.ReadXml(zip, path);
    private static XElement Format(XDocument styles, XElement cell) => styles.Root?.Element(Main + "cellXfs")?.Elements().ElementAt((int?)cell.Attribute("s") ?? 0)
        ?? throw new InvalidDataException("Missing cell format.");

    private static async Task WithOutput(string named, string automatic, string tables, Action<ZipArchive> verify)
    {
        using var input = SpreadsheetStyleTests.Package(named, automatic, tables);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true)) { verify(zip); }
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-layout-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Assert.Empty(TargetValidation.Validate(path));
        }
        finally { File.Delete(path); }
    }
}
