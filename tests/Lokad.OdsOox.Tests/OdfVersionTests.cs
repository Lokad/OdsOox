using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class OdfVersionTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";

    [Theory]
    [InlineData("metadata.ods.xml", "features/expectations.json", "spreadsheet-metadata")]
    [InlineData("metadata.odt.xml", "expectations.json", "metadata")]
    [InlineData("views.ods.xml", "features/expectations.json", "views")]
    [InlineData("print-headers.ods.xml", "features/expectations.json", "print-headers")]
    [InlineData("settings.odt.xml", "features/settings-expectations.json", "settings")]
    [InlineData("languages.odt.xml", "features/language-expectations.json", "languages")]
    [InlineData("script-fonts.odt.xml", "features/script-font-expectations.json", "script-fonts")]
    [InlineData("complex-formatting.odt.xml", "features/complex-formatting-expectations.json", "complex-formatting")]
    [InlineData("asian-formatting.odt.xml", "features/asian-formatting-expectations.json", "asian-formatting")]
    [InlineData("relative-font-sizes.odt.xml", "features/relative-font-size-expectations.json", "relative-font-sizes")]
    [InlineData("paragraph-pagination.odt.xml", "features/paragraph-pagination-expectations.json", "paragraph-pagination")]
    [InlineData("contextual-spacing.odt.xml", "features/contextual-spacing-expectations.json", "contextual-spacing")]
    [InlineData("line-height.odt.xml", "features/line-height-expectations.json", "line-height")]
    [InlineData("paragraph-direction.odt.xml", "features/paragraph-direction-expectations.json", "paragraph-direction")]
    public async Task Odf14KeepsTheExistingNativeContentPropertiesStylesAndSettings(string name, string expectations, string intent)
    {
        var baseline = await FeatureFixtureSource.CreateAsync(name);
        using var input = Versioned(baseline.Input);
        using var output = new MemoryStream();
        var document = name.EndsWith(".odt.xml", StringComparison.Ordinal);
        await Convert(input, output, document, UnsupportedContentHandling.Strict);
        Assert.Equal(baseline.Output, output.ToArray());
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (document ? ".docx" : ".xlsx"));
        try
        {
            await File.WriteAllBytesAsync(path, output.ToArray());
            Assert.Empty(TargetValidation.Validate(path));
            Assert.Empty(ContentExpectations.CheckNative(path, Path.Combine(AppContext.BaseDirectory, "fixtures", expectations), intent));
        }
        finally { File.Delete(path); }
    }

    public static IEnumerable<object[]> ReadParts()
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var part in new[] { "META-INF/manifest.xml", "content.xml", "styles.xml", "meta.xml" })
            {
                yield return [document, part];
            }
        }
        yield return [false, "settings.xml"];
        yield return [true, "settings.xml"];
    }

    [Theory]
    [MemberData(nameof(ReadParts))]
    public async Task AnUnknownVersionInAnyReadPartFailsUnderEitherPolicy(bool document, string part)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            using var input = Minimal(document);
            Change(input, part, xml => (xml.Root ?? throw new InvalidDataException()).SetAttributeValue(
                (part == "META-INF/manifest.xml" ? Manifest : Office) + "version", "1.5"));
            await RejectVersion(input, document, policy, part);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.40")]
    [InlineData(" 1.4 ")]
    [InlineData("1.4.0")]
    [InlineData("9.9")]
    public async Task VersionMatchingDoesNotGuessOrTrimTheDeclaredVersion(string? version)
    {
        using var input = Minimal(false);
        Change(input, "META-INF/manifest.xml", xml => (xml.Root ?? throw new InvalidDataException()).SetAttributeValue(Manifest + "version", version));
        await RejectVersion(input, false, UnsupportedContentHandling.AllowLossy, "META-INF/manifest.xml");
    }

    [Fact]
    public async Task NewParagraphAttributesRequireLossPermissionAndKeepTheBodyText()
    {
        using var original = TextDocumentConversionTests.Package("<text:p text:style-name=\"P\">keep</text:p>",
            "<style:style style:name=\"P\" style:family=\"paragraph\"><style:paragraph-properties text:relative-tab-stop-position=\"true\"/></style:style>", "");
        using var input = Versioned(original.ToArray());
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("content.xml", Assert.Single(sink.Diagnostics).Part);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        await TextDocumentHeadingTests.Inspect(output.ToArray(), path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal("keep", TextDocumentConversionTests.Text(TextDocumentConversionTests.Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Fact]
    public async Task TheNewErrorScalarDomainIsNeverSilentlyCoercedInLossyMode()
    {
        using var original = SpreadsheetConversionTests.Package("<table:table table:name=\"Errors\"><table:table-column/><table:table-row><table:table-cell office:value-type=\"error\" office:string-value=\"#DIV/0!\"><text:p>#DIV/0!</text:p></table:table-cell></table:table-row></table:table>");
        using var input = Versioned(original.ToArray());
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, diagnostic.Code);
        Assert.Equal("content.xml", diagnostic.Part);
        Assert.Equal("Errors", diagnostic.Sheet);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Equal(0, budget.Current);
    }

    private static async Task RejectVersion(MemoryStream input, bool document, UnsupportedContentHandling policy, string part)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Run(input, output, document, policy, budget, sink));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(ConversionDiagnosticCode.UnsupportedVersion, diagnostic.Code);
        Assert.Equal(part, diagnostic.Part);
        Assert.True(input.CanRead);
        Assert.True(output.CanWrite);
        Assert.Equal(0, budget.Current);
    }

    private static async Task Convert(MemoryStream input, MemoryStream output, bool document, UnsupportedContentHandling policy)
    {
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await Run(input, output, document, policy, budget, sink);
        Assert.Empty(sink.Diagnostics);
        Assert.True(input.CanRead);
        Assert.True(output.CanWrite);
        Assert.Equal(0, budget.Current);
    }

    private static Task Run(Stream input, Stream output, bool document, UnsupportedContentHandling policy, IMemoryBudget budget, IConversionDiagnosticSink sink)
        => document ? TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None)
            : SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);

    private static MemoryStream Minimal(bool document)
    {
        using var source = document ? TextDocumentConversionTests.Package("<text:p>keep</text:p>", "", "<office:styles/>")
            : SpreadsheetViewTests.Input(SpreadsheetViewTests.Settings(""), 1, "<office:styles/>");
        if (document) { DocumentSettingsTests.AddSettings(source, ""); }
        MetadataTestPackages.WithMetadata(source, "<dc:title>keep</dc:title>");
        return Versioned(source.ToArray());
    }

    private static MemoryStream Versioned(byte[] bytes)
    {
        var input = new MemoryStream();
        input.Write(bytes);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            foreach (var entry in zip.Entries.Where(entry => entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).ToArray())
            {
                XDocument xml;
                using (var stream = entry.Open()) { xml = XDocument.Load(stream, LoadOptions.PreserveWhitespace); }
                var root = xml.Root ?? throw new InvalidDataException();
                root.SetAttributeValue((root.Name.Namespace == Manifest ? Manifest : Office) + "version", "1.4");
                if (root.Name.Namespace == Manifest)
                {
                    foreach (var file in root.Elements(Manifest + "file-entry").Where(file => (string?)file.Attribute(Manifest + "full-path") == "/"))
                    {
                        file.SetAttributeValue(Manifest + "version", "1.4");
                    }
                }
                Write(zip, entry.FullName, xml);
            }
        }
        input.Position = 0;
        return input;
    }

    private static void Change(MemoryStream input, string part, Action<XDocument> change)
    {
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry(part) ?? throw new InvalidDataException();
            XDocument xml;
            using (var stream = entry.Open()) { xml = XDocument.Load(stream, LoadOptions.PreserveWhitespace); }
            change(xml);
            Write(zip, part, xml);
        }
        input.Position = 0;
    }

    private static void Write(ZipArchive zip, string part, XDocument xml)
    {
        zip.GetEntry(part)?.Delete();
        using var stream = zip.CreateEntry(part).Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize });
        xml.Save(writer);
    }
}
