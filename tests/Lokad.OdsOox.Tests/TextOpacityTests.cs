using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class TextOpacityTests
{
    private const string Loext = "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";

    [Theory]
    [InlineData("0%", 0)] [InlineData("100%", 100000)] [InlineData("50%", 50000)]
    [InlineData(".5%", 500)] [InlineData("99.%", 99000)] [InlineData("0.001%", 1)]
    [InlineData("000050.00000%", 50000)] [InlineData("-0.0000%", 0)]
    public async Task ExactOpacityKeepsItsColorAndNativeTransparency(string value, int expected)
    {
        using var input = Source(value, false);
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        { Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "keep", color = "FF0000", opacity = expected } }))); });
    }

    [Theory]
    [InlineData("0%", 100000)] [InlineData("50%", 50000)] [InlineData("100%", 100000)]
    public async Task AutomaticColorKeepsItsSentinelAndPartialOpacity(string value, int expected)
    {
        using var input = Source(value, true);
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
        {
            Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(
                new[] { new { text = "keep", color = "auto", opacity = expected } })));
            using var zip = ZipFile.OpenRead(path);
            foreach (var part in new[] { "word/document.xml", "word/styles.xml" })
            {
                var selectors = TextDocumentConversionTests.Read(zip, part).Descendants(W14 + "schemeClr")
                    .Where(color => (string?)color.Attribute(W14 + "val") == "phClr").ToArray();
                Assert.NotEmpty(selectors);
                Assert.All(selectors, selector =>
                {
                    if (expected == 100000) { Assert.Empty(selector.Elements()); }
                    else { Assert.Equal("50000", (string?)Assert.Single(selector.Elements(W14 + "alpha")).Attribute(W14 + "val")); }
                });
            }
        });
    }

    [Fact]
    public async Task LocalRgbSelectsTheFixedFillInsideAnAutomaticParagraph()
    {
        const string text = """
            <text:p>before <text:span text:style-name="Fixed">scarlet <text:span text:style-name="Auto">automatic</text:span> crimson</text:span> after</text:p>
            """;
        var styles = $"""
            <style:style style:name="Fixed" style:family="text"><style:text-properties xmlns:loext="{Loext}" fo:color="#A00040" loext:opacity="50%"/></style:style>
            <style:style style:name="Auto" style:family="text"><style:text-properties style:use-window-font-color="true"/></style:style>
            """;
        const string defaults = """
            <office:styles><style:default-style style:family="paragraph"><style:text-properties style:use-window-font-color="true"/></style:default-style></office:styles>
            """;
        using var input = TextDocumentConversionTests.Package(text, styles, defaults);
        var intent = JsonSerializer.SerializeToElement(new[]
        {
            new { text = "before", color = "auto", opacity = 100000 },
            new { text = "scarlet", color = "A00040", opacity = 50000 },
            new { text = "automatic", color = "auto", opacity = 50000 },
            new { text = "crimson", color = "A00040", opacity = 50000 },
            new { text = "after", color = "auto", opacity = 100000 }
        });
        await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
            Assert.Empty(RunFormattingExpectations.Check(path, intent)));
    }

    [Theory]
    [InlineData("-1%", ConversionFailure.InvalidInput)] [InlineData("101%", ConversionFailure.InvalidInput)]
    [InlineData("+50%", ConversionFailure.InvalidInput)] [InlineData("NaN%", ConversionFailure.InvalidInput)]
    [InlineData("1e1%", ConversionFailure.InvalidInput)] [InlineData("50", ConversionFailure.InvalidInput)]
    [InlineData("12.3456%", ConversionFailure.UnsupportedInput)] [InlineData("0.00000000000000000000000000001%", ConversionFailure.UnsupportedInput)]
    public async Task MalformedAndUnrepresentableOpacityNeverRoundsOrBecomesLossySuccess(string value, ConversionFailure expected)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source(value, false); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(expected, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Fact]
    public async Task MissingOpacityIntentStillRejectsAnInjectedTranslucentFill()
    {
        using var input = Source("50%", false); var bytes = await TextDocumentConversionTests.ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(bytes, path => Assert.NotEmpty(RunFormattingExpectations.Check(path,
            JsonSerializer.SerializeToElement(new[] { new { text = "keep", color = "FF0000" } }))));
    }

    [Theory]
    [InlineData("legacy")] [InlineData("prefix")] [InlineData("mixed")]
    public async Task NamespaceAndLiteralEquivalentsKeepOneCompiledMeaning(string spelling)
    {
        using var input = Source("50%", false); var original = await TextDocumentConversionTests.ConvertBytes(input); input.Position = 0;
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            const string part = "content.xml"; var xml = TextDocumentConversionTests.Read(zip, part); XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            var properties = xml.Descendants(style + "text-properties").Single();
            if (spelling == "legacy") { properties.Attribute(XName.Get("opacity", Loext))?.Remove(); }
            if (spelling is "legacy" or "mixed") { properties.SetAttributeValue(XName.Get("opacity", "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0"), spelling == "mixed" ? "75%" : "000050.00000%"); }
            else { properties.SetAttributeValue(XNamespace.Xmlns + "other", Loext); properties.Attribute(XNamespace.Xmlns + "loext")?.Remove(); }
            zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
        }
        input.Position = 0; Assert.Equal(original, await TextDocumentConversionTests.ConvertBytes(input));
    }

    [Fact]
    public async Task APreferredOpacityDoesNotHideAMalformedLegacyDeclaration()
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Source("50%", false);
            using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
            {
                const string part = "content.xml"; var xml = TextDocumentConversionTests.Read(zip, part); XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
                xml.Descendants(style + "text-properties").Single().SetAttributeValue(XName.Get("opacity", "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0"), "NaN%");
                zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream);
            }
            input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task NumberingOpacityRequiresAnExplicitlyBoundForeground(bool bound)
    {
        var textProperties = "<style:text-properties xmlns:loext=\"" + Loext + "\" loext:opacity=\"25%\"" + (bound ? " fo:color=\"#FF0000\" style:use-window-font-color=\"false\"" : "") + "/>";
        var definition = "<office:styles><text:list-style style:name=\"L\"><text:list-level-style-number text:level=\"1\" style:num-format=\"1\"><style:list-level-properties text:space-before=\"0.2in\" text:min-label-width=\"0.2in\"/>" + textProperties + "</text:list-level-style-number></text:list-style></office:styles>";
        using var input = TextDocumentConversionTests.Package("<text:list text:style-name=\"L\"><text:list-item><text:p>keep</text:p></text:list-item></text:list>", "", definition);
        if (bound)
        {
            await DocumentOutputAssertions.Inspect(await TextDocumentConversionTests.ConvertBytes(input), path =>
            {
                using var zip = ZipFile.OpenRead(path); var errors = new List<string>(); var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true) ?? throw new InvalidDataException();
                var part = DocumentPackage.RelatedPart(zip, main, "numbering", errors, true) ?? throw new InvalidDataException(); var xml = TextDocumentConversionTests.Read(zip, part);
                Assert.Empty(errors); var values = xml.Descendants(W14 + "alpha").ToArray(); Assert.NotEmpty(values);
                Assert.All(values, alpha => Assert.Equal("75000", alpha.Attribute(W14 + "val")?.Value));
            });
        }
        else
        {
            using var budget = new TrackingBudget(32 * 1024 * 1024); using var output = new MemoryStream();
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Contains("bound foreground", error.Message); Assert.Equal(0, budget.Current);
            input.Position = 0; using var lossy = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            await TextDocumentConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
            Assert.Contains(sink.Diagnostics, d => d.Message.Contains("bound foreground", StringComparison.Ordinal)); Assert.Equal(0, budget.Current);
            await DocumentOutputAssertions.Inspect(lossy.ToArray(), path => { using var zip = ZipFile.OpenRead(path); Assert.Empty(TextDocumentConversionTests.Read(zip, "word/numbering.xml").Descendants(W14 + "textFill")); });
        }
    }

    private static MemoryStream Source(string opacity, bool automatic) => TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>",
        "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties xmlns:loext=\"" + Loext + "\" fo:color=\"#FF0000\" style:use-window-font-color=\"" + (automatic ? "true" : "false") + "\" loext:opacity=\"" + opacity + "\"/></style:style>", "");
}
