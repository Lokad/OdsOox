using System.IO.Compression;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using static Lokad.OdsOox.Tests.TextDocumentTableEdgeTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentTableRowKeepTests
{
    private const string Setting = "TableRowKeep";
    private const string FirstKeep = "<text:p text:style-name=\"P\">Keep marker</text:p>";
    private const string Ordinary = "<text:p>Ordinary marker</text:p>";
    private const string InheritedKeep = "<style:style style:name=\"P\" style:family=\"paragraph\" style:parent-style-name=\"Parent\"/>";
    private const string NamedKeep = """
        <office:styles><style:style style:name="Parent" style:family="paragraph">
          <style:paragraph-properties fo:keep-with-next="always"/>
        </style:style></office:styles>
        """;

    [Theory]
    [InlineData("enabled", "true")]
    [InlineData("later-paragraph", "false")]
    [InlineData("later-cell", "false")]
    [InlineData("no-table", "false")]
    [InlineData("reset-keep", "false")]
    public async Task QualifiedSettingsKeepNativeParagraphFormatting(string subject, string flag)
    {
        var body = subject switch
        {
            "later-paragraph" => Table(Row(CellWith(Ordinary + FirstKeep)) + Row(Cell)),
            "later-cell" => "<table:table>" + Column + Column + Row(CellWith(Ordinary) + CellWith(FirstKeep)) + "</table:table>",
            "no-table" => FirstKeep + Ordinary,
            _ => Table(Row(CellWith(FirstKeep + Ordinary)) + Row(Cell))
        };
        var styles = subject == "reset-keep" ? InheritedKeep.Replace("/>", """
            ><style:paragraph-properties fo:keep-with-next="auto"/></style:style>
            """, StringComparison.Ordinal) : InheritedKeep;
        using var control = Source(body, styles, NamedKeep, "");
        using var authored = Source(body, styles, NamedKeep, Item(Setting, "boolean", flag));
        var data = await ConvertBytes(authored);
        Assert.Equal(await ConvertBytes(control), data);
        using var package = new ZipArchive(new MemoryStream(data));
        var paragraph = Assert.Single(Read(package, "word/document.xml").Descendants(W + "p"), p => Text(p) == "Keep marker");
        Assert.Equal(subject == "reset-keep" ? "0" : "1", (string?)paragraph.Element(W + "pPr")?.Element(W + "keepNext")?.Attribute(W + "val"));
    }

    [Theory]
    [InlineData("disabled", "false")]
    [InlineData("nested", "true")]
    [InlineData("cell-section", "true")]
    public async Task UnmappedRowBehaviorKeepsTheAuthoredParagraphPolicy(string subject, string flag)
    {
        var content = subject switch
        {
            "nested" => Table(Row(CellWith(FirstKeep + Ordinary)) + Row(Cell)),
            "cell-section" => "<text:section text:name=\"CellSection\">" + FirstKeep + "</text:section>" + Ordinary,
            _ => FirstKeep + Ordinary
        };
        var body = Table(Row(CellWith(content)) + Row(Cell));
        using var control = Source(body, InheritedKeep, NamedKeep, "");
        using var authored = Source(body, InheritedKeep, NamedKeep, Item(Setting, "boolean", flag));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(authored));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting + "=" + flag, error.Diagnostic.Message, StringComparison.Ordinal);

        authored.Position = 0;
        var sink = new DiagnosticSink();
        Assert.Equal(await ConvertBytes(control), await Convert(authored, UnsupportedContentHandling.AllowLossy, sink));
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
    }

    [Fact]
    public async Task AnEmptyFirstCellCanInheritAnActiveKeep()
    {
        const string defaults = """
            <office:styles><style:default-style style:family="paragraph">
              <style:paragraph-properties fo:keep-with-next="always"/>
            </style:default-style></office:styles>
            """;
        using var authored = Source(Table(Row("<table:table-cell/>") + Row(Cell)), "", defaults, Item(Setting, "boolean", "false"));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(authored));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains("TableRowKeep=false", error.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("string", "true")]
    [InlineData("boolean", "on")]
    public async Task RowKeepingRequiresAValidBoolean(string type, string value)
    {
        using var authored = Source(Ordinary, "", "", Item(Setting, type, value));
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(authored));
        Assert.Equal(ConversionFailure.InvalidInput, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
    }

    private static string Row(string content) => "<table:table-row>" + content + "</table:table-row>";
    private static string CellWith(string content) => "<table:table-cell>" + content + "</table:table-cell>";

    private static MemoryStream Source(string content, string styles, string named, string settings)
    {
        var source = Package(content, styles, named);
        AddSettings(source, Group("configuration-settings", Item("AddExternalLeading", "boolean", "true") + settings));
        return source;
    }
}
