using System.IO.Compression;
using static Lokad.OdsOox.Tests.SpreadsheetFormulaTests;

namespace Lokad.OdsOox.Tests;

public sealed class RegexFormulaTests
{
    private const string Alias = "ORG.LIBREOFFICE.REGEX";

    [Theory]
    [InlineData("\"a1b22\";\"[0-9]+\"", "_xlfn.REGEXEXTRACT(")]
    [InlineData("\"a1b22\";\"[0-9]+\";;2", "_xlfn.TOCOL(_xlfn.REGEXEXTRACT(")]
    [InlineData("[.D1];\"[:digit:]\";\"_\";[.E1]", "_xlfn.REGEXREPLACE(")]
    public async Task WritesLiveExtractionAndReplacement(string arguments, string function)
    {
        var formula = await ConvertFormula(arguments);
        Assert.Contains(function, formula, StringComparison.Ordinal);
        Assert.Contains("_xlfn." + Alias + "(", formula, StringComparison.Ordinal);
        Assert.InRange(formula.Length, 1, 8192);
    }

    [Fact]
    public async Task ConvertsReplacementReferencesAndEscapesWithoutCapturingFollowingDigits()
    {
        var formula = await ConvertFormula("\"a7\";\"(\\d)\";\"[$10\\n\\u0041]\"");
        Assert.Contains("${1}0n\\x{41}", formula, StringComparison.Ordinal);
        Assert.Contains("CHAR(91)", formula, StringComparison.Ordinal);
        Assert.Contains("CHAR(93)", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1/0", true)]
    [InlineData("#DIV/0!", false)]
    public async Task GivesComputedTextErrorsPriorityOverFlags(string text, bool expectEagerGuard)
    {
        var formula = await ConvertFormula(text + ";\"[0-9]+\";\"_\";[.E1]");
        Assert.Equal(expectEagerGuard, formula.Contains("NOT(ISREF(", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SharesThePredicateWithTheSelectedReferenceCheck()
    {
        var formula = await ConvertFormula("""IF([.D1];[.A1];1/0);"[0-9]+";"_";[.E1]""");
        Assert.Contains(",TRUE(),FALSE())", formula, StringComparison.Ordinal);
        var predicate = formula.IndexOf("D1", StringComparison.Ordinal);
        Assert.True(predicate >= 0);
        Assert.Equal(predicate, formula.LastIndexOf("D1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("\"text\"", ConversionFailure.InvalidInput)]
    [InlineData("[.D1:.D2];\"[0-9]+\"", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];[.E1]", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"[0-9]+\";[.E1]", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"(?i)STRASSE\"", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"[a-z&&[^b]]\"", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"a*?\";\"Z\";\"g\"", ConversionFailure.UnsupportedContent)]
    public async Task RejectsUnqualifiedFormulasInStrictMode(string arguments, ConversionFailure failure)
    {
        using var input = Input(Cell("of:=" + Alias + "(" + arguments + ")", "string", "cache"), "");
        await SpreadsheetPrintTests.Reject(input, failure);
    }

    [Fact]
    public async Task ReportsUnqualifiedPatternsAndKeepsTheirCacheInLossyMode()
    {
        using var input = Input(Cell("""of:=ORG.LIBREOFFICE.REGEX("Straße";"(?i)STRASSE")""", "float", "17"), "");
        using var output = new MemoryStream();
        using var budget = new TrackingBudget(16 * 1024 * 1024);
        var diagnostics = new SpreadsheetConversionTests.DiagnosticSink();
        await SpreadsheetConverter.ConvertAsync(input, output, new(UnsupportedContentHandling.AllowLossy), budget,
            diagnostics, CancellationToken.None);
        Assert.Contains("ICU", Assert.Single(diagnostics.Diagnostics).Message, StringComparison.Ordinal);
        using var package = new ZipArchive(output, ZipArchiveMode.Read);
        var sheet = SpreadsheetPrintTests.Sheet(package);
        Assert.Empty(sheet.Descendants(SpreadsheetPrintTests.S + "f"));
        Assert.Equal("17", Assert.Single(sheet.Descendants(SpreadsheetPrintTests.S + "v")).Value);
    }

    private static async Task<string> ConvertFormula(string arguments)
    {
        using var input = Input(Cell("of:=" + Alias + "(" + arguments + ")", "string", "cache"), "");
        string? result = null;
        await SpreadsheetCommentTests.Check(input,
            zip => result = Assert.Single(SpreadsheetPrintTests.Sheet(zip).Descendants(SpreadsheetPrintTests.S + "f")).Value);
        return Assert.IsType<string>(result);
    }
}
