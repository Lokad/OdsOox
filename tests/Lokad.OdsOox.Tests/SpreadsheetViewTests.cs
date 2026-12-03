using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetViewTests
{
    internal static readonly XNamespace S = SpreadsheetPrintTests.S;
    internal static string Item(string key, string type, string value) => "<c:config-item c:name=\"" + key + "\" c:type=\"" + type + "\">" + value + "</c:config-item>";
    internal static string Settings(string entries) => "<o:document-settings xmlns:o=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:c=\"urn:oasis:names:tc:opendocument:xmlns:config:1.0\" xmlns:v=\"http://openoffice.org/2004/office\" o:version=\"1.3\"><o:settings><c:config-item-set c:name=\"v:view-settings\"><c:config-item-map-indexed c:name=\"Views\">" + entries + "</c:config-item-map-indexed></c:config-item-set></o:settings></o:document-settings>";
    internal static string View(string global, string properties) => "<c:config-item-map-entry>" + global + "<c:config-item-map-named c:name=\"Tables\"><c:config-item-map-entry c:name=\"Grid\">" + properties + "</c:config-item-map-entry></c:config-item-map-named></c:config-item-map-entry>";
    internal static MemoryStream Input(string settings, int rows)
        => Input(settings, rows, "");
    internal static MemoryStream Input(string settings, int rows, string styles)
    {
        var output = SpreadsheetStyleTests.Package(styles, "", "<table:table table:name=\"Grid\"><table:table-column/>"
            + string.Concat(Enumerable.Repeat("<table:table-row><table:table-cell office:value-type=\"string\"><text:p>data</text:p></table:table-cell></table:table-row>", rows)) + "</table:table>");
        return WithSettings(output, settings);
    }
    internal static MemoryStream WithSettings(MemoryStream output, string settings)
    {
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            using (var stream = zip.CreateEntry("settings.xml").Open()) { stream.Write(Encoding.UTF8.GetBytes(settings)); }
            var manifest = SpreadsheetConversionTests.ReadXml(zip, "META-INF/manifest.xml"); XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            manifest.Root?.Add(new XElement(m + "file-entry", new XAttribute(m + "full-path", "settings.xml"), new XAttribute(m + "media-type", "text/xml")));
            zip.GetEntry("META-INF/manifest.xml")?.Delete(); using var write = zip.CreateEntry("META-INF/manifest.xml").Open(); manifest.Save(write);
        }
        output.Position = 0; return output;
    }

    [Theory]
    [InlineData(2, 0, 0, 0, "2", null, "C1", "topRight")]
    [InlineData(0, 3, 0, 0, null, "3", "A4", "bottomLeft")]
    [InlineData(2, 3, 0, 0, "2", "3", "C4", "bottomRight")]
    [InlineData(4, 5, 1, 2, "3", "3", "E6", "bottomRight")]
    public async Task FrozenBoundariesAreRelativeToTheVisibleOrigin(int x, int y, int left, int top, string? columns, string? rows, string origin, string active)
    {
        var properties = Item("HorizontalSplitMode", "short", x == 0 ? "0" : "2") + Item("VerticalSplitMode", "short", y == 0 ? "0" : "2")
            + Item("HorizontalSplitPosition", "int", x.ToString()) + Item("VerticalSplitPosition", "int", y.ToString())
            + Item("PositionLeft", "int", left.ToString()) + Item("PositionTop", "int", top.ToString()) + Item("ActiveSplitRange", "short", "3");
        using var input = Input(Settings(View("", properties)), 1); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var view = Read(zip).Descendants(S + "sheetView").Single(); var pane = view.Element(S + "pane");
        Assert.Equal(columns, (string?)pane?.Attribute("xSplit")); Assert.Equal(rows, (string?)pane?.Attribute("ySplit")); Assert.Equal(origin, (string?)pane?.Attribute("topLeftCell"));
        Assert.Equal("frozen", (string?)pane?.Attribute("state")); Assert.Equal(active, (string?)pane?.Attribute("activePane")); Assert.Equal("data", Read(zip).Descendants(S + "t").Single().Value);
    }

    [Theory]
    [InlineData("1", "0", "3", "4120", null, "C9", "topRight", "C9,K19")]
    [InlineData("0", "1", "2", null, "2616", "C4", "bottomLeft", "C4,K19")]
    [InlineData("1", "1", "1", "4120", "2616", "C4", "topRight", "C4,K19,C9,F9")]
    public async Task MovableTwipPanesPreserveAbsoluteDistanceAndIndependentOrigins(string x, string y, string active, string? columns,
        string? rows, string origin, string activePane, string selectionCells)
    {
        var properties = Item("HorizontalSplitMode", "short", x) + Item("VerticalSplitMode", "short", y) + Item("ActiveSplitRange", "short", active)
            + Item("HorizontalSplitPosition", "int", "343") + Item("VerticalSplitPosition", "int", "218")
            + Item("HorizontalSplitPositionTwips", "int", "4120") + Item("VerticalSplitPositionTwips", "int", "2616")
            + Item("PositionLeft", "int", "2") + Item("PositionRight", "int", "5") + Item("PositionTop", "int", "3") + Item("PositionBottom", "int", "8")
            + Item("CursorPositionX", "int", "10") + Item("CursorPositionY", "int", "18");
        using var input = Input(Settings(View("", properties)), 1); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var view = Read(zip).Descendants(S + "sheetView").Single();
        var pane = Assert.Single(view.Elements(S + "pane"));
        Assert.Equal(origin, (string?)view.Attribute("topLeftCell"));
        Assert.Equal(columns, (string?)pane.Attribute("xSplit")); Assert.Equal(rows, (string?)pane.Attribute("ySplit"));
        Assert.Equal("split", (string?)pane.Attribute("state")); Assert.Equal(activePane, (string?)pane.Attribute("activePane"));
        Assert.Equal(x == "1" ? "F9" : "C9", (string?)pane.Attribute("topLeftCell"));
        Assert.Equal(selectionCells.Split(','), view.Elements(S + "selection").Select(s => (string?)s.Attribute("activeCell")));
    }

    [Theory]
    [InlineData("1", null, false)]
    [InlineData("1", "0", false)]
    [InlineData("2", "3", false)]
    [InlineData("1", "2616", true)]
    public async Task MovableTwipsDoNotAdmitUnqualifiedCompanionPanes(string rowMode, string? rowTwips, bool preview)
    {
        var properties = Item("HorizontalSplitMode", "short", "1") + Item("HorizontalSplitPositionTwips", "int", "4120")
            + Item("VerticalSplitMode", "short", rowMode) + Item("VerticalSplitPosition", "int", rowMode == "2" ? "3" : "218");
        if (rowTwips is not null) { properties += Item("VerticalSplitPositionTwips", "int", rowTwips); }
        var view = preview ? Item("ShowPageBreakPreview", "boolean", "true") + Item("PageViewZoomValue", "int", "85") : "";
        using var input = Input(Settings(View(view, properties)), 1);
        await Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task MovableTwipPanesPreserveWorksheetLocalPageBreakPreviewZoom()
    {
        var global = Item("ShowPageBreakPreview", "boolean", "true") + Item("PageViewZoomValue", "int", "70");
        var local = Item("PageViewZoomValue", "int", "85") + Item("HorizontalSplitMode", "short", "1") + Item("VerticalSplitMode", "short", "1")
            + Item("HorizontalSplitPositionTwips", "int", "4120") + Item("VerticalSplitPositionTwips", "int", "2616");
        using var input = Input(Settings(View(global, local)), 1); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var view = Read(zip).Descendants(S + "sheetView").Single();
        Assert.Equal("pageBreakPreview", (string?)view.Attribute("view"));
        Assert.Equal("85", (string?)view.Attribute("zoomScale")); Assert.Equal("100", (string?)view.Attribute("zoomScaleNormal"));
        var pane = Assert.Single(view.Elements(S + "pane"));
        Assert.Equal("split", (string?)pane.Attribute("state"));
        Assert.Equal("4120", (string?)pane.Attribute("xSplit")); Assert.Equal("2616", (string?)pane.Attribute("ySplit"));
    }

    [Fact]
    public async Task UnsplitScrollingUsesTheBottomLeftSourcePaneAndKeepsTheCellCursor()
    {
        var properties = Item("PositionLeft", "int", "4") + Item("PositionBottom", "int", "5") + Item("PositionTop", "int", "9")
            + Item("CursorPositionX", "int", "6") + Item("CursorPositionY", "int", "7");
        using var input = Input(Settings(View("", properties)), 1); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); var view = Read(zip).Descendants(S + "sheetView").Single();
        Assert.Null(view.Element(S + "pane")); Assert.Equal("E6", (string?)view.Attribute("topLeftCell"));
        Assert.Equal("G8", (string?)view.Element(S + "selection")?.Attribute("activeCell"));
    }

    [Fact]
    public async Task EmptySettingsDoNotChangeTheExistingNativeProfile()
    {
        using var source = Input(Settings(""), 1); using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Empty(Read(zip).Descendants(S + "sheetViews")); Assert.Empty(SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Descendants(S + "bookViews"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewSetNamesResolveQNameWhitespaceAndDefaultNamespace(bool unprefixed)
    {
        var settings = Settings(View("", ""));
        settings = unprefixed ? settings.Replace("c:name=\"v:view-settings\"", "xmlns=\"http://openoffice.org/2004/office\" c:name=\"view-settings\"", StringComparison.Ordinal)
            : settings.Replace("c:name=\"v:view-settings\"", "c:name=\"  v:view-settings  \"", StringComparison.Ordinal);
        using var input = Input(settings, 1); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Single(Read(zip).Descendants(S + "sheetView"));
    }

    [Fact]
    public async Task NewerFrozenPositionFieldsRetainCellCoordinatesAndDiagnoseConflicts()
    {
        var properties = Item("HorizontalSplitMode", "short", "2") + Item("HorizontalSplitPositionTwips", "int", "3");
        using var input = Input(Settings(View("", properties)), 1); using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("3", (string?)Read(zip).Descendants(S + "pane").Single().Attribute("xSplit"));
        using var conflict = Input(Settings(View("", properties + Item("HorizontalSplitPosition", "int", "2"))), 1); await Reject(conflict, ConversionFailure.UnsupportedContent);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ZeroDisplayAndPrintingPoliciesAreCheckedTogether(bool display, bool print)
    {
        var styles = SpreadsheetPrintTests.Definitions(SpreadsheetPrintTests.Letter + " style:print=\"objects charts drawings" + (print ? " zero-values" : "") + "\"");
        using var input = Input(Settings(View(Item("ShowZeroValues", "boolean", display ? "true" : "false"), "")), 1, styles);
        using (var source = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var content = SpreadsheetConversionTests.ReadXml(source, "content.xml"); XNamespace o = "urn:oasis:names:tc:opendocument:xmlns:office:1.0"; XNamespace t = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var cell = content.Descendants(t + "table-cell").Single(); cell.SetAttributeValue(o + "value-type", "float"); cell.SetAttributeValue(o + "value", "0"); cell.Descendants().Single().Value = "0";
            source.GetEntry("content.xml")?.Delete(); using var stream = source.CreateEntry("content.xml").Open(); content.Save(stream);
        }
        input.Position = 0;
        if (display != print) { await Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0; }
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(display == print ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(display != print, sink.Diagnostics.Count != 0); Assert.Equal(0, budget.Current); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(display ? "1" : "0", (string?)Read(zip).Descendants(S + "sheetView").Single().Attribute("showZeros")); Assert.Equal("0", Read(zip).Descendants(S + "v").Single().Value);
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("HorizontalSplitMode", "int", "2", ConversionFailure.InvalidInput)]
    [InlineData("HorizontalSplitMode", "short", "3", ConversionFailure.InvalidInput)]
    [InlineData("HorizontalSplitMode", "short", "-1", ConversionFailure.InvalidInput)]
    [InlineData("ActiveSplitRange", "short", "4", ConversionFailure.InvalidInput)]
    [InlineData("ShowGrid", "boolean", "maybe", ConversionFailure.InvalidInput)]
    [InlineData("CursorPositionX", "int", "16384", ConversionFailure.UnsupportedInput)]
    [InlineData("CursorPositionY", "int", "1048576", ConversionFailure.UnsupportedInput)]
    [InlineData("CursorPositionX", "int", "2147483648", ConversionFailure.InvalidInput)]
    public async Task InvalidViewScalarsAndFormatLimitsAreDistinct(string name, string type, string value, ConversionFailure failure)
    { using var input = Input(Settings(View("", Item(name, type, value))), 1); await Reject(input, failure); }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("missing-sheet")]
    [InlineData("missing-active")]
    [InlineData("frozen-origin")]
    [InlineData("nested-scalar")]
    public async Task MalformedViewStructureAndReferencesFailAndRefund(string mutation)
    {
        var xml = Settings(View("", Item("CursorPositionX", "int", "1")));
        xml = mutation switch
        {
            "duplicate" => Settings(View("", Item("CursorPositionX", "int", "1") + Item("CursorPositionX", "int", "2"))),
            "missing-sheet" => xml.Replace("c:name=\"Grid\"", "c:name=\"Missing\"", StringComparison.Ordinal),
            "missing-active" => Settings(View(Item("ActiveTable", "string", "Missing"), "")),
            "frozen-origin" => Settings(View("", Item("HorizontalSplitMode", "short", "2") + Item("HorizontalSplitPosition", "int", "1") + Item("PositionLeft", "int", "1"))),
            _ => xml.Replace(">1</c:config-item>", "><c:config-item/></c:config-item>", StringComparison.Ordinal)
        };
        using var input = Input(xml, 1); await Reject(input, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("split")]
    [InlineData("zoom")]
    [InlineData("unknown")]
    [InlineData("namespace")]
    public async Task UnmappedViewPoliciesNeedExplicitLossPermission(string policy)
    {
        var xml = Settings(View("", policy switch
        {
            "split" => Item("HorizontalSplitMode", "short", "1") + Item("HorizontalSplitPosition", "int", "100"),
            "zoom" => Item("ZoomValue", "int", "500"),
            _ => Item("UnknownDisplayPolicy", "boolean", "true")
        }));
        if (policy == "namespace") { xml = Settings(View("", "")).Replace("http://openoffice.org/2004/office", "urn:unknown-settings", StringComparison.Ordinal); }
        using var input = Input(xml, 1); await Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal("data", Read(zip).Descendants(S + "t").Single().Value);
        await SpreadsheetFormulaTests.Validate(output);
    }

    [Theory]
    [InlineData("1", "0", "3", "E6")]
    [InlineData("0", "1", "0", "B3")]
    public async Task LossyMovableSplitsRetainTheActivePanesScrollOrigin(string x, string y, string active, string expected)
    {
        var properties = Item("HorizontalSplitMode", "short", x) + Item("VerticalSplitMode", "short", y) + Item("ActiveSplitRange", "short", active)
            + Item("PositionLeft", "int", "1") + Item("PositionRight", "int", "4") + Item("PositionTop", "int", "2") + Item("PositionBottom", "int", "5");
        using var input = Input(Settings(View("", properties)), 1); using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var view = Read(zip).Descendants(S + "sheetView").Single(); Assert.Null(view.Element(S + "pane")); Assert.Equal(expected, (string?)view.Attribute("topLeftCell"));
    }

    internal static XDocument Read(ZipArchive zip) => SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml");
    private static async Task Reject(MemoryStream input, ConversionFailure failure)
    {
        using var budget = new TrackingBudget(8 * 1024 * 1024); using var output = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(failure, error.Failure); Assert.Equal(0, budget.Current); Assert.False(budget.Disposed);
    }
}
