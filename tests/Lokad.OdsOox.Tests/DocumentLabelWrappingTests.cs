using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentLabelWrappingTests
{
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    [Theory]
    [InlineData(false, "Badge")]
    [InlineData(false, "")]
    [InlineData(true, "Badge")]
    public async Task KeepsNativeWidthOnlyWithPermissionToWrapTheLabel(bool frame, string text)
    {
        using var input = Document(frame, "<text:p>" + text + "</text:p>", "no-wrap");
        using var wrapped = Document(frame, "<text:p>" + text + "</text:p>", "wrap");
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        var error = await Assert.ThrowsAsync<ConversionException>(() => DocumentSettingsTests.Convert(input, UnsupportedContentHandling.Strict, sink));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal(error.Diagnostic, Assert.Single(sink.Diagnostics));
        Assert.Contains("allows text to wrap", error.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal("content.xml", error.Diagnostic.Part);

        input.Position = 0;
        sink.Diagnostics.Clear();
        var fallback = await DocumentSettingsTests.Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        Assert.Equal(await ConvertBytes(wrapped), fallback);
        using var archive = new ZipArchive(new MemoryStream(fallback, false));
        var body = Read(archive, "word/document.xml");
        Assert.Equal("1524000", (string?)Assert.Single(body.Descendants(Wp + "extent")).Attribute("cx"));
        Assert.Equal("square", (string?)Assert.Single(body.Descendants(Wps + "bodyPr")).Attribute("wrap"));
        Assert.Equal(text, Text(Assert.Single(body.Descendants(Wps + "txbx"))));
    }

    [Fact]
    public async Task AShapeWithoutATextBoxKeepsItsNoWrapSetting()
    {
        using var source = Document(false, "", "no-wrap");
        using var archive = new ZipArchive(new MemoryStream(await ConvertBytes(source), false));
        var body = Read(archive, "word/document.xml");
        Assert.Equal("1524000", (string?)Assert.Single(body.Descendants(Wp + "extent")).Attribute("cx"));
        Assert.Empty(body.Descendants(Wps + "txbx"));
        Assert.Equal("none", (string?)Assert.Single(body.Descendants(Wps + "bodyPr")).Attribute("wrap"));
    }

    private static MemoryStream Document(bool frame, string label, string wrap)
    {
        var kind = frame ? "frame" : "rect";
        if (frame) { label = "<draw:text-box>" + label + "</draw:text-box>"; }
        return Package($"""
            <text:p>Before<draw:{kind} text:anchor-type="as-char" draw:style-name="G" svg:width="120pt" svg:height="26pt">{label}</draw:{kind}>After</text:p>
            """, $"""
            <style:style style:name="G" style:family="graphic">
              <style:graphic-properties draw:fill="solid" draw:fill-color="#763399" draw:stroke="none" fo:wrap-option="{wrap}"/>
            </style:style>
            """, "");
    }
}
