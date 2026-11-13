using System.IO.Compression;
using System.Xml.Linq;

namespace Lokad.OdsOox.Tests;

public sealed class SpreadsheetConditionalCascadeTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;
    private const string Defaults = "<style:default-style style:family=\"table-cell\"><style:table-cell-properties fo:background-color=\"transparent\" fo:border=\"none\"/><style:text-properties fo:font-size=\"11pt\" fo:font-weight=\"normal\" fo:font-style=\"normal\" fo:color=\"#000000\"/></style:default-style>";
    private static MemoryStream Source(string common, string automatic, string columns, string cells) => SpreadsheetStyleTests.Package(
        "<office:styles>" + Defaults + common + "</office:styles>", "<office:automatic-styles>" + automatic + "</office:automatic-styles>",
        SpreadsheetConditionalTests.Table(columns, SpreadsheetConditionalTests.Row("", cells)));

    [Fact]
    public async Task ConditionalTargetsDoNotTurnFamilyDefaultsIntoResetsOfBaseProperties()
    {
        var common = "<style:style style:name=\"Fixed\" style:family=\"table-cell\"><style:table-cell-properties fo:background-color=\"#ffffff\"/><style:text-properties fo:font-weight=\"bold\" fo:color=\"#1234ab\"/></style:style>"
            + SpreadsheetConditionalTests.Style("Near", "<style:text-properties style:text-underline-style=\"solid\" style:text-underline-type=\"double\"/>");
        var automatic = "<style:style style:name=\"Guard\" style:family=\"table-cell\" style:parent-style-name=\"Fixed\">" + SpreadsheetConditionalTests.Map("cell-content()>0", "Near") + "</style:style>";
        using var input = Source(common, automatic, "<table:table-column/>", SpreadsheetConditionalTests.Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"1\""));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var styles = SpreadsheetCascadeTests.ReadStyles(zip); var dxf = Assert.Single(styles.Descendants(S + "dxf"));
            Assert.Equal("double", (string?)Assert.Single(dxf.Descendants(S + "u")).Attribute("val"));
            Assert.Null(dxf.Element(S + "fill")); Assert.Null(dxf.Element(S + "border")); Assert.Null(dxf.Descendants(S + "b").SingleOrDefault()); Assert.Null(dxf.Descendants(S + "color").SingleOrDefault());
            var font = SpreadsheetCascadeTests.Font(styles, SpreadsheetCascadeTests.Format(styles, Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c"))));
            Assert.Equal("1", (string?)font.Element(S + "b")?.Attribute("val")); Assert.Equal("FF1234AB", (string?)font.Element(S + "color")?.Attribute("rgb"));
        });
    }

    [Fact]
    public async Task DeclaredNamedParentResetsRemainExplicitDifferentialFormatting()
    {
        var common = SpreadsheetConditionalTests.Style("ResetBase", "<style:table-cell-properties fo:background-color=\"transparent\" fo:border=\"none\"/><style:text-properties fo:font-weight=\"normal\" fo:font-style=\"normal\" fo:color=\"#000000\" style:text-line-through-style=\"none\"/>")
            + "<style:style style:name=\"Target\" style:family=\"table-cell\" style:parent-style-name=\"ResetBase\"/>";
        var automatic = SpreadsheetConditionalTests.Style("Guard", "<style:text-properties fo:font-weight=\"bold\" fo:font-style=\"italic\" fo:color=\"#1234ab\" style:text-line-through-style=\"solid\"/>" + SpreadsheetConditionalTests.Map("cell-content()>0", "Target"));
        using var input = Source(common, automatic, "<table:table-column/>", SpreadsheetConditionalTests.Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"1\""));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var dxf = Assert.Single(SpreadsheetCascadeTests.ReadStyles(zip).Descendants(S + "dxf"));
            Assert.All(new[] { "b", "i", "strike" }, name => Assert.Equal("0", (string?)dxf.Descendants(S + name).Single().Attribute("val")));
            Assert.Equal("FF000000", (string?)dxf.Descendants(S + "color").Single().Attribute("rgb")); Assert.Equal("none", (string?)dxf.Descendants(S + "patternFill").Single().Attribute("patternType"));
            Assert.All(dxf.Element(S + "border")?.Elements() ?? [], n => Assert.Equal("none", (string?)n.Attribute("style")));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartialUnderlineUsesEachEffectiveColumnBaseForCellAndRowBindings(bool rowDefault)
    {
        var common = SpreadsheetConditionalTests.Style("Target", "<style:text-properties style:text-underline-style=\"solid\"/>");
        var automatic = SpreadsheetConditionalTests.Style("Double", "<style:text-properties style:text-underline-type=\"double\"/>")
            + SpreadsheetConditionalTests.Style("Guard", SpreadsheetConditionalTests.Map("cell-content()>0", "Target"));
        var columns = "<table:table-column table:default-cell-style-name=\"Double\"/><table:table-column/>";
        var cells = SpreadsheetConditionalTests.Cell((rowDefault ? "" : "table:style-name=\"Guard\" ") + "table:number-columns-repeated=\"2\" office:value-type=\"float\" office:value=\"1\"");
        using var input = SpreadsheetStyleTests.Package("<office:styles>" + Defaults + common + "</office:styles>", "<office:automatic-styles>" + automatic + "</office:automatic-styles>",
            SpreadsheetConditionalTests.Table(columns, SpreadsheetConditionalTests.Row(rowDefault ? "table:default-cell-style-name=\"Guard\"" : "", cells)));
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var styles = SpreadsheetCascadeTests.ReadStyles(zip); var formats = styles.Descendants(S + "dxf").ToArray(); var bindings = SpreadsheetConditionalTests.Bindings(zip);
            string Underline(string reference) => (string?)formats[(int?)bindings.Single(n => (string?)n.Attribute("sqref") == reference).Element(S + "cfRule")?.Attribute("dxfId") ?? -1].Descendants(S + "u").Single().Attribute("val") ?? "";
            Assert.Equal("double", Underline("A1")); Assert.Equal("single", Underline(rowDefault ? "B1:XFD1" : "B1"));
        });
    }

    [Fact]
    public async Task EqualConditionalFontSizesAreAcceptedButActualChangesRequireLoss()
    {
        var common = SpreadsheetConditionalTests.Style("Target", "<style:text-properties fo:font-size=\"13pt\" fo:color=\"#cc0000\"/>");
        var automatic = SpreadsheetConditionalTests.Style("Large", "<style:text-properties fo:font-size=\"13pt\"/>") + SpreadsheetConditionalTests.Style("Guard", SpreadsheetConditionalTests.Map("cell-content()>0", "Target"));
        var columns = "<table:table-column table:default-cell-style-name=\"Large\"/><table:table-column/>";
        using (var accepted = Source(common, automatic, columns, SpreadsheetConditionalTests.Cell("table:style-name=\"Guard\" office:value-type=\"float\" office:value=\"1\"")))
        { await SpreadsheetCommentTests.Check(accepted, zip => Assert.Single(SpreadsheetConditionalTests.Bindings(zip))); }
        using var input = Source(common, automatic, columns, SpreadsheetConditionalTests.Cell("table:style-name=\"Guard\" table:number-columns-repeated=\"2\" office:value-type=\"float\" office:value=\"1\""));
        using var output = new MemoryStream(); using var budget = new TrackingBudget(16 * 1024 * 1024);
        var error = await Assert.ThrowsAsync<ConversionException>(() => SpreadsheetConversionTests.Convert(input, output, budget, new SpreadsheetConversionTests.DiagnosticSink(), CancellationToken.None));
        Assert.Equal(ConversionFailure.UnsupportedContent, error.Failure); Assert.Equal(0, budget.Current);
        input.Position = 0; using var lossy = new MemoryStream(); var sink = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, lossy, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Single(sink.Diagnostics); Assert.Equal(0, budget.Current); lossy.Position = 0; using var archive = new ZipArchive(lossy);
        Assert.All(SpreadsheetPrintTests.Sheet(archive).Descendants(S + "v"), n => Assert.Equal("1", n.Value));
        Assert.Null(SpreadsheetCascadeTests.ReadStyles(archive).Descendants(S + "dxf").Single().Descendants(S + "sz").SingleOrDefault());
    }
}
