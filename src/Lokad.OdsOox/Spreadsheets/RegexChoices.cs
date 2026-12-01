namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record RegexChoices(IReadOnlyList<string> Values, LetProgram? Program)
    {
        public bool Literal { get; init; }
        public bool EncodesLiteralError { get; init; }
        public bool UsesErrorHandler { get; init; }
    }

    private bool InRegexChoiceOperand() => frames.FindLast(static frame => frame.Mapped?.Name == LibreOfficeRegex).Mapped
        is { Arguments.Count: <= 2 } || ExtendedLookupCall() is { Arguments.Count: 0 } || InLegacyRegexChoiceOperand();

    private bool InLegacyRegexChoiceOperand()
        => MatchingSyntax == FormulaMatchSyntax.RegularExpression && frames.FindLast(static frame => frame.Mapped?.Name
            is "MATCH" or "VLOOKUP" or "HLOOKUP").Mapped is { Arguments.Count: 0 };

    private RegexChoices? ReadRegexChoices((int Start, int End) argument)
    {
        if (FormulaStringLiteral(argument) is { } literal) { return new([literal], null) { Literal = true }; }
        var (start, end) = Unwrap(argument);
        if (end == start + 1)
        {
            var value = tokens[start];
            if (value.RegexChoices is { } choices) { return choices; }
            var ordinal = Array.IndexOf(Errors, value.Text) + 1;
            if (ordinal != 0) { return new([], new([], Dimension(ordinal))) { EncodesLiteralError = true }; }
        }
        if (end == start + 2 && tokens[start].Text == "NA(" && tokens[start + 1].Text == ")")
        { return new([], null); }
        if (end == start + 3 && tokens[start + 1].Text == "/"
            && tokens[start].NumericLiteral && tokens[start + 2].TryNumericLiteral(out var denominator) && denominator == 0)
        { return new([], null); }
        return null;
    }

    private RegexChoices? ReadRegexChoices(MappedCall call)
    {
        var arguments = call.Arguments;
        var firstChoice = call.Name switch
        {
            "IF" when arguments.Count == 3 => 1,
            "CHOOSE" when arguments.Count is >= 2 and <= 255 => 1,
            "IFERROR" or "IFNA" when arguments.Count == 2 => 0,
            _ => -1
        };
        if (firstChoice < 0 || arguments.Any(argument => argument.Start == argument.End
                || HasCalcArrayArgument(argument) || HasThreeDimensionalMatrixOperand(argument))) { return null; }

        var choices = new RegexChoices?[arguments.Count];
        var values = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var encode = false;
        var compose = call.Name is "IFNA" or "CHOOSE" || call.Name == "IF" && InLegacyRegexChoiceOperand();
        var errorHandler = call.Name is "IFNA" or "IFERROR";
        for (var index = firstChoice; index < arguments.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (ReadRegexChoices(arguments[index]) is not { } choice) { return null; }
            choices[index] = choice;
            foreach (var value in choice.Values)
            {
                if (seen.Add(value)) { values.Add(value); }
            }
            encode |= choice.EncodesLiteralError;
            compose |= choice.Program is not null;
            errorHandler |= choice.UsesErrorHandler;
        }
        return new(values, compose ? ComposeChoices() : null) { EncodesLiteralError = encode, UsesErrorHandler = errorHandler };

        LetProgram ComposeChoices()
        {
            // Successful alternatives are text. Store literal error tokens as
            // numeric ordinals, leaving computed errors as worksheet errors.
            // Calc gives these two origins different priority in REGEX.
            var prefix = CalendarPrefix(call, "_xlpm.rc.", nested: true);
            var key = prefix + "key";
            var declarations = new List<LetDeclaration>();
            string result;
            if (firstChoice == 0)
            {
                var primary = Read(0, null);
                var value = prefix + "value";
                declarations.Add(new(value, primary));
                var catches = call.Name == "IFNA" ? $"ISNA({value})" : $"ISERROR({value})";
                if (choices[0]?.EncodesLiteralError == true)
                {
                    var literal = call.Name == "IFNA"
                        ? $"IFERROR(ISNUMBER({value})*({value}={Dimension(Array.IndexOf(Errors, "#N/A") + 1)}),FALSE())"
                        : $"ISNUMBER({value})";
                    catches = $"OR({catches},{literal})";
                }
                declarations.Add(new(key, catches));
                result = $"IF({key},{Read(1, key)},{value})";
            }
            else if (call.Name == "IF")
            {
                declarations.Add(new(key, $"IF({Read(0, null)},1,0)"));
                result = $"IF({key},{Read(1, $"IFERROR({key}=1,FALSE())")},{Read(2, $"IFERROR({key}=0,FALSE())")})";
            }
            else
            {
                var selector = Read(0, null);
                var round = new LetScope(prefix + "n.", nested: true);
                // Any integer outside 1..254 is invalid. Bound the magnitude
                // before emulating Calc's approximate integer conversion.
                var bounded = round.Bind("bounded", $"MAX(0,MIN(255,{selector}*1))");
                var indexValue = BindApproximateFloorOfBoundedMagnitude(round, "", bounded);
                round.Finish(indexValue, logical: false, out var rounded);
                declarations.AddRange((rounded ?? throw new InvalidOperationException("Missing REGEX selector bindings.")).Declarations);
                declarations.Add(new(key, indexValue));
                var branches = new string[arguments.Count - 1];
                for (var index = 1; index < arguments.Count; index++)
                { branches[index - 1] = Read(index, $"IFERROR({key}={Dimension(index)},FALSE())"); }
                result = $"CHOOSE({key},{string.Join(',', branches)})";
            }
            return new(declarations, result);

            string Read(int index, string? guard)
            {
                var argument = arguments[index];
                var choice = choices[index]?.Program;
                var ordinary = choice is null ? GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument) : null;
                var program = choice ?? ordinary?.Program;
                if (program is null) { return Argument(argument); }
                if (guard is null) { declarations.AddRange(program.Declarations); }
                else { AppendGuardedBindings(declarations, program, guard); }
                return choice?.Result ?? ordinary?.Result ?? program.Result;
            }
        }
    }
}
