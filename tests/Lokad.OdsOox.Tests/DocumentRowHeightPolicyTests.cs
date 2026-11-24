using System.IO.Compression;
using static Lokad.OdsOox.Tests.DocumentSettingsTests;
using static Lokad.OdsOox.Tests.TextDocumentConversionTests;
using DiagnosticSink = Lokad.OdsOox.Tests.SpreadsheetConversionTests.DiagnosticSink;

namespace Lokad.OdsOox.Tests;

public sealed class DocumentRowHeightPolicyTests
{
    private const string Setting = "MinRowHeightInclBorder";
    private const string Fixed = """style:row-height="36pt" """;
    private const string Minimum = """style:min-row-height="36pt" """;
    private const string Cached = """style:row-height="36pt" style:use-optimal-row-height="true" """;
    private const string TopPadding = """fo:padding-top="3pt" """;
    private const string BottomPadding = """fo:padding-bottom="6pt" """;
    private const string TopBorder = """fo:border-top="1pt solid #271745" """;
    private const string BottomBorder = """fo:border-bottom="1pt solid #271745" """;

    [Theory]
    [InlineData(true, Fixed, BottomPadding, false, "exact")]
    [InlineData(true, Minimum, TopPadding + BottomPadding + TopBorder, false, "atLeast")]
    [InlineData(false, Cached, TopPadding + BottomPadding + TopBorder, false, null)]
    [InlineData(false, Fixed, TopPadding + TopBorder, false, "exact")]
    [InlineData(false, Minimum, BottomBorder, false, "atLeast")]
    [InlineData(false, Fixed, BottomPadding, true, "exact")]
    [InlineData(false, Minimum, TopPadding, true, "atLeast")]
    [InlineData(false, Minimum, BottomPadding, true, "atLeast")]
    [InlineData(false, Minimum, TopBorder, true, "atLeast")]
    public async Task EffectiveHeightAndCellEdgesControlThePolicy(bool inclusive, string sizing, string geometry, bool warning, string? rule)
    {
        using var baseline = Source(sizing, geometry, null, false, null);
        using var input = Source(sizing, geometry, null, false, inclusive);
        var bytes = await ConvertWithPolicy(input, inclusive, warning);
        Assert.Equal(await ConvertBytes(baseline), bytes);
        using var package = new ZipArchive(new MemoryStream(bytes));
        var document = Read(package, "word/document.xml");
        var height = document.Descendants(W + "trHeight").SingleOrDefault();
        Assert.Equal(rule, (string?)height?.Attribute(W + "hRule"));
        Assert.Equal(rule is null ? null : "720", (string?)height?.Attribute(W + "val"));
        Assert.Equal("Editable", Assert.Single(document.Descendants(W + "t")).Value);
    }

    [Theory]
    [InlineData(true, Minimum, "", true, true)]
    [InlineData(true, Minimum, TopBorder, true, false)]
    [InlineData(true, Fixed, "", true, false)]
    [InlineData(true, Fixed, "", false, true)]
    [InlineData(false, Minimum, "", false, true)]
    public async Task AdjacentBordersUseTheRowAndBorderKind(bool inclusive, string sizing, string geometry, bool collapsed, bool warning)
    {
        using var baseline = Source(sizing, geometry, BottomBorder, collapsed, null);
        using var input = Source(sizing, geometry, BottomBorder, collapsed, inclusive);
        Assert.Equal(await ConvertBytes(baseline), await ConvertWithPolicy(input, inclusive, warning));
    }

    private static async Task<byte[]> ConvertWithPolicy(MemoryStream input, bool inclusive, bool warning)
    {
        if (!warning) { return await ConvertBytes(input); }
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertBytes(input));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure);
        Assert.Equal("settings.xml", error.Diagnostic.Part);
        Assert.Contains(Setting + (inclusive ? "=true" : "=false"), error.Diagnostic.Message, StringComparison.Ordinal);
        input.Position = 0;
        var sink = new DiagnosticSink();
        var bytes = await Convert(input, UnsupportedContentHandling.AllowLossy, sink);
        Assert.Equal(error.Diagnostic with { Severity = ConversionDiagnosticSeverity.Warning }, Assert.Single(sink.Diagnostics));
        return bytes;
    }

    private static MemoryStream Source(string sizing, string geometry, string? preceding, bool collapsed, bool? inclusive)
    {
        var styles = $"""
            <style:style style:name="Row" style:family="table-row"><style:table-row-properties {sizing}/></style:style>
            <style:style style:name="Cell" style:family="table-cell"><style:table-cell-properties {geometry}/></style:style>
            """;
        if (preceding is not null)
        {
            styles += $"""<style:style style:name="Above" style:family="table-cell"><style:table-cell-properties {preceding}/></style:style>""";
        }
        if (collapsed)
        {
            styles += """
                <style:style style:name="Table" style:family="table"><style:table-properties table:border-model="collapsing"/></style:style>
                """;
        }
        var binding = collapsed ? """ table:style-name="Table" """ : "";
        var upper = preceding is null ? "" : """
            <table:table-row><table:table-cell table:style-name="Above"><text:p>Above</text:p></table:table-cell></table:table-row>
            """;
        var body = $"""
            <table:table{binding}><table:table-column/>{upper}
              <table:table-row table:style-name="Row" table:default-cell-style-name="Cell">
                <table:table-cell><text:p>Editable</text:p></table:table-cell>
              </table:table-row>
            </table:table>
            """;
        var source = Package(body, styles, "");
        if (inclusive is { } include)
        { AddSettings(source, Group("configuration-settings", Item(Setting, "boolean", include ? "true" : "false"))); }
        return source;
    }
}
