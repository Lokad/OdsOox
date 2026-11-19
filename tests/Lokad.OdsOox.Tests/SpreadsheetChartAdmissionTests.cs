using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetChartAdmissionTests
{
    private const string Source = "live-scatter-charts.ods.xml";
    private const string Embedded = "Trial/content.xml";
    private const string Native = "xl/charts/chart1.xml";
    private const long Limit = 32 * 1024 * 1024;
    private static readonly XNamespace Chart = "urn:oasis:names:tc:opendocument:xmlns:chart:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrendlinesRemainAdmittedThroughChartWritesAndCancellation(bool grouped)
    {
        const int extraFits = 2048;
        using var small = await WithTrendlinesAsync(0, grouped);
        using var large = await WithTrendlinesAsync(extraFits, grouped);
        var baseline = await ObserveWriteAsync(small, UnsupportedContentHandling.Strict, cancel: false);
        var expanded = await ObserveWriteAsync(large, UnsupportedContentHandling.Strict, cancel: true);
        Assert.True(expanded.Held - baseline.Held >= extraFits * 128L,
            $"Live chart admission grew from {baseline.Held} to {expanded.Held} bytes with {extraFits} extra trendlines.");
        Assert.Equal(6, TrendlineCount(baseline.Bytes, grouped));
        Assert.Equal(6 + extraFits, TrendlineCount(expanded.Bytes, grouped));
    }

    [Theory]
    [InlineData("range")]
    [InlineData("omitted caption")]
    public async Task ParsingScratchStaysTemporaryThroughTheChartWrite(string feature)
    {
        const int length = 96_000;
        var policy = feature == "range" ? UnsupportedContentHandling.Strict : UnsupportedContentHandling.AllowLossy;
        using var small = await WithScratchAsync(feature, 1);
        using var large = await WithScratchAsync(feature, length);
        var baseline = await ObserveWriteAsync(small, policy, cancel: false);
        var expanded = await ObserveWriteAsync(large, policy, cancel: false);
        Assert.True(expanded.Peak - baseline.Peak >= length);
        Assert.Equal(baseline.Held, expanded.Held);
        Assert.Equal(baseline.Bytes, expanded.Bytes);
    }

    private static Task<MemoryStream> WithTrendlinesAsync(int extras, bool grouped) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        var chart = SpreadsheetConversionTests.ReadXml(zip, Embedded);
        var series = chart.Descendants(Chart + "series").First();
        var fit = series.Elements(Chart + "regression-curve").First();
        for (var i = 0; i < extras; i++) { series.Add(new XElement(fit)); }
        SpreadsheetChartTests.Write(zip, Embedded, chart);
        if (!grouped) { return; }
        const string content = "content.xml";
        var workbook = SpreadsheetConversionTests.ReadXml(zip, content);
        var frame = workbook.Descendants(Draw + "frame").Single();
        var inner = new XElement(Draw + "g", new XAttribute(Draw + "name", "Inner"));
        frame.ReplaceWith(new XElement(Draw + "g", new XAttribute(Draw + "name", "Outer"), inner));
        inner.Add(frame);
        SpreadsheetChartTests.Write(zip, content, workbook);
    }, Source);

    private static Task<MemoryStream> WithScratchAsync(string feature, int length) => SpreadsheetChartTests.AlterAsync(zip =>
    {
        var chart = SpreadsheetConversionTests.ReadXml(zip, Embedded);
        var series = chart.Descendants(Chart + "series").First();
        if (feature == "range")
        {
            var address = Assert.IsType<XAttribute>(series.Attribute(Chart + "values-cell-range-address"));
            address.Value = new string(' ', length) + address.Value;
        }
        else
        {
            series.Add(new XElement(Chart + "data-point", new XAttribute(Chart + "repeated", 3)),
                new XElement(Chart + "data-point", new XElement(Chart + "data-label", new XElement(Text + "p", new string('a', length)))));
        }
        SpreadsheetChartTests.Write(zip, Embedded, chart);
    }, Source);

    private static async Task<(long Held, long Peak, byte[] Bytes)> ObserveWriteAsync(MemoryStream input,
        UnsupportedContentHandling policy, bool cancel)
    {
        using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, Native, PartWritePoint.Header);
        using var budget = new TrackingBudget(Limit);
        using var cancellation = new CancellationTokenSource();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var options = new SpreadsheetConversionOptions(policy);
        var conversion = SpreadsheetConverter.ConvertAsync(input, output, options, budget, sink, cancellation.Token);
        long held;
        long peak;
        try
        {
            var reached = await Task.WhenAny(output.Entered.Task, conversion).WaitAsync(TimeSpan.FromSeconds(30));
            if (reached == conversion)
            {
                await conversion;
                Assert.Fail("Conversion ended before writing the chart ZIP part.");
            }
            held = budget.Current;
            peak = budget.Peak;
            if (cancel)
            {
                cancellation.Cancel();
                Assert.False(conversion.IsCompleted);
                Assert.Equal(held, budget.Current);
            }
        }
        finally { output.Release.TrySetResult(); }

        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
            Assert.Equal(0, budget.Current);
            Assert.False(budget.Disposed);
            input.Position = 0;
            using var replay = new MemoryStream();
            await SpreadsheetConverter.ConvertAsync(input, replay, options, budget, sink, CancellationToken.None);
            Assert.Equal(0, budget.Current);
            return (held, peak, replay.ToArray());
        }
        await conversion;
        Assert.Equal(0, budget.Current);
        return (held, peak, backing.ToArray());
    }

    private static int TrendlineCount(byte[] workbook, bool grouped)
    {
        using var input = new MemoryStream(workbook, writable: false);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        if (grouped)
        {
            var drawing = SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
            Assert.Equal(2, Assert.Single(drawing.Descendants(Drawing + "graphicFrame")).Ancestors(Drawing + "grpSp").Count());
        }
        return SpreadsheetConversionTests.ReadXml(zip, Native).Descendants(C + "trendline").Count();
    }
}
