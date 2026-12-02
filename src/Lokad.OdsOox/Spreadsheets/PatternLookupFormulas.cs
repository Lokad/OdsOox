using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record LookupRegex(AuthoredTextChoices Source, string[] ExcelPatterns, string[] LiteralTests);

    private LookupRegex? ReadLookupRegex((int Start, int End) argument)
    {
        if (ReadAuthoredTextChoices(argument) is not { } choices)
        {
            UnsupportedReference("Regular expression lookup requires an authored pattern or a choice of authored patterns.");
            return null;
        }
        var patterns = new string[choices.Values.Count];
        var literals = new string[patterns.Length];
        for (var i = 0; i < patterns.Length; i++)
        {
            var pattern = choices.Values[i];
            // Calc uses ordinary exact comparison when the criterion has no
            // regex syntax. A lone metacharacter other than a dot is literal.
            var isRegex = HasLookupRegexSyntax(pattern);
            literals[i] = isRegex ? "FALSE()" : "TRUE()";
            if (!isRegex) { patterns[i] = "\"\""; continue; }
            var compiled = new CalcRegexPattern(pattern, MaxFormulaLength, context.CancellationToken, preserveCaseOptions: true);
            if (!compiled.TryCompile())
            {
                if (compiled.ExceedsLengthBound) { Limit("The translated lookup pattern exceeds the XLSX formula-length bound."); }
                UnsupportedReference("This lookup pattern has no qualified ICU to Excel mapping.");
                return null;
            }
            patterns[i] = WorkbookFormulaString("\\A(?:" + compiled.Expression + ")\\z");
        }
        return new(choices, patterns, literals);
    }

    private static bool HasLookupRegexSyntax(string pattern)
        => pattern == "." || pattern.Length > 1 && pattern.AsSpan().IndexOfAny("?*+.[]^$\\<>()|") >= 0;

    private string BindLookupRegexChoice(LetScope scope, LookupRegex? regex, string operand)
        => regex is { Source.Values.Count: > 1 } ? scope.Bind("choice", string.Join('+', regex.Source.Values.Select((value, index) =>
            $"IF(EXACT({operand},{WorkbookFormulaString(value)}),{Dimension(index + 1)},0)"))) : "1";

    private string PatternLookupPosition(string key, string vector, string sequence, int match, int search, bool lookup,
        LookupRegex? regex, string choice, bool excelOnly)
    {
        var order = search.ToString(CultureInfo.InvariantCulture);
        var miss = lookup ? "0" : "NA()";
        var mode = match.ToString(CultureInfo.InvariantCulture);
        var native = $"_xlfn.XMATCH({key},{vector},{mode},{order})";
        var include = $"NOT(ISBLANK({vector}))";
        var values = $"_xlfn._xlws.FILTER({vector},{include},0)";
        var positions = $"_xlfn._xlws.FILTER({sequence},{include},0)";
        // Calc searches the input text of an error cell in both pattern modes.
        const string errors = "\"#NULL!\",\"#DIV/0!\",\"#VALUE!\",\"#REF!\",\"#NAME?\",\"#NUM!\",\"#N/A\"";
        var printable = $"IFERROR({values}&\"\",CHOOSE(ERROR.TYPE({values}),{errors}))";
        var exact = LookupExtreme(search < 0, $"{positions}/EXACT({LookupUppercase(printable)},{LookupUppercase(key)})");
        var excel = match == 0 ? exact : regex is null ? Wildcard() : RegularExpression(regex);
        excel = $"IF(SUMPRODUCT(--{include})>0,{excel},NA())";
        return $"IFERROR({(excelOnly ? excel : $"IF({CalcRegexAvailable},{native},{excel})")},{miss})";

        string Wildcard()
        {
            var sourcePattern = WildcardRegexPattern(key);
            var position = LookupExtreme(search < 0, $"{positions}/_xlfn.REGEXTEST({printable},{sourcePattern},1)");
            return $"IF(_xlfn.REGEXTEST({key},{WorkbookFormulaString("[?*~]")},0),{position},{exact})";
        }

        string RegularExpression(LookupRegex plan)
        {
            if (plan.ExcelPatterns.Length == 0) { return "NA()"; }
            if (plan.LiteralTests.All(static test => test == "TRUE()")) { return exact; }
            var pattern = SelectRegexChoice(() => choice, plan.ExcelPatterns);
            var position = LookupExtreme(search < 0, $"{positions}/_xlfn.REGEXTEST({printable},{pattern},1)");
            return plan.LiteralTests.All(static test => test == "FALSE()") ? position
                : $"IF({SelectRegexChoice(() => choice, plan.LiteralTests)},{exact},{position})";
        }
    }

    private static string WildcardRegexPattern(string key)
        => WildcardRegexPattern(key, ReplaceWildcardToken);

    private static string WildcardRegexPattern(string key, Func<string, string, string, string> replace)
        => $"\"\\A\"&{WildcardRegexBody(key, replace)}&\"\\z\"";

    private static string ReplaceWildcardToken(string value, string pattern, string replacement)
        => $"_xlfn.REGEXREPLACE({value},{WorkbookFormulaString(pattern)},{WorkbookFormulaString(replacement)})";

    private static string WildcardRegexBody(string key, Func<string, string, string, string> replace)
    {
        // Calc drops a tilde that escapes an ordinary character and treats
        // an unpaired trailing tilde as literal.
        var stripped = replace(key, @"((?<!~)(?:~~)*)~(?=[^~?*])", "$1");
        var normalized = replace(stripped, @"((?<!~)(?:~~)*~)\z", "$1~");
        var escaped = replace(normalized, @"([\\.^$|+(){}\[\]])", @"\x{5C}$1");
        // Excel wildcard ? consumes one UTF-16 unit. Regex dot consumes one scalar.
        var single = replace(escaped, @"((?<!~)(?:~~)*)\?", "$1(?s:.)");
        var many = replace(single, @"((?<!~)(?:~~)*)\*", "$1(?s:.*)");
        var literals = replace(many, @"((?<!~)(?:~~)*)~([?*])", @"$1\x{5C}$2");
        return $"SUBSTITUTE({literals},\"~~\",\"~\")";
    }
}
