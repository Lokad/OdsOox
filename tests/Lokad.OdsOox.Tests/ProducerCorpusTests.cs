using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ProducerCorpusTests
{
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "fixtures", "producer");
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    public static IEnumerable<object[]> Sources()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Corpus, "corpus.json")));
        foreach (var entry in manifest.RootElement.GetProperty("cases").EnumerateArray())
        {
            yield return [entry.GetProperty("source").GetString() ?? throw new InvalidDataException()];
        }
    }

    public static IEnumerable<object[]> Policies()
    {
        foreach (var source in Sources())
        {
            yield return [source[0], UnsupportedContentHandling.Strict];
            yield return [source[0], UnsupportedContentHandling.AllowLossy];
        }
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void OriginalPackagesKeepEveryProducerPartAndTheIndependentlyAuthoredContent(string name)
    {
        var entry = Entry(name);
        Assert.Equal(entry.GetProperty("sha256").GetString()?.ToUpperInvariant(), Sha(Path.Combine(Corpus, name)));
        using var zip = ZipFile.OpenRead(Path.Combine(Corpus, name));
        var parts = entry.GetProperty("parts").EnumerateArray().ToArray();
        Assert.Equal(parts.Select(part => part.GetProperty("name").GetString()), zip.Entries.Select(part => part.FullName));
        foreach (var part in parts)
        {
            var actual = zip.GetEntry(part.GetProperty("name").GetString() ?? throw new InvalidDataException()) ?? throw new InvalidDataException();
            using var stream = actual.Open();
            Assert.Equal(part.GetProperty("bytes").GetInt64(), actual.Length);
            Assert.Equal(part.GetProperty("sha256").GetString()?.ToUpperInvariant(), Convert.ToHexString(SHA256.HashData(stream)));
        }
        Assert.All(new[] { "manifest.rdf", "settings.xml", "meta.xml", "Thumbnails/thumbnail.png", "Configurations2/" }, part => Assert.NotNull(zip.GetEntry(part)));
        var content = Read(zip, "content.xml");
        Assert.Equal(entry.GetProperty("odfVersion").GetString(), (string?)content.Root?.Attribute(Office + "version"));
        using var expectations = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Corpus, "expectations.json")));
        var spreadsheet = entry.GetProperty("family").GetString() == "calc";
        var intent = expectations.RootElement.GetProperty(spreadsheet ? "spreadsheets" : "documents").GetProperty(entry.GetProperty("intent").GetString() ?? throw new InvalidDataException());
        if (spreadsheet)
        {
            CheckSourceCells(content, intent);
            XNamespace config = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";
            var settings = Read(zip, "settings.xml").Descendants(config + "config-item").ToArray();
            foreach (var nameOfFlag in new[] { "AutoCalculate", "ShowGrid", "ShowZeroValues", "HasColumnRowHeaders", "HasSheetTabs", "IsOutlineSymbolsSet" })
            {
                var flag = Assert.Single(settings, item => (string?)item.Attribute(config + "name") == nameOfFlag);
                Assert.Equal("boolean", (string?)flag.Attribute(config + "type"));
                Assert.Equal("true", flag.Value);
            }
        }
        else
        {
            var paragraphs = content.Descendants(Text + "p").ToArray();
            Assert.Equal(intent.GetProperty("paragraphs").EnumerateArray().Select(value => value.GetString()), paragraphs.Select(paragraph => paragraph.Value));
            XNamespace style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
            XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
            var title = content.Descendants(style + "style").Single(item => (string?)item.Attribute(style + "name") == (string?)paragraphs[0].Attribute(Text + "style-name"));
            Assert.Equal("bold", (string?)title.Element(style + "text-properties")?.Attribute(fo + "font-weight"));
            XNamespace config = "urn:oasis:names:tc:opendocument:xmlns:config:1.0";
            var settings = Read(zip, "settings.xml").Descendants(config + "config-item").ToArray();
            foreach (var (flagName, value) in new[] { ("InBrowseMode", "false"), ("LoadReadonly", "false"), ("AddExternalLeading", "true"), ("MsWordUlTrailSpace", "false"), ("DoNotJustifyLinesWithManualBreak", "false"), ("AdjustTableLineHeightsToGridHeight", "true") })
            {
                var flag = Assert.Single(settings, item => (string?)item.Attribute(config + "name") == flagName);
                Assert.Equal("boolean", (string?)flag.Attribute(config + "type"));
                Assert.Equal(value, flag.Value);
            }
        }
        XNamespace fontStyle = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
        var sourceStyles = Read(zip, "styles.xml");
        var defaultFont = (string?)sourceStyles.Descendants(fontStyle + "default-style").Single(node => (string?)node.Attribute(fontStyle + "family") == (spreadsheet ? "table-cell" : "paragraph"))
            .Element(fontStyle + "text-properties")?.Attribute(fontStyle + "font-name");
        Assert.Equal(spreadsheet ? "Arial" : "Times New Roman", defaultFont);
        var face = Assert.Single(sourceStyles.Descendants(fontStyle + "font-face"), node => (string?)node.Attribute(fontStyle + "name") == defaultFont);
        Assert.Equal(spreadsheet ? "swiss" : "roman", (string?)face.Attribute(fontStyle + "font-family-generic"));
        Assert.Equal("variable", (string?)face.Attribute(fontStyle + "font-pitch"));
        if (!spreadsheet)
        {
            XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
            var textProperties = sourceStyles.Descendants(fontStyle + "default-style").Single(node => (string?)node.Attribute(fontStyle + "family") == "paragraph").Element(fontStyle + "text-properties");
            Assert.Equal("12pt", (string?)textProperties?.Attribute(fontStyle + "font-size-complex"));
            Assert.Equal("10.5pt", (string?)textProperties?.Attribute(fontStyle + "font-size-asian"));
            var pagination = sourceStyles.Descendants(fontStyle + "default-style").Single(node => (string?)node.Attribute(fontStyle + "family") == "paragraph").Element(fontStyle + "paragraph-properties");
            Assert.Equal("2", (string?)pagination?.Attribute(fo + "orphans")); Assert.Equal("2", (string?)pagination?.Attribute(fo + "widows"));
            XNamespace svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
            foreach (var (property, alias, family) in new[] { ("font-name-asian", "NSimSun", "NSimSun"), ("font-name-complex", "Lucida Sans1", "'Lucida Sans'") })
            {
                Assert.Equal(alias, (string?)textProperties?.Attribute(fontStyle + property));
                Assert.Equal(family, (string?)sourceStyles.Descendants(fontStyle + "font-face").Single(node => (string?)node.Attribute(fontStyle + "name") == alias).Attribute(svg + "font-family"));
            }
            foreach (var (propertyName, value) in new[] { (fo + "language", "en"), (fo + "country", "US"), (fontStyle + "language-asian", "zh"), (fontStyle + "country-asian", "CN"), (fontStyle + "language-complex", "hi"), (fontStyle + "country-complex", "IN") })
            { Assert.Equal(value, (string?)textProperties?.Attribute(propertyName)); }
        }
        var metadata = Read(zip, "meta.xml");
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        XNamespace meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
        var properties = intent.GetProperty("properties");
        Assert.Equal(properties.GetProperty("title").GetString(), metadata.Descendants(dc + "title").Single().Value);
        Assert.Equal(properties.GetProperty("initialCreator").GetString(), metadata.Descendants(meta + "initial-creator").Single().Value);
        Assert.Equal(properties.GetProperty("description").GetString(), metadata.Descendants(dc + "description").Single().Value);
    }

    [Theory]
    [MemberData(nameof(Policies))]
    public async Task ProducerAcceptanceAndContentQualificationAreReportedSeparately(string name, UnsupportedContentHandling policy)
    {
        var entry = Entry(name);
        var target = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (name.EndsWith(".ods", StringComparison.Ordinal) ? ".xlsx" : ".docx"));
        try
        {
            var result = await ProducerCorpus.ObserveAsync(Path.Combine(Corpus, name), Path.Combine(Corpus, "expectations.json"),
                entry.GetProperty("intent").GetString() ?? throw new InvalidDataException(), target, policy);
            Assert.True(result.BorrowedStreamsLeftOpen);
            Assert.True(result.MemoryRefunded);
            Assert.Equal(entry.GetProperty("sha256").GetString()?.ToUpperInvariant(), result.InputSha256);
            if (policy == UnsupportedContentHandling.AllowLossy)
            {
                Assert.True(result.ConversionSucceeded);
                Assert.True(result.Qualified);
                Assert.Null(result.Failure);
                Assert.NotNull(result.OutputSha256);
                Assert.Empty(result.TargetValidationErrors ?? throw new InvalidDataException());
                Assert.Empty(result.ContentDifferences ?? throw new InvalidDataException());
                var thumbnail = entry.GetProperty("parts").EnumerateArray()
                    .Single(part => part.GetProperty("name").GetString() == "Thumbnails/thumbnail.png");
                PackageThumbnailTests.AssertThumbnail(target, thumbnail.GetProperty("sha256").GetString()?.ToUpperInvariant()
                    ?? throw new InvalidDataException("The corpus thumbnail has no digest."));
                Assert.NotEmpty(result.Diagnostics);
                Assert.All(result.Diagnostics, diagnostic => Assert.Equal(ConversionDiagnosticSeverity.Warning, diagnostic.Severity));
                if (entry.GetProperty("family").GetString() == "writer")
                {
                    Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Message == "Outline numbering definitions above level nine have no native DOCX mapping and are omitted.");
                }
                return;
            }
            Assert.False(result.ConversionSucceeded);
            Assert.False(result.Qualified);
            Assert.Null(result.OutputSha256);
            Assert.Null(result.TargetValidationErrors);
            Assert.Null(result.ContentDifferences);
            var failure = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Severity == ConversionDiagnosticSeverity.Error);
            Assert.Equal(UnsupportedContentHandling.Strict, policy);
            Assert.Equal(nameof(ConversionFailure.UnsupportedContent), result.Failure);
            Assert.Equal(ConversionDiagnosticCode.UnsupportedContent, failure.Code);
            Assert.Equal("settings.xml", failure.Part);
            Assert.Single(result.Diagnostics);
        }
        finally { File.Delete(target); }
    }

    [Fact]
    public async Task CompleteConversionAndWrongIntentExerciseBothQualificationOutcomes()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "fixtures", "input", "typed.ods");
        var expectations = Path.Combine(AppContext.BaseDirectory, "fixtures", "expectations.json");
        foreach (var intent in new[] { "typed", "date-style" })
        {
            var target = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                var result = await ProducerCorpus.ObserveAsync(source, expectations, intent, target, UnsupportedContentHandling.Strict);
                Assert.True(result.ConversionSucceeded);
                Assert.Null(result.Failure);
                Assert.Empty(result.TargetValidationErrors ?? throw new InvalidDataException());
                Assert.NotNull(result.OutputSha256);
                PackageThumbnailTests.AssertThumbnail(target, null);
                Assert.Equal(intent == "typed", result.Qualified);
                var differences = result.ContentDifferences ?? throw new InvalidDataException();
                if (intent == "typed") { Assert.Empty(differences); }
                else { Assert.NotEmpty(differences); }
            }
            finally { File.Delete(target); }
        }
    }

    [Fact]
    public async Task AnEmptyStudyCannotProduceAnApparentlyQualifiedReport()
    {
        var manifest = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        var output = Path.ChangeExtension(manifest, ".study");
        try
        {
            await File.WriteAllTextAsync(manifest, "{\"cases\":[]}");
            await Assert.ThrowsAsync<InvalidDataException>(() => ProducerCorpus.StudyAsync(manifest, output));
            Assert.False(Directory.Exists(output));
        }
        finally { File.Delete(manifest); }
    }

    private static JsonElement Entry(string name)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Corpus, "corpus.json")));
        return document.RootElement.GetProperty("cases").EnumerateArray().Single(entry => entry.GetProperty("source").GetString() == name).Clone();
    }

    // A reader for these two tiny source tables, independent of the converter's ODF parser.
    private static void CheckSourceCells(XDocument content, JsonElement intent)
    {
        var table = Assert.Single(content.Descendants(Table + "table"));
        Assert.Equal(intent.GetProperty("sheet").GetString(), (string?)table.Attribute(Table + "name"));
        var cells = new Dictionary<string, XElement>();
        var row = 1;
        foreach (var sourceRow in table.Descendants(Table + "table-row"))
        {
            var column = 1;
            foreach (var cell in sourceRow.Elements(Table + "table-cell"))
            {
                var repeat = (int?)cell.Attribute(Table + "number-columns-repeated") ?? 1;
                if (cell.Attribute(Office + "value-type") is not null || cell.Attribute(Table + "formula") is not null)
                {
                    Assert.Equal(1, repeat);
                    Assert.InRange(column, 1, 4);
                    cells.Add(((char)('A' + column - 1)).ToString() + row, cell);
                }
                column += repeat;
            }
            row += (int?)sourceRow.Attribute(Table + "number-rows-repeated") ?? 1;
        }
        var expected = intent.GetProperty("cells").EnumerateObject().ToArray();
        Assert.Equal(expected.Length, cells.Count);
        foreach (var item in expected)
        {
            var cell = cells[item.Name];
            var text = item.Value.GetProperty("type").GetString() == "string";
            Assert.Equal(text ? "string" : "float", (string?)cell.Attribute(Office + "value-type"));
            Assert.Equal(item.Value.GetProperty("value").GetString(), text ? cell.Value : (string?)cell.Attribute(Office + "value"));
            Assert.Equal(item.Value.TryGetProperty("sourceFormula", out var formula) ? formula.GetString() : null, (string?)cell.Attribute(Table + "formula"));
        }
    }

    private static XDocument Read(ZipArchive zip, string name)
    {
        using var stream = (zip.GetEntry(name) ?? throw new InvalidDataException()).Open();
        return XDocument.Load(stream);
    }

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
