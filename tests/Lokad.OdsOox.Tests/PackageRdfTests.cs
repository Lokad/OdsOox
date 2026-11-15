using System.IO.Compression;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class PackageRdfTests
{
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Data = "urn:lokad:odsoox:source-package:1";
    private static readonly XNamespace Relations = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/inventory-expectations.json");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginalInventoryStatementsAndNativeContentHaveIndependentIntent(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "inventory.odt.xml" : "inventory.ods.xml");
        await Inspect(fixture.Output, document, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "inventory")));
    }

    [Theory]
    [InlineData(false, "prefix")]
    [InlineData(true, "prefix")]
    [InlineData(false, "order")]
    [InlineData(true, "order")]
    [InlineData(false, "duplicates")]
    [InlineData(true, "duplicates")]
    public async Task EquivalentRdfGraphsProduceExactlyTheSameNativePackage(bool document, string change)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "inventory.odt.xml" : "inventory.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "manifest.rdf", xml =>
        {
            var root = xml.Root ?? throw new InvalidDataException();
            if (change == "prefix")
            {
                root.Attribute(XNamespace.Xmlns + "rdf")?.Remove();
                root.SetAttributeValue(XNamespace.Xmlns + "other", Rdf.NamespaceName);
            }
            else if (change == "duplicates") { root.Add(root.Elements().Select(node => new XElement(node)).ToArray()); }
            else
            {
                var nodes = root.Elements().Reverse().ToArray();
                root.RemoveNodes();
                root.Add(nodes);
            }
        });
        Assert.Equal(fixture.Output, await Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartialSourceGraphsDoNotAcquireInventedStatements(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "inventory.odt.xml" : "inventory.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "manifest.rdf", xml => xml.Root?.ReplaceNodes(new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""),
            new XElement(Rdf + "type", new XAttribute(Rdf + "resource", "http://docs.oasis-open.org/ns/office/1.2/meta/pkg#Document")))));
        var bytes = await Convert(input, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        await Inspect(bytes, document, path =>
        {
            using var expected = JsonDocument.Parse("""[["","http://www.w3.org/1999/02/22-rdf-syntax-ns#type","http://docs.oasis-open.org/ns/office/1.2/meta/pkg#Document"]]""");
            Assert.Empty(PackageInventory.Check(path, expected.RootElement));
        });
    }

    [Theory]
    [InlineData(false, "literal", true)]
    [InlineData(true, "literal", true)]
    [InlineData(false, "fragment", true)]
    [InlineData(true, "fragment", true)]
    [InlineData(false, "base", false)]
    [InlineData(true, "base", false)]
    [InlineData(false, "typed-root", false)]
    [InlineData(true, "typed-root", false)]
    public async Task AuthoredOrUnmappedRdfRequiresLossPermissionWithoutFalseInventoryBindings(bool document, string change, bool inventoryRemains)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "inventory.odt.xml" : "inventory.ods.xml");
        using var input = Copy(fixture.Input);
        Change(input, "manifest.rdf", xml =>
        {
            var root = xml.Root ?? throw new InvalidDataException();
            if (change == "base") { root.SetAttributeValue(XNamespace.Xml + "base", "https://example.invalid/source/"); }
            else if (change == "typed-root") { root.ReplaceWith(new XElement(XName.Get("Document", "http://docs.oasis-open.org/ns/office/1.2/meta/pkg#"), new XAttribute(Rdf + "about", ""))); }
            else { root.Add(new XElement(Rdf + "Description", new XAttribute(Rdf + "about", change == "fragment" ? "content.xml#authored" : "content.xml"), new XElement(XName.Get("title", "http://purl.org/dc/elements/1.1/"), "retain-or-diagnose"))); }
        });
        var strict = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, UnsupportedContentHandling.Strict, strict));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("manifest.rdf", Assert.Single(strict.Diagnostics).Part);
        input.Position = 0;
        var lossy = new SpreadsheetConversionTests.DiagnosticSink();
        var bytes = await Convert(input, document, UnsupportedContentHandling.AllowLossy, lossy);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(lossy.Diagnostics).Severity);
        await Inspect(bytes, document, path =>
        {
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(inventoryRemains, zip.GetEntry("customXml/sourcePackage.xml") is not null);
            var main = SpreadsheetConversionTests.ReadXml(zip, document ? "word/document.xml" : "xl/worksheets/sheet1.xml");
            Assert.Contains("Inventory", main.Root?.Value ?? "");
        });
    }

    [Theory]
    [InlineData("property-text", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("description-text", ConversionDiagnosticCode.InvalidContent)]
    [InlineData("missing-styles", ConversionDiagnosticCode.InvalidPartReference)]
    [InlineData("wrong-media", ConversionDiagnosticCode.InvalidContent)]
    public async Task KnownInventoryStructureAndSourceIdentitiesMustRemainValidInLossyMode(string change, ConversionDiagnosticCode code)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("inventory.ods.xml");
        using var input = Copy(fixture.Input);
        if (change == "missing-styles")
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Update, true);
            zip.GetEntry("styles.xml")?.Delete();
            var manifest = SpreadsheetConversionTests.ReadXml(zip, "META-INF/manifest.xml");
            manifest.Root?.Elements().Where(node => node.Attributes().Any(attribute => attribute.Name.LocalName == "full-path" && attribute.Value == "styles.xml")).Remove();
            Write(zip, "META-INF/manifest.xml", manifest);
        }
        else if (change == "wrong-media")
        {
            Change(input, "META-INF/manifest.xml", xml => xml.Root?.Elements().Single(node => node.Attributes().Any(attribute => attribute.Name.LocalName == "full-path" && attribute.Value == "manifest.rdf"))
                .SetAttributeValue(XName.Get("media-type", "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0"), "text/xml"));
        }
        else
        {
            Change(input, "manifest.rdf", xml =>
            {
                var description = xml.Descendants(Rdf + "Description").First();
                if (change == "description-text") { description.Add("invalid"); }
                else { description.Elements().First().Add("invalid"); }
            });
        }
        input.Position = 0;
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(code, error.Diagnostic.Code);
    }

    [Theory]
    [InlineData(false, "term")]
    [InlineData(false, "missing")]
    [InlineData(false, "identity")]
    [InlineData(false, "binding")]
    [InlineData(false, "schema")]
    [InlineData(false, "link")]
    [InlineData(false, "redirect")]
    [InlineData(true, "redirect")]
    [InlineData(false, "equivalent")]
    [InlineData(true, "equivalent")]
    [InlineData(false, "properties-binding")]
    [InlineData(false, "live-styles")]
    [InlineData(false, "font")]
    [InlineData(false, "equivalent-styles")]
    [InlineData(true, "equivalent-run-style")]
    [InlineData(true, "run-style-content")]
    public async Task IndependentIntentChecksLiveMetadataBindingsAndSourceTerms(bool document, string change)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "inventory.odt.xml" : "inventory.ods.xml");
        using var bytes = Copy(fixture.Output);
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Update, true))
        {
            var part = "customXml/sourcePackage.xml";
            var data = SpreadsheetConversionTests.ReadXml(zip, part);
            if (change is "term" or "redirect") { data.Descendants(Data + "statement").First().SetAttributeValue("resource", "urn:changed"); }
            else if (change == "missing") { data.Descendants(Data + "statement").First().Remove(); }
            else if (change is "identity" or "binding")
            {
                data.Descendants(Data + "resource").Single(node => (string?)node.Attribute("source") == "content.xml").SetAttributeValue(change == "identity" ? "source" : "binding", "styles.xml");
            }
            if (change is "redirect" or "equivalent" or "link")
            {
                var main = document ? "word/_rels/document.xml.rels" : "xl/_rels/workbook.xml.rels";
                var relationships = SpreadsheetConversionTests.ReadXml(zip, main);
                var link = relationships.Descendants(Relations + "Relationship").Single(node => ((string?)node.Attribute("Type"))?.EndsWith("/customXml", StringComparison.Ordinal) == true);
                if (change == "link") { link.SetAttributeValue("Type", "urn:unrelated"); }
                else
                {
                    link.SetAttributeValue("Target", "../customXml/alternate.xml");
                    Write(zip, "customXml/alternate.xml", data);
                    Write(zip, "customXml/_rels/alternate.xml.rels", SpreadsheetConversionTests.ReadXml(zip, "customXml/_rels/sourcePackage.xml.rels"));
                    AddType("sourcePackage.xml", "alternate.xml");
                }
                Write(zip, main, relationships);
            }
            else { Write(zip, part, data); }
            if (change is "schema" or "properties-binding")
            {
                XNamespace ds = "http://schemas.openxmlformats.org/officeDocument/2006/customXml";
                var properties = SpreadsheetConversionTests.ReadXml(zip, "customXml/sourcePackageProps.xml");
                properties.Descendants(ds + "schemaRef").Single().SetAttributeValue(ds + "uri", "urn:unrelated");
                if (change == "schema") { Write(zip, "customXml/sourcePackageProps.xml", properties); }
                else
                {
                    var relationships = SpreadsheetConversionTests.ReadXml(zip, "customXml/_rels/sourcePackage.xml.rels");
                    relationships.Descendants(Relations + "Relationship").Single().SetAttributeValue("Target", "alternateProps.xml");
                    Write(zip, "customXml/_rels/sourcePackage.xml.rels", relationships);
                    Write(zip, "customXml/alternateProps.xml", properties);
                    AddType("sourcePackageProps.xml", "alternateProps.xml");
                }
            }
            if (change == "font")
            {
                var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
                RemoveBold(styles);
                Write(zip, "xl/styles.xml", styles);
            }
            if (change is "live-styles" or "equivalent-styles")
            {
                var relationships = SpreadsheetConversionTests.ReadXml(zip, "xl/_rels/workbook.xml.rels");
                relationships.Descendants(Relations + "Relationship").Single(node => ((string?)node.Attribute("Type"))?.EndsWith("/styles", StringComparison.Ordinal) == true)
                    .SetAttributeValue("Target", "alternateStyles.xml");
                Write(zip, "xl/_rels/workbook.xml.rels", relationships);
                var styles = SpreadsheetConversionTests.ReadXml(zip, "xl/styles.xml");
                if (change == "live-styles") { RemoveBold(styles); }
                else
                {
                    var unused = new XDocument(styles);
                    RemoveBold(unused);
                    Write(zip, "xl/styles.xml", unused);
                }
                Write(zip, "xl/alternateStyles.xml", styles);
                var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
                var declaration = new XElement(types.Root?.Elements().Single(node => (string?)node.Attribute("PartName") == "/xl/styles.xml") ?? throw new InvalidDataException());
                declaration.SetAttributeValue("PartName", "/xl/alternateStyles.xml");
                types.Root?.Add(declaration);
                Write(zip, "[Content_Types].xml", types);
            }
            if (change is "equivalent-run-style" or "run-style-content")
            {
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var documentXml = SpreadsheetConversionTests.ReadXml(zip, "word/document.xml");
                var run = documentXml.Descendants(w + "r").Single(node => string.Concat(node.Descendants(w + "t").Select(text => text.Value)) == "source");
                var properties = run.Element(w + "rPr") ?? throw new InvalidDataException();
                properties.Elements(w + "b").Remove();
                properties.Elements(w + "rStyle").Remove();
                properties.AddFirst(new XElement(w + "rStyle", new XAttribute(w + "val", "InventoryBold")));
                var styles = SpreadsheetConversionTests.ReadXml(zip, "word/styles.xml");
                styles.Root?.Add(new XElement(w + "style", new XAttribute(w + "type", "character"), new XAttribute(w + "styleId", "InventoryBold"),
                    new XElement(w + "name", new XAttribute(w + "val", "InventoryBold")),
                    new XElement(w + "rPr", new XElement(w + "b", new XAttribute(w + "val", change == "equivalent-run-style" ? "1" : "0")))));
                Write(zip, "word/document.xml", documentXml);
                Write(zip, "word/styles.xml", styles);
            }
            void AddType(string original, string added)
            {
                var types = SpreadsheetConversionTests.ReadXml(zip, "[Content_Types].xml");
                var declaration = new XElement(types.Root?.Elements().Single(node => (string?)node.Attribute("PartName") == "/customXml/" + original) ?? throw new InvalidDataException());
                declaration.SetAttributeValue("PartName", "/customXml/" + added);
                types.Root?.Add(declaration);
                Write(zip, "[Content_Types].xml", types);
            }
            static void RemoveBold(XDocument styles)
            {
                var styleNamespace = styles.Root?.Name.Namespace ?? throw new InvalidDataException();
                styles.Descendants(styleNamespace + "b").Remove();
            }
        }
        await Inspect(bytes.ToArray(), document, path =>
        {
            var errors = ContentExpectations.CheckNative(path, Expectations, "inventory");
            if (change is "equivalent" or "equivalent-styles" or "equivalent-run-style") { Assert.Empty(errors); }
            else { Assert.NotEmpty(errors); }
        });
    }

    [Theory]
    [InlineData("truncated")]
    [InlineData("dtd")]
    public async Task RdfXmlMustBeWellFormedWithoutDtdsEvenWithLossPermission(string change)
    {
        var fixture = await FeatureFixtureSource.CreateAsync("inventory.ods.xml");
        using var input = Copy(fixture.Input);
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            string xml;
            using (var read = new StreamReader((zip.GetEntry("manifest.rdf") ?? throw new InvalidDataException()).Open())) { xml = read.ReadToEnd(); }
            zip.GetEntry("manifest.rdf")?.Delete();
            using var write = new StreamWriter(zip.CreateEntry("manifest.rdf").Open());
            write.Write(change == "truncated" ? xml[..^10] : xml.Replace("<rdf:RDF", "<!DOCTYPE rdf:RDF SYSTEM 'https://example.invalid/metadata.dtd'><rdf:RDF", StringComparison.Ordinal));
        }
        input.Position = 0;
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, false, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.InvalidXml, error.Diagnostic.Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmptySourceGraphAddsNoNativeStatementsOrDataParts(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "inventory.odt.xml" : "inventory.ods.xml");
        using var empty = Copy(fixture.Input);
        Change(empty, "manifest.rdf", xml => xml.Root?.RemoveNodes());
        using var absent = Copy(fixture.Input);
        using (var zip = new ZipArchive(absent, ZipArchiveMode.Update, true))
        {
            zip.GetEntry("manifest.rdf")?.Delete();
            var manifest = SpreadsheetConversionTests.ReadXml(zip, "META-INF/manifest.xml");
            manifest.Root?.Elements().Where(node => node.Attributes().Any(attribute => attribute.Name.LocalName == "full-path" && attribute.Value == "manifest.rdf")).Remove();
            Write(zip, "META-INF/manifest.xml", manifest);
        }
        absent.Position = 0;
        var expected = await Convert(absent, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink());
        Assert.Equal(expected, await Convert(empty, document, UnsupportedContentHandling.Strict, new SpreadsheetConversionTests.DiagnosticSink()));
    }

    [Fact]
    public async Task TheRdfPayloadIsReadOnceAndItsCrcIsChecked()
    {
        var fixture = await FeatureFixtureSource.CreateAsync("inventory.ods.xml");
        using var source = new ZipPartReadStream(fixture.Input, "manifest.rdf");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        await SpreadsheetConversionTests.Convert(source, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None);
        Assert.Equal(1, source.PartReads);
        Assert.Equal(fixture.Output, output.ToArray());
        var corrupted = fixture.Input.ToArray();
        var central = corrupted.AsSpan().LastIndexOf(Encoding.UTF8.GetBytes("manifest.rdf")) - 46;
        Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(corrupted.AsSpan(central)));
        var local = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(corrupted.AsSpan(central + 42)));
        corrupted[central + 16] ^= 1;
        corrupted[local + 14] ^= 1;
        using var invalid = Copy(corrupted);
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(invalid, false, UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(ConversionDiagnosticCode.InvalidPackage, error.Diagnostic.Code);
        Assert.Equal("manifest.rdf", error.Diagnostic.Part);
    }

    [Theory]
    [InlineData(false, "customXml/sourcePackage.xml")]
    [InlineData(true, "customXml/sourcePackage.xml")]
    [InlineData(false, "customXml/sourcePackageProps.xml")]
    [InlineData(true, "customXml/sourcePackageProps.xml")]
    public async Task OutstandingMetadataWritesRemainOwnedUntilReleasedAndPermitSameBudgetReplay(bool document, string part)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "inventory.odt.xml" : "inventory.ods.xml");
        using var input = Copy(fixture.Input);
        using var backing = new MemoryStream();
        using var output = new ZipPartGateStream(backing, part);
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        using var cancellation = new CancellationTokenSource();
        var operation = document ? TextDocumentConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token)
            : SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), cancellation.Token);
        try
        {
            await output.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var held = budget.Current;
            Assert.True(held > 1024 * 1024);
            cancellation.Cancel();
            Assert.False(operation.IsCompleted);
            Assert.Equal(held, budget.Current);
        }
        finally
        {
            output.Release.TrySetResult();
            try { await operation; }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, budget.Current);
        Assert.False(output.Disposed);
        input.Position = 0;
        using var replay = new MemoryStream();
        if (document) { await TextDocumentConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); }
        else { await SpreadsheetConversionTests.Convert(input, replay, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); }
        Assert.Equal(fixture.Output, replay.ToArray());
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdmissionRefusalAndCancellationAcrossInventoryReadsAndWritesRefundTheBorrowedRoot(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "inventory.odt.xml" : "inventory.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, document ? TextDocumentConversionTests.Convert : SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static async Task<byte[]> Convert(MemoryStream input, bool document, UnsupportedContentHandling handling, SpreadsheetConversionTests.DiagnosticSink sink)
    {
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            if (document) { await TextDocumentConverter.ConvertAsync(input, output, new(handling), budget, sink, CancellationToken.None); }
            else { await SpreadsheetConverter.ConvertAsync(input, output, new(handling), budget, sink, CancellationToken.None); }
            return output.ToArray();
        }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }

    private static MemoryStream Copy(byte[] bytes) { var result = new MemoryStream(); result.Write(bytes); result.Position = 0; return result; }
    private static void Change(MemoryStream input, string part, Action<XDocument> change)
    {
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            change(xml);
            Write(zip, part, xml);
        }
        input.Position = 0;
    }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    {
        zip.GetEntry(part)?.Delete();
        using var stream = zip.CreateEntry(part).Open();
        xml.Save(stream);
    }
    private static async Task Inspect(byte[] bytes, bool document, Action<string> inspect)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (document ? ".docx" : ".xlsx"));
        try { await File.WriteAllBytesAsync(path, bytes); Assert.Empty(TargetValidation.Validate(path)); inspect(path); }
        finally { File.Delete(path); }
    }
}
