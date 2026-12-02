using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetShapeLanguageTests
{
    private static readonly XNamespace A = SpreadsheetImageTests.A;

    [Fact]
    public async Task MixedScriptsKeepTheirInheritedLanguagesAndLocalSpanOverride()
    {
        using var source = Shape("""
            <style:default-style style:family="paragraph">
              <style:text-properties fo:language="de" fo:country="DE"/>
            </style:default-style>
            <style:style style:name="Graphics" style:family="graphic">
              <style:text-properties fo:language="fr" fo:country="FR"
                  style:language-asian="zh" style:country-asian="TW" style:language-complex="ar" style:country-complex="SA"/>
            </style:style>
            <style:style style:name="Local" style:family="paragraph">
              <style:text-properties fo:country="CA"/>
            </style:style>
            <style:style style:name="Override" style:family="text">
              <style:text-properties style:rfc-language-tag="fr-FR-x-sample"/>
            </style:style>
            """, "<text:p text:style-name=\"Local\">avant <text:span text:style-name=\"Override\">bonjour</text:span> 中文 العربية</text:p><text:p>suite</text:p>");
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        var drawing = Drawing(output);
        var runs = drawing.Descendants(A + "r").Select(run =>
            (run.Element(A + "t")?.Value, (string?)run.Element(A + "rPr")?.Attribute("lang")));
        Assert.Equal([("avant ", "fr-CA"), ("bonjour", "fr-FR-x-sample"), (" ", "fr-CA"), ("中文 ", "zh-TW"), ("العربية", "ar-SA"), ("suite", "fr-FR")], runs);
        Assert.Empty(drawing.Descendants(A + "defRPr").Attributes("lang"));
    }

    [Fact]
    public async Task DefaultGraphicNonePairStillRequiresSpreadsheetLossPermission()
    {
        using var source = SpreadsheetStyleTests.Package("""
            <office:styles>
              <style:default-style style:family="graphic">
                <style:text-properties fo:language="none" fo:country="none"/>
              </style:default-style>
            </office:styles>
            """, "", """<table:table table:name="Languages"><table:table-row/></table:table>""");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        var warning = Assert.Single(sink.Diagnostics);
        Assert.Equal("styles.xml", warning.Part);
        Assert.Contains("Latin language and country are both none", warning.Message, StringComparison.Ordinal);
        Assert.Equal(0, budget.Current);
    }

    [Theory]
    [InlineData("")] [InlineData("<text:p/>")]
    public async Task AnEmptyShapeKeepsItsSingleInsertionLanguage(string body)
    {
        using var source = Shape("""
            <style:style style:name="Graphics" style:family="graphic">
              <style:text-properties style:language-asian="ja" style:country-asian="JP"/>
            </style:style>
            """, body);
        using var output = await SpreadsheetFormulaTests.Convert(source);
        await SpreadsheetFormulaTests.Validate(output);
        var paragraph = Assert.Single(Drawing(output).Descendants(A + "p"));
        Assert.Empty(paragraph.Elements(A + "r"));
        Assert.Equal("ja-JP", (string?)paragraph.Element(A + "endParaRPr")?.Attribute("lang"));
        Assert.Equal("ja-JP", (string?)paragraph.Element(A + "pPr")?.Element(A + "defRPr")?.Attribute("lang"));
    }

    [Fact]
    public async Task ConflictingEmptyShapeLanguagesRequireLossPermission()
    {
        using var source = Shape("""
            <style:style style:name="Graphics" style:family="graphic">
              <style:text-properties fo:language="fr" fo:country="FR" style:language-asian="ja" style:country-asian="JP"/>
            </style:style>
            """, "");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains("insertion point", Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        Assert.Equal("fr-FR", (string?)Assert.Single(Drawing(output).Descendants(A + "endParaRPr")).Attribute("lang"));
    }

    [Theory]
    [InlineData("cell", "worksheet cells")] [InlineData("note", "Excel notes")] [InlineData("header", "print headers")]
    public async Task ActiveLanguageFormattingOutsideShapesRetainsTextWithADiagnostic(string story, string diagnostic)
    {
        var common = """<office:styles><style:style style:name="Locale" style:family="text"><style:text-properties fo:language="fr" fo:country="CA"/></style:style></office:styles>""";
        const string paragraph = """<text:p><text:span text:style-name="Locale">bonjour</text:span></text:p>""";
        var cells = story == "cell" ? "<table:table-cell office:value-type=\"string\">" + paragraph + "</table:table-cell>"
            : "<table:table-cell>" + SpreadsheetCommentTests.Note(paragraph, "") + "</table:table-cell>";
        if (story == "header")
        {
            common += "<office:automatic-styles><style:page-layout style:name=\"Page\"><style:page-layout-properties/><style:header-style><style:header-footer-properties svg:height=\"1cm\"/></style:header-style></style:page-layout></office:automatic-styles>"
                + "<office:master-styles><style:master-page style:name=\"Master\" style:page-layout-name=\"Page\"><style:header>" + paragraph + "</style:header></style:master-page></office:master-styles>";
            cells = "";
        }
        using var source = SpreadsheetStyleTests.Package(common, "", "<table:table table:name=\"Text\"><table:table-row>" + cells + "</table:table-row></table:table>");
        await SpreadsheetPrintTests.Reject(source, ConversionFailure.UnsupportedContent);
        source.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(32 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(source, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Contains(diagnostic, Assert.Single(sink.Diagnostics).Message);
        Assert.Equal(0, budget.Current);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var storyText = story == "note" ? SpreadsheetCommentTests.Notes(zip).Root?.Value : SpreadsheetPrintTests.Sheet(zip).Value;
        Assert.Contains("bonjour", storyText);
    }

    private static XDocument Drawing(MemoryStream output)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        return SpreadsheetConversionTests.ReadXml(zip, "xl/drawings/drawing1.xml");
    }

    private static MemoryStream Shape(string styles, string body) => SpreadsheetStyleTests.Package($"""
        <office:styles xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
          <style:default-style style:family="graphic">
            <style:graphic-properties draw:fill="none" draw:stroke="none" fo:wrap-option="wrap"/>
          </style:default-style>
          {styles}
        </office:styles>
        """, "", $"""
        <table:table table:name="Languages" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0">
          <table:shapes><draw:frame draw:style-name="Graphics" svg:x="1in" svg:y="1in" svg:width="4in" svg:height="1in">
            <draw:text-box>{body}</draw:text-box>
          </draw:frame></table:shapes><table:table-row/>
        </table:table>
        """);
}
