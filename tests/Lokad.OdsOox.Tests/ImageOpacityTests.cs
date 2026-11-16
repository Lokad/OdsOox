using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;

namespace Lokad.OdsOox.Tests;

public sealed class ImageOpacityTests
{
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static string Expectations => Path.Combine(AppContext.BaseDirectory, "fixtures/features/image-opacity-expectations.json");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefaultsNamedParentsAutomaticOverridesAndOpaqueResetsMeetIndependentIntent(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "image-opacity.odt.xml" : "image-opacity.ods.xml");
        await Inspect(fixture.Output, document, path => Assert.Empty(ContentExpectations.CheckNative(path, Expectations, "image-opacity")));
    }

    [Theory]
    [InlineData("0%", 0)]
    [InlineData("100%", 100000)]
    [InlineData("00%", 0)]
    [InlineData("000%", 0)]
    [InlineData("000050.00000%", 50000)]
    [InlineData("-0.0000%", 0)]
    [InlineData("000100.000%", 100000)]
    [InlineData(".5%", 500)]
    [InlineData("99.%", 99000)]
    [InlineData("0.001%", 1)]
    [InlineData("99.999%", 99999)]
    [InlineData(" 12.345000%\t", 12345)]
    [InlineData("100.000000000000000000000000000000000000000%", 100000)]
    public async Task ExactSourcePercentagesHaveTheSameNativeMeaningInBothFamilies(string value, int expected)
    {
        foreach (var document in new[] { false, true })
        {
            using var input = Source(document, value);
            var output = await Convert(input, document, UnsupportedContentHandling.Strict);
            await Inspect(output, document, path =>
            {
                using var zip = ZipFile.OpenRead(path);
                var part = document ? "word/document.xml" : "xl/drawings/drawing1.xml";
                var xml = TextDocumentConversionTests.Read(zip, part);
                var effect = xml.Descendants(A + "alphaModFix").SingleOrDefault();
                Assert.Equal(expected == 100000 ? null : expected.ToString(System.Globalization.CultureInfo.InvariantCulture), (string?)effect?.Attribute("amt"));
                if (document) { Assert.Equal(expected, Assert.Single(DocumentPictures.Read(path).Placements).Opacity); }
            });
        }
    }

    [Theory]
    [InlineData("-1%", ConversionFailure.InvalidInput)]
    [InlineData("101%", ConversionFailure.InvalidInput)]
    [InlineData("100.001%", ConversionFailure.InvalidInput)]
    [InlineData("000101%", ConversionFailure.InvalidInput)]
    [InlineData("-0000.0001%", ConversionFailure.InvalidInput)]
    [InlineData("+50%", ConversionFailure.InvalidInput)]
    [InlineData("NaN%", ConversionFailure.InvalidInput)]
    [InlineData("1e1%", ConversionFailure.InvalidInput)]
    [InlineData("50", ConversionFailure.InvalidInput)]
    [InlineData(".%", ConversionFailure.InvalidInput)]
    [InlineData("12.3456%", ConversionFailure.UnsupportedInput)]
    [InlineData("0.000000000000000000000000000000000000000001%", ConversionFailure.UnsupportedInput)]
    public async Task InvalidAndOverPrecisePercentagesNeverRoundOrBecomeLossySuccess(string value, ConversionFailure failure)
    {
        foreach (var document in new[] { false, true })
        {
            foreach (var policy in new[] { UnsupportedContentHandling.Strict, UnsupportedContentHandling.AllowLossy })
            {
                using var input = Source(document, value);
                var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, policy));
                Assert.Equal(failure, error.Failure);
                Assert.Equal("content.xml", error.Diagnostic.Part);
                Assert.Contains("opacity", error.Diagnostic.Message, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpacityIsIndependentOfFillOpacityAndNamespacePrefixSpelling(bool document)
    {
        using var first = Source(document, "25%");
        var baseline = await Convert(first, document, UnsupportedContentHandling.Strict);
        first.Position = 0;
        Change(first, "content.xml", xml =>
        {
            xml.Descendants(Style + "graphic-properties").Single().SetAttributeValue(Draw + "opacity", "100%");
            xml.Root?.SetAttributeValue(XNamespace.Xmlns + "alias", Draw.NamespaceName);
            xml.Root?.Attribute(XNamespace.Xmlns + "draw")?.Remove();
        });
        Assert.Equal(baseline, await Convert(first, document, UnsupportedContentHandling.Strict));
    }

    [Theory]
    [InlineData(false, "change")]
    [InlineData(true, "change")]
    [InlineData(false, "remove")]
    [InlineData(true, "remove")]
    [InlineData(false, "equivalent")]
    [InlineData(true, "equivalent")]
    [InlineData(false, "live")]
    [InlineData(true, "live")]
    public async Task IndependentOpacityIntentFollowsLiveBindingsAndAcceptsEquivalentMultipliers(bool document, string change)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "image-opacity.odt.xml" : "image-opacity.ods.xml");
        using var output = Copy(fixture.Output);
        var part = document ? "word/document.xml" : "xl/drawings/drawing1.xml";
        if (change == "live")
        {
            if (document) { NativeDocumentMutation.Redirect(output, "document.xml", "current.xml", "officeDocument"); part = "word/current.xml"; }
            else
            {
                using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
                {
                    var active = "xl/drawings/current.xml";
                    Write(zip, active, TextDocumentConversionTests.Read(zip, part));
                    Write(zip, "xl/drawings/_rels/current.xml.rels", TextDocumentConversionTests.Read(zip, "xl/drawings/_rels/drawing1.xml.rels"));
                    var types = TextDocumentConversionTests.Read(zip, "[Content_Types].xml");
                    var declaration = new XElement(types.Root?.Elements().Single(node => (string?)node.Attribute("PartName") == "/" + part) ?? throw new InvalidDataException());
                    declaration.SetAttributeValue("PartName", "/" + active); types.Root?.Add(declaration); Write(zip, "[Content_Types].xml", types);
                    var links = TextDocumentConversionTests.Read(zip, "xl/worksheets/_rels/sheet1.xml.rels");
                    links.Root?.Elements().Single(node => ((string?)node.Attribute("Type"))?.EndsWith("/drawing", StringComparison.Ordinal) == true).SetAttributeValue("Target", "../drawings/current.xml");
                    Write(zip, "xl/worksheets/_rels/sheet1.xml.rels", links); part = active;
                }
                output.Position = 0;
            }
        }
        Change(output, part, xml =>
        {
            var effect = xml.Descendants(A + "alphaModFix").First();
            if (change == "remove") { effect.Remove(); }
            else if (change == "equivalent")
            { effect.SetAttributeValue("amt", "50000"); effect.AddAfterSelf(new XElement(A + "alphaModFix", new XAttribute("amt", "50000"))); }
            else { effect.SetAttributeValue("amt", "50000"); }
        });
        await Inspect(output.ToArray(), document, path =>
        {
            var errors = ContentExpectations.CheckNative(path, Expectations, "image-opacity");
            if (change == "equivalent") { Assert.Empty(errors); }
            else { Assert.NotEmpty(errors); }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingOpaquePictureIntentRejectsAnAddedAlphaEffect(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "images.odt.xml" : "pictures.ods.xml");
        using var output = Copy(fixture.Output);
        var part = document ? "word/document.xml" : "xl/drawings/drawing1.xml";
        if (document) { NativeDocumentMutation.Redirect(output, "document.xml", "current.xml", "officeDocument"); part = "word/current.xml"; }
        Change(output, part, xml => xml.Descendants(A + "blip").First().Add(new XElement(A + "alphaModFix", new XAttribute("amt", "25000"))));
        await Inspect(output.ToArray(), document, path => Assert.NotEmpty(ContentExpectations.CheckNative(path,
            Path.Combine(AppContext.BaseDirectory, document ? "fixtures/expectations.json" : "fixtures/features/expectations.json"), document ? "images" : "pictures")));
    }

    [Theory]
    [InlineData("headers", 50000)]
    [InlineData("notes", 25000)]
    public async Task HeaderAndNotePicturesUseTheSameStyleAndNativeEffectMapping(string name, int expected)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(name + ".odt.xml");
        using var input = Copy(fixture.Input);
        Change(input, "styles.xml", xml =>
        {
            xml.Root?.Element(XName.Get("styles", "urn:oasis:names:tc:opendocument:xmlns:office:1.0"))?.Add(
                new XElement(Style + "default-style", new XAttribute(Style + "family", "graphic"),
                    new XElement(Style + "graphic-properties", new XAttribute(Draw + "image-opacity", "25%"))));
            if (name == "headers")
            { xml.Descendants(Style + "style").Single(node => (string?)node.Attribute(Style + "name") == "G").Add(new XElement(Style + "graphic-properties", new XAttribute(Draw + "image-opacity", "50%"))); }
        });
        var output = await Convert(input, true, UnsupportedContentHandling.Strict);
        await Inspect(output, true, path =>
        {
            using var zip = ZipFile.OpenRead(path); var errors = new List<string>();
            var main = DocumentPackage.RelatedPart(zip, "", "officeDocument", errors, true) ?? throw new InvalidDataException();
            var links = TextDocumentConversionTests.Read(zip, "word/_rels/document.xml.rels"); var count = 0;
            foreach (var link in links.Root?.Elements() ?? [])
            {
                var type = (string?)link.Attribute("Type") ?? ""; var kind = type[(type.LastIndexOf('/') + 1)..];
                if (kind is not ("header" or "footnotes" or "endnotes")) { continue; }
                var part = DocumentPackage.RelatedPart(zip, main, kind, (string?)link.Attribute("Id"), errors, true) ?? throw new InvalidDataException();
                var pictures = DocumentPictures.Read(path, part); Assert.Empty(pictures.Errors);
                foreach (var picture in pictures.Placements) { count++; Assert.Equal(expected, picture.Opacity); }
            }
            Assert.Empty(errors); Assert.Equal(1, count);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnusedGraphicStyleStillValidatesItsKnownOpacityValue(bool document)
    {
        using var input = Source(document, "101%");
        Change(input, "content.xml", xml => xml.Descendants(Draw + "frame").Remove());
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, document, UnsupportedContentHandling.AllowLossy));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Contains("opacity", error.Diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpacityAdmissionAndCancellationRefundTheBorrowedRoot(bool document)
    {
        var fixture = await FeatureFixtureSource.CreateAsync(document ? "image-opacity.odt.xml" : "image-opacity.ods.xml");
        await ConversionAdmissionAssertions.SweepAsync(fixture.Input, document ? TextDocumentConversionTests.Convert : SpreadsheetConversionTests.Convert, 32 * 1024 * 1024);
    }

    private static MemoryStream Source(bool document, string opacity)
    {
        var style = "<style:style style:name=\"I\" style:family=\"graphic\"><style:graphic-properties xmlns:draw=\"" + Draw.NamespaceName + "\" draw:image-opacity=\"" + opacity + "\"/></style:style>";
        return document
            ? TextDocumentImageTests.ImagePackage("<text:p>" + TextDocumentImageTests.Frame("svg:width=\"72pt\" svg:height=\"48pt\"") + "</text:p>", style, "", TextDocumentImageTests.Png, "image/png")
            : SpreadsheetImageTests.Source(SpreadsheetImageTests.Table(SpreadsheetImageTests.Cell(SpreadsheetImageTests.Frame("draw:style-name=\"I\" svg:width=\"72pt\" svg:height=\"48pt\""), "", "")), style, TextDocumentImageTests.Png, "image/png");
    }

    private static async Task<byte[]> Convert(MemoryStream input, bool document, UnsupportedContentHandling policy)
    {
        using var output = new MemoryStream(); using var budget = new TrackingBudget(32 * 1024 * 1024);
        try
        {
            if (document) { await TextDocumentConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); }
            else { await SpreadsheetConverter.ConvertAsync(input, output, new(policy), budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None); }
            return output.ToArray();
        }
        finally { Assert.Equal(0, budget.Current); Assert.True(input.CanRead && output.CanWrite); }
    }

    private static Task Inspect(byte[] bytes, bool document, Action<string> inspect)
        => document ? DocumentOutputAssertions.Inspect(bytes, inspect) : SpreadsheetOutputAssertions.Inspect(bytes, inspect);

    private static void Change(MemoryStream input, string part, Action<XDocument> change)
    {
        using (var zip = new ZipArchive(input, ZipArchiveMode.Update, true))
        {
            var xml = TextDocumentConversionTests.Read(zip, part); change(xml); Write(zip, part, xml);
        }
        input.Position = 0;
    }

    private static MemoryStream Copy(byte[] bytes) { var result = new MemoryStream(); result.Write(bytes); result.Position = 0; return result; }
    private static void Write(ZipArchive zip, string part, XDocument xml) { zip.GetEntry(part)?.Delete(); using var stream = zip.CreateEntry(part).Open(); xml.Save(stream); }
}
