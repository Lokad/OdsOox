using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetStyleTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Namespaces = """
        xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
        xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0"
        xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
        xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0"
        xmlns:fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0"
        xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0"
        xmlns:number="urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0"
        xmlns:of="urn:oasis:names:tc:opendocument:xmlns:of:1.2"
        xmlns:xlink="http://www.w3.org/1999/xlink"
        """;

    [Fact]
    public async Task InheritanceResetsAndBlankFormattingSurviveWithDeduplicatedFormats()
    {
        await WithOutput("""
            <office:styles>
            <style:default-style style:family="table-cell"><style:text-properties fo:font-size="12pt"/></style:default-style>
            <style:style style:name="Parent" style:family="table-cell"><style:text-properties fo:font-weight="bold" fo:color="#123456"/>
            <style:table-cell-properties fo:background-color="#ffff00" fo:border="0.75pt solid #000000" fo:wrap-option="wrap"/>
            <style:paragraph-properties fo:text-align="center"/></style:style>
            </office:styles>
            """, """
            <office:automatic-styles><style:style style:name="Child" style:family="table-cell" style:parent-style-name="Parent">
            <style:text-properties fo:font-weight="normal" fo:font-style="italic"/>
            <style:table-cell-properties fo:border-left="1.5pt dashed #aabbcc" style:vertical-align="middle" style:rotation-angle="315"/>
            </style:style><style:style style:name="Same" style:family="table-cell" style:parent-style-name="Parent">
            <style:text-properties fo:font-weight="normal" fo:font-style="italic"/>
            <style:table-cell-properties style:rotation-angle="315" style:vertical-align="middle" fo:border-left="1.5pt dashed #aabbcc"/>
            </style:style></office:automatic-styles>
            """, """
            <table:table table:name="Styles"><table:table-row>
            <table:table-cell table:style-name="Child" office:value-type="float" office:value="42"/>
            <table:table-cell table:style-name="Same"/>
            <table:table-cell office:value-type="string"><text:p>default</text:p></table:table-cell>
            </table:table-row></table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var cells = sheet.Descendants(Main + "c").ToArray();
            Assert.Equal(3, cells.Length);
            Assert.Equal(cells[0].Attribute("s")?.Value, cells[1].Attribute("s")?.Value);
            Assert.Empty(cells[1].Elements());
            Assert.Null(cells[1].Attribute("t"));
            var styles = Read(zip, "xl/styles.xml");
            var format = Format(styles, cells[0]);
            var font = Indexed(styles, "fonts", "font", format, "fontId");
            Assert.Equal("0", font.Element(Main + "b")?.Attribute("val")?.Value);
            Assert.Equal("1", font.Element(Main + "i")?.Attribute("val")?.Value);
            Assert.Equal("12", font.Element(Main + "sz")?.Attribute("val")?.Value);
            Assert.Equal("FF123456", font.Element(Main + "color")?.Attribute("rgb")?.Value);
            var fill = Indexed(styles, "fills", "fill", format, "fillId");
            Assert.Equal("FFFFFF00", fill.Descendants(Main + "fgColor").Single().Attribute("rgb")?.Value);
            var border = Indexed(styles, "borders", "border", format, "borderId");
            Assert.Equal("mediumDashed", border.Element(Main + "left")?.Attribute("style")?.Value);
            Assert.Equal("FFAABBCC", border.Element(Main + "left")?.Element(Main + "color")?.Attribute("rgb")?.Value);
            Assert.All(new[] { "right", "top", "bottom" }, side => Assert.Equal("thin", border.Element(Main + side)?.Attribute("style")?.Value));
            var alignment = format.Element(Main + "alignment");
            Assert.Equal("center", alignment?.Attribute("horizontal")?.Value);
            Assert.Equal("center", alignment?.Attribute("vertical")?.Value);
            Assert.Equal("1", alignment?.Attribute("wrapText")?.Value);
            Assert.Equal("135", alignment?.Attribute("textRotation")?.Value);
            Assert.Equal(3, styles.Root?.Element(Main + "cellXfs")?.Elements().Count());
            Assert.Equal(new[] { "Normal", "Parent" }, styles.Descendants(Main + "cellStyle").Select(s => s.Attribute("name")?.Value));
            Assert.Equal("1", format.Attribute("xfId")?.Value);
        });
    }

    private const string NamedWeightDefinitions = """
        <office:styles>
        <style:style style:name="Normal" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style>
        <style:style style:name="DefaultChild" style:family="table-cell" style:parent-style-name="Normal"/>
        <style:style style:name="Parent" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style>
        <style:style style:name="Middle" style:family="table-cell" style:parent-style-name="Parent"/>
        <style:style style:name="Child" style:family="table-cell" style:parent-style-name="Middle"><style:text-properties fo:font-size="18pt"/></style:style>
        <style:style style:name="Masked" style:family="table-cell" style:parent-style-name="Parent"><style:text-properties fo:font-weight="bold"/></style:style>
        </office:styles>
        """;

    private const string NamedWeightAutomatic = """
        <office:automatic-styles>
        <style:style style:name="Automatic" style:family="table-cell" style:parent-style-name="Child"/>
        <style:style style:name="AutomaticMask" style:family="table-cell" style:parent-style-name="Child"><style:text-properties fo:font-weight="normal"/></style:style>
        <style:style style:name="AutomaticRoot" style:family="table-cell" style:parent-style-name="Parent"/>
        </office:automatic-styles>
        """;

    [Theory]
    [InlineData("""<table:table-row><table:table-cell table:style-name="Child" table:number-columns-repeated="2"/></table:table-row>""", "A1")]
    [InlineData("""<table:table-row><table:table-cell table:style-name="Automatic"/></table:table-row>""", "A1")]
    [InlineData("""<table:table-row table:default-cell-style-name="Child"><table:table-cell/></table:table-row>""", null)]
    [InlineData("""<table:table-column table:default-cell-style-name="Child"/><table:table-row><table:table-cell/></table:table-row>""", null)]
    public async Task AppliedNamedAncestorWeightLossIsReportedOnce(string application, string? cell)
    {
        var tables = """<table:table table:name="First">""" + application + """
            </table:table><table:table table:name="Later"><table:table-row><table:table-cell table:style-name="Middle"/></table:table-row></table:table>
            """;
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var strict = Package(NamedWeightDefinitions, NamedWeightAutomatic, tables);
        using var discarded = new MemoryStream();
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(strict, discarded, budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var strictDiagnostic = Assert.Single(strictSink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Error, strictDiagnostic.Severity);

        using var lossy = Package(NamedWeightDefinitions, NamedWeightAutomatic, tables);
        using var output = new MemoryStream();
        var lossySink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, lossySink, CancellationToken.None);
        var warning = Assert.Single(lossySink.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(strictDiagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, warning);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, warning.Code);
        Assert.Equal("First", warning.Sheet);
        Assert.Equal(cell, warning.Cell);
        Assert.Equal("content.xml", warning.Part);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var styles = Read(zip, "xl/styles.xml");
        var child = Assert.Single(styles.Descendants(Main + "cellStyle"), e => (string?)e.Attribute("name") == "Child");
        var format = styles.Descendants(Main + "cellStyleXfs").Single().Elements().ElementAt((int)child.Attribute("xfId")!);
        var font = Indexed(styles, "fonts", "font", format, "fontId");
        Assert.Equal("1", font.Element(Main + "b")?.Attribute("val")?.Value);
        Assert.Null(format.Attribute("xfId"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task DefaultRootMaskedAndUnusedNamedAncestorsDoNotReportWeightLoss()
    {
        await WithOutput(NamedWeightDefinitions, NamedWeightAutomatic, """
            <table:table table:name="Controls"><table:table-row>
            <table:table-cell table:style-name="Parent"/>
            <table:table-cell table:style-name="DefaultChild"/>
            <table:table-cell table:style-name="Masked"/>
            <table:table-cell table:style-name="AutomaticMask"/>
            <table:table-cell table:style-name="AutomaticRoot"/>
            </table:table-row></table:table>
            """, _ => { });
    }

    [Fact]
    public async Task DefaultsFollowCellThenRowThenColumnAndRichRunsUseEachBaseFont()
    {
        await WithOutput("", """
            <office:automatic-styles>
            <style:style style:name="Bold" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style>
            <style:style style:name="Italic" style:family="table-cell"><style:text-properties fo:font-style="italic"/></style:style>
            <style:style style:name="Plain" style:family="table-cell"/>
            <style:style style:name="Under" style:family="text"><style:text-properties style:text-underline-style="solid"/></style:style>
            <style:style style:name="Reset" style:family="text"><style:text-properties fo:font-weight="normal"/></style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Defaults"><table:table-column table:default-cell-style-name="Bold"/>
            <table:table-column table:default-cell-style-name="Italic"/>
            <table:table-row><table:table-cell table:number-columns-repeated="2" office:value-type="string"><text:p><text:span text:style-name="Under">a<text:span text:style-name="Reset">b</text:span>c</text:span>d</text:p></table:table-cell></table:table-row>
            <table:table-row table:default-cell-style-name="Italic"><table:table-cell office:value-type="float" office:value="1"/>
            <table:table-cell table:style-name="Plain" office:value-type="float" office:value="2"/></table:table-row></table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var styles = Read(zip, "xl/styles.xml");
            var cells = sheet.Descendants(Main + "c").ToArray();
            Assert.Equal(4, cells.Length);
            var first = cells[0].Descendants(Main + "r").ToArray();
            var second = cells[1].Descendants(Main + "r").ToArray();
            Assert.Equal(new[] { "1", "0", "1", "1" }, first.Select(r => r.Element(Main + "rPr")?.Element(Main + "b")?.Attribute("val")?.Value));
            Assert.Equal(new[] { "0", "0", "0", "0" }, second.Select(r => r.Element(Main + "rPr")?.Element(Main + "b")?.Attribute("val")?.Value));
            Assert.All(second, r => Assert.Equal("1", r.Element(Main + "rPr")?.Element(Main + "i")?.Attribute("val")?.Value));
            Assert.Equal(new[] { "single", "single", "single", "none" }, first.Select(r => r.Element(Main + "rPr")?.Element(Main + "u")?.Attribute("val")?.Value));
            var rowFont = Indexed(styles, "fonts", "font", Format(styles, cells[2]), "fontId");
            Assert.Equal("1", rowFont.Element(Main + "b")?.Attribute("val")?.Value);
            Assert.Equal("1", rowFont.Element(Main + "i")?.Attribute("val")?.Value);
            var plainFont = Indexed(styles, "fonts", "font", Format(styles, cells[3]), "fontId");
            Assert.Equal("1", plainFont.Element(Main + "i")?.Attribute("val")?.Value);
            Assert.Equal("0", plainFont.Element(Main + "b")?.Attribute("val")?.Value);
        });
    }

    [Fact]
    public async Task CalcExplicitNamedCellWeightMasksOnlyTheBoldColumnDefault()
    {
        const string named = """
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="Heading" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-weight="bold"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="LocalDefault" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="Loma"/>
              </style:style>
              <style:style style:name="LocalHeading" style:family="table-cell" style:parent-style-name="Heading">
                <style:text-properties fo:font-family="Loma"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(named, local, """
            <table:table table:name="Weights">
              <table:table-column table:default-cell-style-name="Heading" table:number-columns-repeated="4"/>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="101"/>
                <table:table-cell office:value-type="float" office:value="102" table:style-name="LocalDefault"/>
                <table:table-cell office:value-type="float" office:value="103" table:style-name="LocalHeading"/>
                <table:table-cell office:value-type="float" office:value="104" table:style-name="Default"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "101", "102", "103", "104" }, cells.Select(c => c.Element(Main + "v")?.Value));
        var fonts = cells.Select(c => Indexed(styles, "fonts", "font", Format(styles, c), "fontId")).ToArray();
        Assert.Equal(new[] { "1", "0", "1", "0" }, fonts.Select(f => f.Element(Main + "b")?.Attribute("val")?.Value));
        Assert.All(fonts[1..3], f => Assert.Equal("Loma", f.Element(Main + "name")?.Attribute("val")?.Value));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcExplicitNamedCellPostureMasksOnlyTheItalicColumnDefault()
    {
        const string named = """
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="ItalicColumn" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-style="italic"/>
              </style:style>
              <style:style style:name="Heading" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-weight="bold"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="LocalDefault" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="Loma"/>
              </style:style>
              <style:style style:name="LocalHeading" style:family="table-cell" style:parent-style-name="Heading">
                <style:text-properties fo:font-family="Loma"/>
              </style:style>
              <style:style style:name="DirectItalic" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="Loma" fo:font-style="italic"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(named, local, """
            <table:table table:name="Weights">
              <table:table-column table:default-cell-style-name="ItalicColumn" table:number-columns-repeated="5"/>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="101"/>
                <table:table-cell office:value-type="float" office:value="102" table:style-name="LocalDefault"/>
                <table:table-cell office:value-type="float" office:value="103" table:style-name="LocalHeading"/>
                <table:table-cell office:value-type="float" office:value="104" table:style-name="Default"/>
                <table:table-cell office:value-type="float" office:value="105" table:style-name="DirectItalic"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "101", "102", "103", "104", "105" }, cells.Select(c => c.Element(Main + "v")?.Value));
        var fonts = cells.Select(c => Indexed(styles, "fonts", "font", Format(styles, c), "fontId")).ToArray();
        Assert.Equal(new[] { "1", "0", "0", "0", "1" }, fonts.Select(f => f.Element(Main + "i")?.Attribute("val")?.Value));
        Assert.Equal(new[] { "0", "0", "1", "0", "0" }, fonts.Select(f => f.Element(Main + "b")?.Attribute("val")?.Value));
        Assert.All(fonts[1..3], f => Assert.Equal("Loma", f.Element(Main + "name")?.Attribute("val")?.Value));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcExplicitNamedCellKeepsItsOwnFaceAndSizeOverTheColumnDefault()
    {
        const string named = """
            <office:styles>
              <style:default-style style:family="table-cell">
                <style:text-properties fo:font-family="Arial" fo:font-size="10pt"/>
              </style:default-style>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="ColumnFont" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="Liberation Serif" fo:font-size="19pt"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="LocalFace" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="Loma"/>
              </style:style>
              <style:style style:name="LocalSize" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-size="12pt"/>
              </style:style>
              <style:style style:name="ColumnFace" style:family="table-cell" style:parent-style-name="ColumnFont">
                <style:text-properties fo:font-family="Loma"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(named, local, """
            <table:table table:name="Fonts">
              <table:table-column table:default-cell-style-name="ColumnFont" table:number-columns-repeated="5"/>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="101"/>
                <table:table-cell office:value-type="float" office:value="102" table:style-name="LocalFace"/>
                <table:table-cell office:value-type="float" office:value="103" table:style-name="LocalSize"/>
                <table:table-cell office:value-type="float" office:value="104" table:style-name="ColumnFace"/>
                <table:table-cell office:value-type="float" office:value="105" table:style-name="Default"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "101", "102", "103", "104", "105" }, cells.Select(c => c.Element(Main + "v")?.Value));
        var fonts = cells.Select(c => Indexed(styles, "fonts", "font", Format(styles, c), "fontId")).ToArray();
        Assert.Equal(new[] { "Liberation Serif", "Loma", "Arial", "Loma", "Arial" },
            fonts.Select(f => f.Element(Main + "name")?.Attribute("val")?.Value));
        Assert.Equal(new[] { "19", "10", "12", "19", "10" }, fonts.Select(f => f.Element(Main + "sz")?.Attribute("val")?.Value));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcNamedRowAndExplicitCellOwnWesternFormattingIndependently()
    {
        const string named = """
            <office:styles>
              <style:default-style style:family="table-cell">
                <style:text-properties fo:font-family="Arial" fo:font-size="10pt"/>
              </style:default-style>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="ColumnFont" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="Liberation Serif" fo:font-size="19pt"
                                       fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
              <style:style style:name="RowFont" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif"/>
              </style:style>
              <style:style style:name="LiveRowFont" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt"
                                       fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="LocalSize" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-size="12pt"/>
              </style:style>
              <style:style style:name="FromRow" style:family="table-cell" style:parent-style-name="RowFont">
                <style:text-properties fo:font-family="Loma"/>
              </style:style>
              <style:style style:name="LocalEmphasis" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(named, local, """
            <table:table table:name="Fonts">
              <table:table-column table:default-cell-style-name="ColumnFont" table:number-columns-repeated="6"/>
              <table:table-row table:default-cell-style-name="RowFont">
                <table:table-cell office:value-type="float" office:value="101"/>
                <table:table-cell office:value-type="float" office:value="102" table:style-name="Default"/>
                <table:table-cell office:value-type="float" office:value="103" table:style-name="LocalSize"/>
                <table:table-cell office:value-type="float" office:value="104" table:style-name="FromRow"/>
                <table:table-cell office:value-type="float" office:value="105" table:style-name="ColumnFont"/>
                <table:table-cell office:value-type="float" office:value="106" table:style-name="LocalEmphasis"/>
              </table:table-row>
              <table:table-row table:default-cell-style-name="LiveRowFont">
                <table:table-cell office:value-type="float" office:value="107"/>
                <table:table-cell office:value-type="float" office:value="108" table:style-name="Default"/>
              </table:table-row>
              <table:table-row><table:table-cell office:value-type="float" office:value="109"/></table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").Where(c => c.Element(Main + "v") is not null).ToArray();
        Assert.Equal(new[] { "101", "102", "103", "104", "105", "106", "107", "108", "109" },
            cells.Select(c => c.Element(Main + "v")?.Value));
        var formats = cells.Select(c => Format(styles, c)).ToArray();
        Assert.Equal(new[] { "1", "1", "1", "1", "1", "1", "0", "1", "0" },
            formats.Select(f => f.Attribute("applyFont")?.Value));
        var fonts = formats.Select(f => Indexed(styles, "fonts", "font", f, "fontId")).ToArray();
        Assert.Equal(new[] { "FreeSerif", "Arial", "Arial", "Loma", "Liberation Serif", "Arial", "FreeSerif", "Arial", "Liberation Serif" },
            fonts.Select(f => f.Element(Main + "name")?.Attribute("val")?.Value));
        Assert.Equal(new[] { "10", "10", "12", "10", "19", "10", "17", "10", "19" },
            fonts.Select(f => f.Element(Main + "sz")?.Attribute("val")?.Value));
        Assert.Equal(new[] { "0", "0", "0", "0", "1", "1", "1", "0", "1" },
            fonts.Select(f => f.Element(Main + "b")?.Attribute("val")?.Value));
        Assert.Equal(new[] { "0", "0", "0", "0", "1", "1", "1", "0", "1" },
            fonts.Select(f => f.Element(Main + "i")?.Attribute("val")?.Value));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcColumnDefaultKeepsAnEditableNamedWesternFont()
    {
        const string named = """
            <office:styles>
              <style:default-style style:family="table-cell">
                <style:text-properties fo:font-family="Arial" fo:font-size="10pt"/>
              </style:default-style>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="ColumnOwner" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt"
                                       fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="LocalFill" style:family="table-cell" style:parent-style-name="ColumnOwner">
                <style:table-cell-properties fo:background-color="#9cc2e5"/>
              </style:style>
              <style:style style:name="LocalSize" style:family="table-cell" style:parent-style-name="ColumnOwner">
                <style:text-properties fo:font-size="13pt"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(named, local, """
            <table:table table:name="Fonts">
              <table:table-column table:default-cell-style-name="ColumnOwner"/>
              <table:table-row table:number-rows-repeated="1000"><table:table-cell/></table:table-row>
              <table:table-row><table:table-cell office:value-type="float" office:value="101"/></table:table-row>
              <table:table-row><table:table-cell office:value-type="string"><text:p>Live text</text:p></table:table-cell></table:table-row>
              <table:table-row><table:table-cell table:style-name="LocalFill" office:value-type="float" office:value="103"/></table:table-row>
              <table:table-row><table:table-cell table:style-name="LocalSize" office:value-type="float" office:value="104"/></table:table-row>
              <table:table-row><table:table-cell table:style-name="Default" office:value-type="float" office:value="105"/></table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        var column = Assert.Single(sheet.Descendants(Main + "col"));
        Assert.NotNull(column.Attribute("style"));
        var columnFormat = Indexed(styles, "cellXfs", "xf", column, "style");
        Assert.Equal("0", (string?)columnFormat.Attribute("applyFont"));
        var cells = sheet.Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "A1001", "A1002", "A1003", "A1004", "A1005" }, cells.Select(c => (string?)c.Attribute("r")));
        var formats = cells.Select(c => Format(styles, c)).ToArray();
        Assert.Equal(new[] { "0", "0", "0", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
        Assert.Equal((string?)columnFormat.Attribute("xfId"), (string?)formats[0].Attribute("xfId"));
        Assert.Equal((string?)columnFormat.Attribute("xfId"), (string?)formats[1].Attribute("xfId"));
        Assert.Equal("Live text", cells[1].Descendants(Main + "t").Single().Value);
        Assert.Equal("1", (string?)formats[2].Attribute("applyFill"));
        var fonts = formats.Select(f => Indexed(styles, "fonts", "font", f, "fontId")).ToArray();
        Assert.Equal(new[] { "17", "17", "17", "13", "10" },
            fonts.Select(f => f.Element(Main + "sz")?.Attribute("val")?.Value));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcNamedDecimalColumnKeepsItsFontSeparateFromLocalPicturesAndFill()
    {
        using var source = Package("""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Decimal" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <style:style style:name="ColumnOwner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Decimal">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <number:number-style style:name="Grouped" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:number-style>
              <style:style style:name="LocalGroup" style:family="table-cell" style:parent-style-name="ColumnOwner" style:data-style-name="Grouped"/>
              <style:style style:name="LocalFill" style:family="table-cell" style:parent-style-name="ColumnOwner" style:data-style-name="Grouped">
                <style:table-cell-properties fo:background-color="#9cc2e5"/>
              </style:style>
              <style:style style:name="LocalFont" style:family="table-cell" style:parent-style-name="ColumnOwner" style:data-style-name="Grouped">
                <style:text-properties fo:font-size="13pt"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="DecimalColumn">
              <table:table-column table:default-cell-style-name="ColumnOwner"/>
              <table:table-column/>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="1234.5"/>
                <table:table-cell table:style-name="LocalGroup" office:value-type="float" office:value="1234.5"/>
              </table:table-row>
              <table:table-row><table:table-cell table:style-name="LocalGroup" office:value-type="float" office:value="1234.5"/></table:table-row>
              <table:table-row><table:table-cell table:style-name="LocalFill" office:value-type="float" office:value="-2345.75"/></table:table-row>
              <table:table-row><table:table-cell table:style-name="LocalFont" office:value-type="float" office:value="1234.5"/></table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var strict = new MemoryStream();
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, strict, new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal(Assert.Single(strictSink.Diagnostics).Message, warning.Message);
        Assert.Contains("later named picture edits", warning.Message);
        await SpreadsheetFormulaTests.Validate(output);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        var column = Assert.Single(sheet.Descendants(Main + "col"), e => (string?)e.Attribute("min") == "1");
        var columnFormat = Indexed(styles, "cellXfs", "xf", column, "style");
        var cells = sheet.Descendants(Main + "c").ToArray();
        Assert.Equal(new[] { "A1", "B1", "A2", "A3", "A4" }, cells.Select(c => (string?)c.Attribute("r")));
        Assert.Equal(new[] { "1234.5", "1234.5", "1234.5", "-2345.75", "1234.5" }, cells.Select(c => c.Element(Main + "v")?.Value));
        var formats = cells.Select(c => Format(styles, c)).ToArray();
        Assert.Same(columnFormat, formats[0]);
        Assert.Equal(new[] { "0", "1", "0", "0", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
        Assert.Equal(new[] { "0", "1", "1", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyNumberFormat")));
        var pictures = styles.Descendants(Main + "numFmt").ToDictionary(e => (string)e.Attribute("numFmtId")!,
            e => (string?)e.Attribute("formatCode"));
        Assert.Equal("[$-409]0.00", pictures[(string)columnFormat.Attribute("numFmtId")!]);
        Assert.All(formats[1..], f => Assert.Equal("[$-409]#,##0.00", pictures[(string)f.Attribute("numFmtId")!]));
        Assert.Equal("1", (string?)formats[3].Attribute("applyFill"));
        var fill = Indexed(styles, "fills", "fill", formats[3], "fillId");
        Assert.Equal("FF9CC2E5", (string?)fill.Descendants(Main + "fgColor").Single().Attribute("rgb"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcGeneralNumberFollowsPartialNamedFontWithLossForTheSeparateDefault()
    {
        const string definition = """
            <office:font-face-decls><style:font-face style:name="KnownFace" svg:font-family="'FreeSerif'"/></office:font-face-decls>
            <office:styles>
              <style:default-style style:family="table-cell">
                <style:text-properties fo:font-family="Arial" fo:font-size="10pt"/>
              </style:default-style>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="PartialOwner" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties style:font-name="KnownFace" fo:font-weight="bold"/>
              </style:style>
              <style:style style:name="OtherOwner" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="LocalSize" style:family="table-cell" style:parent-style-name="PartialOwner">
                <style:text-properties fo:font-size="12pt"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(definition, local, """
            <table:table table:name="Fonts"><table:table-row>
              <table:table-cell office:value-type="float" office:value="101" table:style-name="PartialOwner"/>
              <table:table-cell office:value-type="float" office:value="102" table:style-name="PartialOwner"/>
              <table:table-cell office:value-type="float" office:value="103" table:style-name="Default"/>
              <table:table-cell office:value-type="float" office:value="104" table:style-name="LocalSize"/>
              <table:table-cell office:value-type="float" office:value="105" table:style-name="OtherOwner"/>
              <table:table-cell office:value-type="string" table:style-name="PartialOwner"><text:p>Text</text:p></table:table-cell>
            </table:table-row></table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var failed = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var loss = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, failed, new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, loss.Failure);
        Assert.Equal("A1", Assert.Single(strictSink.Diagnostics).Cell);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("A1", warning.Cell);
        Assert.Contains("Calc default font", warning.Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(c => Format(styles, c)).ToArray();
        Assert.Equal(new[] { "0", "0", "0", "1", "1", "1" }, formats.Select(f => f.Attribute("applyFont")?.Value));
        var owner = Assert.Single(styles.Descendants(Main + "cellStyle"), e => (string?)e.Attribute("name") == "PartialOwner");
        Assert.All(formats[..2], f => Assert.Equal((string?)owner.Attribute("xfId"), (string?)f.Attribute("xfId")));
        Assert.Equal(new[] { "101", "102", "103", "104", "105" }, cells[..5].Select(c => c.Element(Main + "v")?.Value));
        Assert.Equal("12", (string?)Indexed(styles, "fonts", "font", formats[3], "fontId").Element(Main + "sz")?.Attribute("val"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcGeneralNumbersFollowOnlyCompleteDirectNamedFont()
    {
        const string named = """
            <office:styles>
              <style:default-style style:family="table-cell">
                <style:text-properties fo:font-family="Arial" fo:font-size="10pt"/>
              </style:default-style>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="Complete" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt"
                                       fo:font-weight="bold" fo:font-style="italic" fo:color="#264f68"/>
              </style:style>
              <style:style style:name="Inherited" style:family="table-cell" style:parent-style-name="Complete"/>
              <style:style style:name="Partial" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-weight="bold"/>
              </style:style>
              <style:style style:name="ScriptSpecific" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt"
                                       fo:font-weight="bold" fo:font-style="italic" style:font-size-asian="12pt"/>
              </style:style>
              <style:style style:name="ScriptColumn" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties style:font-size-asian="13pt"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="LocalSize" style:family="table-cell" style:parent-style-name="Complete">
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(named, local, """
            <table:table table:name="Fonts">
              <table:table-column table:default-cell-style-name="ScriptColumn"/>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="101" table:style-name="Complete"/>
                <table:table-cell office:value-type="float" office:value="102" table:style-name="Complete"/>
                <table:table-cell office:value-type="float" office:value="103" table:style-name="Partial"/>
                <table:table-cell office:value-type="float" office:value="104" table:style-name="Inherited"/>
                <table:table-cell office:value-type="float" office:value="105" table:style-name="LocalSize"/>
                <table:table-cell office:value-type="float" office:value="106" table:style-name="ScriptSpecific"/>
                <table:table-cell office:value-type="string" table:style-name="Complete"><text:p>Held text</text:p></table:table-cell>
              </table:table-row>
              <table:table-row table:default-cell-style-name="Partial">
                <table:table-cell/>
                <table:table-cell office:value-type="float" office:value="107" table:style-name="Complete"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("later edits to its named ancestor", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToDictionary(c => (string)c.Attribute("r")!);
        var localFormat = Format(styles, cells["B1"]);
        Assert.Equal("0", (string?)localFormat.Attribute("applyFont"));
        var namedOwner = styles.Root!.Element(Main + "cellStyles")!.Elements(Main + "cellStyle")
            .Single(s => (string?)s.Attribute("name") == "Complete");
        Assert.Equal((string?)namedOwner.Attribute("xfId"), (string?)localFormat.Attribute("xfId"));
        var ownerFormat = Indexed(styles, "cellStyleXfs", "xf", localFormat, "xfId");
        Assert.Equal((string?)ownerFormat.Attribute("fontId"), (string?)localFormat.Attribute("fontId"));
        var font = Indexed(styles, "fonts", "font", localFormat, "fontId");
        Assert.Equal("FF264F68", (string?)font.Element(Main + "color")?.Attribute("rgb"));
        foreach (var address in new[] { "A1", "C1", "D1", "E1", "F1", "G1", "B2" })
        { Assert.Equal("1", (string?)Format(styles, cells[address]).Attribute("applyFont")); }
        Assert.Equal("102", cells["B1"].Element(Main + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcGeneralNumbersKeepNamedWesternFontWithCompleteSeparateScriptFaces()
    {
        const string font = """
            <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt"
                                   fo:font-weight="bold" fo:font-style="italic"
                                   style:font-family-asian="IPAGothic" style:font-size-asian="13pt"
                                   style:font-weight-asian="normal" style:font-style-asian="normal"
                                   style:font-family-complex="Loma" style:font-size-complex="19pt"
                                   style:font-weight-complex="normal" style:font-style-complex="normal"/>
            """;
        var named = $$"""
            <office:styles>
              <number:number-style style:name="Fixed" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="Split" style:family="table-cell" style:parent-style-name="Default">{{font}}</style:style>
              <style:style style:name="FixedSplit" style:family="table-cell"
                           style:parent-style-name="Default" style:data-style-name="Fixed">{{font}}</style:style>
              <style:style style:name="Partial" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold"
                                       fo:font-style="italic" style:font-size-asian="13pt"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="Equal" style:family="table-cell" style:parent-style-name="Split">
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(named, local, """
            <table:table table:name="Scripts">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="2301.25" table:style-name="Split"/>
                <table:table-cell office:value-type="float" office:value="2302.25" table:style-name="Equal"/>
                <table:table-cell office:value-type="float" office:value="2303.25" table:style-name="Partial"/>
                <table:table-cell office:value-type="float" office:value="2304.25" table:style-name="FixedSplit"/>
                <table:table-cell office:value-type="string" table:style-name="Split"><text:p>日本語ทดสอบ</text:p></table:table-cell>
                <table:table-cell office:value-type="float" office:value="230.125"
                                  table:style-name="Split" table:formula="of:=[.A1]/10"/>
              </table:table-row>
              <table:table-row table:default-cell-style-name="Partial">
                <table:table-cell office:value-type="float" office:value="2307.25" table:style-name="Split"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("cannot remain independently editable", StringComparison.Ordinal));
        Assert.Equal("A1", warning.Cell);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToDictionary(c => (string)c.Attribute("r")!);
        var live = Format(styles, cells["A1"]);
        Assert.Equal("0", (string?)live.Attribute("applyFont"));
        Assert.Equal("0", (string?)live.Attribute("numFmtId"));
        var owner = Indexed(styles, "cellStyleXfs", "xf", live, "xfId");
        Assert.Equal((string?)owner.Attribute("fontId"), (string?)live.Attribute("fontId"));
        Assert.Equal("2301.25", cells["A1"].Element(Main + "v")?.Value);
        Assert.Equal(new[] { "IPAGothic", "Loma" }, cells["E1"].Descendants(Main + "rFont").Select(x => (string?)x.Attribute("val")));
        foreach (var address in new[] { "B1", "C1", "D1", "E1", "F1", "A2" })
        { Assert.Equal("1", (string?)Format(styles, cells[address]).Attribute("applyFont")); }

        source.Position = 0;
        using var strict = new MemoryStream();
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, strict,
            new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(warning.Message, Assert.Single(strictSink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcGeneralNumbersWithLocalFillFollowCompleteWesternOnlyOwnerInStrictMode()
    {
        const string western = """
            fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"
            """;
        using var source = Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="Western" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties {{western}}/>
              </style:style>
              <style:style style:name="Partial" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties {{western}} style:font-size-asian="13pt"/>
              </style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="Fill" style:family="table-cell" style:parent-style-name="Western">
                <style:table-cell-properties fo:background-color="#f5d981"/>
              </style:style>
              <style:style style:name="LocalFont" style:family="table-cell" style:parent-style-name="Western">
                <style:table-cell-properties fo:background-color="#f5d981"/>
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
              <style:style style:name="PartialFill" style:family="table-cell" style:parent-style-name="Partial">
                <style:table-cell-properties fo:background-color="#f5d981"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="LocalFill">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="2902.5" table:style-name="Fill"/>
                <table:table-cell office:value-type="float" office:value="2903.5" table:style-name="LocalFont"/>
                <table:table-cell office:value-type="float" office:value="2904.5" table:style-name="PartialFill"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var live = Format(styles, cells[0]);
        Assert.Equal("2902.5", cells[0].Element(Main + "v")?.Value);
        Assert.Equal("0", (string?)live.Attribute("applyFont"));
        Assert.Equal("0", (string?)live.Attribute("numFmtId"));
        var owner = Indexed(styles, "cellStyleXfs", "xf", live, "xfId");
        Assert.Equal((string?)owner.Attribute("fontId"), (string?)live.Attribute("fontId"));
        var fill = Indexed(styles, "fills", "fill", live, "fillId");
        Assert.Equal("FFF5D981", (string?)fill.Descendants(Main + "fgColor").Single().Attribute("rgb"));
        Assert.Equal("1", (string?)Format(styles, cells[1]).Attribute("applyFont"));
        Assert.Equal("1", (string?)Format(styles, cells[2]).Attribute("applyFont"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcGeneralNumbersKeepNamedWesternFontWithCombinedLocalBorderAndAppearance()
    {
        const string western = """
            fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"
            """;
        const string border = """
            fo:border-top="0.74pt solid #337399" fo:border-bottom="none" fo:border-left="none" fo:border-right="none"
            """;
        using var source = Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="Western" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties {{western}}/>
              </style:style>
              <style:style style:name="Split" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties {{western}}
                  style:font-family-asian="IPAGothic" style:font-size-asian="13pt" style:font-weight-asian="normal" style:font-style-asian="normal"
                  style:font-family-complex="Loma" style:font-size-complex="19pt" style:font-weight-complex="normal" style:font-style-complex="normal"/>
              </style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
              <style:style style:name="BorderFill" style:family="table-cell" style:parent-style-name="Western">
                <style:table-cell-properties {{border}} fo:background-color="#e9a598"/>
              </style:style>
              <style:style style:name="BorderCenter" style:family="table-cell" style:parent-style-name="Western">
                <style:table-cell-properties {{border}} style:text-align-source="fix"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="Combined" style:family="table-cell" style:parent-style-name="Western">
                <style:table-cell-properties {{border}} fo:background-color="#e9a598" style:text-align-source="fix"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="DirectSize" style:family="table-cell" style:parent-style-name="Western">
                <style:table-cell-properties {{border}} fo:background-color="#e9a598"/>
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
              <style:style style:name="Transparent" style:family="table-cell" style:parent-style-name="Western">
                <style:table-cell-properties {{border}} fo:background-color="transparent"/>
              </style:style>
              <style:style style:name="SplitCombination" style:family="table-cell" style:parent-style-name="Split">
                <style:table-cell-properties {{border}} fo:background-color="#e9a598"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="LocalAppearance">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="2917.5" table:style-name="BorderFill"/>
                <table:table-cell office:value-type="float" office:value="2918.5" table:style-name="BorderCenter"/>
                <table:table-cell office:value-type="float" office:value="2919.5" table:style-name="Combined"/>
                <table:table-cell office:value-type="float" office:value="2920.5" table:style-name="DirectSize"/>
                <table:table-cell office:value-type="float" office:value="2921.5" table:style-name="Transparent"/>
                <table:table-cell office:value-type="float" office:value="2922.5" table:style-name="SplitCombination"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        Assert.Equal(new[] { "0", "0", "0", "1", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
        foreach (var format in formats.Take(3))
        {
            var owner = Indexed(styles, "cellStyleXfs", "xf", format, "xfId");
            Assert.Equal((string?)owner.Attribute("fontId"), (string?)format.Attribute("fontId"));
            var outline = Indexed(styles, "borders", "border", format, "borderId");
            Assert.Equal("thin", (string?)outline.Element(Main + "top")?.Attribute("style"));
            Assert.Equal("FF337399", (string?)outline.Element(Main + "top")?.Element(Main + "color")?.Attribute("rgb"));
        }
        foreach (var format in new[] { formats[0], formats[2] })
        {
            var fill = Indexed(styles, "fills", "fill", format, "fillId");
            Assert.Equal("FFE9A598", (string?)fill.Descendants(Main + "fgColor").Single().Attribute("rgb"));
        }
        Assert.Equal("center", (string?)formats[1].Element(Main + "alignment")?.Attribute("horizontal"));
        Assert.Equal("center", (string?)formats[2].Element(Main + "alignment")?.Attribute("horizontal"));
        Assert.Equal("2919.5", cells[2].Element(Main + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }


    [Fact]
    public async Task CalcGeneralNumbersKeepNamedWesternFontWithIndependentLocalAppearance()
    {
        const string named = """
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <style:style style:name="Split" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"
                  style:font-family-asian="IPAGothic" style:font-size-asian="13pt" style:font-weight-asian="normal" style:font-style-asian="normal"
                  style:font-family-complex="Loma" style:font-size-complex="19pt" style:font-weight-complex="normal" style:font-style-complex="normal"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="Fill" style:family="table-cell" style:parent-style-name="Split">
                <style:table-cell-properties fo:background-color="#f5d981"/>
              </style:style>
              <style:style style:name="Center" style:family="table-cell" style:parent-style-name="Split">
                <style:table-cell-properties style:text-align-source="fix"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="FillCenter" style:family="table-cell" style:parent-style-name="Split">
                <style:table-cell-properties fo:background-color="#85bde5" style:text-align-source="fix"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="ThinTop" style:family="table-cell" style:parent-style-name="Split">
                <style:table-cell-properties fo:border-top="0.74pt solid #337399" fo:border-bottom="none"
                  fo:border-left="none" fo:border-right="none"/>
              </style:style>
              <style:style style:name="EqualFont" style:family="table-cell" style:parent-style-name="Split">
                <style:table-cell-properties fo:background-color="#f5d981"/>
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
              <style:style style:name="ScriptSize" style:family="table-cell" style:parent-style-name="Split">
                <style:table-cell-properties fo:background-color="#f5d981"/>
                <style:text-properties style:font-size-asian="10pt"/>
              </style:style>
              <style:style style:name="Clear" style:family="table-cell" style:parent-style-name="Split">
                <style:table-cell-properties fo:background-color="transparent"/>
              </style:style>
              <style:style style:name="MediumTop" style:family="table-cell" style:parent-style-name="Split">
                <style:table-cell-properties fo:border-top="1.5pt solid #337399" fo:border-bottom="none"
                  fo:border-left="none" fo:border-right="none"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(named, local, """
            <table:table table:name="LocalAppearance">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="2902.5" table:style-name="Fill"/>
                <table:table-cell office:value-type="float" office:value="2903.5" table:style-name="Center"/>
                <table:table-cell office:value-type="float" office:value="2914.5" table:style-name="FillCenter"/>
                <table:table-cell office:value-type="float" office:value="2911.5" table:style-name="ThinTop"/>
                <table:table-cell office:value-type="float" office:value="2905.5" table:style-name="EqualFont"/>
                <table:table-cell office:value-type="float" office:value="2906.5" table:style-name="ScriptSize"/>
                <table:table-cell office:value-type="string" table:style-name="Fill"><text:p>日本語ทดสอบ</text:p></table:table-cell>
                <table:table-cell office:value-type="float" office:value="290.25" table:style-name="Fill" table:formula="of:=[.A1]/10"/>
                <table:table-cell office:value-type="float" office:value="2909.5" table:style-name="Clear"/>
                <table:table-cell office:value-type="float" office:value="2910.5" table:style-name="MediumTop"/>
              </table:table-row>
              <table:table-row table:default-cell-style-name="Split">
                <table:table-cell office:value-type="float" office:value="2912.5" table:style-name="Fill"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("cannot remain independently editable", StringComparison.Ordinal));
        Assert.Equal("A1", warning.Cell);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToDictionary(c => (string)c.Attribute("r")!);
        foreach (var address in new[] { "A1", "B1", "C1", "D1" })
        {
            var format = Format(styles, cells[address]);
            var owner = Indexed(styles, "cellStyleXfs", "xf", format, "xfId");
            Assert.Equal("0", (string?)format.Attribute("applyFont"));
            Assert.Equal("0", (string?)format.Attribute("numFmtId"));
            Assert.Equal((string?)owner.Attribute("fontId"), (string?)format.Attribute("fontId"));
        }
        foreach (var address in new[] { "E1", "F1", "G1", "H1", "I1", "J1", "A2" })
        { Assert.Equal("1", (string?)Format(styles, cells[address]).Attribute("applyFont")); }

        Assert.Equal("2902.5", cells["A1"].Element(Main + "v")?.Value);
        Assert.Equal("A1/10", cells["H1"].Element(Main + "f")?.Value);
        var fill = Indexed(styles, "fills", "fill", Format(styles, cells["A1"]), "fillId");
        Assert.Equal("FFF5D981", (string?)fill.Descendants(Main + "fgColor").Single().Attribute("rgb"));
        Assert.Equal("center", (string?)Format(styles, cells["B1"]).Element(Main + "alignment")?.Attribute("horizontal"));
        Assert.Equal("center", (string?)Format(styles, cells["C1"]).Element(Main + "alignment")?.Attribute("horizontal"));
        var border = Indexed(styles, "borders", "border", Format(styles, cells["D1"]), "borderId");
        Assert.Equal("thin", (string?)border.Element(Main + "top")?.Attribute("style"));
        Assert.Equal("FF337399", (string?)border.Element(Main + "top")?.Element(Main + "color")?.Attribute("rgb"));
        Assert.Equal(new[] { "IPAGothic", "Loma" }, cells["G1"].Descendants(Main + "rFont").Select(x => (string?)x.Attribute("val")));

        source.Position = 0;
        using var strict = new MemoryStream();
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, strict,
            new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var strictWarning = Assert.Single(strictSink.Diagnostics);
        Assert.Equal(warning.Message, strictWarning.Message);
        Assert.Equal(warning.Cell, strictWarning.Cell);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcLocalThinBoxKeepsNamedFontAndDirectAppearance()
    {
        const string sides = """
            fo:border-left="0.74pt solid #345d2b" fo:border-right="0.74pt solid #a04780"
            fo:border-bottom="0.74pt solid #8e4b31"
            """;
        const string top = """fo:border-top="0.74pt solid #337399" """;
        const string paint = """
            fo:background-color="#e9a598" style:text-align-source="fix"
            """;
        const string center = """<style:paragraph-properties fo:text-align="center"/>""";
        using var source = Package("""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Grouped" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:number-style>
              <style:style style:name="BoxFontOwner" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
              <style:style style:name="LocalGeneral" style:family="table-cell" style:parent-style-name="BoxFontOwner">
                <style:table-cell-properties {{sides}} {{top}} {{paint}}/>{{center}}
              </style:style>
              <style:style style:name="LocalGrouped" style:family="table-cell" style:parent-style-name="BoxFontOwner" style:data-style-name="Grouped">
                <style:table-cell-properties {{sides}} {{top}} {{paint}}/>{{center}}
              </style:style>
              <style:style style:name="DirectFont" style:family="table-cell" style:parent-style-name="BoxFontOwner" style:data-style-name="Grouped">
                <style:table-cell-properties {{sides}} {{top}} {{paint}}/>{{center}}
                <style:text-properties fo:font-size="13pt"/>
              </style:style>
              <style:style style:name="Thick" style:family="table-cell" style:parent-style-name="BoxFontOwner" style:data-style-name="Grouped">
                <style:table-cell-properties {{sides}} fo:border-top="2.24pt solid #337399" {{paint}}/>{{center}}
              </style:style>
              <style:style style:name="LocalTopClearWithPicture" style:family="table-cell" style:parent-style-name="BoxFontOwner" style:data-style-name="Grouped">
                <style:table-cell-properties {{sides}} fo:border-top="none" {{paint}}/>{{center}}
              </style:style>
              <style:style style:name="LocalTopClearGeneral" style:family="table-cell" style:parent-style-name="BoxFontOwner">
                <style:table-cell-properties {{sides}} fo:border-top="none" {{paint}}/>{{center}}
              </style:style>
              <style:style style:name="OmittedTop" style:family="table-cell" style:parent-style-name="BoxFontOwner" style:data-style-name="Grouped">
                <style:table-cell-properties {{sides}} {{paint}}/>{{center}}
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="LocalBoxes">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="LocalGeneral"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="LocalGrouped"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="DirectFont"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="Thick"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="LocalTopClearWithPicture"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="LocalGrouped" table:formula="of:=[.B1]+0"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="LocalTopClearGeneral"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="OmittedTop"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="LocalTopClearWithPicture" table:formula="of:=[.B1]+0"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        await SpreadsheetFormulaTests.Validate(output);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        Assert.Equal(new[] { "0", "0", "1", "1", "0", "1", "0", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
        var owner = Assert.Single(styles.Descendants(Main + "cellStyle"), e => (string?)e.Attribute("name") == "BoxFontOwner");
        var parent = Indexed(styles, "cellStyleXfs", "xf", owner, "xfId");
        foreach (var (index, expectedTop) in new (int, string?)[] { (0, "thin"), (1, "thin"), (4, null), (6, null) })
        {
            var format = formats[index];
            Assert.Equal((string?)owner.Attribute("xfId"), (string?)format.Attribute("xfId"));
            Assert.Equal((string?)parent.Attribute("fontId"), (string?)format.Attribute("fontId"));
            Assert.Equal("1", (string?)format.Attribute("applyBorder"));
            Assert.Equal("1", (string?)format.Attribute("applyFill"));
            Assert.Equal("center", (string?)format.Element(Main + "alignment")?.Attribute("horizontal"));
            var box = Indexed(styles, "borders", "border", format, "borderId");
            Assert.All(new[] { "left", "right", "bottom" }, name =>
                Assert.Equal("thin", (string?)box.Element(Main + name)?.Attribute("style")));
            Assert.Equal(expectedTop, (string?)box.Element(Main + "top")?.Attribute("style"));
            Assert.Equal("FFA04780", (string?)box.Element(Main + "right")?.Element(Main + "color")?.Attribute("rgb"));
            var fill = Indexed(styles, "fills", "fill", format, "fillId");
            Assert.Equal("FFE9A598", (string?)fill.Element(Main + "patternFill")?.Element(Main + "fgColor")?.Attribute("rgb"));
        }
        Assert.Equal("0", (string?)formats[0].Attribute("numFmtId"));
        Assert.Equal("1", (string?)formats[1].Attribute("applyNumberFormat"));
        var grouped = Assert.Single(styles.Descendants(Main + "numFmt"),
            e => (string?)e.Attribute("numFmtId") == (string?)formats[1].Attribute("numFmtId"));
        Assert.Equal("[$-409]#,##0.00", (string?)grouped.Attribute("formatCode"));
        Assert.All(cells, cell => Assert.Equal("1234.5", cell.Element(Main + "v")?.Value));
        Assert.Equal("B1+0", cells[5].Element(Main + "f")?.Value);
        Assert.Equal("B1+0", cells[8].Element(Main + "f")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcLocalPercentageKeepsNamedWesternFontAndDirectPicture()
    {
        using var source = Package("""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:percentage-style style:name="Percent" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/><number:text>%</number:text>
              </number:percentage-style>
              <number:percentage-style style:name="OtherPrecision" number:language="en" number:country="US">
                <number:number number:decimal-places="1" number:min-integer-digits="1"/><number:text>%</number:text>
              </number:percentage-style>
              <style:style style:name="RateOwner" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="Local" style:family="table-cell" style:parent-style-name="RateOwner" style:data-style-name="Percent"/>
              <style:style style:name="DirectFace" style:family="table-cell" style:parent-style-name="RateOwner" style:data-style-name="Percent">
                <style:text-properties fo:font-family="FreeSerif"/>
              </style:style>
              <style:style style:name="Other" style:family="table-cell" style:parent-style-name="RateOwner" style:data-style-name="OtherPrecision"/>
              <style:style style:name="LocalFill" style:family="table-cell" style:parent-style-name="RateOwner" style:data-style-name="Percent">
                <style:table-cell-properties fo:background-color="#e9a598"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Rates">
              <table:table-row>
                <table:table-cell office:value-type="percentage" office:value="0.125" table:style-name="Local"/>
                <table:table-cell office:value-type="percentage" office:value="0.125" table:style-name="DirectFace"/>
                <table:table-cell office:value-type="percentage" office:value="0.125" table:style-name="Other"/>
                <table:table-cell office:value-type="percentage" office:value="0.125" table:style-name="LocalFill"/>
                <table:table-cell office:value-type="percentage" office:value="0.125" table:style-name="Local" table:formula="of:=[.A1]+0"/>
                <table:table-cell office:value-type="float" office:value="0.125" table:style-name="Local"/>
                <table:table-cell office:value-type="percentage" office:value="0.125" table:style-name="RateOwner"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        await SpreadsheetFormulaTests.Validate(output);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        var owner = Assert.Single(styles.Descendants(Main + "cellStyle"), e => (string?)e.Attribute("name") == "RateOwner");
        var parent = Indexed(styles, "cellStyleXfs", "xf", owner, "xfId");
        Assert.All(formats, format => Assert.Equal((string?)owner.Attribute("xfId"), (string?)format.Attribute("xfId")));
        Assert.Equal(new[] { "0", "1", "1", "1", "1", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
        Assert.Equal((string?)parent.Attribute("fontId"), (string?)formats[0].Attribute("fontId"));
        Assert.Equal("1", (string?)formats[0].Attribute("applyNumberFormat"));
        Assert.NotEqual((string?)parent.Attribute("numFmtId"), (string?)formats[0].Attribute("numFmtId"));
        var numericStyle = Assert.Single(styles.Descendants(Main + "numFmt"),
            e => (string?)e.Attribute("numFmtId") == (string?)formats[0].Attribute("numFmtId"));
        Assert.Equal("[$-409]0.00%", (string?)numericStyle.Attribute("formatCode"));
        Assert.All(cells, cell => Assert.Equal("0.125", cell.Element(Main + "v")?.Value));
        XNamespace sourceScalar = "urn:lokad:odsoox:source-data:1";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var typed = Assert.Single(cells[0].Descendants(sourceScalar + "scalar"));
        Assert.Equal("percentage", (string?)typed.Attribute(office + "value-type"));
        Assert.Equal("0.125", (string?)typed.Attribute(office + "value"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcLocalUsdKeepsNamedWesternFontAndDirectPicture()
    {
        using var source = Package("""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:currency-style style:name="Dollars" number:language="en" number:country="US">
                <number:currency-symbol number:language="en" number:country="US">$</number:currency-symbol>
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:currency-style>
              <number:currency-style style:name="OtherPrecision" number:language="en" number:country="US">
                <number:currency-symbol number:language="en" number:country="US">$</number:currency-symbol>
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:currency-style>
              <style:style style:name="RateOwner" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="Local" style:family="table-cell" style:parent-style-name="RateOwner" style:data-style-name="Dollars"/>
              <style:style style:name="DirectFace" style:family="table-cell" style:parent-style-name="RateOwner" style:data-style-name="Dollars">
                <style:text-properties fo:font-family="FreeSerif"/>
              </style:style>
              <style:style style:name="Other" style:family="table-cell" style:parent-style-name="RateOwner" style:data-style-name="OtherPrecision"/>
              <style:style style:name="LocalFill" style:family="table-cell" style:parent-style-name="RateOwner" style:data-style-name="Dollars">
                <style:table-cell-properties fo:background-color="#e9a598"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Rates">
              <table:table-row>
                <table:table-cell office:value-type="currency" office:currency="USD" office:value="1234.5" table:style-name="Local"/>
                <table:table-cell office:value-type="currency" office:currency="USD" office:value="1234.5" table:style-name="DirectFace"/>
                <table:table-cell office:value-type="currency" office:currency="USD" office:value="1234.5" table:style-name="Other"/>
                <table:table-cell office:value-type="currency" office:currency="USD" office:value="1234.5" table:style-name="LocalFill"/>
                <table:table-cell office:value-type="currency" office:currency="USD" office:value="1234.5" table:style-name="Local" table:formula="of:=[.A1]+0"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="Local"/>
                <table:table-cell office:value-type="currency" office:currency="CAD" office:value="1234.5" table:style-name="Local"/>
                <table:table-cell office:value-type="currency" office:currency="USD" office:value="1234.5" table:style-name="RateOwner"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        await SpreadsheetFormulaTests.Validate(output);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        var owner = Assert.Single(styles.Descendants(Main + "cellStyle"), e => (string?)e.Attribute("name") == "RateOwner");
        var parent = Indexed(styles, "cellStyleXfs", "xf", owner, "xfId");
        Assert.All(formats, format => Assert.Equal((string?)owner.Attribute("xfId"), (string?)format.Attribute("xfId")));
        Assert.Equal(new[] { "0", "1", "1", "1", "1", "1", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
        Assert.Equal((string?)parent.Attribute("fontId"), (string?)formats[0].Attribute("fontId"));
        Assert.Equal("1", (string?)formats[0].Attribute("applyNumberFormat"));
        Assert.NotEqual((string?)parent.Attribute("numFmtId"), (string?)formats[0].Attribute("numFmtId"));
        var numericStyle = Assert.Single(styles.Descendants(Main + "numFmt"),
            e => (string?)e.Attribute("numFmtId") == (string?)formats[0].Attribute("numFmtId"));
        Assert.Equal("[$-409]\"$\"#,##0.00", (string?)numericStyle.Attribute("formatCode"));
        Assert.All(cells, cell => Assert.Equal("1234.5", cell.Element(Main + "v")?.Value));
        XNamespace sourceScalar = "urn:lokad:odsoox:source-data:1";
        XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
        var typed = Assert.Single(cells[0].Descendants(sourceScalar + "scalar"));
        Assert.Equal("currency", (string?)typed.Attribute(office + "value-type"));
        Assert.Equal("USD", (string?)typed.Attribute(office + "currency"));
        var heldUnit = Assert.Single(cells[6].Descendants(sourceScalar + "scalar"));
        Assert.Equal("CAD", (string?)heldUnit.Attribute(office + "currency"));
        Assert.Equal("1234.5", (string?)typed.Attribute(office + "value"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcLocalFixedDecimalRetainsIndependentNamedWesternFont()
    {
        const string western = """
            fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"
            """;
        using var source = Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Fixed" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <number:number-style style:name="Grouped" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:number-style>
              <number:number-style style:name="Three" number:language="en" number:country="US">
                <number:number number:decimal-places="3" number:min-integer-digits="1"/>
              </number:number-style>
              <style:style style:name="Western" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties {{western}}/>
              </style:style>
              <style:style style:name="Split" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties {{western}}
                  style:font-family-asian="IPAGothic" style:font-size-asian="13pt" style:font-weight-asian="normal" style:font-style-asian="normal"
                  style:font-family-complex="Loma" style:font-size-complex="19pt" style:font-weight-complex="normal" style:font-style-complex="normal"/>
              </style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="Plain" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Fixed"/>
              <style:style style:name="Group" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Grouped"/>
              <style:style style:name="DirectSize" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Fixed">
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
              <style:style style:name="ThreePlaces" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Three"/>
              <style:style style:name="SplitPicture" style:family="table-cell" style:parent-style-name="Split" style:data-style-name="Fixed">
                <style:text-properties style:font-size-asian="13pt"/>
              </style:style>
              <style:style style:name="PictureFill" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Fixed">
                <style:table-cell-properties fo:background-color="#e9a598"/>
              </style:style>
              <style:style style:name="PictureCenter" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Grouped">
                <style:table-cell-properties style:text-align-source="fix"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="PictureFillCenter" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Grouped">
                <style:table-cell-properties fo:background-color="#e9a598" style:text-align-source="fix"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="PictureRight" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Grouped">
                <style:table-cell-properties style:text-align-source="fix"/>
                <style:paragraph-properties fo:text-align="right"/>
              </style:style>
              <style:style style:name="PictureBorder" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Fixed">
                <style:table-cell-properties fo:border-top="0.74pt solid #337399"
                  fo:border-bottom="none" fo:border-left="none" fo:border-right="none"/>
              </style:style>
              <style:style style:name="PictureBorderFill" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Fixed">
                <style:table-cell-properties fo:background-color="#e9a598" fo:border-top="0.74pt solid #337399"
                  fo:border-bottom="none" fo:border-left="none" fo:border-right="none"/>
              </style:style>
              <style:style style:name="PictureBorderCenter" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Grouped">
                <style:table-cell-properties style:text-align-source="fix" fo:border-top="0.74pt solid #337399"
                  fo:border-bottom="none" fo:border-left="none" fo:border-right="none"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="PictureBorderFillCenter" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Grouped">
                <style:table-cell-properties fo:background-color="#e9a598" style:text-align-source="fix"
                  fo:border-top="0.74pt solid #337399" fo:border-bottom="none" fo:border-left="none" fo:border-right="none"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="PictureBorderThick" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Fixed">
                <style:table-cell-properties fo:border-top="2.25pt solid #337399"
                  fo:border-bottom="none" fo:border-left="none" fo:border-right="none"/>
              </style:style>
              <style:style style:name="PictureBorderTwoEdges" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="Fixed">
                <style:table-cell-properties fo:border-top="0.74pt solid #337399" fo:border-left="0.74pt solid #337399"
                  fo:border-bottom="none" fo:border-right="none"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="LocalPictures">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="2902.5" table:style-name="Plain"/>
                <table:table-cell office:value-type="float" office:value="2903.5" table:style-name="Group"/>
                <table:table-cell office:value-type="float" office:value="2904.5" table:style-name="DirectSize"/>
                <table:table-cell office:value-type="float" office:value="2905.5" table:style-name="ThreePlaces"/>
                <table:table-cell office:value-type="float" office:value="2906.5" table:style-name="SplitPicture"/>
                <table:table-cell office:value-type="float" office:value="290.25" table:style-name="Plain" table:formula="of:=[.A1]/10"/>
                <table:table-cell office:value-type="float" office:value="2907.5" table:style-name="PictureFill"/>
                <table:table-cell office:value-type="float" office:value="2908.5" table:style-name="PictureCenter"/>
                <table:table-cell office:value-type="float" office:value="2909.5" table:style-name="PictureFillCenter"/>
                <table:table-cell office:value-type="float" office:value="2910.5" table:style-name="PictureRight"/>
                <table:table-cell office:value-type="float" office:value="2911.5" table:style-name="PictureBorder"/>
                <table:table-cell office:value-type="float" office:value="2912.5" table:style-name="PictureBorderFill"/>
                <table:table-cell office:value-type="float" office:value="2913.5" table:style-name="PictureBorderCenter"/>
                <table:table-cell office:value-type="float" office:value="2914.5" table:style-name="PictureBorderFillCenter"/>
                <table:table-cell office:value-type="float" office:value="2915.5" table:style-name="PictureBorderThick"/>
                <table:table-cell office:value-type="float" office:value="2916.5" table:style-name="PictureBorderTwoEdges"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        Assert.Equal(new[] { "0", "0", "1", "1", "1", "0", "0", "0", "0", "1", "0", "0", "0", "0", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
        var pictures = styles.Descendants(Main + "numFmt").ToDictionary(n => (string)n.Attribute("numFmtId")!);
        foreach (var (index, grouped) in new[] { (0, false), (1, true), (5, false), (6, false), (7, true), (8, true), (10, false), (11, false), (12, true), (13, true) })
        {
            var format = formats[index];
            var owner = Indexed(styles, "cellStyleXfs", "xf", format, "xfId");
            Assert.Equal((string?)owner.Attribute("fontId"), (string?)format.Attribute("fontId"));
            Assert.Equal("1", (string?)format.Attribute("applyNumberFormat"));
            Assert.Equal("0", (string?)owner.Attribute("numFmtId"));
            var picture = (string)format.Attribute("numFmtId")!;
            Assert.Equal(grouped ? "[$-409]#,##0.00" : "[$-409]0.00", (string?)pictures[picture].Attribute("formatCode"));
        }
        foreach (var index in new[] { 6, 8, 11, 13 })
        {
            var fill = Indexed(styles, "fills", "fill", formats[index], "fillId");
            Assert.Equal("FFE9A598", (string?)fill.Descendants(Main + "fgColor").Single().Attribute("rgb"));
        }
        foreach (var index in new[] { 7, 8, 12, 13 })
        { Assert.Equal("center", (string?)formats[index].Element(Main + "alignment")?.Attribute("horizontal")); }
        foreach (var index in new[] { 10, 11, 12, 13 })
        {
            var format = formats[index];
            Assert.Equal("1", (string?)format.Attribute("applyBorder"));
            var border = Indexed(styles, "borders", "border", format, "borderId");
            var top = border.Element(Main + "top");
            Assert.Equal("thin", (string?)top?.Attribute("style"));
            Assert.Equal("FF337399", (string?)top?.Element(Main + "color")?.Attribute("rgb"));
            foreach (var edge in new[] { "left", "right", "bottom" })
            { Assert.Null(border.Element(Main + edge)?.Attribute("style")); }
        }
        Assert.Equal("2909.5", cells[8].Element(Main + "v")?.Value);
        Assert.Equal("2902.5", cells[0].Element(Main + "v")?.Value);
        Assert.Equal("A1/10", cells[5].Element(Main + "f")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("#d6b2a6", "Grouped", true)]
    [InlineData("#e2b74c", "Grouped", false)]
    [InlineData("transparent", "Grouped", false)]
    [InlineData("#d6b2a6", "Fixed", false)]
    public async Task CalcNamedPaintAndPictureRetainOnlyUnambiguousOwnerBindings(string localColor, string localPicture, bool live)
    {
        using var source = Package("""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Fixed" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <number:number-style style:name="Grouped" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:number-style>
              <style:style style:name="PaintOwner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Fixed">
                <style:table-cell-properties fo:background-color="#e2b74c"/>
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
              <style:style style:name="PeerOwner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Fixed">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
              <style:style style:name="LocalFill" style:family="table-cell" style:parent-style-name="PaintOwner">
                <style:table-cell-properties fo:background-color="{{localColor}}"/>
              </style:style>
              <style:style style:name="LocalPicture" style:family="table-cell" style:parent-style-name="PaintOwner" style:data-style-name="{{localPicture}}"/>
              <style:style style:name="Both" style:family="table-cell" style:parent-style-name="PaintOwner" style:data-style-name="{{localPicture}}">
                <style:table-cell-properties fo:background-color="{{localColor}}"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Paint">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="PaintOwner"/>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="LocalFill"/>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="LocalPicture"/>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="Both"/>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="PaintOwner" table:formula="of:=[.A1]+1"/>
                <table:table-cell office:value-type="string" table:style-name="PaintOwner"><text:p>Text control</text:p></table:table-cell>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="PeerOwner"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        Assert.Equal(live ? 3 : 1, sink.Diagnostics.Count);
        if (live)
        {
            Assert.Contains("named cell fill", sink.Diagnostics[0].Message);
            Assert.Contains("Calc saves it as a direct cell picture", sink.Diagnostics[1].Message);
            Assert.Equal("G1", sink.Diagnostics[2].Cell);
        }
        Assert.Contains("later edits to the named cell style's number picture", sink.Diagnostics[live ? 2 : 0].Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        Assert.Equal(live ? new[] { "0", "0", "0", "0", "1", "1", "0" } : new[] { "0", "1", "1", "1", "1", "1", "0" },
            formats.Select(f => (string?)f.Attribute("applyFont")));
        Assert.Equal(live ? new[] { "0", "1", "0", "1", "1", "1", "1" } : new[] { "1", "1", "1", "1", "1", "1", "1" },
            formats.Select(f => (string?)f.Attribute("applyFill")));
        Assert.Equal(live ? new[] { "0", "0", "1", "1", "1", "1", "1" } : new[] { "1", "1", "1", "1", "1", "1", "1" },
            formats.Select(f => (string?)f.Attribute("applyNumberFormat")));
        var originalFill = Indexed(styles, "fills", "fill", formats[0], "fillId");
        Assert.Equal("FFE2B74C", (string?)originalFill.Descendants(Main + "fgColor").Single().Attribute("rgb"));
        Assert.Equal("127.5", cells[0].Element(Main + "v")?.Value);
        Assert.Equal("A1+1", cells[4].Element(Main + "f")?.Value);

        source.Position = 0;
        using var refused = new MemoryStream();
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, refused, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(live ? "named cell fill" : "number picture", Assert.Single(strict.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("0.74pt solid #4c8a57", "Grouped", true)]
    [InlineData("0.74pt solid #337399", "Grouped", false)]
    [InlineData("none", "Grouped", false)]
    [InlineData("0.74pt solid #4c8a57", "Fixed", false)]
    public Task CalcNamedTopBorderAndPictureRetainOnlyUnambiguousOwnerBindings(string childBorder, string localPicture, bool live)
        => AssertNamedBorderAndPicture(childBorder, "none", "none", ("none", "none"), ("none", "none"), localPicture, live);

    [Theory]
    [InlineData("0.74pt solid #4c8a57", true)]
    [InlineData("0.74pt solid #337399", false)]
    [InlineData("none", false)]
    public Task CalcNamedTopBorderKeepsDistinctLocalTopWithAdditiveBottom(string childTop, bool live)
        => AssertNamedBorderAndPicture(childTop, "none", "0.74pt solid #b58363", ("none", "none"), ("none", "none"), "Grouped", live);

    [Theory]
    [InlineData("0.74pt solid #b58363", true)]
    [InlineData(null, false)]
    [InlineData("none", false)]
    [InlineData("0.74pt solid #8e4b31", true)]
    public Task CalcNamedThinBorderPairKeepsWholeLocalOverrides(string? childBottom, bool live)
        => AssertNamedBorderAndPicture("0.74pt solid #4c8a57", "0.74pt solid #8e4b31", childBottom, ("none", "none"), ("none", "none"), "Grouped", live);

    [Theory]
    [InlineData("0.74pt solid #b58363", true)]
    [InlineData("0.74pt solid #8e4b31", false)]
    public Task CalcNamedThinBorderPairCanShareTopColor(string childBottom, bool live)
        => AssertNamedBorderAndPicture("0.74pt solid #337399", "0.74pt solid #8e4b31", childBottom, ("none", "none"), ("none", "none"), "Grouped", live);

    [Theory]
    [InlineData("0.74pt solid #8e4b31", "0.74pt solid #8e4b31", true)]
    [InlineData("0.74pt solid #8e4b31", null, false)]
    [InlineData("0.74pt solid #8e4b31", "none", false)]
    [InlineData("none", "none", false)]
    public Task CalcNamedThinBorderPairKeepsAdditiveRightStroke(string ownerBottom, string? childBottom, bool live)
        => AssertNamedBorderAndPicture("0.74pt solid #337399", ownerBottom, childBottom, ("none", "none"), ("none", "0.74pt solid #a04780"), "Grouped", live);

    [Fact]
    public Task CalcNamedThinBorderPairKeepsAdditiveLeftStroke()
        => AssertNamedBorderAndPicture("0.74pt solid #4c8a57", "0.74pt solid #8e4b31", "0.74pt solid #b58363",
            ("none", "none"), ("0.74pt solid #345d2b", "none"), "Grouped", live: true);

    [Theory]
    [InlineData("none", "none", "0.74pt solid #345d2b", "0.74pt solid #a04780", true)]
    [InlineData("none", "none", "0.74pt solid #345d2b", "none", false)]
    [InlineData("0.74pt solid #c48c31", "none", "none", "0.74pt solid #a04780", false)]
    [InlineData("none", "0.74pt solid #6e5bc4", "0.74pt solid #345d2b", "none", false)]
    [InlineData("0.74pt solid #c48c31", "0.74pt solid #6e5bc4", "0.74pt solid #345d2b", "0.74pt solid #a04780", false)]
    public Task CalcNamedThinBorderPairKeepsCompleteLocalBox(
        string ownerLeft, string ownerRight, string childLeft, string childRight, bool live)
        => AssertNamedBorderAndPicture("0.74pt solid #337399", "0.74pt solid #8e4b31", "0.74pt solid #8e4b31",
            (ownerLeft, ownerRight), (childLeft, childRight), "Grouped", live);

    [Theory]
    [InlineData("0.74pt solid #337399", "Grouped", true)]
    [InlineData("0.74pt solid #337399", null, true)]
    [InlineData("none", "Grouped", false)]
    [InlineData("0.74pt solid #337399", "Fixed", false)]
    public async Task CalcNamedFillFollowsTheOwnerWithACompleteLocalBox(string right, string? localPicture, bool live)
    {
        var picture = localPicture is null ? "" : $"style:data-style-name=\"{localPicture}\"";
        using var source = Package("""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Fixed" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <number:number-style style:name="Grouped" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:number-style>
              <style:style style:name="PaintOwner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Fixed">
                <style:table-cell-properties fo:background-color="#9cc2e5"/>
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
              <style:style style:name="LocalBox" style:family="table-cell" style:parent-style-name="PaintOwner" {{picture}}>
                <style:table-cell-properties fo:border-top="0.74pt solid #4c8a57" fo:border-bottom="0.74pt solid #b58363"
                    fo:border-left="0.74pt solid #a04780" fo:border-right="{{right}}"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Paint">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="PaintOwner"/>
                <table:table-cell office:value-type="float" office:value="-1234.5" table:style-name="LocalBox"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var owner = Format(styles, cells[0]);
        var local = Format(styles, cells[1]);
        var named = styles.Descendants(Main + "cellStyle").Single(style => (string?)style.Attribute("name") == "PaintOwner");
        Assert.Equal((string?)named.Attribute("xfId"), (string?)owner.Attribute("xfId"));
        Assert.Equal((string?)named.Attribute("xfId"), (string?)local.Attribute("xfId"));
        Assert.Equal(live ? "0" : "1", (string?)local.Attribute("applyFont"));
        Assert.Equal(live ? "0" : "1", (string?)local.Attribute("applyFill"));
        Assert.Equal(live && localPicture is null ? "0" : "1", (string?)local.Attribute("applyNumberFormat"));
        Assert.Equal("1", (string?)local.Attribute("applyBorder"));
        var namedFormat = Indexed(styles, "cellStyleXfs", "xf", named, "xfId");
        Assert.Equal((string?)namedFormat.Attribute("fillId"), (string?)local.Attribute("fillId"));
        var border = Indexed(styles, "borders", "border", local, "borderId");
        Assert.Equal("FF4C8A57", Color("top"));
        Assert.Equal("FFB58363", Color("bottom"));
        Assert.Equal("FFA04780", Color("left"));
        Assert.Equal(right == "none" ? null : "FF337399", Color("right"));
        Assert.Equal("-1234.5", cells[1].Element(Main + "v")?.Value);
        Assert.Equal(live, sink.Diagnostics.Any(d => d.Message.Contains("Calc saves it as direct cell paint", StringComparison.Ordinal)));
        Assert.Equal(0, budget.Current);

        string? Color(string edge) => (string?)border.Element(Main + edge)?.Element(Main + "color")?.Attribute("rgb");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CalcNamedHorizontalBordersFollowTheOwnerWithLocalFills(bool paired) =>
        AssertNamedBorderWithLocalFills("0.74pt solid #337399", paired ? "0.74pt solid #8e4b31" : "none", false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CalcNamedBottomBorderFollowsTheOwnerWithLocalFills(bool competingEdge) =>
        AssertNamedBorderWithLocalFills("none", "0.74pt solid #8e4b31", competingEdge);

    private static async Task AssertNamedBorderWithLocalFills(string top, string bottom, bool competingEdge)
    {
        var otherPaint = competingEdge ? """fo:border-top="0.74pt solid #6d8caf" """ : """fo:background-color="transparent" """;
        using var source = Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Fixed" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <number:number-style style:name="Grouped" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:number-style>
              <style:style style:name="EdgeOwner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Fixed">
                <style:table-cell-properties fo:border-top="{{top}}" fo:border-bottom="{{bottom}}" fo:border-left="none" fo:border-right="none"/>
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
              <style:style style:name="LocalFill" style:family="table-cell" style:parent-style-name="EdgeOwner">
                <style:table-cell-properties fo:background-color="#9cc2e5"/>
              </style:style>
              <style:style style:name="LocalFillAndPicture" style:family="table-cell" style:parent-style-name="EdgeOwner" style:data-style-name="Grouped">
                <style:table-cell-properties fo:background-color="#ffc580"/>
              </style:style>
              <style:style style:name="Clear" style:family="table-cell" style:parent-style-name="EdgeOwner">
                <style:table-cell-properties {{otherPaint}}/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Paint">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="EdgeOwner"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="LocalFill"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="LocalFillAndPicture"/>
                <table:table-cell office:value-type="float" office:value="1234.5" table:style-name="Clear"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        Assert.Equal(competingEdge ? ["1", "1", "1", "1"] : new[] { "0", "0", "0", "1" },
            formats.Select(f => (string?)f.Attribute("applyBorder")));
        if (!competingEdge)
        {
            Assert.Equal(new[] { "0", "0", "0", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
            Assert.Equal(new[] { "0", "0", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyNumberFormat")));
        }
        Assert.Equal("1", (string?)formats[1].Attribute("applyFill"));
        Assert.Equal("1", (string?)formats[2].Attribute("applyFill"));
        Assert.Equal("FF9CC2E5", FillColor(formats[1]));
        Assert.Equal("FFFFC580", FillColor(formats[2]));
        Assert.All(cells, cell => Assert.Equal("1234.5", cell.Element(Main + "v")?.Value));
        Assert.Equal(!competingEdge, sink.Diagnostics.Any(d => d.Message.Contains("direct cell picture", StringComparison.Ordinal)));
        if (bottom != "none")
        {
            var border = Indexed(styles, "borders", "border", formats[0], "borderId");
            Assert.Equal("FF8E4B31", (string?)border.Element(Main + "bottom")?.Element(Main + "color")?.Attribute("rgb"));
            if (top == "none") { Assert.Null(border.Element(Main + "top")?.Attribute("style")); }
        }
        Assert.Equal(0, budget.Current);

        string? FillColor(XElement format) => (string?)Indexed(styles, "fills", "fill", format, "fillId")
            .Element(Main + "patternFill")?.Element(Main + "fgColor")?.Attribute("rgb");
    }

    [Theory]
    [InlineData("0.74pt solid #b58363", true)]
    [InlineData("0.74pt solid #8e4b31", false)]
    [InlineData("none", false)]
    public Task CalcNamedBottomBorderKeepsDistinctCompleteLocalBottom(string localBottom, bool live) =>
        AssertNamedBorderAndPicture("none", "none", "0.74pt solid #8e4b31", localBottom,
            ("none", "none"), ("none", "none"), "Grouped", live,
            localBottom == "0.74pt solid #8e4b31" ? new(null, false, Enumerable.Range(0x110000, 64).ToArray(), false, false) : null);

    [Theory]
    [InlineData("0.74pt solid #b58363", true)]
    [InlineData("0.74pt solid #8e4b31", false)]
    [InlineData("none", false)]
    [InlineData(null, false)]
    public Task CalcNamedBottomBorderKeepsAddedLocalTopWithDistinctBottom(string? localBottom, bool live) =>
        AssertNamedBorderAndPicture("none", "0.74pt solid #4c8a57", "0.74pt solid #8e4b31", localBottom,
            ("none", "none"), ("none", "none"), "Grouped", live);

    [Theory]
    [InlineData("337399", "no-grid", 63, true, true)]
    [InlineData("337399", "other-grid", 63, true, false)]
    [InlineData("FF0000", "no-grid", 2, false, false)]
    [InlineData("337399", "matching-grid", 0, false, false)]
    [InlineData("337399", "full-grid", null, false, false)]
    [InlineData("337399", "full-matching-grid", 63, false, false)]
    [InlineData("337399", "nonorthogonal", null, false, false)]
    public Task CalcEqualBottomBorderUsesOnlyAnAvailablePaletteEntry(
        string rgb, string scope, int? slot, bool reservesSwatch, bool competingOwner)
    {
        IReadOnlyList<int> gridColors = scope switch
        {
            "matching-grid" => [0x337399],
            "other-grid" => [0x112233],
            "full-grid" => Enumerable.Range(0x110000, 64).ToArray(),
            "full-matching-grid" => [.. Enumerable.Range(0x110000, 63), 0x337399],
            _ => []
        };
        var border = "0.74pt solid #" + rgb;
        return AssertNamedBorderAndPicture("none", "none", border, border, ("none", "none"),
            ("none", "none"), "Grouped", slot is not null,
            new(slot, reservesSwatch, gridColors, competingOwner, scope == "nonorthogonal"));
    }

    private sealed record IndexedBottomCase(int? Slot, bool ReservesSwatch, IReadOnlyList<int> GridColors,
        bool CompetingOwner, bool Nonorthogonal);

    private static Task AssertNamedBorderAndPicture(
        string childTop, string ownerBottom, string? childBottom, (string Left, string Right) ownerSides,
        (string Left, string Right) childSides, string localPicture, bool live) =>
        AssertNamedBorderAndPicture("0.74pt solid #337399", childTop, ownerBottom, childBottom,
            ownerSides, childSides, localPicture, live);

    private static Task AssertNamedBorderAndPicture(
        string ownerTop, string childBorder, string ownerBottom, string? childBottom, (string Left, string Right) ownerSides,
        (string Left, string Right) childSides, string localPicture, bool live)
        => AssertNamedBorderAndPicture(ownerTop, childBorder, ownerBottom, childBottom, ownerSides, childSides,
            localPicture, live, null);

    private static async Task AssertNamedBorderAndPicture(
        string ownerTop, string childBorder, string ownerBottom, string? childBottom, (string Left, string Right) ownerSides,
        (string Left, string Right) childSides, string localPicture, bool live, IndexedBottomCase? indexed)
    {
        var localBottom = childBottom is null ? string.Empty : $" fo:border-bottom=\"{childBottom}\"";
        var extraPaint = indexed?.Nonorthogonal == true ? " fo:background-color=\"#9cc2e5\"" : string.Empty;
        var competingOwner = indexed?.CompetingOwner == true ? """
            <number:number-style style:name="LiteralColor">
              <number:text>[Color56]</number:text>
              <number:number number:decimal-places="0" number:min-integer-digits="1"/>
            </number:number-style>
            <style:style style:name="LaterOwner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Fixed">
              <style:table-cell-properties fo:border-top="none" fo:border-left="none" fo:border-right="none" fo:border-bottom="0.74pt solid #456789"/>
              <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
            </style:style>
            """ : string.Empty;
        var competingStyle = indexed?.CompetingOwner == true ? """
            <style:style style:name="LaterLocal" style:family="table-cell" style:parent-style-name="LaterOwner" style:data-style-name="Grouped">
              <style:table-cell-properties fo:border-top="none" fo:border-left="none" fo:border-right="none" fo:border-bottom="0.74pt solid #456789"/>
            </style:style>
            <style:style style:name="LaterLiteral" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="LiteralColor"/>
            """ : string.Empty;
        var competingCells = indexed?.CompetingOwner == true ? """
            <table:table-row>
              <table:table-cell office:value-type="float" office:value="127.5" table:style-name="LaterOwner"/>
              <table:table-cell office:value-type="float" office:value="127.5" table:style-name="LaterLocal"/>
              <table:table-cell office:value-type="float" office:value="127.5" table:style-name="LaterLiteral"/>
            </table:table-row>
            """ : string.Empty;
        using var source = Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Fixed" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <number:number-style style:name="Grouped" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:number-style>
              <style:style style:name="EdgeOwner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Fixed">
                <style:table-cell-properties fo:border-top="{{ownerTop}}" fo:border-left="{{ownerSides.Left}}" fo:border-right="{{ownerSides.Right}}" fo:border-bottom="{{ownerBottom}}"/>
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
              {{competingOwner}}
              <style:style style:name="PeerOwner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Fixed">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
              </style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
              <style:style style:name="LocalEdge" style:family="table-cell" style:parent-style-name="EdgeOwner">
                <style:table-cell-properties fo:border-top="{{childBorder}}" fo:border-left="{{childSides.Left}}" fo:border-right="{{childSides.Right}}"{{localBottom}}/>
              </style:style>
              <style:style style:name="LocalPicture" style:family="table-cell" style:parent-style-name="EdgeOwner" style:data-style-name="{{localPicture}}"/>
              <style:style style:name="Both" style:family="table-cell" style:parent-style-name="EdgeOwner" style:data-style-name="{{localPicture}}">
                <style:table-cell-properties fo:border-top="{{childBorder}}" fo:border-left="{{childSides.Left}}" fo:border-right="{{childSides.Right}}"{{localBottom}}{{extraPaint}}/>
              </style:style>
              {{competingStyle}}
            </office:automatic-styles>
            """, $$"""
            <table:table table:name="Paint">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="EdgeOwner"/>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="LocalEdge"/>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="LocalPicture"/>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="Both"/>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="EdgeOwner" table:formula="of:=[.A1]+1"/>
                <table:table-cell office:value-type="string" table:style-name="EdgeOwner"><text:p>Text control</text:p></table:table-cell>
                <table:table-cell office:value-type="float" office:value="127.5" table:style-name="PeerOwner"/>
              </table:table-row>
              {{competingCells}}
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        if (indexed?.GridColors is { Count: > 0 } colorList)
        {
            var views = string.Concat(colorList.Select(color => "<c:config-item-map-entry>"
                + DocumentSettingsTests.Item("GridColor", "int", color.ToString(System.Globalization.CultureInfo.InvariantCulture))
                + "</c:config-item-map-entry>"));
            DocumentSettingsTests.AddSettings(source, DocumentSettingsTests.Group("view-settings",
                "<c:config-item-map-indexed c:name=\"Views\">" + views + "</c:config-item-map-indexed>"));
        }
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        await SpreadsheetFormulaTests.Validate(output);
        var leftBoundary = live && childSides is (not "none", "none");
        var indexedDiagnostics = indexed?.Slot is null ? 0 : indexed.ReservesSwatch ? 2 : 1;
        Assert.Equal((leftBoundary ? 3 : live ? 2 : 1) + indexedDiagnostics, sink.Diagnostics.Count);
        if (indexed?.Slot is not null)
        {
            var neutralSave = Assert.Single(sink.Diagnostics, d => d.Message.Contains("on an unedited save", StringComparison.Ordinal));
            Assert.Equal("B1", neutralSave.Cell);
            Assert.Equal(indexed.ReservesSwatch, sink.Diagnostics.Any(d => d.Message.Contains("unused legacy workbook color swatch", StringComparison.Ordinal)));
        }
        if (live)
        {
            Assert.Contains("Calc saves it as a direct cell picture", sink.Diagnostics[0].Message);
            Assert.Equal("G1", sink.Diagnostics[^1].Cell);
        }
        if (leftBoundary)
        {
            Assert.Contains("added named right border", sink.Diagnostics[1].Message);
            Assert.Equal("B1", sink.Diagnostics[1].Cell);
        }
        Assert.Contains("later edits to the named cell style's number picture", sink.Diagnostics[^1].Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Take(7).Select(cell => Format(styles, cell)).ToArray();
        Assert.Equal(live ? new[] { "0", "0", "0", "0", "1", "1", "0" } : new[] { "0", "1", "1", "1", "1", "1", "0" },
            formats.Select(f => (string?)f.Attribute("applyFont")));
        Assert.Equal(live ? new[] { "0", "1", "0", "1", "1", "1", "1" } : new[] { "1", "1", "1", "1", "1", "1", "1" },
            formats.Select(f => (string?)f.Attribute("applyBorder")));
        Assert.Equal(live ? new[] { "0", "0", "1", "1", "1", "1", "1" } : new[] { "1", "1", "1", "1", "1", "1", "1" },
            formats.Select(f => (string?)f.Attribute("applyNumberFormat")));
        var originalBorder = Indexed(styles, "borders", "border", formats[0], "borderId");
        var top = originalBorder.Element(Main + "top");
        Assert.Equal(ownerTop == "none" ? null : "thin", (string?)top?.Attribute("style"));
        Assert.Equal(ownerTop == "none" ? null : "FF337399", (string?)top?.Element(Main + "color")?.Attribute("rgb"));
        var bottom = originalBorder.Element(Main + "bottom");
        Assert.Equal(ownerBottom == "none" ? null : "FF" + ownerBottom[^6..].ToUpperInvariant(),
            (string?)bottom?.Element(Main + "color")?.Attribute("rgb"));
        AssertSide(originalBorder, "left", ownerSides.Left);
        AssertSide(originalBorder, "right", ownerSides.Right);
        var localBorder = Indexed(styles, "borders", "border", formats[1], "borderId");
        AssertSide(localBorder, "top", childBorder);
        AssertSide(localBorder, "left", childSides.Left);
        AssertSide(localBorder, "right", childSides.Right);
        if (indexed?.Slot is { } slot)
        {
            foreach (var format in new[] { formats[1], formats[3] })
            {
                Assert.Equal((string?)formats[0].Attribute("xfId"), (string?)format.Attribute("xfId"));
                Assert.NotEqual((string?)formats[0].Attribute("borderId"), (string?)format.Attribute("borderId"));
                var edge = Indexed(styles, "borders", "border", format, "borderId").Element(Main + "bottom");
                Assert.Equal(slot, (int?)edge?.Element(Main + "color")?.Attribute("indexed"));
                Assert.Null(edge?.Element(Main + "color")?.Attribute("rgb"));
            }
            Assert.NotEqual((string?)formats[0].Attribute("numFmtId"), (string?)formats[3].Attribute("numFmtId"));
        }
        else if (ownerBottom != "none")
        {
            var expectedBottom = childBottom == "none" ? null : "FF" + (childBottom ?? ownerBottom)[^6..].ToUpperInvariant();
            Assert.Equal(expectedBottom, (string?)localBorder.Element(Main + "bottom")?.Element(Main + "color")?.Attribute("rgb"));
        }
        if (indexed is not null)
        {
            var palette = styles.Descendants(Main + "indexedColors").SingleOrDefault();
            if (indexed.GridColors.Count == 0 && !indexed.ReservesSwatch) { Assert.Null(palette); }
            else
            {
                var entries = Assert.IsType<XElement>(palette).Elements(Main + "rgbColor").ToArray();
                Assert.Equal(64, entries.Length);
                for (var i = 0; i < indexed.GridColors.Count; i++)
                { Assert.Equal("00" + indexed.GridColors[i].ToString("X6"), (string?)entries[i].Attribute("rgb")); }
                if (indexed.ReservesSwatch)
                { Assert.Equal("00" + ownerBottom[^6..].ToUpperInvariant(), (string?)entries[63].Attribute("rgb")); }
            }
            if (indexed.CompetingOwner)
            {
                Assert.Equal(10, cells.Length);
                foreach (var cell in cells.Skip(7).Take(2))
                {
                    var format = Format(styles, cell);
                    Assert.Equal("1", (string?)format.Attribute("applyBorder"));
                    var edge = Indexed(styles, "borders", "border", format, "borderId").Element(Main + "bottom");
                    Assert.Equal("FF456789", (string?)edge?.Element(Main + "color")?.Attribute("rgb"));
                }
                var literalId = (string?)Format(styles, cells[9]).Attribute("numFmtId");
                var literal = Assert.Single(styles.Descendants(Main + "numFmt"),
                    entry => (string?)entry.Attribute("numFmtId") == literalId);
                Assert.Contains("\"[Color56]\"", (string?)literal.Attribute("formatCode"));
            }
        }

        Assert.Equal("127.5", cells[0].Element(Main + "v")?.Value);
        Assert.Equal("A1+1", cells[4].Element(Main + "f")?.Value);

        source.Position = 0;
        using var refused = new MemoryStream();
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, refused, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("number picture", Assert.Single(strict.Diagnostics).Message);
        Assert.Equal(0, budget.Current);

        static void AssertSide(XElement border, string side, string authored)
        {
            var edge = border.Element(Main + side);
            Assert.Equal(authored == "none" ? null : "thin", (string?)edge?.Attribute("style"));
            Assert.Equal(authored == "none" ? null : "FF" + authored[^6..].ToUpperInvariant(),
                (string?)edge?.Element(Main + "color")?.Attribute("rgb"));
        }
    }

    [Fact]
    public async Task CalcGeneralLocalArithmeticKeepsNamedWesternFont()
    {
        const string font = """
            <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
            """;
        using var source = Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Fixed" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <number:number-style style:name="Grouped" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:number-style>
              <number:number-style style:name="Thousandths" number:language="en" number:country="US">
                <number:number number:decimal-places="3" number:min-integer-digits="1"/>
              </number:number-style>
              <style:style style:name="Owner" style:family="table-cell" style:parent-style-name="Default">{{font}}</style:style>
              <style:style style:name="PictureOwner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Fixed">{{font}}</style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="LocalAppearance" style:family="table-cell" style:parent-style-name="Owner">
                <style:table-cell-properties fo:background-color="#e9a598" style:text-align-source="fix"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="LocalSize" style:family="table-cell" style:parent-style-name="Owner">
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
              <style:style style:name="LocalPicture" style:family="table-cell" style:parent-style-name="Owner" style:data-style-name="Fixed"/>
              <style:style style:name="LocalGrouped" style:family="table-cell" style:parent-style-name="Owner" style:data-style-name="Grouped">
                <style:table-cell-properties fo:background-color="#e9a598" style:text-align-source="fix"
                  fo:border-top="0.74pt solid #337399" fo:border-bottom="none" fo:border-left="none" fo:border-right="none"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="OtherPicture" style:family="table-cell" style:parent-style-name="Owner" style:data-style-name="Thousandths"/>
              <style:style style:name="InheritedWithFill" style:family="table-cell" style:parent-style-name="PictureOwner">
                <style:table-cell-properties fo:background-color="#e9a598"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Computed">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="12"/>
                <table:table-cell table:style-name="Owner" table:formula="of:=[.A1]/10" office:value-type="float" office:value="1.2"/>
                <table:table-cell table:style-name="Owner" table:formula="of:=24/[.A1]" office:value-type="float" office:value="2"/>
                <table:table-cell table:style-name="LocalAppearance" table:formula="of:=[.A1]+[.A1]" office:value-type="float" office:value="24"/>
                <table:table-cell table:style-name="Owner" table:formula="of:=[.A1]" office:value-type="float" office:value="12"/>
                <table:table-cell table:style-name="Owner" table:formula="of:=SUM([.A1];1)" office:value-type="float" office:value="13"/>
                <table:table-cell table:style-name="LocalSize" table:formula="of:=[.A1]*2" office:value-type="float" office:value="24"/>
                <table:table-cell table:style-name="LocalPicture" table:formula="of:=[.A1]-3" office:value-type="float" office:value="9"/>
                <table:table-cell table:style-name="Owner" table:formula="of:=[Other.A1]+3" office:value-type="float" office:value="10"/>
                <table:table-cell table:style-name="Owner" table:formula="of:=IF([.A1]&gt;0;[.A1];&quot;hold&quot;)" office:value-type="float" office:value="12"/>
                <table:table-cell table:style-name="Owner" table:formula="of:=[.A1]-3" office:value-type="float" office:value="9"/>
                <table:table-cell table:style-name="LocalGrouped" table:formula="of:=24/[.A1]" office:value-type="float" office:value="2"/>
                <table:table-cell table:style-name="OtherPicture" table:formula="of:=[.A1]-3" office:value-type="float" office:value="9"/>
                <table:table-cell table:style-name="PictureOwner" table:formula="of:=[.A1]-3" office:value-type="float" office:value="9"/>
                <table:table-cell table:style-name="InheritedWithFill" table:formula="of:=[.A1]-3" office:value-type="float" office:value="9"/>
              </table:table-row>
            </table:table>
            <table:table table:name="Other">
              <table:table-row><table:table-cell office:value-type="float" office:value="7"/></table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Skip(1).Select(c => Format(styles, c)).ToArray();
        Assert.Equal(new[] { "0", "0", "0", "1", "1", "1", "0", "1", "1", "0", "0", "1", "1", "1" },
            formats.Select(format => (string?)format.Attribute("applyFont")));
        foreach (var index in new[] { 0, 1, 2, 9 })
        {
            var format = formats[index];
            var owner = Indexed(styles, "cellStyleXfs", "xf", format, "xfId");
            Assert.Equal((string?)owner.Attribute("fontId"), (string?)format.Attribute("fontId"));
            Assert.Equal("0", (string?)format.Attribute("numFmtId"));
        }
        var filled = Indexed(styles, "fills", "fill", formats[2], "fillId");
        Assert.Equal("FFE9A598", (string?)filled.Descendants(Main + "fgColor").Single().Attribute("rgb"));
        Assert.Equal("center", (string?)formats[2].Element(Main + "alignment")?.Attribute("horizontal"));
        Assert.Equal("A1/10", cells[1].Element(Main + "f")?.Value);
        Assert.Equal("1.2", cells[1].Element(Main + "v")?.Value);
        Assert.Equal("A1+A1", cells[3].Element(Main + "f")?.Value);
        var pictures = styles.Descendants(Main + "numFmt").ToDictionary(n => (string)n.Attribute("numFmtId")!);
        foreach (var (index, picture) in new[] { (6, "[$-409]0.00"), (10, "[$-409]#,##0.00") })
        {
            var format = formats[index];
            var owner = Indexed(styles, "cellStyleXfs", "xf", format, "xfId");
            Assert.Equal((string?)owner.Attribute("fontId"), (string?)format.Attribute("fontId"));
            Assert.Equal("0", (string?)owner.Attribute("numFmtId"));
            Assert.Equal("1", (string?)format.Attribute("applyNumberFormat"));
            Assert.Equal(picture, (string?)pictures[(string)format.Attribute("numFmtId")!].Attribute("formatCode"));
        }
        var grouped = formats[10];
        var groupedFill = Indexed(styles, "fills", "fill", grouped, "fillId");
        var groupedBorder = Indexed(styles, "borders", "border", grouped, "borderId");
        Assert.Equal("FFE9A598", (string?)groupedFill.Descendants(Main + "fgColor").Single().Attribute("rgb"));
        Assert.Equal("FF337399", (string?)groupedBorder.Element(Main + "top")?.Element(Main + "color")?.Attribute("rgb"));
        Assert.Equal("center", (string?)grouped.Element(Main + "alignment")?.Attribute("horizontal"));
        Assert.Equal("24/A1", cells[11].Element(Main + "f")?.Value);
        Assert.Equal("2", cells[11].Element(Main + "v")?.Value);
    }

    [Theory]
    [InlineData(false, "[$-409]0.00")]
    [InlineData(true, "[$-409]#,##0.00")]
    public async Task CalcInheritedFixedDecimalKeepsLiveNamedFontWithIndependentLocalAppearance(bool grouped, string picture)
    {
        const string font = """
            <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"/>
            """;
        const string fill = "fo:background-color=\"#e9a598\"";
        const string top = """
            fo:border-top="0.74pt solid #337399" fo:border-bottom="none" fo:border-left="none" fo:border-right="none"
            """;
        const string center = """<style:paragraph-properties fo:text-align="center"/>""";
        const string fixedAlignment = """style:text-align-source="fix" """;
        var locals = new[]
        {
            ("Combo", fill + " " + top + " " + fixedAlignment, center, ""),
            ("Fill", fill, "", ""),
            ("Border", top, "", ""),
            ("Center", fixedAlignment, center, ""),
            ("LocalFormat", fill, "", """style:data-style-name="Local" """),
            ("DirectSize", fill, """<style:text-properties fo:font-size="17pt"/>""", ""),
            ("Right", fixedAlignment, """<style:paragraph-properties fo:text-align="right"/>""", ""),
        };
        var auto = string.Concat(locals.Select(item => $"""
            <style:style style:name="{item.Item1}" style:family="table-cell" style:parent-style-name="Owner" {item.Item4}>
              <style:table-cell-properties {item.Item2}/>
              {item.Item3}
            </style:style>
            """));
        var numeric = string.Concat(locals.Select(item => $"""
            <table:table-cell table:style-name="{item.Item1}" office:value-type="float" office:value="2901.5"/>
            """));
        using var source = Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Inherited" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="{{(grouped ? "true" : "false")}}"/>
              </number:number-style>
              <number:number-style style:name="Local" number:language="en" number:country="US">
                <number:number number:decimal-places="3" number:min-integer-digits="1"/>
              </number:number-style>
              <style:style style:name="Owner" style:family="table-cell" style:parent-style-name="Default" style:data-style-name="Inherited">
                {{font}}
              </style:style>
            </office:styles>
            """, "<office:automatic-styles>" + auto + "</office:automatic-styles>", $$"""
            <table:table table:name="InheritedPicture">
              <table:table-row>
                {{numeric}}
                <table:table-cell table:style-name="Combo" office:value-type="float" office:value="290.15" table:formula="of:=[.A1]/10"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        using var strictOutput = new MemoryStream();
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var refusal = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, strictOutput, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, refusal.Failure);
        var strictDiagnostic = Assert.Single(strict.Diagnostics);
        Assert.Contains("number picture do not update", strictDiagnostic.Message, StringComparison.Ordinal);
        Assert.Equal("A1", strictDiagnostic.Cell);

        source.Position = 0;
        using var output = new MemoryStream();
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal("A1", Assert.Single(lossy.Diagnostics).Cell);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        Assert.Equal(new[] { "0", "0", "0", "0", "1", "1", "1", "1" },
            formats.Select(format => (string?)format.Attribute("applyFont")));
        var pictures = styles.Descendants(Main + "numFmt").ToDictionary(n => (string)n.Attribute("numFmtId")!);
        foreach (var format in formats.Take(4))
        {
            var owner = Indexed(styles, "cellStyleXfs", "xf", format, "xfId");
            Assert.Equal((string?)owner.Attribute("fontId"), (string?)format.Attribute("fontId"));
            Assert.Equal((string?)owner.Attribute("numFmtId"), (string?)format.Attribute("numFmtId"));
            Assert.Equal("1", (string?)format.Attribute("applyNumberFormat"));
            Assert.Equal(picture, (string?)pictures[(string)format.Attribute("numFmtId")!].Attribute("formatCode"));
        }
        var combo = formats[0];
        var comboFill = Indexed(styles, "fills", "fill", combo, "fillId");
        var comboBorder = Indexed(styles, "borders", "border", combo, "borderId");
        Assert.Equal("FFE9A598", (string?)comboFill.Descendants(Main + "fgColor").Single().Attribute("rgb"));
        Assert.Equal("FF337399", (string?)comboBorder.Element(Main + "top")?.Element(Main + "color")?.Attribute("rgb"));
        Assert.Equal("center", (string?)combo.Element(Main + "alignment")?.Attribute("horizontal"));
        Assert.Equal("[$-409]0.000", (string?)pictures[(string)formats[4].Attribute("numFmtId")!].Attribute("formatCode"));
        Assert.Equal("2901.5", cells[0].Element(Main + "v")?.Value);
        Assert.Equal("A1/10", cells[7].Element(Main + "f")?.Value);
    }

    [Fact]
    public async Task CalcSplitScriptOwnerWithLocalFixedDecimalsKeepsWesternEditsWithLossPermission()
    {
        using var source = Package("""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Fixed" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <style:style style:name="Split" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"
                  style:font-family-asian="IPAGothic" style:font-size-asian="13pt" style:font-weight-asian="normal" style:font-style-asian="normal"
                  style:font-family-complex="Loma" style:font-size-complex="19pt" style:font-weight-complex="bold" style:font-style-complex="italic"/>
              </style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="LocalPicture" style:family="table-cell" style:parent-style-name="Split" style:data-style-name="Fixed"/>
              <style:style style:name="LocalAppearance" style:family="table-cell" style:parent-style-name="Split" style:data-style-name="Fixed">
                <style:table-cell-properties fo:background-color="#e9a598" style:text-align-source="fix"
                  fo:border-top="0.74pt solid #337399" fo:border-bottom="none" fo:border-left="none" fo:border-right="none"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="LocalScript" style:family="table-cell" style:parent-style-name="Split" style:data-style-name="Fixed">
                <style:text-properties style:font-size-asian="11pt"/>
              </style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="LocalPictures">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="2901.5" table:style-name="LocalPicture"/>
                <table:table-cell office:value-type="float" office:value="2902.5" table:style-name="LocalAppearance"/>
                <table:table-cell office:value-type="float" office:value="2903.5" table:style-name="LocalScript"/>
                <table:table-cell office:value-type="float" office:value="290.15" table:style-name="LocalAppearance" table:formula="of:=[.A1]/10"/>
                <table:table-cell office:value-type="string" table:style-name="LocalAppearance"><text:p>日本語ทดสอบ</text:p></table:table-cell>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("fixed-decimal number keeps", StringComparison.Ordinal));
        Assert.Equal("A1", warning.Cell);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        Assert.Equal(new[] { "0", "0", "1", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
        foreach (var format in formats.Take(2))
        {
            var owner = Indexed(styles, "cellStyleXfs", "xf", format, "xfId");
            Assert.Equal((string?)owner.Attribute("fontId"), (string?)format.Attribute("fontId"));
            Assert.Equal("0", (string?)owner.Attribute("numFmtId"));
            Assert.Equal("1", (string?)format.Attribute("applyNumberFormat"));
        }
        Assert.Equal("1", (string?)formats[1].Attribute("applyBorder"));
        Assert.Equal("1", (string?)formats[1].Attribute("applyFill"));
        Assert.Equal("center", (string?)formats[1].Element(Main + "alignment")?.Attribute("horizontal"));
        Assert.Equal("2902.5", cells[1].Element(Main + "v")?.Value);
        Assert.Equal("A1/10", cells[3].Element(Main + "f")?.Value);
        Assert.Equal(new[] { "IPAGothic", "Loma" }, cells[4].Descendants(Main + "rFont").Select(x => (string?)x.Attribute("val")));

        source.Position = 0;
        using var strict = new MemoryStream();
        var errors = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, strict,
            new(UnsupportedContentHandling.Strict), budget, errors, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var strictWarning = Assert.Single(errors.Diagnostics);
        Assert.Equal(warning.Message, strictWarning.Message);
        Assert.Equal(warning.Cell, strictWarning.Cell);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcLocalCivilDateRetainsIndependentNamedWesternFont()
    {
        const string western = """
            fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold" fo:font-style="italic"
            """;
        using var source = Package($$"""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:date-style style:name="CivilDate" number:language="en" number:country="US">
                <number:year number:style="long"/><number:text>-</number:text><number:month number:style="long"/>
                <number:text>-</number:text><number:day number:style="long"/>
              </number:date-style>
              <number:date-style style:name="SlashDate" number:language="en" number:country="US">
                <number:month number:style="long"/><number:text>/</number:text><number:day number:style="long"/>
                <number:text>/</number:text><number:year number:style="long"/>
              </number:date-style>
              <style:style style:name="Western" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties {{western}}/>
              </style:style>
              <style:style style:name="InheritedDate" style:family="table-cell" style:parent-style-name="Default"
                           style:data-style-name="CivilDate">
                <style:text-properties {{western}}/>
              </style:style>
              <style:style style:name="Split" style:family="table-cell" style:parent-style-name="Default">
                <style:text-properties {{western}}
                  style:font-family-asian="IPAGothic" style:font-size-asian="13pt" style:font-weight-asian="normal" style:font-style-asian="normal"
                  style:font-family-complex="Loma" style:font-size-complex="19pt" style:font-weight-complex="normal" style:font-style-complex="normal"/>
              </style:style>
            </office:styles>
            """, """
            <office:automatic-styles>
              <style:style style:name="LocalDate" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="CivilDate"/>
              <style:style style:name="LocalAppearance" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="CivilDate">
                <style:table-cell-properties fo:background-color="#e9a598" style:text-align-source="fix"
                  fo:border-top="0.74pt solid #337399" fo:border-bottom="none" fo:border-left="none" fo:border-right="none"/>
                <style:paragraph-properties fo:text-align="center"/>
              </style:style>
              <style:style style:name="LocalSlash" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="SlashDate"/>
              <style:style style:name="LocalFont" style:family="table-cell" style:parent-style-name="Western" style:data-style-name="CivilDate">
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
              <style:style style:name="LocalSplit" style:family="table-cell" style:parent-style-name="Split" style:data-style-name="CivilDate"/>
            </office:automatic-styles>
            """, """
            <table:table table:name="LocalPictures">
              <table:table-row>
                <table:table-cell office:value-type="date" office:date-value="2024-02-29" table:style-name="LocalDate"/>
                <table:table-cell office:value-type="date" office:date-value="2031-12-31" table:style-name="LocalAppearance"/>
                <table:table-cell office:value-type="date" office:date-value="2024-02-29T12:00:00" table:style-name="LocalDate"/>
                <table:table-cell office:value-type="date" office:date-value="2024-03-01" table:style-name="LocalDate" table:formula="of:=[.A1]+1"/>
                <table:table-cell office:value-type="date" office:date-value="2024-02-29" table:style-name="LocalSlash"/>
                <table:table-cell office:value-type="date" office:date-value="2024-02-29" table:style-name="LocalFont"/>
                <table:table-cell office:value-type="date" office:date-value="2024-02-29" table:style-name="LocalSplit"/>
                <table:table-cell office:value-type="date" office:date-value="2024-02-29" table:style-name="InheritedDate"/>
                <table:table-cell office:value-type="float" office:value="45351" table:style-name="LocalDate"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
        var formats = cells.Select(cell => Format(styles, cell)).ToArray();
        Assert.Equal(new[] { "0", "0", "1", "1", "1", "1", "1", "1", "1" }, formats.Select(f => (string?)f.Attribute("applyFont")));
        foreach (var format in formats.Take(2))
        {
            var owner = Indexed(styles, "cellStyleXfs", "xf", format, "xfId");
            Assert.Equal((string?)owner.Attribute("fontId"), (string?)format.Attribute("fontId"));
            Assert.Equal("0", (string?)owner.Attribute("numFmtId"));
            Assert.Equal("1", (string?)format.Attribute("applyNumberFormat"));
            var picture = Assert.Single(styles.Descendants(Main + "numFmt"),
                x => (string?)x.Attribute("numFmtId") == (string?)format.Attribute("numFmtId"));
            Assert.Equal("[$-409]yyyy\"-\"mm\"-\"dd", (string?)picture.Attribute("formatCode"));
        }
        Assert.Equal("1", (string?)formats[1].Attribute("applyBorder"));
        Assert.Equal("1", (string?)formats[1].Attribute("applyFill"));
        Assert.Equal("center", (string?)formats[1].Element(Main + "alignment")?.Attribute("horizontal"));
        Assert.Equal("45351", cells[0].Element(Main + "v")?.Value);
        Assert.Equal("45351.5", cells[2].Element(Main + "v")?.Value);
        Assert.Equal("A1+1", cells[3].Element(Main + "f")?.Value);
        Assert.Equal("45351", cells[8].Element(Main + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task CalcNamedFixedDecimalCellsKeepEditableWesternFont()
    {
        const string font = """
            <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt"
                                   fo:font-weight="bold" fo:font-style="italic"/>
            """;
        var named = $$"""
            <office:styles>
              <style:style style:name="Default" style:family="table-cell"/>
              <number:number-style style:name="Fixed" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <number:number-style style:name="Grouped" number:language="en" number:country="US">
                <number:number number:decimal-places="2" number:min-integer-digits="1" number:grouping="true"/>
              </number:number-style>
              <number:number-style style:name="Three" number:language="en" number:country="US">
                <number:number number:decimal-places="3" number:min-integer-digits="1"/>
              </number:number-style>
              <number:number-style style:name="German" number:language="de" number:country="DE">
                <number:number number:decimal-places="2" number:min-integer-digits="1"/>
              </number:number-style>
              <style:style style:name="PlainOwner" style:family="table-cell"
                           style:parent-style-name="Default" style:data-style-name="Fixed">{{font}}</style:style>
              <style:style style:name="GroupOwner" style:family="table-cell"
                           style:parent-style-name="Default" style:data-style-name="Grouped">{{font}}</style:style>
              <style:style style:name="ThreeOwner" style:family="table-cell"
                           style:parent-style-name="Default" style:data-style-name="Three">{{font}}</style:style>
              <style:style style:name="GermanOwner" style:family="table-cell"
                           style:parent-style-name="Default" style:data-style-name="German">{{font}}</style:style>
              <style:style style:name="AsianOwner" style:family="table-cell"
                           style:parent-style-name="Default" style:data-style-name="Fixed">
                <style:text-properties fo:font-family="FreeSerif" fo:font-size="17pt" fo:font-weight="bold"
                                       fo:font-style="italic" style:font-size-asian="12pt"/>
              </style:style>
            </office:styles>
            """;
        const string local = """
            <office:automatic-styles>
              <style:style style:name="Equal" style:family="table-cell" style:parent-style-name="GroupOwner">
                <style:text-properties fo:font-size="17pt"/>
              </style:style>
            </office:automatic-styles>
            """;
        using var source = Package(named, local, """
            <table:table table:name="Amounts">
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="1335.75" table:style-name="GroupOwner"/>
                <table:table-cell office:value-type="float" office:value="-321.5" table:style-name="Equal"/>
                <table:table-cell office:value-type="float" office:value="1458.25" table:style-name="PlainOwner"/>
                <table:table-cell office:value-type="float" office:value="7.125" table:style-name="ThreeOwner"/>
                <table:table-cell office:value-type="float" office:value="11.25" table:style-name="GermanOwner"/>
                <table:table-cell office:value-type="float" office:value="1.25" table:style-name="AsianOwner"/>
                <table:table-cell office:value-type="float" office:value="133.575"
                                  table:style-name="GroupOwner" table:formula="of:=[.A1]/10"/>
                <table:table-cell office:value-type="string" table:style-name="PlainOwner"><text:p>Text</text:p></table:table-cell>
              </table:table-row>
              <table:table-row table:default-cell-style-name="PlainOwner">
                <table:table-cell office:value-type="float" office:value="17.25" table:style-name="GroupOwner"/>
              </table:table-row>
            </table:table>
            """);
        MetadataTestPackages.WithMetadata(source, "<meta:generator>LibreOffice/26.8.2.2</meta:generator>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("later edits to the named cell style's number picture", StringComparison.Ordinal));
        Assert.Equal("A1", warning.Cell);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var styles = Read(zip, "xl/styles.xml");
        var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToDictionary(c => (string)c.Attribute("r")!);
        foreach (var (address, value, picture) in new[] { ("A1", "1335.75", "[$-409]#,##0.00"), ("C1", "1458.25", "[$-409]0.00") })
        {
            var format = Format(styles, cells[address]);
            Assert.Equal("0", (string?)format.Attribute("applyFont"));
            Assert.Equal("1", (string?)format.Attribute("applyNumberFormat"));
            var owner = Indexed(styles, "cellStyleXfs", "xf", format, "xfId");
            Assert.Equal((string?)owner.Attribute("fontId"), (string?)format.Attribute("fontId"));
            Assert.Equal((string?)owner.Attribute("numFmtId"), (string?)format.Attribute("numFmtId"));
            Assert.Contains(styles.Descendants(Main + "numFmt"), f => (string?)f.Attribute("numFmtId") == (string?)format.Attribute("numFmtId")
                && (string?)f.Attribute("formatCode") == picture);
            Assert.Equal(value, cells[address].Element(Main + "v")?.Value);
        }
        foreach (var address in new[] { "B1", "D1", "E1", "F1", "G1", "H1", "A2" })
        { Assert.Equal("1", (string?)Format(styles, cells[address]).Attribute("applyFont")); }

        source.Position = 0;
        using var strict = new MemoryStream();
        var strictSink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(source, strict,
            new(UnsupportedContentHandling.Strict), budget, strictSink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(warning.Message, Assert.Single(strictSink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("calc-default.ods", false)]
    [InlineData("calc-odf13.ods", true)]
    public async Task CalcDefaultCellsKeepNativeNormalFontInheritance(string sourceName, bool localFace)
    {
        using var source = new MemoryStream();
        await using (var original = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "producer", sourceName)))
        { await original.CopyToAsync(source); }
        source.Position = 0;
        if (localFace)
        {
            using var modification = new ZipArchive(source, ZipArchiveMode.Update, true);
            var content = Read(modification, "content.xml");
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            const string explicitFace = "ExplicitSameFace";
            Assert.Single(content.Descendants(office + "automatic-styles")).Add(
                new XElement(style + "style", new XAttribute(style + "name", explicitFace),
                    new XAttribute(style + "family", "table-cell"), new XAttribute(style + "parent-style-name", "Default"),
                    new XElement(style + "text-properties", new XAttribute(style + "font-name", "Arial"))));
            var orders = Assert.Single(content.Descendants(table + "table"));
            orders.Elements(table + "table-row").ElementAt(1).Elements(table + "table-cell").ElementAt(2)
                .SetAttributeValue(table + "style-name", explicitFace);
            modification.GetEntry("content.xml")?.Delete();
            await using var target = modification.CreateEntry("content.xml").Open();
            content.Save(target);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Single(sink.Diagnostics, diagnostic => diagnostic.Message.Contains("CharacterCompressionType", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var tableStyles = Read(zip, "xl/styles.xml");
        var sheet = Read(zip, "xl/worksheets/sheet1.xml");
        var cells = sheet.Descendants(Main + "c").ToDictionary(cell => (string)cell.Attribute("r")!);
        foreach (var address in new[] { "A3", "B2", "D2", "D4" })
        {
            var format = Format(tableStyles, cells[address]);
            Assert.Equal("0", (string?)format.Attribute("xfId"));
            Assert.Equal("0", (string?)format.Attribute("applyFont"));
        }
        var c2 = Format(tableStyles, cells["C2"]);
        Assert.Equal(localFace ? "1" : "0", (string?)c2.Attribute("applyFont"));
        Assert.Equal(localFace ? "1" : "0", (string?)c2.Attribute("xfId"));
        Assert.Equal("Arial", (string?)Indexed(tableStyles, "fonts", "font", c2, "fontId").Element(Main + "name")?.Attribute("val"));
        Assert.Equal("1", (string?)Format(tableStyles, cells["A1"]).Attribute("applyFont"));
        Assert.Equal(new[] { "Arial", "Microsoft YaHei" }, cells["A2"].Descendants(Main + "rFont").Select(font => (string?)font.Attribute("val")));
        Assert.Equal("B2*C2", cells["D2"].Element(Main + "f")?.Value);
        Assert.Equal("37.5", cells["D2"].Element(Main + "v")?.Value);
    }

    [Fact]
    public async Task FontAliasesAndAutomaticStylesHaveDocumentLocalScope()
    {
        await WithOutput("""
            <office:font-face-decls><style:font-face style:name="Face" svg:font-family="'Arial'"/></office:font-face-decls>
            <office:styles><style:style style:name="Parent" style:family="table-cell"><style:text-properties style:font-name="Face"/></style:style></office:styles>
            <office:automatic-styles><style:style style:name="Local" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style></office:automatic-styles>
            """, """
            <office:font-face-decls><style:font-face style:name="Face" svg:font-family="'Courier New'"/></office:font-face-decls>
            <office:automatic-styles><style:style style:name="Local" style:family="table-cell" style:parent-style-name="Parent"><style:text-properties style:font-name="Face" fo:font-family="Arial"/></style:style></office:automatic-styles>
            """, """
            <table:table table:name="Scope"><table:table-row><table:table-cell table:style-name="Local" office:value-type="string"><text:p>local</text:p></table:table-cell>
            <table:table-cell table:style-name="Parent" office:value-type="string"><text:p>parent</text:p></table:table-cell></table:table-row></table:table>
            """, zip =>
        {
            var cells = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c").ToArray();
            var styles = Read(zip, "xl/styles.xml");
            var fonts = cells.Select(c => Indexed(styles, "fonts", "font", Format(styles, c), "fontId")).ToArray();
            Assert.Equal(new[] { "Courier New", "Arial" }, fonts.Select(f => f.Element(Main + "name")?.Attribute("val")?.Value));
            Assert.All(fonts, f => Assert.Equal("0", f.Element(Main + "b")?.Attribute("val")?.Value));
        });
    }

    [Fact]
    public async Task PhysicalSizesAndBlankDefaultStylesRemainCompact()
    {
        await WithOutput("", """
            <office:automatic-styles>
            <style:style style:name="Width" style:family="table-column"><style:table-column-properties style:column-width="2.54cm" style:use-optimal-column-width="false"/></style:style>
            <style:style style:name="Height" style:family="table-row"><style:table-row-properties style:row-height="0.5in" style:use-optimal-row-height="false"/></style:style>
            <style:style style:name="Bold" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Sizes"><table:table-column table:style-name="Width" table:default-cell-style-name="Bold" table:number-columns-repeated="16384"/>
            <table:table-row table:style-name="Height" table:default-cell-style-name="Bold"><table:table-cell table:number-columns-repeated="16384"/></table:table-row>
            <table:table-row table:number-rows-repeated="1048575"><table:table-cell table:number-columns-repeated="16384"/></table:table-row></table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var col = Assert.Single(sheet.Descendants(Main + "col"));
            Assert.Equal("1", col.Attribute("min")?.Value);
            Assert.Equal("16384", col.Attribute("max")?.Value);
            Assert.Equal("13.7109375", col.Attribute("width")?.Value);
            Assert.Equal("1", col.Attribute("customWidth")?.Value);
            var row = Assert.Single(sheet.Descendants(Main + "row"));
            Assert.Equal("36", row.Attribute("ht")?.Value);
            Assert.Equal("1", row.Attribute("customHeight")?.Value);
            Assert.Equal("1", row.Attribute("customFormat")?.Value);
            Assert.Empty(sheet.Descendants(Main + "c"));
        });
    }

    [Fact]
    public async Task WideStyledBlankRunKeepsExplicitCellsAndAdjacentValues()
    {
        await WithOutput("", """
            <office:automatic-styles>
            <style:style style:name="Marked" style:family="table-cell"><style:table-cell-properties fo:background-color="#DD9922"/></style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Widths">
              <table:table-row table:number-rows-repeated="96"/>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="7"/>
                <table:table-cell table:number-columns-repeated="720" table:style-name="Marked"/>
                <table:table-cell office:value-type="float" office:value="9"/>
              </table:table-row>
            </table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var row = Assert.Single(sheet.Descendants(Main + "row"));
            Assert.Equal("97", row.Attribute("r")?.Value);
            var cells = row.Elements(Main + "c").ToArray();
            Assert.Equal(722, cells.Length);
            Assert.Equal("A97", cells[0].Attribute("r")?.Value);
            Assert.Equal("7", cells[0].Element(Main + "v")?.Value);
            Assert.Equal("AAT97", cells[^1].Attribute("r")?.Value);
            Assert.Equal("9", cells[^1].Element(Main + "v")?.Value);
            var blanks = cells[1..^1];
            Assert.Equal("B97", blanks[0].Attribute("r")?.Value);
            Assert.Equal("Z97", blanks[24].Attribute("r")?.Value);
            Assert.Equal("AA97", blanks[25].Attribute("r")?.Value);
            Assert.Equal("ZZ97", blanks[700].Attribute("r")?.Value);
            Assert.Equal("AAA97", blanks[701].Attribute("r")?.Value);
            Assert.Equal("AAS97", blanks[^1].Attribute("r")?.Value);
            var style = Assert.IsType<XAttribute>(blanks[0].Attribute("s")).Value;
            Assert.NotEqual(cells[0].Attribute("s")?.Value, style);
            Assert.All(blanks, cell =>
            {
                Assert.Equal(style, cell.Attribute("s")?.Value);
                Assert.Empty(cell.Elements());
            });
        });
    }

    [Fact]
    public async Task RepeatedFixedRowsKeepTheirExplicitNativeHeights()
    {
        await WithOutput("", """
            <office:automatic-styles>
            <style:style style:name="Fixed" style:family="table-row"><style:table-row-properties style:row-height="18.25pt" style:use-optimal-row-height="false"/></style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Sizes">
              <table:table-row table:style-name="Fixed" table:number-rows-repeated="160"><table:table-cell/></table:table-row>
              <table:table-row table:style-name="Fixed"><table:table-cell office:value-type="float" office:value="7"/></table:table-row>
              <table:table-row table:style-name="Fixed" table:visibility="collapse"><table:table-cell/></table:table-row>
            </table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var rows = sheet.Descendants(Main + "row").ToArray();
            Assert.Equal(162, rows.Length);
            for (var index = 0; index < rows.Length; index++)
            {
                Assert.Equal((index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), rows[index].Attribute("r")?.Value);
                Assert.Equal("18.25", rows[index].Attribute("ht")?.Value);
                Assert.Equal("1", rows[index].Attribute("customHeight")?.Value);
            }
            Assert.Equal("7", Assert.Single(rows[160].Descendants(Main + "v")).Value);
            Assert.Equal("1", rows[^1].Attribute("hidden")?.Value);
            Assert.Null(sheet.Root?.Element(Main + "sheetFormatPr")?.Attribute("defaultRowHeight"));
        });
    }

    [Fact]
    public async Task DefaultPhysicalSizesDoNotExpandEmptyRows()
    {
        await WithOutput("""
            <office:styles>
            <style:default-style style:family="table-row"><style:table-row-properties style:row-height="18pt"/></style:default-style>
            <style:default-style style:family="table-column"><style:table-column-properties style:column-width="72pt"/></style:default-style>
            </office:styles>
            """, "", """
            <table:table table:name="Defaults"><table:table-column table:number-columns-repeated="16384"/>
            <table:table-row><table:table-cell office:value-type="float" office:value="1"/></table:table-row>
            <table:table-row table:number-rows-repeated="1048575"><table:table-cell table:number-columns-repeated="16384"/></table:table-row></table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var format = Assert.Single(sheet.Descendants(Main + "sheetFormatPr"));
            Assert.Equal("18", format.Attribute("defaultRowHeight")?.Value);
            Assert.Equal("13.7109375", format.Attribute("defaultColWidth")?.Value);
            var row = Assert.Single(sheet.Descendants(Main + "row"));
            Assert.Equal("1", row.Attribute("r")?.Value);
            Assert.Equal("18", row.Attribute("ht")?.Value);
            Assert.Equal("1", row.Attribute("customHeight")?.Value);
            Assert.Empty(sheet.Descendants(Main + "col"));
            Assert.Single(Read(zip, "xl/workbook.xml").Descendants(Main + "workbookView"));
            Assert.Equal("0", Assert.Single(sheet.Descendants(Main + "sheetView")).Attribute("workbookViewId")?.Value);
        });
    }

    [Fact]
    public async Task ColumnWidthInheritancePreservesPageBreaksCellStylesAndVisibility()
    {
        await WithOutput("""
            <office:styles>
            <style:default-style style:family="table-column"><style:table-column-properties style:column-width="72pt"/></style:default-style>
            <style:style style:name="Break" style:family="table-column"><style:table-column-properties fo:break-after="page"/></style:style>
            <style:style style:name="FromBreak" style:family="table-column" style:parent-style-name="Break"/>
            <style:style style:name="SameWidth" style:family="table-column"><style:table-column-properties style:column-width="72pt"/></style:style>
            <style:style style:name="FromWidth" style:family="table-column" style:parent-style-name="SameWidth"/>
            <style:style style:name="Bold" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style>
            </office:styles>
            """, "", """
            <table:table table:name="Widths">
              <table:table-column table:style-name="Break"/>
              <table:table-column table:style-name="FromBreak" table:default-cell-style-name="Bold"/>
              <table:table-column table:style-name="SameWidth"/>
              <table:table-column table:style-name="FromWidth"/>
              <table:table-column table:default-cell-style-name="Bold" table:visibility="collapse"/>
              <table:table-column table:style-name="FromWidth" table:visibility="collapse"/>
              <table:table-column/>
              <table:table-row><table:table-cell/></table:table-row>
            </table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            var width = Assert.Single(sheet.Descendants(Main + "sheetFormatPr")).Attribute("defaultColWidth")?.Value;
            Assert.Equal("13.7109375", width);
            var columns = sheet.Descendants(Main + "col").ToArray();
            Assert.Equal(new[] { "2", "3", "5", "6" }, columns.Select(col => col.Attribute("min")?.Value));
            Assert.Equal(new[] { "2", "4", "5", "6" }, columns.Select(col => col.Attribute("max")?.Value));
            Assert.Equal(new[] { width, width, "0", width }, columns.Select(col => col.Attribute("width")?.Value));
            Assert.Equal(new[] { null, "1", "1", "1" }, columns.Select(col => col.Attribute("customWidth")?.Value));
            Assert.Equal(new[] { null, null, "1", "1" }, columns.Select(col => col.Attribute("hidden")?.Value));
            var style = columns[0].Attribute("style");
            Assert.NotNull(style);
            Assert.Equal(style.Value, columns[2].Attribute("style")?.Value);
            Assert.Equal(new[] { "1", "2" }, Assert.Single(sheet.Descendants(Main + "colBreaks")).Elements(Main + "brk").Select(brk => brk.Attribute("id")?.Value));
        });
    }

    [Theory]
    [InlineData("Arial", 10, "9.140625")]
    [InlineData("Aptos", 11, "9")]
    [InlineData("Arial", 12, "8.88671875")]
    [InlineData("Courier New", 20, "9.140625")]
    public async Task StyledColumnsWithImplicitWidthsOpenWithAnEditableWidth(string font, int size, string expected)
    {
        await WithOutput($"""
            <office:styles>
            <style:default-style style:family="table-cell"><style:text-properties fo:font-family="{font}" fo:font-size="{size}pt"/></style:default-style>
            <style:style style:name="Bold" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style>
            </office:styles>
            """, "", """
            <table:table table:name="Widths">
              <table:table-column/>
              <table:table-column table:default-cell-style-name="Bold" table:number-columns-repeated="16000"/>
              <table:table-row><table:table-cell/></table:table-row>
            </table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            Assert.Empty(sheet.Descendants(Main + "sheetFormatPr"));
            var column = Assert.Single(sheet.Descendants(Main + "col"));
            Assert.Equal("2", column.Attribute("min")?.Value);
            Assert.Equal("16001", column.Attribute("max")?.Value);
            Assert.Equal(expected, column.Attribute("width")?.Value);
            Assert.NotNull(column.Attribute("style"));
            Assert.Null(column.Attribute("customWidth"));
        });
    }

    [Theory]
    [InlineData("Arial", 12, "10.6640625")]
    [InlineData("Aptos", 11, "12")]
    [InlineData("Calibri", 11, "13.7109375")]
    [InlineData("Times New Roman", 11, "13.7109375")]
    [InlineData("Verdana", 10, "12")]
    public async Task FixedColumnWidthsUseTheDefaultCellFont(string font, int size, string expected)
    {
        await WithOutput($"""
            <office:styles>
            <style:default-style style:family="table-cell"><style:text-properties fo:font-family="{font}" fo:font-size="{size}pt"/></style:default-style>
            <style:default-style style:family="table-column"><style:table-column-properties style:column-width="72pt"/></style:default-style>
            <style:style style:name="Normal" style:family="table-cell"><style:text-properties fo:font-family="Courier New"/></style:style>
            <style:style style:name="Width" style:family="table-column"><style:table-column-properties style:column-width="72pt"/></style:style>
            </office:styles>
            """, "", """
            <table:table table:name="Widths"><table:table-column table:style-name="Width"/>
            <table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            Assert.Equal(expected, Assert.Single(sheet.Descendants(Main + "sheetFormatPr")).Attribute("defaultColWidth")?.Value);
            Assert.Equal(expected, Assert.Single(sheet.Descendants(Main + "col")).Attribute("width")?.Value);
        });
    }

    [Theory]
    [InlineData("Arial", 10, "1338.75pt")]
    [InlineData("Aptos", 11, "21.25in")]
    [InlineData("Arial", 12, "143.4375pc")]
    public async Task DefaultAndInheritedColumnWidthsReachTheNativeLimit(string font, int size, string length)
    {
        await WithOutput($"""
            <office:styles>
            <style:default-style style:family="table-cell"><style:text-properties fo:font-family="{font}" fo:font-size="{size}pt"/></style:default-style>
            <style:default-style style:family="table-column"><style:table-column-properties style:column-width="{length}"/></style:default-style>
            <style:style style:name="Wide" style:family="table-column"><style:table-column-properties style:column-width="{length}"/></style:style>
            <style:style style:name="Inherited" style:family="table-column" style:parent-style-name="Wide"/>
            </office:styles>
            """, "", """
            <table:table table:name="Widths"><table:table-column table:style-name="Inherited"/>
            <table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>
            """, zip =>
        {
            var sheet = Read(zip, "xl/worksheets/sheet1.xml");
            Assert.Equal("255", Assert.Single(sheet.Descendants(Main + "sheetFormatPr")).Attribute("defaultColWidth")?.Value);
            Assert.Equal("255", Assert.Single(sheet.Descendants(Main + "col")).Attribute("width")?.Value);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WidthAboveTheFontBoundFailsBeforeQuantizationUnderBothPolicies(bool defaultWidth)
    {
        var tag = defaultWidth ? "default-style" : "style";
        var name = defaultWidth ? "" : " style:name=\"Wide\"";
        var definitions = $"""
            <office:styles>
            <style:default-style style:family="table-cell"><style:text-properties fo:font-family="Aptos" fo:font-size="11pt"/></style:default-style>
            <style:{tag}{name} style:family="table-column"><style:table-column-properties style:column-width="1530.001pt"/></style:{tag}>
            </office:styles>
            """;
        var column = defaultWidth ? "<table:table-column/>" : "<table:table-column table:style-name=\"Wide\"/>";
        var table = $"<table:table table:name=\"Widths\">{column}<table:table-row><table:table-cell/></table:table-row></table:table>";
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package(definitions, "", table);
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
            var diagnostic = Assert.Single(sink.Diagnostics);
            Assert.Equal(ConversionDiagnosticCode.FormatLimit, diagnostic.Code);
            Assert.Equal("Widths", diagnostic.Sheet);
            Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task UnknownColumnWidthMetricsRequireLossPermissionOncePerAffectedSheet()
    {
        const string definitions = """
            <office:styles>
            <style:default-style style:family="table-cell"><style:text-properties fo:font-family="Courier New"/></style:default-style>
            <style:style style:name="Bold" style:family="table-cell"><style:text-properties fo:font-weight="bold"/></style:style>
            <style:style style:name="Narrow" style:family="table-column"><style:table-column-properties style:column-width="36pt"/></style:style>
            <style:style style:name="Wide" style:family="table-column"><style:table-column-properties style:column-width="72pt"/></style:style>
            </office:styles>
            """;
        const string tables = """
            <table:table table:name="First">
              <table:table-column table:default-cell-style-name="Bold"/>
              <table:table-column table:style-name="Narrow"/><table:table-column table:style-name="Wide"/>
            </table:table>
            <table:table table:name="Unchanged"><table:table-column/></table:table>
            <table:table table:name="Last"><table:table-column table:style-name="Wide"/></table:table>
            """;
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var strict = Package(definitions, "", tables);
        using var discarded = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(strict, discarded, budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);

        using var lossy = Package(definitions, "", tables);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(new[] { "First", "Last" }, sink.Diagnostics.Select(d => d.Sheet));
        Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(new[] { "9.140625", "6.85546875", "13.7109375" },
            Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "col").Select(c => c.Attribute("width")?.Value));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InheritedRowHeightUsesPairedViewsOnlyForFixedSizing(bool optimal)
    {
        await WithOutput("""
            <office:styles>
            <style:style style:name="Parent" style:family="table-row"><style:table-row-properties style:row-height="23pt" style:use-optimal-row-height="true"/></style:style>
            </office:styles>
            """, $$"""
            <office:automatic-styles>
            <style:style style:name="Child" style:family="table-row" style:parent-style-name="Parent"><style:table-row-properties style:use-optimal-row-height="{{(optimal ? "true" : "false")}}"/></style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Front"><table:table-row><table:table-cell office:value-type="float" office:value="1"/></table:table-row></table:table>
            <table:table table:name="Rows"><table:table-row table:style-name="Child"><table:table-cell office:value-type="float" office:value="2"/></table:table-row></table:table>
            """, zip =>
        {
            var book = Read(zip, "xl/workbook.xml");
            var first = Read(zip, "xl/worksheets/sheet1.xml");
            var second = Read(zip, "xl/worksheets/sheet2.xml");
            var row = Assert.Single(second.Descendants(Main + "row"));
            Assert.Equal("23", row.Attribute("ht")?.Value);
            Assert.Equal(optimal ? "0" : "1", row.Attribute("customHeight")?.Value);
            if (optimal)
            {
                Assert.Empty(book.Descendants(Main + "workbookView"));
                Assert.Empty(first.Descendants(Main + "sheetView"));
                Assert.Empty(second.Descendants(Main + "sheetView"));
                return;
            }
            Assert.Equal("0", Assert.Single(book.Descendants(Main + "workbookView")).Attribute("activeTab")?.Value);
            var firstView = Assert.Single(first.Descendants(Main + "sheetView"));
            var secondView = Assert.Single(second.Descendants(Main + "sheetView"));
            Assert.Equal("0", firstView.Attribute("workbookViewId")?.Value);
            Assert.Equal("0", secondView.Attribute("workbookViewId")?.Value);
            Assert.Equal("1", firstView.Attribute("tabSelected")?.Value);
            Assert.Equal("0", secondView.Attribute("tabSelected")?.Value);
        });
    }

    [Theory]
    [InlineData("style:text-underline-type=\"double\" style:text-underline-style=\"none\"")]
    [InlineData("style:text-underline-style=\"none\" style:text-underline-type=\"double\"")]
    public async Task UnderlineNoneOverridesTheLineTypeRegardlessOfAttributeOrder(string properties)
    {
        await WithOutput("", "<office:automatic-styles><style:style style:name=\"Reset\" style:family=\"text\"><style:text-properties " + properties
            + "/></style:style></office:automatic-styles>",
            "<table:table table:name=\"Order\"><table:table-row><table:table-cell office:value-type=\"string\"><text:p><text:span text:style-name=\"Reset\">plain</text:span></text:p></table:table-cell></table:table-row></table:table>", zip =>
        {
            var runs = Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "r").ToArray();
            Assert.Equal("none", Assert.Single(runs).Element(Main + "rPr")?.Element(Main + "u")?.Attribute("val")?.Value);
        });
    }

    [Fact]
    public async Task UnderlineLineAndTypeInheritIndependentlyAcrossCellAndNestedSpans()
    {
        await WithOutput("", """
            <office:automatic-styles>
            <style:style style:name="Cell" style:family="table-cell"><style:text-properties style:text-underline-style="none" style:text-underline-type="double"/></style:style>
            <style:style style:name="Show" style:family="text"><style:text-properties style:text-underline-style="solid"/></style:style>
            <style:style style:name="Hide" style:family="text"><style:text-properties style:text-underline-style="none"/></style:style>
            </office:automatic-styles>
            """, """
            <table:table table:name="Underline"><table:table-row><table:table-cell table:style-name="Cell" office:value-type="string"><text:p><text:span text:style-name="Show">a<text:span text:style-name="Hide">b</text:span>c</text:span>d</text:p></table:table-cell></table:table-row></table:table>
            """, zip => Assert.Equal(new[] { "double", "none", "double", "none" },
                Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "rPr").Select(r => r.Element(Main + "u")?.Attribute("val")?.Value)));
    }

    [Theory]
    [InlineData("0.75pt solid #123456")]
    [InlineData("solid #123456 0.75pt")]
    [InlineData("#123456 0.75pt solid")]
    [InlineData("0.255mm solid #123456")]
    [InlineData("0.274999mm solid #123456")]
    [InlineData("solid #123456 0.74pt")]
    [InlineData("0.7751pt solid #123456")]
    [InlineData("#123456 0.77952755pt solid")]
    [InlineData("0.01082677in solid #123456")]
    public async Task BorderShorthandComponentsAreIndependentOfOrder(string border)
    {
        await WithOutput("", "<office:automatic-styles><style:style style:name=\"Border\" style:family=\"table-cell\"><style:table-cell-properties fo:border=\""
            + border + "\"/></style:style></office:automatic-styles>",
            "<table:table table:name=\"Border\"><table:table-row><table:table-cell table:style-name=\"Border\"/></table:table-row></table:table>", zip =>
        {
            var cell = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c"));
            var styles = Read(zip, "xl/styles.xml");
            var result = Indexed(styles, "borders", "border", Format(styles, cell), "borderId");
            Assert.All(new[] { "left", "right", "top", "bottom" }, side =>
            {
                Assert.Equal("thin", result.Element(Main + side)?.Attribute("style")?.Value);
                Assert.Equal("FF123456", result.Element(Main + side)?.Element(Main + "color")?.Attribute("rgb")?.Value);
            });
        });
    }

    [Theory]
    [InlineData("fo:border-top", "0.254999mm solid", "top", "thin")]
    [InlineData("fo:border-top", "0.275mm solid", "top", "medium")]
    [InlineData("fo:border-top", "0.77952756pt solid", "top", "medium")]
    [InlineData("fo:border-top", "0.78pt solid", "top", "medium")]
    [InlineData("fo:border-top", "0.76pt dashed", "top", "mediumDashed")]
    [InlineData("style:diagonal-tl-br", "0.76pt solid", "diagonal", "medium")]
    public async Task ThinSolidEdgeProfileRetainsOtherBorderDiagnostics(string property, string widthAndLine, string side, string nativeStyle)
    {
        var automatic = "<office:automatic-styles><style:style style:name=\"Border\" style:family=\"table-cell\"><style:table-cell-properties "
            + property + "=\"" + widthAndLine + " #123456\"/></style:style></office:automatic-styles>";
        const string tables = "<table:table table:name=\"Border\"><table:table-row><table:table-cell table:style-name=\"Border\"/></table:table-row></table:table>";
        using var input = Package("", automatic, tables);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var strictOutput = new MemoryStream();
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, strictOutput, budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);

        input.Position = 0;
        using var output = new MemoryStream();
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        var warning = Assert.Single(lossy.Diagnostics);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal("The border width is quantized to an XLSX thin, medium or thick line.", warning.Message);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c"));
        var styles = Read(zip, "xl/styles.xml");
        var border = Indexed(styles, "borders", "border", Format(styles, cell), "borderId");
        Assert.Equal(nativeStyle, border.Element(Main + side)?.Attribute("style")?.Value);
    }

    [Fact]
    public async Task NamedStyleGalleryIsPreservedWhenAnAutomaticStyleShadowsItsName()
    {
        await WithOutput("""
            <office:styles><style:style style:name="Same" style:display-name="Named_x0041_&#13;Style" style:family="table-cell">
            <style:text-properties fo:font-weight="bold"/></style:style></office:styles>
            """, """
            <office:automatic-styles><style:style style:name="Same" style:family="table-cell"><style:text-properties fo:font-style="italic"/></style:style></office:automatic-styles>
            """, """
            <table:table table:name="Scope"><table:table-row><table:table-cell table:style-name="Same" office:value-type="float" office:value="3"/></table:table-row></table:table>
            """, zip =>
        {
            var styles = Read(zip, "xl/styles.xml");
            var named = styles.Descendants(Main + "cellStyle").Single(s => s.Attribute("builtinId") is null);
            Assert.Equal("Named_x0041_\rStyle", XmlConvert.DecodeName(named.Attribute("name")?.Value));
            var namedFormat = styles.Descendants(Main + "cellStyleXfs").Single().Elements().ElementAt((int?)named.Attribute("xfId") ?? 0);
            var namedFont = Indexed(styles, "fonts", "font", namedFormat, "fontId");
            Assert.Equal("1", namedFont.Element(Main + "b")?.Attribute("val")?.Value);
            var cell = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c"));
            var font = Indexed(styles, "fonts", "font", Format(styles, cell), "fontId");
            Assert.Equal("0", font.Element(Main + "b")?.Attribute("val")?.Value);
            Assert.Equal("1", font.Element(Main + "i")?.Attribute("val")?.Value);
        });
    }

    [Fact]
    public async Task InlineRichTextLossIsDetectedByIndependentExpectations()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures");
        using var input = File.OpenRead(Path.Combine(root, "input", "whitespace.ods"));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-rich-control-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Assert.Empty(ContentExpectations.Check(path, Path.Combine(root, "expectations.json"), "whitespace"));
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidDataException();
                XDocument document;
                using (var stream = entry.Open()) { document = XDocument.Load(stream); }
                foreach (var bold in document.Descendants(Main + "rPr").Elements(Main + "b")) { bold.SetAttributeValue("val", "0"); }
                entry.Delete();
                using var write = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
                document.Save(write);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Equal(new[] { "B1: rich bold run differs." }, ContentExpectations.Check(path, Path.Combine(root, "expectations.json"), "whitespace"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task RichScalarDisplayFormattingIsDiagnosedWithoutChangingTheCachedNumber()
    {
        const string definitions = "<office:automatic-styles><style:style style:name=\"Bold\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style></office:automatic-styles>";
        const string table = "<table:table table:name=\"Scalar\"><table:table-row><table:table-cell office:value-type=\"float\" office:value=\"42\"><text:p><text:span text:style-name=\"Bold\">42</text:span></text:p></table:table-cell></table:table-row></table:table>";
        using var input = Package("", definitions, table);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0;
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var cell = Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "c"));
        Assert.Equal("n", cell.Attribute("t")?.Value);
        Assert.Equal("42", cell.Element(Main + "v")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("<office:styles><style:style style:name=\"A\" style:family=\"table-cell\" style:parent-style-name=\"B\"/></office:styles>")]
    [InlineData("<office:styles><style:style style:name=\"A\" style:family=\"table-cell\" style:parent-style-name=\"A\"/></office:styles>")]
    [InlineData("<office:styles><style:style style:name=\"A\" style:family=\"table-cell\" style:parent-style-name=\"B\"/><style:style style:name=\"B\" style:family=\"table-cell\" style:parent-style-name=\"A\"/></office:styles>")]
    [InlineData("<office:styles><style:style style:name=\"A\" style:family=\"table-cell\"/><style:style style:name=\"A\" style:family=\"table-cell\"/></office:styles>")]
    public async Task InvalidStyleGraphsFailInBothPolicies(string definitions)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Package(definitions, "", "<table:table table:name=\"Invalid\"/>");
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, new MemoryStream(), new(policy), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("<style:table-cell-properties fo:padding=\"2pt\"/>")]
    [InlineData("<style:table-cell-properties fo:border=\"solid\"/>")]
    [InlineData("<style:table-cell-properties fo:border=\"2pt solid #000000\"/>")]
    [InlineData("<style:table-cell-properties style:rotation-angle=\"180\"/>")]
    [InlineData("<style:text-properties fo:font-size=\"120%\"/>")]
    public async Task UnmappedPropertiesRemainStrictErrorsAndExplicitLossyWarnings(string properties)
    {
        var definitions = "<office:automatic-styles><style:style style:name=\"S\" style:family=\"table-cell\">" + properties + "</style:style></office:automatic-styles>";
        const string table = "<table:table table:name=\"Loss\"><table:table-row><table:table-cell table:style-name=\"S\" office:value-type=\"string\"><text:p>value</text:p></table:table-cell></table:table-row></table:table>";
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var strict = Package("", definitions, table);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(strict, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        using var lossy = Package("", definitions, table);
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics);
        Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("value", Assert.Single(Read(zip, "xl/worksheets/sheet1.xml").Descendants(Main + "t")).Value);
        Assert.Equal(0, budget.Current);
    }

    internal static MemoryStream Package(string stylesDocument, string contentStyles, string tables)
    {
        const string media = "application/vnd.oasis.opendocument.spreadsheet";
        XNamespace manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
        var declarations = new XElement(manifest + "manifest", new XAttribute(manifest + "version", "1.3"),
            Entry("/", media), Entry("content.xml", "text/xml"));
        if (stylesDocument.Length != 0) { declarations.Add(Entry("styles.xml", "text/xml")); }
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Write("mimetype", media, CompressionLevel.NoCompression);
            Write("content.xml", "<office:document-content " + Namespaces + " office:version=\"1.3\">" + contentStyles
                + "<office:body><office:spreadsheet>" + tables + "</office:spreadsheet></office:body></office:document-content>", CompressionLevel.Optimal);
            if (stylesDocument.Length != 0)
            {
                Write("styles.xml", "<office:document-styles " + Namespaces + " office:version=\"1.3\">" + stylesDocument + "</office:document-styles>", CompressionLevel.Optimal);
            }
            Write("META-INF/manifest.xml", declarations.ToString(), CompressionLevel.Optimal);

            void Write(string name, string value, CompressionLevel compression)
            {
                var entry = zip.CreateEntry(name, compression);
                entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes(value));
            }
        }
        output.Position = 0;
        return output;

        XElement Entry(string path, string type) => new(manifest + "file-entry", new XAttribute(manifest + "full-path", path), new XAttribute(manifest + "media-type", type));
    }

    private static XDocument Read(ZipArchive zip, string path) => SpreadsheetConversionTests.ReadXml(zip, path);
    private static XElement Format(XDocument styles, XElement cell) => styles.Descendants(Main + "cellXfs").Single().Elements().ElementAt((int?)cell.Attribute("s") ?? 0);
    private static XElement Indexed(XDocument styles, string table, string item, XElement format, string attribute)
        => styles.Descendants(Main + table).Single().Elements(Main + item).ElementAt((int?)format.Attribute(attribute) ?? 0);

    private static async Task WithOutput(string definitions, string automatic, string tables, Action<ZipArchive> verify)
    {
        using var input = Package(definitions, automatic, tables);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None);
        Assert.Empty(sink.Diagnostics);
        Assert.Equal(0, budget.Current);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, true)) { verify(zip); }
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-styles-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Assert.Empty(TargetValidation.Validate(path));
        }
        finally { File.Delete(path); }
    }
}
