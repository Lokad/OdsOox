namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileSearch(MappedCall call, bool atEnd)
    {
        if (call.Arguments.Count is < 2 or > 3 || call.Arguments.Take(2).Any(argument => argument.Start == argument.End)) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }
        var (first, last) = Unwrap(call.Arguments[0]);
        var needle = Argument(call.Arguments[0]);
        var text = Argument(call.Arguments[1]);
        var hasStart = call.Arguments.Count == 3;
        var start = hasStart ? Argument(call.Arguments[2]) : "";
        var literalNeedle = last == first + 1 && needle.StartsWith('"');
        const string boundNeedle = "_xlpm.OdsOox.Search.needle";
        string pattern;
        var emptyLiteral = false;

        if (literalNeedle)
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
            pattern = Quote(MatchingSyntax == FormulaMatchSyntax.Wildcard ? literal : EscapeSearchPattern(literal));
            emptyLiteral = literal.Length == 0;
        }
        else
        {
            if (MatchingSyntax == FormulaMatchSyntax.RegularExpression && !TryNumericLiteral(call.Arguments[0], out _))
            { return UnsupportedReference("SEARCH in regular-expression mode requires a literal pattern with a qualified mapping."); }
            pattern = MatchingSyntax == FormulaMatchSyntax.Wildcard ? boundNeedle
                : "SUBSTITUTE(SUBSTITUTE(SUBSTITUTE(" + boundNeedle + ",\"~\",\"~~\"),\"*\",\"~*\"),\"?\",\"~?\")";
        }

        string? guarded = null;
        if (atEnd && call.Opening == 0 && frames.Count == 1 && !namedDefinition && !validationRange && !validationScalar
            && !InArrayCalculation() && MatchingSyntax != FormulaMatchSyntax.RegularExpression
            && (literalNeedle || DirectReference(call.Arguments[0])) && DirectReference(call.Arguments[1])
            && (!hasStart || DirectReference(call.Arguments[2])))
        {
            // Direct references read the start, then the subject, then the
            // needle. Eager expressions retain the original binding path.
            var searchStart = hasStart ? $"IF(ISTEXT({start}),{CoerceCalcLogicalText($"TRIM({start})", start, "")},{start})" : "";
            guarded = $"IF(ISERROR({text}),{text},{Render(searchStart)})";
            if (hasStart)
            {
                var ordinal = $"TRUNC({searchStart})";
                // Native SEARCH keeps the invalid-position error distinct
                // from an error converting the position to a number.
                guarded = $"IF(ISERROR({ordinal}),{ordinal},IF(OR({ordinal}<1,{ordinal}>2147483647),SEARCH(\"x\",\"x\",0),{guarded}))";
            }
            if (guarded.Length + call.PrefixLength > MaxFormulaLength) { guarded = null; }
        }
        var expression = guarded ?? Render(start);
        CheckNesting(expression, "SEARCH");
        return expression;

        bool DirectReference((int Start, int End) argument)
        {
            var (begin, end) = Unwrap(argument);
            return end == begin + 1 && tokens[begin] is { DefinedName: false, Area: { } area } token
                && IsSingleCell(area) && !token.Text.Contains(':');
        }

        string Render(string searchStart)
        {
            var suffix = hasStart ? "," + (searchStart.Length == 0 ? "0" : searchStart) : "";
            var search = "SEARCH(" + pattern + ",(" + text + ")&\"\"" + suffix + ")";
            if (literalNeedle) { return emptyLiteral ? "(" + search + "+--\"empty search\")" : search; }
            return "_xlfn.LET(" + boundNeedle + ",(" + needle + ")&\"\",IF(ISERROR(" + boundNeedle + ")," + boundNeedle + ","
                + search + "+IF(" + boundNeedle + "=\"\",--\"empty search\",0)))";
        }
        static string Quote(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        static string EscapeSearchPattern(string value) => value.Replace("~", "~~", StringComparison.Ordinal)
            .Replace("*", "~*", StringComparison.Ordinal).Replace("?", "~?", StringComparison.Ordinal);
    }
}
