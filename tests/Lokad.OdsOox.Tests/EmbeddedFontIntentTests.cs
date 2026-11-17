using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class EmbeddedFontIntentFixture : IAsyncLifetime
{
    public byte[] Source { get; private set; } = [];
    public byte[] Native { get; private set; } = [];
    public async Task InitializeAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".odt");
        try { FixturePackaging.Create(Path.Combine(AppContext.BaseDirectory, "fixtures/features/embedded-fonts.odt.xml"), path); Source = await File.ReadAllBytesAsync(path); }
        finally { File.Delete(path); }
        using var source = new MemoryStream(Source, false); using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        await TextDocumentConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(0, budget.Current);
        // A native counterfactual, independently authored from the original font assets.
        // Runtime font transfer remains outside this fixture's preparation path.
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            XNamespace w = TextDocumentConversionTests.W, r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", p = "http://schemas.openxmlformats.org/package/2006/relationships", c = "http://schemas.openxmlformats.org/package/2006/content-types";
            var table = TextDocumentConversionTests.Read(zip, "word/fontTable.xml"); var font = Assert.Single(table.Root?.Elements() ?? []);
            font.AddFirst(new XElement(w + "charset", new XAttribute(w + "val", "01")));
            var relationships = new XDocument(new XElement(p + "Relationships"));
            foreach (var (style, index) in new[] { "Regular", "Bold", "Italic", "BoldItalic" }.Select((style, index) => (style, index)))
            {
                var member = "fonts/face" + index + ".ttf"; var id = "f" + index;
                font.Add(new XElement(w + "embed" + style, new XAttribute(r + "id", id), new XAttribute(w + "fontKey", "{00000000-0000-0000-0000-000000000000}")));
                relationships.Root?.Add(new XElement(p + "Relationship", new XAttribute("Id", id), new XAttribute("Type", r.NamespaceName + "/font"), new XAttribute("Target", member)));
                var asset = Path.Combine(AppContext.BaseDirectory, "fixtures/features/embedded-fonts.odt.parts/Fonts/OdsOoxFixture-" + style + ".ttf");
                using var stream = zip.CreateEntry("word/" + member).Open(); stream.Write(File.ReadAllBytes(asset));
            }
            Write(zip, "word/fontTable.xml", table); Write(zip, "word/_rels/fontTable.xml.rels", relationships);
            var types = TextDocumentConversionTests.Read(zip, "[Content_Types].xml"); types.Root?.Add(new XElement(c + "Default", new XAttribute("Extension", "ttf"), new XAttribute("ContentType", "application/x-font-ttf"))); Write(zip, "[Content_Types].xml", types);
        }
        Native = output.ToArray();
    }
    public Task DisposeAsync() => Task.CompletedTask;
    internal static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class EmbeddedFontIntentTests(EmbeddedFontIntentFixture fixture) : IClassFixture<EmbeddedFontIntentFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W, R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/embedded-fonts-expectations.json");

    [Fact]
    public Task OriginalFontAssetsSurviveFixturePackagingWithDeclaredMediaTypes()
    {
        using var zip = new ZipArchive(new MemoryStream(fixture.Source));
        XNamespace m = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0"; var manifest = TextDocumentConversionTests.Read(zip, "META-INF/manifest.xml");
        foreach (var style in new[] { "Regular", "Bold", "Italic", "BoldItalic" })
        {
            var name = "Fonts/OdsOoxFixture-" + style + ".ttf"; var asset = Path.Combine(AppContext.BaseDirectory, "fixtures/features/embedded-fonts.odt.parts", name);
            Assert.Equal("font/ttf", manifest.Descendants(m + "file-entry").Single(x => (string?)x.Attribute(m + "full-path") == name).Attribute(m + "media-type")?.Value);
            using var input = (zip.GetEntry(name) ?? throw new InvalidDataException()).Open(); Assert.Equal(SHA256.HashData(File.ReadAllBytes(asset)), SHA256.HashData(input));
        }
        return Task.CompletedTask;
    }

    [Fact]
    public Task NativeFontDataAndBodyTextHaveIndependentIntent() => Inspect(fixture.Native, path =>
    { Assert.Empty(ContentExpectations.Check(path, Expectations, "fonts")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); });

    [Theory]
    [InlineData("bytes")]
    [InlineData("charset")]
    [InlineData("variant")]
    [InlineData("key")]
    [InlineData("family")]
    [InlineData("live-table")]
    [InlineData("live-font")]
    [InlineData("subset")]
    public async Task SchemaValidChangesToLiveFontDataFailFontIntentAlone(string mutation)
    {
        using var output = Copy();
        if (mutation == "live-table") { NativeDocumentMutation.Redirect(output, "fontTable.xml", "active-fonts.xml", "fontTable"); }
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var part = mutation == "live-table" ? "word/active-fonts.xml" : "word/fontTable.xml"; var table = TextDocumentConversionTests.Read(zip, part); var font = Assert.Single(table.Root?.Elements() ?? []);
            if (mutation == "bytes") { ReplaceFont(zip, "word/fonts/face0.ttf", false); }
            else if (mutation == "live-font")
            {
                ReplaceFont(zip, "word/fonts/changed.ttf", true); var rels = TextDocumentConversionTests.Read(zip, "word/_rels/fontTable.xml.rels");
                rels.Root?.Elements().Single(x => (string?)x.Attribute("Id") == "f0").SetAttributeValue("Target", "fonts/changed.ttf"); EmbeddedFontIntentFixture.Write(zip, "word/_rels/fontTable.xml.rels", rels);
            }
            else if (mutation == "charset") { font.Element(W + "charset")?.SetAttributeValue(W + "val", "00"); }
            else if (mutation == "key") { font.Element(W + "embedRegular")?.SetAttributeValue(W + "fontKey", "{00112233-4455-6677-8899-AABBCCDDEEFF}"); }
            else if (mutation == "family") { font.SetAttributeValue(W + "name", "Another face"); }
            else if (mutation == "subset") { font.Element(W + "embedRegular")?.SetAttributeValue(W + "subsetted", "1"); }
            else { font.Element(W + "embedRegular")?.SetAttributeValue(R + "id", "f1"); }
            EmbeddedFontIntentFixture.Write(zip, part, table);
        }
        await Inspect(output.ToArray(), path =>
        { Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "fonts")); Assert.Empty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Fact]
    public async Task BodyTextLossDoesNotPassAsAFontFailure()
    {
        using var output = Copy();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var body = TextDocumentConversionTests.Read(zip, "word/document.xml"); body.Descendants(W + "t").First().SetValue("changed"); EmbeddedFontIntentFixture.Write(zip, "word/document.xml", body);
        }
        await Inspect(output.ToArray(), path =>
        { Assert.Empty(ContentExpectations.Check(path, Expectations, "fonts")); Assert.NotEmpty(ContentExpectations.Check(path, Expectations, "content")); });
    }

    [Fact]
    public async Task ObfuscatedAndUnobfuscatedRepresentationsRetainTheSameOriginalFontBytes()
    {
        using var output = Copy();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            const string key = "{00112233-4455-6677-8899-AABBCCDDEEFF}"; var mask = Convert.FromHexString(key.Replace("-", "", StringComparison.Ordinal).Trim('{', '}'));
            var table = TextDocumentConversionTests.Read(zip, "word/fontTable.xml");
            foreach (var slot in table.Root?.Elements().SelectMany(x => x.Elements()).Where(x => x.Attribute(R + "id") is not null) ?? []) { slot.SetAttributeValue(W + "fontKey", key); }
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("word/fonts/", StringComparison.Ordinal)).ToArray())
            {
                byte[] bytes; using (var read = entry.Open()) { using var copy = new MemoryStream(); read.CopyTo(copy); bytes = copy.ToArray(); }
                var name = entry.FullName;
                for (var i = 0; i < 32; i++) { bytes[i] ^= mask[15 - i % 16]; }
                entry.Delete(); using var write = zip.CreateEntry(name).Open(); write.Write(bytes);
            }
            EmbeddedFontIntentFixture.Write(zip, "word/fontTable.xml", table);
            XNamespace c = "http://schemas.openxmlformats.org/package/2006/content-types"; var types = TextDocumentConversionTests.Read(zip, "[Content_Types].xml");
            types.Descendants(c + "Default").Single(e => (string?)e.Attribute("Extension") == "ttf").SetAttributeValue("ContentType", "application/vnd.openxmlformats-officedocument.obfuscatedFont"); EmbeddedFontIntentFixture.Write(zip, "[Content_Types].xml", types);
        }
        await Inspect(output.ToArray(), path => Assert.Empty(ContentExpectations.Check(path, Expectations, "fonts")));
    }

    private MemoryStream Copy() { var stream = new MemoryStream(); stream.Write(fixture.Native); stream.Position = 0; return stream; }
    private static Task Inspect(byte[] bytes, Action<string> inspect) => DocumentOutputAssertions.Inspect(bytes, inspect);
    private static void ReplaceFont(ZipArchive zip, string name, bool copy)
    {
        byte[] bytes; using (var stream = (zip.GetEntry("word/fonts/face0.ttf") ?? throw new InvalidDataException()).Open()) { using var memory = new MemoryStream(); stream.CopyTo(memory); bytes = memory.ToArray(); }
        bytes[^1] ^= 1; if (!copy) { zip.GetEntry(name)?.Delete(); } using var target = zip.CreateEntry(name).Open(); target.Write(bytes);
    }
}
