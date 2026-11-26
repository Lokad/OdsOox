using System.IO.Compression;
using System.Xml.Linq;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class TransposeFormulaTests
{
    private static readonly XNamespace S = SpreadsheetPrintTests.S;

    [Theory]
    [InlineData("TRANSPOSE({TRUE;FALSE|1;2})", "TRANSPOSE({TRUE,FALSE;1,2})")]
    [InlineData("INDEX(TRANSPOSE([.A2:.A3]+3);1;2)", "TRANSPOSE(A2:A3+3)")]
    public async Task TransposeKeepsArrayEvaluationAndOperands(string formula, string operand)
    {
        using var input = Input(Cell("of:=" + formula, "float", "17"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
        Assert.Equal("array", (string?)expression.Attribute("t"));
        Assert.Equal("A1", (string?)expression.Attribute("ref"));
        Assert.Contains(operand, expression.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransposeDimensionQueriesKeepNeighboringImplicitIntersection()
    {
        using var input = Input(Cell("of:=ROWS((TRANSPOSE([.A2:.C3])))+[.G2:.G3]", "float", "17"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
        Assert.Null(expression.Attribute("t"));
        Assert.Equal("COLUMNS((A2:C3))+G2:G3", expression.Value);
    }

    [Fact]
    public async Task TypeSharesTheScopeOfTransposedArithmetic()
    {
        using var input = Input(Cell("of:=TYPE(TRANSPOSE(13)+0)", "float", "64"), "");
        using var output = await Convert(input);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f")).Value;
        Assert.StartsWith("_xlfn.LET(", expression, StringComparison.Ordinal);
        Assert.Equal(0, expression.LastIndexOf("_xlfn.LET(", StringComparison.Ordinal));
        Assert.Contains("TYPE(", expression, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransposeRetainsAnAuthoredRectangle()
    {
        using var input = SpreadsheetStyleTests.Package("", "", """
            <table:table table:name="Data">
              <table:table-row>
                <table:table-cell table:formula="of:=TRANSPOSE({1;2;3|4;5;6})"
                  table:number-matrix-columns-spanned="2" table:number-matrix-rows-spanned="3"
                  office:value-type="float" office:value="1"/>
              </table:table-row>
            </table:table>
            """);
        await SpreadsheetCommentTests.Check(input, zip =>
        {
            var expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(S + "f"));
            Assert.Equal("A1:B3", (string?)expression.Attribute("ref"));
        });
    }

    [Fact]
    public async Task PossibleBlanksKeepLiveReferencesAndReportOneWarningInLossyMode()
    {
        using var input = Input([Cell("of:=TRANSPOSE(TRANSPOSE([.C2:.D3]))", "float", "17"),
            Cell("of:=TRANSPOSE(42)", "float", "42")], "");
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var sink = new SpreadsheetConversionTests.DiagnosticSink();
        using var output = new MemoryStream();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget, sink, CancellationToken.None);
        Assert.Equal(0, budget.Current);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal("A1", diagnostic.Cell);
        Assert.Contains("empty text", diagnostic.Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var cell = SpreadsheetPrintTests.Sheet(zip).Descendants(S + "c").First();
        var expression = Assert.IsType<XElement>(cell.Element(S + "f"));
        Assert.Contains("ISBLANK(", expression.Value, StringComparison.Ordinal);
        Assert.Contains("C2:D3", expression.Value, StringComparison.Ordinal);
        Assert.Equal("17", (string?)cell.Element(S + "v"));
    }

    [Theory]
    [InlineData("TRANSPOSE()", ConversionFailure.InvalidInput)]
    [InlineData("TRANSPOSE([.A2:.B3])", ConversionFailure.UnsupportedContent)]
    [InlineData("TRANSPOSE([.A2]~[.B2])", ConversionFailure.UnsupportedContent)]
    [InlineData("ROWS(TRANSPOSE([.A2:.B3])+1)", ConversionFailure.UnsupportedContent)]
    [InlineData("INDEX(TRANSPOSE({1;2|3;4});2;2)+[.G2:.G3]", ConversionFailure.UnsupportedContent)]
    public async Task TransposeDiagnosesBlankValuesAndUnrepresentableUses(string formula, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + formula, "float", "17"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }
}
