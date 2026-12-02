using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetChartFixture() : SemanticFeatureFixture("live-column-charts.ods.xml",
    Expectations, ["content", "bindings", "layout"])
{
    internal const string Expectations = "features/live-column-charts-expectations.json";
}

public sealed class SpreadsheetChartTests(SpreadsheetChartFixture fixture) : IClassFixture<SpreadsheetChartFixture>
{
    private const string Source = "live-column-charts.ods.xml";
    private const string Embedded = "Quarterly results/content.xml";
    private const string Main = "content.xml";
    private const string Manifest = "META-INF/manifest.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";

    [Theory]
    [InlineData("bottom", "b")]
    [InlineData("end", "r")]
    public Task ClusteredColumnLegendOwnsItsPairedPaintAndKeepsLiveBindings(string position, string nativePosition)
        => AssertBarLegendAsync(position, nativePosition, horizontal: false, "clustered", null);

    [Theory]
    [InlineData("bottom", "b")]
    [InlineData("end", "r")]
    public Task AutomaticHorizontalBarLegendOwnsItsPairedPaintAndKeepsLiveBindings(string position, string nativePosition)
        => AssertBarLegendAsync(position, nativePosition, horizontal: true, "clustered", null);

    [Theory]
    [InlineData("stacked", "stacked", "bottom", "b")]
    [InlineData("stacked", "stacked", "end", "r")]
    [InlineData("percentage", "percentStacked", "bottom", "b")]
    [InlineData("percentage", "percentStacked", "end", "r")]
    public Task AutomaticHorizontalGroupedLegendKeepsPaintAxesAndLinkedSeries(string attribute, string grouping, string position, string side)
        => AssertBarLegendAsync(position, side, horizontal: true, grouping, attribute);

    private static async Task AssertBarLegendAsync(string position, string nativePosition, bool horizontal,
        string grouping, string? groupingAttribute)
    {
        using var source = await WithColumnLegendPaintAsync((chart, legend, _) =>
        {
            legend.SetAttributeValue(OdfChart + "legend-position", position);
            if (horizontal)
            {
                var properties = HorizontalPlotProperties(chart);
                properties.SetAttributeValue(OdfChart + "vertical", "true");
                if (groupingAttribute is not null) { properties.SetAttributeValue(OdfChart + groupingAttribute, "true"); }
            }
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var plot = Assert.Single(chart.Descendants(C + "barChart"));
        Assert.Equal(horizontal ? "bar" : "col", (string?)plot.Element(C + "barDir")?.Attribute("val"));
        Assert.Equal(grouping, (string?)plot.Element(C + "grouping")?.Attribute("val"));
        if (groupingAttribute is not null)
        {
            Assert.Equal("100", (string?)plot.Element(C + "overlap")?.Attribute("val"));
            var category = Assert.Single(chart.Descendants(C + "catAx"));
            var value = Assert.Single(chart.Descendants(C + "valAx"));
            Assert.Equal("l", (string?)category.Element(C + "axPos")?.Attribute("val"));
            Assert.Equal("b", (string?)value.Element(C + "axPos")?.Attribute("val"));
            Assert.Equal((string?)value.Element(C + "axId")?.Attribute("val"), (string?)category.Element(C + "crossAx")?.Attribute("val"));
            Assert.Equal((string?)category.Element(C + "axId")?.Attribute("val"), (string?)value.Element(C + "crossAx")?.Attribute("val"));
            Assert.Equal(grouping == "percentStacked" ? "0%" : null, (string?)value.Element(C + "numFmt")?.Attribute("formatCode"));
        }
        Assert.Equal(new[]
        {
            "'Chart data'!$B$1", "'Chart data'!$A$2:$A$4", "'Chart data'!$B$2:$B$4",
            "'Chart data'!$C$1", "'Chart data'!$A$2:$A$4", "'Chart data'!$C$2:$C$4",
        }, plot.Descendants(C + "f").Select(formula => formula.Value));
        var legend = Assert.Single(chart.Descendants(C + "legend"));
        Assert.Equal(nativePosition, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
        var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
        Assert.Equal("EFC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var outline = Assert.IsType<XElement>(paint.Element(A + "ln"));
        Assert.Equal("6C21AA", (string?)outline.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("19080", (string?)outline.Attribute("w"));
        Assert.Null(chart.Root?.Element(C + "spPr"));
        Assert.Empty(chart.Descendants(C + "manualLayout"));
        Assert.Equal("gap", (string?)Assert.Single(chart.Descendants(C + "dispBlanksAs")).Attribute("val"));
    }

    [Theory]
    [InlineData("stacked")]
    [InlineData("overlay")]
    [InlineData("opacity")]
    [InlineData("no-outline")]
    public async Task OtherColumnLegendProfilesKeepTheExistingLoss(string mutation)
    {
        using var source = await WithColumnLegendPaintAsync((chart, _, paint) =>
        {
            var plot = chart.Descendants(OdfChart + "plot-area").Single();
            switch (mutation)
            {
                case "stacked": StyleProperties(chart, plot, "Stacked").SetAttributeValue(OdfChart + "stacked", "true"); break;
                case "overlay": plot.Elements(OdfChart + "series").Last().SetAttributeValue(OdfChart + "class", "chart:line"); break;
                case "opacity": paint.SetAttributeValue(Draw + "opacity", "50%"); break;
                case "no-outline":
                    paint.SetAttributeValue(Draw + "stroke", "none");
                    paint.SetAttributeValue(Svg + "stroke-color", null);
                    paint.SetAttributeValue(Svg + "stroke-width", null);
                    break;
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var strict = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Embedded, strict.Part);
        Assert.Contains("style-name", strict.Message);
        diagnostics.Diagnostics.Clear();
        output.SetLength(0);
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(new[] { strict.Message, "Unbound automatic chart styles are omitted." }, diagnostics.Diagnostics.Select(row => row.Message));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Null(Assert.Single(chart.Descendants(C + "legend")).Element(C + "spPr"));
        var bar = Assert.Single(chart.Descendants(C + "barChart"));
        Assert.Equal("col", (string?)bar.Element(C + "barDir")?.Attribute("val"));
        Assert.Equal(mutation == "stacked" ? "stacked" : "clustered", (string?)bar.Element(C + "grouping")?.Attribute("val"));
        Assert.Equal(mutation == "overlay", chart.Descendants(C + "lineChart").Any());
    }

    [Theory]
    [InlineData("manual", "style-name", null, "clustered")]
    [InlineData("3-D", "three-dimensional", null, "clustered")]
    [InlineData("mixed", "style-name", null, "clustered")]
    [InlineData("wrong owner", "Chart stroke formatting requires", null, "clustered")]
    [InlineData("manual", "style-name", "stacked", "stacked")]
    [InlineData("3-D", "three-dimensional", "percentage", "percentStacked")]
    [InlineData("mixed", "style-name", "stacked", "stacked")]
    [InlineData("wrong owner", "Chart stroke formatting requires", "percentage", "percentStacked")]
    public async Task HorizontalBarLegendKeepsLossBoundaries(string mutation, string firstDiagnostic,
        string? groupingAttribute, string grouping)
    {
        using var source = await WithColumnLegendPaintAsync((chart, legend, paint) =>
        {
            var plot = chart.Descendants(OdfChart + "plot-area").Single();
            var properties = HorizontalPlotProperties(chart);
            properties.SetAttributeValue(OdfChart + "vertical", "true");
            if (groupingAttribute is not null) { properties.SetAttributeValue(OdfChart + groupingAttribute, "true"); }
            switch (mutation)
            {
                case "manual":
                    plot.SetAttributeValue(Svg + "x", "2cm");
                    plot.SetAttributeValue(Svg + "y", "1cm");
                    plot.SetAttributeValue(Svg + "width", "8cm");
                    plot.SetAttributeValue(Svg + "height", "4cm");
                    break;
                case "3-D": properties.SetAttributeValue(OdfChart + "three-dimensional", "true"); break;
                case "mixed": plot.Elements(OdfChart + "series").Last().SetAttributeValue(OdfChart + "class", "chart:line"); break;
                case "wrong owner":
                    var legendStyle = paint.Parent!;
                    paint.Remove();
                    properties.Parent!.Add(paint);
                    legendStyle.Remove();
                    legend.SetAttributeValue(OdfChart + "style-name", null);
                    break;
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var strict = Assert.Single(sink.Diagnostics);
        Assert.Contains(firstDiagnostic, strict.Message, StringComparison.Ordinal);
        Assert.Equal(Embedded, strict.Part);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(strict.Message, sink.Diagnostics[0].Message);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        const string part = "xl/charts/chart1.xml";
        if (mutation == "mixed")
        {
            Assert.Null(zip.GetEntry(part));
            Assert.Contains(sink.Diagnostics, notice => notice.Message.StartsWith("A column and line chart requires", StringComparison.Ordinal));
            return;
        }
        var chart = SpreadsheetConversionTests.ReadXml(zip, part);
        Assert.Null(Assert.Single(chart.Descendants(C + "legend")).Element(C + "spPr"));
        Assert.Equal("bar", (string?)Assert.Single(chart.Descendants(C + "barDir")).Attribute("val"));
        Assert.Equal(grouping, (string?)Assert.Single(chart.Descendants(C + "grouping")).Attribute("val"));
        Assert.Equal(mutation == "manual", chart.Descendants(C + "manualLayout").Any());
    }

    private static XElement HorizontalPlotProperties(XDocument chart)
        => StyleProperties(chart, chart.Descendants(OdfChart + "plot-area").Single(), "Horizontal");

    private static Task<MemoryStream> WithColumnLegendPaintAsync(Action<XDocument, XElement, XElement> change) =>
        AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, Embedded);
            var legend = Assert.Single(chart.Descendants(OdfChart + "legend"));
            var properties = StyleProperties(chart, legend, "LegendPaint");
            var paint = new XElement(properties.Name.Namespace + "graphic-properties", new XAttribute(Draw + "fill", "solid"),
                new XAttribute(Draw + "fill-color", "#efc14a"), new XAttribute(Draw + "stroke", "solid"),
                new XAttribute(Svg + "stroke-color", "#6c21aa"), new XAttribute(Svg + "stroke-width", "0.053cm"));
            properties.ReplaceWith(paint);
            change(chart, legend, paint);
            Write(zip, Embedded, chart);
        });

    [Theory]
    [InlineData("bindings")]
    [InlineData("layout")]
    [InlineData("content")]
    public Task SemanticChecksDistinguishLiveChartPartsFromLayoutAndCells(string changed) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = changed switch
            {
                "content" => "xl/worksheets/sheet2.xml",
                "layout" => "xl/drawings/drawing1.xml",
                _ => "xl/charts/chart1.xml"
            };
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            if (changed == "bindings")
            {
                document.Descendants(C + "val").First().Descendants(C + "f").Single().Value = "'Chart data'!$C$2:$C$4";
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/selected.xml", "chart", document);
            }
            else
            {
                var ns = document.Root?.Name.Namespace ?? throw new InvalidDataException();
                if (changed == "layout") { document.Descendants(ns + "pos").Single().SetAttributeValue("x", "1234"); }
                else
                {
                    document.Descendants(ns + "c").Single(node => (string?)node.Attribute("r") == "B2")
                        .SetElementValue(ns + "v", "21");
                }
                Write(zip, part, document);
            }
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "bindings", "layout", "content" })
        {
            var differences = ContentExpectations.Check(path, expected, intent);
            if (intent == changed) { Assert.NotEmpty(differences); }
            else { Assert.Empty(differences); }
        }
    });

    [Fact]
    public async Task NestedChartReadRestoresTheOuterDeflatePosition()
    {
        using var source = await AlterAsync(zip =>
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, Main);
            var dashboard = document.Descendants(Table + "table").First();
            // Incompressible enough to force reads after resuming content.xml.
            var random = new Random(1234);
            var bytes = new byte[16];
            for (var i = 0; i < 4096; i++)
            {
                random.NextBytes(bytes);
                dashboard.Add(new XElement(Table + "table-row", new XElement(Table + "table-cell",
                    new XAttribute(Office + "value-type", "string"), new XAttribute(Office + "string-value", Convert.ToHexString(bytes)))));
            }
            Write(zip, Main, document);
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var actual = new ZipArchive(output, ZipArchiveMode.Read);
        using var baseline = new ZipArchive(new MemoryStream(fixture.CopyOutput()), ZipArchiveMode.Read);
        Assert.Equal(SpreadsheetConversionTests.ReadXml(baseline, "xl/worksheets/sheet2.xml").ToString(),
            SpreadsheetConversionTests.ReadXml(actual, "xl/worksheets/sheet2.xml").ToString());
        Assert.Equal(SpreadsheetConversionTests.ReadXml(baseline, "xl/charts/chart1.xml").ToString(),
            SpreadsheetConversionTests.ReadXml(actual, "xl/charts/chart1.xml").ToString());
    }

    [Theory]
    [InlineData("A2:B4", "C2:C4", "'Chart data'!$A$2:$B$4")]
    [InlineData("A2:C3", "A4:C4", "'Chart data'!$A$2:$C$3")]
    [InlineData("A2:B3", "C2:C3", "'Chart data'!$A$2:$B$3")]
    [InlineData("A2:B3", "A4:B4", "'Chart data'!$A$2:$B$3")]
    [InlineData("A2:C3", "D2:D3", "'Chart data'!$A$2:$C$3")]
    public async Task CategoryHierarchyUsesTheValueVectorOrientation(string categories, string values, string expected)
    {
        using var source = await WithCategoryHierarchyAsync(categories, values, values);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var binding = chart.Descendants(C + "cat").ToArray();
        Assert.Equal(2, binding.Length);
        Assert.All(binding, category =>
        {
            var reference = Assert.Single(category.Elements());
            Assert.Equal(C + "multiLvlStrRef", reference.Name);
            Assert.Equal(expected, (string?)reference.Element(C + "f"));
        });
        Assert.Equal("0", (string?)Assert.Single(chart.Descendants(C + "noMultiLvlLbl")).Attribute("val"));
        var series = chart.Descendants(C + "val").ToArray();
        Assert.Equal(2, series.Length);
        Assert.All(series, value =>
            Assert.NotNull(value.Element(C + "numRef")?.Element(C + "f")));
    }

    [Theory]
    [InlineData("C2:C4", "A2:C2")]
    [InlineData("C2:C3", "D2:D3")]
    public async Task CategoryHierarchyRejectsInconsistentSeriesGeometry(string first, string second)
    {
        using var source = await WithCategoryHierarchyAsync("A2:B4", first, second);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetFormulaTests.Convert(source));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("equally sized worksheet series in one direction", failure.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HierarchyIntentsDistinguishLiveCategoryBindingFromAxisDisplay()
    {
        using var source = await WithCategoryHierarchyAsync("A2:B4", "B2:B4", "C2:C4");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "fixtures", SpreadsheetChartFixture.Expectations);
        var manifest = Assert.IsType<JsonObject>(JsonNode.Parse(await File.ReadAllTextAsync(fixturePath)));
        var expectations = Assert.IsType<JsonObject>(manifest["spreadsheets"]);
        var binding = Assert.IsType<JsonObject>(Assert.Single(Assert.IsType<JsonArray>(expectations["bindings"]?["chartBindings"])));
        foreach (var item in Assert.IsType<JsonArray>(binding["series"]))
        {
            var series = Assert.IsType<JsonObject>(item);
            series["categories"] = "'Chart data'!$A$2:$B$4";
            series["hierarchicalCategories"] = true;
        }
        var layout = Assert.IsType<JsonObject>(Assert.Single(Assert.IsType<JsonArray>(expectations["layout"]?["chartLayout"])));
        layout["xHierarchicalLabels"] = true;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        var expected = Path.ChangeExtension(path, ".json");
        var damaged = Path.ChangeExtension(path, ".damaged.xlsx");
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            await File.WriteAllTextAsync(expected, manifest.ToJsonString());
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var original in new[] { "content", "bindings", "layout" })
            { Assert.Empty(ContentExpectations.Check(path, expected, original)); }
            foreach (var mutation in new[] { "formula", "reference-kind", "missing-flag", "disabled-flag", "disconnected-flag" })
            {
                File.Copy(path, damaged, overwrite: true);
                var bindingChanged = mutation is "formula" or "reference-kind";
                NativeDocumentMutation.CheckSpreadsheetChartMutation(damaged, expected, "xl/charts/chart1.xml",
                    chart => Mutate(chart, mutation), bindingChanged ? "bindings" : "layout", bindingChanged
                        ? "The live chart categories reference differs." : "The live chart X axis label hierarchy differs.");
            }
        }
        finally
        {
            File.Delete(path);
            File.Delete(expected);
            File.Delete(damaged);
        }

        static void Mutate(XDocument chart, string mutation)
        {
            if (mutation == "formula")
            {
                chart.Descendants(C + "multiLvlStrRef").First().SetElementValue(C + "f", "'Chart data'!$B$2:$C$4");
                return;
            }
            if (mutation == "reference-kind")
            {
                chart.Descendants(C + "multiLvlStrRef").First().Name = C + "strRef";
                return;
            }
            var axis = Assert.Single(chart.Descendants(C + "catAx"));
            var flag = Assert.Single(axis.Elements(C + "noMultiLvlLbl"));
            if (mutation == "disabled-flag") { flag.SetAttributeValue("val", "1"); return; }
            if (mutation == "disconnected-flag")
            {
                var decoy = new XElement(axis);
                Assert.Single(decoy.Elements(C + "axId")).SetAttributeValue("val", "3");
                axis.AddBeforeSelf(decoy);
            }
            flag.Remove();
        }
    }

    private static Task<MemoryStream> WithCategoryHierarchyAsync(string categories, string first, string second) => AlterAsync(zip =>
    {
        var chart = SpreadsheetConversionTests.ReadXml(zip, Embedded);
        chart.Descendants(OdfChart + "categories").Single().SetAttributeValue(Table + "cell-range-address", "'Chart data'." + categories);
        var series = chart.Descendants(OdfChart + "series").ToArray();
        series[0].SetAttributeValue(OdfChart + "values-cell-range-address", "'Chart data'." + first);
        series[1].SetAttributeValue(OdfChart + "values-cell-range-address", "'Chart data'." + second);
        Write(zip, Embedded, chart);
    });

    [Theory]
    [InlineData("missing-sheet", ConversionFailure.InvalidInput)]
    [InlineData("missing-part", ConversionFailure.InvalidInput)]
    [InlineData("mismatched-count", ConversionFailure.UnsupportedContent)]
    [InlineData("embedded-table", ConversionFailure.UnsupportedContent)]
    [InlineData("unbound-chart", ConversionFailure.UnsupportedContent)]
    [InlineData("invalid-line-categories", ConversionFailure.UnsupportedContent)]
    [InlineData("mixed-line-series", ConversionFailure.UnsupportedContent)]
    public async Task BadChartSourcesCannotAppearAsSuccessfulStrictConversion(string problem, ConversionFailure expected)
    {
        using var source = await AlterAsync(zip =>
        {
            if (problem == "missing-part") { zip.GetEntry(Embedded)?.Delete(); return; }
            if (problem == "unbound-chart")
            {
                var workbook = SpreadsheetConversionTests.ReadXml(zip, Main);
                workbook.Descendants(Table + "shapes").Single().Remove();
                Write(zip, Main, workbook);
                return;
            }
            var chart = SpreadsheetConversionTests.ReadXml(zip, Embedded);
            if (problem == "embedded-table")
            {
                var root = chart.Descendants(OdfChart + "chart").Single();
                root.Attribute(Xlink + "href")?.Remove();
                root.Add(new XElement(Table + "table", new XAttribute(Table + "name", "Chart data")));
            }
            else if (problem is "invalid-line-categories" or "mixed-line-series")
            {
                chart.Descendants(OdfChart + "chart").Single().SetAttributeValue(OdfChart + "class", "chart:line");
                if (problem == "invalid-line-categories")
                {
                    chart.Descendants(OdfChart + "categories").Single()
                        .SetAttributeValue(Table + "cell-range-address", "'Chart data'.A2:B3");
                }
                else { chart.Descendants(OdfChart + "series").First().SetAttributeValue(OdfChart + "class", "chart:bar"); }
            }
            else
            {
                var values = chart.Descendants(OdfChart + "series").First().Attribute(OdfChart + "values-cell-range-address")
                    ?? throw new InvalidDataException();
                values.Value = problem == "missing-sheet" ? "'Missing data'.B2:B4" : "'Chart data'.B2:B3";
            }
            Write(zip, Embedded, chart);
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(expected, failure.Failure);
        Assert.Equal(0, budget.Current);
        Assert.True(source.CanRead);
        Assert.True(output.CanWrite);
    }

    [Fact]
    public async Task RepeatedCellChartsHaveSeparateNativeRelationships()
    {
        using var source = await AlterAsync(zip =>
        {
            var content = SpreadsheetConversionTests.ReadXml(zip, Main);
            var dashboard = content.Descendants(Table + "table").First();
            var frame = dashboard.Descendants(Draw + "frame").Single();
            frame.Remove();
            dashboard.Element(Table + "shapes")?.Remove();
            frame.SetAttributeValue(Svg + "x", "0cm");
            frame.SetAttributeValue(Svg + "y", "0cm");
            var cell = dashboard.Descendants(Table + "table-cell").Single();
            cell.SetAttributeValue(Table + "number-columns-repeated", "2");
            cell.Add(frame);
            Write(zip, Main, content);
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
        var ns = drawing.Root?.Name.Namespace ?? throw new InvalidDataException();
        Assert.Equal(["0", "1"], drawing.Descendants(ns + "from").Select(node => node.Element(ns + "col")?.Value));
        XNamespace relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        Assert.Equal(2, drawing.Descendants(C + "chart").Select(node => (string?)node.Attribute(relationships + "id")).Distinct().Count());
        Assert.NotNull(zip.GetEntry("xl/charts/chart1.xml"));
        Assert.NotNull(zip.GetEntry("xl/charts/chart2.xml"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmbeddedChartAdmissionAndCancellationReleaseBothReaders(bool cancellation)
    {
        var prepared = await FeatureFixtureSource.CreateAsync(Source);
        await ConversionAdmissionAssertions.SweepAsync(prepared.Input, SpreadsheetConversionTests.Convert, cancellation, 32 * 1024 * 1024);
    }

    internal static async Task<MemoryStream> AlterAsync(Action<ZipArchive> change, string source = Source)
    {
        var input = await FeatureFixtureSource.ReadInputAsync(source);
        var stream = new MemoryStream();
        stream.Write(input);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true)) { change(zip); }
        stream.Position = 0;
        return stream;
    }

    internal static void Write(ZipArchive zip, string part, XDocument document)
    {
        zip.GetEntry(part)?.Delete();
        using var output = zip.CreateEntry(part).Open();
        document.Save(output);
    }

    internal static XElement StyleProperties(XDocument document, XElement target, string defaultName)
    {
        XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        var root = document.Root ?? throw new InvalidDataException();
        var container = root.Element(Office + "automatic-styles");
        if (container is null)
        {
            container = new XElement(Office + "automatic-styles");
            root.AddFirst(container);
        }
        var name = (string?)target.Attribute(OdfChart + "style-name");
        if (name is null)
        {
            var properties = new XElement(style + "chart-properties");
            container.Add(new XElement(style + "style", new XAttribute(style + "name", defaultName),
                new XAttribute(style + "family", "chart"), properties));
            target.SetAttributeValue(OdfChart + "style-name", defaultName);
            return properties;
        }
        return container.Elements(style + "style").Single(node => (string?)node.Attribute(style + "name") == name)
            .Elements(style + "chart-properties").Single();
    }
}

public sealed class SpreadsheetLineChartFixture() : SemanticFeatureFixture("live-line-charts.ods.xml",
    "features/live-line-charts-expectations.json", ["content", "bindings", "layout"]) { }

public sealed class SpreadsheetLineChartTests(SpreadsheetLineChartFixture fixture) : IClassFixture<SpreadsheetLineChartFixture>
{
    private const string LabeledLinePart = "LabeledLine/content.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    [Theory]
    [InlineData("bottom", "b")]
    [InlineData("end", "r")]
    public async Task DockedLegendKeepsItsOwnBackgroundAndWorksheetLinks(string sourceSide, string nativeSide)
    {
        using var source = await WithLegendFillAsync((_, legend, _) => legend.SetAttributeValue(OdfChart + "legend-position", sourceSide));
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var legend = Assert.Single(chart.Descendants(C + "legend"));
        Assert.Equal(nativeSide, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
        Assert.Equal("0", (string?)legend.Element(C + "overlay")?.Attribute("val"));
        var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
        Assert.Equal("EFC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var noOutline = Assert.IsType<XElement>(paint.Element(A + "ln"));
        Assert.NotNull(noOutline.Element(A + "noFill"));
        Assert.DoesNotContain(noOutline.Attributes(), attribute => !attribute.IsNamespaceDeclaration);
        Assert.Null(chart.Root?.Element(C + "spPr"));
        Assert.Contains(chart.Descendants(C + "f"), formula => formula.Value == "'Trend data'!$B$1");
    }

    [Theory]
    [InlineData("bottom", "b")]
    [InlineData("end", "r")]
    public async Task DockedLegendKeepsItsOwnSolidOutlineWithoutFill(string sourceSide, string nativeSide)
    {
        using var source = await WithLegendOutlineAsync((legend, _) => legend.SetAttributeValue(OdfChart + "legend-position", sourceSide));
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var legend = Assert.Single(chart.Descendants(C + "legend"));
        Assert.Equal(nativeSide, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
        var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
        Assert.NotNull(paint.Element(A + "noFill"));
        var outline = Assert.IsType<XElement>(paint.Element(A + "ln"));
        Assert.Equal("6C21AA", (string?)outline.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("19080", (string?)outline.Attribute("w"));
        Assert.Equal("solid", (string?)outline.Element(A + "prstDash")?.Attribute("val"));
        Assert.Null(chart.Root?.Element(C + "spPr"));
        Assert.Contains(chart.Descendants(C + "f"), formula => formula.Value == "'Trend data'!$B$1");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("50%")]
    public async Task LegendKeepsPairedOpaqueFillAndOutlineUnderItsOwnShape(string? opacity)
    {
        using var source = await WithLegendOutlineAsync((_, paint) =>
        {
            paint.SetAttributeValue(Draw + "fill", "solid");
            paint.SetAttributeValue(Draw + "fill-color", "#efc14a");
            paint.SetAttributeValue(Draw + "opacity", opacity);
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        if (opacity is null)
        {
            await SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None);
            Assert.Empty(diagnostics.Diagnostics);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<ConversionException>(() =>
                SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
            Assert.Contains("style-name", Assert.Single(diagnostics.Diagnostics).Message);
            diagnostics.Diagnostics.Clear();
            output.SetLength(0);
            source.Position = 0;
            await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
            Assert.Contains(diagnostics.Diagnostics, row => row.Message == "Unbound automatic chart styles are omitted.");
        }
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var legend = Assert.Single(chart.Descendants(C + "legend"));
        var shape = legend.Element(C + "spPr");
        if (opacity is null)
        {
            Assert.Equal("EFC14A", (string?)shape?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
            var line = shape?.Element(A + "ln");
            Assert.Equal("6C21AA", (string?)line?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
            Assert.Equal("19080", (string?)line?.Attribute("w"));
        }
        else { Assert.Null(shape); }
        Assert.Null(chart.Root?.Element(C + "spPr"));
    }

    [Theory]
    [InlineData("0pt", null)]
    [InlineData("10%", null)]
    [InlineData("0.053cm", "#d9d9d9")]
    public async Task UnqualifiedLegendOutlinesKeepOriginalDiagnosticsAndDoNotPaint(string width, string? dormantFill)
    {
        using var source = await WithLegendOutlineAsync((_, paint) =>
        {
            paint.SetAttributeValue(Svg + "stroke-width", width);
            paint.SetAttributeValue(Draw + "fill-color", dormantFill);
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var strict = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(LabeledLinePart, strict.Part);
        Assert.Contains("style-name", strict.Message);
        diagnostics.Diagnostics.Clear();
        output.SetLength(0);
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(new[] { strict.Message, "Unbound automatic chart styles are omitted." }, diagnostics.Diagnostics.Select(row => row.Message));
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Null(Assert.Single(chart.Descendants(C + "legend")).Element(C + "spPr"));
    }

    private static Task<MemoryStream> WithLegendOutlineAsync(Action<XElement, XElement> change) =>
        WithLegendFillAsync((_, legend, paint) =>
        {
            paint.SetAttributeValue(Draw + "fill", "none");
            paint.SetAttributeValue(Draw + "fill-color", null);
            paint.SetAttributeValue(Draw + "stroke", "solid");
            paint.SetAttributeValue(Svg + "stroke-color", "#6c21aa");
            paint.SetAttributeValue(Svg + "stroke-width", "0.053cm");
            change(legend, paint);
        });

    [Theory]
    [InlineData("opacity")]
    [InlineData("placed")]
    [InlineData("stacked")]
    public async Task UnsupportedLegendPaintLeavesTheOriginalWarningsAndUnpaintedLegend(string mutation)
    {
        using var source = await WithLegendFillAsync((chart, legend, fill) =>
        {
            if (mutation == "opacity") { fill.SetAttributeValue(Draw + "opacity", "50%"); }
            else if (mutation == "placed") { legend.SetAttributeValue(Svg + "x", "2cm"); }
            else
            {
                var plot = chart.Descendants(OdfChart + "plot-area").Single();
                SpreadsheetChartTests.StyleProperties(chart, plot, "PlotMarkers").SetAttributeValue(OdfChart + "stacked", "true");
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var diagnostic = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(LabeledLinePart, diagnostic.Part);
        Assert.Contains("style-name", diagnostic.Message);
        diagnostics.Diagnostics.Clear();
        output.SetLength(0);
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, row => row.Message == "Unbound automatic chart styles are omitted.");
        if (mutation == "stacked")
        {
            Assert.Contains("style-name", diagnostics.Diagnostics[0].Message);
            Assert.Contains("A stacked line chart uses zero", diagnostics.Diagnostics[1].Message);
        }
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Null(Assert.Single(chart.Descendants(C + "legend")).Element(C + "spPr"));
    }

    [Fact]
    public async Task LegendPaintDoesNotPermitTheSameFillOnLineSeries()
    {
        using var source = await WithLegendFillAsync((chart, _, _) =>
            chart.Descendants(OdfChart + "series").Last().SetAttributeValue(OdfChart + "style-name", "LegendPaint"));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains("Chart fill formatting", Assert.Single(diagnostics.Diagnostics).Message);
        diagnostics.Diagnostics.Clear();
        output.SetLength(0);
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(2, diagnostics.Diagnostics.Count);
        Assert.Contains("Chart fill formatting", diagnostics.Diagnostics[0].Message);
        Assert.Equal("Unbound automatic chart styles are omitted.", diagnostics.Diagnostics[1].Message);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.NotNull(Assert.Single(chart.Descendants(C + "legend")).Element(C + "spPr")?.Element(A + "solidFill"));
        Assert.Null(chart.Descendants(C + "ser").Last().Element(C + "spPr")?.Element(A + "solidFill"));
    }

    [Fact]
    public async Task LegendPaintUsesTheBoundPlotRatherThanASeparateSeriesStyle()
    {
        using var source = await WithLegendFillAsync((chart, _, _) =>
        {
            var series = chart.Descendants(OdfChart + "series").Last();
            var properties = SpreadsheetChartTests.StyleProperties(chart, series, "LegacyVisible");
            properties.SetAttributeValue(OdfChart + "vertical", "true");
            var stroke = Assert.IsType<XElement>(properties.Parent?.Element(Style + "graphic-properties"));
            stroke.SetAttributeValue(Draw + "stroke", "solid");
            stroke.SetAttributeValue(Svg + "stroke-color", "#2563be");
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        const string message = "Line chart grouping and orientation require a plot style.";
        Assert.Equal(message, Assert.Single(diagnostics.Diagnostics).Message);
        diagnostics.Diagnostics.Clear();
        output.SetLength(0);
        source.Position = 0;
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(message, Assert.Single(diagnostics.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.NotNull(Assert.Single(chart.Descendants(C + "legend")).Element(C + "spPr")?.Element(A + "solidFill"));
        var line = chart.Descendants(C + "ser").Last().Element(C + "spPr")?.Element(A + "ln");
        Assert.Equal("2563BE", (string?)line?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
    }

    private static Task<MemoryStream> WithLegendFillAsync(Action<XDocument, XElement, XElement> change) =>
        SpreadsheetChartTests.AlterAsync(zip =>
        {
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
            var chart = SpreadsheetConversionTests.ReadXml(zip, LabeledLinePart);
            var fill = new XElement(Style + "graphic-properties", new XAttribute(Draw + "stroke", "none"),
                new XAttribute(Draw + "fill", "solid"), new XAttribute(Draw + "fill-color", "#efc14a"));
            var styles = Assert.Single(chart.Descendants(office + "automatic-styles"));
            styles.Add(new XElement(Style + "style", new XAttribute(Style + "name", "LegendPaint"),
                new XAttribute(Style + "family", "chart"), fill));
            var legend = Assert.Single(chart.Descendants(OdfChart + "legend"));
            legend.SetAttributeValue(OdfChart + "style-name", "LegendPaint");
            change(chart, legend, fill);
            SpreadsheetChartTests.Write(zip, LabeledLinePart, chart);
        }, "live-line-charts.ods.xml");

    [Theory]
    [InlineData("bindings")]
    [InlineData("layout")]
    public Task SemanticChecksDistinguishImplicitCategoriesFromPlotType(string changed) => fixture.WithCopyAsync((path, expected) =>
    {
        const string part = "xl/charts/chart2.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            var plot = document.Descendants(C + "lineChart").Single();
            if (changed == "bindings")
            {
                foreach (var series in plot.Elements(C + "ser"))
                {
                    series.Element(C + "val")!.AddBeforeSelf(new XElement(C + "cat", new XElement(C + "strLit",
                        new XElement(C + "ptCount", new XAttribute("val", "1")),
                        new XElement(C + "pt", new XAttribute("idx", "0"), new XElement(C + "v", "First")))));
                }
            }
            else
            {
                plot.Name = C + "barChart";
                plot.AddFirst(new XElement(C + "barDir", new XAttribute("val", "col")));
                plot.Element(C + "grouping")!.SetAttributeValue("val", "clustered");
                plot.Descendants().Where(element => element.Name == C + "marker" || element.Name == C + "smooth").Remove();
            }
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/selected.xml", "chart", document);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "bindings", "layout", "content" })
        {
            var differences = ContentExpectations.Check(path, expected, intent);
            if (intent == changed) { Assert.NotEmpty(differences); }
            else { Assert.Empty(differences); }
        }
    });

    [Theory]
    [InlineData("formula", "Y")]
    [InlineData("cache", "Y")]
    [InlineData("literal", "X")]
    public Task ChangingTitleFailsOnlyChartLayout(string change, string axis) => Chart1MutationFailsOnlyLayout(chart =>
    {
        var category = chart.Descendants(C + "catAx").Single().Element(C + "title")!;
        var value = chart.Descendants(C + "valAx").Single().Element(C + "title")!;
        switch (change)
        {
            case "formula": value.Descendants(C + "f").Single().Value = "'Trend data'!$C$1"; break;
            case "cache": value.Descendants(C + "v").Single().Value = "Wrong saved title"; break;
            case "literal": category.Descendants(A + "t").Single().Value = "Wrong quarter label"; break;
        }
    }, $"The chart {axis} axis title differs.");

    [Theory]
    [InlineData("ln", "w", "36000")]
    [InlineData("srgbClr", "val", "2266AB")]
    [InlineData("alpha", "val", "45000")]
    public Task ChangingGridStrokeFailsOnlyChartLayout(string element, string attribute, string value) => Chart1MutationFailsOnlyLayout(chart =>
    {
        var grid = chart.Descendants(C + "catAx").Single().Element(C + "majorGridlines")!;
        grid.Descendants(A + element).Single().SetAttributeValue(attribute, value);
    }, "The chart gridlines differ.");

    [Theory]
    [InlineData("ln", "w", "36000")]
    [InlineData("srgbClr", "val", "2266AB")]
    [InlineData("alpha", "val", "45000")]
    public Task ChangingSeriesStrokeFailsOnlyChartLayout(string element, string attribute, string value) => Chart1MutationFailsOnlyLayout(chart =>
    {
        var paint = chart.Descendants(C + "ser").First().Element(C + "spPr");
        Assert.IsType<XElement>(paint).Descendants(A + element).Single().SetAttributeValue(attribute, value);
    }, "The chart series paint differs.");

    [Theory]
    [InlineData("symbol", "diamond")]
    [InlineData("size", "9")]
    [InlineData("color", "51A477")]
    public Task ChangingPointMarkerFailsOnlyChartLayout(string property, string value) => Chart1MutationFailsOnlyLayout(chart =>
    {
        var point = chart.Descendants(C + "dPt").Single(node => (int?)node.Element(C + "idx")?.Attribute("val") == 2);
        var marker = Assert.IsType<XElement>(point.Element(C + "marker"));
        var target = property == "color" ? point.Element(C + "spPr")?.Descendants(A + "srgbClr").Single() : marker.Element(C + property);
        Assert.IsType<XElement>(target).SetAttributeValue("val", value);
    }, "The chart markers differ.");

    [Theory]
    [InlineData("circle", "5.5pt", "9pt", "circle", "9", "non-square")]
    [InlineData("circle", "5.5pt", "5.5pt", "circle", "6", "whole number")]
    [InlineData("circle", "90pt", "90pt", "circle", "72", "whole number")]
    [InlineData("arrow-down", "5pt", "5pt", "triangle", "5", "no equivalent")]
    public async Task UnrepresentableMarkerSettingsRequireLossPermission(string name, string width, string height,
        string nativeSymbol, string nativeSize, string diagnostic)
    {
        const string part = "LabeledLine/content.xml";
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var series = chart.Descendants(OdfChart + "series").Last();
            var properties = SpreadsheetChartTests.StyleProperties(chart, series, "LegacyVisible");
            properties.SetAttributeValue(OdfChart + "symbol-type", "named-symbol");
            properties.SetAttributeValue(OdfChart + "symbol-name", name);
            properties.SetAttributeValue(OdfChart + "symbol-width", width);
            properties.SetAttributeValue(OdfChart + "symbol-height", height);
            SpreadsheetChartTests.Write(zip, part, chart);
        }, "live-line-charts.ods.xml");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var target = new ZipArchive(output, ZipArchiveMode.Read);
        var chartPart = SpreadsheetConversionTests.ReadXml(target, "xl/charts/chart1.xml");
        var series = chartPart.Descendants(C + "ser").Last();
        var marker = Assert.IsType<XElement>(series.Element(C + "marker"));
        Assert.Equal(nativeSymbol, (string?)marker.Element(C + "symbol")?.Attribute("val"));
        Assert.Equal(nativeSize, (string?)marker.Element(C + "size")?.Attribute("val"));
        Assert.NotNull(series.Element(C + "val")?.Descendants(C + "f").Single());
    }

    [Theory]
    [InlineData("plot-area", "lines", "false", "requires a scatter plot")]
    [InlineData("series", "interpolation", "cubic-spline", "requires a line or scatter plot style")]
    public async Task UnqualifiedConnectionStyleRolesKeepTheSeriesStroke(string element, string property, string value, string diagnostic)
    {
        const string part = "LabeledLine/content.xml";
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var target = chart.Descendants(OdfChart + element).First();
            SpreadsheetChartTests.StyleProperties(chart, target, "Connection")
                .SetAttributeValue(OdfChart + property, value);
            SpreadsheetChartTests.Write(zip, part, chart);
        }, "live-line-charts.ods.xml");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var targetZip = new ZipArchive(output, ZipArchiveMode.Read);
        var converted = SpreadsheetConversionTests.ReadXml(targetZip, "xl/charts/chart1.xml");
        var series = converted.Descendants(C + "ser").First();
        var stroke = series.Element(C + "spPr")?.Element(A + "ln");
        Assert.Equal("BC3C20", (string?)stroke?.Descendants(A + "srgbClr").Single().Attribute("val"));
        Assert.Equal("0", (string?)series.Element(C + "smooth")?.Attribute("val"));
    }

    private Task Chart1MutationFailsOnlyLayout(Action<XDocument> change, string difference)
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart1.xml", change, "layout", difference);

    [Theory]
    [InlineData("dash", ConversionFailure.UnsupportedContent, "Dashed chart strokes")]
    [InlineData("dormant color", ConversionFailure.UnsupportedContent, "cannot retain its color or opacity")]
    [InlineData("axis stroke", ConversionFailure.UnsupportedContent, "requires gridlines or Cartesian series")]
    [InlineData("opacity precision", ConversionFailure.UnsupportedInput, "Opacity precision exceeds")]
    public async Task GridStrokeFallbackFollowsLossPolicy(string change, ConversionFailure failure, string message)
    {
        const string part = "LabeledLine/content.xml";
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            XElement FindStyle(string name) => chart.Descendants(Style + "style").Single(style => (string?)style.Attribute(Style + "name") == name);
            var wide = FindStyle("WideGrid").Element(Style + "graphic-properties")!;
            switch (change)
            {
                case "dash": wide.SetAttributeValue(Draw + "stroke", "dash"); break;
                case "dormant color":
                    FindStyle("HiddenGrid").Element(Style + "graphic-properties")!.SetAttributeValue(Svg + "stroke-color", "#313131");
                    break;
                case "axis stroke":
                    var axisStroke = new XElement(wide);
                    axisStroke.SetAttributeValue(Svg + "stroke-opacity", ".123456");
                    FindStyle("CategoryLabels").Add(axisStroke);
                    break;
                case "opacity precision": wide.SetAttributeValue(Svg + "stroke-opacity", ".123456"); break;
            }
            SpreadsheetChartTests.Write(zip, part, chart);
        }, "live-line-charts.ods.xml");

        foreach (var handling in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            Task Convert() => SpreadsheetConverter.ConvertAsync(input, output, new(handling), budget, sink, CancellationToken.None);
            if (handling == UnsupportedContentHandling.Strict || failure != ConversionFailure.UnsupportedContent)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(Convert);
                Assert.Equal(failure, error.Failure);
                Assert.Contains(message, error.Diagnostic.Message, StringComparison.Ordinal);
            }
            else
            {
                await Convert();
                Assert.Contains(message, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
                using var target = new ZipArchive(output, ZipArchiveMode.Read);
                var chart = SpreadsheetConversionTests.ReadXml(target, "xl/charts/chart1.xml");
                var x = chart.Descendants(C + "catAx").Single();
                Assert.Null(x.Element(C + "spPr"));
                var grid = x.Element(C + "majorGridlines")!;
                Assert.Equal("C82F19", (string?)grid.Descendants(A + "srgbClr").Single().Attribute("val"));
                Assert.Equal("solid", (string?)grid.Descendants(A + "prstDash").Single().Attribute("val"));
                var hidden = chart.Descendants(C + "valAx").Single().Element(C + "majorGridlines")!;
                Assert.NotNull(hidden.Descendants(A + "noFill").SingleOrDefault());
            }
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("range", ConversionFailure.UnsupportedContent, "single worksheet cell")]
    [InlineData("list", ConversionFailure.UnsupportedContent, "single worksheet cell")]
    [InlineData("style", ConversionFailure.UnsupportedContent, "style-name")]
    [InlineData("missing-sheet", ConversionFailure.InvalidInput, "absent from the workbook")]
    [InlineData("duplicate", ConversionFailure.InvalidInput, "more than once")]
    public async Task AxisTitlesFollowChartLossPolicy(string change, ConversionFailure kind, string message)
    {
        const string part = "LabeledLine/content.xml";
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var axes = chart.Descendants(OdfChart + "axis").ToArray();
            var valueTitle = axes[1].Element(OdfChart + "title")!;
            switch (change)
            {
                case "range": valueTitle.SetAttributeValue(Table + "cell-range", "'Trend data'.B1:C1"); break;
                case "list": valueTitle.SetAttributeValue(Table + "cell-range", "'Trend data'.B1 'Trend data'.C1"); break;
                case "style": axes[0].Descendants(Text + "span").Single().SetAttributeValue(Text + "style-name", "Emphasis"); break;
                case "missing-sheet": valueTitle.SetAttributeValue(Table + "cell-range", "'Missing data'.B1"); break;
                case "duplicate": valueTitle.AddAfterSelf(new XElement(valueTitle)); break;
            }
            SpreadsheetChartTests.Write(zip, part, chart);
        }, "live-line-charts.ods.xml");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(kind, failure.Failure);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Message.Contains(message, StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        if (kind != ConversionFailure.UnsupportedContent) { return; }

        input.Position = 0;
        output.SetLength(0);
        sink = new();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        using var converted = new ZipArchive(output, ZipArchiveMode.Read, true);
        var native = SpreadsheetConversionTests.ReadXml(converted, "xl/charts/chart1.xml");
        Assert.Equal("Quarter  測試", native.Descendants(C + "catAx").Single().Descendants(A + "t").Single().Value);
        var yTitle = native.Descendants(C + "valAx").Single().Element(C + "title");
        if (change == "style") { Assert.Equal("'Trend data'!$B$1", yTitle?.Descendants(C + "f").Single().Value); }
        else { Assert.Null(yTitle); }
    }
}

public sealed class SpreadsheetScatterChartFixture() : SemanticFeatureFixture("live-scatter-charts.ods.xml",
    "features/live-scatter-charts-expectations.json", ["content", "bindings", "layout"]) { }

public sealed class SpreadsheetScatterChartTests(SpreadsheetScatterChartFixture fixture) : IClassFixture<SpreadsheetScatterChartFixture>
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    private const string Source = "live-scatter-charts.ods.xml";
    private const string Part = "Trial/content.xml";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";

    [Theory]
    [InlineData("bottom", "b", false)]
    [InlineData("end", "r", false)]
    [InlineData("end", "r", true)]
    public async Task ScatterLegendOwnsPairedPaintAndKeepsLinkedCoordinatesAndNames(string dock, string nativeDock, bool cachedGeometry)
    {
        using var source = await WithLegendPaintAsync((chart, plot, legend) =>
        {
            legend.SetAttributeValue(OdfChart + "legend-position", dock);
            if (!cachedGeometry) { return; }
            var properties = SpreadsheetChartTests.StyleProperties(chart, plot, "Connectivity");
            properties.SetAttributeValue(OdfChart + "auto-position", "true");
            properties.SetAttributeValue(OdfChart + "auto-size", "true");
            plot.AddFirst(new XElement(OdfChart + "coordinate-region", new XAttribute(Svg + "x", "1cm"),
                new XAttribute(Svg + "y", "2cm"), new XAttribute(Svg + "width", "8cm"), new XAttribute(Svg + "height", "4cm")));
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var legend = Assert.Single(chart.Descendants(C + "legend"));
        Assert.Equal(nativeDock, (string?)legend.Element(C + "legendPos")?.Attribute("val"));
        AssertPairedPaint(legend);
        Assert.Null(chart.Root?.Element(C + "spPr"));
        Assert.Null(Assert.Single(chart.Descendants(C + "plotArea")).Element(C + "spPr"));
        Assert.Empty(chart.Descendants(C + "manualLayout"));
        AssertScatterBindings(chart);
    }

    [Theory]
    [InlineData("manual layout")]
    [InlineData("partial layout")]
    [InlineData("shared series style")]
    public async Task ScatterLegendDoesNotAdmitManualLayoutOrAuthorizeSeriesFill(string change)
    {
        var sharedSeriesStyle = change == "shared series style";
        var partialLayout = change == "partial layout";
        using var source = await WithLegendPaintAsync((_, plot, legend) =>
        {
            if (sharedSeriesStyle)
            {
                plot.Elements(OdfChart + "series").First().SetAttributeValue(OdfChart + "style-name",
                    (string?)legend.Attribute(OdfChart + "style-name"));
            }
            else
            {
                plot.SetAttributeValue(Svg + "x", "1cm");
                plot.SetAttributeValue(Svg + "y", "2cm");
                if (!partialLayout)
                {
                    plot.SetAttributeValue(Svg + "width", "8cm");
                    plot.SetAttributeValue(Svg + "height", "4cm");
                }
            }
        });
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConversionTests.Convert(source, output, budget, diagnostics, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        var strict = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Part, strict.Part);
        Assert.Contains(sharedSeriesStyle ? "Chart fill formatting" : "style-name", strict.Message, StringComparison.Ordinal);

        source.Position = 0;
        output.SetLength(0);
        diagnostics.Diagnostics.Clear();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var warnings = diagnostics.Diagnostics;
        Assert.Equal(partialLayout ? 3 : 2, warnings.Count);
        Assert.Equal(strict.Message, warnings[0].Message);
        if (partialLayout)
        {
            Assert.StartsWith("Manual chart plot positioning requires a manual size. Automatic layout is used.",
                warnings[1].Message, StringComparison.Ordinal);
        }
        Assert.Equal("Unbound automatic chart styles are omitted.", warnings[^1].Message);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var nativeLegend = Assert.Single(chart.Descendants(C + "legend"));
        if (sharedSeriesStyle)
        {
            AssertPairedPaint(nativeLegend);
            Assert.All(chart.Descendants(C + "ser"), item => Assert.Null(item.Element(C + "spPr")?.Element(A + "solidFill")));
        }
        else
        {
            Assert.Null(nativeLegend.Element(C + "spPr"));
            Assert.Equal(partialLayout ? 0 : 1, chart.Descendants(C + "manualLayout").Count());
        }
        AssertScatterBindings(chart);
    }

    private static void AssertPairedPaint(XElement legend)
    {
        var paint = Assert.IsType<XElement>(legend.Element(C + "spPr"));
        Assert.Equal("EDC14A", (string?)paint.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        var outline = Assert.IsType<XElement>(paint.Element(A + "ln"));
        Assert.Equal("6C21AA", (string?)outline.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("19080", (string?)outline.Attribute("w"));
    }

    private static void AssertScatterBindings(XDocument chart)
    {
        var series = Assert.Single(chart.Descendants(C + "scatterChart")).Elements(C + "ser").ToArray();
        Assert.Equal(4, series.Length);
        Assert.Equal(new[] { "$A$2:$A$4", "$A$2:$A$4", "$D$2:$D$3", "$A$2:$A$4" }, ReadRole("xVal"));
        Assert.Equal(new[] { "$B$2:$B$4", "$C$2:$C$4", "$E$2:$E$3", "$F$2:$F$3" }, ReadRole("yVal"));
        Assert.Equal(new[] { "$B$1", "$C$1", "$E$1", "$F$1" }, ReadRole("tx"));

        IEnumerable<string> ReadRole(string role) => series.Select(item =>
        {
            var formula = Assert.Single(Assert.IsType<XElement>(item.Element(C + role)).Descendants(C + "f")).Value;
            Assert.StartsWith("'XY data'!", formula, StringComparison.Ordinal);
            return formula["'XY data'!".Length..];
        });
    }

    private static Task<MemoryStream> WithLegendPaintAsync(Action<XDocument, XElement, XElement> change) =>
        SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, Part);
            var legend = Assert.Single(chart.Descendants(OdfChart + "legend"));
            var properties = SpreadsheetChartTests.StyleProperties(chart, legend, "LegendPaint");
            properties.ReplaceWith(new XElement(Style + "graphic-properties", new XAttribute(Draw + "fill", "solid"),
                new XAttribute(Draw + "fill-color", "#edc14a"), new XAttribute(Draw + "stroke", "solid"),
                new XAttribute(Svg + "stroke-color", "#6c21aa"), new XAttribute(Svg + "stroke-width", "0.053cm")));
            change(chart, Assert.Single(chart.Descendants(OdfChart + "plot-area")), legend);
            SpreadsheetChartTests.Write(zip, Part, chart);
        }, Source);

    [Theory]
    [InlineData("cubic-spline", "100000000000000000000000", "smoothMarker", "1", "approximates the ODF spline")]
    [InlineData("b-spline", "20", "smoothMarker", "1", "approximates the ODF spline")]
    [InlineData("step-center-y", "1", "lineMarker", "0", "Stepped chart interpolation")]
    public async Task CurveFallbackKeepsSeriesVisibilityAndMarkers(string interpolation, string resolution,
        string scatterMode, string smooth, string diagnostic)
    {
        const string part = "Trial/content.xml";
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var plot = chart.Descendants(OdfChart + "plot-area").Single();
            var properties = SpreadsheetChartTests.StyleProperties(chart, plot, "Connectivity");
            properties.SetAttributeValue(OdfChart + "interpolation", interpolation);
            properties.SetAttributeValue(OdfChart + "spline-resolution", resolution);
            SpreadsheetChartTests.Write(zip, part, chart);
        }, "live-scatter-charts.ods.xml");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var target = new ZipArchive(output, ZipArchiveMode.Read);
        var chartPart = SpreadsheetConversionTests.ReadXml(target, "xl/charts/chart1.xml");
        var plotNode = chartPart.Descendants(C + "scatterChart").Single();
        Assert.Equal(scatterMode, (string?)plotNode.Element(C + "scatterStyle")?.Attribute("val"));
        var series = plotNode.Elements(C + "ser").ToArray();
        Assert.All(series, item => Assert.Equal(smooth, (string?)item.Element(C + "smooth")?.Attribute("val")));
        Assert.NotNull(series[0].Element(C + "spPr")?.Element(A + "ln")?.Element(A + "noFill"));
        Assert.Equal("triangle", (string?)series[0].Element(C + "marker")?.Element(C + "symbol")?.Attribute("val"));
        Assert.Equal("'XY data'!$B$2:$B$4", series[0].Element(C + "yVal")?.Descendants(C + "f").Single().Value);
        Assert.Equal(2, series[3].Elements(C + "dPt").Count());
    }

    [Fact]
    public Task ScatterAxesKeepSeparateNumericBounds() => AssertScatterAxesAsync(" -.5E+1 ", -5, false, false);

    [Fact]
    public Task ScatterUsesLogarithmicScalingForBothNumericAxes() => AssertScatterAxesAsync(".25", 0.25, true, false);

    [Fact]
    public Task ScatterUsesIndependentAxisDirections() => AssertScatterAxesAsync(".25", 0.25, true, true);

    private static async Task AssertScatterAxesAsync(string lowerBound, double expectedLowerBound, bool logarithmic, bool xReversed)
    {
        const string part = "Trial/content.xml";
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            foreach (var (dimension, field, number) in new[] { ("x", "minimum", lowerBound), ("y", "maximum", " +8.25e0 ") })
            {
                var axis = doc.Descendants(OdfChart + "axis").Single(node => (string?)node.Attribute(OdfChart + "dimension") == dimension);
                var properties = SpreadsheetChartTests.StyleProperties(doc, axis, dimension);
                properties.SetAttributeValue(OdfChart + field, number);
                if (logarithmic)
                {
                    properties.SetAttributeValue(OdfChart + "logarithmic", "true");
                    properties.SetAttributeValue(OdfChart + "interval-major", null);
                    properties.SetAttributeValue(OdfChart + "interval-minor-divisor", null);
                }
                if (xReversed && dimension == "x") { properties.SetAttributeValue(OdfChart + "reverse-direction", "1"); }
            }
            SpreadsheetChartTests.Write(zip, part, doc);
        }, "live-scatter-charts.ods.xml");
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var archive = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(archive, "xl/charts/chart1.xml");
        var axes = chart.Descendants(C + "valAx").ToArray();
        Assert.Equal("b", (string?)axes[0].Element(C + "axPos")?.Attribute("val"));
        Assert.Equal(expectedLowerBound, (double?)axes[0].Descendants(C + "min").Single().Attribute("val"));
        Assert.Empty(axes[0].Descendants(C + "max"));
        Assert.Equal("l", (string?)axes[1].Element(C + "axPos")?.Attribute("val"));
        Assert.Equal(8.25, (double?)axes[1].Descendants(C + "max").Single().Attribute("val"));
        Assert.Empty(axes[1].Descendants(C + "min"));
        Assert.All(axes, axis => Assert.Equal(logarithmic ? "10" : null,
            (string?)axis.Descendants(C + "logBase").SingleOrDefault()?.Attribute("val")));
        Assert.Equal([xReversed ? "maxMin" : "minMax", "minMax"],
            axes.Select(axis => (string?)axis.Descendants(C + "orientation").Single().Attribute("val")));
    }

    [Theory]
    [InlineData("domain", "bindings")]
    [InlineData("grid", "layout")]
    [InlineData("stroke", "layout")]
    public Task ScatterCoordinateBindingsAndLayoutAreIndependent(string mutation, string changed) => fixture.WithCopyAsync((path, expected) =>
    {
        const string part = "xl/charts/chart1.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            if (mutation == "domain")
            {
                document.Descendants(C + "xVal").Last().Descendants(C + "f").Single().Value = "'XY data'!$D$2:$D$3";
            }
            else if (mutation == "grid")
            {
                document.Descendants(C + "valAx").Single(axis => (string?)axis.Element(C + "axPos")?.Attribute("val") == "b")
                    .Element(C + "majorGridlines")!.Remove();
            }
            else { document.Descendants(C + "ser").First().Element(C + "spPr")!.Remove(); }
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/selected.xml", "chart", document);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "bindings", "layout", "content" })
        {
            var differences = ContentExpectations.Check(path, expected, intent);
            if (intent == changed) { Assert.NotEmpty(differences); }
            else { Assert.Empty(differences); }
        }
    });

    [Theory]
    [InlineData("formatCode", "0.0")]
    [InlineData("sourceLinked", "1")]
    public Task ChangingAxisCodeOrLinkFailsOnlyChartLayout(string property, string value)
        => AxisStyleMutationFailsOnlyChartLayout(chart => chart.Descendants(C + "numFmt").Single().SetAttributeValue(property, value),
            "The chart axis number format differs.");

    [Theory]
    [InlineData("rot", "-5400000")]
    [InlineData("vert", "vert")]
    public Task ChangingLabelDirectionOrRotationFailsOnlyChartLayout(string property, string value)
        => AxisStyleMutationFailsOnlyChartLayout(chart => chart.Descendants(C + "valAx").Elements(C + "txPr").Elements(A + "bodyPr")
            .Single(body => body.Attribute(property) is not null).SetAttributeValue(property, value),
            "The chart axis label orientation differs.");

    [Theory]
    [InlineData("majorTickMark", "none", "The chart axis marks or intervals differ.")]
    [InlineData("minorUnit", "0.75", "The chart axis marks or intervals differ.")]
    [InlineData("minorGridlines", null, "The chart gridlines differ.")]
    public Task ChangingTicksOrMinorGridFailsOnlyChartLayout(string element, string? value, string difference)
        => AxisStyleMutationFailsOnlyChartLayout(chart =>
        {
            var property = chart.Descendants(C + "valAx").First().Element(C + element)!;
            if (value is null) { property.Remove(); }
            else { property.SetAttributeValue("val", value); }
        }, difference);

    [Theory]
    [InlineData("automatic", ConversionFailure.UnsupportedContent, "requires a fixed major interval")]
    [InlineData("logarithmic", ConversionFailure.UnsupportedContent, "require a linear numeric axis")]
    [InlineData("explicit detached", ConversionFailure.UnsupportedContent, "at detached labels")]
    [InlineData("implicit detached", ConversionFailure.UnsupportedContent, "at detached labels")]
    [InlineData("bad divisor", ConversionFailure.InvalidInput, "requires a positive integer")]
    [InlineData("bad interval", ConversionFailure.InvalidInput, "requires an XML double")]
    public async Task TickAxisFallbackFollowsLossPolicy(string change, ConversionFailure kind, string message)
    {
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Trial/content.xml";
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var properties = SpreadsheetChartTests.StyleProperties(doc, doc.Descendants(OdfChart + "axis").First(), "x");
            switch (change)
            {
                case "automatic": properties.SetAttributeValue(OdfChart + "interval-major", null); break;
                case "logarithmic": properties.SetAttributeValue(OdfChart + "logarithmic", "true"); break;
                case "explicit detached":
                case "implicit detached":
                    properties.SetAttributeValue(OdfChart + "axis-label-position", "outside-end");
                    properties.SetAttributeValue(OdfChart + "axis-position", "0");
                    if (change == "explicit detached") { properties.SetAttributeValue(OdfChart + "tick-mark-position", "at-labels"); }
                    break;
                case "bad divisor": properties.SetAttributeValue(OdfChart + "interval-minor-divisor", "0"); break;
                case "bad interval": properties.SetAttributeValue(OdfChart + "interval-major", "3,5"); break;
            }
            SpreadsheetChartTests.Write(zip, part, doc);
        }, "live-scatter-charts.ods.xml");

        foreach (var handling in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            source.Position = 0;
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            Task Convert() => SpreadsheetConverter.ConvertAsync(source, output, new(handling), budget, sink, CancellationToken.None);
            if (handling == UnsupportedContentHandling.Strict || kind == ConversionFailure.InvalidInput)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(Convert);
                Assert.Equal(kind, error.Failure);
                Assert.Contains(message, error.Diagnostic.Message, StringComparison.Ordinal);
            }
            else
            {
                await Convert();
                Assert.Contains(message, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
                using var native = new ZipArchive(output, ZipArchiveMode.Read);
                var chart = SpreadsheetConversionTests.ReadXml(native, "xl/charts/chart1.xml");
                var x = chart.Descendants(C + "valAx").First();
                Assert.Equal("out", (string?)x.Element(C + "majorTickMark")?.Attribute("val"));
                Assert.Equal("cross", (string?)x.Element(C + "minorTickMark")?.Attribute("val"));
                var detached = change is "explicit detached" or "implicit detached";
                Assert.Equal(detached ? "high" : "nextTo", (string?)x.Element(C + "tickLblPos")?.Attribute("val"));
                Assert.Equal(detached ? 3.5 : (double?)null, (double?)x.Element(C + "majorUnit")?.Attribute("val"));
                Assert.Equal(detached ? 0.5 : (double?)null, (double?)x.Element(C + "minorUnit")?.Attribute("val"));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    private Task AxisStyleMutationFailsOnlyChartLayout(Action<XDocument> change, string difference)
        => NativeDocumentMutation.CheckSpreadsheetChartMutation(fixture, "xl/charts/chart1.xml", change, "layout", difference);

    [Theory]
    [InlineData("-50grad", "ltr", false, 2700000, "horz")]
    [InlineData("360deg", null, true, 0, null)]
    [InlineData("1.5707963267948966rad", null, true, -5400000, null)]
    public async Task TickLabelRotationUsesSignedUnitsAndSurvivesVisibility(string angle, string? direction, bool visible,
        int nativeAngle, string? nativeDirection)
    {
        using var source = await ChangeLabelTextAsync(angle, direction, visible);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        using var target = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(target, "xl/charts/chart1.xml");
        var x = chart.Descendants(C + "valAx").First();
        var body = x.Element(C + "txPr")?.Element(A + "bodyPr");
        Assert.Equal(nativeAngle, (int?)body?.Attribute("rot"));
        Assert.Equal(nativeDirection, (string?)body?.Attribute("vert"));
        Assert.Equal(visible ? "nextTo" : "none", (string?)x.Element(C + "tickLblPos")?.Attribute("val"));
        Assert.Equal("wordArtVert", (string?)chart.Descendants(C + "valAx").Last().Element(C + "txPr")?.Element(A + "bodyPr")?.Attribute("vert"));
    }

    [Theory]
    [InlineData("120", null, ConversionFailure.UnsupportedContent, "beyond 90 degrees", null)]
    [InlineData("12.5", "ttb", ConversionFailure.UnsupportedContent, "Stacking is preserved", "wordArtVert")]
    [InlineData("bad", null, ConversionFailure.InvalidInput, "finite ODF angle", null)]
    [InlineData("10", "rtl", ConversionFailure.InvalidInput, "ltr or ttb", null)]
    public async Task UnsupportedLabelOrientationsNeverLookLikeSuccessfulStrictConversion(string angle, string? direction,
        ConversionFailure kind, string message, string? fallback)
    {
        using var source = await ChangeLabelTextAsync(angle, direction, true);
        foreach (var handling in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            source.Position = 0;
            using var output = new MemoryStream();
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            Task Convert() => SpreadsheetConverter.ConvertAsync(source, output, new(handling), budget, sink, CancellationToken.None);
            if (handling == UnsupportedContentHandling.Strict || kind == ConversionFailure.InvalidInput)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(Convert);
                Assert.Equal(kind, error.Failure);
                Assert.Contains(message, error.Diagnostic.Message, StringComparison.Ordinal);
            }
            else
            {
                await Convert();
                Assert.Contains(message, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
                using var target = new ZipArchive(output, ZipArchiveMode.Read);
                var x = SpreadsheetConversionTests.ReadXml(target, "xl/charts/chart1.xml").Descendants(C + "valAx").First();
                var body = x.Element(C + "txPr")?.Element(A + "bodyPr");
                Assert.Null(body?.Attribute("rot"));
                Assert.Equal(fallback, (string?)body?.Attribute("vert"));
                Assert.Equal("nextTo", (string?)x.Element(C + "tickLblPos")?.Attribute("val"));
            }
            Assert.Equal(0, budget.Current);
        }
    }

    private static Task<MemoryStream> ChangeLabelTextAsync(string rotation, string? direction, bool visible) =>
        SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "Trial/content.xml";
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var properties = SpreadsheetChartTests.StyleProperties(doc, doc.Descendants(OdfChart + "axis").First(), "x");
            properties.SetAttributeValue(Style + "rotation-angle", rotation);
            properties.SetAttributeValue(Style + "direction", direction);
            properties.SetAttributeValue(OdfChart + "display-label", visible ? "true" : "false");
            SpreadsheetChartTests.Write(zip, part, doc);
        }, "live-scatter-charts.ods.xml");

    [Theory]
    [InlineData("true", "TrialSeconds", "alternate fixed number format", null)]
    [InlineData(null, "TrialSeconds", "alternate fixed number format", null)]
    [InlineData("false", "OutsideChart", "chart-local automatic number style", "General")]
    public async Task UnrepresentableAxisFormatsRequireDiagnosedLoss(string? linked, string name, string message, string? fallback)
    {
        const string part = "Trial/content.xml";
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var x = doc.Descendants(OdfChart + "axis").Single(axis => (string?)axis.Attribute(OdfChart + "dimension") == "x");
            var properties = SpreadsheetChartTests.StyleProperties(doc, x, "x");
            Assert.IsType<XElement>(properties.Parent).SetAttributeValue(Style + "data-style-name", name);
            properties.SetAttributeValue(OdfChart + "link-data-style-to-source", linked);
            SpreadsheetChartTests.Write(zip, part, doc);
        }, "live-scatter-charts.ods.xml");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);

        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(message, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        output.Position = 0;
        using var target = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(target, "xl/charts/chart1.xml");
        var element = chart.Descendants(C + "valAx")
            .Single(axis => (string?)axis.Element(C + "axPos")?.Attribute("val") == "b").Element(C + "numFmt");
        Assert.Equal(fallback, (string?)element?.Attribute("formatCode"));
        Assert.Equal(fallback is null ? null : "0", (string?)element?.Attribute("sourceLinked"));
    }

    [Theory]
    [InlineData("missing-first", ConversionFailure.UnsupportedContent)]
    [InlineData("non-vector-override", ConversionFailure.UnsupportedContent)]
    [InlineData("duplicates", ConversionFailure.InvalidInput)]
    [InlineData("missing-sheet", ConversionFailure.InvalidInput)]
    [InlineData("text-axis", ConversionFailure.UnsupportedContent)]
    public async Task ScatterCannotUseUnmappedCoordinates(string problem, ConversionFailure expected)
    {
        const string part = "Trial/content.xml";
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var domains = chart.Descendants(OdfChart + "domain").ToArray();
            switch (problem)
            {
                case "missing-first": domains[0].Remove(); break;
                case "non-vector-override": domains[1].SetAttributeValue(Table + "cell-range-address", "'XY data'.D2:E3"); break;
                case "duplicates": domains[0].AddAfterSelf(new XElement(domains[0])); break;
                case "missing-sheet": domains[0].SetAttributeValue(Table + "cell-range-address", "'Missing data'.A2:A4"); break;
                case "text-axis": chart.Descendants(OdfChart + "axis").First().SetAttributeValue(OdfChart + "axis-type", "text"); break;
            }
            SpreadsheetChartTests.Write(zip, part, chart);
        }, "live-scatter-charts.ods.xml");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(expected, failure.Failure);
        Assert.Equal(0, budget.Current);
        if (expected != ConversionFailure.UnsupportedContent) { return; }

        source.Position = 0;
        output.SetLength(0);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.NotEmpty(diagnostics.Diagnostics);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Null(zip.GetEntry("xl/charts/chart1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
    }
}

public sealed class SpreadsheetDoughnutChartFixture() : SemanticFeatureFixture("live-doughnut-charts.ods.xml",
    "features/live-doughnut-charts-expectations.json", ["content", "bindings", "layout"]) { }

public sealed class SpreadsheetDoughnutChartTests(SpreadsheetDoughnutChartFixture fixture) : IClassFixture<SpreadsheetDoughnutChartFixture>
{
    private const string Source = "live-doughnut-charts.ods.xml";
    private const string Regional = "RegionalRings/content.xml";
    private const string Forecast = "ForecastRing/content.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    [Fact]
    public async Task CircularDirectionRequiresLossPermission()
    {
        using var input = await WithRingDirectionAsync("y", "false");
        await AssertCircularAxisLossAsync(input, "Counterclockwise circular slices");
    }

    [Theory]
    [InlineData("false")]
    [InlineData(null)]
    public async Task ForwardRingOrderKeepsTheFirstSeriesInside(string? direction)
    {
        using var input = await WithRingDirectionAsync("x", direction);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Equal(["'Ring data'!$B$2:$B$5", "'Ring data'!$C$2:$C$5"], chart.Descendants(C + "val").Descendants(C + "f").Select(f => f.Value));
        Assert.Equal(["'Ring data'!$B$1", "'Ring data'!$C$1"], chart.Descendants(C + "tx").Descendants(C + "f").Select(f => f.Value));
    }

    [Theory]
    [InlineData("display-label", "false", "axis label visibility")]
    [InlineData("minimum", "0", "numeric axis style")]
    [InlineData("axis-position", "0", "Cartesian axis style")]
    public async Task CircularDirectionStylesDiagnoseUnmappedProperties(string property, string value, string message)
    {
        using var input = await WithRegionalChartAsync(doc => RegionalPlotProperties(doc)
            .SetAttributeValue(OdfChart + property, value));
        await AssertCircularAxisLossAsync(input, message);
    }

    [Theory]
    [InlineData("90deg", 0)]
    [InlineData("70grad", 27)]
    [InlineData("1.5707963267948966rad", 0)]
    [InlineData("-450deg", 180)]
    [InlineData("8e2grad", 90)]
    [InlineData("1e20", 170)]
    public async Task WholeDegreeOffsetsPreserveTheNativeSliceAngle(string angle, int expectedAngle)
    {
        using var input = await WithRingAngleAsync(angle);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        Assert.Equal(expectedAngle, SliceAngle(output));
    }

    [Theory]
    [InlineData("12.5deg", 78)]
    [InlineData("90.5deg", 0)]
    [InlineData("90.00000000000001", 0)]
    public async Task FractionalOffsetsRequireLossPermissionToRound(string angle, int expectedAngle)
    {
        using var input = await WithRingAngleAsync(angle);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Regional, warning.Part);
        Assert.Contains("rounding to the nearest whole degree", warning.Message, StringComparison.Ordinal);
        Assert.Equal(expectedAngle, SliceAngle(output));
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("45 deg")]
    [InlineData("-INF")]
    public async Task MalformedAnglesFail(string angle)
    {
        using var input = await WithRingAngleAsync(angle);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task APlotOffsetUsedOnlyByTheAxesRequiresLossPermission()
    {
        using var input = await WithRegionalChartAsync(doc => doc.Descendants(OdfChart + "plot-area").Single()
            .SetAttributeValue(OdfChart + "style-name", null));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    private static Task<MemoryStream> WithRingAngleAsync(string angle)
        => WithRegionalChartAsync(doc => RegionalPlotProperties(doc)
            .SetAttributeValue(OdfChart + "angle-offset", angle));

    private static XElement RegionalPlotProperties(XDocument chart) => chart.Descendants(Style + "style")
        .Single(style => (string?)style.Attribute(Style + "name") == "RingLayout").Elements(Style + "chart-properties").Single();

    private static int SliceAngle(MemoryStream output)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        return (int?)chart.Descendants(C + "firstSliceAng").Single().Attribute("val") ?? throw new InvalidDataException();
    }

    private static Task<MemoryStream> WithRingDirectionAsync(string dimension, string? direction)
        => WithRegionalChartAsync(doc =>
        {
            var axis = doc.Descendants(OdfChart + "axis").Single(node => (string?)node.Attribute(OdfChart + "dimension") == dimension);
            const string name = "TestDirection";
            axis.SetAttributeValue(OdfChart + "style-name", direction is null ? null : name);
            if (direction is null) { return; }
            var styles = RegionalPlotProperties(doc).Parent?.Parent ?? throw new InvalidDataException();
            styles.Add(new XElement(Style + "style", new XAttribute(Style + "name", name), new XAttribute(Style + "family", "chart"),
                new XElement(Style + "chart-properties", new XAttribute(OdfChart + "reverse-direction", direction))));
        });

    private static Task<MemoryStream> WithRegionalChartAsync(Action<XDocument> change)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, Regional);
            change(doc);
            SpreadsheetChartTests.Write(zip, Regional, doc);
        }, Source);

    private async Task AssertCircularAxisLossAsync(MemoryStream input, string message)
    {
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Regional, warning.Part);
        Assert.Contains(message, warning.Message, StringComparison.Ordinal);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("chart:ring")]
    [InlineData("circular:circle")]
    public async Task EquivalentRingSeriesKeepTheSameNativeChart(string? seriesClass)
    {
        using var source = await WithRegionalSeriesAsync(seriesClass, null);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
    }

    [Theory]
    [InlineData("chart:line", null)]
    [InlineData("other:circle", null)]
    [InlineData("chart:circle", "alternate")]
    public async Task UnmappedSeriesStillRequireLossPermission(string seriesClass, string? axis)
    {
        using var source = await WithRegionalSeriesAsync(seriesClass, axis);
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(diagnostics.Diagnostics, item => item.Part == Regional
            && item.Message.Contains("Mixed series and explicit alternate axes", StringComparison.Ordinal));
        Assert.Equal(0, budget.Current);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var values = Assert.Single(chart.Descendants(C + "val").Elements(C + "numRef").Elements(C + "f"));
        Assert.Equal("'Ring data'!$C$2:$C$5", values.Value);
        Assert.Equal("70", (string?)chart.Descendants(C + "holeSize").Single().Attribute("val"));
        Assert.Null(zip.GetEntry("xl/charts/chart2.xml"));
    }

    private static Task<MemoryStream> WithRegionalSeriesAsync(string? seriesClass, string? axis)
        => WithRegionalChartAsync(chart =>
        {
            var root = chart.Root ?? throw new InvalidDataException();
            root.SetAttributeValue(XNamespace.Xmlns + "circular", OdfChart.NamespaceName);
            root.SetAttributeValue(XNamespace.Xmlns + "other", "urn:fixture:other-chart");
            var first = chart.Descendants(OdfChart + "series").First();
            first.SetAttributeValue(OdfChart + "class", seriesClass);
            first.SetAttributeValue(OdfChart + "attached-axis", axis);
        });

    [Theory]
    [InlineData(false, "bindings")]
    [InlineData(true, "layout")]
    public Task RingBindingsAndHoleSizeAreIndependent(bool resizeHole, string changed) => fixture.WithCopyAsync((path, expected) =>
    {
        var part = resizeHole ? "xl/charts/chart2.xml" : "xl/charts/chart1.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            if (resizeHole) { document.Descendants(C + "holeSize").Single().SetAttributeValue("val", "30"); }
            else
            {
                var values = document.Descendants(C + "val").Select(series => series.Descendants(C + "f").Single()).ToArray();
                (values[0].Value, values[1].Value) = (values[1].Value, values[0].Value);
            }
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/selected.xml", "chart", document);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "bindings", "layout", "content" })
        {
            var differences = ContentExpectations.Check(path, expected, intent);
            if (intent == changed) { Assert.NotEmpty(differences); }
            else { Assert.Empty(differences); }
        }
    });

    [Theory]
    [InlineData("8%", ConversionFailure.UnsupportedContent)]
    [InlineData("70.00000000000000000000000000001%", ConversionFailure.UnsupportedContent)]
    [InlineData("1e2%", ConversionFailure.InvalidInput)]
    public async Task DoughnutHoleSizesRequireAQualifiedPercentage(string size, ConversionFailure expectedFailure)
    {
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, Forecast);
            chart.Descendants().Attributes(OdfChart + "hole-size").Single().Value = size;
            SpreadsheetChartTests.Write(zip, Forecast, chart);
        }, Source);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, output, budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(expectedFailure, failure.Failure);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        output.SetLength(0);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var conversion = SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        if (expectedFailure == ConversionFailure.InvalidInput)
        { Assert.Equal(expectedFailure, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
        else
        {
            await conversion;
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart2.xml");
            Assert.Equal("50", (string?)chart.Descendants(C + "holeSize").Single().Attribute("val"));
            Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        }
        Assert.Equal(Forecast, Assert.Single(sink.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task TenUnstyledRingsRequirePermissionForTheNativeMinimumHole()
    {
        const string part = Regional;
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var plot = chart.Descendants(OdfChart + "plot-area").Single();
            var first = plot.Elements(OdfChart + "series").First();
            for (var i = 0; i < 8; i++) { plot.Add(new XElement(first)); }
            SpreadsheetChartTests.Write(zip, part, chart);
        }, Source);
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(source, output, budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);

        source.Position = 0;
        output.SetLength(0);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(part, Assert.Single(sink.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Equal(10, target.Descendants(C + "ser").Count());
        Assert.Equal("10", (string?)target.Descendants(C + "holeSize").Single().Attribute("val"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticPlotStyleAdmissionAndCancellationRefundScratch(bool cancellation)
    {
        var prepared = await FeatureFixtureSource.CreateAsync(Source);
        await ConversionAdmissionAssertions.SweepAsync(prepared.Input, SpreadsheetConversionTests.Convert, cancellation, 32 * 1024 * 1024);
    }
}

public sealed class SpreadsheetPieChartFixture() : SemanticFeatureFixture("live-pie-charts.ods.xml",
    "features/live-pie-charts-expectations.json", ["content", "bindings", "layout", "metadata"]) { }

public sealed class SpreadsheetPieChartTests(SpreadsheetPieChartFixture fixture) : IClassFixture<SpreadsheetPieChartFixture>
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace OdfMeta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private const string Regional = "RegionalPie/content.xml";
    private const string PieMetadata = "RegionalPie/meta.xml";

    [Theory]
    [InlineData("categories", "bindings")]
    [InlineData("angle", "layout")]
    [InlineData("color", "layout")]
    [InlineData("point-index", "layout")]
    [InlineData("point-opacity", "layout")]
    [InlineData("series-offset", "layout")]
    [InlineData("point-offset", "layout")]
    [InlineData("series-paint", "layout")]
    [InlineData("label-caption", "layout")]
    [InlineData("label-index", "layout")]
    [InlineData("label-separator", "layout")]
    [InlineData("label-number-format", "layout")]
    [InlineData("label-source-link", "layout")]
    [InlineData("label-text", "layout")]
    public Task PieCategoriesAndSliceLayoutAreIndependent(string mutation, string changed) => fixture.WithCopyAsync((path, expected) =>
    {
        const string part = "xl/charts/chart1.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            if (mutation == "categories")
            {
                document.Descendants(C + "cat").Single().Descendants(C + "f").Single().Value = "'Pie data'!$A$2:$A$4";
            }
            else if (mutation is "angle" or "color")
            {
                var property = mutation == "angle" ? "firstSliceAng" : "varyColors";
                document.Descendants(C + property).Single().SetAttributeValue("val", mutation == "angle" ? "45" : "0");
            }
            else if (mutation == "series-offset")
            {
                document.Descendants(C + "ser").Single().Element(C + "explosion")?.SetAttributeValue("val", "25");
            }
            else if (mutation == "point-offset")
            {
                document.Descendants(C + "dPt").Last().Element(C + "explosion")?.Remove();
            }
            else if (mutation == "series-paint")
            {
                document.Descendants(C + "ser").Single().Element(C + "spPr")?.Element(A + "ln")?.SetAttributeValue("w", "36000");
            }
            else if (mutation.StartsWith("label-", StringComparison.Ordinal))
            {
                var index = mutation == "label-text" ? "0" : "1";
                var caption = document.Descendants(C + "dLbl").Single(point => (string?)point.Element(C + "idx")?.Attribute("val") == index);
                if (mutation == "label-caption") { caption.Element(C + "showPercent")!.SetAttributeValue("val", "0"); }
                else if (mutation == "label-index") { caption.Element(C + "idx")!.SetAttributeValue("val", "4"); }
                else if (mutation == "label-separator") { caption.Element(C + "separator")!.Value = ", "; }
                else if (mutation == "label-text") { caption.Descendants(A + "t").Single().Value = "Forecast revised"; }
                else
                {
                    var format = Assert.IsType<XElement>(caption.Element(C + "numFmt"));
                    if (mutation == "label-number-format") { format.SetAttributeValue("formatCode", "0%"); }
                    else { format.SetAttributeValue("sourceLinked", "1"); }
                }
            }
            else
            {
                var point = document.Descendants(C + "dPt").First(node => node.Element(C + "spPr")?.Element(A + "solidFill") is not null);
                if (mutation == "point-index") { point.Element(C + "idx")?.SetAttributeValue("val", "4"); }
                else { point.Descendants(A + "alpha").First().SetAttributeValue("val", "54000"); }
            }
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/selected.xml", "chart", document);
        }
        Assert.Empty(TargetValidation.Validate(path));
        foreach (var intent in new[] { "bindings", "layout", "content", "metadata" })
        {
            var differences = ContentExpectations.Check(path, expected, intent);
            if (intent == changed && mutation.StartsWith("label-", StringComparison.Ordinal))
            { Assert.Equal("The chart data labels differ.", Assert.Single(differences)); }
            else if (intent == changed) { Assert.NotEmpty(differences); }
            else { Assert.Empty(differences); }
        }
    });

    [Theory]
    [InlineData("-0.12", "+1.8e-1", true)]
    [InlineData("-1.01", "0.18", false)]
    [InlineData("-0.12", null, false)]
    public async Task ManualPointLabelsPreserveSignedOffsetsOrDiagnoseLoss(string x, string? y, bool supported)
    {
        using var source = await WithRegionalPieAsync(chart =>
        {
            XNamespace extension = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
            var point = chart.Descendants(OdfChart + "data-point").First();
            point.SetAttributeValue(extension + "custom-label-pos-x", x);
            point.SetAttributeValue(extension + "custom-label-pos-y", y);
        });
        if (!supported)
        {
            await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
            source.Position = 0;
        }
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        var policy = supported ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
        await SpreadsheetConverter.ConvertAsync(source, output, new(policy), budget, diagnostics, CancellationToken.None);
        if (supported) { Assert.Empty(diagnostics.Diagnostics); }
        else { Assert.Contains("requires both coordinates", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal); }
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var label = chart.Descendants(C + "dLbl").Single(point => (string?)point.Element(C + "idx")?.Attribute("val") == "0");
        Assert.Equal("Forecast  revised", label.Descendants(A + "t").Single().Value);
        var layout = label.Element(C + "layout")?.Element(C + "manualLayout");
        if (supported)
        {
            Assert.Equal("factor", (string?)layout?.Element(C + "xMode")?.Attribute("val"));
            Assert.Equal("factor", (string?)layout?.Element(C + "yMode")?.Attribute("val"));
            Assert.Equal("-0.12", (string?)layout?.Element(C + "x")?.Attribute("val"));
            Assert.Equal("0.18", (string?)layout?.Element(C + "y")?.Attribute("val"));
        }
        else { Assert.Null(layout); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CombinedLabelFormatsRequireLossPermissionAndKeepBothNumbers(bool pointOverride)
    {
        using var source = await WithRegionalPieAsync(chart =>
        {
            var series = StyleNamed(chart, "SeriesDefaults");
            var properties = series.Elements(Style + "chart-properties").Single();
            properties.SetAttributeValue(OdfChart + "link-data-style-to-source", "false");
            if (!pointOverride)
            {
                series.SetAttributeValue(Style + "percentage-data-style-name", "SlicePercentage");
                return;
            }
            XNamespace number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
            series.AddBeforeSelf(new XElement(number + "number-style", new XAttribute(Style + "name", "Values"),
                new XElement(number + "number", new XAttribute(number + "decimal-places", "1"))));
            series.SetAttributeValue(Style + "data-style-name", "Values");
            properties.SetAttributeValue(OdfChart + "data-label-number", "value");
            StyleNamed(chart, "Highlighted").Elements(Style + "chart-properties").Single()
                .SetAttributeValue(OdfChart + "data-label-number", "value-and-percentage");
        });
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("both value and percentage", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var labels = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml").Descendants(C + "dLbls").Single();
        var formattedPoints = labels.Elements(C + "dLbl").Where(point => point.Element(C + "numFmt") is not null).ToArray();
        Assert.Equal(2, formattedPoints.Length);
        if (pointOverride)
        {
            Assert.Equal("0.0", (string?)labels.Element(C + "numFmt")?.Attribute("formatCode"));
            Assert.All(formattedPoints, point =>
            {
                AssertBothNumbers(point);
                Assert.Equal("General", (string?)point.Element(C + "numFmt")?.Attribute("formatCode"));
                Assert.Equal("1", (string?)point.Element(C + "numFmt")?.Attribute("sourceLinked"));
            });
        }
        else
        {
            AssertBothNumbers(labels);
            Assert.Null(labels.Element(C + "numFmt"));
            Assert.All(formattedPoints, point => Assert.Equal("0.00%", (string?)point.Element(C + "numFmt")?.Attribute("formatCode")));
        }

        static void AssertBothNumbers(XElement label)
        {
            Assert.Equal("1", (string?)label.Element(C + "showVal")?.Attribute("val"));
            Assert.Equal("1", (string?)label.Element(C + "showPercent")?.Attribute("val"));
        }
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("27.0")]
    public async Task MalformedSliceOffsetsFail(string value)
    {
        using var source = await WithRegionalPieAsync(chart => SetHighlightedOffset(chart, value));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task TheLargestQualifiedSliceOffsetPreservesItsIntegerValue()
    {
        using var source = await WithRegionalPieAsync(chart => SetHighlightedOffset(chart, "+00100"));
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Equal(["100", "100", "0"], target.Descendants(C + "dPt").Elements(C + "explosion").Select(element => (string?)element.Attribute("val")));
    }

    [Fact]
    public async Task OversizedPointOffsetFallsBackToTheSeriesOffsetAndKeepsPaint()
    {
        using var source = await WithRegionalPieAsync(chart => SetHighlightedOffset(chart, "101"));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Regional, warning.Part);
        Assert.Contains("outside the qualified 0–100% range", warning.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var series = Assert.Single(target.Descendants(C + "ser"));
        Assert.Equal("18", (string?)series.Element(C + "explosion")?.Attribute("val"));
        Assert.Collection(series.Elements(C + "dPt"), point => Assert.Null(point.Element(C + "explosion")), Highlighted, Highlighted,
            point => Assert.Equal("0", (string?)point.Element(C + "explosion")?.Attribute("val")));

        static void Highlighted(XElement point)
        {
            Assert.Null(point.Element(C + "explosion"));
            Assert.Equal("BA256E", (string?)point.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        }
    }

    [Fact]
    public async Task ZeroPointRepetitionIsInvalid()
    {
        using var source = await WithRegionalPieAsync(chart => chart.Descendants(OdfChart + "data-point").First()
            .SetAttributeValue(OdfChart + "repeated", "0"));
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task PaintBeyondTheValueRangeRequiresLossPermission()
    {
        using var source = await WithRegionalPieAsync(chart =>
        {
            var dataPoints = chart.Descendants(OdfChart + "data-point").ToArray();
            dataPoints[1].SetAttributeValue(OdfChart + "repeated", int.MaxValue);
            dataPoints[2].Remove();
            StyleNamed(chart, "Clear").Remove();
        });
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Regional, warning.Part);
        Assert.Contains("outside the worksheet value range", warning.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var series = Assert.Single(target.Descendants(C + "ser"));
        Assert.Equal("'Pie data'!$B$2:$B$5", series.Element(C + "val")?.Element(C + "numRef")?.Element(C + "f")?.Value);
        var points = series.Elements(C + "dPt").ToArray();
        Assert.Equal(["0", "1", "2", "3"], points.Select(point => (string?)point.Element(C + "idx")?.Attribute("val")));
        var shape = Assert.IsType<XElement>(points[1].Element(C + "spPr"));
        Assert.Equal("26485F", (string?)shape.Element(A + "ln")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
        Assert.Equal("BA256E", (string?)shape.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val"));
    }

    [Fact]
    public async Task NoFillCoversUnstyledPointsAfterTheLastOverride()
    {
        using var source = await WithRegionalPieAsync(chart =>
        {
            chart.Descendants(OdfChart + "data-point").Last().Remove();
            StyleNamed(chart, "Clear").Remove();
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var last = chart.Descendants(C + "dPt").Last();
        Assert.Equal("3", (string?)last.Element(C + "idx")?.Attribute("val"));
        Assert.NotNull(last.Element(C + "spPr")?.Element(A + "noFill"));
        Assert.Null(last.Element(C + "explosion"));
    }

    [Theory]
    [InlineData("fill")]
    [InlineData("stroke")]
    public async Task DormantPointOverridesRequireLossPermission(string paint)
    {
        using var source = await WithRegionalPieAsync(chart =>
        {
            XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
            var point = StyleNamed(chart, "Highlighted").Elements(Style + "graphic-properties").Single();
            point.SetAttributeValue(draw + paint, null);
            if (paint != "stroke") { return; }
            XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
            var series = StyleNamed(chart, "SeriesDefaults").Elements(Style + "graphic-properties").Single();
            series.SetAttributeValue(draw + "stroke", "none");
            series.SetAttributeValue(svg + "stroke-color", null);
            series.SetAttributeValue(svg + "stroke-opacity", null);
        });
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(Regional, warning.Part);
        Assert.Contains("inheriting no " + paint, warning.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);

        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var styled = target.Descendants(C + "dPt").ElementAt(1);
        Assert.Equal("27", (string?)styled.Element(C + "explosion")?.Attribute("val"));
        var area = Assert.IsType<XElement>(styled.Element(C + "spPr"));
        var outline = Assert.IsType<XElement>(area.Element(A + "ln"));
        Assert.NotNull((paint == "fill" ? area : outline).Element(A + "noFill"));
        Assert.NotNull((paint == "fill" ? outline : area).Element(A + "solidFill"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpacityWithoutRgbUsesEachPointsThemeColor(bool secondCycle)
    {
        using var source = await WithRegionalPieAsync(chart =>
        {
            XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
            chart.Descendants().Attributes(draw + "fill-color").Single().Remove();
            if (!secondCycle) { return; }
            chart.Descendants(OdfChart + "series").Single().SetAttributeValue(OdfChart + "values-cell-range-address", "'Pie data'.B2:B9");
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            chart.Descendants(OdfChart + "categories").Single().SetAttributeValue(table + "cell-range-address", "'Pie data'.A2:A9");
            chart.Descendants(OdfChart + "data-point").ElementAt(1).SetAttributeValue(OdfChart + "repeated", 6);
        });
        using var output = await SpreadsheetFormulaTests.Convert(source);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var target = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var colors = target.Descendants(C + "dPt").Elements(C + "spPr").Elements(A + "solidFill").Elements(A + "schemeClr").ToArray();
        Assert.All(colors, color => Assert.Equal("45000", (string?)color.Element(A + "alpha")?.Attribute("val")));
        Assert.Equal(secondCycle ? ["accent2", "accent3", "accent4", "accent5", "accent6", "accent1"] : new[] { "accent2", "accent3" },
            colors.Select(color => (string?)color.Attribute("val")));
        Assert.Equal(secondCycle ? "76667" : null, (string?)colors[0].Element(A + "shade")?.Attribute("val"));
        Assert.Equal(secondCycle ? "76667" : null, (string?)colors[^1].Element(A + "tint")?.Attribute("val"));
    }

    private static Task<MemoryStream> WithRegionalPieAsync(Action<XDocument> change) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        var chart = SpreadsheetConversionTests.ReadXml(zip, Regional);
        change(chart);
        SpreadsheetChartTests.Write(zip, Regional, chart);
    }, "live-pie-charts.ods.xml");

    private static void SetHighlightedOffset(XDocument chart, string value) => StyleNamed(chart, "Highlighted")
        .Elements(Style + "chart-properties").Single()
        .SetAttributeValue(OdfChart + "pie-offset", value);

    private static XElement StyleNamed(XDocument chart, string name)
        => chart.Descendants(Style + "style").Single(style => (string?)style.Attribute(Style + "name") == name);

    [Fact]
    public Task ApplicationMetadataIsIndependentOfTheLiveChart() => fixture.WithCopyAsync((path, expected) =>
    {
        const string app = "docProps/app.xml";
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, app);
            var root = Assert.IsType<XElement>(document.Root);
            root.Elements().Single(property => property.Name.LocalName == "Application").Value = "Different producer";
            SpreadsheetChartTests.Write(zip, app, document);
        }
        Assert.Empty(TargetValidation.Validate(path));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "metadata"));
        foreach (var intent in new[] { "content", "layout", "bindings" })
        { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    [Theory]
    [InlineData("different-generator", PieMetadata, ConversionFailure.UnsupportedContent)]
    [InlineData("missing-workbook-generator", PieMetadata, ConversionFailure.UnsupportedContent)]
    [InlineData("chart-title", PieMetadata, ConversionFailure.UnsupportedContent)]
    [InlineData("generator-child", PieMetadata, ConversionFailure.InvalidInput)]
    [InlineData("wrong-media", PieMetadata, ConversionFailure.InvalidInput)]
    [InlineData("style-definition", "RegionalPie/styles.xml", ConversionFailure.UnsupportedContent)]
    [InlineData("unrelated-styles", "Unrelated/styles.xml", ConversionFailure.UnsupportedContent)]
    public async Task EmbeddedChartCompanionsRequireEquivalentContent(string mutation, string part, ConversionFailure expectedFailure)
    {
        const string sourceFile = "live-pie-charts.ods.xml";
        const string manifestPart = "META-INF/manifest.xml";
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var edited = mutation switch
            {
                "missing-workbook-generator" => "meta.xml",
                "wrong-media" or "unrelated-styles" => manifestPart,
                _ => part
            };
            var document = SpreadsheetConversionTests.ReadXml(zip, edited);
            var root = Assert.IsType<XElement>(document.Root);
            switch (mutation)
            {
                case "different-generator":
                    document.Descendants(OdfMeta + "generator").Single().Value += " ";
                    break;
                case "missing-workbook-generator":
                    document.Descendants(OdfMeta + "generator").Remove();
                    break;
                case "chart-title":
                    document.Descendants(OdfMeta + "generator").Single().AddAfterSelf(
                        new XElement(XName.Get("title", "http://purl.org/dc/elements/1.1/"), "Authored title"));
                    break;
                case "generator-child":
                    document.Descendants(OdfMeta + "generator").Single().Add(new XElement(OdfMeta + "generator"));
                    break;
                case "style-definition":
                    XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
                    root.Elements().Single().Add(new XElement(style + "style",
                        new XAttribute(style + "name", "Authored style"), new XAttribute(style + "family", "chart")));
                    break;
                default:
                    XNamespace manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
                    if (mutation == "wrong-media")
                    {
                        root.Elements().Single(entry => (string?)entry.Attribute(manifest + "full-path") == part)
                            .SetAttributeValue(manifest + "media-type", "image/png");
                    }
                    else
                    {
                        root.Add(new XElement(manifest + "file-entry",
                            new XAttribute(manifest + "full-path", part), new XAttribute(manifest + "media-type", "text/xml")));
                        SpreadsheetChartTests.Write(zip, part, SpreadsheetConversionTests.ReadXml(zip, "RegionalPie/styles.xml"));
                    }
                    break;
            }
            SpreadsheetChartTests.Write(zip, edited, document);
        }, sourceFile);

        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, output, budget, strict, CancellationToken.None));
        Assert.Equal(expectedFailure, failure.Failure);
        Assert.Equal(part, Assert.Single(strict.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
        Assert.Equal(0, output.Length);

        source.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        var conversion = SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, lossy, CancellationToken.None);
        if (expectedFailure == ConversionFailure.InvalidInput)
        {
            Assert.Equal(expectedFailure, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure);
        }
        else
        {
            await conversion;
            using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
            Assert.NotNull(zip.GetEntry("xl/charts/chart2.xml"));
            Assert.Equal(mutation != "missing-workbook-generator", zip.GetEntry("docProps/app.xml") is not null);
        }
        Assert.Equal(part, Assert.Single(lossy.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task PieSeriesAndValueAxisLossesAreDiagnosed(bool multipleSeries, int retainedCharts)
    {
        const string part = "RegionalPie/content.xml";
        using var source = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var chart = SpreadsheetConversionTests.ReadXml(zip, part);
            var definition = chart.Descendants(OdfChart + "series").Single();
            if (multipleSeries)
            {
                var second = new XElement(definition);
                second.SetAttributeValue(OdfChart + "values-cell-range-address", "'Pie data'.C2:C5");
                definition.AddAfterSelf(second);
            }
            else
            {
                definition.AddBeforeSelf(new XElement(OdfChart + "axis", new XAttribute(OdfChart + "dimension", "y")));
            }
            SpreadsheetChartTests.Write(zip, part, chart);
        }, "live-pie-charts.ods.xml");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var failure = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        output.SetLength(0);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        var warning = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, warning.Code);
        Assert.Contains(multipleSeries ? "requires one worksheet series" : "value axis", warning.Message);
        Assert.Equal(part, warning.Part);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var charts = zip.Entries.Where(entry => entry.FullName.StartsWith("xl/charts/chart", StringComparison.Ordinal)).ToArray();
        Assert.Equal(retainedCharts, charts.Length);
        var numbered = SpreadsheetConversionTests.ReadXml(zip, charts[^1].FullName);
        Assert.Equal("'Pie data'!$C$2:$C$5", numbered.Descendants(C + "numRef").Single().Element(C + "f")?.Value);
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
    }
}
