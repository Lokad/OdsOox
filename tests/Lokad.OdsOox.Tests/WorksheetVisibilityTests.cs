using System.IO.Compression;
using static Lokad.OdsOox.Tests.SpreadsheetConversionTests;
using static Lokad.OdsOox.Tests.SpreadsheetViewTests;

namespace Lokad.OdsOox.Tests;

public sealed class WorksheetVisibilityTests
{
    private const string Hidden = """
        <style:style style:name="Hidden" style:family="table">
          <style:table-properties table:display="false"/>
        </style:style>
        """;

    [Theory]
    [InlineData("First", null, 1, "1")]
    [InlineData("Middle", "Middle", 2, "1")]
    [InlineData("Tail", "Tail", 1, "0")]
    public async Task HiddenTabsKeepTheirContentAndOpenOnAVisibleSheet(string hidden, string? active, int activeIndex, string selected)
    {
        using var input = Create(hidden, active);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var book = ReadXml(zip, "xl/workbook.xml");
            var tabs = book.Descendants(S + "sheet").ToArray();
            Assert.Equal(new[] { "First", "Middle", "Tail" }, tabs.Select(s => (string?)s.Attribute("name")));
            var hiddenTab = Assert.Single(tabs, tab => tab.Attribute("state") is not null);
            Assert.Equal("hidden", (string?)hiddenTab.Attribute("state"));
            Assert.Equal(hidden, (string?)hiddenTab.Attribute("name"));
            var view = Assert.Single(book.Descendants(S + "workbookView"));
            Assert.Equal(activeIndex, (int?)view.Attribute("activeTab"));
            var current = ReadXml(zip, $"xl/worksheets/sheet{activeIndex + 1}.xml");
            Assert.Equal(selected, (string?)Assert.Single(current.Descendants(S + "sheetView")).Attribute("tabSelected"));
            var source = ReadXml(zip, "xl/worksheets/sheet" + (Array.IndexOf(tabs, hiddenTab) + 1) + ".xml");
            Assert.Equal("0", (string?)Assert.Single(source.Descendants(S + "sheetView")).Attribute("tabSelected"));
            Assert.Equal("'First'!$A$1", Assert.Single(source.Descendants(S + "f")).Value);
        });
    }

    [Fact]
    public async Task AllHiddenRequiresLossPermissionAndMakesOnlyFirstAuthoredTabVisible()
    {
        using var input = Create(null, "Tail");
        await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        input.Position = 0;
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        using var output = new MemoryStream();
        var sink = new DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("content.xml", diagnostic.Part);
        Assert.Contains("first authored worksheet", diagnostic.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var book = ReadXml(zip, "xl/workbook.xml");
        var tabs = book.Descendants(S + "sheet").ToArray();
        Assert.Null(tabs[0].Attribute("state"));
        Assert.All(tabs.Skip(1), sheet => Assert.Equal("hidden", (string?)sheet.Attribute("state")));
        Assert.Equal("0", (string?)Assert.Single(book.Descendants(S + "workbookView")).Attribute("activeTab"));
    }

    private static MemoryStream Create(string? hidden, string? active)
    {
        var content = string.Concat(new[] { "First", "Middle", "Tail" }.Select(name => $"""
            <table:table table:name="{name}" {(hidden is null || name == hidden ? "table:style-name=\"Hidden\"" : "")}>
              <table:table-column table:number-columns-repeated="2"/>
              <table:table-row>
                <table:table-cell office:value-type="float" office:value="11"/>
                <table:table-cell table:formula="of:=[$First.$A$1]" office:value-type="float" office:value="11"/>
              </table:table-row>
            </table:table>
            """));
        var package = SpreadsheetStyleTests.Package("", "<office:automatic-styles>" + Hidden + "</office:automatic-styles>", content);
        return active is null ? package : WithSettings(package, Settings(
            "<c:config-item-map-entry>" + Item("ActiveTable", "string", active) + "</c:config-item-map-entry>"));
    }
}
