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

    [Theory]
    [InlineData("""[.D1];"[0-9]+";;[.E1]""", "_xlfn.REGEXEXTRACT(")]
    [InlineData("""[.D1];"[A-Z]";">";[.E1]""", "_xlfn.REGEXREPLACE(")]
    public async Task UsesExactNumericOrdinalsForLiveConsumingPatterns(string arguments, string target)
    {
        var formula = await ConvertFormula(arguments);
        Assert.Contains("SIGN(STANDARDIZE(_xlpm.rx.0.flagraw,2147483647,1))>0", formula, StringComparison.Ordinal);
        Assert.Contains("SIGN(STANDARDIZE(_xlpm.rx.0.flagraw,_xlpm.rx.0.ordinal.q,1))", formula, StringComparison.Ordinal);
        Assert.Contains(target, formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""[.D1];"^";"<";"g" """, """ "<"&_xlpm.rx.0.t.text""")]
    [InlineData("""[.D1];"\A";"<";"g" """, """ "<"&_xlpm.rx.0.t.text""")]
    [InlineData("""[.D1];"\z";">";"g" """, """ _xlpm.rx.0.t.text&">" """)]
    [InlineData("""[.D1];"\z";">";2""", " _xlpm.rx.0.t.text")]
    [InlineData("""[.D1];"^";;2""", " IF(ISERROR(_xlpm.rx.0.t.text),_xlpm.rx.0.t.text,NA())")]
    public async Task KeepsFixedOccurrencesOfSinglePositionAnchorsLive(string arguments, string fallback)
    {
        var formula = await ConvertFormula(arguments.Trim());
        Assert.Contains("_xlfn.ORG.LIBREOFFICE.REGEX(D1,", formula, StringComparison.Ordinal);
        Assert.Contains(fallback.Trim(), formula, StringComparison.Ordinal);
        Assert.DoesNotContain("_xlfn.REGEXREPLACE", formula, StringComparison.Ordinal);
        Assert.DoesNotContain("_xlfn.REGEXEXTRACT", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""[.D1];"^";"<";[.E1]""", """IF(_xlpm.rx.0.occurrence>1,_xlpm.rx.0.t.text,"<"&_xlpm.rx.0.t.text)""")]
    [InlineData("""[.D1];"\A";;[.E1]""", """IF(_xlpm.rx.0.occurrence=1,"",NA())""")]
    [InlineData("""[.D1];"\z";">";[.E1]""", """IF(_xlpm.rx.0.occurrence>1,_xlpm.rx.0.t.text,_xlpm.rx.0.t.text&">")""")]
    public async Task KeepsDirectCellOccurrencesOfSinglePositionAnchorsLive(string arguments, string fallback)
    {
        var formula = await ConvertFormula(arguments);
        Assert.Contains("_xlpm.rx.0.flagraw,E1", formula, StringComparison.Ordinal);
        Assert.Contains("IF(ISERROR(_xlpm.rx.0.flagraw),_xlpm.rx.0.flagraw,IF(ISBLANK(_xlpm.rx.0.flagraw),1", formula,
            StringComparison.Ordinal);
        foreach (var limit in new[] { "1", "2", "2147483647" })
        {
            Assert.Contains($"SIGN(STANDARDIZE(_xlpm.rx.0.flagraw,{limit},1))", formula, StringComparison.Ordinal);
        }
        Assert.Contains("IF(ISERROR(_xlpm.rx.0.occurrence),_xlpm.rx.0.occurrence,", formula, StringComparison.Ordinal);
        Assert.Contains(fallback, formula, StringComparison.Ordinal);
        Assert.DoesNotContain("_xlfn.REGEXREPLACE", formula, StringComparison.Ordinal);
        Assert.DoesNotContain("_xlfn.REGEXEXTRACT", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""[.D1];"$";">";[.E1]""", """IF((_xlpm.rx.0.occurrence=2)*(_xlpm.rx.0.terminal>0),_xlpm.rx.0.t.text&">",_xlpm.rx.0.t.text)""")]
    [InlineData("""[.D1];"\Z";;[.E1]""", """IF(_xlpm.rx.0.occurrence<=1+(_xlpm.rx.0.terminal>0),"",NA())""")]
    public async Task KeepsLiveEndAnchorOrdinalsDistinct(string arguments, string fallback)
    {
        var formula = await ConvertFormula(arguments);
        Assert.Contains("SIGN(STANDARDIZE(_xlpm.rx.0.flagraw,3,1))", formula, StringComparison.Ordinal);
        Assert.Contains("EXACT(RIGHT(_xlpm.rx.0.t.text,2),CHAR(13)&CHAR(10))", formula, StringComparison.Ordinal);
        Assert.Contains("={10,11,12,13,133,8232,8233}", formula, StringComparison.Ordinal);
        if (arguments.Contains("\">\"", StringComparison.Ordinal))
        { Assert.Contains("_xlfn.TEXTBEFORE(_xlpm.rx.0.t.text,_xlpm.rx.0.suffix,-1)", formula, StringComparison.Ordinal); }
        Assert.Contains(fallback, formula, StringComparison.Ordinal);
        Assert.DoesNotContain("_xlfn.REGEXREPLACE", formula, StringComparison.Ordinal);
        Assert.DoesNotContain("_xlfn.REGEXEXTRACT", formula, StringComparison.Ordinal);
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
    [InlineData("IF([.D1];\"[0-9]+\";\"A\")")]
    [InlineData("IFERROR(IF([.D1];\"[0-9]+\";1/0);\"A\")")]
    [InlineData("IFNA(IF([.D1];\"[0-9]+\";NA());\"A\")")]
    [InlineData("CHOOSE([.D1];\"[0-9]+\";\"A\")")]
    public async Task KeepsAuthoredPatternChoicesLive(string pattern)
    {
        var formula = await ConvertFormula("\"A12\";" + pattern);
        Assert.Contains("EXACT(", formula, StringComparison.Ordinal);
        Assert.Contains("_xlfn.REGEXEXTRACT(", formula, StringComparison.Ordinal);
        var selector = formula.IndexOf("D1", StringComparison.Ordinal);
        Assert.True(selector >= 0);
        Assert.Equal(selector, formula.LastIndexOf("D1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UsesTheSelectedPatternsCaptureGroupsForReplacements()
    {
        var formula = await ConvertFormula(""""""
            "abcdefghijk";IF([.D1];"(a)";"(a)(b)(c)(d)(e)(f)(g)(h)(i)(j)(k)");IF([.E1];"$11";"<$0>")
            """""");
        Assert.Contains("${1}1", formula, StringComparison.Ordinal);
        Assert.Contains("${11}", formula, StringComparison.Ordinal);
        Assert.Contains("<${0}>", formula, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChecksLiteralBranchErrorsAfterEvaluatedOperandErrors()
    {
        var formula = await ConvertFormula(""""""
            "a1";IF([.D1];"a";#DIV/0!);IF([.E1];"X";NA())
            """""");
        var eager = formula.IndexOf("IF(ISERROR(_xlpm.rx.0.replaceraw)", StringComparison.Ordinal);
        var literal = formula.IndexOf("CHOOSE(_xlpm.rx.0.patternraw,#DIV/0!", StringComparison.Ordinal);
        Assert.True(eager >= 0 && literal > eager);
    }

    [Fact]
    public async Task ASharedPatternTranslationStillEvaluatesTheSelector()
    {
        var formula = await ConvertFormula("\"a1\";IF([.D1];\"\\d\";\"[:digit:]\")");
        Assert.DoesNotContain("EXACT(", formula, StringComparison.Ordinal);
        Assert.Contains("D1", formula, StringComparison.Ordinal);
        Assert.Contains("ISERROR(", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[a-z&&[^b]]+", "(?:(?=")]
    [InlineData("[[a-z]--[b]]+", "(?s:.))+")]
    [InlineData("[[a]||[b]]", "\\|\\|")]
    [InlineData("[\\Q^\\Ea]", "\\^a")]
    public async Task WritesLiveSingleCharacterSetOperations(string pattern, string translated)
    {
        var formula = await ConvertFormula("[.D1];\"" + pattern + "\"");
        Assert.Contains("D1", formula, StringComparison.Ordinal);
        Assert.Contains("_xlfn.REGEXEXTRACT(", formula, StringComparison.Ordinal);
        Assert.Contains(translated, formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(99, true)]
    [InlineData(100, false)]
    public async Task AppliesTheIcuSetNestingBoundary(int depth, bool supported)
    {
        var arguments = "\"a\";\"" + new string('[', depth) + "a" + new string(']', depth) + "\"";
        if (supported)
        {
            Assert.Contains("_xlfn.REGEXEXTRACT(", await ConvertFormula(arguments), StringComparison.Ordinal);
        }
        else
        {
            using var input = Input(Cell("of:=" + Alias + "(" + arguments + ")", "string", "cache"), "");
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        }
    }

    [Theory]
    [InlineData(84, 0, true)]
    [InlineData(84, 1, true)]
    [InlineData(84, 2, false)]
    [InlineData(85, 0, false)]
    public async Task AppliesTheExcelSetGroupNestingBoundary(int sets, int captures, bool supported)
    {
        var pattern = new string('(', captures) + string.Concat(Enumerable.Repeat("[^a", sets))
            + "b" + new string(']', sets) + new string(')', captures);
        var arguments = "\"c\";\"" + pattern + "\"";
        if (supported)
        {
            Assert.Contains("_xlfn.REGEXEXTRACT(", await ConvertFormula(arguments), StringComparison.Ordinal);
        }
        else
        {
            using var input = Input(Cell("of:=" + Alias + "(" + arguments + ")", "string", "cache"), "");
            await SpreadsheetPrintTests.Reject(input, ConversionFailure.UnsupportedContent);
        }
    }

    [Fact]
    public async Task PreservesLiteralColonAndCommaInARegexBinding()
    {
        var formula = await ConvertFormula("\"a:,Z\";\"[:,]+\"");
        Assert.Contains("\"a\"&CHAR(58)&\",Z\"", formula, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"text\"", ConversionFailure.InvalidInput)]
    [InlineData("[.D1:.D2];\"[0-9]+\"", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];[.E1]", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"[0-9]+\";[.E1]", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"(?i)STRASSE\"", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"[a-z&&]\"", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"[[a]--]\"", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"[&&a]\"", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];\"a*?\";\"Z\";\"g\"", ConversionFailure.UnsupportedContent)]
    [InlineData("""[.D1];"$";">";"g" """, ConversionFailure.UnsupportedContent)]
    [InlineData("""[.D1];"(?m)^";"<";"g" """, ConversionFailure.UnsupportedContent)]
    [InlineData("""[.D1];"^";"$0";"g" """, ConversionFailure.UnsupportedContent)]
    [InlineData("""[.D1];"^";"<";[.E1]+0""", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];IF([.E1];[.F1];\"A\")", ConversionFailure.UnsupportedContent)]
    [InlineData("[.D1];IF([.E1];\"(?i)STRASSE\";\"A\")", ConversionFailure.UnsupportedContent)]
    [InlineData("""[.D1];"^";"<";2.5""", ConversionFailure.UnsupportedContent)]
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
