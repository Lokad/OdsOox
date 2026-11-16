using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class SmallCapsFixture() : SemanticFeatureFixture("small-caps.odt.xml", "features/small-caps-expectations.json", ["content", "variant"]) { }

public sealed class SmallCapsIntentTests(SmallCapsFixture fixture) : IClassFixture<SmallCapsFixture>
{
    private static readonly XNamespace W = TextDocumentConversionTests.W;
    private static string Expected => Path.Combine(AppContext.BaseDirectory, "fixtures/features/small-caps-expectations.json");

    [Theory]
    [InlineData("enable")] [InlineData("disable")] [InlineData("uppercase")] [InlineData("live-main")] [InlineData("live-style")]
    public async Task SchemaValidDisplayChangesFailIndependentlyOfStoredCase(string mutation)
    {
        using var stream = new MemoryStream(); stream.Write(fixture.CopyOutput());
        if (mutation == "live-main") { NativeDocumentMutation.Redirect(stream, "document.xml", "live-document.xml", "officeDocument"); }
        if (mutation == "live-style") { NativeDocumentMutation.Redirect(stream, "styles.xml", "live-styles.xml", "styles"); }
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            var part = mutation == "live-main" ? "word/live-document.xml" : "word/document.xml"; var document = TextDocumentConversionTests.Read(zip, part);
            var text = mutation == "enable" ? "Normal Abc." : "Small Abc βγ Жя.";
            var run = document.Descendants(W + "r").Single(r => r.Elements(W + "t").Any(t => t.Value.Contains(text, StringComparison.Ordinal)));
            var properties = run.Element(W + "rPr") ?? throw new InvalidDataException();
            if (mutation == "live-style")
            {
                properties.Element(W + "smallCaps")?.Remove(); var styles = TextDocumentConversionTests.Read(zip, "word/live-styles.xml");
                var id = (string?)properties.Element(W + "rStyle")?.Attribute(W + "val");
                var definition = styles.Descendants(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == id);
                definition.Element(W + "rPr")?.Element(W + "smallCaps")?.SetAttributeValue(W + "val", "0"); Write(zip, "word/live-styles.xml", styles);
            }
            else if (mutation == "uppercase")
            {
                properties.Element(W + "smallCaps")?.Remove();
                var caps = new XElement(W + "caps", new XAttribute(W + "val", "1")); var after = properties.Elements().FirstOrDefault(n => n.Name.LocalName is "strike" or "vanish" or "color" or "sz" or "lang");
                if (after is null) { properties.Add(caps); } else { after.AddBeforeSelf(caps); }
            }
            else { properties.Element(W + "smallCaps")?.SetAttributeValue(W + "val", mutation == "enable" ? "1" : "0"); }
            Write(zip, part, document);
        }
        await DocumentOutputAssertions.Inspect(stream.ToArray(), path =>
        { Assert.Empty(ContentExpectations.Check(path, Expected, "content")); Assert.NotEmpty(ContentExpectations.Check(path, Expected, "variant")); });
    }

    [Fact]
    public Task RewritingUnderlyingCaseCannotPassTheStoredTextIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            document.Descendants(W + "t").Single(n => n.Value == "Small Abc βγ Жя.").Value = "SMALL ABC ΒΓ ЖЯ."; Write(zip, "word/document.xml", document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentNativeBooleanAndInheritedBindingsRetainBothIntents() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var document = TextDocumentConversionTests.Read(zip, "word/document.xml");
            foreach (var flag in document.Descendants(W + "smallCaps")) { flag.SetAttributeValue(W + "val", (string?)flag.Attribute(W + "val") == "1" ? "true" : "false"); }
            document.Descendants(W + "r").Single(r => r.Elements(W + "t").Any(t => t.Value == "Small Abc βγ Жя.")).Element(W + "rPr")?.Element(W + "smallCaps")?.Remove();
            Write(zip, "word/document.xml", document);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "variant"));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SmallCapPoliciesRefundEveryRefusalAndCancellation(bool cancel)
    {
        var source = await FeatureFixtureSource.CreateAsync("small-caps.odt.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, TextDocumentConversionTests.Convert, cancel, 16 * 1024 * 1024);
    }

    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}
