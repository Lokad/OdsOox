using System.IO.Compression;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConditionalNumberTests
{
    private static MemoryStream Source(string kind, bool fixedBase, string value)
    {
        var picture = kind switch
        {
            "date" => "<number:date-style style:name=\"Picture\"><number:year number:style=\"long\"/><number:text>-</number:text><number:month number:style=\"long\"/><number:text>-</number:text><number:day number:style=\"long\"/></number:date-style>",
            "time" => "<number:time-style style:name=\"Picture\"><number:hours number:style=\"long\"/><number:text>:</number:text><number:minutes number:style=\"long\"/></number:time-style>",
            "elapsed" => "<number:time-style style:name=\"Picture\" number:truncate-on-overflow=\"false\"><number:hours number:style=\"long\"/><number:text>:</number:text><number:minutes number:style=\"long\"/></number:time-style>",
            _ => throw new ArgumentException("Unknown test picture.", nameof(kind))
        };
        var target = "<style:style style:name=\"Target\" style:family=\"table-cell\" style:data-style-name=\"Picture\"><style:text-properties fo:color=\"#cc0000\"/></style:style>";
        var common = "<office:styles>" + picture + target + "</office:styles>";
        var automatic = SpreadsheetConditionalTests.Style("Guard", SpreadsheetConditionalTests.Map("cell-content()>0", "Target"))
            + "<style:style style:name=\"Base\" style:family=\"table-cell\" style:data-style-name=\"Picture\"/>";
        var columns = fixedBase ? "<table:table-column table:default-cell-style-name=\"Base\"/>" : "<table:table-column/>";
        return SpreadsheetStyleTests.Package(common, "<office:automatic-styles>" + automatic + "</office:automatic-styles>",
            SpreadsheetConditionalTests.Table(columns, SpreadsheetConditionalTests.Row("", SpreadsheetConditionalTests.Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"" + value + "\""))));
    }

    [Theory]
    [InlineData("date")]
    [InlineData("time")]
    [InlineData("elapsed")]
    public async Task TemporalNumberFormatChangesRequireLossWithoutChangingValues(string kind)
    {
        using var input = Source(kind, false, "12"); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        input.Position = 0; using var lossy = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); lossy.Position = 0; using var zip = new ZipArchive(lossy);
        var s = SpreadsheetConditionalTests.S; var dxf = SpreadsheetCascadeTests.ReadStyles(zip).Descendants(s + "dxf").Single();
        Assert.Null(dxf.Element(s + "numFmt")); Assert.Equal("FFCC0000", (string?)dxf.Descendants(s + "color").Single().Attribute("rgb"));
        Assert.Equal("12", SpreadsheetPrintTests.Sheet(zip).Descendants(s + "v").Single().Value); Assert.Single(SpreadsheetConditionalTests.Bindings(zip));
    }

    [Theory]
    [InlineData("date")]
    [InlineData("time")]
    [InlineData("elapsed")]
    public async Task EqualTemporalPicturesInheritTheQualifiedFixedBase(string kind)
    {
        using var input = Source(kind, true, "65");
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var s = SpreadsheetConditionalTests.S; var styles = SpreadsheetCascadeTests.ReadStyles(zip); var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(s + "c").Single();
            Assert.NotEqual("0", (string?)SpreadsheetCascadeTests.Format(styles, cell).Attribute("numFmtId"));
            Assert.Null(styles.Descendants(s + "dxf").Single().Element(s + "numFmt")); Assert.Equal("65", cell.Element(s + "v")?.Value);
        });
    }

    [Fact]
    public async Task EqualTemporalTargetCannotBypassFixedCalendarScalarBounds()
    {
        using var input = Source("date", true, "12"); using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedInput, error.Failure); Assert.Equal(ConversionDiagnosticCode.FormatLimit, error.Diagnostic.Code); Assert.Equal(0, budget.Current);
    }
}
