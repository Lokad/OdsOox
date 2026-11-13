using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentHeadingTests;
using static Lokad.OdsOox.Tests.TextDocumentTemporalTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentMetadataTests
{
    [Fact]
    public async Task AuthoredMetadataAndFieldsMatchIndependentPropertyGraphIntent()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "metadata.odt.xml"), source); using var input = File.OpenRead(source);
            await Inspect(await ConvertBytes(input), path => Assert.Empty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "metadata")));
        }
        finally { File.Delete(source); }
    }

    [Theory]
    [InlineData("authors")]
    [InlineData("custom-type")]
    [InlineData("custom-precision")]
    [InlineData("custom-value")]
    [InlineData("binding")]
    [InlineData("picture")]
    [InlineData("cache")]
    [InlineData("lock")]
    [InlineData("relationship")]
    [InlineData("custom-name")]
    [InlineData("statistics")]
    [InlineData("timestamp")]
    [InlineData("keywords")]
    [InlineData("link")]
    public async Task SchemaValidPropertyGraphAndFieldMutationsFailIndependentIntent(string mutation)
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures"); var source = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".odt");
        try
        {
            FixturePackaging.Create(Path.Combine(fixtures, "features", "metadata.odt.xml"), source); using var input = File.OpenRead(source); using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
            {
                var part = mutation is "authors" or "timestamp" or "keywords" or "relationship" ? "docProps/core.xml" : mutation.StartsWith("custom-", StringComparison.Ordinal) ? "docProps/custom.xml" : mutation == "statistics" ? "docProps/app.xml" : mutation == "link" ? "word/_rels/document.xml.rels" : "word/document.xml";
                var xml = Read(zip, part); XNamespace dc = Dc; XNamespace terms = "http://purl.org/dc/terms/";
                if (mutation == "authors") { xml.Root?.Element(dc + "creator")?.SetValue("Bob Last"); xml.Root?.Element(Core + "lastModifiedBy")?.SetValue("Alice Initial"); }
                else if (mutation == "custom-type") { var value = xml.Descendants(Vt + "bool").Single(); value.ReplaceWith(new XElement(Vt + "lpwstr", value.Value)); }
                else if (mutation == "custom-precision") { xml.Descendants(Vt + "r8").Single().Name = Vt + "r4"; }
                else if (mutation == "custom-value") { xml.Descendants(Vt + "r8").Single().Value = "2.71828"; }
                else if (mutation == "custom-name") { xml.Descendants(Custom + "property").Single(p => (string?)p.Attribute("name") == "Deadline").SetAttributeValue("name", "Other"); }
                else if (mutation == "statistics") { xml.Root?.Element(App + "Characters")?.SetValue("400"); xml.Root?.Element(App + "CharactersWithSpaces")?.SetValue("327"); }
                else if (mutation == "timestamp") { xml.Root?.Element(terms + "created")?.SetValue("2001-02-04T04:05:06Z"); }
                else if (mutation == "keywords") { xml.Root?.Element(Core + "keywords")?.SetValue("alpha; gamma"); }
                else if (mutation == "binding") { xml.Descendants(W + "instrText").First(c => c.Value.Contains("Client", StringComparison.Ordinal)).Value = " DOCPROPERTY \"Amount\" "; }
                else if (mutation == "picture") { var code = xml.Descendants(W + "instrText").First(c => c.Value.Contains("SAVEDATE", StringComparison.Ordinal)); code.Value = code.Value.Replace("MM", "mm", StringComparison.Ordinal); }
                else if (mutation == "cache") { xml.Descendants(W + "t").First(t => t.Value.Contains("Governed", StringComparison.Ordinal)).Value = "changed title"; }
                else if (mutation == "lock") { xml.Descendants(W + "fldChar").First(f => (string?)f.Attribute(W + "fldLock") == "1").SetAttributeValue(W + "fldLock", "0"); }
                else if (mutation == "link") { xml.Root?.Elements().Single(r => ((string?)r.Attribute("Type"))?.EndsWith("/hyperlink", StringComparison.Ordinal) == true).SetAttributeValue("Target", "https://example.invalid/changed"); }
                else
                {
                    xml.Root?.Element(dc + "title")?.SetValue("wrong graph destination"); part = "docProps/alternate.xml";
                    var relationships = Read(zip, "_rels/.rels"); var target = relationships.Root?.Elements().Single(r => ((string?)r.Attribute("Type"))?.EndsWith("/core-properties", StringComparison.Ordinal) == true);
                    target?.SetAttributeValue("Target", part); Write("_rels/.rels", relationships);
                    var types = Read(zip, "[Content_Types].xml"); XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
                    types.Root?.Add(new XElement(ct + "Override", new XAttribute("PartName", "/" + part), new XAttribute("ContentType", "application/vnd.openxmlformats-package.core-properties+xml"))); Write("[Content_Types].xml", types);
                }
                Write(part, xml);
                void Write(string name, XDocument document) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); document.Save(stream); }
            }
            await Inspect(bytes.ToArray(), path => Assert.NotEmpty(ContentExpectations.Check(path, Path.Combine(fixtures, "expectations.json"), "metadata")));
        }
        finally { File.Delete(source); }
    }

    [Fact]
    public async Task BuiltinPropertyFieldRepresentationCanUseReadonlyDocPropertyLookup()
    {
        using var input = WithMetadata(Package("<text:p><text:title>Title</text:title></text:p>", "", ""), "<dc:title>Title</dc:title>");
        using var intent = System.Text.Json.JsonDocument.Parse("""{"fields":[{"story":"body","paragraph":0,"offset":0,"operation":"TITLE","result":"Title"}]}""");
        using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = Read(zip, "word/document.xml"); xml.Descendants(W + "instrText").Single().Value = " DOCPROPERTY \"TITLE\" ";
            zip.GetEntry("word/document.xml")?.Delete(); using var stream = zip.CreateEntry("word/document.xml").Open(); xml.Save(stream);
        }
        await Inspect(bytes.ToArray(), path => Assert.Empty(FieldExpectations.Check(path, intent.RootElement)));
    }

    [Theory]
    [InlineData("2024-02-29T23:59:59.123456789Z")]
    [InlineData("2024-02-29T24:00:00Z")]
    [InlineData("-0001-02-03T00:00:00Z")]
    [InlineData("10000-02-03T00:00:00Z")]
    public async Task XmlMetadataTimestampsKeepLexicalPrecisionWithoutNativeDateCoercion(string value)
    {
        using var input = WithMetadata(Package("<text:p/>", "", ""), "<meta:creation-date>" + value + "</meta:creation-date>");
        await Inspect(await ConvertBytes(input), path =>
        { using var zip = ZipFile.OpenRead(path); XNamespace terms = "http://purl.org/dc/terms/"; Assert.Equal(value, Read(zip, "docProps/core.xml").Root?.Element(terms + "created")?.Value); });
    }

    internal const string Meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    internal const string Dc = "http://purl.org/dc/elements/1.1/";
    internal static readonly XNamespace Core = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    internal static readonly XNamespace Custom = "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
    internal static readonly XNamespace App = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    internal static readonly XNamespace Vt = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";

    internal static MemoryStream WithMetadata(MemoryStream input, string properties)
    {
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var manifest = Read(zip, "META-INF/manifest.xml"); XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            manifest.Root?.Add(new XElement(m + "file-entry", new XAttribute(m + "full-path", "meta.xml"), new XAttribute(m + "media-type", "text/xml")));
            zip.GetEntry("META-INF/manifest.xml")?.Delete(); using (var stream = zip.CreateEntry("META-INF/manifest.xml").Open()) { manifest.Save(stream); }
            using var metadata = zip.CreateEntry("meta.xml").Open();
            metadata.Write(Encoding.UTF8.GetBytes("<office:document-meta xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:dc=\"" + Dc + "\" xmlns:meta=\"" + Meta + "\" office:version=\"1.3\"><office:meta>" + properties + "</office:meta></office:document-meta>"));
        }
        input.Position = 0; return input;
    }

    [Fact]
    public async Task MetadataPropertiesKeepInitialAndLastAuthorsTimestampsKeywordsAndGenerator()
    {
        using var input = WithMetadata(Package("<text:p><text:title>different cached title</text:title>; <text:initial-creator>Initial</text:initial-creator>; <text:creator>Last</text:creator></text:p>", "", ""),
            "<dc:title> Title  世界 🧮 _x0041_ </dc:title><dc:subject>Subject</dc:subject><dc:description>Line 1&#13;Line 2</dc:description><dc:language>fr-FR</dc:language>"
            + "<meta:initial-creator>Initial</meta:initial-creator><dc:creator>Last</dc:creator><meta:creation-date>2001-02-03T04:05:06+02:00</meta:creation-date><dc:date>2024-02-29T12:13:14Z</dc:date>"
            + "<meta:print-date>2019-03-04T05:06:07Z</meta:print-date><meta:keyword>alpha</meta:keyword><meta:keyword>beta</meta:keyword><meta:editing-cycles>7</meta:editing-cycles><meta:generator>Authored Producer</meta:generator><meta:editing-duration>PT1H30M</meta:editing-duration>");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var core = Read(zip, "docProps/core.xml"); XNamespace dc = Dc; XNamespace terms = "http://purl.org/dc/terms/";
            Assert.Equal(" Title  世界 🧮 _x0041_ ", core.Root?.Element(dc + "title")?.Value); Assert.Equal("Initial", core.Root?.Element(dc + "creator")?.Value);
            Assert.Equal("Last", core.Root?.Element(Core + "lastModifiedBy")?.Value); Assert.Equal("Line 1\rLine 2", core.Root?.Element(dc + "description")?.Value);
            Assert.Equal("2001-02-03T04:05:06+02:00", core.Root?.Element(terms + "created")?.Value); Assert.Equal("alpha; beta", core.Root?.Element(Core + "keywords")?.Value);
            var app = Read(zip, "docProps/app.xml"); Assert.Equal("Authored Producer", app.Root?.Element(App + "Application")?.Value); Assert.Equal("90", app.Root?.Element(App + "TotalTime")?.Value);
            Assert.Equal(new[] { "TITLE \\* MERGEFORMAT", "AUTHOR \\* MERGEFORMAT", "LASTSAVEDBY \\* MERGEFORMAT" }, DocumentFields.Read(path).Values.Select(f => f.Instruction));
            Assert.Equal("different cached title", DocumentFields.Read(path).Values[0].Result);
        });
    }

    [Theory]
    [InlineData("string", " exact  世界 _x0041_ &#13;value ", "lpwstr", " exact  世界 _x0041_ \rvalue ")]
    [InlineData("boolean", "1", "bool", "1")]
    [InlineData("float", "+1.2345E+20", "r8", "+1.2345E+20")]
    [InlineData("float", "NaN", "r8", "NaN")]
    [InlineData("date", "2001-02-03T04:05:06Z", "filetime", "2001-02-03T04:05:06Z")]
    public async Task CustomPropertiesPreserveNamesTypesValuesAndBoundFields(string type, string value, string nativeType, string expected)
    {
        const string name = "Client &quot; West \\ 🧮";
        using var input = WithMetadata(Package("<text:p><text:user-defined text:name=\"" + name + "\" text:fixed=\"true\"> cached  value </text:user-defined></text:p>", "", ""),
            "<meta:user-defined meta:name=\"" + name + "\" meta:value-type=\"" + type + "\">" + value + "</meta:user-defined>");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var property = Assert.Single(Read(zip, "docProps/custom.xml").Descendants(Custom + "property"));
            Assert.Equal("Client \" West \\ 🧮", (string?)property.Attribute("name")); Assert.Equal(expected, property.Element(Vt + nativeType)?.Value);
            var field = Assert.Single(DocumentFields.Read(path).Values); Assert.True(field.Locked); Assert.Equal(" cached  value ", field.Result);
            Assert.Equal("DOCPROPERTY \"Client \\\" West \\\\ 🧮\" \\* MERGEFORMAT", field.Instruction);
        });
    }

    [Theory]
    [InlineData("creation-date", "CREATEDATE", false)]
    [InlineData("modification-date", "SAVEDATE", false)]
    [InlineData("print-date", "PRINTDATE", false)]
    [InlineData("creation-time", "CREATEDATE", true)]
    [InlineData("modification-time", "SAVEDATE", true)]
    [InlineData("print-time", "PRINTDATE", true)]
    public async Task MetadataTimestampsReuseScopedTemporalPictures(string kind, string operation, bool time)
    {
        using var input = WithMetadata(Package("<text:p><text:" + kind + " text:fixed=\"true\" style:data-style-name=\"D\">cached</text:" + kind + "></text:p>", Data(time ? "time" : "date", "D", time ? Clock : IsoDate, ""), ""), "<meta:creation-date>2001-02-03T04:05:06Z</meta:creation-date>");
        await Inspect(await ConvertBytes(input), path =>
        {
            var field = Assert.Single(DocumentFields.Read(path).Values); Assert.StartsWith(operation + " \\@ ", field.Instruction, StringComparison.Ordinal); Assert.True(field.Locked); Assert.Equal("cached", field.Result);
        });
    }

    [Theory]
    [InlineData("<meta:user-defined meta:name=\"X\" meta:value-type=\"boolean\">yes</meta:user-defined>")]
    [InlineData("<meta:user-defined meta:name=\"X\" meta:value-type=\"float\">Infinity</meta:user-defined>")]
    [InlineData("<meta:user-defined meta:name=\"X\" meta:value-type=\"date\">2023-02-29</meta:user-defined>")]
    [InlineData("<meta:user-defined meta:name=\"X\">one</meta:user-defined><meta:user-defined meta:name=\"X\">two</meta:user-defined>")]
    [InlineData("<meta:creation-date>2001-02-03</meta:creation-date>")]
    [InlineData("<meta:editing-duration>PT</meta:editing-duration>")]
    [InlineData("<meta:editing-cycles>-1</meta:editing-cycles>")]
    [InlineData("<dc:title>nested<dc:title/></dc:title>")]
    public async Task MalformedPropertiesFailAndRefund(string metadata)
    { using var input = WithMetadata(Package("<text:p/>", "", ""), metadata); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput); }

    [Theory]
    [InlineData("date", "2024-02-29")]
    [InlineData("time", "PT1H2M3S")]
    public async Task UnmappedCustomTemporalTypesRequireExplicitLossAndRetainLiteralMetadataAndCache(string type, string value)
    {
        using var input = WithMetadata(Package("<text:p><text:user-defined text:name=\"X\"> exact cached  value </text:user-defined></text:p>", "", ""), "<meta:user-defined meta:name=\"X\" meta:value-type=\"" + type + "\">" + value + "</meta:user-defined>");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); input.Position = 0; using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink(); await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None); Assert.NotEmpty(sink.Diagnostics); Assert.Equal(0, budget.Current);
        await Inspect(output.ToArray(), path =>
        {
            Assert.Empty(DocumentFields.Read(path).Values); using var zip = ZipFile.OpenRead(path); Assert.Equal(value, Read(zip, "docProps/custom.xml").Descendants(Vt + "lpwstr").Single().Value);
            Assert.Equal(" exact cached  value ", Text(Read(zip, "word/document.xml").Root ?? throw new InvalidDataException()));
        });
    }

    [Theory]
    [InlineData("<dc:title>first</dc:title><dc:title>second</dc:title>", "<text:title>cached</text:title>")]
    [InlineData("<meta:user-defined meta:name=\"Title\">custom</meta:user-defined>", "<text:user-defined text:name=\"Title\">cached</text:user-defined>")]
    [InlineData("<meta:user-defined meta:name=\"X\">upper</meta:user-defined><meta:user-defined meta:name=\"x\">lower</meta:user-defined>", "<text:user-defined text:name=\"x\">cached</text:user-defined>")]
    [InlineData("", "<text:user-defined text:name=\"Missing\">cached</text:user-defined>")]
    [InlineData("<meta:user-defined meta:name=\"\">value</meta:user-defined>", "<text:user-defined text:name=\"\">cached</text:user-defined>")]
    [InlineData("<meta:editing-duration>PT1M1S</meta:editing-duration>", "<text:editing-duration>cached</text:editing-duration>")]
    public async Task UnrepresentableOrAmbiguousPropertyBindingsCannotPassStrictly(string metadata, string field)
    { using var input = WithMetadata(Package("<text:p>" + field + "</text:p>", "", ""), metadata); await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent); }

    [Fact]
    public async Task PrintedByUsesACollisionFreeCustomPropertyAndStatisticsKeepWhitespaceMeaning()
    {
        using var input = WithMetadata(Package("<text:p><text:printed-by>Printer</text:printed-by></text:p>", "", ""), "<meta:printed-by>Printer</meta:printed-by><meta:user-defined meta:name=\"ODF Printed By\">authored</meta:user-defined><meta:document-statistic meta:word-count=\"17\" meta:character-count=\"100\" meta:non-whitespace-character-count=\"83\"/>");
        await Inspect(await ConvertBytes(input), path =>
        {
            using var zip = ZipFile.OpenRead(path); var properties = Read(zip, "docProps/custom.xml").Descendants(Custom + "property").ToDictionary(p => (string?)p.Attribute("name") ?? "");
            Assert.Equal("authored", properties["ODF Printed By"].Value); Assert.Equal("Printer", properties["ODF Printed By 2"].Value);
            Assert.Equal("DOCPROPERTY \"ODF Printed By 2\" \\* MERGEFORMAT", Assert.Single(DocumentFields.Read(path).Values).Instruction);
            var app = Read(zip, "docProps/app.xml"); Assert.Equal("100", app.Root?.Element(App + "CharactersWithSpaces")?.Value); Assert.Equal("83", app.Root?.Element(App + "Characters")?.Value);
        });
    }

    [Theory]
    [InlineData("office:date-value=\"2023-02-29\"")]
    [InlineData("office:boolean-value=\"yes\"")]
    [InlineData("office:value=\"Infinity\"")]
    [InlineData("office:boolean-value=\"true\" office:string-value=\"conflict\"")]
    public async Task InvalidTypedFieldValuesCannotHideBehindACorrectCache(string attributes)
    {
        using var input = WithMetadata(Package("<text:p><text:user-defined text:name=\"X\" " + attributes + ">cached</text:user-defined></text:p>", "", ""), "<meta:user-defined meta:name=\"X\">value</meta:user-defined>");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Fact]
    public async Task PropertyIntentComparesLargeRevisionIntegersWithoutFloatingPointRounding()
    {
        using var input = WithMetadata(Package("<text:p/>", "", ""), "<meta:editing-cycles>9007199254740992</meta:editing-cycles>");
        using var intent = System.Text.Json.JsonDocument.Parse("""{"properties":{"revision":"9007199254740992"}}""");
        using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
        await Inspect(bytes.ToArray(), path => Assert.Empty(PropertyExpectations.Check(path, intent.RootElement)));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = Read(zip, "docProps/core.xml"); xml.Root?.Element(Core + "revision")?.SetValue("9007199254740993");
            zip.GetEntry("docProps/core.xml")?.Delete(); using var stream = zip.CreateEntry("docProps/core.xml").Open(); xml.Save(stream);
        }
        await Inspect(bytes.ToArray(), path => Assert.NotEmpty(PropertyExpectations.Check(path, intent.RootElement)));
    }

    [Fact]
    public async Task PropertyIntentDoesNotRoundAwayTimestampFractionChanges()
    {
        using var input = WithMetadata(Package("<text:p/>", "", ""), "<meta:creation-date>2001-02-03T04:05:06.123456781Z</meta:creation-date>");
        using var intent = System.Text.Json.JsonDocument.Parse("""{"properties":{"created":"2001-02-03T04:05:06.123456781Z"}}""");
        using var bytes = new MemoryStream(); bytes.Write(await ConvertBytes(input));
        await Inspect(bytes.ToArray(), path => Assert.Empty(PropertyExpectations.Check(path, intent.RootElement)));
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var xml = Read(zip, "docProps/core.xml"); XNamespace terms = "http://purl.org/dc/terms/"; xml.Root?.Element(terms + "created")?.SetValue("2001-02-03T04:05:06.123456782Z");
            zip.GetEntry("docProps/core.xml")?.Delete(); using var stream = zip.CreateEntry("docProps/core.xml").Open(); xml.Save(stream);
        }
        await Inspect(bytes.ToArray(), path => Assert.NotEmpty(PropertyExpectations.Check(path, intent.RootElement)));
    }

    [Fact]
    public async Task MetadataPartRequiresXmlMediaType()
    {
        using var input = WithMetadata(Package("<text:p/>", "", ""), "<dc:title>Title</dc:title>");
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var manifest = Read(zip, "META-INF/manifest.xml"); XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            manifest.Root?.Elements().Single(e => (string?)e.Attribute(m + "full-path") == "meta.xml").SetAttributeValue(m + "media-type", "application/octet-stream");
            zip.GetEntry("META-INF/manifest.xml")?.Delete(); using var stream = zip.CreateEntry("META-INF/manifest.xml").Open(); manifest.Save(stream);
        }
        input.Position = 0; await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.InvalidInput);
    }

    [Theory]
    [InlineData("alpha; beta")]
    [InlineData("alpha, beta")]
    [InlineData("")]
    public async Task AmbiguousKeywordBoundariesRequireLossPermission(string value)
    {
        using var input = WithMetadata(Package("<text:p/>", "", ""), "<meta:keyword>" + value + "</meta:keyword>");
        await TextDocumentTableEdgeTests.Reject(input, ConversionFailure.UnsupportedContent);
    }

    [Fact]
    public async Task SpreadsheetMetadataRemainsDiagnosedUntilItsOwnPreservationPathExists()
    {
        using var source = SpreadsheetConversionTests.Package("<table:table table:name=\"Sheet\"><table:table-column/><table:table-row><table:table-cell/></table:table-row></table:table>");
        using var input = new MemoryStream(); source.CopyTo(input); input.Position = 0; WithMetadata(input, "<dc:title>Title</dc:title>");
        using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.Strict), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task RepeatedCustomFieldsReuseRetainedInstructionsWithoutAProcessingAllowance()
    {
        var peaks = new List<long>();
        foreach (var count in new[] { 1, 10000 })
        {
            using var input = WithMetadata(Package("<text:p>" + string.Concat(Enumerable.Repeat("<text:user-defined text:name=\"Client\">X</text:user-defined>", count)) + "</text:p>", "", ""), "<meta:user-defined meta:name=\"Client\">value</meta:user-defined>");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(8 * 1024 * 1024);
            await Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
            Assert.Equal(0, budget.Current); peaks.Add(budget.Peak);
        }
        Assert.InRange(peaks[1] - peaks[0], -65536, 65536);
    }

    [Fact]
    public async Task MetadataValuesStayOwnedThroughHeldOutputAndCancellation()
    {
        using var input = WithMetadata(Package("<text:p><text:user-defined text:name=\"Client\">cached</text:user-defined></text:p>", "", ""), "<meta:user-defined meta:name=\"Client\">" + new string('x', 100000) + "</meta:user-defined>");
        using var backing = new MemoryStream(); using var output = new MetadataGateStream(backing); using var budget = new TrackingBudget(8 * 1024 * 1024); using var cancellation = new CancellationTokenSource();
        var conversion = Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30)); var held = budget.Current; Assert.True(held > 1500000);
        cancellation.Cancel(); Assert.False(conversion.IsCompleted); Assert.Equal(held, budget.Current);
        output.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => conversion);
        Assert.Equal(0, budget.Current); Assert.False(output.Disposed);
    }

    private sealed class MetadataGateStream(Stream inner) : AsyncOnlyStream(inner, false)
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool metadata; private bool gated;
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token)
        {
            if (metadata && !gated) { gated = true; Entered.SetResult(); await Release.Task; }
            if (buffer.Span.IndexOf("docProps/custom.xml"u8) >= 0) { metadata = true; }
            await base.WriteAsync(buffer, CancellationToken.None);
        }
    }
}
