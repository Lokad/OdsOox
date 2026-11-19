using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetBarPlotFixture() : SemanticFeatureFixture(SpreadsheetBarPlotTests.Source,
    "features/live-bar-plots-expectations.json", ["content", "bindings", "layout"]) { }

public sealed class SpreadsheetBarPlotTests(SpreadsheetBarPlotFixture fixture) : IClassFixture<SpreadsheetBarPlotFixture>
{
    internal const string Source = "live-bar-plots.ods.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace OdfChart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";

    [Theory]
    [InlineData("barDir", "val", "col")]
    [InlineData("grouping", "val", "stacked")]
    [InlineData("overlap", "val", "0")]
    [InlineData("numFmt", "formatCode", "0.0")]
    [InlineData("axPos", "val", "r")]
    [InlineData("srgbClr", "val", "FF0000")]
    [InlineData("alpha", "val", "30000")]
    [InlineData("gapWidth", "val", "100")]
    [InlineData("tickLblPos", "val", "nextTo")]
    public Task ChangedBarPresentationFailsOnlyChartLayout(string element, string attribute, string value)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "xl/charts/chart3.xml";
                var chart = SpreadsheetConversionTests.ReadXml(zip, part);
                chart.Descendants().First(node => node.Name.LocalName == element).SetAttributeValue(attribute, value);
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/changed.xml", "chart", chart);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.Empty(ContentExpectations.Check(path, expected, "bindings"));
            Assert.Equal(element switch
            {
                "numFmt" => "The chart axis number format differs.",
                "srgbClr" or "alpha" => "The chart series paint differs.",
                _ => "The chart plot layout differs."
            }, Assert.Single(ContentExpectations.Check(path, expected, "layout")));
        });

    [Theory]
    [InlineData("data-label-number", "value-and-percentage", "percentages")]
    [InlineData("label-position", "top-right", "position")]
    public async Task UnqualifiedLabelSettingsRequireLossPermission(string attribute, string value, string diagnostic)
    {
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "content.xml";
            var source = SpreadsheetConversionTests.ReadXml(zip, part);
            var plotStyle = source.Descendants(Style + "style").First(node => (string?)node.Attribute(Style + "name") == "Plot");
            plotStyle.Element(Style + "chart-properties")!.SetAttributeValue(OdfChart + attribute, value);
            SpreadsheetChartTests.Write(zip, part, source);
        }, Source);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);

        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("data-label " + diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var package = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(package, "xl/charts/chart1.xml");
        var labels = chart.Descendants(C + "dLbls").First();
        Assert.Equal("1", (string?)labels.Element(C + "showVal")?.Attribute("val"));
        Assert.Equal("1", (string?)labels.Element(C + "showCatName")?.Attribute("val"));
        Assert.Equal("0", (string?)labels.Element(C + "showPercent")?.Attribute("val"));
        Assert.Equal(attribute == "label-position" ? null : "outEnd", (string?)labels.Element(C + "dLblPos")?.Attribute("val"));
    }

    [Theory]
    [InlineData("gradient", "Non-solid chart fills")]
    [InlineData("none", "cannot retain its fill color or opacity")]
    public async Task FillFallbackKeepsTheSeriesOutlineAndValues(string fill, string message)
    {
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "content.xml";
            var source = SpreadsheetConversionTests.ReadXml(zip, part);
            var style = source.Descendants(Style + "style").Single(node => (string?)node.Attribute(Style + "name") == "Painted");
            style.Element(Style + "graphic-properties")!.SetAttributeValue(Draw + "fill", fill);
            SpreadsheetChartTests.Write(zip, part, source);
        }, Source);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);

        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var package = new ZipArchive(output, ZipArchiveMode.Read);
        var series = SpreadsheetConversionTests.ReadXml(package, "xl/charts/chart1.xml").Descendants(C + "ser").First();
        Assert.Equal("'Chart data'!$B$2:$B$4", series.Element(C + "val")?.Descendants(C + "f").Single().Value);
        var paint = series.Element(C + "spPr");
        var outline = paint?.Element(A + "ln");
        Assert.Equal("14400", (string?)outline?.Attribute("w"));
        Assert.Equal("222233", (string?)outline?.Descendants(A + "srgbClr").Single().Attribute("val"));
        if (fill == "none") { Assert.NotNull(paint?.Element(A + "noFill")); }
        else
        {
            var color = paint?.Element(A + "solidFill")?.Element(A + "srgbClr");
            Assert.Equal("B24390", (string?)color?.Attribute("val"));
            Assert.Equal("60000", (string?)color?.Element(A + "alpha")?.Attribute("val"));
        }
    }

    [Theory]
    [InlineData("min", "-8")]
    [InlineData("max", null)]
    public Task ChangingLiveAxisBoundsFailsOnlyLayout(string endpoint, string? replacement)
        => ChangeLiveAxisLayoutAsync("xl/charts/chart1.xml", "valAx", endpoint, replacement, "The chart axis bounds differ.");

    [Theory]
    [InlineData("2")]
    [InlineData(null)]
    public Task ChangingLiveLogarithmicScaleFailsOnlyLayout(string? replacement)
        => ChangeLiveAxisLayoutAsync("xl/charts/chart2.xml", "valAx", "logBase", replacement, "The chart logarithmic scale differs.");

    [Theory]
    [InlineData("xl/charts/chart1.xml", "catAx")]
    [InlineData("xl/charts/chart2.xml", "valAx")]
    public Task ChangingLiveAxisDirectionFailsOnlyLayout(string part, string axis)
        => ChangeLiveAxisLayoutAsync(part, axis, "orientation", "minMax", "The chart axis direction differs.");

    [Theory]
    [InlineData("xl/charts/chart1.xml", "catAx", "crossesAt", "1")]
    [InlineData("xl/charts/chart3.xml", "valAx", "crosses", "max")]
    public Task ChangingLiveCrossingFailsOnlyLayout(string part, string axis, string field, string replacement)
        => ChangeLiveAxisLayoutAsync(part, axis, field, replacement, "The chart axis crossing differs.");

    [Theory]
    [InlineData("xl/charts/chart1.xml", "catAx", "nextTo")]
    [InlineData("xl/charts/chart3.xml", "valAx", "low")]
    public Task MovingVisibleTickLabelsFailsOnlyLayout(string part, string axis, string replacement)
        => ChangeLiveAxisLayoutAsync(part, axis, "tickLblPos", replacement, "The chart axis label position differs.");

    private Task ChangeLiveAxisLayoutAsync(string part, string axis, string property, string? replacement, string expectedMessage)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var chart = SpreadsheetConversionTests.ReadXml(zip, part);
                var value = chart.Descendants(C + axis).Single().Descendants(C + property).Single();
                if (replacement is null) { value.Remove(); }
                else { value.SetAttributeValue("val", replacement); }
                NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", part, "xl/charts/scaled.xml", "chart", chart);
            }
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.Check(path, expected, "content"));
            Assert.Empty(ContentExpectations.Check(path, expected, "bindings"));
            Assert.Equal(expectedMessage, Assert.Single(ContentExpectations.Check(path, expected, "layout")));
        });

    [Theory]
    [InlineData("NaN", "30.25", null, 30.25, "minimum")]
    [InlineData("-7.5", "1e500", -7.5, null, "maximum")]
    [InlineData("30.25", "30.25", null, null, "below its maximum")]
    [InlineData("40", "30.25", null, null, "below its maximum")]
    public Task LossyBoundsFallbackKeepsUsableEndpoints(string min, string max, double? expectedMin, double? expectedMax, string message)
        => AssertLossyBoundsAsync(min, max, expectedMin, expectedMax, message, false);

    [Theory]
    [InlineData("-0.5", "200", null, 200d, "minimum must be positive")]
    [InlineData("0.5", "0", 0.5, null, "maximum must be positive")]
    [InlineData("100", "10", null, null, "below its maximum")]
    public Task LossyBoundsFallbackKeepsTheLogarithmicScale(string min, string max, double? expectedMin, double? expectedMax, string message)
        => AssertLossyBoundsAsync(min, max, expectedMin, expectedMax, message, true);

    private static async Task AssertLossyBoundsAsync(string min, string max, double? expectedMin, double? expectedMax, string message, bool logarithmic)
    {
        using var input = await AlterAxisAsync((_, style) =>
        {
            style.SetAttributeValue(OdfChart + "minimum", min);
            style.SetAttributeValue(OdfChart + "maximum", max);
            if (logarithmic) { style.SetAttributeValue(OdfChart + "logarithmic", "1"); }
        });
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(message, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Equal(expectedMin, (double?)chart.Descendants(C + "min").SingleOrDefault()?.Attribute("val"));
        Assert.Equal(expectedMax, (double?)chart.Descendants(C + "max").SingleOrDefault()?.Attribute("val"));
        Assert.Equal(logarithmic ? "10" : null, (string?)chart.Descendants(C + "logBase").SingleOrDefault()?.Attribute("val"));
        Assert.Equal("240", (string?)chart.Descendants(C + "gapWidth").Single().Attribute("val"));
    }

    [Fact]
    public Task BoundsOnACategoryStyleRequireLossPermission() => AssertCategoryPropertyLossAsync("minimum", "-5");

    [Fact]
    public Task LogarithmicCategoryStyleRequiresLossPermission() => AssertCategoryPropertyLossAsync("logarithmic", "true");

    [Fact]
    public Task CategoryAxisFormatLinkRequiresLossPermission() => AssertCategoryPropertyLossAsync("link-data-style-to-source", "true");

    private async Task AssertCategoryPropertyLossAsync(string name, string value)
    {
        using var input = await AlterAxisAsync((doc, _) => doc.Descendants(Style + "style")
            .Single(node => (string?)node.Attribute(Style + "name") == "Category")
            .Element(Style + "chart-properties")?.SetAttributeValue(OdfChart + name, value));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("numeric axis", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task ExplicitLinearScaleUsesTheDefaultNativeLayout()
    {
        using var input = await AlterAxisAsync((_, style) => style.SetAttributeValue(OdfChart + "logarithmic", "0"));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
    }

    [Fact]
    public async Task ExplicitForwardDirectionUsesTheDefaultNativeLayout()
    {
        using var input = await AlterAxisAsync((_, style) => style.SetAttributeValue(OdfChart + "reverse-direction", "0"));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        Assert.Equal(fixture.CopyOutput(), output.ToArray());
    }

    [Theory]
    [InlineData("0", "crossesAt", "0")]
    [InlineData("1.5", "crossesAt", "1.5")]
    [InlineData("4.5", "crossesAt", "4.5")]
    [InlineData("end", "crosses", "max")]
    [InlineData(" +25e-1 ", "crossesAt", "2.5")]
    public async Task CrossingsStayOnTheirOwnAxis(string source, string field, string value)
    {
        using var input = await AlterAxisAsync((_, style) => style.SetAttributeValue(OdfChart + "axis-position", source));
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        var valueAxis = chart.Descendants(C + "valAx").Single();
        Assert.Equal(value, (string?)valueAxis.Element(C + field)?.Attribute("val"));
        Assert.Null(valueAxis.Element(C + (field == "crossesAt" ? "crosses" : "crossesAt")));
        Assert.Equal("-2.5", (string?)chart.Descendants(C + "catAx").Single().Element(C + "crossesAt")?.Attribute("val"));
    }

    [Theory]
    [InlineData(" near-axis ", "nextTo")]
    [InlineData("outside-start", "low")]
    [InlineData("outside-end", "high")]
    public async Task TickLabelsUseTheAuthoredPositionOnAReversedCrossingScale(string source, string native)
    {
        using var input = await AlterAxisAsync((_, style) =>
        {
            style.SetAttributeValue(OdfChart + "display-label", "true");
            style.SetAttributeValue(OdfChart + "axis-label-position", source);
        });
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Equal(new[] { "low", native }, chart.Descendants(C + "tickLblPos").Select(node => (string?)node.Attribute("val")));
    }

    [Theory]
    [InlineData("true", "near-axis-other-side", "no native mapping", "nextTo")]
    [InlineData("false", "outside-start", "hidden tick labels", "none")]
    [InlineData(null, "outside-end", "hidden tick labels", "none")]
    public async Task UnrepresentableTickLabelPositionsRequireDiagnosedLoss(string? show, string position, string reason, string native)
    {
        using var input = await AlterAxisAsync((_, style) =>
        {
            style.SetAttributeValue(OdfChart + "display-label", show);
            style.SetAttributeValue(OdfChart + "axis-label-position", position);
        });
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);

        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains(reason, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Equal(new[] { "low", native }, chart.Descendants(C + "tickLblPos").Select(node => (string?)node.Attribute("val")));
    }

    [Theory]
    [InlineData("false", "percentage", "0.0%")]
    [InlineData("false", "number", "0.0")]
    [InlineData("false", null, "General")]
    [InlineData("true", null, null)]
    public async Task PercentageStacksHonorTheValueAxisFormatPolicy(string linked, string? kind, string? code)
    {
        XNamespace number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "content.xml";
            var source = SpreadsheetConversionTests.ReadXml(zip, part);
            var styles = source.Descendants().Where(item => item.Name.LocalName == "automatic-styles").Last();
            var axis = styles.Elements(Style + "style").Single(item => (string?)item.Attribute(Style + "name") == "Plot");
            axis.Element(Style + "chart-properties")?.SetAttributeValue(OdfChart + "link-data-style-to-source", linked);
            if (kind is not null)
            {
                axis.SetAttributeValue(Style + "data-style-name", "TickFormat");
                styles.AddFirst(new XElement(number + (kind + "-style"), new XAttribute(Style + "name", "TickFormat"),
                    new XElement(number + "number", new XAttribute(number + "decimal-places", "1")),
                    kind == "percentage" ? new XElement(number + "text", "%") : null));
            }
            SpreadsheetChartTests.Write(zip, part, source);
        }, Source);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        await SpreadsheetFormulaTests.Validate(output);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart3.xml");
        var format = chart.Descendants(C + "valAx").Single().Element(C + "numFmt");
        Assert.Equal(code, (string?)format?.Attribute("formatCode"));
        Assert.Equal(code is null ? null : "0", (string?)format?.Attribute("sourceLinked"));
    }

    [Theory]
    [InlineData("vertical")]
    [InlineData("stacked")]
    [InlineData("percentage")]
    public async Task MalformedPlotBooleansFailUnderBothPolicies(string name)
    {
        using var source = await AlterPlotAsync((_, properties) => properties.SetAttributeValue(OdfChart + name, "yes"));
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            source.Position = 0;
            using var output = new MemoryStream();
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(
                source, output, new(policy), budget, diagnostics, CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Contains(name, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("unbound", "Unbound", "col")]
    [InlineData("missing", "no qualified local automatic style", "col")]
    [InlineData("hole-size", "hole size", "bar")]
    [InlineData("three-dimensional", "three-dimensional", "bar")]
    [InlineData("reverse-direction", "Cartesian axis style", "bar")]
    [InlineData("axis-position", "Cartesian axis style", "bar")]
    [InlineData("axis-label-position", "Cartesian axis style", "bar")]
    public async Task UnrepresentablePlotPropertiesRequireDiagnosedLoss(string condition, string diagnostic, string orientation)
    {
        using var source = await AlterPlotAsync((plot, properties) =>
        {
            if (condition == "unbound") { plot.Attribute(OdfChart + "style-name")?.Remove(); }
            else if (condition == "missing")
            {
                plot.SetAttributeValue(OdfChart + "style-name", "Absent");
                properties.Parent?.Remove();
            }
            else
            {
                properties.SetAttributeValue(OdfChart + condition, condition switch
                {
                    "hole-size" => "50%",
                    "axis-position" => "start",
                    "axis-label-position" => "outside-start",
                    _ => "true"
                });
            }
        });
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var failed = new MemoryStream();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(
            source, failed, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);

        source.Position = 0;
        using var output = new MemoryStream();
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Contains(diagnostic, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal(orientation, (string?)SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml")
            .Descendants(C + "barDir").Single().Attribute("val"));
    }

    private static Task<MemoryStream> AlterPlotAsync(Action<XElement, XElement> change)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "content.xml";
            var content = SpreadsheetConversionTests.ReadXml(zip, part);
            change(content.Descendants(OdfChart + "plot-area").First(), content.Descendants(Style + "chart-properties").First());
            SpreadsheetChartTests.Write(zip, part, content);
        }, Source);

    [Theory]
    [InlineData("gap-width", "3.5", ConversionFailure.InvalidInput)]
    [InlineData("overlap", "+", ConversionFailure.InvalidInput)]
    [InlineData("display-label", "yes", ConversionFailure.InvalidInput)]
    [InlineData("minimum", "-2,5", ConversionFailure.InvalidInput)]
    [InlineData("maximum", "Infinity", ConversionFailure.InvalidInput)]
    [InlineData("logarithmic", "yes", ConversionFailure.InvalidInput)]
    [InlineData("reverse-direction", "2", ConversionFailure.InvalidInput)]
    [InlineData("axis-position", "middle", ConversionFailure.InvalidInput)]
    [InlineData("axis-position", "INF", ConversionFailure.UnsupportedContent)]
    [InlineData("axis-label-position", "middle", ConversionFailure.InvalidInput)]
    [InlineData("link-data-style-to-source", "yes", ConversionFailure.InvalidInput)]
    [InlineData("gap-width", "-1", ConversionFailure.UnsupportedContent)]
    [InlineData("gap-width", "501", ConversionFailure.UnsupportedContent)]
    [InlineData("overlap", "-101", ConversionFailure.UnsupportedContent)]
    [InlineData("overlap", "99999999999999999999", ConversionFailure.UnsupportedContent)]
    public async Task AxisStyleValidationPreservesTheOtherSetting(string name, string value, ConversionFailure expected)
    {
        using var input = await AlterAxisAsync((_, valueStyle) => valueStyle.SetAttributeValue(OdfChart + name, value));
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0;
            using var output = new MemoryStream();
            var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
            Task Convert() => SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, diagnostics, CancellationToken.None);
            if (policy == UnsupportedContentHandling.Strict || expected == ConversionFailure.InvalidInput)
            {
                var exception = await Assert.ThrowsAsync<ConversionException>(Convert);
                Assert.Equal(expected, exception.Failure);
            }
            else
            {
                await Convert();
                output.Position = 0;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
                Assert.Equal(name == "gap-width" ? "100" : "240", (string?)chart.Descendants(C + "gapWidth").Single().Attribute("val"));
                Assert.Equal(name == "overlap" ? null : "-30", (string?)chart.Descendants(C + "overlap").SingleOrDefault()?.Attribute("val"));
            }
            Assert.Equal(0, budget.Current);
            Assert.Contains(name, Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task NativeIntegerBoundsRetainSignedOdfLexicalValues()
    {
        using var input = await AlterAxisAsync((_, valueStyle) =>
        {
            valueStyle.SetAttributeValue(OdfChart + "gap-width", " +00500 ");
            valueStyle.SetAttributeValue(OdfChart + "overlap", "-0100");
        });
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Equal("500", (string?)chart.Descendants(C + "gapWidth").Single().Attribute("val"));
        Assert.Equal("-100", (string?)chart.Descendants(C + "overlap").Single().Attribute("val"));
    }

    [Theory]
    [InlineData("live-line-charts.ods.xml", "LabeledLine/content.xml")]
    [InlineData("live-scatter-charts.ods.xml", "Trial/content.xml")]
    public async Task AxisLabelVisibilityAlsoAppliesToLineAndScatter(string fixtureSource, string part)
    {
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            var axis = document.Descendants(OdfChart + "axis").Single(node => (string?)node.Attribute(OdfChart + "dimension") == "y");
            SpreadsheetChartTests.StyleProperties(document, axis, "HiddenTicks").SetAttributeValue(OdfChart + "display-label", "false");
            SpreadsheetChartTests.Write(zip, part, document);
        }, fixtureSource);
        using var output = await SpreadsheetFormulaTests.Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(zip, "xl/charts/chart1.xml");
        Assert.Equal(["nextTo", "none"], chart.Descendants(C + "tickLblPos").Select(node => (string?)node.Attribute("val")));
    }

    [Fact]
    public async Task SpacingOnTheCategoryAxisCannotChangeTheBarLayout()
    {
        using var input = await AlterAxisAsync((sheet, valueStyle) =>
        {
            valueStyle.Attributes(OdfChart + "minimum").Remove();
            valueStyle.Attributes(OdfChart + "maximum").Remove();
            var axes = sheet.Descendants(OdfChart + "axis").Take(2).ToArray();
            axes[0].SetAttributeValue(OdfChart + "style-name", "Value");
            axes[1].Attribute(OdfChart + "style-name")?.Remove();
            sheet.Descendants(Style + "style").Single(node => (string?)node.Attribute(Style + "name") == "Category").Remove();
        });
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, diagnostics, CancellationToken.None);
        Assert.Contains("value-axis", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        output.Position = 0;
        using var native = new ZipArchive(output, ZipArchiveMode.Read, true);
        var chart = SpreadsheetConversionTests.ReadXml(native, "xl/charts/chart1.xml");
        Assert.Equal("100", (string?)chart.Descendants(C + "gapWidth").Single().Attribute("val"));
        Assert.Empty(chart.Descendants(C + "overlap"));
    }

    private static Task<MemoryStream> AlterAxisAsync(Action<XDocument, XElement> change)
        => SpreadsheetChartTests.AlterAsync(zip =>
        {
            const string part = "content.xml";
            var content = SpreadsheetConversionTests.ReadXml(zip, part);
            var style = content.Descendants(Style + "style").Single(node => (string?)node.Attribute(Style + "name") == "Value");
            change(content, style.Elements(Style + "chart-properties").Single());
            SpreadsheetChartTests.Write(zip, part, content);
        }, Source);
}
