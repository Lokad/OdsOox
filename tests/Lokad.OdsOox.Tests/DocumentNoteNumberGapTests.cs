using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentNoteTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentNoteNumberGapTests
{
    private const string Setting = "NoGapAfterNoteNumber";
    private const string GapDiagnostic = "Word can omit Writer's automatic gap after a note number in a hanging paragraph.";
    private const string Styles = """
        <style:style style:name="Hanging" style:family="paragraph">
          <style:paragraph-properties fo:margin-left="24pt" fo:text-indent="-24pt"/>
        </style:style>
        <style:style style:name="Centered" style:family="paragraph" style:parent-style-name="Hanging">
          <style:paragraph-properties fo:text-align="center"/>
        </style:style>
        <style:style style:name="End" style:family="paragraph" style:parent-style-name="Hanging">
          <style:paragraph-properties fo:text-align="end"/>
        </style:style>
        <style:style style:name="Inherited" style:family="paragraph" style:parent-style-name="Hanging"/>
        <style:style style:name="FirstLine" style:family="paragraph" style:parent-style-name="Hanging">
          <style:paragraph-properties fo:text-indent="12pt"/>
        </style:style>
        """;

    [Theory]
    [InlineData("footnote", "true", "1", false)]
    [InlineData("endnote", "1", "*", false)]
    [InlineData("footnote", null, "1", true)]
    [InlineData("endnote", "false", "*", true)]
    public async Task HangingNotesKeepTheirNativeBindingsAndAuthoredSpacing(string kind, string? setting, string citation, bool diagnose)
    {
        const string body = """
            <text:p text:style-name="Inherited"><text:s text:c="2"/>first<text:tab/>tab<text:line-break/>second</text:p>
            <text:p text:style-name="Hanging">continuation</text:p>
            """;
        using var input = Source(Note(kind, citation, body, ""), setting);
        using var zip = new ZipArchive(new MemoryStream(await ConvertAsync(input, diagnose)));
        var reference = Assert.Single(Read(zip, "word/document.xml").Descendants(W + (kind + "Reference")));
        var note = Read(zip, $"word/{kind}s.xml").Descendants(W + kind).Single(n => (string?)n.Attribute(W + "id") == (string?)reference.Attribute(W + "id"));
        var paragraphs = note.Elements(W + "p").ToArray();
        Assert.Equal(new[] { (citation == "*" ? "*" : "") + "  first\ttab\nsecond", "continuation" }, paragraphs.Select(Text));
        Assert.Equal("480", (string?)paragraphs[0].Element(W + "pPr")?.Element(W + "ind")?.Attribute(W + "hanging"));
        Assert.Equal(citation == "*" ? "1" : null, (string?)reference.Attribute(W + "customMarkFollows"));
        Assert.Equal(citation == "*" ? 0 : 1, note.Descendants(W + (kind + "Ref")).Count());
    }

    [Theory]
    [InlineData("Hanging", "", false)]
    [InlineData("Hanging", "<text:bookmark text:name=\"point\"/>", false)]
    [InlineData("Hanging", "<text:line-break/>first", false)]
    [InlineData("Hanging", "first<text:line-break/>second", true)]
    [InlineData("Centered", "", true)]
    [InlineData("End", "<text:line-break/>first", true)]
    [InlineData("FirstLine", "first", false)]
    public async Task OnlyTheCitationParagraphCanActivateTheGap(string style, string first, bool diagnose)
    {
        var body = $"<text:p text:style-name=\"{style}\">{first}</text:p><text:p text:style-name=\"Hanging\">later</text:p>";
        using var input = Source(Note("footnote", "1", body, ""), "false");
        var output = await ConvertAsync(input, diagnose);
        using var zip = new ZipArchive(new MemoryStream(output));
        var footnotes = Read(zip, "word/footnotes.xml");
        Assert.Single(footnotes.Descendants(W + "footnoteRef"));
        Assert.Equal("later", footnotes.Descendants(W + "p").Select(Text).Last());
    }

    [Fact]
    public async Task ADocumentWithoutNotesDoesNotNeedAWordSetting()
    {
        using var input = Source("", "false");
        using var zip = new ZipArchive(new MemoryStream(await ConvertBytes(input)));
        Assert.Null(zip.GetEntry("word/settings.xml"));
    }

    [Theory]
    [InlineData("int", "0", false)]
    [InlineData("boolean", "on", false)]
    [InlineData("boolean", "true", true)]
    public async Task TheSettingRequiresOneTypedBoolean(string type, string value, bool duplicate)
    {
        using var input = Source("", null);
        var item = DocumentSettingsTests.Item(Setting, type, value);
        DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", duplicate ? item + item : item));
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input,
            UnsupportedContentHandling.AllowLossy, new SpreadsheetConversionTests.DiagnosticSink()));
        Assert.Equal(ConversionFailure.InvalidInput, failure.Failure);
        Assert.Equal("settings.xml", failure.Diagnostic.Part);
    }

    private static MemoryStream Source(string note, string? setting)
    {
        var input = Package("<text:p>call" + note + "</text:p>", "", "<office:styles>" + Styles + "</office:styles>");
        if (setting is not null)
        {
            DocumentSettingsTests.AddSettings(input, DocumentSettingsTests.Group("configuration-settings", DocumentSettingsTests.Item(Setting, "boolean", setting)));
        }
        return input;
    }

    private static async Task<byte[]> ConvertAsync(MemoryStream input, bool diagnose)
    {
        if (!diagnose) { return await ConvertBytes(input); }
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var failure = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, failure.Failure);
        Assert.Equal("content.xml", failure.Diagnostic.Part);
        Assert.StartsWith(GapDiagnostic, failure.Diagnostic.Message);
        input.Position = 0;
        sink.Diagnostics.Clear();
        var result = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.StartsWith(GapDiagnostic, Assert.Single(sink.Diagnostics).Message);
        return result;
    }
}
