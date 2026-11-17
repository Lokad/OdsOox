using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ImageShadowFixture() : SemanticFeatureFixture("image-shadow.ods.xml", "features/image-shadow-expectations.json", ["pictures", "content", "later"]);

public sealed class ImageShadowIntentTests(ImageShadowFixture fixture) : IClassFixture<ImageShadowFixture>
{
    private static readonly XNamespace X = SpreadsheetImageTests.D;
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Theory]
    [InlineData("distance")] [InlineData("direction")] [InlineData("color")] [InlineData("opacity")]
    [InlineData("blur")] [InlineData("scale")] [InlineData("mirror-policy")] [InlineData("hidden")]
    [InlineData("live-drawing")] [InlineData("later")] [InlineData("image-alpha")]
    public Task ShadowAndImageOpacityRemainIndependentOfMediaGeometryAndCells(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = mutation == "later" ? "xl/drawings/drawing2.xml" : "xl/drawings/drawing1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var name = mutation switch { "hidden" => "Hidden", "mirror-policy" => "Mirrored", "later" => "LaterJpeg", "image-alpha" => "GlobalOpacity", _ => "Jpeg" };
            var picture = xml.Descendants(X + "pic").Single(p => (string?)p.Element(X + "nvPicPr")?.Element(X + "cNvPr")?.Attribute("name") == name);
            var props = picture.Element(X + "spPr") ?? throw new InvalidDataException(); var effect = props.Element(A + "effectLst")?.Element(A + "outerShdw");
            if (mutation == "hidden") { props.Add(new XElement(A + "effectLst", new XElement(xml.Descendants(A + "outerShdw").First()))); }
            else if (mutation == "image-alpha") { picture.Descendants(A + "alphaModFix").Single().SetAttributeValue("amt", "75000"); }
            else
            {
                Assert.NotNull(effect);
                switch (mutation)
                {
                    case "distance": case "live-drawing": effect.SetAttributeValue("dist", "0"); break;
                    case "direction": effect.SetAttributeValue("dir", "0"); break;
                    case "color": effect.Element(A + "srgbClr")?.SetAttributeValue("val", "112233"); break;
                    case "opacity": case "later": effect.Descendants(A + "alpha").Single().SetAttributeValue("val", "100000"); break;
                    case "blur": effect.SetAttributeValue("blurRad", "12700"); break;
                    case "scale": effect.SetAttributeValue("sy", "110000"); break;
                    case "mirror-policy": effect.SetAttributeValue("rotWithShape", "1"); break;
                }
            }
            if (mutation == "live-drawing") { NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/live.xml", "drawing", xml); }
            else { Write(zip, part, xml); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "later"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, "pictures"));
        if (mutation != "image-alpha") { Assert.Empty(SpreadsheetPictures.Check(path, WithoutShadows(expected))); }
    });

    [Fact]
    public Task EquivalentBindingsAndEffectDefaultsPreservePictureIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/drawings/drawing1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            foreach (var shadow in xml.Descendants(A + "outerShdw"))
            { shadow.SetAttributeValue("rotWithShape", "false"); shadow.Attribute("blurRad")?.Remove(); shadow.SetAttributeValue("sx", "100000"); shadow.SetAttributeValue("sy", "100000"); shadow.SetAttributeValue("algn", "ctr"); }
            NativeDocumentMutation.RedirectRelatedPart(zip, "xl/worksheets/sheet1.xml", part, "xl/drawings/equivalent.xml", "drawing", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "pictures")); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "later"));
    });

    [Fact]
    public Task CellChangeLeavesAllPictureAndShadowIntentIntact() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            const string part = "xl/worksheets/sheet1.xml"; var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            xml.Descendants(SpreadsheetPrintTests.S + "c").Single(c => (string?)c.Attribute("r") == "B1").Element(SpreadsheetPrintTests.S + "v")?.SetValue("43"); Write(zip, part, xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "pictures")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "later"));
    });

    [Fact]
    public async Task EveryAdmissionAndCancellationRefundsPictureShadowStorage()
    {
        var source = await FeatureFixtureSource.CreateAsync("image-shadow.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(source.Input, SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static JsonElement WithoutShadows(string path)
    {
        var document = JsonNode.Parse(File.ReadAllBytes(path)) ?? throw new InvalidDataException(); var intent = document["spreadsheets"]?["pictures"] ?? throw new InvalidDataException();
        foreach (var sheet in intent["pictures"]?["sheets"]?.AsArray() ?? throw new InvalidDataException())
        { foreach (var picture in sheet?["placements"]?.AsArray() ?? throw new InvalidDataException()) { picture?.AsObject().Remove("shadow"); } }
        return JsonSerializer.SerializeToElement(intent);
    }
    private static void Write(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}
