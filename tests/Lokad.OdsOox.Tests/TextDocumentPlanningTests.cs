using System.IO.Compression;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentPlanningTests
{
    private const string Declaration = "<text:variable-decls><text:variable-decl text:name=\"V\" office:value-type=\"string\"/></text:variable-decls>";
    private const string Assignment = "<text:variable-set text:name=\"V\" office:value-type=\"string\" office:string-value=\"value\">value</text:variable-set>";
    private const string Getter = "<text:variable-get text:name=\"V\">value</text:variable-get>";

    [Theory]
    [InlineData("plain", 2, 0)]
    [InlineData("styled", 2, 0)]
    [InlineData("unused-list-reference", 2, 0)]
    [InlineData("list-reference", 3, 0)]
    [InlineData("region", 3, 0)]
    [InlineData("inherited-paragraph-break", 3, 1)]
    [InlineData("default-paragraph-break", 3, 1)]
    [InlineData("inherited-table-break", 3, 1)]
    [InlineData("body-variable", 3, 0)]
    [InlineData("header", 3, 2)]
    [InlineData("header-variable", 4, 3)]
    [InlineData("header-declaration", 3, 3)]
    [InlineData("header-list", 3, 3)]
    public async Task OnlyRequiredPlanningPassesReadEachPart(string scenario, int contentReads, int styleReads)
    {
        var body = "<text:p>text</text:p>";
        var automatic = "";
        var named = "";
        switch (scenario)
        {
            case "styled":
                body = "<text:p text:style-name=\"P\">text</text:p>";
                automatic = "<style:style style:name=\"P\" style:family=\"paragraph\"><style:text-properties fo:font-weight=\"bold\"/></style:style>";
                break;
            case "unused-list-reference":
                automatic = TextDocumentListTests.Numbers + "<style:style style:name=\"P\" style:family=\"paragraph\" style:list-style-name=\"N\"/>";
                break;
            case "list-reference":
                body = "<text:list><text:list-item><text:p>first</text:p><text:p text:style-name=\"P\">text</text:p></text:list-item></text:list>";
                automatic = TextDocumentListTests.Numbers + "<style:style style:name=\"P\" style:family=\"paragraph\" style:list-style-name=\"N\"/>";
                break;
            case "region":
                body = "<text:section text:name=\"region\"><text:p>text</text:p></text:section>";
                break;
            case "inherited-paragraph-break":
                body = "<text:p text:style-name=\"Child\">text</text:p>";
                automatic = "<style:style style:name=\"Child\" style:family=\"paragraph\" style:parent-style-name=\"Parent\"/>";
                named = "<office:styles><style:style style:name=\"Parent\" style:family=\"paragraph\"><style:paragraph-properties fo:break-before=\"page\" style:page-number=\"7\"/></style:style></office:styles>";
                break;
            case "default-paragraph-break":
                named = "<office:styles><style:default-style style:family=\"paragraph\"><style:paragraph-properties fo:break-before=\"page\" style:page-number=\"7\"/></style:default-style></office:styles>";
                break;
            case "inherited-table-break":
                body = "<text:p>before</text:p><table:table table:style-name=\"Child\"><table:table-column/><table:table-row><table:table-cell><text:p>text</text:p></table:table-cell></table:table-row></table:table>";
                automatic = "<style:style style:name=\"Child\" style:family=\"table\" style:parent-style-name=\"Parent\"/>";
                named = "<office:styles><style:style style:name=\"Parent\" style:family=\"table\"><style:table-properties fo:break-before=\"page\"/></style:style></office:styles>";
                break;
            case "body-variable":
                body = Declaration + "<text:p>text " + Assignment + Getter + "</text:p>";
                break;
            case "header":
                named = Header("<text:p>header</text:p>");
                break;
            case "header-variable":
                body = "<text:user-field-decls><text:user-field-decl text:name=\"User\" office:value-type=\"string\" office:string-value=\"header\"/></text:user-field-decls><text:p>text</text:p>";
                named = Header("<text:p><text:user-field-get text:name=\"User\">header</text:user-field-get></text:p>");
                break;
            case "header-declaration":
                named = Header("<text:user-field-decls><text:user-field-decl text:name=\"User\" office:value-type=\"string\" office:string-value=\"header\"/></text:user-field-decls><text:p><text:user-field-get text:name=\"User\">header</text:user-field-get></text:p>");
                break;
            case "header-list":
                named = TextDocumentHeaderFooterTests.Styles("<style:header><text:list><text:list-item><text:p>first</text:p><text:p text:style-name=\"P\">text</text:p></text:list-item></text:list></style:header>",
                    TextDocumentListTests.Numbers + "<style:style style:name=\"P\" style:family=\"paragraph\" style:list-style-name=\"N\"/>", "");
                break;
            default:
                Assert.Equal("plain", scenario);
                break;
        }
        using var package = Package(body, automatic, named);
        var source = package.ToArray();
        using var content = new ZipPartReadStream(source, "content.xml");
        var bytes = await ConvertBytes(content);
        Assert.Equal(contentReads, content.PartReads);
        if (styleReads != 0)
        {
            using var styles = new ZipPartReadStream(source, "styles.xml");
            Assert.Equal(bytes, await ConvertBytes(styles));
            Assert.Equal(styleReads, styles.PartReads);
        }
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var document = Read(zip, "word/document.xml");
        Assert.Contains("text", Text(document.Root ?? throw new InvalidDataException()));
        if (scenario is "inherited-paragraph-break" or "default-paragraph-break")
        { Assert.Equal("7", (string?)document.Descendants(W + "pgNumType").Single().Attribute(W + "start")); }
        if (scenario is "list-reference" or "header-list")
        {
            var story = scenario == "header-list" ? Read(zip, "word/header1.xml") : document;
            Assert.NotNull(story.Descendants(W + "p").First().Element(W + "pPr")?.Element(W + "numPr"));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2000)]
    public async Task PlainBodyKeepsAllParagraphsWithoutExtraPlanningReads(int paragraphs)
    {
        using var package = Package(string.Concat(Enumerable.Repeat("<text:p>text 世界 🧮</text:p>", paragraphs)), "", "");
        using var input = new ZipPartReadStream(package.ToArray(), "content.xml");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var result = Read(zip, "word/document.xml");
        Assert.Equal(paragraphs, result.Descendants(W + "p").Count());
        Assert.All(result.Descendants(W + "p"), p => Assert.Equal("text 世界 🧮", Text(p)));
        Assert.Equal(2, input.PartReads);
    }

    [Theory]
    [InlineData("<draw:rect><text:variable-get text:name=\"Missing\">cache</text:variable-get></draw:rect>")]
    [InlineData("<draw:rect><text:variable-decls/></draw:rect>")]
    [InlineData("<text:index-body><text:p text:style-name=\"Missing\">cache</text:p></text:index-body>")]
    public async Task OmittedContentStillReceivesRequiredSourceValidation(string body)
    {
        using var package = Package(body, "", "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => TextDocumentConverter.ConvertAsync(package, output,
            new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("content.xml", error.Diagnostic.Part);
        Assert.Equal(0, budget.Current);
        Assert.False(budget.Disposed);
    }

    private static string Header(string content) => TextDocumentHeaderFooterTests.Styles("<style:header>" + content + "</style:header>", "", "");
}
