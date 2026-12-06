using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class CollapsedBorderFixture() : SemanticFeatureFixture("collapsed-borders.odt.xml", "features/collapsed-borders-expectations.json", ["borders", "content"]) { }

public sealed class CollapsedBorderTests(CollapsedBorderFixture fixture) : IClassFixture<CollapsedBorderFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;

    [Theory]
    [InlineData("width")] [InlineData("style")] [InlineData("color")] [InlineData("competitor")]
    [InlineData("nil")] [InlineData("side")] [InlineData("spacing")]
    public Task SchemaValidEdgeLossFailsIndependentlyOfText(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml"); var table = xml.Descendants(W + "tbl").First();
            var cells = table.Elements(W + "tr").Single().Elements(W + "tc").ToArray();
            var edge = cells[1].Element(W + "tcPr")?.Element(W + "tcBorders")?.Element(W + "left") ?? throw new InvalidDataException();
            if (mutation == "width") { edge.SetAttributeValue(W + "sz", "8"); }
            else if (mutation == "style") { edge.SetAttributeValue(W + "val", "double"); }
            else if (mutation == "color") { edge.SetAttributeValue(W + "color", "0000FF"); }
            else if (mutation == "spacing") { table.Element(W + "tblPr")?.Element(W + "tblCellSpacing")?.SetAttributeValue(W + "w", "1"); }
            else if (mutation == "side")
            {
                var replacement = new XElement(edge) { Name = W + "right" };
                cells[1].Element(W + "tcPr")?.Element(W + "tcBorders")?.Element(W + "right")?.ReplaceWith(replacement); edge.Remove();
            }
            else
            {
                var competitor = cells[0].Element(W + "tcPr")?.Element(W + "tcBorders")?.Element(W + "right") ?? throw new InvalidDataException();
                competitor.SetAttributeValue(W + "val", mutation == "nil" ? "nil" : "double");
                if (mutation != "nil") { competitor.SetAttributeValue(W + "sz", "8"); competitor.SetAttributeValue(W + "color", "0000FF"); }
            }
            Write(zip, "word/document.xml", xml);
        }
        var validation = TargetValidation.Validate(path); Assert.True(validation.Count == 0, string.Join("\n", validation)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "borders"));
        Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task ChangedTextFailsWithoutChangingVisibleBorders() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml"); xml.Descendants(W + "t").First().Value = "Different title"; Write(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "borders")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task ARemovedVerticalMergeFailsEvenWhenTheInternalBordersRemainInvisible() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml"); var table = xml.Descendants(W + "tbl").Single(t => (string?)t.Element(W + "tblPr")?.Element(W + "tblCaption")?.Attribute(W + "val") == "Vertical merge");
            foreach (var merge in table.Descendants(W + "vMerge").ToArray()) { merge.Remove(); } Write(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "borders")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task CaptionLossFailsTheFullIntentWhileContentAnchorsStillQualifyTheEdges() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml"); foreach (var caption in xml.Descendants(W + "tblCaption").ToArray()) { caption.Remove(); } Write(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "borders")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(expected)) ?? throw new InvalidDataException();
        var tables = json["documents"]?["borders"]?["collapsedBorders"]?.AsArray() ?? throw new InvalidDataException();
        var anchors = new Dictionary<string, string> { ["Vertical"] = "wide", ["Horizontal"] = "above", ["Crossed"] = "merged above", ["Vertical merge"] = "tall", ["Repeated"] = "repeat wide", ["Reset"] = "painted", ["Nested"] = "nested above", ["Outer"] = "outer" };
        foreach (var table in tables) { var node = table ?? throw new InvalidDataException(); node["firstCellText"] = anchors[node["caption"]?.GetValue<string>() ?? ""]; }
        Assert.Empty(CollapsedBorderExpectations.Check(path, JsonSerializer.SerializeToElement(tables)));
    });

    [Fact]
    public Task EitherAdjacentCellCanCarryTheSameVisibleBorder() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml"); var table = xml.Descendants(W + "tbl").Single(t => (string?)t.Element(W + "tblPr")?.Element(W + "tblCaption")?.Attribute(W + "val") == "Horizontal");
            var cells = table.Elements(W + "tr").SelectMany(r => r.Elements(W + "tc")).ToArray();
            var first = cells[0].Element(W + "tcPr")?.Element(W + "tcBorders")?.Element(W + "bottom") ?? throw new InvalidDataException();
            var second = cells[1].Element(W + "tcPr")?.Element(W + "tcBorders")?.Element(W + "top") ?? throw new InvalidDataException();
            first.ReplaceAttributes(second.Attributes().Select(a => new XAttribute(a))); second.ReplaceAttributes(new XAttribute(W + "val", "none")); Write(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "borders")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task LiveMainAndStyleBindingsControlInheritedEdgesWithCanonicalPartsIntact() => fixture.WithCopyAsync((path, expected) =>
    {
        var bytes = fixture.CopyOutput(); using var output = new MemoryStream(bytes.Length * 2); output.Write(bytes);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var doc = TextDocumentConversionTests.Read(zip, "word/document.xml"); var table = doc.Descendants(W + "tbl").First();
            var id = (string?)table.Element(W + "tblPr")?.Element(W + "tblStyle")?.Attribute(W + "val");
            var edge = table.Elements(W + "tr").Single().Elements(W + "tc").Last().Element(W + "tcPr")?.Element(W + "tcBorders")?.Element(W + "left") ?? throw new InvalidDataException();
            var styles = TextDocumentConversionTests.Read(zip, "word/styles.xml"); var style = styles.Descendants(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == id);
            style.Add(new XElement(W + "tblPr", new XElement(W + "tblBorders", new XElement(edge) { Name = W + "insideV" }))); edge.Remove(); Write(zip, "word/document.xml", doc); Write(zip, "word/styles.xml", styles);
        }
        NativeDocumentMutation.Redirect(output, "styles.xml", "live-styles.xml", "styles"); NativeDocumentMutation.Redirect(output, "document.xml", "live-document.xml", "officeDocument"); File.WriteAllBytes(path, output.ToArray());
        Assert.Empty(ContentExpectations.Check(path, expected, "borders"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var styles = TextDocumentConversionTests.Read(zip, "word/live-styles.xml"); styles.Descendants(W + "tblBorders").Single().Element(W + "insideV")?.SetAttributeValue(W + "color", "0000FF"); Write(zip, "word/live-styles.xml", styles);
        }
        var validation = TargetValidation.Validate(path); Assert.True(validation.Count == 0, string.Join("\n", validation)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "borders")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task LogicalSidesTakePrecedenceOverPhysicalSidesInLeftToRightTables(bool keepPhysical) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
            foreach (var borders in xml.Descendants(W + "tcBorders").ToArray())
            {
                foreach (var side in borders.Elements().Where(e => e.Name == W + "left" || e.Name == W + "right").ToArray())
                {
                    var logical = new XElement(side) { Name = W + (side.Name == W + "left" ? "start" : "end") };
                    side.AddAfterSelf(logical);
                    if (keepPhysical) { side.ReplaceAttributes(new XAttribute(W + "val", "nil")); } else { side.Remove(); }
                }
            }
            Write(zip, "word/document.xml", xml);
        }
        var validation = TargetValidation.Validate(path); Assert.True(validation.Count == 0, string.Join("\n", validation)); Assert.Empty(ContentExpectations.Check(path, expected, "borders"));
    });

    [Fact]
    public Task RightToLeftTablesAreExplicitlyUnqualifiedByTheEdgeReader() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
            xml.Descendants(W + "tblPr").First().Element(W + "tblW")?.AddBeforeSelf(new XElement(W + "bidiVisual")); Write(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Contains(ContentExpectations.Check(path, expected, "borders"), e => e.Contains("Right-to-left", StringComparison.Ordinal));
    });

    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class CollapsedBorderConversionTests
{
    [Theory]
    [InlineData("3pt", true, 3)] [InlineData("3pt", false, 3)] [InlineData("1pt", false, 1)]
    public async Task DoubleBorderWidthDescribesTheTotalOfBothStrokesAndGap(string width, bool collapsing, int expectedPoints)
    {
        using var input = DoubleBorderSource(width, collapsing);
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path => CheckTop(path, expectedPoints));
    }

    [Theory]
    [InlineData("0.3pt", 0.75)] [InlineData("40pt", 36)]
    public async Task DoubleBorderComponentLimitsRetainTheStrictAndLossyPolicy(string width, double expectedPoints)
    {
        using var input = DoubleBorderSource(width, false);
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var output = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(sink.Diagnostics, d => d.Message.Contains("double-border component", StringComparison.Ordinal));
        await DocumentOutputAssertions.Inspect(output, path => CheckTop(path, (decimal)expectedPoints));
    }

    private static void CheckTop(string path, decimal width)
    {
        var expected = JsonSerializer.SerializeToElement(new[] { new { caption = (string?)null, columns = 1, rows = 2,
            edges = new[] { new { axis = "horizontal", row = 0, column = 0, style = "double", widthPoints = width, color = "FF0000" } } } });
        Assert.Empty(CollapsedBorderExpectations.Check(path, expected));
    }

    private static MemoryStream DoubleBorderSource(string width, bool collapsing)
    {
        var input = Source("collapsing", "first");
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "content.xml");
            XNamespace s = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0", table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            foreach (var cell in xml.Descendants(s + "table-cell-properties")) { cell.SetAttributeValue(fo + "border", width + " double #ff0000"); }
            if (!collapsing) { xml.Descendants(s + "table-properties").Single().Attribute(table + "border-model")?.Remove(); }
            zip.GetEntry("content.xml")?.Delete(); using var stream = zip.CreateEntry("content.xml").Open(); xml.Save(stream);
        }
        input.Position = 0; return input;
    }

    [Theory]
    [InlineData("2pt solid #ff0000", "1pt double #0000ff", "single", 16, "FF0000")]
    [InlineData("0.75pt double #ff0000", "1pt solid #0000ff", "single", 8, "0000FF")]
    [InlineData("2pt dotted #ff0000", "1pt dashed #0000ff", "dotted", 16, "FF0000")]
    [InlineData("1pt dashed #ff0000", "2pt double #0000ff", "double", 16, "0000FF")]
    [InlineData("none", "6pt solid #0000ff", "single", 48, "0000FF")]
    [InlineData("6pt solid #ff0000", "none", "single", 48, "FF0000")]
    [InlineData("none", "none", "none", 0, null)]
    [InlineData("1.01pt solid #ff0000", "1.02pt solid #0000ff", "single", 8, "0000FF")]
    [InlineData("0.01in double #ff0000", "0.72pt solid #0000ff", "double", 6, "FF0000")]
    [InlineData("1mm solid #ff0000", "0.1001cm solid #0000ff", "single", 23, "0000FF")]
    [InlineData("1.0000000000000000000000000001pt solid #ff0000", "1pt double #0000ff", "single", 8, "FF0000")]
    [InlineData("1pt solid #ff0000", "1.0000000000000000000000000001pt solid #0000ff", "single", 8, "0000FF")]
    public async Task WidthPriorityIsIndependentOfNativeStyleWeights(string firstBorder, string secondBorder, string style, int size, string? color)
    {
        using var input = Source("collapsing", "first");
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, "content.xml"); XNamespace s = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
            xml.Descendants(s + "style").Single(n => (string?)n.Attribute(s + "name") == "Wide").Element(s + "table-cell-properties")?.SetAttributeValue(fo + "border", firstBorder);
            xml.Descendants(s + "style").Single(n => (string?)n.Attribute(s + "name") == "Thin").Element(s + "table-cell-properties")?.SetAttributeValue(fo + "border", secondBorder);
            zip.GetEntry("content.xml")?.Delete(); using var stream = zip.CreateEntry("content.xml").Open(); xml.Save(stream);
        }
        input.Position = 0;
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            var expected = JsonSerializer.SerializeToElement(new[] { new { caption = (string?)null, columns = 1, rows = 2, edges = new[] { new { axis = "horizontal", row = 1, column = 0, style, widthPoints = size / 8m, color } } } });
            Assert.Empty(CollapsedBorderExpectations.Check(path, expected));
        });
    }

    [Fact]
    public async Task InheritedCollapsingBordersMeetIndependentEdgeAndTextIntent()
    {
        var source = await FeatureFixtureSource.CreateAsync("collapsed-borders.odt.xml");
        await DocumentOutputAssertions.Inspect(source.Output, path =>
        {
            var expected = Path.Combine(AppContext.BaseDirectory, "fixtures/features/collapsed-borders-expectations.json");
            Assert.Empty(ContentExpectations.Check(path, expected, "borders")); Assert.Empty(ContentExpectations.Check(path, expected, "content"));
        });
    }

    [Fact]
    public async Task PendingRowsAndRepeatBuffersRefundEveryRefusalAndCancellation()
    {
        // The complete fixture covers border semantics. This sweep uses the
        // four tables that exercise every distinct admission path and request size.
        var source = await FeatureFixtureSource.ReadInputAsync("collapsed-borders.odt.xml");
        using var input = new MemoryStream(source.Length);
        input.Write(source);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0", table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var content = TextDocumentConversionTests.Read(zip, "content.xml");
            var tables = content.Descendants(office + "text").Single().Elements(table + "table");
            tables.Where(node => (string?)node.Attribute(table + "name") is not ("Crossed" or "Vertical merge" or "Repeated" or "Outer")).Remove();
            Assert.Equal(4, tables.Count());
            zip.GetEntry("content.xml")?.Delete();
            using var part = zip.CreateEntry("content.xml").Open();
            content.Save(part, SaveOptions.DisableFormatting);
        }
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task LargePendingRowGrowthRefundsEveryRefusalAndCancellation()
    {
        using var input = Source("collapsing", new string('x', 20000));
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), TextDocumentConversionTests.Convert, 32 * 1024 * 1024);
    }

    [Fact]
    public async Task CompletedRowsDoNotAccumulateNativeContentBuffers()
    {
        var peaks = new List<long>();
        foreach (var repeats in new[] { 3, 1000 })
        {
            using var input = TextDocumentConversionTests.Package("<table:table table:style-name=\"Box\"><table:table-column/><table:table-row table:number-rows-repeated=\"" + repeats
                + "\"><table:table-cell table:style-name=\"Paint\"><text:p>same row</text:p></table:table-cell></table:table-row></table:table>",
                "<style:style style:name=\"Box\" style:family=\"table\"><style:table-properties table:border-model=\"collapsing\"/></style:style>"
                + "<style:style style:name=\"Paint\" style:family=\"table-cell\"><style:table-cell-properties fo:border=\"1pt solid #000000\"/></style:style>", "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            await TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task BorderlessTablesKeepTheirDirectPathWhenCollapseIsDeclared()
    {
        var peaks = new List<long>();
        foreach (var attribute in new[] { "", " table:border-model=\"collapsing\"" })
        {
            using var input = TextDocumentConversionTests.Package("<table:table table:style-name=\"Box\"><table:table-column/><table:table-row table:number-rows-repeated=\"3\"><table:table-cell><text:p>same row</text:p></table:table-cell></table:table-row></table:table>",
                "<style:style style:name=\"Box\" style:family=\"table\"><style:table-properties" + attribute + "/></style:style>", "");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            await TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            peaks.Add(budget.Peak); Assert.Equal(0, budget.Current);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task ConcurrentAsyncOnlyRowsShareTheBudgetAndRemainDeterministic()
    {
        var source = await FeatureFixtureSource.CreateAsync("collapsed-borders.odt.xml"); using var budget = new TrackingBudget(64 * 1024 * 1024);
        await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            using var input = new YieldingInputStream(new MemoryStream(source.Input)); using var backing = new MemoryStream(); using var output = new AsyncOnlyStream(backing, false);
            await TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(source.Output, backing.ToArray()); Assert.False(input.Disposed); Assert.False(output.Disposed);
        }));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task AConflictingMergedBoundaryRequiresExplicitLossInsteadOfAFalseSuccess()
    {
        const string covered = "<table:covered-table-cell/>";
        var body = "<table:table table:style-name=\"Box\"><table:table-column table:number-columns-repeated=\"5\"/><table:table-row>"
            + Cell("S2", 2) + covered + Cell("S3", 2) + covered + Cell("D1", 1) + "</table:table-row><table:table-row>"
            + Cell("S0", 1) + Cell("D1", 2) + covered + Cell("P4", 2) + covered + "</table:table-row></table:table>";
        var styles = "<style:style style:name=\"Box\" style:family=\"table\"><style:table-properties table:border-model=\"collapsing\"/></style:style>"
            + Style("S2", "2pt solid #ff0000") + Style("S3", "3pt solid #008000") + Style("D1", "1pt double #0000ff")
            + Style("S0", "0.5pt solid #000000") + Style("P4", "4pt dotted #000000");
        using var input = TextDocumentConversionTests.Package(body, styles, "");
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Contains("merged table boundary", error.Diagnostic.Message);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics);
        await DocumentOutputAssertions.Inspect(bytes, path =>
        {
            using var zip = ZipFile.OpenRead(path); var xml = TextDocumentConversionTests.Read(zip, "word/document.xml");
            Assert.Equal(new[] { "S2", "S3", "D1", "S0", "D1", "P4" }, xml.Descendants(TextDocumentConversionTests.W + "p").Select(TextDocumentConversionTests.Text));
        });
        static string Cell(string style, int span) => "<table:table-cell table:style-name=\"" + style + "\" table:number-columns-spanned=\"" + span + "\"><text:p>" + style + "</text:p></table:table-cell>";
        static string Style(string name, string border) => "<style:style style:name=\"" + name + "\" style:family=\"table-cell\"><style:table-cell-properties fo:border=\"" + border + "\"/></style:style>";
    }

    [Theory]
    [InlineData("document-insertions.odt.xml")] [InlineData("document-deletions.odt.xml")]
    [InlineData("fields.odt.xml")] [InlineData("variables.odt.xml")] [InlineData("document-comments.odt.xml")]
    [InlineData("tables.odt.xml")] [InlineData("table-cascade.odt.xml")]
    public async Task RowBufferingPreservesFieldHistoryAndAttachmentsWithoutReplayingConversion(string fixture)
    {
        var source = await FeatureFixtureSource.CreateAsync(fixture); using var input = new MemoryStream(source.Input.Length * 2); input.Write(source.Input);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            XNamespace office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0", style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            var xml = zip.GetEntry("styles.xml") is null ? new XDocument(new XElement(office + "document-styles", new XAttribute(office + "version", "1.3"), new XElement(office + "styles"))) : TextDocumentConversionTests.Read(zip, "styles.xml");
            var groups = xml.Root?.Element(office + "styles") ?? throw new InvalidDataException();
            var defaults = groups.Elements(style + "default-style").SingleOrDefault(n => (string?)n.Attribute(style + "family") == "table");
            if (defaults is null) { defaults = new XElement(style + "default-style", new XAttribute(style + "family", "table")); groups.AddFirst(defaults); }
            var properties = defaults.Element(style + "table-properties"); if (properties is null) { properties = new XElement(style + "table-properties"); defaults.Add(properties); }
            properties.SetAttributeValue(table + "border-model", "collapsing"); Write("styles.xml", xml);
            XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0"; var manifest = TextDocumentConversionTests.Read(zip, "META-INF/manifest.xml");
            if (!manifest.Descendants(m + "file-entry").Any(n => (string?)n.Attribute(m + "full-path") == "styles.xml"))
            { manifest.Root?.Add(new XElement(m + "file-entry", new XAttribute(m + "full-path", "styles.xml"), new XAttribute(m + "media-type", "text/xml"))); Write("META-INF/manifest.xml", manifest); }
            void Write(string part, XDocument value) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); value.Save(stream); }
        }
        input.Position = 0; var output = await TextDocumentConversionTests.ConvertBytes(input);
        var before = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".docx"); var after = Path.ChangeExtension(before, "after.docx");
        try
        {
            await File.WriteAllBytesAsync(before, source.Output); await File.WriteAllBytesAsync(after, output); Assert.Empty(TargetValidation.Validate(after));
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(DocumentFields.Read(before)), System.Text.Json.JsonSerializer.Serialize(DocumentFields.Read(after)));
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(DocumentRevisionHistory.Read(before)), System.Text.Json.JsonSerializer.Serialize(DocumentRevisionHistory.Read(after)));
            using var a = ZipFile.OpenRead(before); using var b = ZipFile.OpenRead(after);
            Assert.Equal(a.Entries.Select(e => e.FullName), b.Entries.Select(e => e.FullName));
            foreach (var entry in a.Entries.Where(e => e.FullName != "word/document.xml"))
            {
                using var left = entry.Open(); using var right = (b.GetEntry(entry.FullName) ?? throw new InvalidDataException()).Open(); using var x = new MemoryStream(); using var y = new MemoryStream(); left.CopyTo(x); right.CopyTo(y); Assert.Equal(x.ToArray(), y.ToArray());
            }
        }
        finally { File.Delete(before); File.Delete(after); }
    }

    [Fact]
    public async Task TwoPendingRowsRemainChargedThroughHeldOutputAndTheBudgetIsReusable()
    {
        var data = new byte[256 * 1024]; new Random(17).NextBytes(data);
        using var input = Source("collapsing", System.Convert.ToBase64String(data)); var bytes = await TextDocumentConversionTests.ConvertBytes(input); input.Position = 0;
        using var backing = new MemoryStream(); using var output = new ZipPartGateStream(backing, "word/document.xml", PartWritePoint.AfterHeader);
        using var budget = new TrackingBudget(32 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 2 * 1024 * 1024, "Held admission: " + held);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion); Assert.Equal(0, budget.Current);
        input.Position = 0; using var recovery = new MemoryStream(); await TextDocumentConversionTests.Convert(input, recovery, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(bytes, recovery.ToArray()); Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    [Theory]
    [InlineData(" Collapsing ")] [InlineData("collapse")] [InlineData("true")] [InlineData("collapsing\u00a0")]
    public async Task InvalidModelsFailUnderBothPolicies(string model)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(model, "first");
            Assert.Equal(ConversionFailure.InvalidInput, (await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()))).Failure);
        }
    }

    [Fact]
    public async Task SeparatingRetainsAnExplicitLossDiagnostic()
    {
        using var input = Source("separating", "first");
        Assert.Equal(ConversionFailure.UnsupportedContent, (await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.ConvertBytes(input))).Failure);
        input.Position = 0; var sink = new SpreadsheetConversionTests.DiagnosticSink(); await DocumentInsertionBoundaryTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink); Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public async Task XmlWhitespaceAroundTheModelIsEquivalent()
    {
        using var first = Source("collapsing", "first"); using var second = Source(" \t collapsing \n", "first");
        Assert.Equal(await TextDocumentConversionTests.ConvertBytes(first), await TextDocumentConversionTests.ConvertBytes(second));
    }

    [Fact]
    public async Task PriorityComparisonsRejectUnrepresentablePrecisionWithoutChangingTheDirectPath()
    {
        using var input = Source("collapsing", "first");
        Change(false);
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            input.Position = 0; var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentInsertionBoundaryTests.Convert(input, policy, new SpreadsheetConversionTests.DiagnosticSink()));
            Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code);
        }
        Change(true); input.Position = 0; await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), _ => { });
        void Change(bool removeModel)
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Update, true); var xml = TextDocumentConversionTests.Read(zip, "content.xml");
            XNamespace s = "urn:oasis:names:tc:opendocument:xmlns:style:1.0", fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0", table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            xml.Descendants(s + "style").Single(n => (string?)n.Attribute(s + "name") == "Wide").Element(s + "table-cell-properties")?.SetAttributeValue(fo + "border", "1pt solid #ff0000");
            xml.Descendants(s + "style").Single(n => (string?)n.Attribute(s + "name") == "Thin").Element(s + "table-cell-properties")?.SetAttributeValue(fo + "border", "1.00000000000000000000000000001pt double #0000ff");
            if (removeModel) { xml.Descendants(s + "table-properties").Single().Attribute(table + "border-model")?.Remove(); }
            zip.GetEntry("content.xml")?.Delete(); using var stream = zip.CreateEntry("content.xml").Open(); xml.Save(stream);
        }
    }

    internal static MemoryStream Source(string model, string first) => TextDocumentConversionTests.Package(
        "<table:table table:style-name=\"Box\"><table:table-column/><table:table-row><table:table-cell table:style-name=\"Wide\"><text:p>" + first + "</text:p></table:table-cell></table:table-row><table:table-row><table:table-cell table:style-name=\"Thin\"><text:p>last</text:p></table:table-cell></table:table-row></table:table>",
        "<style:style style:name=\"Box\" style:family=\"table\"><style:table-properties table:border-model=\"" + model + "\"/></style:style>"
        + "<style:style style:name=\"Wide\" style:family=\"table-cell\"><style:table-cell-properties fo:border=\"6pt dotted #ff0000\"/></style:style>"
        + "<style:style style:name=\"Thin\" style:family=\"table-cell\"><style:table-cell-properties fo:border=\"1pt double #0000ff\"/></style:style>", "");

}
