using System.IO.Compression;
using System.Security;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class InlineListLabelFixture() : SemanticFeatureFixture("inline-list-labels.odt.xml", "features/list-labels-expectations.json", ["content", "labels"]) { }

public sealed class InlineListLabelTests(InlineListLabelFixture fixture) : IClassFixture<InlineListLabelFixture>
{
    private const string Loext = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private const string Item = "<text:list-item><text:p>item</text:p></text:list-item>";
    private const string List = "<text:list text:style-name=\"N\">" + Item + Item + "</text:list>";

    [Fact]
    public async Task ProducerInlineAndNamedTemplatesHaveTheSameQualifiedNativeBytes()
    {
        var named = await FeatureFixtureSource.CreateAsync("list-labels.odt.xml");
        Assert.Equal(named.Output, fixture.CopyOutput());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TabStopsAndAuthoredTabCharactersHaveIndependentStoredTextMeaning(bool character) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = Read(zip, "word/document.xml"); var paragraph = document.Descendants(W + "p").First();
            if (character) { paragraph.Descendants(W + "t").First().AddAfterSelf(new XElement(W + "tab")); }
            else
            {
                paragraph.Element(W + "pPr")?.Remove();
                paragraph.AddFirst(new XElement(W + "pPr", new XElement(W + "tabs", new XElement(W + "tab", new XAttribute(W + "val", "left"), new XAttribute(W + "pos", "360")))));
            }
            zip.GetEntry("word/document.xml")?.Delete(); using var stream = zip.CreateEntry("word/document.xml").Open(); document.Save(stream);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "labels"));
        if (character) { Assert.NotEmpty(ContentExpectations.Check(path, expected, "content")); }
        else { Assert.Empty(ContentExpectations.Check(path, expected, "content")); }
    });

    [Theory]
    [InlineData("[%1%]", "[1]", "[2]")]
    [InlineData("%1%%1%", "11", "22")]
    [InlineData("%1%2%", "12%", "22%")]
    [InlineData("100% / %1%", "100% / 1", "100% / 2")]
    [InlineData("%", "%", "%")]
    [InlineData("%%", "%%", "%%")]
    [InlineData("%x%", "%x%", "%x%")]
    [InlineData("literal Ω", "literal Ω", "literal Ω")]
    [InlineData("", null, null)]
    public async Task ExactInlineMarkersAndLiteralPercentStringsRetainTheirMeaning(string picture, string? first, string? second)
    {
        using var input = Package(List, Style(picture, "1", 1, " style:num-prefix=\"ignored%1\" style:num-suffix=\"ignored\" text:display-levels=\"9\""), "");
        Assert.Equal(new[] { first, second }, Labels(await ConvertBytes(input)));
    }

    [Theory]
    [InlineData("literal Ω", "literal Ω")]
    [InlineData("P%1%middle%1%S", "PS")]
    [InlineData("100%", "100")]
    [InlineData("", null)]
    public async Task SuppressedCurrentCountersUseTheProducersInferredOuterAffixes(string picture, string? expected)
    {
        using var input = Package(List, Style(picture, "", 1, ""), "");
        Assert.Equal(new[] { expected, expected }, Labels(await ConvertBytes(input)));
    }

    [Fact]
    public async Task AnUnclosedNumericPercentInADisabledCounterStillNeedsLossPermission()
    {
        using var input = Package(List, Style("foo%1", "", 1, ""), "");
        await Failure(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task SuppressedAncestorsOmitOnlyTheirFollowingSeparator()
    {
        var definitions = "<text:list-style style:name=\"N\">" + Level("%1%", "1", 1, "") + Level("%2%", "", 2, "") + Level("(%1%.%2%.%3%)", "a", 3, "") + "</text:list-style>";
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item><text:p>parent</text:p><text:list><text:list-item><text:p>middle</text:p><text:list>" + Item + "</text:list></text:list-item></text:list></text:list-item></text:list>", definitions, "");
        Assert.Equal(new string?[] { "1", null, "(1.a)" }, Labels(await ConvertBytes(input)));
    }

    [Fact]
    public async Task UnprintedAncestorsKeepTheirInitialValueWhileTheCurrentCounterStaysLive()
    {
        var definitions = "<text:list-style style:name=\"N\">" + Level("%1%", "1", 1, "") + Level("[%1%/%2%]", "a", 2, "") + "</text:list-style>";
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item><text:list><text:list-item text:start-value=\"5\"><text:p>e</text:p></text:list-item>" + Item + "</text:list></text:list-item></text:list>", definitions, "");
        Assert.Equal(new[] { "[1/e]", "[1/f]" }, Labels(await ConvertBytes(input)));
    }

    [Fact]
    public async Task AnUnprintedItemRestartRemainsAuthoredInsteadOfBorrowingAPreviousValue()
    {
        var definitions = "<text:list-style style:name=\"N\">" + Level("%1%", "1", 1, "") + Level("[%1%/%2%]", "a", 2, "") + "</text:list-style>";
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item text:start-value=\"7\"><text:list><text:list-item text:start-value=\"5\"><text:p>e</text:p></text:list-item></text:list></text:list-item>" + Item + "</text:list>", definitions, "");
        Assert.Equal(new[] { "[7/e]", "8" }, Labels(await ConvertBytes(input)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HeadersWithNestedListsInitializeTheMissingAncestorWithoutAPrintedNumber(bool paragraph)
    {
        var definitions = "<text:list-style style:name=\"N\">" + Level("%1%", "1", 1, "") + Level("[%1%/%2%]", "a", 2, "") + "</text:list-style>";
        using var input = Package("<text:list text:style-name=\"N\"><text:list-header>" + (paragraph ? "<text:p>header</text:p>" : "")
            + "<text:list><text:list-item text:start-value=\"5\"><text:p>child</text:p></text:list-item></text:list></text:list-header>" + Item + "</text:list>", definitions, "");
        Assert.Equal(paragraph ? new string?[] { null, "[1/e]", "2" } : new[] { "[1/e]", "2" }, Labels(await ConvertBytes(input)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrailingSuppressedReferencesHaveAnExplicitLossBoundary(bool lossy)
    {
        var definitions = "<text:list-style style:name=\"N\">" + Level("%1%", "1", 1, "") + Level("%2%", "", 2, "") + Level("%3%/%2%", "a", 3, "") + "</text:list-style>";
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item><text:p>parent</text:p><text:list><text:list-item><text:p>middle</text:p><text:list>" + Item + "</text:list></text:list-item></text:list></text:list-item></text:list>", definitions, "");
        if (!lossy) { await Failure(input, ConversionFailure.UnsupportedContent); return; }
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        Assert.Equal(new string?[] { "1", null, "a/" }, Labels(output.ToArray())); Assert.Equal(0, budget.Current);
        await DocumentOutputAssertions.Inspect(output.ToArray(), _ => { });
    }

    [Theory]
    [InlineData("%0%")]
    [InlineData("%01%")]
    [InlineData("%1")]
    [InlineData("%2%")]
    [InlineData("%10%")]
    [InlineData("%11%")]
    public async Task LiteralOrUnavailableNumericMarkersNeedLossPermissionWithoutClamping(string picture)
    {
        using var strict = Package(List, Style(picture, "1", 1, ""), "");
        await Failure(strict, ConversionFailure.UnsupportedContent);
        using var lossy = Package(List, Style(picture, "1", 1, ""), "");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(lossy, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.NotEmpty(sink.Diagnostics); Assert.All(sink.Diagnostics, d => Assert.Equal(ConversionDiagnosticSeverity.Warning, d.Severity));
        Assert.Equal(new string?[] { null, null }, Labels(output.ToArray())); Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InlineAndNamedConflictsKeepTheNamedFormatOnlyWithLossPermission(bool lossy)
    {
        var styles = "<number:num-list-format xmlns:number=\"urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0\" style:name=\"T\"><number:text>named </number:text><number:num-list-label text:level=\"1\"/></number:num-list-format>"
            + Style("inline %1%", "1", 1, " style:num-list-format-name=\"T\"");
        using var input = Package(List, styles, "");
        if (!lossy) { await Failure(input, ConversionFailure.UnsupportedContent); return; }
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(new[] { "named 1", "named 2" }, Labels(output.ToArray())); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task NamespaceAliasesAndIgnoredLegacyFieldsDoNotChangeBytes()
    {
        var original = Style("[%1%]", "1", 1, "");
        using var first = Package(List, original, "");
        using var equivalent = Package(List, original.Replace("xmlns:loext=", "xmlns:alias=", StringComparison.Ordinal).Replace(" loext:num-list-format=", " alias:num-list-format=", StringComparison.Ordinal)
            .Replace("style:num-format=\"1\"", "style:num-format=\"1\" style:num-prefix=\"ignored%1\" text:display-levels=\" +0009 \"", StringComparison.Ordinal), "");
        Assert.Equal(await ConvertBytes(first), await ConvertBytes(equivalent));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InlineTokensAndRepeatedBoundValuesRefundEveryAdmissionAndCancellation(bool cancel)
    {
        var picture = string.Concat(Enumerable.Repeat("%1%/", 40)) + "%2%";
        var definitions = "<text:list-style style:name=\"N\">" + Level("%1%", "I", 1, "") + Level(picture, "a", 2, "") + "</text:list-style>";
        using var input = Package("<text:list text:style-name=\"N\"><text:list-item text:start-value=\"123\"><text:p>parent</text:p><text:list>" + Item + "</text:list></text:list-item></text:list>", definitions, "");
        await ConversionAdmissionAssertions.SweepAsync(input.ToArray(), static (source, output, budget, sink, token) =>
            TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, token),
            cancel, 16 * 1024 * 1024);
    }

    private static string Style(string picture, string format, int level, string attributes) => "<text:list-style style:name=\"N\">" + Level(picture, format, level, attributes) + "</text:list-style>";
    private static string Level(string picture, string format, int level, string attributes) => "<text:list-level-style-number xmlns:loext=\"" + Loext + "\" text:level=\"" + level + "\" style:num-format=\"" + format + "\" loext:num-list-format=\"" + SecurityElement.Escape(picture) + "\"" + attributes + "/>";
    private static IReadOnlyList<string?> Labels(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        return DocumentNumbering.Labels(Read(zip, "word/document.xml"), Read(zip, "word/numbering.xml"));
    }
    private static async Task Failure(Stream input, ConversionFailure failure)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(failure, error.Failure); Assert.Equal(0, budget.Current);
    }
}
