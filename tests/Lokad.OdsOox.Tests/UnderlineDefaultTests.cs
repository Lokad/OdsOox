using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class UnderlineDefaultTests
{
    [Theory]
    [InlineData(false, "style:text-underline-width=\"auto\"")]
    [InlineData(true, "style:text-underline-width=\"auto\"")]
    [InlineData(false, "style:text-underline-color=\"font-color\"")]
    [InlineData(true, "style:text-underline-color=\"font-color\"")]
    [InlineData(false, "style:text-underline-width=\"auto\" style:text-underline-color=\"font-color\"")]
    [InlineData(true, "style:text-underline-width=\"auto\" style:text-underline-color=\"font-color\"")]
    public async Task ExplicitNativeDefaultsKeepInheritedUnderlineTypeAndCurrentTextFormatting(bool document, string properties)
    {
        using var input = Source(document, properties, false); using var baseline = Source(document, "", false);
        var actual = await Convert(document, input); Assert.Equal(await Convert(document, baseline), actual);
        await Inspect(document, actual);
    }

    [Theory]
    [InlineData("width", "")] [InlineData("width", "AUTO")] [InlineData("width", "dash")]
    [InlineData("width", "0")] [InlineData("width", "+0")] [InlineData("width", "++1")]
    [InlineData("width", "-1")] [InlineData("width", "0pt")] [InlineData("width", "-1pt")]
    [InlineData("width", "+1pt")] [InlineData("width", "1em")] [InlineData("width", "1e2%")]
    [InlineData("width", "+1%")] [InlineData("width", "1.5")]
    [InlineData("color", "")] [InlineData("color", "auto")] [InlineData("color", "Font-color")]
    [InlineData("color", "#fff")] [InlineData("color", "#FF0011AA")] [InlineData("color", "#00zz00")]
    public async Task MalformedKnownPropertiesFailInUnusedStylesUnderBothPolicies(string name, string value)
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(document, "style:text-underline-" + name + "=\"" + value + "\"", true);
                using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
                var error = await Assert.ThrowsAsync<ConversionException>(() => Run(document, input, output, policy, budget, sink));
                Assert.Equal(ConversionFailure.InvalidInput, error.Failure); Assert.Equal("styles.xml", error.Diagnostic.Part); Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current);
            }
        }
    }

    [Theory]
    [InlineData("width", "normal")] [InlineData("width", "bold")] [InlineData("width", "thin")]
    [InlineData("width", "medium")] [InlineData("width", "thick")] [InlineData("width", "+001")]
    [InlineData("width", "9999999999999999999999999999999999999999999999")]
    [InlineData("width", "0.00000001pt")] [InlineData("width", "1px")]
    [InlineData("width", "-100%")] [InlineData("width", "0%")]
    [InlineData("color", "#112233")] [InlineData("color", "#00ff00")]
    public async Task ValidSeparatePaintAndThicknessStillRequireLossPermissionEvenWhenColorsCurrentlyMatch(string name, string value)
    {
        var families = name == "color" || value == "bold" ? new[] { false } : new[] { false, true };
        foreach (var document in families)
        {
            using var input = Source(document, "style:text-underline-" + name + "=\"" + value + "\"", false);
            using var rejected = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            var error = await Assert.ThrowsAsync<ConversionException>(() => Run(document, input, rejected, UnsupportedContentHandling.Strict, budget, sink));
            Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current); input.Position = 0;
            using var output = new MemoryStream(); var warnings = new SpreadsheetConversionTests.DiagnosticSink();
            await Run(document, input, output, UnsupportedContentHandling.AllowLossy, budget, warnings);
            Assert.Contains("underline-" + name, Assert.Single(warnings.Diagnostics).Message, StringComparison.Ordinal); Assert.Equal(0, budget.Current);
            using var baseline = Source(document, "", false); Assert.Equal(await Convert(document, baseline), output.ToArray());
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AliasSpellingAttributeOrderAndXmlWhitespaceKeepExactNativeBytes(bool document)
    {
        using var a = Source(document, "style:text-underline-width=\"auto\" style:text-underline-color=\"font-color\"", false);
        using var b = Source(document, "xmlns:u=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" u:text-underline-color=\" &#x9;font-color&#xD; \" u:text-underline-width=\" auto \"", false);
        Assert.Equal(await Convert(document, a), await Convert(document, b));
    }

    [Theory]
    [InlineData("print-headers.ods.xml")] [InlineData("comments.ods.xml")] [InlineData("conditional.ods.xml")]
    [InlineData("headers.odt.xml")] [InlineData("notes.odt.xml")] [InlineData("document-comments.odt.xml")]
    [InlineData("list-labels.odt.xml")] [InlineData("inline-list-labels.odt.xml")]
    public async Task SharedReadersRetainExistingHeadersNotesCommentsAndConditionalFormatting(string source)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(source); using var input = new MemoryStream(); input.Write(fixture.Input);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0"; var changed = 0;
            foreach (var part in new[] { "content.xml", "styles.xml" })
            {
                if (zip.GetEntry(part) is not { } entry) { continue; }
                XDocument xml; using (var stream = entry.Open()) { xml = XDocument.Load(stream, LoadOptions.PreserveWhitespace); }
                foreach (var properties in xml.Descendants(style + "text-properties"))
                { properties.SetAttributeValue(style + "text-underline-width", "auto"); properties.SetAttributeValue(style + "text-underline-color", "font-color"); changed++; }
                entry.Delete(); using var write = zip.CreateEntry(part).Open(); xml.Save(write, SaveOptions.DisableFormatting);
            }
            Assert.True(changed > 0);
        }
        input.Position = 0; Assert.Equal(fixture.Output, await Convert(source.EndsWith(".odt.xml", StringComparison.Ordinal), input));
    }

    private static MemoryStream Source(bool document, string properties, bool unused)
    {
        var definitions = "<office:styles><style:style style:name=\"Parent\" style:family=\"text\"><style:text-properties fo:font-family=\"Arial\" fo:font-size=\"12pt\" fo:color=\"#112233\" style:text-underline-style=\"solid\" " + properties
            + "/></style:style><style:style style:name=\"Child\" style:family=\"text\" style:parent-style-name=\"Parent\"><style:text-properties fo:font-size=\"20pt\" style:text-underline-type=\"double\"/></style:style></office:styles>";
        var paragraph = unused ? "<text:p>keep</text:p>" : "<text:p><text:span text:style-name=\"Child\">keep</text:span></text:p>";
        return document ? TextDocumentConversionTests.Package(paragraph, "", definitions)
            : SpreadsheetStyleTests.Package(definitions, "", "<table:table table:name=\"Sheet\"><table:table-row><table:table-cell office:value-type=\"string\">" + paragraph + "</table:table-cell></table:table-row></table:table>");
    }
    private static async Task Inspect(bool document, byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (document ? ".docx" : ".xlsx"));
        try
        {
            await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path));
            if (document)
            { Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text = "keep", underline = "double", underlineColor = "font-color", size = 40, color = "112233" } }))); }
            else
            { Assert.Empty(FontExpectations.Check(path, JsonSerializer.SerializeToElement(new { sheet = "Sheet", fontFaces = new[] { new { cell = "A1", text = "keep", underline = "double", size = 20, color = "FF112233" } } }), false)); }
            using var zip = ZipFile.OpenRead(path); XNamespace n = document ? TextDocumentConversionTests.W : SpreadsheetPrintTests.S;
            var part = SpreadsheetConversionTests.ReadXml(zip, document ? "word/document.xml" : "xl/worksheets/sheet1.xml");
            Assert.Equal("keep", Assert.Single(part.Descendants(n + "t")).Value);
        }
        finally { File.Delete(path); }
    }
    private static async Task<byte[]> Convert(bool document, MemoryStream input)
    { using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); await Run(document, input, output, UnsupportedContentHandling.Strict, budget, new SpreadsheetConversionTests.DiagnosticSink()); Assert.Equal(0, budget.Current); return output.ToArray(); }
    private static Task Run(bool document, Stream input, Stream output, UnsupportedContentHandling policy, IMemoryBudget budget, IConversionDiagnosticSink sink)
        => document ? TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None)
            : SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
}
