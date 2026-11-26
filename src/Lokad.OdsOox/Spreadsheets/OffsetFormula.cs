namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileOffset(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 3 or > 5 || arguments[0].Start == arguments[0].End) { Invalid(); }
        if (validationRange && !validationOffsetList || InAuthoredArrayCalculation())
        { return UnsupportedReference("OFFSET is supported in ordinary worksheet formulas and defined expressions."); }

        var (first, last) = Unwrap(arguments[0]);
        if (last != first + 1 || !(tokens[first].Area is { } area && SameWorksheet(area)
            || tokens[first].DefinedName && (!namedDefinition || validationOffsetList)
            || tokens[first] is { MayReturnReference: true } anchor && anchor.Text.StartsWith("OFFSET(", StringComparison.Ordinal)))
        { return UnsupportedReference("OFFSET requires a single-sheet reference or another OFFSET as its anchor. Worksheet formulas and list rules also accept a defined name."); }
        if (validationOffsetList && frames.Count == 1 && !KnownOne(3) && !KnownOne(4))
        { return UnsupportedReference("An OFFSET list must return one row or column; the rule is omitted."); }

        var translated = new string[arguments.Count];
        translated[0] = Argument(arguments[0]);
        List<string> laterErrors = [];
        for (var index = translated.Length - 1; index > 0; index--)
        {
            var argument = arguments[index];
            if (HasCalcArrayArgument(argument))
            { return UnsupportedReference("OFFSET positions and dimensions require scalar operands."); }
            if (CompilePosition(argument, index) is not { } position) { return null; }
            translated[index] = position;
        }

        var expression = NativeCall(call.Name, translated);
        CheckNesting(expression, call.Name);
        return expression;

        bool KnownOne(int slot)
        {
            if (arguments.Count > slot && arguments[slot].Start != arguments[slot].End)
            { return TrySignedNumericLiteral(arguments[slot], out var literal) && literal == 1; }
            if (tokens[first].Area is not { } rectangle) { return false; }
            var a = rectangle.First;
            var b = rectangle.Last;
            return slot == 3 ? a.Row != 0 && a.Row == b.Row && a.FixedRow == b.FixedRow
                : a.Column != 0 && a.Column == b.Column && a.FixedColumn == b.FixedColumn;
        }

        string? CompilePosition((int Start, int End) argument, int index)
        {
            var dimension = index > 2;
            if (argument.Start == argument.End) { return dimension ? "" : "0"; }
            if (TrySignedNumericLiteral(argument, out var literal) && literal == Math.Truncate(literal))
            { return dimension && literal < 0 ? "0" : Argument(argument); }

            var text = Argument(argument);
            var operand = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
            var bound = index is 1 or 3 ? "1048577" : "16385";
            if (operand is null && !text.Contains(LetOpen, StringComparison.Ordinal))
            {
                var (start, end) = Unwrap(argument);
                var deferred = end == start + 1 && (tokens[start].Area is not null || tokens[start].Text.StartsWith('"'));
                var knownNumeric = IsNumericOperand(argument);
                var numeric = knownNumeric ? $"({text})" : $"1*({text})";
                var position = OffsetPosition(numeric, dimension, bound, null);
                var coercion = numeric;
                if (!knownNumeric)
                {
                    position = OffsetLogicals(text, position);
                    coercion = OffsetLogicals(text, numeric);
                }
                var error = $"ISERROR({coercion})";
                if (deferred)
                {
                    // Calc reads errors from reference and text operands in
                    // reverse argument order, after evaluating expressions.
                    // Defer this error unless a later operand has priority.
                    var fallback = laterErrors.Count == 0 ? text
                        : $"IF({NativeCall("OR", laterErrors)},{(dimension ? "1" : "0")},{text})";
                    position = $"IF({error},{fallback},{position})";
                }
                laterErrors.Add(error);
                return position;
            }

            // Keep OFFSET outside LET so its consumers receive a reference.
            var scope = new LetScope(CalendarPrefix(call, "_xlpm.of." + Dimension(index) + ".", nested: true), false);
            if (operand is { } generated)
            {
                foreach (var declaration in generated.Program.Declarations)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    scope.BindName(declaration.Name, declaration.Value);
                }
            }
            var raw = scope.Bind("raw", operand?.Result ?? text);
            var value = scope.Bind("v", OffsetLogicals(raw, $"1*({raw})"));
            var result = OffsetPosition(value, dimension, bound, scope);
            var formula = scope.Finish(result, logical: false, out _);
            if (validationOffsetList)
            {
                if (NameValidationOffsetGeometry(formula) is not { } helper) { return null; }
                laterErrors.Add($"ISERROR({helper})");
                return helper;
            }
            usesOffsetArgumentScope = true;
            laterErrors.Add(operand?.Program.OffsetErrorProbe ?? $"ISERROR({formula})");
            return formula;
        }
    }

    // Inspect logical spellings without catching an error from an earlier
    // geometry argument while Calc evaluates a later argument.
    private static string OffsetLogicals(string raw, string numeric)
        => $"IF(TRIM({raw})=\"TRUE\",1,IF(TRIM({raw})=\"FALSE\",0,{numeric}))";

    private static string OffsetPosition(string number, bool dimension, string bound, LetScope? scope)
    {
        // Cap unusable magnitudes before scaling. A zero dimension makes
        // native OFFSET reject backwards ranges.
        var magnitude = Bind("m", dimension ? $"MAX(0,MIN({bound},{number}))" : $"MIN({bound},ABS({number}))");
        var nearest = Bind("n", $"ROUND({magnitude},0)");
        var below = $"SIGN(STANDARDIZE({magnitude},{nearest},1))<0";
        var scale = Bind("scale", $"POWER(10,14-INT(LOG10(MAX(0.1,{nearest}-1))))");
        var crosses = RoundAcrossInteger(magnitude, $"({nearest}-1)", scale);
        // In the worksheet range, only these exponent transitions can make
        // Calc round upward before the ordinary decimal half-step.
        // The offsets are five, six and nine binary steps below their decade.
        var decadeOffset = $"IF({nearest}=1000,5*POWER(2,-43),IF({nearest}=100000,6*POWER(2,-36),IF({nearest}=1000000,9*POWER(2,-33),0)))";
        var crossesDecade = $"SIGN(STANDARDIZE({magnitude},{nearest}-({decadeOffset}),1))>=0";
        var whole = $"({nearest}-IF({below},--NOT(OR({crosses},{crossesDecade})),0))";
        return dimension ? whole : $"SIGN({number})*{whole}";

        string Bind(string name, string value) => scope?.Bind(name, value) ?? value;
    }

    private bool HasMultipleOffsetScopes(string expression)
    {
        // Calc can leave bindings unresolved after the first imported LET.
        var found = false;
        for (var index = 0; index < expression.Length;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (expression[index] is '"' or '\'')
            {
                SkipQuoted(expression, ref index);
                continue;
            }
            if (expression.AsSpan(index).StartsWith(LetOpen, StringComparison.Ordinal))
            {
                if (found) { return true; }
                found = true;
                index += LetOpen.Length;
                continue;
            }
            index++;
        }
        return false;
    }
}
