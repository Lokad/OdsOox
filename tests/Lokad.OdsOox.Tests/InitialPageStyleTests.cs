using System.IO.Compression;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class InitialPageStyleFixture() : SemanticFeatureFixture("initial-page-style.odt.xml",
    "features/initial-page-style-expectations.json", ["content", "layout", "stories"]);

public sealed class InitialPageStyleTests(InitialPageStyleFixture fixture) : IClassFixture<InitialPageStyleFixture>
{
    private const string Main = "word/document.xml";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";

    [Theory]
    [InlineData("text", "content")]
    [InlineData("size", "layout")]
    [InlineData("title-page", "stories")]
    [InlineData("header-binding", "stories")]
    public Task BodyTextGeometryAndOpeningHeaderHaveIndependentIntents(string change, string fails)
        => fixture.WithCopyAsync((path, expected) =>
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var document = Read(zip, Main);
                switch (change)
                {
                    case "text": document.Descendants(W + "t").First().Value = "Replacement."; break;
                    case "size": document.Descendants(W + "pgSz").Single().SetAttributeValue(W + "w", 11900); break;
                    case "title-page": document.Descendants(W + "titlePg").Single().SetAttributeValue(W + "val", 0); break;
                    case "header-binding":
                        var headers = document.Descendants(W + "headerReference").ToArray();
                        var recurring = headers.Single(e => (string?)e.Attribute(W + "type") == "default");
                        headers.Single(e => (string?)e.Attribute(W + "type") == "first")
                            .SetAttributeValue(Relationships + "id", (string?)recurring.Attribute(Relationships + "id"));
                        break;
                }
                zip.GetEntry(Main)?.Delete();
                using var stream = zip.CreateEntry(Main).Open();
                document.Save(stream);
            }
            Assert.Empty(TargetValidation.Validate(path));
            foreach (var intent in new[] { "content", "layout", "stories" })
            {
                Assert.Equal(intent == fails, ContentExpectations.Check(path, expected, intent).Count != 0);
            }
        });

    [Theory]
    [InlineData("Standard", null, 8640)]
    [InlineData("Standard", "", 8640)]
    [InlineData("Internal", "Standard", 8640)]
    [InlineData("Standard", "Custom label", 11520)]
    [InlineData("OnlyOther", null, 11520)]
    public async Task TheEffectiveNameSelectsTheMasterOverTheDefaultLayout(string name, string? displayName, int expectedWidth)
    {
        const string fallback = """
            <office:styles><style:default-page-layout>
              <style:page-layout-properties fo:page-width="8in" fo:margin-left="0.7in"/>
            </style:default-page-layout></office:styles>
            """;
        var master = new XElement(Style + "master-page",
            new XAttribute(Style + "name", name), new XAttribute(Style + "page-layout-name", "Small"));
        master.SetAttributeValue(Style + "display-name", displayName);
        var pageStyles = fallback + TextDocumentPageTests.PageStyles.Replace(
            """<style:master-page style:name="A" style:page-layout-name="Small"/>""", master.ToString(), StringComparison.Ordinal);
        using var input = Package("<text:p>Unstyled body.</text:p>", "", pageStyles);
        var output = await ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(output, path => Assert.Equal(expectedWidth, Assert.Single(DocumentSections.Read(path)).Width));
    }

    [Theory]
    [InlineData(false, 8640)]
    [InlineData(true, 12960)]
    public async Task TheLastDefinitionOfTheBuiltInNameSuppliesTheInitialGeometry(bool secondIsLast, int expectedWidth)
    {
        const string first = """<style:master-page style:name="Standard" style:page-layout-name="Small"/>""";
        const string second = """<style:master-page style:name="Other" style:display-name="Standard" style:page-layout-name="Wide"/>""";
        var styles = TextDocumentPageTests.PageStyles[..TextDocumentPageTests.PageStyles.IndexOf("<office:master-styles>", StringComparison.Ordinal)]
            + "<office:master-styles>" + (secondIsLast ? first + second : second + first) + "</office:master-styles>";
        using var input = Package("", "", styles);
        var output = await ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(output, path => Assert.Equal(expectedWidth, Assert.Single(DocumentSections.Read(path)).Width));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AParagraphOrTableCanSelectAnotherMasterBeforeTheFirstPage(bool table)
    {
        var pageStyles = TextDocumentPageTests.PageStyles.Replace("""style:name="A" style:page-layout-name""",
            """style:name="Standard" style:page-layout-name""", StringComparison.Ordinal);
        var automatic = table
            ? """<style:style style:name="Start" style:family="table" style:master-page-name="B"/>"""
            : """<style:style style:name="Start" style:family="paragraph" style:master-page-name="B"/>""";
        var body = table
            ? """<table:table table:style-name="Start"><table:table-column/><table:table-row><table:table-cell><text:p>Opening.</text:p></table:table-cell></table:table-row></table:table>"""
            : """<text:p text:style-name="Start">Opening.</text:p>""";
        using var input = Package(body + "<text:p>Continued.</text:p>", automatic, pageStyles);
        var output = await ConvertBytes(input);
        await DocumentOutputAssertions.Inspect(output, path =>
        {
            var section = Assert.Single(DocumentSections.Read(path));
            Assert.Equal((12960, 8640, 1080, "upperRoman"), (section.Width, section.Height, section.Left, section.NumberFormat));
        });
    }
}
