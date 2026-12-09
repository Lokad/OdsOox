using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetChartLocalDataTests
{
    private const string Part = "Quarterly results/content.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    [Theory]
    [InlineData("Planned & current", "72.125")]
    [InlineData("Rebound plan", "-88.50")]
    public async Task ChartLocalCellsStayEditableAndSeparateFromTheSameNamedWorksheet(string name, string value)
    {
        using var source = await LocalChartAsync(name, value, "complete");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None);
        Assert.Empty(diagnostics.Diagnostics);
        Assert.Equal(0, budget.Current);
        source.Position = 0;
        using var repeated = await SpreadsheetFormulaTests.Convert(source);
        Assert.Equal(output.ToArray(), repeated.ToArray());
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var workbook = SpreadsheetConversionTests.ReadXml(zip, "xl/workbook.xml");
        Assert.Equal(new[] { "Dashboard", "local-table" }, workbook.Descendants(S + "sheet").Select(s => (string?)s.Attribute("name")));
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var series = chart.Descendants(C + "ser").ToArray();
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Equal(new[] { name, "Actual" }, series.Select(s => s.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.All(series, s => Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(s, "strLit")));
        Assert.Equal(new[] { "10", value, "15" }, Points(series[0], "numLit"));
        Assert.Equal(new[] { "8", "13", "14" }, Points(series[1], "numLit"));
        var ordinary = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
        Assert.Equal("12", ordinary.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B3").Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ChartLocalCombinationKeepsSeparatePlotsAndQualifiedValueAxes(bool secondary, bool linkedAxis)
    {
        using var source = await LocalCombinationAsync(secondary, linkedAxis, null);
        if (linkedAxis)
        {
            using var refused = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, refused, budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Contains("typed local categories", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
            source.Position = 0;
            using var lossy = new MemoryStream();
            await SpreadsheetConverter.ConvertAsync(source, lossy, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
            using var fallback = new ZipArchive(lossy, ZipArchiveMode.Read);
            Assert.Null(fallback.GetEntry("xl/charts/chart1.xml"));
            return;
        }
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Empty(chart.Descendants(C + "f"));
        var columns = Assert.Single(chart.Descendants(C + "barChart"));
        var lines = Assert.Single(chart.Descendants(C + "lineChart"));
        var columnSeries = Assert.Single(columns.Elements(C + "ser"));
        var lineSeries = Assert.Single(lines.Elements(C + "ser"));
        Assert.Equal("Plan", columnSeries.Element(C + "tx")?.Element(C + "v")?.Value);
        Assert.Equal("Actual", lineSeries.Element(C + "tx")?.Element(C + "v")?.Value);
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(columnSeries, "numLit"));
        Assert.Equal(new[] { "8", "13", "14" }, Points(lineSeries, "numLit"));
        var labels = new[] { "Q1", "Edited quarter", "Q3" };
        Assert.Equal(labels, Points(columnSeries, "strLit"));
        Assert.Equal(labels, Points(lineSeries, "strLit"));
        var axis = chart.Descendants(C + "valAx").Single(item =>
            (string?)item.Element(C + "axId")?.Attribute("val") == (string?)lines.Elements(C + "axId").Last().Attribute("val"));
        Assert.Equal(secondary ? "150" : null, (string?)axis.Element(C + "scaling")?.Element(C + "max")?.Attribute("val"));
        Assert.Equal(secondary ? "30" : null, (string?)axis.Element(C + "majorUnit")?.Attribute("val"));
        Assert.Equal(secondary ? 2 : 1, chart.Descendants(C + "valAx").Count());
    }

    [Theory]
    [InlineData("complete", false, true)]
    [InlineData("sparse", true, true)]
    [InlineData("empty-line", true, true)]
    [InlineData("conflicting-paint", true, false)]
    [InlineData("point-marker", true, true)]
    [InlineData("point-marker-with-paint", true, false)]
    [InlineData("point-marker-repeated", true, false)]
    [InlineData("two-marker-points", true, false)]
    public async Task ChartLocalCombinationKeepsQualifiedLineMarkers(string shape, bool secondary, bool retained)
    {
        using var source = await LocalCombinationAsync(secondary, false, (document, line) =>
        {
            var properties = SpreadsheetChartTests.StyleProperties(document, line, "OverlayMarker");
            SetMarker(properties, "diamond");
            properties.AddAfterSelf(new XElement(Style + "graphic-properties",
                new XAttribute(Svg + "stroke-width", "0.04cm"),
                new XAttribute(Svg + "stroke-color", "#993311"),
                new XAttribute(Draw + "fill-color", shape == "conflicting-paint" ? "#44AA88" : "#993311")));
            if (shape.StartsWith("point-marker", StringComparison.Ordinal) || shape == "two-marker-points")
            {
                var point = new XElement(OdfChart + "data-point");
                line.AddFirst(new XElement(OdfChart + "data-point"), point);
                var pointProperties = SpreadsheetChartTests.StyleProperties(document, point, "PointMarker");
                SetMarker(pointProperties, "square");
                pointProperties.SetAttributeValue(OdfChart + "symbol-width", "10pt");
                pointProperties.SetAttributeValue(OdfChart + "symbol-height", "10pt");
                if (shape == "point-marker-with-paint")
                {
                    pointProperties.AddAfterSelf(new XElement(Style + "graphic-properties",
                        new XAttribute(Svg + "stroke-color", "#336699")));
                }
                if (shape == "point-marker-repeated") { point.SetAttributeValue(OdfChart + "repeated", "2"); }
                if (shape == "two-marker-points") { line.Add(new XElement(point)); }
            }
            if (shape is "sparse" or "empty-line")
            {
                var plot = Assert.IsType<XElement>(line.Parent);
                SpreadsheetChartTests.StyleProperties(document, plot, "ComboPlot")
                    .SetAttributeValue(OdfChart + "treat-empty-cells", "leave-gap");
                var rows = document.Descendants(Table + "table-row").Skip(1).ToArray();
                if (shape == "sparse")
                {
                    ClearCell(rows[1], 1);
                    ClearCell(rows[2], 2);
                }
                else
                {
                    foreach (var row in rows) { ClearCell(row, 2); }
                }
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        if (!retained)
        {
            Assert.Contains(diagnostics.Diagnostics, diagnostic => diagnostic.Message.Contains("typed local categories", StringComparison.Ordinal));
            using var refused = new ZipArchive(output, ZipArchiveMode.Read);
            Assert.Null(refused.GetEntry("xl/charts/chart1.xml"));
            return;
        }

        Assert.Empty(diagnostics.Diagnostics);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Empty(chart.Descendants(C + "f"));
        var columns = Assert.Single(chart.Descendants(C + "barChart"));
        var overlay = Assert.Single(chart.Descendants(C + "lineChart"));
        var columnSeries = Assert.Single(columns.Elements(C + "ser"));
        var lineSeries = Assert.Single(overlay.Elements(C + "ser"));
        Assert.Null(columnSeries.Element(C + "marker"));
        var marker = Assert.IsType<XElement>(lineSeries.Element(C + "marker"));
        Assert.Equal("diamond", (string?)marker.Element(C + "symbol")?.Attribute("val"));
        Assert.Equal("8", (string?)marker.Element(C + "size")?.Attribute("val"));
        Assert.Equal("993311", (string?)marker.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Empty(columnSeries.Elements(C + "dPt"));
        if (shape == "point-marker")
        {
            var point = Assert.Single(lineSeries.Elements(C + "dPt"));
            Assert.Equal("1", (string?)point.Element(C + "idx")?.Attribute("val"));
            var pointMarker = Assert.Single(point.Elements(C + "marker"));
            Assert.Equal("square", (string?)pointMarker.Element(C + "symbol")?.Attribute("val"));
            Assert.Equal("10", (string?)pointMarker.Element(C + "size")?.Attribute("val"));
            Assert.Equal("993311", (string?)pointMarker.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
            Assert.Null(point.Element(C + "spPr"));
        }
        else { Assert.Empty(lineSeries.Elements(C + "dPt")); }
        Assert.Equal(secondary, (string?)columns.Elements(C + "axId").Last().Attribute("val")
            != (string?)overlay.Elements(C + "axId").Last().Attribute("val"));
        Assert.Equal(shape == "sparse" ? new[] { "0", "2" } : ["0", "1", "2"], Indices(columnSeries));
        Assert.Equal(shape == "empty-line" ? [] : shape == "sparse" ? ["0", "1"] : new[] { "0", "1", "2" }, Indices(lineSeries));

        static void SetMarker(XElement style, string name)
        {
            style.SetAttributeValue(OdfChart + "symbol-type", "named-symbol");
            style.SetAttributeValue(OdfChart + "symbol-name", name);
            style.SetAttributeValue(OdfChart + "symbol-width", "8pt");
            style.SetAttributeValue(OdfChart + "symbol-height", "8pt");
        }

        static void ClearCell(XElement row, int column)
        {
            var cell = row.Elements(Table + "table-cell").ElementAt(column);
            cell.SetAttributeValue(Office + "value", "NaN");
            Assert.Single(cell.Elements(Text + "p")).Value = "NaN";
        }

        static IEnumerable<string?> Indices(XElement series) =>
            Assert.Single(series.Descendants(C + "numLit")).Elements(C + "pt").Select(point => (string?)point.Attribute("idx"));
    }

    [Theory]
    [InlineData(false, false, "400%", true)]
    [InlineData(true, true, "400%", true)]
    [InlineData(true, false, "0.4cm", false)]
    public async Task ChartLocalCombinationPreservesQualifiedOverlayDash(bool secondary, bool marked, string length, bool relative)
    {
        using var source = await LocalCombinationAsync(secondary, false, (document, line) =>
        {
            var properties = SpreadsheetChartTests.StyleProperties(document, line, "OverlayDash");
            properties.SetAttributeValue(OdfChart + "symbol-type", marked ? "named-symbol" : "none");
            var paint = new XElement(Style + "graphic-properties", new XAttribute(Draw + "stroke", "dash"),
                new XAttribute(Draw + "stroke-dash", "NamedDash"), new XAttribute(Svg + "stroke-width", "1mm"),
                new XAttribute(Svg + "stroke-color", "#993311"));
            if (marked)
            {
                properties.SetAttributeValue(OdfChart + "symbol-name", "diamond");
                properties.SetAttributeValue(OdfChart + "symbol-width", "8pt");
                properties.SetAttributeValue(OdfChart + "symbol-height", "8pt");
                paint.SetAttributeValue(Draw + "fill-color", "#993311");
            }
            properties.AddAfterSelf(paint);
        });
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var dash = new XElement(Draw + "stroke-dash", new XAttribute(Draw + "name", "NamedDash"),
                new XAttribute(Draw + "style", "rect"), new XAttribute(Draw + "dots2", "1"),
                new XAttribute(Draw + "dots2-length", length),
                new XAttribute(Draw + "distance", relative ? "200%" : "0.2cm"));
            WriteChartDash(zip, dash, false);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, output, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
        var firstDiagnostic = Assert.Single(strict.Diagnostics).Message;
        Assert.Contains(relative ? "A named chart dash preset cannot retain shared editing in XLSX."
            : "This embedded chart style content has no native mapping", firstDiagnostic);

        output.SetLength(0);
        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(relative ? 1 : 3, lossy.Diagnostics.Count);
        await SpreadsheetFormulaTests.Validate(output);
        using var converted = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(converted, "xl/charts/chart1.xml");
        Assert.Empty(chart.Descendants(C + "f"));
        var column = Assert.Single(chart.Descendants(C + "barChart"));
        var line = Assert.Single(chart.Descendants(C + "lineChart"));
        Assert.Empty(column.Descendants(A + "ds"));
        var overlay = Assert.Single(line.Elements(C + "ser"));
        Assert.Equal(marked ? "diamond" : "none", (string?)overlay.Element(C + "marker")?.Element(C + "symbol")?.Attribute("val"));
        Assert.Equal(secondary, (string?)column.Elements(C + "axId").Last().Attribute("val")
            != (string?)line.Elements(C + "axId").Last().Attribute("val"));
        if (relative)
        {
            var stroke = Assert.Single(Assert.Single(overlay.Elements(C + "spPr")).Elements(A + "ln"));
            var segment = Assert.Single(stroke.Descendants(A + "ds"));
            Assert.Equal("400000", (string?)segment.Attribute("d"));
            Assert.Equal("200000", (string?)segment.Attribute("sp"));
        }
        else { Assert.Empty(overlay.Descendants(A + "ds")); }
    }

    private static async Task<MemoryStream> LocalCombinationAsync(bool secondary, bool linkedAxis, Action<XDocument, XElement>? configureLine)
    {
        var source = await LocalChartAsync("Plan", "72.125", "complete");
        try
        {
            using (var editable = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
            {
                var document = SpreadsheetConversionTests.ReadXml(editable, Part);
                var plot = Assert.Single(document.Descendants(OdfChart + "plot-area"));
                var layout = SpreadsheetChartTests.StyleProperties(document, plot, "ComboPlot");
                layout.SetAttributeValue(OdfChart + "auto-position", "true");
                layout.SetAttributeValue(OdfChart + "auto-size", "true");
                var primaryAxis = Assert.Single(plot.Elements(OdfChart + "axis"),
                    axis => (string?)axis.Attribute(OdfChart + "dimension") == "y");
                primaryAxis.SetAttributeValue(OdfChart + "name", "primary-y");
                var line = plot.Elements(OdfChart + "series").Last();
                line.SetAttributeValue(OdfChart + "class", "chart:line");
                if (secondary)
                {
                    var alternate = new XElement(OdfChart + "axis", new XAttribute(OdfChart + "dimension", "y"),
                        new XAttribute(OdfChart + "name", "secondary-y"));
                    primaryAxis.AddAfterSelf(alternate);
                    line.SetAttributeValue(OdfChart + "attached-axis", "secondary-y");
                    var scale = SpreadsheetChartTests.StyleProperties(document, alternate, "LineAxis");
                    scale.SetAttributeValue(OdfChart + "maximum", "150");
                    scale.SetAttributeValue(OdfChart + "interval-major", "30");
                    scale.SetAttributeValue(OdfChart + "link-data-style-to-source", linkedAxis ? "true" : "false");
                }
                configureLine?.Invoke(document, line);
                SpreadsheetChartTests.Write(editable, Part, document);
            }
            source.Position = 0;
            return source;
        }
        catch
        {
            await source.DisposeAsync();
            throw;
        }
    }

    [Theory]
    [InlineData("foreign-series")]
    [InlineData("surplus-row")]
    [InlineData("repeated-series")]
    [InlineData("formatted-number")]
    [InlineData("formula-cell")]
    [InlineData("escaped-category")]
    public async Task UnrepresentedOrFormattedChartLocalCellsDiagnoseAndOmitTheChart(string mutation)
    {
        using var source = await LocalChartAsync("Planned", "72", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal(Part, Assert.Single(diagnostics.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
        diagnostics.Diagnostics.Clear();
        output.SetLength(0);
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(Part, Assert.Single(diagnostics.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
    }

    [Fact]
    public async Task LocalScatterKeepsSeparateNumericDomainsAndValues()
    {
        using var source = await LocalChartAsync("Plan", "72.125", "scatter-local");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Empty(chart.Descendants(C + "cat"));
        Assert.Equal(2, chart.Descendants(C + "valAx").Count());
        var plot = Assert.Single(chart.Descendants(C + "scatterChart"));
        var parts = plot.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "Plan", "Actual" }, parts.Select(series => series.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.Equal(new[] { "-3", "2", "12" }, Points(Assert.IsType<XElement>(parts[0].Element(C + "xVal")), "numLit"));
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(Assert.IsType<XElement>(parts[0].Element(C + "yVal")), "numLit"));
        Assert.Equal(new[] { "-5", "6", "9" }, Points(Assert.IsType<XElement>(parts[1].Element(C + "xVal")), "numLit"));
        Assert.Equal(new[] { "8", "13", "14" }, Points(Assert.IsType<XElement>(parts[1].Element(C + "yVal")), "numLit"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalScatterRowsRequireIndependentNumericPairs(bool sharedDomain)
    {
        using var source = await LocalChartAsync("Plan", "72.125", "scatter-local-missing-coordinate");
        using (var editable = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = SpreadsheetConversionTests.ReadXml(editable, Part);
            var chart = Assert.Single(document.Descendants(OdfChart + "chart"));
            var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
            var properties = SpreadsheetChartTests.StyleProperties(document, plot, "LocalScatterRows");
            properties.SetAttributeValue(OdfChart + "series-source", "rows");
            properties.SetAttributeValue(OdfChart + "treat-empty-cells", "leave-gap");
            Assert.Single(plot.Descendants(OdfChart + "categories"))
                .SetAttributeValue(Table + "cell-range-address", "local-table.$B$1:.$D$1");
            var authoredSeries = plot.Elements(OdfChart + "series").ToArray();
            for (var index = 0; index < authoredSeries.Length; index++)
            {
                var x = sharedDomain ? 2 : 2 * index + 2;
                var y = 2 * index + 3;
                var item = authoredSeries[index];
                item.SetAttributeValue(OdfChart + "label-cell-address", $"local-table.$A${y}");
                item.SetAttributeValue(OdfChart + "values-cell-range-address", $"local-table.$B${y}:.$D${y}");
                Assert.Single(item.Elements(OdfChart + "domain"))
                    .SetAttributeValue(Table + "cell-range-address", $"local-table.$B${x}:.$D${x}");
            }
            TransposeLocalChartTable(chart);
            SpreadsheetChartTests.Write(editable, Part, document);
        }
        source.Position = 0;
        if (sharedDomain)
        {
            using var refused = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, refused, budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Contains("series-source", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
            return;
        }

        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Empty(target.Descendants(C + "f"));
        var series = Assert.Single(target.Descendants(C + "scatterChart")).Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "Plan", "Actual" }, series.Select(item => item.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.Equal(new[] { "-3", "2", "12" }, Points(Assert.IsType<XElement>(series[0].Element(C + "xVal")), "numLit"));
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(Assert.IsType<XElement>(series[0].Element(C + "yVal")), "numLit"));
        Assert.Equal(new[] { "8", "13", "14" }, Points(Assert.IsType<XElement>(series[1].Element(C + "yVal")), "numLit"));
        var domain = Assert.IsType<XElement>(series[1].Element(C + "xVal")?.Element(C + "numLit"));
        Assert.Equal("3", (string?)domain.Element(C + "ptCount")?.Attribute("val"));
        var points = domain.Elements(C + "pt").ToArray();
        Assert.Equal(new[] { "0", "2" }, points.Select(point => (string?)point.Attribute("idx")));
        Assert.Equal(new[] { "-5", "9" }, points.Select(point => point.Element(C + "v")?.Value));
    }

    [Theory]
    [InlineData(false, "0.00", "0.0%")]
    [InlineData(true, "0.0%", "0.00")]
    public async Task LocalScatterKeepsIndependentUnlinkedAxisPictures(bool percentageOnX, string expectedX, string expectedY)
    {
        using var source = await LocalChartAsync("Plan", "72.125", "scatter-local");
        using (var editable = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = SpreadsheetConversionTests.ReadXml(editable, Part);
            XNamespace number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
            foreach (var axis in document.Descendants(OdfChart + "axis"))
            {
                var isX = (string?)axis.Attribute(OdfChart + "dimension") == "x";
                var percentage = isX == percentageOnX;
                var places = percentage ? 1 : 2;
                var name = isX ? "LocalScatterXAxisPicture" : "LocalScatterYAxisPicture";
                var properties = SpreadsheetChartTests.StyleProperties(document, axis, name);
                var style = Assert.IsType<XElement>(properties.Parent);
                style.SetAttributeValue(Style + "data-style-name", name);
                var picture = new XElement(number + (percentage ? "percentage-style" : "number-style"),
                    new XAttribute(Style + "name", name),
                    new XElement(number + "number", new XAttribute(number + "min-integer-digits", "1"),
                        new XAttribute(number + "decimal-places", places), new XAttribute(number + "min-decimal-places", places)));
                if (percentage) { picture.Add(new XElement(number + "text", "%")); }
                style.AddBeforeSelf(picture);
            }
            SpreadsheetChartTests.Write(editable, Part, document);
        }
        source.Position = 0;
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var axes = chart.Descendants(C + "valAx").ToDictionary(axis => (string?)axis.Element(C + "axPos")?.Attribute("val") ?? "");
        AssertAxisFormat(axes["b"], expectedX);
        AssertAxisFormat(axes["l"], expectedY);
        Assert.Empty(chart.Descendants(C + "f"));

        static void AssertAxisFormat(XElement axis, string picture)
        {
            var format = Assert.IsType<XElement>(axis.Element(C + "numFmt"));
            Assert.Equal(picture, (string?)format.Attribute("formatCode"));
            Assert.Equal("0", (string?)format.Attribute("sourceLinked"));
        }
    }

    [Theory]
    [InlineData("x", 1, "b", "[$-409]#,##0.0#")]
    [InlineData("y", 2, "l", "[$-409]#,##0.00")]
    public Task LocalScatterKeepsExplicitEnUsGroupedDecimalAxis(string dimension, int requiredPlaces,
        string position, string expectedPicture) =>
        AssertLocalScatterGroupedDecimalAxisAsync(dimension, requiredPlaces, position, expectedPicture, "en", "US");

    [Theory]
    [InlineData("x", 1, "b", "[$-407]#,##0.0#")]
    [InlineData("y", 2, "l", "[$-407]#,##0.00")]
    public Task LocalScatterKeepsExplicitDeDeGroupedDecimalAxis(string dimension, int requiredPlaces,
        string position, string expectedPicture) =>
        AssertLocalScatterGroupedDecimalAxisAsync(dimension, requiredPlaces, position, expectedPicture, "de", "DE");

    private static async Task AssertLocalScatterGroupedDecimalAxisAsync(string dimension, int requiredPlaces,
        string position, string expectedPicture, string language, string country)
    {
        using var source = await LocalChartAsync("Plan", "72.125", "scatter-local");
        using (var editable = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = SpreadsheetConversionTests.ReadXml(editable, Part);
            XNamespace number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
            var axis = Assert.Single(document.Descendants(OdfChart + "axis"),
                item => (string?)item.Attribute(OdfChart + "dimension") == dimension);
            var properties = SpreadsheetChartTests.StyleProperties(document, axis, "LocalScatterGroupedAxis");
            var style = Assert.IsType<XElement>(properties.Parent);
            style.SetAttributeValue(Style + "data-style-name", "LocalScatterGroupedPicture");
            style.AddBeforeSelf(new XElement(number + "number-style", new XAttribute(Style + "name", "LocalScatterGroupedPicture"),
                new XAttribute(number + "language", language), new XAttribute(number + "country", country),
                new XElement(number + "number", new XAttribute(number + "min-integer-digits", "1"), new XAttribute(number + "grouping", "true"),
                    new XAttribute(number + "decimal-places", "2"), new XAttribute(number + "min-decimal-places", requiredPlaces))));
            SpreadsheetChartTests.Write(editable, Part, document);
        }
        source.Position = 0;
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var axes = chart.Descendants(C + "valAx").ToArray();
        Assert.Equal(2, axes.Length);
        var grouped = Assert.Single(axes, axis => (string?)axis.Element(C + "axPos")?.Attribute("val") == position);
        var other = Assert.Single(axes, axis => axis != grouped);
        Assert.Equal(expectedPicture, (string?)grouped.Element(C + "numFmt")?.Attribute("formatCode"));
        Assert.Equal("0", (string?)grouped.Element(C + "numFmt")?.Attribute("sourceLinked"));
        Assert.Equal("General", (string?)other.Element(C + "numFmt")?.Attribute("formatCode"));
    }

    [Theory]
    [InlineData(true, false, "leave-gap", "gap")]
    [InlineData(false, true, "ignore", "span")]
    [InlineData(true, true, "use-zero", "zero")]
    public async Task LocalScatterKeepsTheOriginalIndicesOfMissingCoordinates(bool missingX, bool missingY,
        string sourceBlankMode, string targetBlankMode)
    {
        using var source = await LocalChartAsync("Plan", "72.125", "scatter-local");
        using (var editable = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = SpreadsheetConversionTests.ReadXml(editable, Part);
            var plot = Assert.Single(document.Descendants(OdfChart + "plot-area"));
            SpreadsheetChartTests.StyleProperties(document, plot, "LocalSparseScatterPlot")
                .SetAttributeValue(OdfChart + "treat-empty-cells", sourceBlankMode);
            var rows = Assert.Single(document.Descendants(Table + "table-rows"));
            var cells = rows.Elements(Table + "table-row").ElementAt(1).Elements(Table + "table-cell").ToArray();
            if (missingX) { cells[1].ReplaceWith(Number("NaN")); }
            if (missingY) { cells[2].ReplaceWith(Number("NaN")); }
            cells[4].ReplaceWith(Number("0"));
            SpreadsheetChartTests.Write(editable, Part, document);
        }
        source.Position = 0;
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Equal(targetBlankMode, (string?)Assert.Single(chart.Descendants(C + "dispBlanksAs")).Attribute("val"));
        var series = chart.Descendants(C + "ser").ToArray();
        Assert.Equal(2, series.Length);
        AssertPoints(series[0], "xVal", missingX ? new[] { "-3", "12" } : ["-3", "2", "12"], missingX);
        AssertPoints(series[0], "yVal", missingY ? new[] { "10", "15" } : ["10", "72.125", "15"], missingY);
        AssertPoints(series[1], "xVal", ["-5", "6", "9"]);
        AssertPoints(series[1], "yVal", ["8", "0", "14"]);

        static void AssertPoints(XElement series, string field, string[] expected, bool missing = false)
        {
            var values = Assert.IsType<XElement>(series.Element(C + field)?.Element(C + "numLit"));
            Assert.Equal("3", (string?)values.Element(C + "ptCount")?.Attribute("val"));
            var points = values.Elements(C + "pt").ToArray();
            Assert.Equal(missing ? new[] { "0", "2" } : ["0", "1", "2"], points.Select(point => (string?)point.Attribute("idx")));
            Assert.Equal(expected, points.Select(point => point.Element(C + "v")?.Value));
        }
    }

    [Fact]
    public async Task LocalScatterMarkerOnlySpanRetainsSparseCoordinateBindings()
    {
        using var source = await LocalChartAsync("Plan", "72.125", "scatter-local-points");
        using (var editable = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = SpreadsheetConversionTests.ReadXml(editable, Part);
            var plot = Assert.Single(document.Descendants(OdfChart + "plot-area"));
            SpreadsheetChartTests.StyleProperties(document, plot, "LocalSparseMarkerOnlyPlot")
                .SetAttributeValue(OdfChart + "treat-empty-cells", "ignore");
            var rows = Assert.Single(document.Descendants(Table + "table-rows"));
            var cells = rows.Elements(Table + "table-row").ElementAt(1).Elements(Table + "table-cell").ToArray();
            cells[1].ReplaceWith(Number("NaN"));
            cells[4].ReplaceWith(Number("NaN"));
            SpreadsheetChartTests.Write(editable, Part, document);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Single(diagnostics.Diagnostics, row => row.Message.Contains("scatter markers retain their authored paint", StringComparison.Ordinal));
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Equal("span", (string?)Assert.Single(chart.Descendants(C + "dispBlanksAs")).Attribute("val"));
        var series = chart.Descendants(C + "ser").ToArray();
        Assert.Equal(2, series.Length);
        Assert.All(series, item => Assert.NotNull(item.Element(C + "spPr")?.Element(A + "ln")?.Element(A + "noFill")));
        AssertSparseRange(series[0], "xVal", ["-3", "12"]);
        AssertSparseRange(series[1], "yVal", ["8", "14"]);

        static void AssertSparseRange(XElement series, string field, string[] expected)
        {
            var values = Assert.IsType<XElement>(series.Element(C + field)?.Element(C + "numLit"));
            Assert.Equal("3", (string?)values.Element(C + "ptCount")?.Attribute("val"));
            var points = values.Elements(C + "pt").ToArray();
            Assert.Equal(new[] { "0", "2" }, points.Select(point => (string?)point.Attribute("idx")));
            Assert.Equal(expected, points.Select(point => point.Element(C + "v")?.Value));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalScatterKeepsNamedSeriesMarkersAndLineVisibility(bool pointsOnly)
    {
        using var source = await LocalChartAsync("Plan", "72.125", pointsOnly ? "scatter-local-points" : "scatter-local-marked");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("scatter markers retain their authored paint", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var series = chart.Descendants(C + "ser").ToArray();
        Assert.Equal(2, series.Length);
        Assert.Equal(new[] { "square", "diamond" }, series.Select(item => (string?)item.Element(C + "marker")?.Element(C + "symbol")?.Attribute("val")));
        Assert.Equal(new[] { "6", "8" }, series.Select(item => (string?)item.Element(C + "marker")?.Element(C + "size")?.Attribute("val")));
        foreach (var item in series)
        {
            var marker = Assert.IsType<XElement>(item.Element(C + "marker"));
            Assert.Equal("224080", (string?)marker.Descendants(A + "srgbClr").Single().Attribute("val"));
            var stroke = Assert.IsType<XElement>(item.Element(C + "spPr")?.Element(A + "ln"));
            Assert.Equal(pointsOnly, stroke.Element(A + "noFill") is not null);
            Assert.NotNull(item.Element(C + "xVal")?.Element(C + "numLit"));
            Assert.NotNull(item.Element(C + "yVal")?.Element(C + "numLit"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false, "x", "plus", "x", "plus")]
    [InlineData(true, "arrow-up", "horizontal-bar", "triangle", "dash")]
    public async Task LocalScatterKeepsAdditionalSeriesGlyphs(bool pointsOnly, string firstSource, string secondSource,
        string firstNative, string secondNative)
    {
        using var source = await LocalChartAsync("Plan", "72.125", pointsOnly ? "scatter-local-points" : "scatter-local-marked");
        using (var editable = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = SpreadsheetConversionTests.ReadXml(editable, Part);
            var series = document.Descendants(OdfChart + "series").ToArray();
            SpreadsheetChartTests.StyleProperties(document, series[0], "LocalScatterSeriesC")
                .SetAttributeValue(OdfChart + "symbol-name", firstSource);
            SpreadsheetChartTests.StyleProperties(document, series[1], "LocalScatterSeriesE")
                .SetAttributeValue(OdfChart + "symbol-name", secondSource);
            SpreadsheetChartTests.Write(editable, Part, document);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Single(diagnostics.Diagnostics, row => row.Message.Contains("scatter markers retain their authored paint", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var markers = chart.Descendants(C + "ser").Select(item => Assert.IsType<XElement>(item.Element(C + "marker"))).ToArray();
        Assert.Equal(new[] { firstNative, secondNative }, markers.Select(item => (string?)item.Element(C + "symbol")?.Attribute("val")));
        Assert.Equal(new[] { "6", "8" }, markers.Select(item => (string?)item.Element(C + "size")?.Attribute("val")));
    }

    [Theory]
    [InlineData("square", "8pt", "8", "line")]
    [InlineData("circle", "0.212cm", "6", "sparse")]
    [InlineData("diamond", "0.318cm", "9", "marker-only")]
    [InlineData("square", "8pt", null, "paint")]
    [InlineData("square", "8pt", null, "automatic")]
    [InlineData("square", "8pt", "8", "repeated")]
    [InlineData("square", "8pt", null, "repeated-overrun")]
    public async Task LocalScatterKeepsOnlyQualifiedPointMarkerGeometry(string symbol, string width, string? size, string mode)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mode == "marker-only" ? "scatter-local-points" : "scatter-local");
        var sparse = mode == "sparse";
        using (var editable = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = SpreadsheetConversionTests.ReadXml(editable, Part);
            var plot = Assert.Single(document.Descendants(OdfChart + "plot-area"));
            var series = plot.Elements(OdfChart + "series").First();
            if (sparse)
            {
                SpreadsheetChartTests.StyleProperties(document, plot, "LocalSparseMarkerPlot")
                    .SetAttributeValue(OdfChart + "treat-empty-cells", "leave-gap");
                var rows = Assert.Single(document.Descendants(Table + "table-rows"));
                rows.Elements(Table + "table-row").ElementAt(1).Elements(Table + "table-cell").ElementAt(1)
                    .ReplaceWith(Number("NaN"));
            }

            var point = new XElement(OdfChart + "data-point");
            series.Add(new XElement(OdfChart + "data-point",
                sparse ? new XAttribute(OdfChart + "repeated", "2") : null), point);
            if (mode is "repeated" or "repeated-overrun")
            { point.SetAttributeValue(OdfChart + "repeated", mode == "repeated" ? "2" : "3"); }
            var marker = SpreadsheetChartTests.StyleProperties(document, point, "LocalScatterPoint");
            marker.SetAttributeValue(OdfChart + "symbol-type", mode == "automatic" ? "automatic" : "named-symbol");
            if (mode != "automatic") { marker.SetAttributeValue(OdfChart + "symbol-name", symbol); }
            marker.SetAttributeValue(OdfChart + "symbol-width", width);
            marker.SetAttributeValue(OdfChart + "symbol-height", width);
            if (mode == "paint")
            { Assert.IsType<XElement>(marker.Parent).Add(new XElement(Style + "graphic-properties", new XAttribute(Svg + "stroke-color", "#A48821"))); }
            SpreadsheetChartTests.Write(editable, Part, document);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        if (mode == "line")
        {
            using var refused = new MemoryStream();
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, refused, budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Contains("Inherited marker paint may lag", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
            source.Position = 0;
            diagnostics.Diagnostics.Clear();
        }
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        if (size is null)
        {
            Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("A chart-local scatter chart requires", StringComparison.Ordinal));
            Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
            return;
        }

        Assert.Single(diagnostics.Diagnostics, row => row.Message.Contains("Inherited marker paint may lag", StringComparison.Ordinal));
        var chart = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml").Descendants(C + "scatterChart"));
        Assert.Empty(chart.Descendants(C + "f"));
        var seriesOutput = chart.Elements(C + "ser").ToArray();
        var points = seriesOutput[0].Elements(C + "dPt").ToArray();
        Assert.Empty(seriesOutput[1].Elements(C + "dPt"));
        var indices = points.Select(point => (string?)point.Element(C + "idx")?.Attribute("val"));
        Assert.Equal(mode == "repeated" ? new[] { "1", "2" } : [sparse ? "2" : "1"], indices);
        Assert.All(points, pointOutput =>
        {
            Assert.Equal(symbol, (string?)pointOutput.Element(C + "marker")?.Element(C + "symbol")?.Attribute("val"));
            Assert.Equal(size, (string?)pointOutput.Element(C + "marker")?.Element(C + "size")?.Attribute("val"));
            Assert.Null(pointOutput.Element(C + "spPr"));
            Assert.Equal("224080", (string?)Assert.Single(pointOutput.Descendants(A + "srgbClr")).Attribute("val"));
        });
        var x = Assert.IsType<XElement>(seriesOutput[0].Element(C + "xVal"));
        Assert.Equal(sparse ? new[] { "-3", "12" } : ["-3", "2", "12"], Points(x, "numLit"));
    }

    [Theory]
    [InlineData("scatter-local-automatic-marker")]
    [InlineData("scatter-local-domain-alias")]
    [InlineData("scatter-local-missing-coordinate")]
    [InlineData("scatter-local-authored-row-label")]
    public async Task LocalScatterDiagnosesUnqualifiedDomainBindings(string mutation)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var diagnostic = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Part, diagnostic.Part);
        Assert.Contains("independent typed local X and Y pairs", diagnostic.Message, StringComparison.Ordinal);
        diagnostics.Diagnostics.Clear();
        source.Position = 0;
        output.SetLength(0);
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(diagnostic.Message, Assert.Single(diagnostics.Diagnostics).Message);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ChartLocalDataRefundsAdmissionsOnFailureAndCancellation()
    {
        using var source = await LocalChartAsync(new string('p', 4096), "72", "complete");
        await ConversionAdmissionAssertions.SweepAsync(source.ToArray(), SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Theory]
    [InlineData("complete", false)]
    [InlineData("outline", true)]
    public async Task NoOutlineRetainsAnOpaqueWhiteChartArea(string mutation, bool hasPaint)
    {
        using var source = await LocalChartAsync("Planned", "72", mutation);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var root = Assert.IsType<XElement>(chart.Root);
        Assert.Equal(2, root.Descendants(C + "numLit").Count());
        var paint = root.Element(C + "spPr");
        if (hasPaint)
        {
            Assert.NotNull(paint);
            Assert.Equal("FFFFFF", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
            Assert.NotNull(paint.Element(A + "ln")?.Element(A + "noFill"));
            Assert.Equal("0", (string?)paint.Element(A + "ln")?.Attribute("w"));
        }
        else { Assert.Null(paint); }
        Assert.Null(root.Descendants(C + "plotArea").Single().Element(C + "spPr"));
    }

    [Theory]
    [InlineData("outline-colored", "Only worksheet-linked")]
    [InlineData("outline-linked-y", "A chart-local table requires")]
    [InlineData("outline-text-properties", "text-properties")]
    public async Task OutlineOnlyAdmissionKeepsTheOtherChartDiagnostics(string mutation, string expectedMessage)
    {
        using var source = await LocalChartAsync("Planned", "72", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var diagnostic = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Part, diagnostic.Part);
        Assert.Contains(expectedMessage, diagnostic.Message);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ALocalSolidWallPaintsOnlyThePlotOfAnOpaqueWhiteChart()
    {
        using var source = await LocalChartAsync("Planned", "72", "outline-wall");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var root = Assert.IsType<XElement>(SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml").Root);
        var plot = Assert.Single(root.Descendants(C + "plotArea"));
        Assert.Equal("FFFFFF", (string?)root.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var paint = Assert.IsType<XElement>(plot.Element(C + "spPr"));
        Assert.Equal("ECAD87", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.NotNull(paint.Element(A + "ln")?.Element(A + "noFill"));
        Assert.Equal(C + "valAx", paint.PreviousNode is XElement axis ? axis.Name : null);
        Assert.Equal(2, plot.Descendants(C + "numLit").Count());
        Assert.Empty(plot.Descendants(C + "f"));
    }

    [Theory]
    [InlineData("radar", false, "marker", "maxMin", "minMax")]
    [InlineData("filled-radar", true, "filled", "minMax", "maxMin")]
    public async Task ChartLocalRadarKeepsTypedLiteralsAndDiagnosesCalcResave(string kind, bool reverse,
        string nativeStyle, string categoryDirection, string valueDirection)
    {
        using var source = await LocalRadarAsync(kind, reverse, null);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var warning = Assert.Single(diagnostics.Diagnostics).Message;
        Assert.Contains("Calc can reverse the category order", warning, StringComparison.Ordinal);

        source.Position = 0;
        output.SetLength(0);
        diagnostics.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(warning, Assert.Single(diagnostics.Diagnostics).Message);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(C + "radarChart"));
        Assert.Equal(nativeStyle, (string?)plot.Element(C + "radarStyle")?.Attribute("val"));
        Assert.Equal(categoryDirection, Direction("catAx"));
        Assert.Equal(valueDirection, Direction("valAx"));
        Assert.Empty(plot.Descendants(C + "f"));
        var series = plot.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "Plan", "Actual" }, series.Select(item => item.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.All(series, item => Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(item, "strLit")));
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(series[0], "numLit"));
        Assert.Equal(new[] { "8", "13", "14" }, Points(series[1], "numLit"));
        Assert.Equal(0, budget.Current);

        string? Direction(string axis) => (string?)Assert.Single(chart.Descendants(C + axis))
            .Element(C + "scaling")?.Element(C + "orientation")?.Attribute("val");
    }

    [Fact]
    public async Task ChartLocalRadarWithNamedMarkersKeepsTheOmissionDiagnostic()
    {
        using var source = await LocalRadarAsync("radar", false, "connected");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("a qualified consistent set of series", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
    }

    [Fact]
    public async Task ChartLocalRadarKeepsDisconnectedSquareAndDiamondSeries()
    {
        using var source = await LocalRadarAsync("radar", false, "points");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("Calc can reverse the category order", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(C + "radarChart"));
        Assert.Empty(plot.Descendants(C + "f"));
        Assert.Collection(plot.Elements(C + "ser"),
            first => CheckSeries(first, "square", "285BC4", ["10", "72.125", "15"]),
            second => CheckSeries(second, "diamond", "C45228", ["8", "13", "14"]));
        Assert.Equal(0, budget.Current);

        void CheckSeries(XElement series, string symbol, string color, string[] values)
        {
            Assert.NotNull(series.Element(C + "spPr")?.Element(A + "ln")?.Element(A + "noFill"));
            var marker = Assert.IsType<XElement>(series.Element(C + "marker"));
            Assert.Equal(symbol, (string?)marker.Element(C + "symbol")?.Attribute("val"));
            Assert.Equal("6", (string?)marker.Element(C + "size")?.Attribute("val"));
            Assert.Equal(color, (string?)marker.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
            Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(series, "strLit"));
            Assert.Equal(values, Points(series, "numLit"));
        }
    }

    [Fact]
    public async Task ChartLocalRadarKeepsSolidConnectingStrokesAndIndependentMarkers()
    {
        using var source = await LocalRadarAsync("radar", false, "points-connected");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("Calc can reverse the category order", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(C + "radarChart"));
        Assert.Empty(plot.Descendants(C + "f"));
        Assert.Collection(plot.Elements(C + "ser"),
            first => CheckSeries(first, "square", "285BC4", ["10", "72.125", "15"]),
            second => CheckSeries(second, "diamond", "C45228", ["8", "13", "14"]));
        Assert.Equal(0, budget.Current);

        void CheckSeries(XElement series, string symbol, string color, string[] values)
        {
            var line = Assert.IsType<XElement>(series.Element(C + "spPr")?.Element(A + "ln"));
            Assert.Equal(color, (string?)line.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
            Assert.Equal("28800", (string?)line.Attribute("w"));
            var marker = Assert.IsType<XElement>(series.Element(C + "marker"));
            Assert.Equal(symbol, (string?)marker.Element(C + "symbol")?.Attribute("val"));
            Assert.Equal("6", (string?)marker.Element(C + "size")?.Attribute("val"));
            Assert.Equal(color, (string?)marker.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
            Assert.Equal(values, Points(series, "numLit"));
        }
    }

    [Theory]
    [InlineData("leave-gap", new[] { 1 }, new int[] { }, true, true)]
    [InlineData("use-zero", new[] { 1, 3 }, new[] { 0, 2 }, true, true)]
    [InlineData("use-zero", new[] { 0, 1, 2, 3 }, new[] { 0, 1, 2, 3 }, true, true)]
    [InlineData("use-zero", new[] { 1 }, new int[] { }, false, false)]
    [InlineData("ignore", new[] { 1 }, new int[] { }, true, false)]
    [InlineData(null, new[] { 1 }, new int[] { }, true, false)]
    [InlineData("leave-gap", new[] { 0, 2 }, new[] { 1, 3 }, true, true)]
    [InlineData("leave-gap", new[] { 1, 2 }, new[] { 0 }, true, true)]
    [InlineData("leave-gap", new[] { 0, 1, 2, 3 }, new[] { 1 }, true, true)]
    [InlineData("leave-gap", new[] { 1 }, new[] { 0, 1, 2, 3 }, true, true)]
    [InlineData("leave-gap", new[] { 0, 1, 2, 3 }, new[] { 0, 1, 2, 3 }, true, true)]
    [InlineData("leave-gap", new[] { 1 }, new int[] { }, false, true)]
    [InlineData("leave-gap", new[] { 0, 2 }, new[] { 1, 3 }, false, false)]
    public async Task ChartLocalRadarKeepsExplicitGaps(string? blanks, int[] firstGaps, int[] secondGaps,
        bool hasValueAxis, bool retained)
    {
        using var source = await LocalRadarAsync("radar", false, "points-connected");
        string[] categories = ["Q1", "Edited quarter", "Q3", "Q4"];
        string[][] seriesValues = [new string[4], new string[4]];
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, Part);
            var plot = Assert.Single(doc.Descendants(OdfChart + "plot-area"));
            if (!hasValueAxis)
            {
                var axis = Assert.Single(plot.Elements(OdfChart + "axis"), x => (string?)x.Attribute(OdfChart + "dimension") == "y");
                var axisStyle = (string?)axis.Attribute(OdfChart + "style-name");
                Assert.Single(doc.Descendants(Style + "style"), x => (string?)x.Attribute(Style + "name") == axisStyle).Remove();
                axis.Remove();
            }
            var plotStyle = SpreadsheetChartTests.StyleProperties(doc, plot, "RadarGap");
            plotStyle.SetAttributeValue(OdfChart + "treat-empty-cells", blanks);
            foreach (var range in plot.Descendants().Attributes().Where(a => a.Name == OdfChart + "values-cell-range-address"
                || a.Name == Table + "cell-range-address"))
            { range.Value = range.Value[..^1] + "5"; }
            var table = Assert.Single(doc.Descendants(Table + "table"));
            var originalRows = table.Descendants(Table + "table-row").ToArray();
            Assert.Equal(4, originalRows.Length);
            var fourth = new XElement(originalRows[3]);
            Assert.Single(fourth.Elements(Table + "table-cell").First().Elements(Text + "p")).Value = "Q4";
            originalRows[3].AddAfterSelf(fourth);
            XElement[] rows = [.. originalRows.Skip(1), fourth];
            SetSeriesValues(0, firstGaps);
            SetSeriesValues(1, secondGaps);
            SpreadsheetChartTests.Write(zip, Part, doc);

            void SetSeriesValues(int series, int[] gaps)
            {
                for (var point = 0; point < rows.Length; point++)
                {
                    var value = gaps.Contains(point) ? "NaN" : (10 * series + point).ToString(CultureInfo.InvariantCulture);
                    var cell = rows[point].Elements(Table + "table-cell").ElementAt(series + 1);
                    cell.SetAttributeValue(Office + "value", value);
                    Assert.Single(cell.Elements(Text + "p")).Value = value;
                    seriesValues[series][point] = value;
                }
            }
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var warning = Assert.Single(diagnostics.Diagnostics).Message;
        if (!retained)
        {
            Assert.Contains("The chart is omitted", warning, StringComparison.Ordinal);
            using var omitted = new ZipArchive(output, ZipArchiveMode.Read);
            Assert.Null(omitted.GetEntry("xl/charts/chart1.xml"));
            return;
        }
        Assert.Contains("Calc can reverse the category order", warning, StringComparison.Ordinal);
        await SpreadsheetFormulaTests.Validate(output);
        using var workbook = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(workbook, "xl/charts/chart1.xml");
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Equal(blanks == "use-zero" ? "zero" : "gap", (string?)Assert.Single(chart.Descendants(C + "dispBlanksAs")).Attribute("val"));
        var series = chart.Descendants(C + "ser").ToArray();
        Assert.Equal(seriesValues.Length, series.Length);
        for (var i = 0; i < series.Length; i++)
        {
            Assert.Equal(categories, Points(series[i], "strLit"));
            var values = Assert.Single(series[i].Descendants(C + "numLit"));
            Assert.Equal("4", (string?)values.Element(C + "ptCount")?.Attribute("val"));
            var expected = seriesValues[i].Select((value, index) => (value, index)).Where(p => p.value != "NaN").ToArray();
            var actual = values.Elements(C + "pt").ToArray();
            Assert.Equal<string?>(expected.Select(p => p.index.ToString(CultureInfo.InvariantCulture)),
                actual.Select(p => (string?)p.Attribute("idx")));
            Assert.Equal<string?>(expected.Select(p => p.value), actual.Select(p => (string?)p.Element(C + "v")));
        }
    }

    private static async Task<MemoryStream> LocalRadarAsync(string kind, bool reverse, string? markerMode)
    {
        var source = await LocalChartAsync("Plan", "72.125", "complete");
        try
        {
            using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
            {
                var doc = SpreadsheetConversionTests.ReadXml(zip, Part);
                var chart = Assert.Single(doc.Descendants(OdfChart + "chart"));
                chart.SetAttributeValue(OdfChart + "class", "chart:" + kind);
                var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
                var axes = plot.Elements(OdfChart + "axis").ToArray();
                for (var i = 0; i < axes.Length; i++)
                { SpreadsheetChartTests.StyleProperties(doc, axes[i], "RadarAxis" + i).SetAttributeValue(OdfChart + "reverse-direction", reverse ? "true" : "false"); }
                var series = plot.Elements(OdfChart + "series").ToArray();
                for (var i = 0; i < series.Length; i++)
                {
                    series[i].SetAttributeValue(OdfChart + "class", "chart:" + kind);
                    var style = SpreadsheetChartTests.StyleProperties(doc, series[i], "RadarSeries" + i);
                    if (markerMode is not null)
                    {
                        style.SetAttributeValue(OdfChart + "symbol-type", "named-symbol");
                        style.SetAttributeValue(OdfChart + "symbol-name", markerMode is "points" or "points-connected" && i == 0 ? "square" : "diamond");
                        style.SetAttributeValue(OdfChart + "symbol-width", "6pt");
                        style.SetAttributeValue(OdfChart + "symbol-height", "6pt");
                    }
                    var graphic = new XElement(Style + "graphic-properties");
                    if (kind == "filled-radar")
                    {
                        graphic.SetAttributeValue(Draw + "stroke", "none");
                        graphic.SetAttributeValue(Draw + "fill-color", "#285bc4");
                    }
                    else
                    {
                        var color = markerMode is "points" or "points-connected" && i == 1 ? "#c45228" : "#285bc4";
                        graphic.SetAttributeValue(Svg + "stroke-width", "0.08cm");
                        graphic.SetAttributeValue(Svg + "stroke-color", color);
                        if (markerMode == "points") { graphic.SetAttributeValue(Draw + "stroke", "none"); }
                        if (markerMode is "points" or "points-connected") { graphic.SetAttributeValue(Draw + "fill-color", color); }
                    }
                    Assert.IsType<XElement>(style.Parent).Add(graphic);
                }
                SpreadsheetChartTests.Write(zip, Part, doc);
            }
            source.Position = 0;
            return source;
        }
        catch
        {
            await source.DisposeAsync();
            throw;
        }
    }

    [Theory]
    [InlineData(true, false, "clustered", false)]
    [InlineData(true, true, "clustered", false)]
    [InlineData(false, false, "clustered", true)]
    [InlineData(true, false, "clustered", true)]
    [InlineData(false, false, "stacked", false)]
    [InlineData(true, false, "stacked", true)]
    [InlineData(false, false, "percentStacked", false)]
    [InlineData(true, true, "percentStacked", false)]
    public async Task AutomaticLocalBarsKeepTheirLiteralSeriesAndIndependentWall(bool horizontal, bool byRows, string grouping, bool sparse)
    {
        using var source = await LocalChartAsync("Plan", "72.125", sparse ? "outline-wall-sparse" : "outline-wall", byRows);
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, Part);
            var plot = Assert.Single(document.Descendants(OdfChart + "plot-area"));
            var properties = SpreadsheetChartTests.StyleProperties(document, plot, "LocalBarPlot");
            properties.SetAttributeValue(OdfChart + "vertical", horizontal ? "true" : null);
            if (grouping != "clustered")
            {
                properties.SetAttributeValue(OdfChart + (grouping == "stacked" ? "stacked" : "percentage"), "true");
                properties.SetAttributeValue(OdfChart + "treat-empty-cells", "use-zero");
            }
            else if (sparse) { properties.SetAttributeValue(OdfChart + "treat-empty-cells", "leave-gap"); }
            if (grouping == "percentStacked")
            {
                var axis = Assert.Single(plot.Elements(OdfChart + "axis"), value => (string?)value.Attribute(OdfChart + "dimension") == "y");
                var axisProperties = SpreadsheetChartTests.StyleProperties(document, axis, "LocalBarPctAxis");
                axisProperties.SetAttributeValue(OdfChart + "link-data-style-to-source", "false");
                axisProperties.SetAttributeValue(OdfChart + "interval-major", "0.2");
                Assert.IsType<XElement>(axisProperties.Parent).SetAttributeValue(Style + "data-style-name", "LocalBarPct");
                XNamespace number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
                Assert.Single(document.Descendants(Office + "automatic-styles")).AddFirst(new XElement(number + "percentage-style",
                    new XAttribute(Style + "name", "LocalBarPct"), new XElement(number + "number", new XAttribute(number + "decimal-places", "0"),
                        new XAttribute(number + "min-integer-digits", "1")), new XElement(number + "text", "%")));
            }
            SpreadsheetChartTests.Write(zip, Part, document);
        }
        source.Position = 0;
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var workbook = new ZipArchive(output, ZipArchiveMode.Read);
        var result = SpreadsheetConversionTests.ReadXml(workbook, "xl/charts/chart1.xml");
        var bars = Assert.Single(result.Descendants(C + "barChart"));
        Assert.Equal(horizontal ? "bar" : "col", (string?)bars.Element(C + "barDir")?.Attribute("val"));
        Assert.Equal(grouping, (string?)bars.Element(C + "grouping")?.Attribute("val"));
        Assert.Equal(grouping == "clustered" ? null : "100", (string?)bars.Element(C + "overlap")?.Attribute("val"));
        Assert.Equal(grouping == "clustered" ? "gap" : "zero", (string?)Assert.Single(result.Descendants(C + "dispBlanksAs")).Attribute("val"));
        Assert.Equal("ECAD87", (string?)bars.Parent?.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var series = bars.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "Plan", "Actual" }, series.Select(item => item.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.All(series, item => Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(item, "strLit")));
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(series[0], "numLit"));
        Assert.Equal(sparse ? new[] { "8", "14" } : new[] { "8", "13", "14" }, Points(series[1], "numLit"));
        var points = Assert.Single(series[1].Descendants(C + "numLit"));
        Assert.Equal("3", (string?)points.Element(C + "ptCount")?.Attribute("val"));
        if (sparse) { Assert.Equal(new[] { "0", "2" }, points.Elements(C + "pt").Select(p => (string?)p.Attribute("idx"))); }
        Assert.Empty(result.Descendants(C + "f"));
    }

    [Theory]
    [InlineData("stacked", "true")]
    [InlineData("auto-position", "false")]
    public async Task LocalBarsOmitUnqualifiedStackOrManualLayout(string property, string setting)
    {
        using var source = await LocalChartAsync("Plan", "72.125", "complete", false);
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, Part);
            var plot = Assert.Single(document.Descendants(OdfChart + "plot-area"));
            var properties = SpreadsheetChartTests.StyleProperties(document, plot, "LocalBarPlot");
            properties.SetAttributeValue(OdfChart + "vertical", "true");
            properties.SetAttributeValue(OdfChart + property, setting);
            properties.SetAttributeValue(OdfChart + "treat-empty-cells", "leave-gap");
            SpreadsheetChartTests.Write(zip, Part, document);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains(diagnostics.Diagnostics, diagnostic => diagnostic.Message.Contains("qualified bar or column layout", StringComparison.Ordinal));
        using var workbook = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(workbook.GetEntry("xl/charts/chart1.xml"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("use-zero")]
    public async Task SparseClusteredLocalColumnRequiresAnExplicitGap(string? blankPolicy)
    {
        using var source = await LocalChartAsync("Plan", "72.125", "outline-wall-sparse");
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, Part);
            var plot = Assert.Single(document.Descendants(OdfChart + "plot-area"));
            SpreadsheetChartTests.StyleProperties(document, plot, "LocalSparseColumnPlot")
                .SetAttributeValue(OdfChart + "treat-empty-cells", blankPolicy);
            SpreadsheetChartTests.Write(zip, Part, document);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, diagnostic => diagnostic.Message.Contains("qualified bar or column layout", StringComparison.Ordinal));
        using var workbook = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(workbook.GetEntry("xl/charts/chart1.xml"));
    }

    [Theory]
    [InlineData("end", "r")]
    [InlineData("bottom", "b")]
    public Task PairedLocalLegendPaintKeepsLiteralDataAndIndependentWall(string side, string nativeSide)
        => CheckPairedLocalLegendPaint(side, nativeSide, combination: false);

    [Theory]
    [InlineData("end", "r")]
    [InlineData("bottom", "b")]
    public Task PairedLocalCombinationLegendKeepsLiteralDataAndIndependentWall(string side, string nativeSide)
        => CheckPairedLocalLegendPaint(side, nativeSide, combination: true);

    private static async Task CheckPairedLocalLegendPaint(string side, string nativeSide, bool combination)
    {
        using var source = await LocalLegendAsync("outline-wall", chart =>
        {
            Assert.Single(chart.Elements(OdfChart + "legend")).SetAttributeValue(OdfChart + "legend-position", side);
            if (combination)
            {
                var area = Assert.Single(chart.Elements(OdfChart + "plot-area"));
                area.Elements(OdfChart + "series").Last().SetAttributeValue(OdfChart + "class", "chart:line");
            }
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var root = Assert.IsType<XElement>(SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml").Root);
        var legend = Assert.Single(root.Descendants(C + "legend"));
        Assert.Equal(nativeSide, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
        var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
        Assert.Equal("EFC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("6C21AA", (string?)paint.Element(A + "ln")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("19080", (string?)paint.Element(A + "ln")?.Attribute("w"));
        Assert.Equal("FFFFFF", (string?)root.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var plot = Assert.Single(root.Descendants(C + "plotArea"));
        Assert.Equal("ECAD87", (string?)plot.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Empty(plot.Descendants(C + "f"));
        Assert.Equal(new[] { "10", "72", "15" }, Points(plot.Descendants(C + "ser").First(), "numLit"));
        if (combination)
        {
            var overlay = Assert.Single(plot.Elements(C + "lineChart"));
            Assert.Equal(new[] { "8", "13", "14" }, Points(Assert.Single(overlay.Elements(C + "ser")), "numLit"));
        }
    }

    [Theory]
    [InlineData("end", "high", "true", "16pt", true, null)]
    [InlineData("bottom", "wide", "true", "16pt", true, null)]
    [InlineData("bottom", "high", "true", "16pt", true, "legend expansion that differs from its dock")]
    [InlineData("end", "high", "false", "16pt", false, "chart style property group is omitted")]
    [InlineData("end", "high", "true", "10pt", false, "chart style property group is omitted")]
    public async Task CalcAutomaticCombinationLegendMapsUniformFontAndDiagnosesOtherLayouts(
        string dock, string expansion, string automatic, string asianSize, bool retained, string? warning)
    {
        using var source = await CalcAutomaticLegendAsync(dock, expansion, automatic, asianSize, null);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        if (warning is null)
        {
            await SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None);
            Assert.Empty(diagnostics.Diagnostics);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Contains(warning, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
            output.SetLength(0);
            diagnostics.Diagnostics.Clear();
            source.Position = 0;
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
            Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains(warning, StringComparison.Ordinal));
        }
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        if (!retained)
        {
            Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
            return;
        }
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var legend = Assert.Single(chart.Descendants(C + "legend"));
        Assert.Equal(dock == "end" ? "r" : "b", (string?)legend.Element(C + "legendPos")?.Attribute("val"));
        Assert.Null(legend.Element(C + "layout"));
        Assert.Equal("1600", (string?)Assert.Single(legend.Descendants(A + "defRPr")).Attribute("sz"));
        Assert.Equal("19080", (string?)Assert.Single(legend.Descendants(A + "ln")).Attribute("w"));
        Assert.Equal(new[] { "EFC14A", "6C21AA" }, legend.Descendants(A + "srgbClr").Select(color => (string?)color.Attribute("val")));
        Assert.Single(chart.Descendants(C + "barChart"));
        Assert.Single(chart.Descendants(C + "lineChart"));
        Assert.Empty(chart.Descendants(C + "f"));
    }

    [Theory]
    [InlineData("masked-owner", true)]
    [InlineData("sibling-series", false)]
    public async Task AutomaticCombinationLegendRequiresDirectChartAndPlotOwnership(string mutation, bool retained)
    {
        using var source = await CalcAutomaticLegendAsync("end", "high", "true", "16pt", chart =>
        {
            if (mutation == "masked-owner")
            {
                var document = Assert.IsType<XDocument>(chart.Document);
                var automatic = Assert.Single(document.Descendants(Office + "automatic-styles"));
                automatic.AddFirst(new XElement(Style + "style", new XAttribute(Style + "name", "MaskedChart"),
                    new XAttribute(Style + "family", "paragraph"),
                    new XElement(OdfChart + "chart", new XAttribute(OdfChart + "class", "chart:line"))));
            }
            else
            {
                var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
                var line = plot.Elements(OdfChart + "series").Last();
                line.Remove();
                plot.AddAfterSelf(new XElement(OdfChart + "footer", line));
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        if (retained)
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
            Assert.Single(chart.Descendants(C + "lineChart"));
            Assert.Equal("1600", (string?)Assert.Single(chart.Descendants(C + "legend").Descendants(A + "defRPr")).Attribute("sz"));
        }
        else
        {
            Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
            Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("text-properties", StringComparison.Ordinal));
            Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("}y on element", StringComparison.Ordinal));
            Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("}legend-expansion on element", StringComparison.Ordinal));
        }
    }

    private static Task<MemoryStream> CalcAutomaticLegendAsync(string dock, string expansion, string automatic, string asianSize,
        Action<XElement>? change)
        => LocalLegendAsync("outline-wall", chart =>
        {
            XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
            XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
            var legend = Assert.Single(chart.Elements(OdfChart + "legend"));
            legend.SetAttributeValue(OdfChart + "legend-position", dock);
            legend.SetAttributeValue(Style + "legend-expansion", expansion);
            legend.SetAttributeValue(svg + "x", "1cm");
            legend.SetAttributeValue(svg + "y", "2cm");
            var document = Assert.IsType<XDocument>(chart.Document);
            var legendStyle = Assert.Single(document.Descendants(Style + "style"),
                e => (string?)e.Attribute(Style + "name") == "LegendPaint");
            Assert.Single(legendStyle.Elements(Style + "graphic-properties")).Attribute(Draw + "stroke")?.Remove();
            legendStyle.AddFirst(new XElement(Style + "chart-properties", new XAttribute(OdfChart + "auto-position", automatic)));
            legendStyle.Add(new XElement(Style + "text-properties", new XAttribute(fo + "font-size", "16pt"),
                new XAttribute(Style + "font-size-asian", asianSize), new XAttribute(Style + "font-size-complex", "16pt")));
            var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
            plot.Elements(OdfChart + "series").Last().SetAttributeValue(OdfChart + "class", "chart:line");
            change?.Invoke(chart);
        });

    [Theory]
    [InlineData("manual-overlay", "style-name")]
    [InlineData("overlay-with-plot-attribute", "data-source-has-labels")]
    [InlineData("incomplete", "style-name")]
    public async Task UnqualifiedLocalLegendKeepsTheChartOmissionAndDiagnosesBothFeatures(string mutation, string first)
    {
        using var source = await LocalLegendAsync("outline-wall", chart =>
        {
            if (mutation == "incomplete")
            {
                chart.Descendants(Table + "table-rows").Single().Elements().Last().Remove();
                return;
            }
            var plot = chart.Element(OdfChart + "plot-area")!;
            if (mutation == "overlay-with-plot-attribute") { plot.SetAttributeValue(OdfChart + "data-source-has-labels", "both"); }
            if (mutation == "manual-overlay")
            {
                XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
                plot.SetAttributeValue(svg + "x", "1cm");
                plot.SetAttributeValue(svg + "y", "1cm");
                plot.SetAttributeValue(svg + "width", "6cm");
                plot.SetAttributeValue(svg + "height", "3cm");
            }
            plot.Elements(OdfChart + "series").Last().SetAttributeValue(OdfChart + "class", "chart:line");
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(first, Assert.Single(diagnostics.Diagnostics).Message);
        diagnostics.Diagnostics.Clear();
        source.Position = 0;
        output.SetLength(0);
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(first, diagnostics.Diagnostics[0].Message);
        Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("style-name", StringComparison.Ordinal));
        Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("The chart is omitted.", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
    }

    [Fact]
    public Task UnmarkedLocalLineKeepsTypedLiteralsAndIndependentStroke() => AssertUnmarkedLocalLineAsync(false);

    [Fact]
    public Task UnmarkedLocalLineByRowsKeepsTypedLiteralsAndIndependentStroke() => AssertUnmarkedLocalLineAsync(true);

    private static async Task AssertUnmarkedLocalLineAsync(bool byRows)
    {
        using var source = await LocalChartAsync("Plan", "72.125", "line-unmarked", byRows);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(C + "lineChart"));
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Equal("standard", (string?)plot.Element(C + "grouping")?.Attribute("val"));
        var series = plot.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "Plan", "Actual" }, series.Select(s => s.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.All(series, s =>
        {
            Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(s, "strLit"));
            Assert.Equal("none", (string?)s.Element(C + "marker")?.Element(C + "symbol")?.Attribute("val"));
        });
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(series[0], "numLit"));
        Assert.Equal(new[] { "8", "13", "14" }, Points(series[1], "numLit"));
        var lines = series.Select(s => Assert.Single(s.Descendants(A + "ln"))).ToArray();
        Assert.Equal(new[] { "19800", "24480" }, lines.Select(line => (string?)line.Attribute("w")));
        Assert.Equal(new[] { "285BC4", "BA582B" }, lines.Select(line => (string?)line.Descendants(A + "srgbClr").Single().Attribute("val")));
        var sheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
        var cell = sheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B3");
        Assert.Equal("12", cell.Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("line-sparse", "standard", "gap")]
    [InlineData("line-sparse-span", "standard", "span")]
    [InlineData("line-sparse-zero", "standard", "zero")]
    [InlineData("line-stacked-zero-sparse", "stacked", "zero")]
    [InlineData("line-stacked-zero-sparse-percent", "percentStacked", "zero")]
    public Task LocalLineKeepsTheOriginalIndicesOfMissingNumericPoints(string mutation, string grouping, string blankMode)
        => AssertLocalLineMissingPointIndicesAsync(mutation, grouping, blankMode, false);

    [Theory]
    [InlineData("line-sparse-span", "standard", "span")]
    [InlineData("line-stacked-zero-sparse", "stacked", "zero")]
    [InlineData("line-stacked-zero-sparse-percent", "percentStacked", "zero")]
    public Task LocalLineByRowsKeepsTheOriginalIndicesOfMissingNumericPoints(string mutation, string grouping, string blankMode)
        => AssertLocalLineMissingPointIndicesAsync(mutation, grouping, blankMode, true);

    private static async Task AssertLocalLineMissingPointIndicesAsync(string mutation, string grouping, string blankMode, bool byRows)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mutation, byRows);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(C + "lineChart"));
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Equal(grouping, (string?)plot.Element(C + "grouping")?.Attribute("val"));
        Assert.Equal(blankMode, (string?)chart.Descendants(C + "dispBlanksAs").Single().Attribute("val"));
        var axis = Assert.Single(chart.Descendants(C + "valAx"));
        var picture = Assert.IsType<XElement>(axis.Element(C + "numFmt"));
        Assert.Equal(grouping == "percentStacked" ? "[$-409]0%" : "[$-409]General", (string?)picture.Attribute("formatCode"));
        Assert.Equal("0", (string?)picture.Attribute("sourceLinked"));
        var values = plot.Descendants(C + "numLit").Last();
        Assert.Equal("3", (string?)values.Element(C + "ptCount")?.Attribute("val"));
        var points = values.Elements(C + "pt").ToArray();
        Assert.Equal(new[] { "0", "2" }, points.Select(point => (string?)point.Attribute("idx")));
        Assert.Equal(new[] { "8", "14" }, points.Select(point => point.Element(C + "v")?.Value));
    }

    [Theory]
    [InlineData("line-unmarked", false, "cubic-spline", "1", "0", null)]
    [InlineData("line-unmarked", true, "b-spline", "1", "0", null)]
    [InlineData("line-unmarked", false, "cubic-spline", null, "1", "Native chart smoothing approximates the ODF spline.")]
    [InlineData("line-unmarked", true, "b-spline", "14", "1", "Native chart smoothing approximates the ODF spline.")]
    [InlineData("line-unmarked", true, "step-center-x", null, "0", "Stepped chart interpolation has no native mapping. Straight segments are used.")]
    [InlineData("line-stacked-zero-sparse-percent", true, "cubic-spline", "20", "1", "Native chart smoothing approximates the ODF spline.")]
    public async Task LocalLineInterpolationKeepsEditableLiterals(string mutation, bool byRows, string interpolation,
        string? resolution, string smooth, string? warning)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mutation, byRows);
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, Part);
            var plot = Assert.Single(chart.Descendants(OdfChart + "plot-area"));
            var style = SpreadsheetChartTests.StyleProperties(chart, plot, "LocalLineCurve");
            style.SetAttributeValue(OdfChart + "interpolation", interpolation);
            style.SetAttributeValue(OdfChart + "spline-resolution", resolution);
            if (interpolation == "b-spline") { style.SetAttributeValue(OdfChart + "spline-order", "2"); }
            SpreadsheetChartTests.Write(zip, Part, chart);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        if (warning is not null)
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Contains(warning, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
            Assert.Equal(0, budget.Current);
            output.SetLength(0);
            source.Position = 0;
            diagnostics.Diagnostics.Clear();
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
            Assert.Contains(warning, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        }
        else
        {
            await SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None);
            Assert.Empty(diagnostics.Diagnostics);
        }
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var workbook = new ZipArchive(output, ZipArchiveMode.Read);
        var converted = SpreadsheetConversionTests.ReadXml(workbook, "xl/charts/chart1.xml");
        var line = Assert.Single(converted.Descendants(C + "lineChart"));
        Assert.Empty(line.Descendants(C + "f"));
        Assert.Equal(smooth, (string?)line.Element(C + "smooth")?.Attribute("val"));
        var series = line.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "Plan", "Actual" }, series.Select(item => item.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(series[0], "numLit"));
        Assert.All(series, item =>
        {
            Assert.Equal(smooth, (string?)item.Element(C + "smooth")?.Attribute("val"));
            Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(item, "strLit"));
        });
    }

    [Theory]
    [InlineData(false, "400%", "200%", "400000", "200000")]
    [InlineData(true, "250%", "300%", "250000", "300000")]
    public async Task LocalLineDashesKeepIndependentStrokesAndDiagnoseTheSharedPreset(bool shared,
        string length, string space, string nativeLength, string nativeSpace)
    {
        const string message = "A named chart dash preset cannot retain shared editing in XLSX.";
        using var source = await LocalLineDashAsync(length, space, shared ? 2 : 1, false, null);
        using var target = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
            source, target, new(UnsupportedContentHandling.Strict), budget, strict, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, target.Length);
        Assert.Equal(0, budget.Current);
        Assert.Contains(message, Assert.Single(strict.Diagnostics).Message);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, target, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        Assert.Contains(message, Assert.Single(lossy.Diagnostics).Message);
        await SpreadsheetFormulaTests.Validate(target);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var series = Assert.Single(chart.Descendants(C + "lineChart")).Elements(C + "ser").ToArray();
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(series[0], "numLit"));
        Assert.Equal(new[] { "8", "13", "14" }, Points(series[1], "numLit"));
        var lines = series.Select(item => Assert.Single(item.Descendants(A + "ln"))).ToArray();
        Assert.Equal(new[] { "19800", "24480" }, lines.Select(line => (string?)line.Attribute("w")));
        Assert.Equal(new[] { "285BC4", "BA582B" }, lines.Select(line => (string?)Assert.Single(line.Descendants(A + "srgbClr")).Attribute("val")));
        Assert.All(lines.Take(shared ? 2 : 1), line =>
        {
            var stop = Assert.Single(line.Descendants(A + "ds"));
            Assert.Equal(nativeLength, (string?)stop.Attribute("d"));
            Assert.Equal(nativeSpace, (string?)stop.Attribute("sp"));
        });
        if (!shared) { Assert.Empty(lines[1].Descendants(A + "ds")); }
    }

    [Theory]
    [InlineData("0.4cm", "200%", false)]
    [InlineData("400%", "invalid", false)]
    [InlineData("400%", "0%", false)]
    [InlineData("400%", "200%", true)]
    public async Task UnqualifiedLocalLineDashKeepsTheExistingOmission(string length, string space, bool duplicate)
    {
        using var source = await LocalLineDashAsync(length, space, 1, duplicate, null);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, diagnostic => diagnostic.Message.Contains("Dashed chart strokes use a solid line.", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
    }

    [Fact]
    public async Task EquivalentLocalLineDashSlotsProduceTheSameEditablePicture()
    {
        using var first = await LocalLineDashAsync("400%", "200%", 1, false, UseFirstDashSlot);
        using var second = await LocalLineDashAsync("400%", "200%", 1, false, null);
        using var firstOutput = new MemoryStream();
        using var secondOutput = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var firstDiagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var secondDiagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(first, firstOutput, new(UnsupportedContentHandling.AllowLossy), budget, firstDiagnostics, CancellationToken.None);
        await SpreadsheetConverter.ConvertAsync(second, secondOutput, new(UnsupportedContentHandling.AllowLossy), budget, secondDiagnostics, CancellationToken.None);
        Assert.Equal(Assert.Single(secondDiagnostics.Diagnostics), Assert.Single(firstDiagnostics.Diagnostics));
        Assert.Equal(secondOutput.ToArray(), firstOutput.ToArray());
    }

    [Theory]
    [InlineData("1", "1", "137000,420000")]
    [InlineData("2", "1", "137000,137000,420000")]
    [InlineData("1", "2", "137000,420000,420000")]
    [InlineData("2", "2", "137000,137000,420000,420000")]
    public async Task LocalLineDashKeepsBothSegmentGroupsInOrder(string firstCount, string secondCount, string lengths)
    {
        using var source = await LocalLineDashAsync("420%", "223%", 1, false, dash =>
        {
            dash.SetAttributeValue(Draw + "dots1", firstCount);
            dash.SetAttributeValue(Draw + "dots1-length", "137%");
            dash.SetAttributeValue(Draw + "dots2", secondCount);
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("cannot retain shared editing", Assert.Single(diagnostics.Diagnostics).Message);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var custom = Assert.Single(chart.Descendants(A + "custDash"));
        Assert.Equal(lengths.Split(','), custom.Elements(A + "ds").Select(stop => (string?)stop.Attribute("d")));
        Assert.All(custom.Elements(A + "ds"), stop => Assert.Equal("223000", (string?)stop.Attribute("sp")));
    }

    [Theory]
    [InlineData("line-named-square-diamond", false, "400000", "square")]
    [InlineData("line-named-circle-diamond", true, "137000,400000,400000", "circle")]
    public async Task NamedMarkersAndRelativeDashesStayEditableTogether(string mutation, bool twoGroups, string lengths, string symbol)
    {
        using var source = await LocalLineDashAsync("400%", "200%", 1, false, dash =>
        {
            if (!twoGroups) { return; }
            dash.SetAttributeValue(Draw + "dots1", "1");
            dash.SetAttributeValue(Draw + "dots1-length", "137%");
            dash.SetAttributeValue(Draw + "dots2", "2");
        }, mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(2, diagnostics.Diagnostics.Count);
        Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("cannot retain shared editing", StringComparison.Ordinal));
        Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("marker paint can stay fixed", StringComparison.Ordinal));
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var line = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml").Descendants(C + "lineChart"));
        Assert.Empty(line.Descendants(C + "f"));
        var series = line.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(series[0], "numLit"));
        var firstStroke = Assert.Single(series[0].Descendants(A + "custDash"));
        Assert.Equal(lengths.Split(','), firstStroke.Elements(A + "ds").Select(stop => (string?)stop.Attribute("d")));
        Assert.All(firstStroke.Elements(A + "ds"), stop => Assert.Equal("200000", (string?)stop.Attribute("sp")));
        Assert.Empty(series[1].Descendants(A + "custDash"));
        Assert.Equal(new[] { symbol, "diamond" }, series.Select(item => (string?)item.Element(C + "marker")?.Element(C + "symbol")?.Attribute("val")));
    }

    [Theory]
    [InlineData("round", "round", "230%", "rnd", "236000,484000", "131000")]
    [InlineData("rect", "round", "223%", "rnd", "236000,484000", "124000")]
    [InlineData("round", "square", "223%", "sq", "137000,385000", "223000")]
    [InlineData("rect", "round", "198%", null, "137000,385000", "198000")]
    public async Task LocalLineDashKeepsQualifiedExplicitCaps(string shape, string cap, string space, string? nativeCap,
        string lengths, string nativeSpace)
    {
        using var source = await LocalLineDashAsync("385%", space, 1, false, dash =>
        {
            dash.SetAttributeValue(Draw + "style", shape);
            dash.SetAttributeValue(Draw + "dots1", "1");
            dash.SetAttributeValue(Draw + "dots1-length", "137%");
        }, "line-unmarked", cap);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("cannot retain shared editing", StringComparison.Ordinal));
        Assert.Equal(nativeCap is null, diagnostics.Diagnostics.Any(row => row.Message.Contains("stroke-linecap", StringComparison.Ordinal)));
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var line = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml").Descendants(C + "lineChart"));
        var series = line.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(series[0], "numLit"));
        var stroke = Assert.IsType<XElement>(series[0].Element(C + "spPr")?.Element(A + "ln"));
        Assert.Equal(nativeCap, (string?)stroke.Attribute("cap"));
        var stops = stroke.Descendants(A + "ds").ToArray();
        Assert.Equal(lengths.Split(','), stops.Select(stop => (string?)stop.Attribute("d")));
        Assert.All(stops, stop => Assert.Equal(nativeSpace, (string?)stop.Attribute("sp")));
        Assert.Null(series[1].Element(C + "spPr")?.Element(A + "ln")?.Attribute("cap"));
    }

    [Theory]
    [InlineData(null, "300%", "rect")]
    [InlineData("3", "300%", "rect")]
    [InlineData("1", "0.4cm", "rect")]
    [InlineData("1", "300%", "round")]
    public async Task LocalLineDashRejectsUnqualifiedSegmentGroups(string? count, string length, string style)
    {
        using var source = await LocalLineDashAsync("400%", "200%", 1, false, dash =>
        {
            dash.SetAttributeValue(Draw + "dots1", count);
            dash.SetAttributeValue(Draw + "dots1-length", length);
            dash.SetAttributeValue(Draw + "style", style);
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, diagnostic => diagnostic.Message.Contains("Dashed chart strokes use a solid line.", StringComparison.Ordinal));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
    }

    [Fact]
    public async Task UnusedFirstSlotDashDoesNotChangeThePlainLocalLine()
    {
        using var source = await LocalLineDashAsync("400%", "200%", 0, false, UseFirstDashSlot);
        using var plain = await LocalChartAsync("Plan", "72.125", "line-unmarked");
        using var plainOutput = await SpreadsheetFormulaTests.Convert(plain);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("cannot retain shared editing", Assert.Single(diagnostics.Diagnostics).Message);
        Assert.Equal(plainOutput.ToArray(), output.ToArray());
    }

    private static void UseFirstDashSlot(XElement dash)
    {
        var count = Assert.IsType<XAttribute>(dash.Attribute(Draw + "dots2"));
        var length = Assert.IsType<XAttribute>(dash.Attribute(Draw + "dots2-length"));
        dash.SetAttributeValue(Draw + "dots1", count.Value);
        dash.SetAttributeValue(Draw + "dots1-length", length.Value);
        count.Remove();
        length.Remove();
    }

    private static Task<MemoryStream> LocalLineDashAsync(string length, string space, int seriesCount, bool duplicate,
        Action<XElement>? changeDash)
        => LocalLineDashAsync(length, space, seriesCount, duplicate, changeDash, "line-unmarked");

    private static async Task<MemoryStream> LocalLineDashAsync(string length, string space, int seriesCount, bool duplicate,
        Action<XElement>? changeDash, string mutation, string? lineCap = null)
    {
        var source = await LocalChartAsync("Plan", "72.125", mutation);
        try
        {
            using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
            {
                var document = SpreadsheetConversionTests.ReadXml(zip, Part);
                foreach (var series in document.Descendants(OdfChart + "series").Take(seriesCount))
                {
                    var styleName = (string?)series.Attribute(OdfChart + "style-name");
                    var style = Assert.Single(document.Descendants(Style + "style"),
                        element => (string?)element.Attribute(Style + "name") == styleName);
                    var graphic = Assert.Single(style.Elements(Style + "graphic-properties"));
                    graphic.SetAttributeValue(Draw + "stroke", "dash");
                    graphic.SetAttributeValue(Draw + "stroke-dash", "NamedDash");
                    graphic.SetAttributeValue(Svg + "stroke-linecap", lineCap);
                }
                SpreadsheetChartTests.Write(zip, Part, document);
                var dash = new XElement(Draw + "stroke-dash", new XAttribute(Draw + "name", "NamedDash"),
                    new XAttribute(Draw + "style", "rect"), new XAttribute(Draw + "dots2", "1"),
                    new XAttribute(Draw + "dots2-length", length), new XAttribute(Draw + "distance", space));
                changeDash?.Invoke(dash);
                WriteChartDash(zip, dash, duplicate);
            }
            source.Position = 0;
            return source;
        }
        catch
        {
            await source.DisposeAsync();
            throw;
        }
    }

    private static void WriteChartDash(ZipArchive zip, XElement dash, bool duplicate)
    {
        var styles = new XElement(Office + "styles", dash);
        if (duplicate) { styles.Add(new XElement(dash)); }
        const string companion = "Quarterly results/styles.xml";
        SpreadsheetChartTests.Write(zip, companion,
            new XDocument(new XElement(Office + "document-styles", new XAttribute(Office + "version", "1.3"), styles)));
        XNamespace manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
        var package = SpreadsheetConversionTests.ReadXml(zip, "META-INF/manifest.xml");
        Assert.IsType<XElement>(package.Root).Add(new XElement(manifest + "file-entry",
            new XAttribute(manifest + "full-path", companion), new XAttribute(manifest + "media-type", "text/xml")));
        SpreadsheetChartTests.Write(zip, "META-INF/manifest.xml", package);
    }

    [Theory]
    [InlineData("line-fixed-one-decimal", "0.0")]
    [InlineData("line-fixed-three-decimals", "0.000")]
    [InlineData("line-fixed-en-us", "[$-409]0.00")]
    [InlineData("line-fixed-percent", "0%")]
    [InlineData("line-fixed-one-decimal-percent", "0.0%")]
    [InlineData("line-fixed-en-us-percent", "[$-409]0.00%")]
    [InlineData("line-fixed-optional-decimal", "0.0#")]
    [InlineData("line-fixed-optional-percent", "0.0#%")]
    [InlineData("line-fixed-en-gb-percent", "[$-809]0.0%")]
    [InlineData("line-fixed-en-us-grouped-decimal", "[$-409]#,##0.00")]
    [InlineData("line-fixed-de-de-grouped-decimal", "[$-407]#,##0.0#")]
    public async Task LocalLineValueAxisKeepsAnUnlinkedMandatoryDecimalPicture(string mutation, string picture)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mutation);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var axis = Assert.Single(chart.Descendants(C + "valAx"));
        var format = Assert.IsType<XElement>(axis.Element(C + "numFmt"));
        Assert.Equal(picture, (string?)format.Attribute("formatCode"));
        Assert.Equal("0", (string?)format.Attribute("sourceLinked"));
        var line = Assert.Single(chart.Descendants(C + "lineChart"));
        Assert.Empty(line.Descendants(C + "f"));
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(line.Elements(C + "ser").First(), "numLit"));
    }

    [Theory]
    [InlineData("line-fixed-all-optional-decimal", "0.###", "leaves a decimal point in Excel")]
    [InlineData("line-fixed-all-optional-percent", "0.##%", "leaves a decimal point in Excel")]
    [InlineData("line-fixed-all-optional-no-replacement-percent", "0.##%", "optional-decimal chart format leaves a decimal point in Excel")]
    [InlineData("line-fixed-en-gb-all-optional-percent", "[$-809]0.###%", "leaves a decimal point in Excel")]
    [InlineData("line-fixed-fr-fr-percent", "[$-40C]0.00%", "editor's decimal separator")]
    [InlineData("line-fixed-fr-fr-mixed-percent", "[$-40C]0.0#%", "editor's decimal separator")]
    [InlineData("line-fixed-de-de-percent", "[$-407]0.00%", "editor's decimal separator")]
    public async Task ChartLocalValueAxisStaysEditableWithADisplayDiagnostic(string mutation, string picture, string warning)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var message = Assert.Single(diagnostics.Diagnostics).Message;
        Assert.Contains(warning, message, StringComparison.Ordinal);

        diagnostics.Diagnostics.Clear();
        source.Position = 0;
        output.SetLength(0);
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(message, Assert.Single(diagnostics.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var format = Assert.IsType<XElement>(Assert.Single(chart.Descendants(C + "valAx")).Element(C + "numFmt"));
        Assert.Equal(picture, (string?)format.Attribute("formatCode"));
        Assert.Equal("0", (string?)format.Attribute("sourceLinked"));
        var line = Assert.Single(chart.Descendants(C + "lineChart"));
        Assert.Empty(line.Descendants(C + "f"));
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(line.Elements(C + "ser").First(), "numLit"));
    }

    [Theory]
    [InlineData("line-wall-solid", true)]
    [InlineData("line-wall-outline", false)]
    [InlineData("line-wall-opacity", false)]
    [InlineData("line-wall-floor", false)]
    public async Task LocalLineWallPaintRequiresAnOpaqueUnoutlinedWall(string mutation, bool retained)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        if (retained) { await SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None); }
        else
        {
            var refusal = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, refusal.Failure);
            Assert.Contains("This plot-area element is omitted.", Assert.Single(diagnostics.Diagnostics).Message);
            diagnostics.Diagnostics.Clear();
            source.Position = 0;
            output.SetLength(0);
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        }
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(C + "plotArea"));
        var line = Assert.IsType<XElement>(plot.Element(C + "lineChart"));
        Assert.Empty(line.Descendants(C + "f"));
        var paint = plot.Element(C + "spPr");
        if (retained)
        {
            Assert.Empty(diagnostics.Diagnostics);
            Assert.Equal("D9D9D9", (string?)paint?.Descendants(A + "srgbClr").Single().Attribute("val"));
            Assert.NotNull(paint?.Element(A + "ln")?.Element(A + "noFill"));
        }
        else { Assert.Null(paint); }
        Assert.Null(chart.Root?.Element(C + "spPr"));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("line-named-square-diamond", "square", "diamond")]
    [InlineData("line-named-circle-diamond", "circle", "diamond")]
    [InlineData("line-named-cross-plus", "x", "plus")]
    [InlineData("line-named-triangle-dash", "triangle", "dash")]
    public async Task NamedSeriesMarkersKeepEditableLocalLinesWithADiagnostic(string mutation, string first, string second)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var markerWarning = Assert.Single(diagnostics.Diagnostics).Message;
        Assert.Contains("marker paint can stay fixed", markerWarning, StringComparison.Ordinal);
        diagnostics.Diagnostics.Clear();
        source.Position = 0;
        output.SetLength(0);
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(markerWarning, Assert.Single(diagnostics.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var line = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml").Descendants(C + "lineChart"));
        Assert.Empty(line.Descendants(C + "f"));
        Assert.Equal("1", (string?)line.Element(C + "marker")?.Attribute("val"));
        var series = line.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(series[0], "numLit"));
        var marks = series.Select(item => Assert.IsType<XElement>(item.Element(C + "marker"))).ToArray();
        Assert.Equal(new[] { first, second }, marks.Select(mark => (string?)mark.Element(C + "symbol")?.Attribute("val")));
        Assert.Equal(new[] { "8", "6" }, marks.Select(mark => (string?)mark.Element(C + "size")?.Attribute("val")));
        Assert.Equal(new[] { "285BC4", "BA582B" }, marks.Select(mark => (string?)Assert.Single(mark.Descendants(A + "srgbClr")).Attribute("val")));
    }

    [Theory]
    [InlineData("square", "8pt", "8", "plain")]
    [InlineData("circle", "0.212cm", "6", "plain")]
    [InlineData("diamond", "9pt", "9", "plain")]
    [InlineData("square", "8pt", "8", "same")]
    [InlineData("square", "8pt", null, "paint")]
    [InlineData("circle", "6pt", "6", "repeat")]
    [InlineData("circle", "6pt", null, "repeat-overrun")]
    [InlineData("star", "8pt", null, "plain")]
    public async Task LocalLinePointMarkersKeepOnlyQualifiedGeometry(string symbol, string width, string? size, string mode)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mode == "same" ? "line-named-square-diamond" : "line-unmarked");
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, Part);
            var series = document.Descendants(OdfChart + "series").First();
            series.Elements(OdfChart + "data-point").Remove();
            var point = new XElement(OdfChart + "data-point");
            series.Add(new XElement(OdfChart + "data-point"), point);
            if (mode is "repeat" or "repeat-overrun")
            { point.SetAttributeValue(OdfChart + "repeated", mode == "repeat" ? "2" : "3"); }
            var properties = SpreadsheetChartTests.StyleProperties(document, point, "LocalPoint");
            properties.SetAttributeValue(OdfChart + "symbol-type", "named-symbol");
            properties.SetAttributeValue(OdfChart + "symbol-name", symbol);
            properties.SetAttributeValue(OdfChart + "symbol-width", width);
            properties.SetAttributeValue(OdfChart + "symbol-height", width);
            if (mode == "paint")
            { Assert.IsType<XElement>(properties.Parent).Add(new XElement(Style + "graphic-properties", new XAttribute(Svg + "stroke-color", "#A48821"))); }
            SpreadsheetChartTests.Write(zip, Part, document);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var native = new ZipArchive(output, ZipArchiveMode.Read);
        if (size is null)
        {
            Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("A chart-local line chart requires", StringComparison.Ordinal));
            Assert.Null(native.GetEntry("xl/charts/chart1.xml"));
            return;
        }
        Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("Inherited marker paint may lag", StringComparison.Ordinal));
        var chart = Assert.Single(SpreadsheetConversionTests.ReadXml(native, "xl/charts/chart1.xml").Descendants(C + "lineChart"));
        Assert.Equal("1", (string?)chart.Element(C + "marker")?.Attribute("val"));
        Assert.Empty(chart.Descendants(C + "f"));
        var line = chart.Elements(C + "ser").First();
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(line, "numLit"));
        var points = line.Elements(C + "dPt").ToArray();
        var indices = points.Select(point => (string?)point.Element(C + "idx")?.Attribute("val"));
        Assert.Equal(mode == "repeat" ? new[] { "1", "2" } : ["1"], indices);
        Assert.All(points, point =>
        {
            Assert.Equal(symbol, (string?)point.Element(C + "marker")?.Element(C + "symbol")?.Attribute("val"));
            Assert.Equal(size, (string?)point.Element(C + "marker")?.Element(C + "size")?.Attribute("val"));
            Assert.Equal("285BC4", (string?)Assert.Single(point.Descendants(A + "srgbClr")).Attribute("val"));
            Assert.Null(point.Element(C + "spPr"));
        });
    }

    [Theory]
    [InlineData("line-marked")]
    [InlineData("line-wall-marked")]
    [InlineData("line-named-unequal")]
    [InlineData("line-named-fractional")]
    [InlineData("line-named-star")]
    [InlineData("line-stacked")]
    [InlineData("line-bare-values")]
    [InlineData("line-linked-alternate-format")]
    [InlineData("line-fixed-grouped-decimal")]
    [InlineData("line-fixed-fr-fr-grouped-decimal")]
    [InlineData("line-fixed-en-us-grouped-all-optional")]
    [InlineData("line-linked-de-de-grouped-decimal")]
    [InlineData("line-fixed-fr-fr")]
    [InlineData("line-linked-percent")]
    [InlineData("line-fixed-fr-fr-spaced-percent")]
    [InlineData("line-translucent")]
    public Task UnqualifiedLocalLineIsDiagnosedAndOmitted(string mutation) => AssertUnqualifiedLocalLineAsync(mutation, false);

    [Theory]
    [InlineData("line-row-wrong-label")]
    [InlineData("line-row-shared-style")]
    public Task UnqualifiedLocalLineByRowsIsDiagnosedAndOmitted(string mutation) => AssertUnqualifiedLocalLineAsync(mutation, true);

    private static async Task AssertUnqualifiedLocalLineAsync(string mutation, bool byRows)
    {
        using var source = await LocalChartAsync("Plan", "72.125", mutation, byRows);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var refusal = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, refusal.Failure);
        Assert.Equal(Part, Assert.Single(diagnostics.Diagnostics).Part);
        if (byRows) { Assert.Contains("series-source", diagnostics.Diagnostics[0].Message, StringComparison.Ordinal); }
        diagnostics.Diagnostics.Clear();
        source.Position = 0;
        output.SetLength(0);
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("A chart-local line chart requires", StringComparison.Ordinal));
        if (mutation == "line-wall-marked")
        { Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("This plot-area element is omitted.", StringComparison.Ordinal)); }
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
    }

    [Theory]
    [InlineData("absolute")]
    [InlineData("relative")]
    public async Task LocalAreaKeepsIndependentEditableLiteralsAndPairedLegendPaint(string address)
    {
        using var source = await LocalAreaAsync(address);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var area = Assert.Single(chart.Descendants(C + "areaChart"));
        Assert.Equal("standard", (string?)area.Element(C + "grouping")?.Attribute("val"));
        var series = area.Elements(C + "ser").ToArray();
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Equal(new[] { "Planned", "Actual" }, series.Select(s => s.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.All(series, s => Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(s, "strLit")));
        Assert.Equal(new[] { "10", "72", "15" }, Points(series[0], "numLit"));
        Assert.Equal(new[] { "8", "13", "14" }, Points(series[1], "numLit"));
        var legend = Assert.Single(chart.Descendants(C + "legend"));
        var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
        Assert.Equal("EFC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("6C21AA", (string?)paint.Element(A + "ln")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var worksheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
        Assert.Equal("12", worksheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B3").Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("dense", true)]
    [InlineData("line-blank", false)]
    [InlineData("typed-line-blank", true)]
    [InlineData("line-zero", true)]
    [InlineData("area-blank", true)]
    [InlineData("area-shared-blank-line-zero", true)]
    [InlineData("area-edge-blanks-empty-line", true)]
    [InlineData("line-first-blank", true)]
    [InlineData("line-last-blank", true)]
    [InlineData("line-two-blanks", true)]
    [InlineData("line-first-and-last-blank", true)]
    [InlineData("line-empty", true)]
    [InlineData("area-empty", true)]
    [InlineData("area-empty-sparse-line", true)]
    [InlineData("both-empty", false)]
    [InlineData("area-empty-untyped", false)]
    [InlineData("fixed-axis", false)]
    [InlineData("legend", false)]
    [InlineData("right-legend", true)]
    [InlineData("wide-bottom-legend", true)]
    [InlineData("typed-line-blank-right-legend", true)]
    [InlineData("bold-right-legend", false)]
    [InlineData("high-bottom-legend", false)]
    [InlineData("painted-right-legend", true)]
    [InlineData("painted-wide-bottom-legend", true)]
    [InlineData("painted-high-bottom-legend", false)]
    [InlineData("translucent-right-legend", true)]
    [InlineData("translucent-wide-bottom-legend", true)]
    [InlineData("fractional-opacity-legend", false)]
    [InlineData("translucent-outline-legend", false)]
    public async Task ChartLocalAreaAndLineKeepSeparateEditableDataOnOneScale(string profile, bool supported)
    {
        var plainLegend = profile is "right-legend" or "wide-bottom-legend" or "typed-line-blank-right-legend";
        var fillOpacity = profile switch
        {
            "translucent-right-legend" => "55%",
            "translucent-wide-bottom-legend" => "37%",
            "fractional-opacity-legend" => "55.5%",
            _ => null
        };
        var paintedLegend = fillOpacity is not null || profile is "painted-right-legend" or "painted-wide-bottom-legend"
            or "painted-high-bottom-legend" or "translucent-outline-legend";
        var wideBottomLegend = profile is "wide-bottom-legend" or "painted-wide-bottom-legend" or "translucent-wide-bottom-legend";
        var typedLineBlank = profile is "typed-line-blank" or "typed-line-blank-right-legend";
        using var source = await LocalAreaAsync("relative");
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var part = SpreadsheetConversionTests.ReadXml(zip, Part);
            var plot = Assert.Single(part.Descendants(OdfChart + "plot-area"));
            SpreadsheetChartTests.StyleProperties(part, plot, "LocalAreaLinePlot")
                .SetAttributeValue(OdfChart + "treat-empty-cells", "use-zero");
            plot.Elements(OdfChart + "series").Last().SetAttributeValue(OdfChart + "class", "chart:line");
            var legend = Assert.Single(part.Descendants(OdfChart + "legend"));
            var legendStyleName = (string?)legend.Attribute(OdfChart + "style-name");
            var legendStyle = Assert.Single(part.Descendants(Style + "style"), e => (string?)e.Attribute(Style + "name") == legendStyleName);
            if (plainLegend || paintedLegend || profile is "bold-right-legend" or "high-bottom-legend")
            {
                XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
                var text = new XElement(Style + "text-properties", new XAttribute(fo + "font-size", "10pt"),
                    new XAttribute(Style + "font-size-asian", "10pt"), new XAttribute(Style + "font-size-complex", "10pt"));
                if (profile == "bold-right-legend") { text.SetAttributeValue(fo + "font-weight", "bold"); }
                var graphic = new XElement(Style + "graphic-properties",
                    new XAttribute(Draw + "fill", paintedLegend ? "solid" : "none"));
                if (paintedLegend)
                {
                    graphic.SetAttributeValue(Draw + "fill-color", "#efc14a");
                    graphic.SetAttributeValue(Svg + "stroke-color", "#6c21aa");
                    graphic.SetAttributeValue(Svg + "stroke-width", "0.055cm");
                    graphic.SetAttributeValue(Draw + "opacity", fillOpacity);
                    if (profile == "translucent-outline-legend") { graphic.SetAttributeValue(Svg + "stroke-opacity", "66%"); }
                }
                else { graphic.SetAttributeValue(Draw + "stroke", "none"); }
                legendStyle.ReplaceNodes(
                    new XElement(Style + "chart-properties", new XAttribute(OdfChart + "auto-position", "true")), graphic, text);
                legend.SetAttributeValue(OdfChart + "legend-position",
                    wideBottomLegend || profile is "high-bottom-legend" or "painted-high-bottom-legend" ? "bottom" : "end");
                legend.SetAttributeValue(Style + "legend-expansion", wideBottomLegend ? "wide" : "high");
            }
            else if (profile != "legend")
            {
                legend.Remove();
                legendStyle.Remove();
            }
            if (typedLineBlank || profile is "line-zero" or "line-blank" or "area-blank"
                or "line-first-blank" or "line-last-blank" or "line-two-blanks" or "line-first-and-last-blank"
                or "line-empty" or "area-empty" or "area-empty-sparse-line" or "both-empty" or "area-empty-untyped"
                or "area-shared-blank-line-zero" or "area-edge-blanks-empty-line")
            {
                var table = Assert.Single(part.Descendants(Table + "table"));
                var rows = table.Descendants(Table + "table-row").ToArray();
                if (profile is "area-empty" or "area-empty-sparse-line" or "both-empty" or "area-empty-untyped")
                {
                    foreach (var row in rows.Skip(1))
                    {
                        var area = row.Elements(Table + "table-cell").ElementAt(1);
                        if (profile == "area-empty-untyped") { area.ReplaceWith(new XElement(Table + "table-cell")); }
                        else { WriteNumeric(area, "NaN"); }
                        if (profile == "both-empty") { WriteNumeric(row.Elements(Table + "table-cell").ElementAt(2), "NaN"); }
                    }
                    if (profile == "area-empty-sparse-line")
                    {
                        WriteNumeric(rows[1].Elements(Table + "table-cell").ElementAt(2), "NaN");
                        WriteNumeric(rows[3].Elements(Table + "table-cell").ElementAt(2), "NaN");
                    }
                }
                else if (profile == "area-shared-blank-line-zero")
                {
                    WriteNumeric(rows[2].Elements(Table + "table-cell").ElementAt(1), "NaN");
                    WriteNumeric(rows[2].Elements(Table + "table-cell").ElementAt(2), "NaN");
                    WriteNumeric(rows[3].Elements(Table + "table-cell").ElementAt(2), "0");
                }
                else if (profile == "area-edge-blanks-empty-line")
                {
                    WriteNumeric(rows[1].Elements(Table + "table-cell").ElementAt(1), "NaN");
                    WriteNumeric(rows[3].Elements(Table + "table-cell").ElementAt(1), "NaN");
                    foreach (var row in rows.Skip(1))
                    {
                        WriteNumeric(row.Elements(Table + "table-cell").ElementAt(2), "NaN");
                    }
                }
                else
                {
                    var point = profile switch { "line-first-blank" or "line-first-and-last-blank" => 1, "line-last-blank" => 3, _ => 2 };
                    var cell = rows[point].Elements(Table + "table-cell").ElementAt(profile == "area-blank" ? 1 : 2);
                    if (profile == "line-blank") { cell.ReplaceWith(new XElement(Table + "table-cell")); }
                    else { WriteNumeric(cell, profile == "line-zero" ? "0" : "NaN"); }
                    if (profile is "line-first-and-last-blank" or "line-empty")
                    {
                        WriteNumeric(rows[3].Elements(Table + "table-cell").ElementAt(2), "NaN");
                        if (profile == "line-empty") { WriteNumeric(rows[1].Elements(Table + "table-cell").ElementAt(2), "NaN"); }
                    }
                    if (profile == "line-two-blanks")
                    {
                        rows[^1].AddAfterSelf(new XElement(rows[^1]));
                        Assert.Single(plot.Descendants(OdfChart + "categories"))
                            .SetAttributeValue(Table + "cell-range-address", "local-table.A2:.A5");
                        var series = plot.Elements(OdfChart + "series").ToArray();
                        series[0].SetAttributeValue(OdfChart + "values-cell-range-address", "local-table.B2:.B5");
                        series[1].SetAttributeValue(OdfChart + "values-cell-range-address", "local-table.C2:.C5");
                        WriteNumeric(rows[3].Elements(Table + "table-cell").ElementAt(2), "NaN");
                    }
                }
            }

            static void WriteNumeric(XElement cell, string value)
            {
                cell.SetAttributeValue(Office + "value", value);
                Assert.Single(cell.Elements(Text + "p")).Value = value;
            }
            if (profile == "fixed-axis")
            {
                var axis = Assert.Single(plot.Elements(OdfChart + "axis"), node =>
                    (string?)node.Attribute(OdfChart + "dimension") == "y");
                SpreadsheetChartTests.StyleProperties(part, axis, "LocalAreaLineValueAxis")
                    .SetAttributeValue(OdfChart + "maximum", "100");
            }
            SpreadsheetChartTests.Write(zip, Part, part);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (supported)
        {
            await SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None);
            Assert.Empty(sink.Diagnostics);
            await SpreadsheetFormulaTests.Validate(output);
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
            var plot = Assert.Single(chart.Descendants(C + "plotArea"));
            var area = Assert.Single(plot.Elements(C + "areaChart"));
            var line = Assert.Single(plot.Elements(C + "lineChart"));
            var areaSeries = Assert.Single(area.Elements(C + "ser"));
            var lineSeries = Assert.Single(line.Elements(C + "ser"));
            Assert.Equal(new[] { "Planned", "Actual" },
                new[] { areaSeries, lineSeries }.Select(s => s.Element(C + "tx")?.Element(C + "v")?.Value));
            Assert.Equal(area.Elements(C + "axId").Select(a => (string?)a.Attribute("val")),
                line.Elements(C + "axId").Select(a => (string?)a.Attribute("val")));
            Assert.Single(plot.Elements(C + "valAx"));
            Assert.Empty(chart.Descendants(C + "f"));
            if (plainLegend || paintedLegend)
            {
                var legend = Assert.Single(chart.Descendants(C + "legend"));
                Assert.Equal(wideBottomLegend ? "b" : "r", (string?)legend.Element(C + "legendPos")?.Attribute("val"));
                Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
                Assert.Empty(legend.Elements(C + "layout"));
                Assert.Empty(legend.Elements(C + "legendEntry"));
                var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
                if (paintedLegend)
                {
                    var outline = Assert.IsType<XElement>(paint.Element(A + "ln"));
                    var fill = Assert.IsType<XElement>(paint.Element(A + "solidFill")?.Element(A + "srgbClr"));
                    Assert.Equal("EFC14A", (string?)fill.Attribute("val"));
                    Assert.Equal(profile switch
                    {
                        "translucent-right-legend" => "55000",
                        "translucent-wide-bottom-legend" => "37000",
                        _ => null
                    }, (string?)fill.Element(A + "alpha")?.Attribute("val"));
                    var stroke = Assert.IsType<XElement>(outline.Element(A + "solidFill")?.Element(A + "srgbClr"));
                    Assert.Equal("6C21AA", (string?)stroke.Attribute("val"));
                    Assert.Null(stroke.Element(A + "alpha"));
                    Assert.Equal("19800", (string?)outline.Attribute("w"));
                }
                else { Assert.NotNull(paint.Element(A + "noFill")); }
                Assert.Equal("1000", (string?)Assert.Single(legend.Descendants(A + "defRPr")).Attribute("sz"));
            }
            else { Assert.Empty(chart.Descendants(C + "legend")); }
            Assert.Equal("zero", (string?)Assert.Single(chart.Descendants(C + "dispBlanksAs")).Attribute("val"));
            var fourPoints = profile == "line-two-blanks";
            string[] categories = fourPoints ? ["Q1", "Edited quarter", "Q3", "Q3"] : ["Q1", "Edited quarter", "Q3"];
            Assert.Equal(categories, Points(areaSeries, "strLit"));
            Assert.Equal(categories, Points(lineSeries, "strLit"));
            if (profile is "area-empty" or "area-empty-sparse-line")
            {
                var areaValues = Assert.Single(areaSeries.Descendants(C + "numLit"));
                Assert.Equal("3", (string?)Assert.Single(areaValues.Elements(C + "ptCount")).Attribute("val"));
                Assert.Empty(areaValues.Elements(C + "pt"));
            }
            else if (profile is "area-blank" or "area-shared-blank-line-zero" or "area-edge-blanks-empty-line")
            {
                var areaValues = Assert.Single(areaSeries.Descendants(C + "numLit"));
                Assert.Equal("3", (string?)Assert.Single(areaValues.Elements(C + "ptCount")).Attribute("val"));
                Assert.Equal(profile == "area-edge-blanks-empty-line" ? ["1"] : new[] { "0", "2" },
                    areaValues.Elements(C + "pt").Select(point => (string?)point.Attribute("idx")));
                Assert.Equal(profile == "area-edge-blanks-empty-line" ? ["72"] : new[] { "10", "15" }, Points(areaSeries, "numLit"));
            }
            else
            {
                Assert.Equal(fourPoints ? ["10", "72", "15", "15"] : new[] { "10", "72", "15" }, Points(areaSeries, "numLit"));
            }
            var expected = profile switch
            {
                "typed-line-blank" or "typed-line-blank-right-legend" or "line-two-blanks" => new[] { "8", "14" },
                "line-first-blank" => new[] { "13", "14" },
                "line-last-blank" => new[] { "8", "13" },
                "line-first-and-last-blank" or "area-empty-sparse-line" => new[] { "13" },
                "line-empty" or "area-edge-blanks-empty-line" => [],
                "area-shared-blank-line-zero" => new[] { "8", "0" },
                "line-zero" => new[] { "8", "0", "14" },
                _ => new[] { "8", "13", "14" }
            };
            Assert.Equal(expected, Points(lineSeries, "numLit"));
            var literals = Assert.Single(lineSeries.Descendants(C + "numLit"));
            Assert.Equal(fourPoints ? "4" : "3", (string?)Assert.Single(literals.Elements(C + "ptCount")).Attribute("val"));
            var indices = profile switch
            {
                "line-first-blank" => new[] { "1", "2" },
                "line-last-blank" => new[] { "0", "1" },
                "line-two-blanks" => new[] { "0", "3" },
                "line-first-and-last-blank" or "area-empty-sparse-line" => new[] { "1" },
                "line-empty" or "area-edge-blanks-empty-line" => [],
                "area-shared-blank-line-zero" => new[] { "0", "2" },
                _ => typedLineBlank ? new[] { "0", "2" } : new[] { "0", "1", "2" }
            };
            Assert.Equal(indices, literals.Elements(C + "pt").Select(point => (string?)point.Attribute("idx")));
        }
        else
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Equal(Part, Assert.Single(sink.Diagnostics).Part);
            sink.Diagnostics.Clear();
            source.Position = 0;
            output.SetLength(0);
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink,
                CancellationToken.None);
            Assert.Contains(sink.Diagnostics, item =>
                item.Message.StartsWith("A chart-local area and line chart requires", StringComparison.Ordinal));
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
        }
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(2, "dense", true)]
    [InlineData(3, "dense", true)]
    [InlineData(2, "area-blank", true)]
    [InlineData(2, "line-blank", true)]
    [InlineData(2, "two-blanks", true)]
    [InlineData(2, "all-role-interior-blank", true)]
    [InlineData(2, "edge-blank", true)]
    [InlineData(2, "trailing-line-blank", true)]
    [InlineData(2, "all-role-edge-blanks", true)]
    [InlineData(2, "whole-area-blank", true)]
    [InlineData(2, "whole-line-blank", true)]
    [InlineData(2, "whole-two-series-blank", true)]
    [InlineData(2, "whole-two-areas-blank", true)]
    [InlineData(2, "whole-all-roles-blank", false)]
    [InlineData(3, "whole-three-roles-blank", true)]
    [InlineData(3, "whole-three-areas-blank", true)]
    [InlineData(3, "whole-all-roles-blank", false)]
    [InlineData(2, "untyped-interior-blank", false)]
    [InlineData(2, "fixed-axis", false)]
    [InlineData(2, "legend", false)]
    [InlineData(2, "right-legend", true)]
    [InlineData(3, "wide-bottom-legend", true)]
    [InlineData(2, "area-blank-right-legend", true)]
    [InlineData(3, "high-bottom-legend", false)]
    [InlineData(2, "fixed-axis-right-legend", false)]
    [InlineData(2, "painted-right-legend", true)]
    [InlineData(3, "translucent-bottom-legend", true)]
    [InlineData(2, "area-blank-painted-right-legend", true)]
    [InlineData(2, "translucent-outline-legend", false)]
    [InlineData(2, "fixed-axis-painted-right-legend", false)]
    [InlineData(2, "zero-based-scale", true)]
    [InlineData(2, "zero-based-scale-painted-right", true)]
    [InlineData(3, "zero-based-scale-translucent-bottom", true)]
    [InlineData(2, "positive-floor-scale", true)]
    [InlineData(2, "positive-floor-painted-right", true)]
    [InlineData(3, "positive-floor-translucent-bottom", true)]
    [InlineData(2, "positive-floor-automatic-major", true)]
    [InlineData(2, "positive-floor-automatic-major-painted-right", true)]
    [InlineData(3, "positive-floor-automatic-major-translucent-bottom", true)]
    [InlineData(2, "positive-floor-automatic-major-with-minor", false)]
    [InlineData(2, "positive-floor-automatic-minor-fifths-right", true)]
    [InlineData(3, "positive-floor-automatic-minor-fifths-bottom", true)]
    [InlineData(2, "positive-floor-automatic-minor-fourths", false)]
    [InlineData(2, "positive-floor-automatic-minor-fifths-no-grid", false)]
    [InlineData(2, "positive-floor-automatic-minor-fifths-offset", false)]
    [InlineData(2, "positive-floor-fixed-major-with-minor", true)]
    [InlineData(2, "positive-floor-crossing-at-lower-bound", false)]
    [InlineData(2, "positive-floor-category-axis-crossing", true)]
    [InlineData(2, "positive-floor-value-axis-crossing", true)]
    [InlineData(2, "positive-floor-both-crossings-painted-right", true)]
    [InlineData(3, "positive-floor-category-crossing-auto-major-bottom", true)]
    [InlineData(2, "positive-floor-fractional-category-crossing", false)]
    [InlineData(2, "zero-based-scale-automatic-major", true)]
    [InlineData(2, "zero-based-scale-automatic-major-painted-right", true)]
    [InlineData(3, "zero-based-scale-automatic-major-translucent-bottom", true)]
    [InlineData(2, "zero-based-scale-automatic-major-with-minor", false)]
    public async Task ChartLocalStackedAreasAndLineKeepSeparateEditableData(int areaCount, string profile, bool supported)
    {
        var allRoleEdgeBlanks = profile == "all-role-edge-blanks";
        var wholeAreaBlank = profile is "whole-area-blank" or "whole-two-series-blank" or "whole-two-areas-blank"
            or "whole-three-roles-blank" or "whole-three-areas-blank" or "whole-all-roles-blank";
        var wholeSecondAreaBlank = profile is "whole-two-areas-blank" or "whole-three-roles-blank" or "whole-three-areas-blank" or "whole-all-roles-blank";
        var wholeThirdAreaBlank = areaCount == 3 && profile is "whole-three-areas-blank" or "whole-all-roles-blank";
        var wholeLineBlank = profile is "whole-line-blank" or "whole-two-series-blank" or "whole-three-roles-blank" or "whole-all-roles-blank";
        var automaticMinor = profile.StartsWith("positive-floor-automatic-minor-", StringComparison.Ordinal);
        var automaticMinorFifths = profile is "positive-floor-automatic-minor-fifths-right" or "positive-floor-automatic-minor-fifths-bottom";
        var paintedLegend = automaticMinorFifths
            || profile is "painted-right-legend" or "translucent-bottom-legend" or "area-blank-painted-right-legend"
            or "translucent-outline-legend" or "fixed-axis-painted-right-legend"
            or "zero-based-scale-painted-right" or "zero-based-scale-translucent-bottom"
            or "zero-based-scale-automatic-major-painted-right" or "zero-based-scale-automatic-major-translucent-bottom"
            or "positive-floor-painted-right" or "positive-floor-translucent-bottom"
            or "positive-floor-automatic-major-painted-right" or "positive-floor-automatic-major-translucent-bottom"
            or "positive-floor-both-crossings-painted-right" or "positive-floor-category-crossing-auto-major-bottom";
        var automaticLegend = paintedLegend || profile is "right-legend" or "wide-bottom-legend" or "area-blank-right-legend"
            or "high-bottom-legend" or "fixed-axis-right-legend";
        var areaBlank = profile is "area-blank" or "area-blank-right-legend" or "area-blank-painted-right-legend"
            or "two-blanks" or "all-role-interior-blank";
        var lineBlank = profile is "line-blank" or "two-blanks" or "all-role-interior-blank";
        var translucentBottomLegend = profile is "translucent-bottom-legend" or "zero-based-scale-translucent-bottom"
            or "zero-based-scale-automatic-major-translucent-bottom" or "positive-floor-translucent-bottom"
            or "positive-floor-automatic-major-translucent-bottom" or "positive-floor-category-crossing-auto-major-bottom"
            or "positive-floor-automatic-minor-fifths-bottom";
        var wideBottomLegend = translucentBottomLegend || profile == "wide-bottom-legend";
        var automaticMajor = automaticMinor
            || profile is "zero-based-scale-automatic-major" or "zero-based-scale-automatic-major-painted-right"
            or "zero-based-scale-automatic-major-translucent-bottom" or "zero-based-scale-automatic-major-with-minor"
            or "positive-floor-automatic-major" or "positive-floor-automatic-major-painted-right"
            or "positive-floor-automatic-major-translucent-bottom" or "positive-floor-automatic-major-with-minor"
            or "positive-floor-category-crossing-auto-major-bottom";
        var categoryAxisCrossing = profile switch
        {
            "positive-floor-category-axis-crossing" or "positive-floor-both-crossings-painted-right"
                or "positive-floor-category-crossing-auto-major-bottom" or "positive-floor-automatic-minor-fifths-offset" => "35",
            "positive-floor-crossing-at-lower-bound" => "5",
            _ => "0"
        };
        var valueAxisCrossing = profile switch
        {
            "positive-floor-value-axis-crossing" or "positive-floor-both-crossings-painted-right" => "2",
            "positive-floor-fractional-category-crossing" => "1.5",
            _ => "0"
        };
        var fixedMinorWithLoss = profile == "positive-floor-fixed-major-with-minor";
        var positiveFloor = automaticMinor || fixedMinorWithLoss || categoryAxisCrossing != "0" || valueAxisCrossing != "0"
            || profile is "positive-floor-scale" or "positive-floor-painted-right"
            or "positive-floor-translucent-bottom" or "positive-floor-automatic-major" or "positive-floor-crossing-at-lower-bound"
            or "positive-floor-automatic-major-painted-right" or "positive-floor-automatic-major-translucent-bottom"
            or "positive-floor-automatic-major-with-minor";
        var fixedBounds = automaticMajor || positiveFloor || profile is "zero-based-scale" or "zero-based-scale-painted-right"
            or "zero-based-scale-translucent-bottom";
        using var source = await LocalAreaAsync("relative");
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var part = SpreadsheetConversionTests.ReadXml(zip, Part);
            var plot = Assert.Single(part.Descendants(OdfChart + "plot-area"));
            var plotStyle = SpreadsheetChartTests.StyleProperties(part, plot, "LocalStackedAreaLinePlot");
            plotStyle.SetAttributeValue(OdfChart + "stacked", "true");
            plotStyle.SetAttributeValue(OdfChart + "treat-empty-cells", "use-zero");
            var legend = Assert.Single(part.Descendants(OdfChart + "legend"));
            var legendStyleName = (string?)legend.Attribute(OdfChart + "style-name");
            var legendStyle = Assert.Single(part.Descendants(Style + "style"), e => (string?)e.Attribute(Style + "name") == legendStyleName);
            if (automaticLegend)
            {
                XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
                var graphic = new XElement(Style + "graphic-properties", new XAttribute(Draw + "fill", paintedLegend ? "solid" : "none"));
                if (paintedLegend)
                {
                    graphic.SetAttributeValue(Draw + "fill-color", "#efc14a");
                    graphic.SetAttributeValue(Svg + "stroke-color", "#6c21aa");
                    graphic.SetAttributeValue(Svg + "stroke-width", "0.055cm");
                    if (translucentBottomLegend) { graphic.SetAttributeValue(Draw + "opacity", "37%"); }
                    if (profile == "translucent-outline-legend") { graphic.SetAttributeValue(Svg + "stroke-opacity", "66%"); }
                }
                else { graphic.SetAttributeValue(Draw + "stroke", "none"); }
                legendStyle.ReplaceNodes(
                    new XElement(Style + "chart-properties", new XAttribute(OdfChart + "auto-position", "true")),
                    graphic,
                    new XElement(Style + "text-properties", new XAttribute(fo + "font-size", "10pt"),
                        new XAttribute(Style + "font-size-asian", "10pt"), new XAttribute(Style + "font-size-complex", "10pt")));
                legend.SetAttributeValue(OdfChart + "legend-position", wideBottomLegend || profile == "high-bottom-legend" ? "bottom" : "end");
                legend.SetAttributeValue(Style + "legend-expansion", wideBottomLegend ? "wide" : "high");
            }
            else if (profile != "legend")
            {
                legend.Remove();
                legendStyle.Remove();
            }
            if (fixedBounds || profile is "fixed-axis" or "fixed-axis-right-legend" or "fixed-axis-painted-right-legend")
            {
                var axis = Assert.Single(plot.Elements(OdfChart + "axis"), node =>
                    (string?)node.Attribute(OdfChart + "dimension") == "y");
                var axisStyle = SpreadsheetChartTests.StyleProperties(part, axis, "LocalStackedAreaLineAxis");
                if (fixedBounds)
                {
                    axisStyle.SetAttributeValue(OdfChart + "minimum", positiveFloor ? "5" : "0");
                    axisStyle.SetAttributeValue(OdfChart + "maximum", "90");
                }
                if (positiveFloor)
                {
                    var categoryAxis = Assert.Single(plot.Elements(OdfChart + "axis"), node =>
                        (string?)node.Attribute(OdfChart + "dimension") == "x");
                    SpreadsheetChartTests.StyleProperties(part, categoryAxis, "LocalStackedAreaLineCategory")
                        .SetAttributeValue(OdfChart + "axis-position", categoryAxisCrossing);
                    axisStyle.SetAttributeValue(OdfChart + "axis-position", valueAxisCrossing);
                }
                if (fixedMinorWithLoss || profile is "zero-based-scale-automatic-major-with-minor" or "positive-floor-automatic-major-with-minor")
                {
                    axisStyle.SetAttributeValue(OdfChart + "interval-minor-divisor", "2");
                }
                if (automaticMinor)
                {
                    axisStyle.SetAttributeValue(OdfChart + "display-label", "true");
                    axisStyle.SetAttributeValue(OdfChart + "tick-marks-minor-outer", "true");
                    axisStyle.SetAttributeValue(OdfChart + "interval-minor-divisor",
                        profile == "positive-floor-automatic-minor-fourths" ? "4" : "5");
                    if (profile != "positive-floor-automatic-minor-fifths-no-grid")
                    {
                        axis.Add(new XElement(OdfChart + "grid", new XAttribute(OdfChart + "class", "minor")));
                    }
                }
                if (!automaticMajor)
                {
                    axisStyle.SetAttributeValue(OdfChart + "interval-major", "10");
                }
            }
            var table = Assert.Single(part.Descendants(Table + "table"));
            var columns = table.Descendants(Table + "table-column").ToArray();
            var rows = table.Descendants(Table + "table-row").ToArray();
            var lastArea = plot.Elements(OdfChart + "series").Last();
            for (var index = 2; index <= areaCount; index++)
            {
                var isLine = index == areaCount;
                var column = (char)('B' + index);
                var series = new XElement(lastArea);
                series.SetAttributeValue(OdfChart + "class", isLine ? "chart:line" : "chart:area");
                series.SetAttributeValue(OdfChart + "values-cell-range-address", $"local-table.{column}2:.{column}4");
                series.SetAttributeValue(OdfChart + "label-cell-address", $"local-table.{column}1");
                plot.Add(series);
                if (columns.Length != 0) { columns[^1].AddAfterSelf(new XElement(Table + "table-column")); }
                rows[0].Add(new XElement(Table + "table-cell", new XAttribute(Office + "value-type", "string"),
                    new XElement(Text + "p", isLine ? "Separate target" : "Reserve")));
                for (var point = 1; point < rows.Length; point++)
                {
                    var value = isLine && point == 2 && lineBlank ? "NaN"
                        : (point, isLine) switch { (1, true) => "43", (2, true) => "-4", (3, true) => "61", (2, false) => "-7", _ => "19" };
                    rows[point].Add(new XElement(Table + "table-cell", new XAttribute(Office + "value-type", "float"),
                        new XAttribute(Office + "value", value), new XElement(Text + "p", value)));
                }
            }
            if (areaBlank) { SetBlank(rows[2].Elements(Table + "table-cell").ElementAt(2)); }
            if (profile == "all-role-interior-blank") { SetBlank(rows[2].Elements(Table + "table-cell").ElementAt(1)); }
            if (profile == "edge-blank") { SetBlank(rows[1].Elements(Table + "table-cell").ElementAt(1)); }
            if (profile == "trailing-line-blank") { SetBlank(rows[^1].Elements(Table + "table-cell").Last()); }
            if (allRoleEdgeBlanks)
            {
                foreach (var row in new[] { rows[1], rows[^1] })
                {
                    foreach (var cell in row.Elements(Table + "table-cell").Skip(1)) { SetBlank(cell); }
                }
            }
            if (wholeAreaBlank || wholeSecondAreaBlank || wholeThirdAreaBlank || wholeLineBlank)
            {
                foreach (var row in rows.Skip(1))
                {
                    var cells = row.Elements(Table + "table-cell");
                    if (wholeAreaBlank) { SetBlank(cells.ElementAt(1)); }
                    if (wholeSecondAreaBlank) { SetBlank(cells.ElementAt(2)); }
                    if (wholeThirdAreaBlank) { SetBlank(cells.ElementAt(3)); }
                    if (wholeLineBlank) { SetBlank(cells.Last()); }
                }
            }
            if (profile == "untyped-interior-blank")
            {
                var blank = rows[2].Elements(Table + "table-cell").ElementAt(1);
                blank.RemoveAttributes();
                blank.RemoveNodes();
            }
            SpreadsheetChartTests.Write(zip, Part, part);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!supported)
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Equal(Part, Assert.Single(sink.Diagnostics).Part);
            sink.Diagnostics.Clear();
            source.Position = 0;
            output.SetLength(0);
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink,
                CancellationToken.None);
            Assert.Contains(sink.Diagnostics, item =>
                item.Message.StartsWith("A chart-local stacked area and line chart requires", StringComparison.Ordinal));
            using var refused = new ZipArchive(output, ZipArchiveMode.Read);
            Assert.Null(refused.GetEntry("xl/charts/chart1.xml"));
            Assert.Equal(0, budget.Current);
            return;
        }

        if (fixedMinorWithLoss || automaticMinorFifths)
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            AssertMinorDivisorDiagnostic(sink, automaticMinorFifths);
            sink.Diagnostics.Clear();
            source.Position = 0;
            output.SetLength(0);
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink,
                CancellationToken.None);
            AssertMinorDivisorDiagnostic(sink, automaticMinorFifths);
        }
        else
        {
            await SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None);
            Assert.Empty(sink.Diagnostics);
        }
        await SpreadsheetFormulaTests.Validate(output);
        using var target = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(target, "xl/charts/chart1.xml");
        var targetPlot = Assert.Single(chart.Descendants(C + "plotArea"));
        var area = Assert.Single(targetPlot.Elements(C + "areaChart"));
        var line = Assert.Single(targetPlot.Elements(C + "lineChart"));
        Assert.Equal("stacked", (string?)area.Element(C + "grouping")?.Attribute("val"));
        Assert.Equal("standard", (string?)line.Element(C + "grouping")?.Attribute("val"));
        Assert.Equal(area.Elements(C + "axId").Select(a => (string?)a.Attribute("val")),
            line.Elements(C + "axId").Select(a => (string?)a.Attribute("val")));
        var valueAxis = Assert.Single(targetPlot.Elements(C + "valAx"));
        var scale = Assert.Single(valueAxis.Elements(C + "scaling"));
        Assert.Equal(fixedBounds ? positiveFloor ? "5" : "0" : null, (string?)scale.Element(C + "min")?.Attribute("val"));
        if (positiveFloor)
        {
            var categoryAxis = Assert.Single(targetPlot.Elements(C + "catAx"));
            AssertCrossing(categoryAxis, categoryAxisCrossing);
            AssertCrossing(valueAxis, valueAxisCrossing);
        }
        Assert.Equal(fixedBounds ? "90" : null, (string?)scale.Element(C + "max")?.Attribute("val"));
        Assert.Equal(fixedBounds && !automaticMajor ? "10" : null, (string?)valueAxis.Element(C + "majorUnit")?.Attribute("val"));
        Assert.Equal(fixedMinorWithLoss ? "5" : null, (string?)valueAxis.Element(C + "minorUnit")?.Attribute("val"));
        if (automaticMinorFifths)
        {
            Assert.Single(valueAxis.Elements(C + "minorGridlines"));
            Assert.Equal("out", (string?)valueAxis.Element(C + "minorTickMark")?.Attribute("val"));
        }
        Assert.Empty(chart.Descendants(C + "f"));
        if (automaticLegend)
        {
            var legend = Assert.Single(chart.Descendants(C + "legend"));
            Assert.Equal(wideBottomLegend ? "b" : "r", (string?)legend.Element(C + "legendPos")?.Attribute("val"));
            Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
            Assert.Empty(legend.Elements(C + "layout"));
            Assert.Empty(legend.Elements(C + "legendEntry"));
            var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
            var outline = Assert.IsType<XElement>(paint.Element(A + "ln"));
            if (paintedLegend)
            {
                var fill = Assert.IsType<XElement>(paint.Element(A + "solidFill")?.Element(A + "srgbClr"));
                Assert.Equal("EFC14A", (string?)fill.Attribute("val"));
                Assert.Equal(translucentBottomLegend ? "37000" : null, (string?)fill.Element(A + "alpha")?.Attribute("val"));
                var stroke = Assert.IsType<XElement>(outline.Element(A + "solidFill")?.Element(A + "srgbClr"));
                Assert.Equal("6C21AA", (string?)stroke.Attribute("val"));
                Assert.Equal("19800", (string?)outline.Attribute("w"));
                Assert.Null(stroke.Element(A + "alpha"));
            }
            else
            {
                Assert.NotNull(paint.Element(A + "noFill"));
                Assert.NotNull(outline.Element(A + "noFill"));
            }
            Assert.Equal("1000", (string?)Assert.Single(legend.Descendants(A + "defRPr")).Attribute("sz"));
        }
        else { Assert.Empty(chart.Descendants(C + "legend")); }
        Assert.Equal("zero", (string?)Assert.Single(chart.Descendants(C + "dispBlanksAs")).Attribute("val"));
        var bands = area.Elements(C + "ser").ToArray();
        Assert.Equal(areaCount, bands.Length);
        var lineSeries = Assert.Single(line.Elements(C + "ser"));
        var roles = bands.Append(lineSeries);
        Assert.Equal(areaCount == 2 ? new[] { "Planned", "Actual", "Separate target" }
            : new[] { "Planned", "Actual", "Reserve", "Separate target" },
            roles.Select(s => s.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.All(roles, s => Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(s, "strLit")));
        AssertValues(bands[0], wholeAreaBlank || allRoleEdgeBlanks || profile == "edge-blank" ? null : "10",
            wholeAreaBlank || profile == "all-role-interior-blank" ? null : "72",
            wholeAreaBlank || allRoleEdgeBlanks ? null : "15");
        AssertValues(bands[1], wholeSecondAreaBlank || allRoleEdgeBlanks ? null : "8",
            wholeSecondAreaBlank || areaBlank ? null : "13", wholeSecondAreaBlank || allRoleEdgeBlanks ? null : "14");
        if (areaCount == 3)
        {
            AssertValues(bands[2], wholeThirdAreaBlank ? null : "19", wholeThirdAreaBlank ? null : "-7", wholeThirdAreaBlank ? null : "19");
        }
        AssertValues(lineSeries, wholeLineBlank || allRoleEdgeBlanks ? null : "43",
            wholeLineBlank || lineBlank ? null : "-4",
            wholeLineBlank || allRoleEdgeBlanks || profile == "trailing-line-blank" ? null : "61");
        Assert.Equal(0, budget.Current);

        static void AssertMinorDivisorDiagnostic(SpreadsheetConversionTests.DiagnosticSink sink, bool automaticMinorFifths)
        {
            var diagnostic = Assert.Single(sink.Diagnostics);
            Assert.Equal(Part, diagnostic.Part);
            Assert.Equal(automaticMinorFifths
                ? "The authored minor divisor of five is omitted. The target uses automatic minor spacing."
                : "A chart minor interval divisor is replaced by the equivalent fixed minor spacing. Changing the major spacing in the target can change the original minor-to-major ratio.", diagnostic.Message);
        }

        static void SetBlank(XElement cell)
        {
            cell.SetAttributeValue(Office + "value", "NaN");
            Assert.Single(cell.Elements(Text + "p")).Value = "NaN";
        }

        static void AssertValues(XElement series, params string?[] values)
        {
            var literals = Assert.Single(series.Descendants(C + "numLit"));
            Assert.Equal("3", (string?)Assert.Single(literals.Elements(C + "ptCount")).Attribute("val"));
            var points = literals.Elements(C + "pt");
            Assert.Equal(values.Select((value, index) => (value, index)).Where(p => p.value is not null).Select(p => p.index),
                points.Select(p => (int)p.Attribute("idx")!));
            Assert.Equal(values.OfType<string>(), points.Select(p => p.Element(C + "v")?.Value));
        }

        static void AssertCrossing(XElement axis, string expected)
        {
            Assert.Equal(expected == "0" ? "autoZero" : null, (string?)axis.Element(C + "crosses")?.Attribute("val"));
            Assert.Equal(expected == "0" ? null : expected, (string?)axis.Element(C + "crossesAt")?.Attribute("val"));
        }
    }

    [Theory]
    [InlineData("dense", true)]
    [InlineData("sparse", true)]
    [InlineData("gap", false)]
    [InlineData("signed", false)]
    [InlineData("empty", false)]
    [InlineData("fixed-axis", false)]
    [InlineData("legend", false)]
    [InlineData("plain-right", true)]
    [InlineData("painted-right", true)]
    [InlineData("translucent-wide-bottom", true)]
    [InlineData("painted-high-bottom", false)]
    [InlineData("painted-fixed-axis", false)]
    [InlineData("painted-zero-scale-fixed-major", true)]
    [InlineData("translucent-zero-scale-auto-major", true)]
    [InlineData("zero-scale-auto-major", true)]
    [InlineData("painted-positive-floor", true)]
    [InlineData("painted-positive-floor-fixed-minor", true)]
    [InlineData("translucent-positive-floor-auto-major", true)]
    [InlineData("painted-positive-floor-minor-divisor", false)]
    [InlineData("painted-auto-minor-fifths", true)]
    [InlineData("translucent-auto-minor-fifths", true)]
    [InlineData("painted-auto-minor-fourths", false)]
    [InlineData("painted-auto-minor-no-grid", false)]
    [InlineData("painted-auto-minor-offset", false)]
    [InlineData("painted-auto-minor-zero-floor", false)]
    [InlineData("painted-positive-floor-hidden-labels", false)]
    [InlineData("painted-positive-floor-signed", false)]
    [InlineData("painted-zero-scale-minor-divisor", false)]
    [InlineData("painted-zero-scale-implicit-labels", false)]
    public async Task ChartLocalStackedAreasByColumnsKeepEditableValues(string profile, bool supported)
    {
        var minorProjection = profile == "painted-positive-floor-fixed-minor";
        var automaticMinor = profile.Contains("-auto-minor-", StringComparison.Ordinal);
        var automaticMinorFifths = profile is "painted-auto-minor-fifths" or "translucent-auto-minor-fifths";
        var positiveFloor = minorProjection || automaticMinor && profile != "painted-auto-minor-zero-floor" || profile is "painted-positive-floor" or "translucent-positive-floor-auto-major"
            or "painted-positive-floor-minor-divisor" or "painted-positive-floor-hidden-labels" or "painted-positive-floor-signed";
        var fixedMajor = minorProjection || profile is "painted-zero-scale-fixed-major" or "painted-positive-floor"
            or "painted-positive-floor-hidden-labels" or "painted-positive-floor-signed";
        var fullBounds = positiveFloor || fixedMajor || automaticMinor || profile is "translucent-zero-scale-auto-major" or "zero-scale-auto-major"
            or "painted-zero-scale-minor-divisor" or "painted-zero-scale-implicit-labels";
        var translucent = profile is "translucent-wide-bottom" or "translucent-zero-scale-auto-major" or "translucent-positive-floor-auto-major" or "translucent-auto-minor-fifths";
        var automaticLegend = translucent || positiveFloor || fixedMajor || automaticMinor || profile is "plain-right" or "painted-right"
            or "painted-high-bottom" or "painted-fixed-axis" or "painted-zero-scale-minor-divisor" or "painted-zero-scale-implicit-labels";
        var bottomLegend = translucent || profile == "painted-high-bottom";
        var painted = automaticLegend && profile != "plain-right";
        using var source = await LocalAreaAsync("relative");
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
        {
            var part = SpreadsheetConversionTests.ReadXml(zip, Part);
            var plot = Assert.Single(part.Descendants(OdfChart + "plot-area"));
            var properties = SpreadsheetChartTests.StyleProperties(part, plot, "ColumnAreaStack");
            properties.SetAttributeValue(OdfChart + "stacked", "true");
            properties.SetAttributeValue(OdfChart + "treat-empty-cells", profile == "gap" ? "leave-gap" : "use-zero");
            var legend = Assert.Single(part.Descendants(OdfChart + "legend"));
            var legendName = (string?)legend.Attribute(OdfChart + "style-name");
            var legendStyle = Assert.Single(part.Descendants(Style + "style"), x => (string?)x.Attribute(Style + "name") == legendName);
            if (automaticLegend)
            {
                XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
                properties.SetAttributeValue(OdfChart + "auto-position", "true");
                properties.SetAttributeValue(OdfChart + "auto-size", "true");
                var graphic = new XElement(Style + "graphic-properties", new XAttribute(Draw + "fill", painted ? "solid" : "none"));
                if (painted)
                {
                    graphic.SetAttributeValue(Draw + "fill-color", "#efc14a");
                    graphic.SetAttributeValue(Svg + "stroke-color", "#6c21aa");
                    graphic.SetAttributeValue(Svg + "stroke-width", "0.055cm");
                    if (translucent) { graphic.SetAttributeValue(Draw + "opacity", "37%"); }
                }
                else { graphic.SetAttributeValue(Draw + "stroke", "none"); }
                legendStyle.ReplaceNodes(
                    new XElement(Style + "chart-properties", new XAttribute(OdfChart + "auto-position", "true")),
                    graphic,
                    new XElement(Style + "text-properties", new XAttribute(fo + "font-size", "10pt"),
                        new XAttribute(Style + "font-size-asian", "10pt"), new XAttribute(Style + "font-size-complex", "10pt")));
                legend.SetAttributeValue(OdfChart + "legend-position", bottomLegend ? "bottom" : "end");
                legend.SetAttributeValue(Style + "legend-expansion", translucent ? "wide" : "high");
            }
            else if (profile != "legend")
            {
                legend.Remove();
                legendStyle.Remove();
            }
            if (fullBounds || profile is "fixed-axis" or "painted-fixed-axis")
            {
                var y = Assert.Single(plot.Elements(OdfChart + "axis"), x => (string?)x.Attribute(OdfChart + "dimension") == "y");
                var axis = SpreadsheetChartTests.StyleProperties(part, y, "FixedStackAxis");
                axis.SetAttributeValue(OdfChart + "maximum", "100");
                if (fullBounds && profile != "painted-zero-scale-implicit-labels") { axis.SetAttributeValue(OdfChart + "display-label", profile == "painted-positive-floor-hidden-labels" ? "false" : "true"); }
                if (fullBounds) { axis.SetAttributeValue(OdfChart + "minimum", positiveFloor ? "10" : "0"); }
                if (fixedMajor) { axis.SetAttributeValue(OdfChart + "interval-major", "20"); }
                if (minorProjection || profile is "painted-zero-scale-minor-divisor" or "painted-positive-floor-minor-divisor")
                {
                    if (minorProjection)
                    {
                        axis.SetAttributeValue(OdfChart + "interval-major", "30");
                        axis.SetAttributeValue(OdfChart + "tick-marks-minor-outer", "true");
                    }
                    axis.SetAttributeValue(OdfChart + "interval-minor-divisor", "3");
                }
                if (automaticMinor)
                {
                    axis.SetAttributeValue(OdfChart + "interval-minor-divisor", profile == "painted-auto-minor-fourths" ? "4" : "5");
                    axis.SetAttributeValue(OdfChart + "tick-marks-minor-outer", "true");
                    if (profile != "painted-auto-minor-no-grid")
                    {
                        y.Add(new XElement(OdfChart + "grid", new XAttribute(OdfChart + "class", "minor")));
                    }
                    if (profile == "painted-auto-minor-offset")
                    {
                        var x = Assert.Single(plot.Elements(OdfChart + "axis"), e => (string?)e.Attribute(OdfChart + "dimension") == "x");
                        SpreadsheetChartTests.StyleProperties(part, x, "OffsetStackAxis")
                            .SetAttributeValue(OdfChart + "axis-position", "40");
                    }
                }
            }
            var rows = part.Descendants(Table + "table-row").Skip(1).ToArray();
            if (profile == "sparse")
            {
                SetNumber(rows[0], 1, "NaN");
                SetNumber(rows[1], 2, "NaN");
            }
            else if (profile is "signed" or "painted-positive-floor-signed") { SetNumber(rows[0], 1, "-10"); }
            else if (profile == "empty")
            {
                foreach (var row in rows)
                {
                    SetNumber(row, 1, "NaN");
                    SetNumber(row, 2, "NaN");
                }
            }
            SpreadsheetChartTests.Write(zip, Part, part);
        }
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        if (!supported)
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Equal(Part, Assert.Single(sink.Diagnostics).Part);
            Assert.Equal(0, budget.Current);
            return;
        }
        if (minorProjection || automaticMinorFifths)
        {
            var message = automaticMinorFifths
                ? "The authored minor divisor of five is omitted. The target uses automatic minor spacing."
                : "Changing the major spacing in the target can change the original minor-to-major ratio.";
            using var refused = new MemoryStream();
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, refused, budget, sink, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Contains(message, Assert.Single(sink.Diagnostics).Message);
            Assert.Equal(0, budget.Current);

            source.Position = 0;
            sink = new SpreadsheetConversionTests.DiagnosticSink();
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
            Assert.Contains(message, Assert.Single(sink.Diagnostics).Message);
        }
        else
        {
            await SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None);
            Assert.Empty(sink.Diagnostics);
        }
        await SpreadsheetFormulaTests.Validate(output);
        using var target = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(target, "xl/charts/chart1.xml");
        var area = Assert.Single(chart.Descendants(C + "areaChart"));
        Assert.Equal("stacked", (string?)area.Element(C + "grouping")?.Attribute("val"));
        Assert.Equal("zero", (string?)Assert.Single(chart.Descendants(C + "dispBlanksAs")).Attribute("val"));
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Empty(chart.Descendants(C + "lineChart"));
        var valueAxis = Assert.Single(chart.Descendants(C + "valAx"));
        var scaling = Assert.IsType<XElement>(valueAxis.Element(C + "scaling"));
        var expectedMinimum = positiveFloor ? "10" : fullBounds ? "0" : null;
        Assert.Equal(expectedMinimum, (string?)scaling.Element(C + "min")?.Attribute("val"));
        Assert.Equal(fullBounds ? "100" : null, (string?)scaling.Element(C + "max")?.Attribute("val"));
        var expectedMajor = minorProjection ? "30" : fixedMajor ? "20" : null;
        Assert.Equal(expectedMajor, (string?)valueAxis.Element(C + "majorUnit")?.Attribute("val"));
        Assert.Equal(minorProjection ? "10" : null, (string?)valueAxis.Element(C + "minorUnit")?.Attribute("val"));
        if (minorProjection || automaticMinorFifths)
        {
            Assert.Equal("out", (string?)valueAxis.Element(C + "minorTickMark")?.Attribute("val"));
        }
        if (automaticMinorFifths) { Assert.NotNull(valueAxis.Element(C + "minorGridlines")); }
        if (automaticLegend)
        {
            var legend = Assert.Single(chart.Descendants(C + "legend"));
            Assert.Equal(bottomLegend ? "b" : "r", (string?)legend.Element(C + "legendPos")?.Attribute("val"));
            Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
            Assert.Equal("1000", (string?)legend.Descendants(A + "defRPr").Single().Attribute("sz"));
            Assert.Empty(legend.Elements(C + "legendEntry"));
            var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
            if (painted)
            {
                var fill = Assert.IsType<XElement>(paint.Element(A + "solidFill")?.Element(A + "srgbClr"));
                Assert.Equal("EFC14A", (string?)fill.Attribute("val"));
                Assert.Equal(bottomLegend ? "37000" : null, (string?)fill.Element(A + "alpha")?.Attribute("val"));
                Assert.Equal("6C21AA", (string?)paint.Element(A + "ln")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
            }
            else
            {
                Assert.NotNull(paint.Element(A + "noFill"));
                Assert.NotNull(paint.Element(A + "ln")?.Element(A + "noFill"));
            }
        }
        else { Assert.Empty(chart.Descendants(C + "legend")); }
        var series = area.Elements(C + "ser").ToArray();
        Assert.Equal(2, series.Length);
        Assert.All(series, s => Assert.Equal("3", (string?)s.Descendants(C + "numLit").Single().Element(C + "ptCount")?.Attribute("val")));
        Assert.Equal(profile == "sparse" ? ["72", "15"] : new[] { "10", "72", "15" }, Points(series[0], "numLit"));
        Assert.Equal(profile == "sparse" ? ["8", "14"] : new[] { "8", "13", "14" }, Points(series[1], "numLit"));
        Assert.Equal(0, budget.Current);

        static void SetNumber(XElement row, int column, string value)
        {
            var cell = row.Elements(Table + "table-cell").ElementAt(column);
            cell.SetAttributeValue(Office + "value", value);
            Assert.Single(cell.Elements(Text + "p")).Value = value;
        }
    }

    [Fact]
    public Task LocalAreaByRowsKeepsAuthoredSeriesCoordinatesAndPaint()
        => AssertLocalAreaByRowsAsync("row-bindings", "standard");

    [Fact]
    public Task LocalStackedAreaByRowsKeepsAuthoredSeriesCoordinatesAndPaint()
        => AssertLocalAreaByRowsAsync("row-stacked", "stacked");

    [Theory]
    [InlineData("row-percent-fixed")]
    [InlineData("row-percent-zero")]
    public Task LocalPercentAreaByRowsKeepsFixedAxisAndEditableValues(string mutation)
        => AssertLocalAreaByRowsAsync(mutation, "percentStacked");

    private static async Task AssertLocalAreaByRowsAsync(string mutation, string grouping)
    {
        using var source = await LocalAreaAsync(mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None);
        Assert.Empty(diagnostics.Diagnostics);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var area = Assert.Single(chart.Descendants(C + "areaChart"));
        Assert.Equal(grouping, (string?)area.Element(C + "grouping")?.Attribute("val"));
        if (grouping == "percentStacked")
        {
            var valueAxis = Assert.Single(chart.Descendants(C + "valAx"));
            Assert.Equal("0.2", (string?)valueAxis.Element(C + "majorUnit")?.Attribute("val"));
            var format = Assert.IsType<XElement>(valueAxis.Element(C + "numFmt"));
            Assert.Equal("0%", (string?)format.Attribute("formatCode"));
            Assert.Equal("0", (string?)format.Attribute("sourceLinked"));
        }
        Assert.Equal("zero", (string?)chart.Descendants(C + "dispBlanksAs").Single().Attribute("val"));
        var series = area.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, series.Select(s => s.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.All(series, s => Assert.Equal(new[] { "Planned", "Actual" }, Points(s, "strLit")));
        var zero = mutation == "row-percent-zero";
        Assert.Equal(new[] { "10", zero ? "0" : "8" }, Points(series[0], "numLit"));
        Assert.Equal(new[] { "72", zero ? "0" : "13" }, Points(series[1], "numLit"));
        Assert.Equal(new[] { "15", zero ? "0" : "14" }, Points(series[2], "numLit"));
        Assert.Empty(chart.Descendants(C + "f"));
        var paint = Assert.IsType<XElement>(chart.Descendants(C + "legend").Single().Element(C + "spPr"));
        Assert.Equal("EFC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("6C21AA", (string?)paint.Element(A + "ln")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var worksheet = SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet2.xml");
        Assert.Equal("12", worksheet.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "B3").Element(S + "v")?.Value);
    }

    [Theory]
    [InlineData("bare-category")]
    [InlineData("bare-values")]
    [InlineData("row-series")]
    [InlineData("row-bare-value")]
    [InlineData("row-wrong-label")]
    [InlineData("row-shared-style")]
    [InlineData("row-stacked-implicit-zero")]
    [InlineData("row-stacked-manual")]
    [InlineData("row-percent")]
    [InlineData("row-percent-signed")]
    [InlineData("row-percent-custom-format")]
    [InlineData("row-percent-custom-unit")]
    [InlineData("row-percent-axis-linked")]
    [InlineData("column-series")]
    [InlineData("unknown-series")]
    [InlineData("inherited-plot-style")]
    [InlineData("stacked")]
    [InlineData("partial-manual")]
    [InlineData("3-D")]
    [InlineData("foreign-series")]
    [InlineData("formatted-number")]
    [InlineData("formula-cell")]
    [InlineData("linked-axis-format")]
    public async Task UnqualifiedLocalAreaRemainsDiagnosedAndOmitted(string mutation)
    {
        using var source = await LocalAreaAsync(mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var strict = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Part, strict.Part);
        var requiresOrientationDiagnostic = mutation.StartsWith("row-", StringComparison.Ordinal)
            || mutation is "column-series" or "unknown-series";
        var groupedRows = mutation.StartsWith("row-stacked", StringComparison.Ordinal)
            || mutation.StartsWith("row-percent", StringComparison.Ordinal);
        if (requiresOrientationDiagnostic)
        { Assert.Contains(groupedRows ? "legend" : "series-source", strict.Message, StringComparison.Ordinal); }
        diagnostics.Diagnostics.Clear();
        source.Position = 0;
        output.SetLength(0);
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, row => row.Message.Contains("A chart-local area chart requires", StringComparison.Ordinal));
        if (requiresOrientationDiagnostic)
        {
            var orientation = Assert.Single(diagnostics.Diagnostics, row => row.Message.Contains("series-source", StringComparison.Ordinal));
            Assert.Equal(strict.Part, orientation.Part);
            Assert.Equal(strict.Message, diagnostics.Diagnostics[0].Message);
        }
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
    }

    private static Task<MemoryStream> LocalAreaAsync(string mutation)
        => LocalLegendAsync(mutation is "foreign-series" or "formatted-number" or "formula-cell" ? mutation : "complete", chart =>
        {
            chart.SetAttributeValue(OdfChart + "class", "chart:area");
            var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
            var series = plot.Elements(OdfChart + "series").ToArray();
            foreach (var item in series) { item.SetAttributeValue(OdfChart + "class", "chart:area"); }
            var categories = Assert.Single(plot.Descendants(OdfChart + "categories"));
            if (mutation == "relative" || mutation == "bare-category")
            { categories.SetAttributeValue(Table + "cell-range-address", mutation == "relative" ? "local-table.A2:.A4" : "local-table.A2:A4"); }
            if (mutation == "relative" || mutation == "bare-values")
            {
                series[0].SetAttributeValue(OdfChart + "values-cell-range-address", mutation == "relative" ? "local-table.B2:.B4" : "local-table.B2:B4");
                series[1].SetAttributeValue(OdfChart + "values-cell-range-address", "local-table.C2:.C4");
            }
            var part = Assert.IsType<XDocument>(chart.Document);
            if (mutation == "stacked" || mutation == "3-D")
            {
                var properties = SpreadsheetChartTests.StyleProperties(part, plot, "ExcludedAreaPlot");
                properties.SetAttributeValue(OdfChart + (mutation == "stacked" ? "stacked" : "three-dimensional"), "true");
            }
            else if (mutation.StartsWith("row-", StringComparison.Ordinal) || mutation is "column-series" or "unknown-series" or "inherited-plot-style")
            {
                var properties = SpreadsheetChartTests.StyleProperties(part, plot, "AreaOrientation");
                if (mutation == "inherited-plot-style")
                { Assert.IsType<XElement>(properties.Parent).SetAttributeValue(Style + "parent-style-name", "UnresolvedOrientation"); }
                else
                {
                    var orientation = mutation switch { "column-series" => "columns", "unknown-series" => "unknown", _ => "rows" };
                    properties.SetAttributeValue(OdfChart + "series-source", orientation);
                }
                var stackedRows = mutation.StartsWith("row-stacked", StringComparison.Ordinal);
                var percentRows = mutation.StartsWith("row-percent", StringComparison.Ordinal);
                if (percentRows && mutation != "row-percent")
                {
                    XNamespace number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
                    var valueAxis = Assert.Single(plot.Elements(OdfChart + "axis"), node =>
                        (string?)node.Attribute(OdfChart + "dimension") == "y");
                    var axisProperties = SpreadsheetChartTests.StyleProperties(part, valueAxis, "FixedPercentAxis");
                    var fixedAxis = Assert.IsType<XElement>(axisProperties.Parent);
                    fixedAxis.SetAttributeValue(Style + "data-style-name", "LocalPercent");
                    axisProperties.SetAttributeValue(OdfChart + "link-data-style-to-source",
                        mutation == "row-percent-axis-linked" ? "true" : "false");
                    axisProperties.SetAttributeValue(OdfChart + "interval-major",
                        mutation == "row-percent-custom-unit" ? "0.25" : "0.2");
                    fixedAxis.AddBeforeSelf(new XElement(number + "percentage-style",
                        new XAttribute(Style + "name", "LocalPercent"),
                        new XElement(number + "number", new XAttribute(number + "min-integer-digits", "1"),
                            new XAttribute(number + "decimal-places", mutation == "row-percent-custom-format" ? "1" : "0")),
                        new XElement(number + "text", "%")));
                    if (mutation == "row-percent-zero" || mutation == "row-percent-signed")
                    {
                        foreach (var row in chart.Descendants(Table + "table-row").Skip(1))
                        {
                            var cell = row.Elements(Table + "table-cell").ElementAt(2);
                            var value = mutation == "row-percent-zero" ? "0" : "-1";
                            cell.SetAttributeValue(Office + "value", value);
                            Assert.IsType<XElement>(cell.Element(Text + "p")).Value = value;
                        }
                    }
                }
                if (stackedRows || percentRows)
                {
                    properties.SetAttributeValue(OdfChart + (stackedRows ? "stacked" : "percentage"), "true");
                    if (mutation != "row-stacked-implicit-zero")
                    { properties.SetAttributeValue(OdfChart + "treat-empty-cells", "use-zero"); }
                    if (mutation == "row-stacked-manual")
                    {
                        XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
                        properties.SetAttributeValue(OdfChart + "auto-position", "false");
                        properties.SetAttributeValue(OdfChart + "auto-size", "false");
                        plot.SetAttributeValue(svg + "x", "1cm");
                        plot.SetAttributeValue(svg + "y", "1cm");
                        plot.SetAttributeValue(svg + "width", "8cm");
                        plot.SetAttributeValue(svg + "height", "3cm");
                    }
                }
                if (stackedRows || percentRows || mutation is "row-bindings" or "row-bare-value" or "row-wrong-label" or "row-shared-style")
                {
                    categories.SetAttributeValue(Table + "cell-range-address", "local-table.$B$1:.$C$1");
                    var third = new XElement(series[1]);
                    series[1].AddAfterSelf(third);
                    for (var i = 0; i < 3; i++)
                    {
                        var item = i < 2 ? series[i] : third;
                        var row = i + 2;
                        var separator = i == 1 && mutation == "row-bare-value" ? ":" : ":.";
                        item.SetAttributeValue(OdfChart + "values-cell-range-address", $"local-table.$B${row}{separator}$C${row}");
                        item.SetAttributeValue(OdfChart + "label-cell-address", $"local-table.$A${(i == 1 && mutation == "row-wrong-label" ? 2 : row)}");
                    }
                    if (mutation == "row-shared-style") { third.SetAttributeValue(OdfChart + "style-name", "AreaOrientation"); }
                }
            }
            else if (mutation == "partial-manual")
            { plot.SetAttributeValue(XName.Get("x", "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0"), "2cm"); }
            else if (mutation == "linked-axis-format")
            {
                var y = Assert.Single(plot.Elements(OdfChart + "axis"), a => (string?)a.Attribute(OdfChart + "dimension") == "y");
                SpreadsheetChartTests.StyleProperties(part, y, "LinkedAreaAxis")
                    .SetAttributeValue(OdfChart + "link-data-style-to-source", "true");
            }
        });

    private static async Task<MemoryStream> LocalLegendAsync(string mutation, Action<XElement> change)
    {
        var source = await LocalChartAsync("Planned", "72", mutation);
        try
        {
            using (var zip = new ZipArchive(source, ZipArchiveMode.Update, true))
            {
                XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
                var part = SpreadsheetConversionTests.ReadXml(zip, Part);
                var chart = Assert.Single(part.Descendants(OdfChart + "chart"));
                var legend = Assert.Single(chart.Elements(OdfChart + "legend"));
                var properties = SpreadsheetChartTests.StyleProperties(part, legend, "LegendPaint");
                properties.ReplaceWith(new XElement(Style + "graphic-properties", new XAttribute(Draw + "fill", "solid"),
                    new XAttribute(Draw + "fill-color", "#efc14a"), new XAttribute(Draw + "stroke", "solid"),
                    new XAttribute(svg + "stroke-color", "#6c21aa"), new XAttribute(svg + "stroke-width", "0.053cm")));
                change(chart);
                SpreadsheetChartTests.Write(zip, Part, part);
            }
            source.Position = 0;
            return source;
        }
        catch
        {
            await source.DisposeAsync();
            throw;
        }
    }

    [Theory]
    [InlineData("outline-wall-stroke", false, "This plot-area element is omitted.")]
    [InlineData("outline-wall-opacity", false, "This plot-area element is omitted.")]
    [InlineData("outline-wall-child", false, "This plot-area element is omitted.")]
    [InlineData("outline-wall-duplicate", false, "This plot-area element is omitted.")]
    [InlineData("outline-wall-floor", true, "This plot-area element is omitted.")]
    [InlineData("outline-wall-3d", false, "three-dimensional")]
    public async Task WallAdmissionLeavesUnqualifiedPaintAndFloorDiagnosed(string mutation, bool hasWall, string firstDiagnostic)
    {
        using var source = await LocalChartAsync("Planned", "72", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(firstDiagnostic, Assert.Single(diagnostics.Diagnostics).Message);
        diagnostics.Diagnostics.Clear();
        output.SetLength(0);
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(firstDiagnostic, diagnostics.Diagnostics[0].Message);
        Assert.Contains(diagnostics.Diagnostics, diagnostic => diagnostic.Message.Contains("This plot-area element is omitted.", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var plot = Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml").Descendants(C + "plotArea"));
        Assert.Equal(hasWall, plot.Element(C + "spPr") is not null);
    }

    [Theory]
    [InlineData("pie", "pieChart", null)]
    [InlineData("ring", "doughnutChart", "50")]
    public async Task ClockwiseCircularChartsKeepOneEditableLiteralSeries(string mutation, string nativePlot, string? holeSize)
    {
        using var source = await LocalChartAsync("Planned", "72.125", mutation);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(C + nativePlot));
        var series = Assert.Single(plot.Elements(C + "ser"));
        Assert.Equal("Planned", series.Element(C + "tx")?.Element(C + "v")?.Value);
        Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(series, "strLit"));
        Assert.Equal(new[] { "10", "72.125", "15" }, Points(series, "numLit"));
        Assert.Empty(chart.Descendants(C + "f"));
        Assert.Equal(holeSize, (string?)plot.Element(C + "holeSize")?.Attribute("val"));
    }

    [Theory]
    [InlineData("pie", "pieChart", "end", "r")]
    [InlineData("ring", "doughnutChart", "bottom", "b")]
    public async Task CircularLocalLegendPaintKeepsItsOwnFillAndOutline(string kind, string nativePlot, string side, string nativeSide)
    {
        using var source = await LocalLegendAsync(kind, chart =>
            Assert.Single(chart.Elements(OdfChart + "legend")).SetAttributeValue(OdfChart + "legend-position", side));
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var legend = Assert.Single(chart.Descendants(C + "legend"));
        var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
        Assert.Equal(nativeSide, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
        Assert.Equal("EFC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("6C21AA", (string?)paint.Element(A + "ln")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("19080", (string?)paint.Element(A + "ln")?.Attribute("w"));
        var plot = Assert.Single(chart.Descendants(C + nativePlot));
        Assert.Null(plot.Element(C + "spPr"));
        var series = Assert.Single(plot.Elements(C + "ser"));
        Assert.Equal(new[] { "10", "72", "15" }, Points(series, "numLit"));
        Assert.Empty(chart.Descendants(C + "f"));
    }

    [Theory]
    [InlineData("pie-counterclockwise")]
    [InlineData("pie-implicit-direction")]
    [InlineData("ring-two-series")]
    public async Task UnqualifiedCircularDirectionOrSeriesCountOmitsTheChart(string mutation)
    {
        using var source = await LocalChartAsync("Planned", "72", mutation);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("one clockwise series", Assert.Single(diagnostics.Diagnostics).Message);
        diagnostics.Diagnostics.Clear();
        output.SetLength(0);
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("one clockwise series", Assert.Single(diagnostics.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
    }

    [Fact]
    public async Task OutsideFirstLocalDoughnutReordersEntireRings()
    {
        using var source = await LocalChartAsync("Planned", "72", "ring-outside-first");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(C + "doughnutChart"));
        var rings = plot.Elements(C + "ser").ToArray();
        Assert.Equal(new[] { "Actual", "Planned" }, rings.Select(ring => ring.Element(C + "tx")?.Element(C + "v")?.Value));
        Assert.Equal(new[] { "8", "13", "14" }, Points(rings[0], "numLit"));
        Assert.Equal(new[] { "10", "72", "15" }, Points(rings[1], "numLit"));
        Assert.Equal("3366CC", FirstSliceFill(rings[0]));
        Assert.Equal("CC6633", FirstSliceFill(rings[1]));
        Assert.All(rings, ring => Assert.Equal(new[] { "Q1", "Edited quarter", "Q3" }, Points(ring, "strLit")));
        Assert.Equal("33", plot.Element(C + "holeSize")?.Attribute("val")?.Value);
        Assert.Empty(chart.Descendants(C + "f"));

        static string? FirstSliceFill(XElement ring) => Assert.Single(ring.Elements(C + "dPt"), point =>
                (string?)point.Element(C + "idx")?.Attribute("val") == "0")
            .Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val")?.Value;
    }

    private static IEnumerable<string> Points(XElement series, string kind)
        => Assert.Single(series.Descendants(C + kind)).Elements(C + "pt").Select(p => p.Element(C + "v")?.Value ?? "");

    private static void LocalLine(XDocument document, XElement chart, XElement[] series, string mutation)
    {
        XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
        XNamespace number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
        chart.SetAttributeValue(OdfChart + "class", "chart:line");
        for (var i = 0; i < series.Length; i++)
        {
            var item = series[i];
            item.SetAttributeValue(OdfChart + "class", "chart:line");
            var properties = SpreadsheetChartTests.StyleProperties(document, item, "LocalLine" + i);
            properties.SetAttributeValue(OdfChart + "symbol-type", i == 0 && mutation is ("line-marked" or "line-wall-marked") ? "automatic" : "none");
            if (mutation.StartsWith("line-named-", StringComparison.Ordinal))
            {
                var name = mutation switch
                {
                    "line-named-circle-diamond" => i == 0 ? "circle" : "diamond",
                    "line-named-cross-plus" => i == 0 ? "x" : "plus",
                    "line-named-triangle-dash" => i == 0 ? "arrow-up" : "horizontal-bar",
                    "line-named-star" when i == 1 => "star",
                    _ => i == 0 ? "square" : "diamond"
                };
                var width = i == 0 ? "8pt" : "6pt";
                if (i == 0 && mutation == "line-named-fractional") { width = "0.25cm"; }
                properties.SetAttributeValue(OdfChart + "symbol-type", "named-symbol");
                properties.SetAttributeValue(OdfChart + "symbol-name", name);
                properties.SetAttributeValue(OdfChart + "symbol-width", width);
                properties.SetAttributeValue(OdfChart + "symbol-height", i == 0 && mutation == "line-named-unequal" ? "6pt" : width);
            }
            var graphics = new XElement(Style + "graphic-properties",
                new XAttribute(svg + "stroke-color", i == 0 ? "#285bc4" : "#ba582b"),
                new XAttribute(svg + "stroke-width", i == 0 ? "0.055cm" : "0.068cm"));
            if (i == 0 && mutation == "line-translucent") { graphics.SetAttributeValue(svg + "stroke-opacity", "70%"); }
            Assert.IsType<XElement>(properties.Parent).Add(graphics);
        }
        if (mutation == "line-bare-values")
        { series[0].SetAttributeValue(OdfChart + "values-cell-range-address", "local-table.$B$2:$B$4"); }
        var stacked = mutation.StartsWith("line-stacked", StringComparison.Ordinal);
        var percentage = mutation.EndsWith("-percent", StringComparison.Ordinal);
        if (stacked || mutation is "line-sparse-span" or "line-sparse-zero")
        {
            var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
            var properties = SpreadsheetChartTests.StyleProperties(document, plot, "LocalLineStack");
            if (stacked) { properties.SetAttributeValue(OdfChart + (percentage ? "percentage" : "stacked"), "true"); }
            if (mutation != "line-stacked")
            { properties.SetAttributeValue(OdfChart + "treat-empty-cells", mutation == "line-sparse-span" ? "ignore" : "use-zero"); }
        }
        var axis = Assert.Single(chart.Descendants(OdfChart + "axis"), e => (string?)e.Attribute(OdfChart + "dimension") == "y");
        var valueProperties = SpreadsheetChartTests.StyleProperties(document, axis, "LocalLineValueAxis");
        var sparse = mutation.Contains("-sparse", StringComparison.Ordinal);
        var fixedPicture = mutation.StartsWith("line-fixed-", StringComparison.Ordinal) || sparse;
        var grouped = mutation.Contains("-grouped-", StringComparison.Ordinal);
        if (stacked && percentage) { valueProperties.SetAttributeValue(OdfChart + "interval-major", "0.2"); }
        valueProperties.SetAttributeValue(OdfChart + "link-data-style-to-source", fixedPicture ? "false" : "true");
        var valueStyle = Assert.IsType<XElement>(valueProperties.Parent);
        valueStyle.SetAttributeValue(Style + "data-style-name", "LocalLineValue");
        var digits = new XElement(number + "number", new XAttribute(number + "min-integer-digits", "1"));
        var places = mutation switch
        {
            "line-fixed-one-decimal" or "line-fixed-one-decimal-percent" or "line-fixed-en-gb-percent" or "line-linked-percent" => 1,
            "line-fixed-three-decimals" => 3,
            "line-fixed-en-us" or "line-fixed-en-us-percent" or "line-fixed-fr-fr" or "line-linked-alternate-format"
                or "line-fixed-optional-decimal" or "line-fixed-optional-percent" or "line-fixed-all-optional-percent"
                or "line-fixed-all-optional-no-replacement-percent"
                or "line-fixed-fr-fr-percent" or "line-fixed-fr-fr-mixed-percent" or "line-fixed-fr-fr-spaced-percent"
                or "line-fixed-de-de-percent" => 2,
            _ when grouped => 2,
            "line-fixed-all-optional-decimal" or "line-fixed-en-gb-all-optional-percent" => 3,
            "line-fixed-percent" or "line-stacked-zero-sparse-percent" => 0,
            _ => (int?)null
        };
        if (places is { } count)
        {
            digits.SetAttributeValue(number + "decimal-places", count);
            var minimum = mutation switch
            {
                "line-fixed-optional-decimal" or "line-fixed-optional-percent" or "line-fixed-fr-fr-mixed-percent"
                    or "line-fixed-de-de-grouped-decimal" or "line-linked-de-de-grouped-decimal" => 1,
                "line-fixed-all-optional-percent" or "line-fixed-all-optional-no-replacement-percent" or "line-fixed-all-optional-decimal"
                    or "line-fixed-en-gb-all-optional-percent" or "line-fixed-en-us-grouped-all-optional" => 0,
                _ => count
            };
            digits.SetAttributeValue(number + "min-decimal-places", minimum);
            if (minimum < count && mutation != "line-fixed-all-optional-no-replacement-percent")
            { digits.SetAttributeValue(number + "decimal-replacement", ""); }
        }
        if (grouped) { digits.SetAttributeValue(number + "grouping", "true"); }
        var format = new XElement(number + (percentage ? "percentage-style" : "number-style"),
            new XAttribute(Style + "name", "LocalLineValue"), digits);
        if (percentage) { format.Add(new XElement(number + "text", mutation == "line-fixed-fr-fr-spaced-percent" ? "\u00a0%" : "%")); }
        (string? language, string? country) = mutation switch
        {
            "line-fixed-fr-fr" or "line-fixed-fr-fr-percent" or "line-fixed-fr-fr-mixed-percent" or "line-fixed-fr-fr-spaced-percent"
                or "line-fixed-fr-fr-grouped-decimal"
                => ("fr", "FR"),
            "line-fixed-de-de-percent" or "line-fixed-de-de-grouped-decimal" or "line-linked-de-de-grouped-decimal" => ("de", "DE"),
            "line-fixed-en-gb-percent" or "line-fixed-en-gb-all-optional-percent" => ("en", "GB"),
            "line-fixed-en-us" or "line-fixed-en-us-percent" or "line-fixed-en-us-grouped-decimal"
                or "line-fixed-en-us-grouped-all-optional" => ("en", "US"),
            _ when sparse => ("en", "US"),
            _ => (null, null)
        };
        if (language is not null)
        {
            format.SetAttributeValue(number + "language", language);
            format.SetAttributeValue(number + "country", country);
        }
        valueStyle.AddBeforeSelf(format);
        if (mutation.StartsWith("line-wall-", StringComparison.Ordinal))
        {
            var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
            var graphics = new XElement(Style + "graphic-properties",
                new XAttribute(Draw + "fill", "solid"), new XAttribute(Draw + "fill-color", "#d9d9d9"));
            if (mutation == "line-wall-outline") { graphics.SetAttributeValue(Draw + "stroke", "solid"); }
            if (mutation == "line-wall-opacity") { graphics.SetAttributeValue(Draw + "opacity", "65%"); }
            valueStyle.AddAfterSelf(new XElement(Style + "style", new XAttribute(Style + "name", "LocalLineWall"),
                new XAttribute(Style + "family", "chart"), graphics));
            plot.Add(new XElement(OdfChart + (mutation == "line-wall-floor" ? "floor" : "wall"),
                new XAttribute(OdfChart + "style-name", "LocalLineWall")));
        }
    }

    private static void BindLocalLineRows(XDocument document, XElement chart, XElement[] series, XElement categories, string mutation)
    {
        var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
        var properties = SpreadsheetChartTests.StyleProperties(document, plot, "LocalLineRows");
        properties.SetAttributeValue(OdfChart + "series-source", "rows");
        categories.SetAttributeValue(Table + "cell-range-address", "local-table.$B$1:.$D$1");
        for (var index = 0; index < series.Length; index++)
        {
            var row = index + 2;
            series[index].SetAttributeValue(OdfChart + "label-cell-address", $"local-table.$A${row}");
            series[index].SetAttributeValue(OdfChart + "values-cell-range-address", $"local-table.$B${row}:.$D${row}");
        }
        if (mutation == "line-row-wrong-label") { series[1].SetAttributeValue(OdfChart + "label-cell-address", "local-table.$A$2"); }
        if (mutation == "line-row-shared-style") { series[1].SetAttributeValue(OdfChart + "style-name", "LocalLineRows"); }
        TransposeLocalChartTable(chart);
    }

    private static void TransposeLocalChartTable(XElement chart)
    {
        var table = Assert.Single(chart.Elements(Table + "table"));
        var headers = Assert.Single(table.Elements(Table + "table-header-rows"));
        var body = Assert.Single(table.Elements(Table + "table-rows"));
        var columns = table.Descendants(Table + "table-row").Select(row => row.Elements(Table + "table-cell").ToArray()).ToArray();
        var rows = Enumerable.Range(0, columns[0].Length)
            .Select(index => new XElement(Table + "table-row", columns.Select(column => column[index]))).ToArray();
        headers.ReplaceNodes(rows[0]);
        body.ReplaceNodes(rows.Skip(1));
        Assert.Single(table.Elements(Table + "table-columns").Elements(Table + "table-column"))
            .SetAttributeValue(Table + "number-columns-repeated", "3");
    }

    private static Task<MemoryStream> LocalChartAsync(string name, string value, string mutation, bool byRows = false)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            var book = SpreadsheetConversionTests.ReadXml(zip, "content.xml");
            book.Descendants(Table + "table").Last().SetAttributeValue(Table + "name", "local-table");
            SpreadsheetChartTests.Write(zip, "content.xml", book);
            var document = SpreadsheetConversionTests.ReadXml(zip, Part);
            var chart = Assert.Single(document.Descendants(OdfChart + "chart"));
            chart.SetAttributeValue(Xlink + "href", ".");
            if (mutation.StartsWith("outline", StringComparison.Ordinal))
            {
                chart.SetAttributeValue(OdfChart + "style-name", "Outline");
                var graphics = new XElement(Style + "graphic-properties", new XAttribute(Draw + "stroke", "none"));
                if (mutation == "outline-colored")
                {
                    graphics.SetAttributeValue(Draw + "fill", "solid");
                    graphics.SetAttributeValue(Draw + "fill-color", "#71b9d2");
                }
                var style = new XElement(Style + "style", new XAttribute(Style + "name", "Outline"),
                    new XAttribute(Style + "family", "chart"), graphics);
                if (mutation == "outline-text-properties") { style.Add(new XElement(Style + "text-properties")); }
                Assert.IsType<XElement>(document.Root).AddFirst(new XElement(Office + "automatic-styles", style));
                if (mutation == "outline-linked-y")
                {
                    var y = Assert.Single(chart.Descendants(OdfChart + "axis"), a => (string?)a.Attribute(OdfChart + "dimension") == "y");
                    SpreadsheetChartTests.StyleProperties(document, y, "LocalAxis")
                        .SetAttributeValue(OdfChart + "link-data-style-to-source", "true");
                }
            }
            if (mutation.StartsWith("outline-wall", StringComparison.Ordinal))
            {
                var graphics = new XElement(Style + "graphic-properties",
                    new XAttribute(Draw + "fill", "solid"), new XAttribute(Draw + "fill-color", "#ecad87"));
                if (mutation == "outline-wall-stroke") { graphics.SetAttributeValue(Draw + "stroke", "solid"); }
                if (mutation == "outline-wall-opacity") { graphics.SetAttributeValue(Draw + "opacity", "80%"); }
                Assert.Single(document.Descendants(Office + "automatic-styles")).Add(new XElement(Style + "style",
                    new XAttribute(Style + "name", "Wall"), new XAttribute(Style + "family", "chart"), graphics));
                var wall = new XElement(OdfChart + "wall", new XAttribute(OdfChart + "style-name", "Wall"));
                if (mutation == "outline-wall-child") { wall.Add(new XElement(OdfChart + "title")); }
                var plot = Assert.Single(chart.Descendants(OdfChart + "plot-area"));
                plot.Add(wall);
                if (mutation == "outline-wall-3d")
                {
                    plot.SetAttributeValue(OdfChart + "style-name", "Plot3D");
                    Assert.Single(document.Descendants(Office + "automatic-styles")).Add(new XElement(Style + "style",
                        new XAttribute(Style + "name", "Plot3D"), new XAttribute(Style + "family", "chart"),
                        new XElement(Style + "chart-properties", new XAttribute(OdfChart + "three-dimensional", "true"))));
                }
                if (mutation == "outline-wall-duplicate") { plot.Add(new XElement(wall)); }
                if (mutation == "outline-wall-floor") { plot.Add(new XElement(OdfChart + "floor", new XAttribute(OdfChart + "style-name", "Wall"))); }
            }
            var categories = Assert.Single(chart.Descendants(OdfChart + "categories"));
            categories.SetAttributeValue(Table + "cell-range-address", "local-table.$A$2:.$A$4");
            var series = chart.Descendants(OdfChart + "series").ToArray();
            series[0].SetAttributeValue(OdfChart + "label-cell-address", "local-table.$B$1");
            series[0].SetAttributeValue(OdfChart + "values-cell-range-address",
                mutation == "foreign-series" ? "'Dashboard'.$B$2:.$B$4" : "local-table.$B$2:.$B$4");
            series[1].SetAttributeValue(OdfChart + "label-cell-address", "local-table.$C$1");
            series[1].SetAttributeValue(OdfChart + "values-cell-range-address",
                mutation == "repeated-series" ? "local-table.$B$2:.$B$4" : "local-table.$C$2:.$C$4");
            var specimen = Number(value);
            if (mutation == "formatted-number") { Assert.IsType<XElement>(specimen.Element(Text + "p")).Value = value + ".00"; }
            if (mutation == "formula-cell") { specimen.SetAttributeValue(Table + "formula", "of:=72"); }
            var rows = new XElement(Table + "table-rows",
                Row(String("Q1"), Number("10"), Number("8")),
                Row(String(mutation == "escaped-category" ? "East _x000D_ & Ã©tÃ©" : "Edited quarter"), specimen, Number("13")),
                Row(String("Q3"), Number("15"), Number("14")));
            if (mutation.Contains("-sparse", StringComparison.Ordinal))
            { rows.Elements().ElementAt(1).Elements().Last().ReplaceWith(Number("NaN")); }
            if (mutation == "surplus-row") { rows.Add(Row(String("Unmapped"), Number("1"), Number("2"))); }
            chart.Add(new XElement(Table + "table", new XAttribute(Table + "name", "local-table"),
                new XElement(Table + "table-header-columns", new XElement(Table + "table-column")),
                new XElement(Table + "table-columns",
                    new XElement(Table + "table-column", new XAttribute(Table + "number-columns-repeated", "2"))),
                new XElement(Table + "table-header-rows",
                    Row(new XElement(Table + "table-cell", new XElement(Text + "p")), String(name), String("Actual"))),
                rows));
            if (mutation.StartsWith("scatter-local", StringComparison.Ordinal))
            {
                chart.SetAttributeValue(OdfChart + "class", "chart:scatter");
                var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
                foreach (var axis in plot.Elements(OdfChart + "axis"))
                {
                    var dimension = (string?)axis.Attribute(OdfChart + "dimension");
                    SpreadsheetChartTests.StyleProperties(document, axis, "LocalScatterAxis" + dimension)
                        .SetAttributeValue(OdfChart + "link-data-style-to-source", "false");
                }
                for (var index = 0; index < series.Length; index++)
                {
                    var item = series[index];
                    var x = index == 0 || mutation == "scatter-local-domain-alias" ? "B" : "D";
                    var y = index == 0 ? "C" : "E";
                    item.SetAttributeValue(OdfChart + "class", "chart:scatter");
                    item.SetAttributeValue(OdfChart + "label-cell-address", $"local-table.${y}$1");
                    item.SetAttributeValue(OdfChart + "values-cell-range-address", $"local-table.${y}$2:.${y}$4");
                    item.AddFirst(new XElement(OdfChart + "domain",
                        new XAttribute(Table + "cell-range-address", $"local-table.${x}$2:.${x}$4")));
                    var style = SpreadsheetChartTests.StyleProperties(document, item, "LocalScatterSeries" + y);
                    var marked = mutation is "scatter-local-points" or "scatter-local-marked";
                    style.SetAttributeValue(OdfChart + "symbol-type", marked ? "named-symbol"
                        : mutation == "scatter-local-automatic-marker" ? "automatic" : "none");
                    if (marked)
                    {
                        style.SetAttributeValue(OdfChart + "symbol-name", index == 0 ? "square" : "diamond");
                        style.SetAttributeValue(OdfChart + "symbol-width", index == 0 ? "6pt" : "8pt");
                        style.SetAttributeValue(OdfChart + "symbol-height", index == 0 ? "6pt" : "8pt");
                    }
                    style.AddAfterSelf(new XElement(Style + "graphic-properties",
                        new XAttribute(Draw + "stroke", mutation == "scatter-local-points" ? "none" : "solid"),
                        new XAttribute(Svg + "stroke-color", "#224080"),
                        new XAttribute(Svg + "stroke-width", "0.06cm")));
                }
                var local = Assert.Single(chart.Elements(Table + "table"));
                Assert.Single(local.Elements(Table + "table-columns").Elements(Table + "table-column"))
                    .SetAttributeValue(Table + "number-columns-repeated", "4");
                var header = Assert.Single(local.Elements(Table + "table-header-rows").Elements(Table + "table-row"));
                header.Elements(Table + "table-cell").ElementAt(1).AddBeforeSelf(String("Series1"));
                header.Elements(Table + "table-cell").Last().AddBeforeSelf(String("Series3"));
                var board = rows.Elements().ToArray();
                var firstDomain = new[] { "-3", "2", "12" };
                var secondDomain = new[] { "-5", "6", "9" };
                for (var point = 0; point < board.Length; point++)
                {
                    var cells = board[point].Elements().ToArray();
                    var label = point == 0 && mutation == "scatter-local-authored-row-label" ? "Early" : ((char)('1' + point)).ToString();
                    cells[0].ReplaceWith(String(label));
                    cells[1].AddBeforeSelf(Number(firstDomain[point]));
                    cells[2].AddBeforeSelf(Number(point == 1 && mutation == "scatter-local-missing-coordinate" ? "NaN" : secondDomain[point]));
                }
            }
            if (mutation.StartsWith("line-", StringComparison.Ordinal)) { LocalLine(document, chart, series, mutation); }
            if (byRows) { BindLocalLineRows(document, chart, series, categories, mutation); }
            var pie = mutation.StartsWith("pie", StringComparison.Ordinal);
            if (pie || mutation.StartsWith("ring", StringComparison.Ordinal))
            {
                chart.SetAttributeValue(OdfChart + "class", pie ? "chart:circle" : "chart:ring");
                var axis = Assert.Single(chart.Descendants(OdfChart + "axis"), node => (string?)node.Attribute(OdfChart + "dimension") == "y");
                axis.Elements(OdfChart + "grid").Remove();
                if (mutation != "pie-implicit-direction")
                {
                    SpreadsheetChartTests.StyleProperties(document, axis, "CircularDirection").SetAttributeValue(OdfChart + "reverse-direction",
                        mutation == "pie-counterclockwise" ? "false" : "true");
                }
                if (mutation == "ring-outside-first")
                {
                    chart.Elements(OdfChart + "legend").Remove();
                    var plot = Assert.Single(chart.Elements(OdfChart + "plot-area"));
                    var layout = SpreadsheetChartTests.StyleProperties(document, plot, "CircularAutomaticPlot");
                    layout.SetAttributeValue(OdfChart + "auto-position", "true");
                    layout.SetAttributeValue(OdfChart + "auto-size", "true");
                    var categoryAxis = Assert.IsType<XElement>(categories.Parent);
                    SpreadsheetChartTests.StyleProperties(document, categoryAxis, "CircularRingOrder")
                        .SetAttributeValue(OdfChart + "reverse-direction", "true");
                    var styles = Assert.Single(document.Descendants(Office + "automatic-styles"));
                    foreach (var (ring, color) in series.Zip(new[] { "#cc6633", "#3366cc" }))
                    {
                        var styleName = "RingPoint" + color[1..];
                        styles.Add(new XElement(Style + "style", new XAttribute(Style + "name", styleName),
                            new XAttribute(Style + "family", "chart"), new XElement(Style + "graphic-properties",
                                new XAttribute(Draw + "fill-color", color))));
                        ring.Add(new XElement(OdfChart + "data-point", new XAttribute(OdfChart + "style-name", styleName)));
                    }
                }
                else if (mutation != "ring-two-series")
                {
                    series[1].Remove();
                    var localTable = Assert.Single(chart.Elements(Table + "table"));
                    localTable.Descendants(Table + "table-column").Last().Attribute(Table + "number-columns-repeated")?.Remove();
                    foreach (var row in localTable.Descendants(Table + "table-row"))
                    { row.Elements(Table + "table-cell").Last().Remove(); }
                }
            }
            SpreadsheetChartTests.Write(zip, Part, document);

            static XElement Row(params XElement[] cells) => new(Table + "table-row", cells);
            static XElement String(string text) => new(Table + "table-cell",
                new XAttribute(Office + "value-type", "string"), new XElement(Text + "p", text));
        });

    private static XElement Number(string text) => new(Table + "table-cell",
        new XAttribute(Office + "value-type", "float"), new XAttribute(Office + "value", text), new XElement(Text + "p", text));
}
