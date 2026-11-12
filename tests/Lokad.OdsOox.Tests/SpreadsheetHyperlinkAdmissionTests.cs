using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetHyperlinkAdmissionTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";

    [Fact]
    public async Task EquivalentAnchorsUseLiveScratchInsteadOfAccumulatingProcessedTargetBytes()
    {
        var href = "https://example.invalid/" + new string('a', 600);
        var anchor = "<text:a xlink:href=\"" + href + "\">x</text:a>";
        var outputs = new List<byte[]>();
        var peaks = new List<long>();
        foreach (var contents in new[] { "<text:a xlink:href=\"" + href + "\">" + new string('x', 1000) + "</text:a>", string.Concat(Enumerable.Repeat(anchor, 1000)) })
        {
            using var input = SpreadsheetHyperlinkTests.Package("<table:table-cell office:value-type=\"string\"><text:p>" + contents + "</text:p></table:table-cell>");
            using var output = new MemoryStream();
            using var budget = new Lokad.OdsOox.Examples.ExampleMemoryScope();
            await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            outputs.Add(output.ToArray()); peaks.Add(budget.PeakBytes);
            Assert.Equal(0, budget.LiveBytes);
        }
        Assert.Equal(outputs[0], outputs[1]);
        Assert.True(peaks[1] <= peaks[0] + 256 * 1024, $"Equivalent-anchor scratch grew with processed targets: {peaks[0]} -> {peaks[1]}.");
    }

    [Fact]
    public async Task NativeObjectLimitIsDistinctFromTheNumberOfLinkedCellsAndMemoryRefusal()
    {
        var rows = string.Concat(Enumerable.Range(0, 5).Select(row => "<table:table-row>" + string.Concat(Enumerable.Repeat(
            "<table:table-cell office:value-type=\"string\"><text:p><text:a xlink:href=\"https://example.invalid/" + row % 2 + "\">x</text:a></text:p></table:table-cell>", 16_000)) + "</table:table-row>"));
        using var input = SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"ManyLinks\">" + rows + "</table:table>");
        using var budget = new TrackingBudget(128 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, new MemoryStream(), budget,
            new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        Assert.Equal(0, budget.Current);
        using var compactInput = SpreadsheetStyleTests.Package("", "", "<table:table table:name=\"Compact\"><table:table-row table:number-rows-repeated=\"65531\">"
            + "<table:table-cell office:value-type=\"string\"><text:p><text:a xlink:href=\"https://example.invalid/\">x</text:a></text:p></table:table-cell></table:table-row></table:table>");
        using var output = new MemoryStream();
        await SpreadsheetConversionTests.Convert(compactInput, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        Assert.Equal("A1:A65531", Assert.Single(SpreadsheetConversionTests.ReadXml(zip, "xl/worksheets/sheet1.xml").Descendants(S + "hyperlink")).Attribute("ref")?.Value);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SheetLinkGrowthAndFinalRelationshipsRefundEveryRefusalOrCancellation(bool cancel)
    {
        var cells = string.Concat(Enumerable.Range(0, 100).Select(i => SpreadsheetHyperlinkTests.Cell("https://example.invalid/" + i + "/" + new string('x', 600), "label" + i, "tooltip" + i).ToString(SaveOptions.DisableFormatting)));
        using var input = SpreadsheetHyperlinkTests.Package(cells);
        var bytes = input.ToArray();
        using var baseline = new TrackingBudget(32 * 1024 * 1024);
        using var expected = new MemoryStream();
        await SpreadsheetConversionTests.Convert(input, expected, baseline, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        for (var request = 1; request <= baseline.Admissions; request++)
        {
            using var budget = new TrackingBudget(32 * 1024 * 1024);
            using var cancellation = new CancellationTokenSource();
            if (cancel) { budget.BeforeAdmission = () => { if (budget.Admissions == request) { cancellation.Cancel(); } }; }
            else { budget.RefuseAt = request; }
            var conversion = SpreadsheetConversionTests.Convert(new MemoryStream(bytes), new MemoryStream(), budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
            if (cancel) { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); }
            else { Assert.Equal(ConversionFailure.ResourceLimit, (await Assert.ThrowsAsync<ConversionException>(() => conversion)).Failure); }
            Assert.Equal(0, budget.Current);
            budget.BeforeAdmission = null; budget.RefuseAt = int.MaxValue;
            using var retry = new MemoryStream();
            await SpreadsheetConversionTests.Convert(new MemoryStream(bytes), retry, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(expected.ToArray(), retry.ToArray());
            Assert.Equal(0, budget.Current);
            Assert.False(budget.Disposed);
        }
    }

    [Fact]
    public async Task RelationshipIoKeepsItsOwnerUntilAnOutstandingBorrowerCompletes()
    {
        using var input = SpreadsheetHyperlinkTests.Package(SpreadsheetHyperlinkTests.Cell("https://example.invalid/", "link", null).ToString());
        var bytes = input.ToArray();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var destination = new MemoryStream();
        using var output = new RelationshipGate(destination);
        using var cancellation = new CancellationTokenSource();
        var conversion = SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var live = budget.Current;
        Assert.True(live > 0);
        cancellation.Cancel();
        Assert.False(conversion.IsCompleted);
        Assert.Equal(live, budget.Current);
        output.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current);
        Assert.False(output.Disposed);
        Assert.False(budget.Disposed);
        using var retry = new MemoryStream();
        await SpreadsheetConversionTests.Convert(new MemoryStream(bytes), retry, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task AsyncOnlyAndUnboundedHostsKeepTheSameExternalRelationshipBytes()
    {
        using var input = SpreadsheetHyperlinkTests.Package(SpreadsheetHyperlinkTests.Cell("../guide.pdf#page=2", "link", "tip").ToString());
        var bytes = input.ToArray();
        using var expected = await SpreadsheetFormulaTests.Convert(input);
        using var source = new AsyncOnlyStream(new MemoryStream(bytes), true);
        using var destination = new MemoryStream();
        using var output = new AsyncOnlyStream(destination, false);
        using var budget = new Lokad.OdsOox.Examples.ExampleMemoryScope();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(expected.ToArray(), destination.ToArray());
        Assert.Equal(0, budget.LiveBytes);
        Assert.False(output.Disposed);
        Assert.False(source.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentChecksRejectSchemaValidExternalAndInternalTargetMutations(bool internalTarget)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures", "features");
        var source = Path.Combine(Path.GetTempPath(), "OdsOox-links-" + Guid.NewGuid().ToString("N") + ".ods");
        var target = source + ".xlsx";
        try
        {
            FixturePackaging.Create(Path.Combine(root, "hyperlinks.ods.xml"), source);
            using var input = new MemoryStream(await File.ReadAllBytesAsync(source));
            using var output = await SpreadsheetFormulaTests.Convert(input);
            await File.WriteAllBytesAsync(target, output.ToArray());
            var expectations = Path.Combine(root, "expectations.json");
            Assert.Empty(TargetValidation.Validate(target));
            Assert.Empty(ContentExpectations.Check(target, expectations, "hyperlinks"));
            Assert.Empty(ContentExpectations.Check(target, expectations, "hyperlink-data"));
            using (var zip = ZipFile.Open(target, ZipArchiveMode.Update))
            {
                var part = internalTarget ? "xl/worksheets/sheet1.xml" : "xl/worksheets/_rels/sheet1.xml.rels";
                var document = SpreadsheetConversionTests.ReadXml(zip, part);
                if (internalTarget) { document.Descendants(S + "hyperlink").Single(h => (string?)h.Attribute("ref") == "A2").SetAttributeValue("location", "'Data O''Brien'!$B$2"); }
                else { document.Descendants(P + "Relationship").Single(r => ((string?)r.Attribute("Target"))?.StartsWith("mailto:", StringComparison.Ordinal) == true).SetAttributeValue("Target", "mailto:changed@example.invalid"); }
                zip.GetEntry(part)?.Delete();
                using var stream = zip.CreateEntry(part).Open(); document.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(target));
            Assert.Equal(internalTarget ? "A2: hyperlink location differs." : "B1: external hyperlink target differs.", Assert.Single(ContentExpectations.Check(target, expectations, "hyperlinks")));
        }
        finally { File.Delete(source); File.Delete(target); }
    }

    [Theory]
    [InlineData("<text:a xlink:href=\"https://example.invalid/%ZZ\">link</text:a>", true)]
    [InlineData("<text:a>missing target</text:a>", true)]
    [InlineData("<text:a xlink:href=\"https://example.invalid/\"><text:a xlink:href=\"https://example.invalid/inner\">nested</text:a></text:a>", true)]
    [InlineData("<text:a xlink:href=\"https://example.invalid/\"/>", false)]
    [InlineData("<text:a xlink:href=\"https://example.invalid/\" xlink:actuate=\"onLoad\">automatic</text:a>", false)]
    [InlineData("<text:a xlink:href=\"https://example.invalid/\" office:target-frame-name=\"_blank\">frame</text:a>", false)]
    public async Task InvalidAndUnimplementedAnchorFeaturesRemainExplicit(string markup, bool invalid)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = SpreadsheetHyperlinkTests.Package("<table:table-cell office:value-type=\"string\"><text:p>" + markup + "</text:p></table:table-cell>");
            using var budget = new TrackingBudget(16 * 1024 * 1024);
            var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var operation = SpreadsheetConverter.ConvertAsync(input, new MemoryStream(), new(policy), budget, sink, CancellationToken.None);
            if (invalid || policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => operation);
                Assert.Equal(invalid ? ConversionFailure.InvalidInput : ConversionFailure.UnsupportedContent, error.Failure);
            }
            else { await operation; Assert.NotEmpty(sink.Diagnostics); }
            Assert.Equal(0, budget.Current);
        }
    }

    private sealed class RelationshipGate(Stream inner) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool gated;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            if (!gated && buffer.Span.SequenceEqual("xl/worksheets/_rels/sheet1.xml.rels"u8))
            {
                gated = true; Entered.SetResult(); await Release.Task;
            }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }
}
