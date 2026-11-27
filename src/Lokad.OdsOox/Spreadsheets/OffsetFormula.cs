using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal readonly record struct DefinedOffsetAnchor(string Name, string? Sheet);
internal readonly record struct DefinedOffsetRange(ValidationListRange Range, string Expression);

internal sealed partial class OpenFormula
{
    // XML input cannot contain these delimiters. The owner replaces them before writing XML.
    private const char OffsetReferenceStart = '\u0001';
    private const char OffsetReferenceEnd = '\u0002';
    private List<DefinedOffsetAnchor>? definedOffsetAnchors;
    private List<DefinedOffsetRange>? definedOffsetRanges;
    public IReadOnlyList<DefinedOffsetAnchor>? DefinedOffsetAnchors => definedOffsetAnchors;
    public IReadOnlyList<DefinedOffsetRange>? DefinedOffsetRanges => definedOffsetRanges;

    private string? CompileOffset(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 3 or > 5 || arguments[0].Start == arguments[0].End) { Invalid(); }
        var array = authoredArray || frames.Exists(static frame => frame.Mapped?.Name == "SUMPRODUCT");
        if (validationRange && !validationOffsetList || InAuthoredArrayCalculation() && !array)
        { return UnsupportedReference("This array or validation context has no qualified OFFSET mapping."); }

        var (first, last) = Unwrap(arguments[0]);
        var name = last == first + 1 && tokens[first].DefinedName;
        var possible = name ? new OffsetOperand(Argument(arguments[0]), null) : ReadOffsetReference(arguments[0], allowList: false);
        if (possible is not { } anchor || validationOffsetList && !(last == first + 1 && (name || tokens[first].Area is not null || tokens[first].OffsetReference)))
        { return UnsupportedReference("OFFSET requires a contiguous worksheet reference, a defined name or a reference-form INDEX, IF, CHOOSE or OFFSET anchor."); }
        if (validationOffsetList && frames.Count == 1 && !KnownOne(3) && !KnownOne(4))
        { return UnsupportedReference("An OFFSET list must return one row or column; the rule is omitted."); }
        call.VectorListReference = validationBareSelector && (KnownOne(3) || KnownOne(4)
            || arguments.Skip(3).All(static argument => argument.Start == argument.End) && IsVectorListReference(arguments[0]));

        var translated = new string[arguments.Count];
        if (name && namedDefinition && !validationOffsetList)
        { anchor = new(DeferDefinedOffsetAnchor(tokens[first].Text), null); }
        List<string> laterErrors = [];
        for (var index = translated.Length - 1; index > 0; index--)
        {
            var argument = arguments[index];
            if (HasCalcArrayArgument(argument))
            { return UnsupportedReference("OFFSET positions and dimensions require scalar operands."); }
            if (CompilePosition(argument, index) is not { } position) { return null; }
            translated[index] = position;
        }

        var checkGeometry = array && (translated[1] != "0" || translated[2] != "0"
            || translated.Length >= 4 && translated[3].Length != 0 || translated.Length == 5 && translated[4].Length != 0);
        var computedReference = last == first + 1 && tokens[first].OffsetReference;
        if (array && !checkGeometry && computedReference)
        {
            // Zero displacement and inherited size preserve a computed reference.
            // A second reference operation can change a selector's error on import.
            call.OffsetChoice = tokens[first].OffsetChoice;
            return Argument(arguments[0]);
        }
        var expression = WriteOffsetReference(call, anchor, reference =>
        {
            translated[0] = reference;
            var native = NativeCall(call.Name, translated);
            if (!checkGeometry) { return native; }
            // Inspect reference identity before interpreting an error as invalid
            // geometry. OFFSET can address cells that themselves contain errors.
            var errors = laterErrors.Count == 0 ? "" : $",NOT({NativeCall("OR", laterErrors)})";
            if (computedReference)
            {
                // An evaluated selector error precedes geometry coercion in Calc.
                // Return it before another OFFSET can replace it with a type error.
                var invalid = $"NOT(ISREF({native}))";
                if (errors.Length != 0) { invalid = $"AND({invalid}{errors})"; }
                return $"IF(ISREF({reference}),IF({invalid},#VALUE!,{native}),{reference})";
            }
            return $"IF(AND(ISREF({reference}),NOT(ISREF({native})){errors}),#VALUE!,{native})";
        });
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
            var raw = BindOffsetInput(scope, operand, text);
            var value = scope.Bind("v", OffsetLogicals(raw, $"1*({raw})"));
            var result = OffsetPosition(value, dimension, bound, scope);
            var formula = scope.Finish(result, logical: false, out _);
            if (validationOffsetList && !validationOffsetSelector)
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

    private bool IsCompleteOffset((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        return last == first + 1 && tokens[first].OffsetReference;
    }

    private string CompileOffsetArraySum(MappedCall call)
    {
        // Calc counts Boolean cells in authored arrays. Use the same coercion
        // as SUMPRODUCT and bind each source once before inspecting its values.
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.oa.", nested: true), InLetComposition());
        var operands = new string[call.Arguments.Count];
        for (var index = 0; index < operands.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = call.Arguments[index];
            var text = TokenText(argument);
            operands[index] = IsCompleteOffset(argument)
                ? CoerceSumProductOperand(scope.Bind("a" + Dimension(index), text)) : text;
        }
        var expression = scope.Finish(call, NativeCall(call.Name, operands));
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string PreserveOffsetArrayResult(string expression)
    {
        var (first, last) = Unwrap((0, tokens.Count));
        if (last != first + 1) { return expression; }
        var token = tokens[first];
        // Calc stores the selected logical values of an authored matrix as
        // numbers. Apply that conversion only at the result boundary.
        if (token.OffsetArrayPredicate) { expression = $"1*({expression})"; }
        else if (token.OffsetReference)
        {
            var scope = new LetScope("_xlpm.oa.", false);
            var values = scope.Bind("values", expression);
            expression = scope.Finish($"IF(ISLOGICAL({values}),{values}*1,{values})", logical: false, out _);
        }
        else { return expression; }
        if (expression.Length > MaxFormulaLength) { Limit("An OFFSET array result exceeds the XLSX 8192-character bound."); }
        CheckNesting(expression, "OFFSET array result");
        return expression;
    }

    private string BindOffsetInput(LetScope scope, LetOperand? operand, string text)
    {
        if (operand is { } generated)
        {
            foreach (var declaration in generated.Program.Declarations)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                scope.BindName(declaration.Name, declaration.Value);
            }
        }
        return scope.Bind("raw", operand?.Result ?? text);
    }

    private string DeferDefinedOffsetAnchor(string text)
    {
        var position = 0;
        var sheet = text[0] == '\'' ? Quoted(text, ref position) : null;
        var name = sheet is null ? text : text[(position + 1)..];
        definedOffsetAnchors ??= [];
        var marker = OffsetReferenceMarker(definedOffsetAnchors.Count);
        definedOffsetAnchors.Add(new(name, sheet));
        return marker;
    }

    private string DeferDefinedOffsetRange(ValidationListRange range, string expression)
    {
        definedOffsetRanges ??= [];
        var marker = OffsetReferenceMarker(~definedOffsetRanges.Count);
        definedOffsetRanges.Add(new(range, expression));
        return marker;
    }

    private static string OffsetReferenceMarker(int index)
        => OffsetReferenceStart + index.ToString(CultureInfo.InvariantCulture) + OffsetReferenceEnd;

    internal static string? ReplaceOffsetReferences(string expression, ConversionContext context, string limitMessage,
        Func<int, string?> resolve)
    {
        var marker = expression.IndexOf(OffsetReferenceStart);
        if (marker < 0) { return expression; }
        var formula = new StringBuilder(expression.Length);
        var start = 0;
        while (marker >= 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var end = expression.IndexOf(OffsetReferenceEnd, marker + 1);
            var index = int.Parse(expression.AsSpan(marker + 1, end - marker - 1), CultureInfo.InvariantCulture);
            if (resolve(index) is not { } address) { return null; }
            formula.Append(expression.AsSpan(start, marker - start)).Append(address);
            CheckLength();
            start = end + 1;
            marker = expression.IndexOf(OffsetReferenceStart, start);
        }
        formula.Append(expression.AsSpan(start));
        CheckLength();
        return formula.ToString();

        void CheckLength()
        {
            if (formula.Length > MaxFormulaLength)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, limitMessage); }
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
