using System.IO.Compression;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class TypeCompositionTests
{
    private const string Split = """COM.MICROSOFT.TEXTSPLIT("a,b/c";",";"/";;;[.Q1])""";
    private const string Field = "INDEX(" + Split + ";2;2)";

    [Theory]
    [InlineData("ISTEXT(" + Field + ")")]
    [InlineData("EXACT(" + Field + ";\"7\")")]
    [InlineData("NOT(ISTEXT(" + Field + "))")]
    public async Task KeepsTheLogicalTypeOfALiveNestedPredicate(string predicate)
    {
        var formula = await Formula(predicate);
        Assert.Contains("=1,4,", formula, StringComparison.Ordinal);
        AssertOneSplit(formula);
    }

    [Theory]
    [InlineData(Field)]
    [InlineData(Split)]
    [InlineData("ISTEXT(" + Field + ")&\"!\"")]
    public async Task EvaluatesTheComputedValueOnce(string operand)
    {
        var formula = await Formula(operand);
        Assert.DoesNotContain("=1,4,", formula, StringComparison.Ordinal);
        AssertOneSplit(formula);
    }

    [Fact]
    public async Task KeepsTypeClassificationWithinTheSelectedBranch()
    {
        var formula = await Formula("IF([.A1]>3;ISTEXT(" + Field + ");[.D1])");
        Assert.Contains("IFERROR(IF(", formula, StringComparison.Ordinal);
        Assert.Contains("TYPE(D1)", formula, StringComparison.Ordinal);
        AssertOneSplit(formula);
    }

    [Fact]
    public async Task KeepsReferenceClassificationForFilterFallback()
    {
        using var input = Input(Cell("of:=TYPE(COM.MICROSOFT.FILTER({2|3};{0|0};[.E1]))", "float", "4"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            diagnostics, CancellationToken.None);
        Assert.Contains("empty text", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var formula = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f")).Value;
        Assert.Contains("=8,IF(ISLOGICAL(", formula, StringComparison.Ordinal);
        Assert.Contains("E1", formula, StringComparison.Ordinal);
    }

    private static void AssertOneSplit(string formula)
    {
        const string splitOutput = "_xlfn.WRAPROWS(";
        var first = formula.IndexOf(splitOutput, StringComparison.Ordinal);
        Assert.True(first >= 0);
        Assert.Equal(first, formula.LastIndexOf(splitOutput, StringComparison.Ordinal));
        Assert.InRange(formula.Length, 1, 8192);
    }

    private static async Task<string> Formula(string operand)
    {
        using var input = Input(Cell("of:=TYPE(" + operand + ")", "float", "4"), "");
        string? expression = null;
        await SpreadsheetCommentTests.Check(input, zip => expression = Assert.Single(SpreadsheetPrintTests.Sheet(zip)
            .Descendants(SpreadsheetPrintTests.S + "f")).Value);
        return Assert.IsType<string>(expression);
    }
}
