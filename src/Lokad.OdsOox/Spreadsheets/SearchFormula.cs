namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileSearch(MappedCall call)
    {
        if (call.Arguments.Count is < 2 or > 3 || call.Arguments.Take(2).Any(argument => argument.Start == argument.End)) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }
        var (first, last) = Unwrap(call.Arguments[0]);
        var needle = Argument(call.Arguments[0]);
        var text = Argument(call.Arguments[1]);
        var start = call.Arguments.Count == 3 ? "," + Argument(call.Arguments[2]) : "";
        if (start == ",") { start = ",0"; }

        string expression;
        if (last == first + 1 && needle.StartsWith('"'))
        {
            var literal = needle[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
            if (MatchingSyntax == FormulaMatchSyntax.RegularExpression)
            {
                var decoded = literal.Length > 4 && literal.StartsWith(@"\Q", StringComparison.Ordinal)
                    && literal.EndsWith(@"\E", StringComparison.Ordinal) && !literal.AsSpan(2, literal.Length - 4).Contains(@"\E", StringComparison.Ordinal)
                    ? literal[2..^2] : RegexLiteral(literal, "SEARCH pattern");
                if (decoded is null) { return null; }
                literal = decoded;
            }
            var pattern = MatchingSyntax == FormulaMatchSyntax.Wildcard ? literal : EscapeSearchPattern(literal);
            expression = Search(Quote(pattern));
            if (literal.Length == 0) { expression = "(" + expression + "+--\"empty search\")"; }
        }
        else
        {
            if (MatchingSyntax == FormulaMatchSyntax.RegularExpression && !TryNumericLiteral(call.Arguments[0], out _))
            { return UnsupportedReference("SEARCH in regular-expression mode requires a literal pattern with a qualified mapping."); }
            const string pattern = "_xlpm.OdsOox.Search.needle";
            var native = MatchingSyntax == FormulaMatchSyntax.Wildcard ? pattern
                : "SUBSTITUTE(SUBSTITUTE(SUBSTITUTE(" + pattern + ",\"~\",\"~~\"),\"*\",\"~*\"),\"?\",\"~?\")";
            // Preserve an error in the needle before evaluating the other operands.
            // An empty needle fails only after SEARCH has evaluated those operands.
            expression = "_xlfn.LET(" + pattern + ",(" + needle + ")&\"\",IF(ISERROR(" + pattern + ")," + pattern + ","
                + Search(native) + "+IF(" + pattern + "=\"\",--\"empty search\",0)))";
        }
        CheckNesting(expression, "SEARCH");
        usesSearch = true;
        return expression;

        string Search(string pattern) => "SEARCH(" + pattern + ",(" + text + ")&\"\"" + start + ")";
        static string Quote(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        static string EscapeSearchPattern(string value) => value.Replace("~", "~~", StringComparison.Ordinal)
            .Replace("*", "~*", StringComparison.Ordinal).Replace("?", "~?", StringComparison.Ordinal);
    }
}
