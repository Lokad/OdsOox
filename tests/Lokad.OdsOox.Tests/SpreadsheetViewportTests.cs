using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SpreadsheetViewTests;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetViewportTests
{
    private const string Defaults = "<office:styles><style:default-style style:family=\"table-column\"><style:table-column-properties style:column-width=\"0.5in\"/></style:default-style><style:default-style style:family=\"table-row\"><style:table-row-properties style:row-height=\"0.25in\" style:use-optimal-row-height=\"false\"/></style:default-style></office:styles>";

    [Theory]
    [InlineData(0, 0, 3810, 2540, "A1:C4")]
    [InlineData(1270, 635, 2540, 1270, "B2:C3")]
    [InlineData(2540, 1270, 1270, 635, "C3:C3")]
    [InlineData(10160, 5080, 1270, 635, "I9:I9")]
    public async Task AlignedPhysicalRectanglesRetainTheirCellWindowIncludingBlankTails(int left, int top, int width, int height, string expected)
    {
        using var input = Source(Rect(left, top, width, height)); using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(expected, Range(zip)); Assert.Equal(8, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Count());
        Assert.All(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "t"), t => Assert.Equal("data", t.Value));
    }

    [Fact]
    public async Task PropertyOrderXmlWhitespaceAndSignedAliasesProduceIdenticalBytes()
    {
        using var first = Source(Rect(1270, 635, 2540, 1270));
        using var second = Source(Item("VisibleAreaHeight", "int", " &#x9;+01270 &#xD;") + Item("VisibleAreaWidth", "int", "2540") + Item("VisibleAreaTop", "int", "635") + Item("VisibleAreaLeft", "int", "1270"));
        using var left = await SpreadsheetFormulaTests.Convert(first); using var right = await SpreadsheetFormulaTests.Convert(second);
        Assert.Equal(left.ToArray(), right.ToArray());
    }

    [Theory]
    [InlineData(-3810, 0, 3810, 2540, "A1:C4")]
    [InlineData(-3810, 635, 2540, 1270, "B2:C3")]
    [InlineData(-3810, 1270, 1270, 635, "C3:C3")]
    public async Task RightToLeftRectanglesMirrorOnlyTheHorizontalCoordinateSpace(int left, int top, int width, int height, string expected)
    {
        using var input = Source(Rect(left, top, width, height)); Direction(input);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal(expected, Range(zip));
        var sheet = SpreadsheetPrintTests.Sheet(zip); Assert.Equal("1", (string?)sheet.Descendants(S + "sheetView").Single().Attribute("rightToLeft"));
        Assert.Equal(8, sheet.Descendants(S + "c").Count()); Assert.All(sheet.Descendants(S + "t"), t => Assert.Equal("data", t.Value));
    }

    [Theory]
    [InlineData(1270, 1270)] [InlineData(-635, 1270)] [InlineData(int.MinValue, 1270)]
    public async Task RightToLeftRectanglesOutsideTheSheetDoNotBecomeAnUnrelatedPositiveWindow(int left, int width)
    {
        using var input = Source(Rect(left, 0, width, 635)); Direction(input);
        if (left == int.MinValue) { DeclareBlankNativeSheet(input); }
        await SpreadsheetPrintTests.Reject(input, left == int.MinValue ? ConversionFailure.UnsupportedInput : ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task RightToLeftBlankGeometryReachesTheLastColumnWithoutSignedOverflow()
    {
        using var input = Source(Rect(-16384 * 1270, 0, 1270, 635)); DeclareBlankNativeSheet(input); Direction(input);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal("XFD1:XFD1", Range(zip)); Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "row"));
    }

    [Fact]
    public async Task RightToLeftPartialCropsRetainTheExistingLossPolicyAndSnappedCells()
    {
        using var input = Source(Rect(-1905, 0, 1270, 635)); Direction(input); await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("partial-cell", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal("A1:A1", Range(zip)); Assert.Equal(8, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Count());
    }

    [Theory]
    [InlineData("")]
    [InlineData("<c:config-item c:name=\"VisibleAreaWidth\" c:type=\"int\">1000</c:config-item>")]
    [InlineData("<c:config-item c:name=\"VisibleAreaWidth\" c:type=\"int\">0</c:config-item><c:config-item c:name=\"VisibleAreaHeight\" c:type=\"int\">635</c:config-item>")]
    public async Task MissingOrZeroDimensionsLeaveTheNativeDefaultViewportUnchanged(string properties)
    {
        using var missing = Source(""); using var baseline = await SpreadsheetFormulaTests.Convert(missing);
        using var input = Source(properties); using var output = await SpreadsheetFormulaTests.Convert(input);
        Assert.Equal(baseline.ToArray(), output.ToArray()); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Null(Range(zip));
    }

    [Fact]
    public async Task SourceRowAndColumnGeometryDetermineBoundariesIndependently()
    {
        using var input = Source(Rect(2540, 1270, 2540, 1270));
        Mutate(input, (content, styles) =>
        {
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0"; XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            styles.Root?.Element(O + "styles")?.Add(XElement.Parse("<style:style xmlns:style=\"" + style + "\" style:name=\"Wide\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"1in\"/></style:style>"),
                XElement.Parse("<style:style xmlns:style=\"" + style + "\" style:name=\"Tall\" style:family=\"table-row\"><style:table-row-properties style:row-height=\"0.5in\" style:use-optimal-row-height=\"false\"/></style:style>"));
            content.Descendants(table + "table-column").Single().SetAttributeValue(table + "style-name", "Wide");
            var column = content.Descendants(table + "table-column").Single(); column.SetAttributeValue(table + "number-columns-repeated", "1");
            column.AddAfterSelf(new XElement(table + "table-column", new XAttribute(table + "number-columns-repeated", "15")));
            content.Descendants(table + "table-row").First().SetAttributeValue(table + "style-name", "Tall");
        });
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("B2:C3", Range(zip));
    }

    [Fact]
    public async Task OversizedColumnWidthsFailBeforeViewportProjection()
    {
        using var input = Source(Rect(0, 0, 1270, 635));
        Mutate(input, (_, styles) =>
        {
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            styles.Descendants(style + "table-column-properties").Single().SetAttributeValue(style + "column-width", "100000000000000000000pt");
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, diagnostic.Code);
        Assert.Equal("content.xml", diagnostic.Part);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task HiddenLeadingDimensionsContributeNoPhysicalExtentAndKeepTheirCells()
    {
        using var input = Source(Rect(0, 0, 2540, 1270));
        Mutate(input, (content, _) =>
        {
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            content.Descendants(table + "table-column").Single().SetAttributeValue(table + "visibility", "collapse");
            var column = content.Descendants(table + "table-column").Single(); column.SetAttributeValue(table + "number-columns-repeated", "1");
            column.AddAfterSelf(new XElement(table + "table-column", new XAttribute(table + "number-columns-repeated", "15")));
            content.Descendants(table + "table-row").First().SetAttributeValue(table + "visibility", "collapse");
        });
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        // Either hidden prefix may be included without changing the displayed window.
        Assert.Contains(Range(zip), new[] { "A1:C3", "B1:C3", "A2:C3", "B2:C3" });
        Assert.Equal(8, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Count());
    }

    [Theory]
    [InlineData(100, 100, 1500, 1000, "A1:A2")]
    [InlineData(0, 0, 1, 1, "A1:A1")]
    [InlineData(635, 0, 1270, 635, "A1:A1")]
    public async Task PartialCellCropsRequireLossPermissionBeforeSnapping(int left, int top, int width, int height, string expected)
    {
        using var input = Source(Rect(left, top, width, height)); await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var budget = new TrackingBudget(16 * 1024 * 1024); using var output = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics); Assert.Equal("settings.xml", warning.Part); Assert.Contains("partial-cell", warning.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Equal(expected, Range(zip));
        Assert.Equal(8, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Count());
    }

    [Theory]
    [InlineData("VisibleAreaLeft", "short", "0")]
    [InlineData("VisibleAreaTop", "int", "0.0")]
    [InlineData("VisibleAreaWidth", "int", "2147483648")]
    [InlineData("VisibleAreaHeight", "int", "&#xA0;635")]
    [InlineData("VisibleAreaWidth", "int", "")]
    [InlineData("VisibleAreaWidth", "int", "<c:config-item/>")]
    public async Task ViewportCoordinatesRequireTypedIntegerScalarsUnderBothPolicies(string name, string type, string value)
    { using var input = Source(Item(name, type, value)); await Invalid(input); }

    [Theory]
    [InlineData("VisibleAreaLeft")]
    [InlineData("VisibleAreaTop")]
    [InlineData("VisibleAreaWidth")]
    [InlineData("VisibleAreaHeight")]
    public async Task DuplicateViewportPropertiesAreInvalidEvenWhenEqual(string name)
    { using var input = Source(Item(name, "int", "0") + Item(name, "int", "0")); await Invalid(input); }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnspecifiedSourceGeometryRequiresExplicitLossAndKeepsCellData(bool column)
    {
        using var input = Source(Rect(0, 0, 1270, 635));
        Mutate(input, (_, styles) =>
        {
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            styles.Descendants(style + "default-style").Single(e => (string?)e.Attribute(style + "family") == (column ? "table-column" : "table-row")).Remove();
        });
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("physical geometry", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Null(Range(zip)); Assert.Equal(8, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Count());
    }

    [Fact]
    public async Task RepeatedBlankRowsAndDefaultDimensionsResolveTheFinalNativeCellWithoutMaterializingHistory()
    {
        using var input = Source(Rect(16383 * 1270, 1048575 * 635, 1270, 635));
        DeclareBlankNativeSheet(input);
        using var output = await SpreadsheetFormulaTests.Convert(input); await SpreadsheetFormulaTests.Validate(output); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("XFD1048576:XFD1048576", Range(zip)); Assert.Empty(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "row")); Assert.True(output.Length < 8192);
    }

    [Theory]
    [InlineData(16384 * 1270, 0)]
    [InlineData(0, 1048576 * 635)]
    public async Task RectanglesBeyondTheNativeSheetFailUnderBothPolicies(int left, int top)
    {
        using var input = Source(Rect(left, top, 1270, 635));
        DeclareBlankNativeSheet(input);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Equal("settings.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(-1, 0, 1270, 635)]
    [InlineData(0, -1, 1270, 635)]
    [InlineData(0, 0, -1, 635)]
    public async Task NegativeOrMirroredCoordinatesRequireLossPermissionAndOmitOnlyTheWindow(int left, int top, int width, int height)
    {
        using var input = Source(Rect(left, top, width, height)); await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal("settings.xml", Assert.Single(sink.Diagnostics).Part); Assert.Equal(0, budget.Current); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(Range(zip)); Assert.Equal(8, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Count());
    }

    [Fact]
    public async Task UndeclaredGeometryIsNotInferredFromFamilyDefaults()
    {
        using var input = Source(Rect(16 * 1270, 16 * 635, 1270, 635));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0;
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("physical geometry", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true); Assert.Null(Range(zip)); Assert.Equal(8, SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").Count());
    }

    [Fact]
    public async Task ViewportAdmissionRefusalAndCancellationRefundTheBorrowedRoot()
    {
        using var input = Source(Rect(1270, 635, 2540, 1270));
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), SpreadsheetConversionTests.Convert, 16 * 1024 * 1024);
    }

    private static readonly XNamespace O = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static void Direction(MemoryStream input) => Mutate(input, (content, _) =>
    {
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        var root = content.Root ?? throw new InvalidDataException(); var automatic = root.Element(O + "automatic-styles");
        if (automatic is null) { automatic = new(O + "automatic-styles"); root.AddFirst(automatic); }
        automatic.Add(new XElement(style + "style", new XAttribute(style + "name", "Right"), new XAttribute(style + "family", "table"),
            new XElement(style + "table-properties", new XAttribute(style + "writing-mode", "rl-tb"))));
        content.Descendants(table + "table").Single().SetAttributeValue(table + "style-name", "Right");
    });
    [Fact]
    public async Task HiddenActiveSheetAtEndUsesPreviousVisibleSheetGeometry()
    {
        var active = "<c:config-item-map-entry>" + Item("ActiveTable", "string", "Hidden") + "</c:config-item-map-entry>";
        using var input = Source(Rect(1270, 635, 2540, 1270), active);
        Mutate(input, (content, _) =>
        {
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var root = content.Root ?? throw new InvalidDataException();
            root.AddFirst(new XElement(O + "automatic-styles",
                new XElement(style + "style", new XAttribute(style + "name", "Hidden"), new XAttribute(style + "family", "table"),
                    new XElement(style + "table-properties", new XAttribute(table + "display", false)))));
            content.Descendants(table + "table").Single().AddAfterSelf(new XElement(table + "table",
                new XAttribute(table + "name", "Hidden"), new XAttribute(table + "style-name", "Hidden"),
                new XElement(table + "table-column"), new XElement(table + "table-row", new XElement(table + "table-cell"))));
        });
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("B2:C3", Range(zip));
    }

    private static MemoryStream Source(string properties) => Source(properties, "");

    private static MemoryStream Source(string properties, string views)
    {
        var input = Input(Settings(views).Replace("<c:config-item-map-indexed", properties + "<c:config-item-map-indexed", StringComparison.Ordinal), 8, Defaults);
        Mutate(input, (content, _) =>
        {
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            content.Descendants(table + "table-column").Single().SetAttributeValue(table + "number-columns-repeated", "16");
            content.Descendants(table + "table").Single().Add(new XElement(table + "table-row", new XAttribute(table + "number-rows-repeated", "8"), new XElement(table + "table-cell")));
        });
        return input;
    }
    private static string Rect(int left, int top, int width, int height) => Item("VisibleAreaLeft", "int", left.ToString(System.Globalization.CultureInfo.InvariantCulture))
        + Item("VisibleAreaTop", "int", top.ToString(System.Globalization.CultureInfo.InvariantCulture)) + Item("VisibleAreaWidth", "int", width.ToString(System.Globalization.CultureInfo.InvariantCulture))
        + Item("VisibleAreaHeight", "int", height.ToString(System.Globalization.CultureInfo.InvariantCulture));
    private static string? Range(ZipArchive zip) => (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml").Root?.Element(S + "oleSize")?.Attribute("ref");
    private static void DeclareBlankNativeSheet(MemoryStream input) => Mutate(input, (content, _) =>
    {
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        var rows = content.Descendants(table + "table-row").ToArray(); foreach (var row in rows.Skip(1)) { row.Remove(); }
        rows[0].RemoveNodes(); rows[0].Add(new XElement(table + "table-cell")); rows[0].SetAttributeValue(table + "number-rows-repeated", "1048576");
        content.Descendants(table + "table-column").Single().SetAttributeValue(table + "number-columns-repeated", "16384");
    });
    private static void Mutate(MemoryStream input, Action<XDocument, XDocument> mutate)
    {
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var content = SpreadsheetConversionTests.ReadXml(zip, "content.xml"); var styles = SpreadsheetConversionTests.ReadXml(zip, "styles.xml"); mutate(content, styles);
            Write("content.xml", content); Write("styles.xml", styles);
            void Write(string part, XDocument document) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); document.Save(stream); }
        }
        input.Position = 0;
    }
    private static async Task Invalid(MemoryStream input)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("settings.xml", error.Diagnostic.Part); Assert.Equal(0, budget.Current);
        }
    }
}
