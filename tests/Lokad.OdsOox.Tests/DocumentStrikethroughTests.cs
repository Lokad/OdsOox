using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Lokad.OdsOox.FixtureTool;
using static Lokad.OdsOox.Tests.SmallCapsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentStrikethroughTests
{
    private const string Solid = "style:text-line-through-style='solid'";
    private const string Double = "style:text-line-through-type='double'";

    [Theory]
    [InlineData("style:text-line-through-style='solid'", "single")]
    [InlineData("style:text-line-through-style='solid' style:text-line-through-type='double'", "double")]
    [InlineData("style:text-line-through-type='double'", "double")]
    [InlineData("style:text-line-through-style='solid' style:text-line-through-type='single' style:text-line-through-mode='continuous' style:text-line-through-color='font-color' style:text-line-through-width='auto'", "single")]
    [InlineData("style:text-line-through-style='none' style:text-line-through-type='double'", "none")]
    [InlineData("style:text-line-through-style='solid' style:text-line-through-type='none'", "none")]
    public async Task NativeLineCountPreservesTheOriginalText(string attributes, string expected)
    {
        using var source = Source(attributes);
        var target = await ConvertBytes(source);
        await DocumentOutputAssertions.Inspect(target, path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            Check(path, "Editable text", expected);
        });
        using var zip = new ZipArchive(new MemoryStream(target));
        AssertExclusive(Read(zip, "word/document.xml"));
        AssertExclusive(Read(zip, "word/styles.xml"));
    }

    [Fact]
    public async Task ParagraphAndCharacterInheritanceCanSwitchOrClearEitherLine()
    {
        var named = "<office:styles>"
            + Style("Base", "paragraph", null, Solid + " " + Double)
            + Style("Single", "paragraph", "Base", "style:text-line-through-type='single'")
            + Style("Off", "paragraph", "Base", "style:text-line-through-style='none'")
            + Style("Restored", "paragraph", "Off", "style:text-line-through-type='single'")
            + Style("OnInline", "text", null, Solid + " " + Double)
            + Style("OffInline", "text", "OnInline", "style:text-line-through-type='none'")
            + Style("SingleInline", "text", "OffInline", Solid)
            + "</office:styles>";
        const string body = "<text:p text:style-name='Base'>base<text:span text:style-name='OffInline'>cleared</text:span>"
            + "<text:span text:style-name='SingleInline'>single span</text:span>again</text:p>"
            + "<text:p text:style-name='Single'>single para<text:span text:style-name='OnInline'>double span</text:span></text:p>"
            + "<text:p text:style-name='Off'>off para</text:p><text:p text:style-name='Restored'>restored</text:p>";
        using var source = Package(body, "", named);
        var target = await ConvertBytes(source);
        await DocumentOutputAssertions.Inspect(target, path =>
        {
            Check(path, "base", "double");
            Check(path, "cleared", "none");
            Check(path, "single span", "single");
            Check(path, "again", "double");
            Check(path, "single para", "single");
            Check(path, "double span", "double");
            Check(path, "off para", "none");
            Check(path, "restored", "single");
        });
        using var zip = new ZipArchive(new MemoryStream(target));
        Assert.DoesNotContain(Read(zip, "word/styles.xml").Descendants(), p => p.Name == W + "strike" || p.Name == W + "dstrike");
        AssertExclusive(Read(zip, "word/document.xml"));
    }

    [Fact]
    public async Task OrdinaryOnlyStylesKeepTheirNativeLine()
    {
        using var source = Source(Solid);
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(source)));
        Assert.Contains(Read(zip, "word/styles.xml").Descendants(W + "strike"), e => (string?)e.Attribute(W + "val") == "1");
    }

    [Fact]
    public async Task AValidNativeSingleLineDoesNotSatisfyTheDoubleLineIntent()
    {
        using var source = Source(Solid + " " + Double);
        using var target = new MemoryStream();
        target.Write(await ConvertBytes(source));
        using (var zip = new ZipArchive(target, ZipArchiveMode.Update, true))
        {
            const string part = "word/document.xml";
            var xml = Read(zip, part);
            var line = Assert.Single(xml.Descendants(W + "dstrike"));
            line.Name = W + "strike";
            zip.GetEntry(part)?.Delete();
            using var replacement = zip.CreateEntry(part).Open();
            xml.Save(replacement);
        }
        await DocumentOutputAssertions.Inspect(target.ToArray(), path =>
        {
            Assert.Empty(TargetValidation.Validate(path));
            var expected = JsonSerializer.SerializeToElement(new[] { new { text = "Editable text", strikethrough = "double" } });
            Assert.Equal("Run formatting differs: strikethrough", Assert.Single(RunFormattingExpectations.Check(path, expected)));
        });
    }

    [Theory]
    [InlineData("style:text-line-through-style='wave' style:text-line-through-type='double'", "uses solid lines", "double")]
    [InlineData("style:text-line-through-style='solid' style:text-line-through-width='bold'", "automatic thickness", "single")]
    [InlineData("style:text-line-through-style='solid' style:text-line-through-width='1pt'", "automatic thickness", "single")]
    [InlineData("style:text-line-through-style='solid' style:text-line-through-mode='skip-white-space'", "includes interword spaces", "single")]
    [InlineData("style:text-line-through-style='solid' style:text-line-through-color='#000000'", "fixed line color", "single")]
    [InlineData("style:text-line-through-style='solid' style:text-line-through-type='double' style:text-line-through-text='/'", "glyph substitution", "double")]
    [InlineData("style:text-line-through-text='/'", "glyph substitution", "single")]
    public async Task DiagnosticsPreserveTheAvailableNativeEffect(string attributes, string message, string retained)
    {
        using var source = Source(attributes);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(source, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message);
        source.Position = 0;
        sink.Diagnostics.Clear();
        var bytes = await DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Contains(message, Assert.Single(sink.Diagnostics).Message);
        await DocumentOutputAssertions.Inspect(bytes, path => Check(path, "Editable text", retained));
    }

    [Fact]
    public async Task ChildResetsRemoveAllUnsupportedInheritedChoicesBeforeUse()
    {
        var named = "<office:styles>"
            + Style("Effects", "text", null, "style:text-line-through-style='wave' " + Double
                + " style:text-line-through-color='#D72931' style:text-line-through-width='bold' style:text-line-through-mode='skip-white-space' style:text-line-through-text='/'")
            + Style("Reset", "text", "Effects", Solid + " style:text-line-through-color='font-color' style:text-line-through-width='auto'"
                + " style:text-line-through-mode='continuous' style:text-line-through-text=''")
            + Style("Off", "text", "Effects", "style:text-line-through-style='none'") + "</office:styles>";
        using var source = Package("<text:p><text:span text:style-name='Reset'>reset</text:span><text:span text:style-name='Off'>off</text:span></text:p>", "", named);
        await DocumentOutputAssertions.Inspect(await ConvertBytes(source), path =>
        {
            Check(path, "reset", "double");
            Check(path, "off", "none");
        });
    }

    [Theory]
    [InlineData("style", "dashes")]
    [InlineData("type", "triple")]
    [InlineData("mode", "words")]
    [InlineData("width", "-2pt")]
    [InlineData("color", "#00yy12")]
    [InlineData("text-style", "")]
    public async Task InvalidPropertiesFailEvenOnAnUnusedStyle(string property, string value)
    {
        using var source = Package("<text:p>plain</text:p>", Style("Unused", "text", null, $"style:text-line-through-{property}='{value}'"), "");
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            DocumentSettingsTests.Convert(source, UnsupportedContentHandling.AllowLossy, new()));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
    }

    [Fact]
    public async Task NativeListLabelRetainsItsDoubleLineWithoutChangingTheBody()
    {
        var style = "<text:list-style style:name='List'><text:list-level-style-number text:level='1' style:num-format='1'>"
            + $"<style:text-properties {Solid} {Double}/></text:list-level-style-number></text:list-style>";
        using var source = Package("<text:list text:style-name='List'><text:list-item><text:p>body</text:p></text:list-item></text:list>", style, "");
        var target = await ConvertBytes(source);
        using var zip = new ZipArchive(new MemoryStream(target));
        var numbering = Read(zip, "word/numbering.xml");
        var label = numbering.Descendants(W + "lvl").First(p => (string?)p.Attribute(W + "ilvl") == "0");
        Assert.Equal("1", (string?)label.Descendants(W + "dstrike").Single().Attribute(W + "val"));
        AssertExclusive(numbering);
        await DocumentOutputAssertions.Inspect(target, path => Check(path, "body", "none"));
    }

    private static MemoryStream Source(string attributes)
        => Package("<text:p><text:span text:style-name='Effect'>Editable text</text:span></text:p>", Style("Effect", "text", null, attributes), "");
    private static void Check(string path, string text, string strikethrough)
        => Assert.Empty(RunFormattingExpectations.Check(path, JsonSerializer.SerializeToElement(new[] { new { text, strikethrough } })));
    private static void AssertExclusive(XDocument document)
        => Assert.DoesNotContain(document.Descendants(W + "rPr"), r => r.Element(W + "strike") is not null && r.Element(W + "dstrike") is not null);
}
