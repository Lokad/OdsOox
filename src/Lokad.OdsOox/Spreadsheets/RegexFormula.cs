namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string LibreOfficeRegex = "ORG.LIBREOFFICE.REGEX";

    private bool InRegexTextOperand() => frames.Exists(static frame => frame.Mapped is { Name: LibreOfficeRegex, Arguments.Count: 0 });

    private string? CompileRegex(MappedCall call, bool wholeCell)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 4 || !Present(0) || !Present(1)) { Invalid(); }
        if (namedDefinition || validationRange || arguments.Any(argument => argument.Start != argument.End
                && (HasCalcArrayArgument(argument) || HasThreeDimensionalMatrixOperand(argument))))
        { return UnsupportedReference("REGEX requires scalar worksheet operands outside defined expressions and validation rules."); }

        var patterns = ReadAuthoredTextChoices(arguments[1]);
        if (patterns is null)
        { return UnsupportedReference("REGEX requires an authored text pattern to qualify it for Excel."); }
        var hasReplacement = Present(2);
        var replacements = hasReplacement ? ReadAuthoredTextChoices(arguments[2]) : null;
        if (hasReplacement && replacements is null)
        { return UnsupportedReference("REGEX requires an authored replacement with qualified capture and escape syntax."); }

        var constantOccurrence = ConstantOccurrence();
        var firstMatchOnly = constantOccurrence is "0" or "1" or InvalidSort;
        var anchor = patterns.Literal ? patterns.Values[0] : null;
        var liveOccurrence = constantOccurrence is null && IsLiveAuthoredCell(arguments[3]);
        var bareAnchor = anchor is ("^" or @"\A" or @"\z" or "$" or @"\Z")
            && StandaloneDirectSubject()
            && (!hasReplacement || replacements is { Literal: true }
                && replacements.Values[0].AsSpan().IndexOfAny('\\', '$') < 0);
        var singlePositionAnchor = bareAnchor && anchor is ("^" or @"\A" or @"\z")
            && (liveOccurrence || constantOccurrence == "-1" || constantOccurrence == "2"
                && TrySortLiteral(arguments[3], out var exactOccurrence) && exactOccurrence == 2);
        // Bare end anchors may also match before a single final line terminator.
        var finalLineAnchor = bareAnchor && liveOccurrence && anchor is ("$" or @"\Z");
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.rx.", nested: true), nested: true);
        string? rawOccurrence = null;
        var occurrence = constantOccurrence ?? BindOccurrence(out rawOccurrence);
        var rawPattern = patterns.Literal ? null : BindChoiceValue(1, "pattern", patterns);
        var rawReplacement = replacements is { Literal: false } ? BindChoiceValue(2, "replace", replacements) : null;
        var hasComputedChoices = rawPattern is not null || rawReplacement is not null;
        var textOperand = arguments[0];
        var textChoices = hasComputedChoices ? ReadAuthoredTextChoices(textOperand) : null;
        var encodedText = textChoices?.EncodesLiteralError == true ? textChoices.Program : null;
        var composedText = GeneratedLetOperand(textOperand)
            ?? GeneratedLetArithmetic(textOperand, includeConstructedMatrices: false, includeTextConcatenation: true);
        var errorsCompete = hasComputedChoices || constantOccurrence is null or InvalidSort;
        var textReference = errorsCompete && encodedText is null ? composedText?.Program.ReferenceResult : null;
        var textLiteralError = hasComputedChoices && encodedText is null ? composedText?.Program.LiteralErrorResult : null;
        var rawText = BindText();
        var text = DelimiterOperandIsText(arguments[0]) ? rawText : BindDelimiterText(scope, "t.", rawText);
        string? patternOrdinal = null;
        string? replacementOrdinal = null;
        var patternValues = patterns.Values.Count == 0 ? [""] : patterns.Values;
        var excelPatterns = new string[patternValues.Count];
        var excelReplacements = new string[patternValues.Count];
        var multiplePatterns = hasReplacement && patternValues.Count > 1;
        var replacementPlans = multiplePatterns ? new Dictionary<(int Count, string Names), string>() : null;
        var distinctReplacements = multiplePatterns ? new HashSet<string>(StringComparer.Ordinal) : null;
        var captureDependent = multiplePatterns && replacements?.Values.Any(static value => value.Contains('$')) == true;
        var renderedReplacements = 0;
        for (var index = 0; index < patternValues.Count; index++)
        {
            var compiled = new CalcRegexPattern(patternValues[index], MaxFormulaLength, context.CancellationToken);
            if (!compiled.TryCompile())
            {
                if (compiled.ExceedsLengthBound) { Limit("The translated REGEX pattern exceeds the XLSX formula-length bound."); }
                return UnsupportedReference("This REGEX pattern has no qualified ICU to Excel mapping.");
            }
            if (!compiled.RepeatedMatchesQualified && !firstMatchOnly && !singlePositionAnchor && !finalLineAnchor)
            { return UnsupportedReference("REGEX can select an empty match. Later matches have no qualified ICU to Excel mapping."); }
            excelPatterns[index] = WorkbookFormulaString(compiled.Expression);
            if (replacements is null) { continue; }
            var captures = captureDependent ? compiled.ReplacementCaptures : (0, "");
            if (replacementPlans is not null && replacementPlans.TryGetValue(captures, out var previous))
            { excelReplacements[index] = previous; continue; }
            var alternatives = new string[replacements.Values.Count];
            for (var choice = 0; choice < alternatives.Length; choice++)
            {
                var translated = compiled.TranslateReplacement(replacements.Values[choice]);
                if (translated is null)
                { return UnsupportedReference("REGEX requires an authored replacement with qualified capture and escape syntax."); }
                alternatives[choice] = WorkbookFormulaString(translated);
            }
            var replacementPlan = SelectRegexChoice(ReplacementIndex, alternatives);
            if (distinctReplacements?.Add(replacementPlan) == true) { renderedReplacements += replacementPlan.Length; }
            if (renderedReplacements > MaxFormulaLength) { Limit("A translated REGEX selection exceeds the XLSX formula-length bound."); }
            replacementPlans?.Add(captures, replacementPlan);
            excelReplacements[index] = replacementPlan;
        }

        var excelPattern = SelectRegexChoice(PatternIndex, excelPatterns);
        if (patternOrdinal is not null) { excelPattern = scope.Bind("pattern", excelPattern); }
        var terminal = finalLineAnchor
            ? scope.Bind("terminal", $"IF(EXACT(RIGHT({text},2),CHAR(13)&CHAR(10)),2,"
                + $"--OR(IFERROR(_xlfn.UNICODE(RIGHT({text},1)),0)={{10,11,12,13,133,8232,8233}}))")
            : null;
        var result = replacements is null ? Extract() : Replace(SelectRegexChoice(PatternIndex, excelReplacements));
        if (occurrence != "1") { result = $"IF(ISERROR({occurrence}),{occurrence},IF({occurrence}=0,{text},{result}))"; }

        var calcArguments = new string[arguments.Count];
        for (var index = 0; index < calcArguments.Length; index++)
        {
            calcArguments[index] = index switch
            {
                0 => CalcOperand(0, rawText),
                1 when rawPattern is not null => rawPattern,
                2 when rawReplacement is not null => rawReplacement,
                3 when rawOccurrence is not null => CalcOperand(3, rawOccurrence),
                _ => Present(index) ? Argument(arguments[index]) : ""
            };
        }
        var native = FutureCall(LibreOfficeRegex, calcArguments);
        var selected = $"IF({CalcRegexAvailable},{native},{result})";
        if (hasComputedChoices)
        {
            // An invalid occurrence is checked before the literal errors on
            // Calc's argument stack. Eager errors precede both checks.
            selected = PreserveLiteralError(rawReplacement, replacements?.EncodesLiteralError == true, selected);
            selected = PreserveLiteralError(rawPattern, patterns.EncodesLiteralError, selected);
            selected = PreserveLiteralError(rawText, encodedText is not null, selected);
            if (textLiteralError is not null)
            { selected = $"IF(IF(ISERROR({occurrence}),FALSE(),IFERROR({textLiteralError},FALSE())),{rawText},{selected})"; }
            if (rawReplacement is not null) { selected = $"IF(ISERROR({rawReplacement}),{rawReplacement},{selected})"; }
            if (rawPattern is not null) { selected = $"IF(ISERROR({rawPattern}),{rawPattern},{selected})"; }
        }
        if (textReference is not null || textLiteralError is not null)
        {
            var delayed = textReference is null ? textLiteralError : textLiteralError is null ? textReference : $"OR({textReference},{textLiteralError})";
            selected = $"IF(IF(ISERROR({rawText}),NOT(IFERROR({delayed},FALSE())),FALSE()),{rawText},{selected})";
        }
        else if (errorsCompete) { selected = PreserveEagerOperandError(textOperand, rawText, selected, null); }
        var expression = scope.Finish(call, selected);
        CheckNesting(expression, "REGEX");
        return expression;

        bool StandaloneDirectSubject() => wholeCell && !validationScalar && !InArrayCalculation() && IsLiveAuthoredCell(arguments[0]);

        bool Present(int index) => index < arguments.Count && arguments[index].Start != arguments[index].End;

        string PatternIndex() => patternOrdinal ??= BindChoiceOrdinal("patternindex", rawPattern, patterns.Values);

        string ReplacementIndex() => replacementOrdinal ??= BindChoiceOrdinal("replaceindex", rawReplacement, replacements?.Values ?? []);

        string BindChoiceValue(int index, string name, AuthoredTextChoices choices)
            => choices.Program is { } program ? scope.Bind(name + "raw", RenderProgram(program), new(program, false))
                : BindCalcScalarOperand(scope, name, arguments[index]);

        string PreserveLiteralError(string? raw, bool encoded, string otherwise)
            => raw is null || !encoded ? otherwise
                : $"IF(IF(ISERROR({occurrence}),FALSE(),ISNUMBER({raw})),CHOOSE({raw},{string.Join(',', Errors)}),{otherwise})";

        string BindChoiceOrdinal(string name, string? raw, IReadOnlyList<string> values)
            => raw is null ? "1" : BindAuthoredTextChoiceOrdinal(scope, name, raw, values, "REGEX");

        string BindText()
        {
            if (encodedText is not null) { return scope.Bind("raw", RenderProgram(encodedText), new(encodedText, false)); }
            if (textReference is null && textLiteralError is null || composedText is not { } selectedText)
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
            return FormulaStringLiteral(argument) switch
            { null => null, "" => "1", "g" => hasReplacement ? "-1" : "1", _ => InvalidSort };
        }

        string BindOccurrence(out string raw)
        {
            raw = BindCalcScalarOperand(scope, "flag", arguments[3]);
            var global = hasReplacement ? "-1" : "1";
            string numericPosition;
            if (singlePositionAnchor || finalLineAnchor)
            {
                var thirdPosition = finalLineAnchor ? $"+(SIGN(STANDARDIZE({raw},3,1))>=0)" : "";
                numericPosition = $"IF(({raw}<0)+(SIGN(STANDARDIZE({raw},2147483647,1))>0),{InvalidSort},"
                    + $"(SIGN(STANDARDIZE({raw},1,1))>=0)+(SIGN(STANDARDIZE({raw},2,1))>=0){thirdPosition})";
            }
            else if (liveOccurrence && patterns.Literal && patterns.Values[0].Length != 0
                && replacements is null or { Literal: true } && StandaloneDirectSubject())
            {
                // Calc checks the original value and truncates it without snapping.
                var ordinal = BindExactFloor(scope, "ordinal.", raw);
                numericPosition = $"IF(({raw}<0)+(SIGN(STANDARDIZE({raw},2147483647,1))>0),{InvalidSort},{ordinal})";
            }
            else { numericPosition = $"IF(({raw}<0)+({raw}>2147483647),{InvalidSort},TRUNC({raw}))"; }
            var flags = $"IF({raw}=\"\",1,IF(EXACT({raw},\"g\"),{global},{InvalidSort}))";
            return scope.Bind("occurrence", $"IF(ISERROR({raw}),{raw},IF(ISBLANK({raw}),1,IF(ISTEXT({raw}),{flags},"
                + $"IF(ISLOGICAL({raw}),--{raw},{numericPosition}))))");
        }

        string Extract()
        {
            if (singlePositionAnchor)
            {
                var match = liveOccurrence ? $"IF({occurrence}=1,\"\",NA())" : "NA()";
                return $"IF(ISERROR({text}),{text},{match})";
            }
            if (terminal is not null)
            { return $"IF(ISERROR({text}),{text},IF({occurrence}<=1+({terminal}>0),\"\",NA()))"; }
            var first = $"_xlfn.REGEXEXTRACT({text},{excelPattern})";
            if (firstMatchOnly) { return first; }
            var matches = scope.Prefix + "matches";
            var nth = $"{LetOpen}{matches},_xlfn.TOCOL(_xlfn.REGEXEXTRACT({text},{excelPattern},1)),"
                + $"IF({occurrence}>_xlfn.IFNA(ROWS({matches}),0),NA(),INDEX({matches},{occurrence},1)))";
            return $"IF(ISERROR({text}),{text},IF({occurrence}=1,{first},{nth}))";
        }

        string Replace(string translated)
        {
            if (singlePositionAnchor)
            {
                if (occurrence == "2") { return text; }
                var replaced = anchor == @"\z" ? $"{text}&{translated}" : $"{translated}&{text}";
                return liveOccurrence ? $"IF({occurrence}>1,{text},{replaced})" : replaced;
            }
            if (terminal is not null)
            {
                var append = $"{text}&{translated}";
                // Locate the exact suffix without mixing Excel's length and substring coordinates.
                var suffix = scope.Bind("suffix", $"RIGHT({text},{terminal})");
                var inserted = $"_xlfn.TEXTBEFORE({text},{suffix},-1)&{translated}&{suffix}&IF({occurrence}=-1,{translated},\"\")";
                return $"IF({occurrence}<2,IF({terminal}=0,{append},{inserted}),IF(({occurrence}=2)*({terminal}>0),{append},{text}))";
            }
            var ordinal = occurrence == "-1" ? "0" : occurrence == "1" ? "1" : $"MAX(0,{occurrence})";
            return $"_xlfn.REGEXREPLACE({text},{excelPattern},{translated},{ordinal})";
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

    private string SelectRegexChoice(Func<string> ordinal, IReadOnlyList<string> values)
    {
        if (values.Count == 0) { return "\"\""; }
        if (values.All(value => value == values[0])) { return values[0]; }
        var expression = $"CHOOSE({ordinal()},{string.Join(',', values)})";
        if (expression.Length > MaxFormulaLength) { Limit("A translated REGEX selection exceeds the XLSX formula-length bound."); }
        return expression;
    }

    private string? FormulaStringLiteral((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end != start + 1) { return null; }
        var literal = tokens[start].AuthoredLiteral ?? tokens[start].Text;
        return literal.StartsWith('"') ? literal[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal) : null;
    }

    private static string WorkbookFormulaString(string value)
    {
        var literal = "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        return literal.Contains('[') || literal.Contains(']') || literal.Contains(":,", StringComparison.Ordinal)
            ? "(" + EscapeRegexWorkbookLiteral(literal) + ")" : literal;
    }

    // Calc's XLSX LET importer can misread a colon followed by a comma in a string binding.
    private static string EscapeRegexWorkbookLiteral(string literal) => EscapeFormulaBrackets(literal, escapeClosing: true)
        .Replace(":,", "\"&CHAR(58)&\",", StringComparison.Ordinal);
}
