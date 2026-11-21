using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class TextDocumentStyleTests
{
    [Fact]
    public async Task NamedAndAutomaticStylesPreserveInheritanceResetsAndNestedRuns()
    {
        using var input = Package("""
            <text:p text:style-name="Child">a<text:span text:style-name="Double">b<text:span text:style-name="Reset">c</text:span>d</text:span>e</text:p>
            <text:p text:style-name="Same">local</text:p><text:p>default</text:p>
            """, """
            <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Parent">
              <style:text-properties fo:font-weight="normal" fo:font-style="italic"/>
              <style:paragraph-properties fo:text-indent="-6pt"/>
            </style:style>
            <style:style style:name="Same" style:family="paragraph"><style:paragraph-properties fo:text-align="right"/></style:style>
            <style:style style:name="Double" style:family="text" style:parent-style-name="DoubleParent"><style:text-properties style:text-underline-style="solid"/></style:style>
            <style:style style:name="Reset" style:family="text"><style:text-properties fo:font-style="normal" style:text-underline-style="none"/></style:style>
            """, """
            <office:font-face-decls><style:font-face style:name="Serif" svg:font-family="'Liberation Serif'"/></office:font-face-decls>
            <office:styles>
              <style:default-style style:family="paragraph"><style:text-properties style:font-name="Serif" fo:font-size="11pt"/><style:paragraph-properties fo:margin-bottom="6pt"/></style:default-style>
              <style:style style:name="Parent" style:display-name="Parent style" style:family="paragraph"><style:text-properties fo:font-weight="bold" fo:color="#123abc"/><style:paragraph-properties fo:text-align="center" fo:margin-left="12pt"/></style:style>
              <style:style style:name="Same" style:family="paragraph"><style:paragraph-properties fo:text-align="left"/></style:style>
              <style:style style:name="DoubleParent" style:family="text"><style:text-properties style:text-underline-type="double"/></style:style>
            </office:styles>
            """);
        var bytes = await ConvertBytes(input);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        var runs = paragraphs[0].Elements(W + "r").ToArray();
        Assert.Equal("abcde", Text(paragraphs[0]));
        Assert.Equal(new[] { "0", "0", "0", "0", "0" }, runs.Select(r => Val(r.Element(W + "rPr"), "b")));
        Assert.Equal(new[] { "1", "1", "0", "1", "1" }, runs.Select(r => Val(r.Element(W + "rPr"), "i")));
        Assert.Equal(new[] { "none", "double", "none", "double", "none" }, runs.Select(r => Val(r.Element(W + "rPr"), "u")));
        Assert.All(runs, r => Assert.Equal("123ABC", Val(r.Element(W + "rPr"), "color")));
        Assert.All(runs, r => Assert.Equal("22", Val(r.Element(W + "rPr"), "sz")));
        Assert.All(runs, r => Assert.Equal("Liberation Serif", (string?)r.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii")));
        var properties = paragraphs[0].Element(W + "pPr");
        Assert.Equal("center", Val(properties, "jc"));
        Assert.Equal("240", (string?)properties?.Element(W + "ind")?.Attribute(W + "left"));
        Assert.Equal("120", (string?)properties?.Element(W + "ind")?.Attribute(W + "hanging"));
        Assert.Null(properties?.Element(W + "spacing")?.Attribute(W + "after"));
        Assert.Equal("right", Val(paragraphs[1].Element(W + "pPr"), "jc"));
        var styles = Read(zip, "word/styles.xml");
        var styleDefinitions = styles.Descendants(W + "style").ToArray();
        Assert.Equal(7, styleDefinitions.Length);
        Assert.Contains(styleDefinitions, s => Val(s, "name") == "Parent style" && (string?)s.Attribute(W + "type") == "paragraph");
        Assert.All(paragraphs.Take(2), p => Assert.Contains(styleDefinitions, s => (string?)s.Attribute(W + "styleId") == Val(p.Element(W + "pPr"), "pStyle")));
        var boundStyle = Assert.Single(styleDefinitions, s => (string?)s.Attribute(W + "styleId") == Val(properties, "pStyle"));
        var parentStyle = Assert.Single(styleDefinitions, s => (string?)s.Attribute(W + "styleId") == Val(boundStyle, "basedOn"));
        Assert.Equal("Parent style", Val(parentStyle, "name"));
        Assert.Null(boundStyle.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "after"));
        Assert.Equal("120", (string?)parentStyle.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "after"));
        var path = Path.Combine(Path.GetTempPath(), "OdsOox-styles-" + Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            await File.WriteAllBytesAsync(path, bytes);
            Assert.Empty(TargetValidation.Validate(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParentMarginEditsReachNamedAndAutomaticDescendantsThroughTheActiveStyles()
    {
        using var input = Package("""
            <text:p text:style-name="Child">named</text:p>
            <text:p text:style-name="Auto">automatic</text:p>
            <text:p text:style-name="Same">equal override</text:p>
            <text:p text:style-name="Reset">reset</text:p>
            """, """
            <style:style style:name="Auto" style:family="paragraph" style:parent-style-name="Child">
              <style:paragraph-properties fo:margin-bottom="16pt"/>
            </style:style>
            <style:style style:name="Same" style:family="paragraph" style:parent-style-name="Base">
              <style:paragraph-properties fo:margin-top="12pt"/>
            </style:style>
            """, """
            <office:styles>
              <style:style style:name="Base" style:family="paragraph">
                <style:paragraph-properties fo:margin-top="12pt" fo:margin-bottom="8pt"/>
              </style:style>
              <style:style style:name="Child" style:family="paragraph" style:parent-style-name="Base"/>
              <style:style style:name="Reset" style:family="paragraph" style:parent-style-name="Child">
                <style:paragraph-properties fo:margin-top="0pt" fo:margin-bottom="0pt"/>
              </style:style>
            </office:styles>
            """);
        using var output = new MemoryStream();
        output.Write(await ConvertBytes(input));
        output.Position = 0;
        NativeDocumentMutation.Redirect(output, "styles.xml", "active-styles.xml", "styles");
        await CheckMargins(240, 160);

        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            const string part = "word/active-styles.xml";
            var xml = Read(zip, part);
            var equalOverride = xml.Descendants(W + "style").Single(s => Val(s, "name") == "Same");
            Assert.Equal("240", (string?)equalOverride.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "before"));
            var rootStyle = xml.Descendants(W + "style").Single(s => Val(s, "name") == "Base");
            var spacing = Assert.Single(rootStyle.Descendants(W + "spacing"));
            spacing.SetAttributeValue(W + "before", "600");
            spacing.SetAttributeValue(W + "after", "440");
            zip.GetEntry(part)?.Delete();
            using var active = zip.CreateEntry(part).Open();
            xml.Save(active);
        }
        await CheckMargins(600, 440);

        Task CheckMargins(int before, int after) => DocumentLayoutSettingsTests.Inspect(output.ToArray(), path =>
        {
            var intent = JsonSerializer.SerializeToElement(new[]
            {
                new { index = 0, before, after },
                new { index = 1, before, after = 320 },
                new { index = 2, before = 240, after },
                new { index = 3, before = 0, after = 0 }
            });
            Assert.Empty(ParagraphFormattingExpectations.Check(path, intent));
        });
    }

    [Fact]
    public async Task EqualCellOverridesAndExplicitResetsRemainIndependentOfParagraphStyle()
    {
        using var input = Package("""
            <text:p text:style-name="Inherit">body</text:p>
            <table:table><table:table-column/><table:table-row><table:table-cell table:style-name="Cell">
              <text:p text:style-name="Inherit">cell</text:p>
              <text:p text:style-name="Set">named</text:p>
            </table:table-cell></table:table-row></table:table>
            """, """
            <style:style style:name="Cell" style:family="table-cell">
              <style:paragraph-properties fo:margin-top="6pt" fo:margin-bottom="0pt"/>
            </style:style>
            """, """
            <office:styles>
              <style:default-style style:family="paragraph"><style:paragraph-properties fo:margin-top="6pt" fo:margin-bottom="12pt"/></style:default-style>
              <style:style style:name="Inherit" style:family="paragraph"/>
              <style:style style:name="Set" style:family="paragraph"><style:paragraph-properties fo:margin-top="6pt"/></style:style>
            </office:styles>
            """);
        var bytes = await ConvertBytes(input);
        await DocumentLayoutSettingsTests.Inspect(bytes, _ => { });
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var paragraphs = Read(zip, "word/document.xml").Descendants(W + "p").ToArray();
        Assert.Equal(new[] { "body", "cell", "named" }, paragraphs.Select(Text));
        var margins = paragraphs.Select(p => p.Element(W + "pPr")?.Element(W + "spacing")).ToArray();
        Assert.Null(margins[0]);
        Assert.Equal("120", (string?)margins[1]?.Attribute(W + "before"));
        Assert.Null(margins[2]?.Attribute(W + "before"));
        Assert.All(margins.Skip(1), margin => Assert.Equal("0", (string?)margin?.Attribute(W + "after")));
    }

    [Fact]
    public async Task CharacterDefaultsFillMissingPropertiesAfterEnclosingSourceStyles()
    {
        using var input = Package("<text:p text:style-name=\"P\">a<text:span text:style-name=\"T\">b</text:span>c</text:p>", "", """
            <office:styles>
            <style:default-style style:family="text"><style:text-properties fo:font-size="20pt" fo:font-weight="bold"/></style:default-style>
            <style:style style:name="P" style:family="paragraph"><style:text-properties fo:font-size="12pt"/></style:style>
            <style:style style:name="T" style:family="text"><style:text-properties fo:font-style="italic"/></style:style>
            </office:styles>
            """);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var runs = Read(zip, "word/document.xml").Descendants(W + "r").ToArray();
        Assert.Equal(new[] { "a", "b", "c" }, runs.Select(Text));
        Assert.All(runs, r => Assert.Equal("24", Val(r.Element(W + "rPr"), "sz")));
        Assert.Equal(new[] { "0", "1", "0" }, runs.Select(r => Val(r.Element(W + "rPr"), "b")));
        Assert.Equal(new[] { "0", "1", "0" }, runs.Select(r => Val(r.Element(W + "rPr"), "i")));
    }

    [Fact]
    public async Task AuthoredStyleDisplayNamesPreserveAttributeWhitespace()
    {
        using var input = Package("<text:p text:style-name=\"P\">x</text:p>", """
            <style:style style:name="P" style:family="paragraph" style:display-name="Style&#13;&#10;&#9;世界"/>
            """, "");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        var style = Read(zip, "word/styles.xml").Descendants(W + "style").Single();
        Assert.Equal("Style\r\n\t世界", Val(style, "name"));
    }

    [Fact]
    public async Task FontFallbackListsFailStrictlyAndLossyModeKeepsTheFirstQuotedFamily()
    {
        using var input = Package("<text:p text:style-name=\"P\">x</text:p>", """
            <style:style style:name="P" style:family="paragraph"><style:text-properties fo:font-family="'Liberation Serif', 'Arial'"/></style:style>
            """, "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(0, budget.Current);
        input.Position = 0;
        output.SetLength(0);
        sink.Diagnostics.Clear();
        await TextDocumentConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(ConversionDiagnosticSeverity.Warning, Assert.Single(sink.Diagnostics).Severity);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read, true);
        var run = Read(zip, "word/document.xml").Descendants(W + "r").Single();
        Assert.Equal("Liberation Serif", (string?)run.Element(W + "rPr")?.Element(W + "rFonts")?.Attribute(W + "ascii"));
        Assert.Equal(0, budget.Current);
    }

    [Fact]
    public async Task DeepInheritanceAndNestedSpansAreIterative()
    {
        var named = new StringBuilder("<office:styles>");
        for (var index = 0; index < 1200; index++)
        {
            named.Append("<style:style style:name=\"S").Append(index).Append("\" style:family=\"text\"");
            if (index < 1199) { named.Append(" style:parent-style-name=\"S").Append(index + 1).Append('"'); }
            named.Append("><style:text-properties fo:font-weight=\"bold\"/></style:style>");
        }
        named.Append("</office:styles>");
        var nested = string.Concat(Enumerable.Repeat("<text:span text:style-name=\"S0\">", 1024)) + "x"
            + string.Concat(Enumerable.Repeat("</text:span>", 1024));
        using var input = Package("<text:p>" + nested + "</text:p>", "", named.ToString());
        var bytes = await ConvertBytes(input);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var run = Read(zip, "word/document.xml").Descendants(W + "r").Single();
        Assert.Equal("x", Text(run));
        Assert.Equal("1", Val(run.Element(W + "rPr"), "b"));
    }

    [Theory]
    [InlineData("<style:style style:name=\"A\" style:family=\"text\" style:parent-style-name=\"B\"/>")]
    [InlineData("<style:style style:name=\"A\" style:family=\"text\" style:parent-style-name=\"A\"/>")]
    [InlineData("<style:style style:name=\"A\" style:family=\"text\"/><style:style style:name=\"A\" style:family=\"text\"/>")]
    [InlineData("<style:style style:name=\"A\" style:family=\"paragraph\"/>")]
    public async Task InvalidStyleGraphsAndFamilyReferencesFailWithoutSilentFallback(string named)
    {
        using var input = Package("<text:p><text:span text:style-name=\"A\">x</text:span></text:p>", "", "<office:styles>" + named + "</office:styles>");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, output, budget, sink, CancellationToken.None));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal(0, budget.Current);
    }

    private static string? Val(System.Xml.Linq.XElement? element, string name) => (string?)element?.Element(W + name)?.Attribute(W + "val");
}
