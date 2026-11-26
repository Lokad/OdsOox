using System.IO.Compression;
using static Lokad.OdsOox.Tests.SpreadsheetConversionTests;
using static Lokad.OdsOox.Tests.SpreadsheetViewTests;

namespace Lokad.OdsOox.Tests;

public sealed class WorksheetTabColorTests
{
    private const string Legacy = "http://openoffice.org/2009/table";

    [Fact]
    public async Task WorksheetPropertiesKeepInheritedExplicitBlackAndUncoloredTabs()
    {
        using var input = SpreadsheetStyleTests.Package("""
            <office:styles>
              <style:style style:name="Parent" style:family="table">
                <style:table-properties table:tab-color="#093bAf"/>
              </style:style>
            </office:styles>
            """, $"""
            <office:automatic-styles xmlns:old="{Legacy}">
              <style:style style:name="Inherited" style:family="table" style:parent-style-name="Parent"/>
              <style:style style:name="Black" style:family="table" style:parent-style-name="Parent">
                <style:table-properties old:tab-color="#000000"/>
              </style:style>
            </office:automatic-styles>
            """, Sheet("Inherited", "Inherited") + Sheet("Black", "Black") + Sheet("Default", null));
        WithSettings(input, Settings("").Replace("</o:settings>",
            "<c:config-item-set c:name=\"v:configuration-settings\">" + Item("ShowPageBreaks", "boolean", "true")
            + "</c:config-item-set></o:settings>", StringComparison.Ordinal));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var inherited = ReadXml(zip, "xl/worksheets/sheet1.xml");
            var properties = Assert.Single(inherited.Descendants(S + "sheetPr"));
            Assert.Equal(new[] { S + "tabColor", S + "pageSetUpPr" }, properties.Elements().Select(e => e.Name));
            Assert.Equal("FF093BAF", (string?)properties.Element(S + "tabColor")?.Attribute("rgb"));
            Assert.Equal("FF000000", (string?)Assert.Single(ReadXml(zip, "xl/worksheets/sheet2.xml")
                .Descendants(S + "tabColor")).Attribute("rgb"));
            Assert.Empty(ReadXml(zip, "xl/worksheets/sheet3.xml").Descendants(S + "tabColor"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConflictingAliasesRequireLossPermissionAndKeepTheStandardValue(bool legacyFirst)
    {
        const string standard = "table:tab-color=\"#123456\"";
        const string alias = "old:tab-color=\"#ABCDEF\"";
        using var input = Source(legacyFirst ? alias + " " + standard : standard + " " + alias);
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Contains("tab colors disagree", diagnostic.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        Assert.Equal("FF123456", (string?)Assert.Single(SpreadsheetPrintTests.Sheet(zip)
            .Descendants(S + "tabColor")).Attribute("rgb"));
    }

    [Fact]
    public async Task InvalidTabColorIsNotAnImplicitDefault()
    {
        using var input = Source("table:tab-color=\"transparent\"");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.InvalidInput);
    }

    private static MemoryStream Source(string colors) => SpreadsheetStyleTests.Package("", $"""
        <office:automatic-styles xmlns:old="{Legacy}">
          <style:style style:name="Colored" style:family="table">
            <style:table-properties {colors}/>
          </style:style>
        </office:automatic-styles>
        """, Sheet("Page", "Colored"));

    private static string Sheet(string name, string? style) => $"""
        <table:table table:name="{name}" {(style is null ? "" : "table:style-name=\"" + style + "\"")}>
          <table:table-column/>
          <table:table-row><table:table-cell office:value-type="float" office:value="42"/></table:table-row>
        </table:table>
        """;
}
