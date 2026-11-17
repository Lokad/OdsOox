using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentImageShadowFixture() : SemanticFeatureFixture("document-image-shadow.odt.xml", "features/document-image-shadow-expectations.json", ["content", "shadows", "header", "header-shadows"]);

public sealed class DocumentImageShadowIntentTests(DocumentImageShadowFixture fixture) : IClassFixture<DocumentImageShadowFixture>
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    [Theory]
    [InlineData("distance")] [InlineData("direction")] [InlineData("color")] [InlineData("opacity")]
    [InlineData("blur")] [InlineData("mirror-policy")] [InlineData("scale")] [InlineData("hidden")]
    [InlineData("flow-extent")] [InlineData("zero-shadow-flow")] [InlineData("zero-image-flow")]
    [InlineData("repeated")] [InlineData("live-document")] [InlineData("live-header")]
    public Task ShadowAndFlowMutationsFailWhileOriginalMediaGeometryAndTextSurvive(string mutation) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var part = mutation == "live-header" ? "word/header1.xml" : "word/document.xml";
            var xml = SpreadsheetConversionTests.ReadXml(zip, part);
            var name = mutation switch { "hidden" => "Hidden", "mirror-policy" => "Mirrored", "zero-shadow-flow" => "ZeroShadow", "zero-image-flow" => "ZeroImage", "repeated" => "Repeated", "live-header" => "Header", _ => "Inherited" };
            var picture = xml.Descendants(P + "pic").First(p => (string?)p.Element(P + "nvPicPr")?.Element(P + "cNvPr")?.Attribute("name") == name);
            var props = picture.Element(P + "spPr") ?? throw new InvalidDataException(); var effect = props.Element(A + "effectLst")?.Element(A + "outerShdw");
            if (mutation == "hidden") { props.Add(new XElement(A + "effectLst", new XElement(xml.Descendants(A + "outerShdw").First()))); }
            else if (mutation is "flow-extent" or "zero-shadow-flow" or "zero-image-flow")
            {
                var frame = picture.Ancestors().First(e => e.Name == Wp + "inline" || e.Name == Wp + "anchor");
                frame.Element(Wp + "effectExtent")?.SetAttributeValue("r", mutation == "flow-extent" ? "0" : "38100");
            }
            else
            {
                Assert.NotNull(effect);
                switch (mutation)
                {
                    case "distance": case "repeated": case "live-document": case "live-header": effect.SetAttributeValue("dist", "0"); break;
                    case "direction": effect.SetAttributeValue("dir", "0"); break;
                    case "color": effect.Element(A + "srgbClr")?.SetAttributeValue("val", "604020"); break;
                    case "opacity": effect.Descendants(A + "alpha").Single().SetAttributeValue("val", "50000"); break;
                    case "blur": effect.SetAttributeValue("blurRad", "12700"); break;
                    case "mirror-policy": effect.SetAttributeValue("rotWithShape", "1"); break;
                    case "scale": effect.SetAttributeValue("sx", "90000"); break;
                }
            }
            if (mutation == "live-document") { NativeDocumentMutation.RedirectRelatedPart(zip, "", part, "word/changed-document.xml", "officeDocument", xml); }
            else if (mutation == "live-header") { NativeDocumentMutation.RedirectRelatedPart(zip, "word/document.xml", part, "word/changed-header.xml", "header", xml); }
            else { Save(zip, part, xml); }
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "content")); Assert.Empty(ContentExpectations.Check(path, expected, "header"));
        Assert.NotEmpty(ContentExpectations.Check(path, expected, mutation == "live-header" ? "header-shadows" : "shadows"));
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task ImageOpacityAndGeometryRemainIndependentOfShadowIntent(bool opacity) => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "word/document.xml"); var picture = xml.Descendants(P + "pic").First();
            if (opacity) { picture.Descendants(A + "blip").Single().AddFirst(new XElement(A + "alphaModFix", new XAttribute("amt", "50000"))); }
            else
            {
                picture.Descendants(A + "ext").Single().SetAttributeValue("cx", "900000");
                picture.Ancestors(Wp + "inline").Single().Element(Wp + "extent")?.SetAttributeValue("cx", "900000");
            }
            Save(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); Assert.Empty(ContentExpectations.Check(path, expected, "shadows")); Assert.NotEmpty(ContentExpectations.Check(path, expected, "content"));
    });

    [Fact]
    public Task EquivalentEffectDefaultsKeepAllIntent() => fixture.WithCopyAsync((path, expected) =>
    {
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var xml = SpreadsheetConversionTests.ReadXml(zip, "word/document.xml");
            foreach (var effect in xml.Descendants(A + "outerShdw"))
            {
                effect.Attribute("blurRad")?.Remove(); effect.SetAttributeValue("rotWithShape", "false"); effect.SetAttributeValue("sx", "100000"); effect.SetAttributeValue("sy", "100000");
                if ((string?)effect.Descendants(A + "alpha").Single().Attribute("val") == "100000") { effect.Descendants(A + "alpha").Single().Remove(); }
            }
            Save(zip, "word/document.xml", xml);
        }
        Assert.Empty(TargetValidation.Validate(path)); foreach (var intent in new[] { "content", "shadows", "header", "header-shadows" }) { Assert.Empty(ContentExpectations.Check(path, expected, intent)); }
    });

    private static void Save(ZipArchive zip, string part, XDocument xml)
    { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}

public sealed class DocumentImageShadowConversionTests
{
    internal const string Properties = "draw:shadow=\"visible\" draw:shadow-color=\"#204060\" draw:shadow-opacity=\"75%\" draw:shadow-offset-x=\"3pt\" draw:shadow-offset-y=\"4pt\"";

    [Theory]
    [InlineData("draw:shadow=\"visible\"", "draw:shadow=\"VISIBLE\"", ConversionFailure.InvalidInput)]
    [InlineData("draw:shadow-color=\"#204060\"", "draw:shadow-color=\"#12345\"", ConversionFailure.InvalidInput)]
    [InlineData("draw:shadow-opacity=\"75%\"", "draw:shadow-opacity=\"bad%\"", ConversionFailure.InvalidInput)]
    [InlineData("draw:shadow-offset-x=\"3pt\"", "draw:shadow-offset-x=\"xpt\"", ConversionFailure.InvalidInput)]
    [InlineData("draw:shadow-opacity=\"75%\"", "draw:shadow-opacity=\"75.0001%\"", ConversionFailure.UnsupportedInput)]
    [InlineData("draw:shadow-offset-x=\"3pt\"", "draw:shadow-offset-x=\"3000000000pt\"", ConversionFailure.UnsupportedInput)]
    [InlineData("draw:shadow-offset-x=\"3pt\" draw:shadow-offset-y=\"4pt\"", "draw:shadow-offset-x=\"2000000000pt\" draw:shadow-offset-y=\"2000000000pt\"", ConversionFailure.UnsupportedInput)]
    public async Task InvalidAndUnrepresentableShadowsFailUnderBothPolicies(string from, string to, ConversionFailure failure)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var style = "<style:style style:name=\"I\" style:family=\"graphic\"><style:graphic-properties " + Properties.Replace(from, to, StringComparison.Ordinal) + "/></style:style>";
            using var input = TextDocumentImageTests.ImagePackage("<text:p>" + TextDocumentImageTests.Frame("svg:width=\"72pt\" svg:height=\"36pt\"") + "</text:p>", style, "", TextDocumentImageTests.Png, "image/png");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
            var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
            Assert.Equal(failure, error.Failure); Assert.Equal(0, budget.Current);
        }
    }

    [Theory]
    [InlineData("draw:shadow-color=\"#204060\"")]
    [InlineData("draw:shadow-offset-x=\"3pt\"")]
    [InlineData("draw:shadow-offset-y=\"4pt\"")]
    public async Task IncompleteVisibleShadowRequiresDiagnosedOmissionWithoutLosingImage(string omitted)
    {
        foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
        {
            var style = "<style:style style:name=\"I\" style:family=\"graphic\"><style:graphic-properties " + Properties.Replace(omitted, "", StringComparison.Ordinal) + "/></style:style>";
            using var input = TextDocumentImageTests.ImagePackage("<text:p>Keep " + TextDocumentImageTests.Frame("svg:width=\"72pt\" svg:height=\"36pt\"") + "</text:p>", style, "", TextDocumentImageTests.Png, "image/png");
            using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024); var sink = new SpreadsheetConversionTests.DiagnosticSink();
            if (policy == UnsupportedContentHandling.Strict)
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None));
                Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
            }
            else
            {
                await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, sink, CancellationToken.None);
                await TextDocumentHyperlinkTests.Inspect(output.ToArray(), path => Assert.Single(DocumentPictures.Read(path).Placements)); using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
                var xml = SpreadsheetConversionTests.ReadXml(zip, "word/document.xml"); Assert.Empty(xml.Descendants(XName.Get("outerShdw", "http://schemas.openxmlformats.org/drawingml/2006/main")));
            }
            Assert.Contains(sink.Diagnostics, d => d.Message.Contains("shadow", StringComparison.OrdinalIgnoreCase)); Assert.Equal(0, budget.Current);
        }
    }

}
