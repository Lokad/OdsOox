using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetErrorBarFixture() : SemanticFeatureFixture("live-chart-error-bars.ods.xml",
    "features/live-chart-error-bars-expectations.json", ["content", "bindings", "layout"]) { }

public sealed class SpreadsheetErrorBarTests(SpreadsheetErrorBarFixture fixture) : IClassFixture<SpreadsheetErrorBarFixture>
{
    private const string Source = "live-chart-error-bars.ods.xml";
    private const string Embedded = "Response/content.xml";
    private const string Native = "xl/charts/chart1.xml";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";

    [Theory]
    [InlineData("range", "bindings")]
    [InlineData("direction", "layout")]
    [InlineData("paint", "layout")]
    [InlineData("cell", "content")]
    public Task ErrorBarMutationsFailOnlyTheirOwnIntent(string mutation, string failing)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                if (mutation == "cell")
                {
                    const string worksheet = "xl/worksheets/sheet3.xml";
                    var sheet = SpreadsheetConversionTests.ReadXml(zip, worksheet);
                    MutateCell(sheet);
                    SpreadsheetChartTests.Write(zip, worksheet, sheet);
                }
                else
                {
                    var doc = SpreadsheetConversionTests.ReadXml(zip, Native);
                    var bars = FindErrorBar(doc, "x", 0);
                    switch (mutation)
                    {
                        case "range":
                            Assert.IsType<XElement>(bars?.Element(C + "plus")?.Descendants(C + "f").Single()).Value = "'Uncertainty'!$B$2:$B$4";
                            break;
                        case "direction":
                            Assert.IsType<XElement>(bars?.Element(C + "errBarType")).SetAttributeValue("val", "plus");
                            break;
                        case "paint":
                            Assert.IsType<XElement>(bars?.Descendants(A + "alpha").Single()).SetAttributeValue("val", "50000");
                            break;
                    }
                    NativeDocumentMutation.RedirectRelatedPart(zip, "xl/drawings/drawing1.xml", Native, "xl/charts/selected.xml", "chart", doc);
                }
            }
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in new[] { "content", "bindings", "layout" })
            {
                var differences = ContentExpectations.Check(path, expected, intent);
                if (intent == failing) { Assert.Single(differences); }
                else { Assert.Empty(differences); }
            }
        });

    [Theory]
    [InlineData("standard-deviation", "stdDev", "1", "different statistic")]
    [InlineData("standard-error", "stdErr", null, "different statistic")]
    [InlineData("variance", null, null, "Variance and maximum-value margin")]
    [InlineData("error-margin", null, null, "Variance and maximum-value margin")]
    public async Task StatisticalModesRequireLossPermission(string category, string? nativeType, string? value, string reason)
    {
        using var input = await AlterSourceAsync(doc => Properties(doc, "Relative").SetAttributeValue(Chart + "error-category", category));
        var chart = await ReadLossyAsync(input, reason);
        var bar = FindErrorBar(chart, "y", 1);
        Assert.Equal(nativeType, Attribute(bar, "errValType"));
        Assert.Equal(value, Attribute(bar, "val"));
        Assert.NotNull(FindErrorBar(chart, "x", 1));
    }

    [Theory]
    [InlineData("Uncertainty.$A$2:.$A$3")]
    [InlineData("Uncertainty.$A$2 Uncertainty.$A$3:.$A$4")]
    public async Task UnmappedPositiveRangeDoesNotRemoveTheNegativeBar(string range)
    {
        using var input = await AlterSourceAsync(doc => Properties(doc, "XRange").SetAttributeValue(Chart + "error-upper-range", range));
        var chart = await ReadLossyAsync(input, "positive error bar requires a worksheet range");
        var bar = FindErrorBar(chart, "x", 0);
        Assert.Equal("minus", Attribute(bar, "errBarType"));
        Assert.Null(bar?.Element(C + "plus"));
        Assert.Equal("'Uncertainty'!$B$2:$B$4", bar?.Element(C + "minus")?.Descendants(C + "f").Single().Value);
        Assert.Equal("'Uncertainty'!$C$2:$C$4", FindErrorBar(chart, "y", 0)?.Element(C + "minus")?.Descendants(C + "f").Single().Value);
    }

    [Fact]
    public async Task MissingErrorRangeSheetFailsEvenWhenSeriesSheetsExist()
    {
        using var input = await AlterSourceAsync(doc => Properties(doc, "XRange").SetAttributeValue(Chart + "error-upper-range", "Missing.$A$2:.$A$4"));
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData(UnsupportedContentHandling.Strict)]
    [InlineData(UnsupportedContentHandling.AllowLossy)]
    public async Task MissingDimensionIsInvalidUnderBothPolicies(UnsupportedContentHandling policy)
    {
        using var input = await AlterSourceAsync(doc => doc.Descendants(Chart + "error-indicator").First()
            .SetAttributeValue(Chart + "dimension", null));
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains("dimension", Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixedBarsRequireOneMagnitudeAcrossEnabledDirections(bool oneSide)
    {
        using var input = await AlterSourceAsync(doc =>
        {
            var style = Properties(doc, "Fixed");
            style.SetAttributeValue(Chart + "error-upper-limit", "2.25");
            if (oneSide) { style.SetAttributeValue(Chart + "error-lower-indicator", "false"); }
        });
        var chart = oneSide ? await ReadStrictAsync(input) : await ReadLossyAsync(input, "Different positive and negative fixed values");
        var bar = FindErrorBar(chart, "x", 1);
        Assert.Equal(oneSide ? "plus" : null, Attribute(bar, "errBarType"));
        Assert.Equal(oneSide ? "2.25" : null, Attribute(bar, "val"));
    }

    [Theory]
    [InlineData("live-line-charts.ods.xml", "LabeledLine/content.xml", "y", false, "'Trend data'!$B$2:$B$4")]
    [InlineData("live-line-charts.ods.xml", "LabeledLine/content.xml", "x", false, "'Trend data'!$B$2:$B$4")]
    [InlineData("live-column-charts.ods.xml", "Quarterly results/content.xml", "y", false, "'Chart data'!$B$2:$B$4")]
    [InlineData("live-column-charts.ods.xml", "Quarterly results/content.xml", "y", true, "'Chart data'!$B$2:$B$4")]
    public async Task NonScatterPlotsUseOnlyTheQualifiedValueAxis(string source, string part, string axis, bool stacked, string binding)
    {
        using var input = await SpreadsheetChartTests.AlterAsync(zip =>
        {
            var doc = SpreadsheetConversionTests.ReadXml(zip, part);
            var root = Assert.IsType<XElement>(doc.Root);
            var automatic = root.Element(Office + "automatic-styles") ?? new XElement(Office + "automatic-styles");
            if (automatic.Parent is null) { root.AddFirst(automatic); }
            var plot = doc.Descendants(Chart + "plot-area").Single();
            if (stacked)
            {
                automatic.Add(Definition("Grouped", new XAttribute(Chart + "stacked", "true")));
                plot.SetAttributeValue(Chart + "style-name", "Grouped");
            }
            automatic.Add(Definition("ErrorPercentage", new XAttribute(Chart + "error-category", "percentage"),
                new XAttribute(Chart + "error-percentage", "12.5")));
            plot.Elements(Chart + "series").First().Add(new XElement(Chart + "error-indicator",
                new XAttribute(Chart + "dimension", axis), new XAttribute(Chart + "style-name", "ErrorPercentage")));
            SpreadsheetChartTests.Write(zip, part, doc);
        }, source);
        var supported = axis == "y" && !stacked;
        var chart = supported ? await ReadStrictAsync(input) : await ReadLossyAsync(input, "no qualified error-bar mapping");
        Assert.Equal(supported ? "percentage" : null, Attribute(FindErrorBar(chart, axis, 0), "errValType"));
        Assert.Equal(binding, chart.Descendants(C + "ser").First().Element(C + "val")?.Descendants(C + "f").Single().Value);
    }

    private static void MutateCell(XDocument sheet)
    {
        var cell = sheet.Descendants(S + "c").Single(item => (string?)item.Attribute("r") == "A2");
        Assert.IsType<XElement>(cell.Element(S + "v")).Value = "17";
    }

    private static async Task<XDocument> ReadStrictAsync(MemoryStream input)
    {
        using var target = await SpreadsheetFormulaTests.Convert(input);
        return await ReadTarget(target);
    }

    private static async Task<XDocument> ReadLossyAsync(MemoryStream input, string diagnostic)
    {
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var target = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, target, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
        return await ReadTarget(target);
    }

    private static async Task<XDocument> ReadTarget(MemoryStream target)
    {
        await SpreadsheetFormulaTests.Validate(target);
        using var zip = new ZipArchive(target, ZipArchiveMode.Read);
        return SpreadsheetConversionTests.ReadXml(zip, Native);
    }

    private static Task<MemoryStream> AlterSourceAsync(Action<XDocument> edit) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        var doc = SpreadsheetConversionTests.ReadXml(zip, Embedded);
        edit(doc);
        SpreadsheetChartTests.Write(zip, Embedded, doc);
    }, Source);

    private static XElement? FindErrorBar(XDocument doc, string axis, int index) => doc.Descendants(C + "ser").ElementAt(index)
        .Elements(C + "errBars").SingleOrDefault(item => Attribute(item, "errDir") == axis);

    private static string? Attribute(XElement? element, string property) => (string?)element?.Element(C + property)?.Attribute("val");

    private static XElement Properties(XDocument chart, string name)
        => Assert.IsType<XElement>(chart.Descendants(Style + "style").Single(item => (string?)item.Attribute(Style + "name") == name)
            .Element(Style + "chart-properties"));

    private static XElement Definition(string name, params XAttribute[] properties) => new(Style + "style",
        new XAttribute(Style + "name", name), new XAttribute(Style + "family", "chart"),
        new XElement(Style + "chart-properties", properties));
}
