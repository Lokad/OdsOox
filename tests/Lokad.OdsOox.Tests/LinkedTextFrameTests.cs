using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class LinkedTextFrameFixture() : SemanticFeatureFixture("linked-text-frames.odt.xml",
    "features/linked-text-frames-expectations.json", ["body", "chains"]);

public sealed class LinkedTextFrameTests(LinkedTextFrameFixture fixture) : IClassFixture<LinkedTextFrameFixture>
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";

    [Theory]
    [InlineData("sequence", "chains")]
    [InlineData("story", "chains")]
    [InlineData("body", "body")]
    public Task NativeFrameBindingsAreCheckedIndependentlyOfBodyText(string change, string fails)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                const string part = "word/document.xml";
                var document = SpreadsheetConversionTests.ReadXml(zip, part);
                if (change == "body")
                { document.Descendants(W + "t").Single(t => t.Value == "Independent body.").Value = "Changed body."; }
                else
                {
                    var continuations = document.Descendants(Wps + "linkedTxbx").ToArray();
                    if (change == "sequence")
                    {
                        var first = continuations.Single(e => (string?)e.Attribute("id") == "1" && (string?)e.Attribute("seq") == "1");
                        var second = continuations.Single(e => (string?)e.Attribute("id") == "1" && (string?)e.Attribute("seq") == "2");
                        first.SetAttributeValue("seq", 2);
                        second.SetAttributeValue("seq", 1);
                    }
                    else
                    {
                        continuations.Single(e => (string?)e.Attribute("seq") == "2").SetAttributeValue("id", 2);
                    }
                }
                Replace(zip, part, document);
            }
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in new[] { "body", "chains" })
            {
                var errors = ContentExpectations.Check(path, expected, intent);
                if (intent == fails) { Assert.NotEmpty(errors); } else { Assert.Empty(errors); }
            }
        });

    [Theory]
    [InlineData("missing")]
    [InlineData("cycle")]
    [InlineData("multiple-predecessors")]
    [InlineData("continuation-content")]
    public async Task UnqualifiedChainRetainsEveryStoryIndependentlyInLossyMode(string change)
    {
        var source = await FeatureFixtureSource.ReadInputAsync("linked-text-frames.odt.xml");
        using var input = new MemoryStream();
        input.Write(source);
        input.Position = 0;
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            const string part = "content.xml";
            XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
            XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
            var document = SpreadsheetConversionTests.ReadXml(zip, part);
            var boxes = document.Descendants(draw + "frame").ToDictionary(e => (string?)e.Attribute(draw + "name") ?? "",
                e => e.Element(draw + "text-box") ?? throw new InvalidDataException());
            switch (change)
            {
                case "missing": boxes["Continuation"].SetAttributeValue(draw + "chain-next-name", "Absent"); break;
                case "cycle": boxes["Last"].SetAttributeValue(draw + "chain-next-name", "Opening"); break;
                case "multiple-predecessors": boxes["Parallel"].SetAttributeValue(draw + "chain-next-name", "Continuation"); break;
                case "continuation-content": boxes["Continuation"].Element(text + "p")!.Value = "Own continuation text."; break;
            }
            Replace(zip, part, document);
        }
        input.Position = 0;
        using var output = await ConvertLossyAsync(input, "no qualified native binding");
        using var native = new ZipArchive(output, ZipArchiveMode.Read);
        var body = SpreadsheetConversionTests.ReadXml(native, "word/document.xml");
        var stories = body.Descendants(Wps + "txbx").Select(box => string.Concat(box.Descendants(W + "t").Select(e => e.Value))).ToArray();
        Assert.Contains("Chain begins.Editable middle.Stored ending.", stories);
        Assert.Contains("Parallel story.", stories);
        Assert.Contains("Independent frame.", stories);
        if (change == "continuation-content") { Assert.Contains("Own continuation text.", stories); }
        Assert.Equal(change == "multiple-predecessors" ? 0 : 1, body.Descendants(Wps + "linkedTxbx").Count());
        var header = SpreadsheetConversionTests.ReadXml(native, "word/header1.xml");
        Assert.Single(header.Descendants(Wps + "linkedTxbx"));
    }

    [Fact]
    public async Task RepeatedTargetKeepsItsBindingOnTheFirstExpandedCopy()
    {
        const string content = """
            <text:p><draw:frame draw:name="Opening" svg:width="4cm" svg:height="1cm">
              <draw:text-box draw:chain-next-name="Continuation"><text:p>Editable chain.</text:p></draw:text-box>
            </draw:frame></text:p>
            <table:table><table:table-column/><table:table-row table:number-rows-repeated="2">
              <table:table-cell><text:p><draw:frame draw:name="Continuation" svg:width="4cm" svg:height="1cm">
                <draw:text-box/></draw:frame></text:p></table:table-cell>
            </table:table-row></table:table>
            """;
        using var input = TextDocumentConversionTests.Package(content, "", "");
        using var output = await ConvertLossyAsync(input, "first expanded copy");
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var body = SpreadsheetConversionTests.ReadXml(zip, "word/document.xml");
        Assert.Single(body.Descendants(Wps + "linkedTxbx"));
        Assert.Equal(2, body.Descendants(Wps + "txbx").Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlanningAndFrameContentReleaseBorrowedMemory(bool cancellation)
    {
        var input = await FeatureFixtureSource.ReadInputAsync("linked-text-frames.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(input, TextDocumentConversionTests.Convert, cancellation, 32 * 1024 * 1024);
    }

    private static async Task<MemoryStream> ConvertLossyAsync(MemoryStream input, string diagnostic)
    {
        using var strict = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConversionTests.Convert(input, strict, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, error.Diagnostic.Code);
        Assert.Contains(diagnostic, error.Message, StringComparison.Ordinal);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var output = new MemoryStream();
        try
        {
            await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
            Assert.Contains(sink.Diagnostics, d => d.Message.Contains(diagnostic, StringComparison.Ordinal));
            Assert.Equal(0, budget.Current);
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    private static void Replace(ZipArchive zip, string part, XDocument document)
    {
        zip.GetEntry(part)!.Delete();
        using var stream = zip.CreateEntry(part).Open();
        document.Save(stream);
    }
}
