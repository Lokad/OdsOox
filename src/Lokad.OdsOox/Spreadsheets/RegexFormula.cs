namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string LibreOfficeRegex = "ORG.LIBREOFFICE.REGEX";

    private bool InRegexTextOperand() => frames.Exists(static frame => frame.Mapped is { Name: LibreOfficeRegex, Arguments.Count: 0 });

    private string? CompileRegex(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 4 || !Present(0) || !Present(1)) { Invalid(); }
        if (namedDefinition || validationRange || arguments.Any(argument => argument.Start != argument.End
                && (HasCalcArrayArgument(argument) || HasThreeDimensionalMatrixOperand(argument))))
        { return UnsupportedReference("REGEX requires scalar worksheet operands outside defined expressions and validation rules."); }

        var pattern = RegexLiteral(arguments[1]);
        if (pattern is null)
        { return UnsupportedReference("REGEX requires an authored text pattern to qualify it for Excel."); }
        var compiled = new CalcRegexPattern(pattern, MaxFormulaLength, context.CancellationToken);
        if (!compiled.TryCompile())
        {
            if (compiled.ExceedsLengthBound) { Limit("The translated REGEX pattern exceeds the XLSX formula-length bound."); }
            return UnsupportedReference("This REGEX pattern has no qualified ICU to Excel mapping.");
        }

        string? replacement = null;
        if (Present(2))
        {
            var authored = RegexLiteral(arguments[2]);
            replacement = authored is null ? null : compiled.TranslateReplacement(authored);
            if (replacement is null)
            { return UnsupportedReference("REGEX requires an authored replacement with qualified capture and escape syntax."); }
        }

        var constantOccurrence = ConstantOccurrence();
        var firstMatchOnly = constantOccurrence is "0" or "1" or InvalidSort;
        if (!compiled.RepeatedMatchesQualified && !firstMatchOnly)
        { return UnsupportedReference("REGEX can select an empty match. Later matches have no qualified ICU to Excel mapping."); }

        var scope = new LetScope(CalendarPrefix(call, "_xlpm.rx.", nested: true), nested: true);
        string? rawOccurrence = null;
        var occurrence = constantOccurrence ?? BindOccurrence(out rawOccurrence);
        var textOperand = arguments[0];
        var composedText = GeneratedLetOperand(textOperand)
            ?? GeneratedLetArithmetic(textOperand, includeConstructedMatrices: false, includeTextConcatenation: true);
        var errorsCompete = constantOccurrence is null or InvalidSort;
        var textReference = errorsCompete ? composedText?.Program.ReferenceResult : null;
        var rawText = BindText();
        var text = DelimiterOperandIsText(arguments[0]) ? rawText : BindDelimiterText(scope, "t.", rawText);
        var excelPattern = RegexWorkbookString(compiled.Expression);
        var result = replacement is null ? Extract() : Replace(replacement);
        if (occurrence != "1") { result = $"IF(ISERROR({occurrence}),{occurrence},IF({occurrence}=0,{text},{result}))"; }

        var calcArguments = new string[arguments.Count];
        for (var index = 0; index < calcArguments.Length; index++)
        {
            calcArguments[index] = index switch
            {
                0 => CalcOperand(0, rawText),
                3 when rawOccurrence is not null => CalcOperand(3, rawOccurrence),
                _ => Present(index) ? Argument(arguments[index]) : ""
            };
        }
        var native = FutureCall(LibreOfficeRegex, calcArguments);
        var selected = $"IF({CalcRegexAvailable},{native},{result})";
        if (textReference is not null)
        { selected = $"IF(IF(ISERROR({rawText}),NOT(IFERROR({textReference},FALSE())),FALSE()),{rawText},{selected})"; }
        else if (errorsCompete) { selected = PreserveEagerOperandError(textOperand, rawText, selected, null); }
        var expression = scope.Finish(call, selected);
        CheckNesting(expression, "REGEX");
        return expression;

        bool Present(int index) => index < arguments.Count && arguments[index].Start != arguments[index].End;

        string BindText()
        {
            if (textReference is null || composedText is not { } selectedText)
            { return scope.Bind("raw", Argument(textOperand), composedText); }
            // Calc can materialize a reference selected by IF when LET stores
            // the error. Share the predicate with the reference check.
            foreach (var declaration in selectedText.Program.Declarations) { scope.BindName(declaration.Name, declaration.Value); }
            return scope.Bind("raw", selectedText.Result);
        }

        string? ConstantOccurrence()
        {
            if (!Present(3)) { return "1"; }
            var argument = arguments[3];
            if (TrySortLiteral(argument, out var numeric))
            { return numeric is < 0 or > int.MaxValue ? InvalidSort : Dimension((int)numeric); }
            return RegexLiteral(argument) switch
            { null => null, "" => "1", "g" => replacement is null ? "1" : "-1", _ => InvalidSort };
        }

        string BindOccurrence(out string raw)
        {
            raw = BindCalcScalarOperand(scope, "flag", arguments[3]);
            var global = replacement is null ? "1" : "-1";
            var numericPosition = $"IF(({raw}<0)+({raw}>2147483647),{InvalidSort},TRUNC({raw}))";
            var flags = $"IF({raw}=\"\",1,IF(EXACT({raw},\"g\"),{global},{InvalidSort}))";
            return scope.Bind("occurrence", $"IF(ISERROR({raw}),{raw},IF(ISBLANK({raw}),1,IF(ISTEXT({raw}),{flags},"
                + $"IF(ISLOGICAL({raw}),--{raw},{numericPosition}))))");
        }

        string Extract()
        {
            var first = $"_xlfn.REGEXEXTRACT({text},{excelPattern})";
            if (firstMatchOnly) { return first; }
            var matches = scope.Prefix + "matches";
            var nth = $"{LetOpen}{matches},_xlfn.TOCOL(_xlfn.REGEXEXTRACT({text},{excelPattern},1)),"
                + $"IF({occurrence}>_xlfn.IFNA(ROWS({matches}),0),NA(),INDEX({matches},{occurrence},1)))";
            return $"IF(ISERROR({text}),{text},IF({occurrence}=1,{first},{nth}))";
        }

        string Replace(string translated)
        {
            var ordinal = occurrence == "-1" ? "0" : occurrence == "1" ? "1" : $"MAX(0,{occurrence})";
            return $"_xlfn.REGEXREPLACE({text},{excelPattern},{RegexWorkbookString(translated)},{ordinal})";
        }

        string CalcOperand(int index, string bound)
        {
            var (start, end) = Unwrap(arguments[index]);
            // Calc reads a cell through its native reference, including its
            // blank state and string representation. Computations are shared.
            return end == start + 1 && (tokens[start].ScalarCell || tokens[start].Area is not null)
                ? Argument(arguments[index]) : bound;
        }
    }

    private string? RegexLiteral((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end != start + 1) { return null; }
        var literal = tokens[start].AuthoredLiteral ?? tokens[start].Text;
        return literal.StartsWith('"') ? literal[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal) : null;
    }

    private static string RegexWorkbookString(string value)
    {
        var literal = "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        return literal.Contains('[') || literal.Contains(']') ? "(" + EscapeFormulaBrackets(literal, escapeClosing: true) + ")" : literal;
    }
}
