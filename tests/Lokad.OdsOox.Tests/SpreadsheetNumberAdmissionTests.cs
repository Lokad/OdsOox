using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetNumberAdmissionTests
{
    [Theory]
    [InlineData("empty")]
    [InlineData("typed")]
    [InlineData("merge")]
    [InlineData("whitespace")]
    [InlineData("date-style")]
    [InlineData("formula")]
    public async Task SchemaValidSourceVariantsKeepFrozenIntentAndIdenticalConverterBytes(string name)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var source = Path.Combine(Path.GetTempPath(), "OdsOox-conformant-" + Guid.NewGuid().ToString("N") + ".ods");
        try
        {
            FixturePackaging.Create(Path.Combine(root, "features", "conformant", name + ".ods.xml"), source);
            using var valid = File.OpenRead(source);
            using var legacy = File.OpenRead(Path.Combine(root, "input", name + ".ods"));
            using var a = new MemoryStream();
            using var b = new MemoryStream();
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            await SpreadsheetConversionTests.Convert(valid, a, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            await SpreadsheetConversionTests.Convert(legacy, b, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(b.ToArray(), a.ToArray());
            Assert.Equal(0, budget.Current);
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NumericConversionsUseTheSameBytesWithAsyncOnlyAndUnboundedHosts(bool unbounded)
    {
        using var original = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Async"><table:table-row><table:table-cell office:value-type="date" office:date-value="2024-02-29T12:00:00.1234567"/>
            <table:table-cell office:value-type="currency" office:value="42.125" office:currency="CAD"/>
            <table:table-cell office:value-type="time" office:time-value="PT36H"/></table:table-row></table:table>
            """);
        var bytes = original.ToArray();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var expected = new MemoryStream();
        await SpreadsheetConversionTests.Convert(new MemoryStream(bytes), expected, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        using var input = new AsyncOnlyStream(new MemoryStream(bytes), true);
        using var actual = new MemoryStream();
        using var forward = new AsyncOnlyStream(actual, false);
        using var example = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        await SpreadsheetConversionTests.Convert(input, forward, unbounded ? example : budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(expected.ToArray(), actual.ToArray());
        Assert.Equal(0, budget.Current);
        Assert.Equal(0, example.LiveBytes);
        Assert.False(input.Disposed);
        Assert.False(forward.Disposed);
    }

    [Theory]
    [InlineData(251, false)]
    [InlineData(1, true)]
    public async Task TargetNumberFormatBoundsAreDistinctFromMemoryRefusal(int count, bool longLiteral)
    {
        var definitions = string.Concat(Enumerable.Range(0, count).Select(i => "<number:number-style style:name=\"N" + i
            + "\"><number:number number:decimal-places=\"2\"/><number:text>" + (longLiteral ? new string('x', 255) : "unit" + i)
            + "</number:text></number:number-style><style:style style:name=\"S" + i + "\" style:family=\"table-cell\" style:data-style-name=\"N" + i + "\"/>"));
        var cells = string.Concat(Enumerable.Range(0, count).Select(i => "<table:table-cell table:style-name=\"S" + i + "\" office:value-type=\"float\" office:value=\"42\"/>"));
        using var input = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + definitions + "</office:automatic-styles>",
            "<table:table table:name=\"Bounds\"><table:table-row>" + cells + "</table:table-row></table:table>");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NumberTablesAndExactScalarRecordsReleaseEveryAdmissionOnFailureOrCancellation(bool cancel)
    {
        var numberStyles = string.Concat(Enumerable.Range(0, 40).Select(index =>
            "<number:number-style style:name=\"N" + index + "\"><number:number number:decimal-places=\"2\"/><number:text>unit" + index + "</number:text></number:number-style>"
            + "<style:style style:name=\"S" + index + "\" style:family=\"table-cell\" style:data-style-name=\"N" + index + "\"/>"));
        var cells = string.Concat(Enumerable.Range(0, 40).Select(index => "<table:table-cell table:style-name=\"S" + index
            + "\" office:value-type=\"currency\" office:value=\"1234.567890123456\" office:currency=\"CAD\"/>"));
        cells += "<table:table-cell office:value-type=\"date\" office:date-value=\"2024-02-29T12:00:00.1234567\"/><table:table-cell office:value-type=\"time\" office:time-value=\"PT1.125S\"/><table:table-cell office:value-type=\"percentage\" office:value=\"0.125\"/>";
        using var input = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + numberStyles + "</office:automatic-styles>",
            "<table:table table:name=\"Admissions\"><table:table-row table:number-rows-repeated=\"2\">" + cells + "</table:table-row></table:table>");
        using var baseline = new TrackingBudget(16 * 1024 * 1024);
        using var expected = new MemoryStream();
        await SpreadsheetConversionTests.Convert(input, expected, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.True(baseline.Admissions > 25);
        for (var request = 1; request <= baseline.Admissions; request++)
        {
            input.Position = 0;
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            using var cancellation = new CancellationTokenSource();
            if (cancel) { budget.BeforeAdmission = () => { if (budget.Admissions == request) { cancellation.Cancel(); } }; }
            else { budget.RefuseAt = request; }
            using var partial = new MemoryStream();
            var task = SpreadsheetConversionTests.Convert(input, partial, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
            if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task); }
            else { Assert.Equal(ConversionFailure.ResourceLimit, (await Assert.ThrowsAsync<ConversionException>(() => task)).Failure); }
            Assert.Equal(0, budget.Current);
            budget.BeforeAdmission = null;
            budget.RefuseAt = int.MaxValue;
            input.Position = 0;
            using var actual = new MemoryStream();
            await SpreadsheetConversionTests.Convert(input, actual, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("<style:style style:name=\"S\" style:family=\"table-cell\" style:data-style-name=\"Missing\"/>")]
    [InlineData("<number:number-style style:name=\"N\"/><number:date-style style:name=\"N\"/>")]
    public async Task MissingAndDuplicateNumberReferencesRemainInvalidInBothPolicies(string styles)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + styles + "</office:automatic-styles>",
                "<table:table table:name=\"Invalid\"><table:table-row><table:table-cell table:style-name=\"S\"/></table:table-row></table:table>");
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, new MemoryStream(), new(policy), budget,
                new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
            Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("<number:fraction number:min-numerator-digits=\"1\" number:min-denominator-digits=\"1\"/>")]
    [InlineData("<number:number number:decimal-places=\"2\" number:display-factor=\"2\"/>")]
    [InlineData("<number:scientific-number number:decimal-places=\"2\" number:exponent-interval=\"3\"/>")]
    [InlineData("<number:number number:decimal-places=\"2\"/><style:map style:condition=\"value()&gt;0\" style:apply-style-name=\"Other\"/>")]
    public async Task UnmappedFormatsFailStrictlyAndKeepTheirCacheWithExplicitLossWarnings(string fields)
    {
        var styles = "<office:automatic-styles><number:number-style style:name=\"N\">" + fields
            + "</number:number-style><style:style style:name=\"S\" style:family=\"table-cell\" style:data-style-name=\"N\"/></office:automatic-styles>";
        const string table = "<table:table table:name=\"Loss\"><table:table-row><table:table-cell table:style-name=\"S\" office:value-type=\"float\" office:value=\"42.125\"/></table:table-row></table:table>";
        using var input = SpreadsheetStyleTests.Package("", styles, table);
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        input.Position = 0;
        using var output = new MemoryStream();
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics);
        Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal("42.125", Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(ns + "v")).Value);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task SupplementaryGridHasIndependentIntentAndDetectsCurrencyUnitLoss()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures", "features");
        var inputPath = Path.Combine(Path.GetTempPath(), "OdsOox-format-grid-" + Guid.NewGuid().ToString("N") + ".ods");
        var target = inputPath + ".xlsx";
        try
        {
            FixturePackaging.Create(Path.Combine(root, "number-formats.ods.xml"), inputPath);
            using var input = File.OpenRead(inputPath);
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            using (var output = File.Create(target))
            {
                await SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            }
            Assert.Equal(0, budget.Current);
            Assert.Empty(TargetValidation.Validate(target));
            Assert.Empty(ContentExpectations.Check(target, Path.Combine(root, "expectations.json"), "number-formats"));
            using (var zip = ZipFile.Open(target, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("xl/worksheets/sheet1.xml") ?? throw new InvalidDataException();
                XDocument document;
                using (var read = entry.Open()) { document = XDocument.Load(read); }
                XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
                document.Descendants().Single(e => e.Attribute(office + "currency") is not null).SetAttributeValue(office + "currency", "USD");
                entry.Delete();
                using var write = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
                document.Save(write);
            }
            Assert.Empty(TargetValidation.Validate(target));
            Assert.Equal(new[] { "D2: source currency differs." }, ContentExpectations.Check(target, Path.Combine(root, "expectations.json"), "number-formats"));
        }
        finally { File.Delete(inputPath); File.Delete(target); }
    }
}
