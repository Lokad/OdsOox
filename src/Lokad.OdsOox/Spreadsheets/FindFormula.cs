namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string SupplementaryCharacterWidth = "LEN(_xlfn.UNICHAR(128512))";
    private sealed record FindOperand(string? Reference, string Raw, string Text);
    private sealed record FindOperands(FindOperand Needle, FindOperand Subject, string? FallbackPosition);

    private bool InFindOperand() => frames.Exists(static frame => frame.Mapped?.Name == "FIND");

    private string CompileTrackedScalarChoice(MappedCall call)
    {
        var original = TokenText((call.Opening, tokens.Count)) + ")";
        var arguments = call.Arguments;
        if (arguments.Count < 2 || arguments.Any(argument => argument.Start == argument.End || HasCalcArrayArgument(argument)))
        { return original; }

        var prefix = CalendarPrefix(call, "_xlpm.fc.", nested: true);
        List<LetDeclaration> declarations = [];
        var selector = BindValue(arguments[0], declarations);
        string ordinal;
        if (InTextPictureValueOperand())
        {
            var counter = 0;
            var scope = new LetScope(prefix, nested: true, () => prefix + XlsxWriter.ColumnName(++counter));
            ordinal = BindCalcChoiceIndex(scope, selector, coerceLogicalText: true);
            scope.Finish(ordinal, logical: false, out var indexProgram);
            declarations.AddRange((indexProgram ?? throw new InvalidOperationException("Missing scalar selector bindings.")).Declarations);
        }
        else
        {
            ordinal = prefix + "index";
            declarations.Add(new(ordinal, $"TRUNC({selector})"));
        }
        var values = new string[arguments.Count - 1];
        var references = new string[values.Length];
        var literalErrors = new string[values.Length];
        for (var index = 0; index < values.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = arguments[index + 1];
            var operand = GeneratedLetOperand(argument);
            if (operand is { } choice)
            { AppendGuardedBindings(declarations, choice.Program, $"IFERROR({ordinal}={Dimension(index + 1)},FALSE())"); }
            values[index] = operand?.Result ?? Argument(argument);
            references[index] = operand?.Program.ReferenceResult ?? ReferenceSelectionTest(argument, includeAreas: true);
            literalErrors[index] = operand?.Program.LiteralErrorResult ?? (IsLiteralOperandError(argument) ? "TRUE()" : "FALSE()");
        }

        if (declarations.Count <= MaxLetBindings)
        {
            call.GeneratedLet = new(declarations, Choose(values))
            { ReferenceResult = Choose(references), LiteralErrorResult = Choose(literalErrors) };
        }
        return original;

        string Choose(string[] branches) => $"CHOOSE({ordinal},{string.Join(',', branches)})";
    }

    private string CompileFind(MappedCall call, bool atEnd)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 3 || arguments.Take(2).Any(argument => argument.Start == argument.End)) { Invalid(); }
        var pointwise = InArrayCalculation() && arguments.Any(HasCalcArrayArgument);
        if (arguments.Any(HasThreeDimensionalMatrixOperand) || !pointwise && arguments.Any(HasCalcArrayArgument))
        { return CompileComposedNative(call, call.Name, TokenText((call.Opening, tokens.Count)) + ")"); }

        var start = arguments.Count == 2 ? 1 : arguments[2].Start == arguments[2].End ? 0
            : TrySortLiteral(arguments[2], out var literal) ? Math.Truncate(literal) : (double?)null;
        var scalarWorksheet = !namedDefinition && !validationRange && !validationScalar && !InArrayCalculation();
        var direct = scalarWorksheet && atEnd && call.Opening == 0 && frames.Count == 1;
        var literalNeedle = FormulaStringLiteral(arguments[0]);
        var literalText = FormulaStringLiteral(arguments[1]);
        var supplementaryText = literalText is not null && literalText.Any(char.IsSurrogate);
        if (start == 1 && literalNeedle is { Length: > 0 } && literalText is not null)
        {
            var subject = Argument(arguments[1]);
            var native = NativeCall(call.Name, [Argument(arguments[0]), subject]);
            // A literal match at the beginning is position 1 in both width modes.
            if (!direct || !supplementaryText || literalText.StartsWith(literalNeedle, StringComparison.Ordinal))
            { return native; }
            var mapped = $"IF({NativeBaseSupportsWideValues},{native},{FindWithDefaultStart(subject, native)})";
            return FitsCharacterPositionMapping(mapped, call) ? mapped : native;
        }

        var scope = new LetScope(VariableBalanceBindingPrefix, true, NextCompactDistributionBinding);
        var inner = start is null ? GeneratedLetOperand(arguments[2]) : null;
        var needleReference = SingleCellReference(arguments[0]);
        var textReference = SingleCellReference(arguments[1]);
        var previousNeedle = pointwise ? null : InheritedOperand(needleReference);
        var previousText = pointwise ? null : InheritedOperand(textReference);
        var boundNeedle = previousNeedle ?? BindText(0, "n.", needleReference);
        var boundText = previousText ?? (needleReference is not null && needleReference == textReference
            ? boundNeedle : BindText(1, "t.", textReference));
        var (rawNeedle, needle) = (boundNeedle.Raw, boundNeedle.Text);
        var (rawText, text) = (boundText.Raw, boundText.Text);

        string? rawStart = null;
        string position;
        string? startError = null;
        if (start is { } constant) { position = constant is >= 1 and <= 32767 ? Dimension((int)constant) : "0"; }
        else
        {
            if ((previousNeedle is not null || previousText is not null) && inner is { } shared)
            {
                // An enclosing FIND can reuse the same worksheet inputs from
                // the FIND that computes its start.
                foreach (var declaration in shared.Program.Declarations) { scope.BindName(declaration.Name, declaration.Value); }
                rawStart = scope.Bind("startValue", shared.Result);
            }
            else { rawStart = BindCalcScalarOperand(scope, "s.", arguments[2]); }
            var converted = scope.Bind("start", BindCalcScalarCoercion(scope, "s.", rawStart));
            var bounded = scope.Bind("bounded", $"IFERROR(IF(({converted}<0)+({converted}>=32768),0,{converted}),0)");
            position = BindExactFloor(scope, "s.", bounded, pointwise);
            startError = converted;
        }

        var length = scope.Bind("size", $"LEN({text})");
        var legacySearch = position == "1" ? $"FIND({needle},{text})"
            : $"(FIND({needle},MID({text},{position},{length}))+{position}-1)";
        var useCharacterPositions = direct && position != "0"
            && (needleReference is not null || literalNeedle is { Length: > 0 })
            && (textReference is not null || supplementaryText)
            && (start is not null || SingleCellReference(arguments[2]) is not null);
        var findFallback = scalarWorksheet && call.Opening == 1 && frames.Count == 2
            && frames[^1] is { Opening: 0, Separators: 0 } && tokens[0].Text == "IFERROR("
            && needleReference is not null && textReference is not null
            && DirectCell(arguments[0]) && DirectCell(arguments[1])
            && (arguments.Count == 2 || start is null
                && DirectCell(arguments[2]) && SingleCellReference(arguments[2]) is not null);
        string? utf16Expression = null;
        string? fallbackPosition = null;
        if (useCharacterPositions || findFallback)
        {
            var defaultStart = position == "1";
            var exceedsLength = defaultStart ? $"({position}>{length})" : ExceedsUtf16Length();
            // Keep the bound native call in a separate Calc branch so its
            // LET importer resolves the operands before the Excel selectors.
            var native = WithOperandErrors(defaultStart ? legacySearch : $"FIND({needle},{text},{position})", exceedsLength);
            var excel = WithOperandErrors(defaultStart ? FindWithDefaultStart(text, legacySearch)
                : FindWithUtf16Start(needle, text, position, length, deferred: findFallback), exceedsLength);
            var result = $"IF({NativeBaseSupportsWideValues},{native},{excel})";
            if (findFallback) { fallbackPosition = result; }
            else { utf16Expression = scope.Finish(call, result); }
        }
        var expression = utf16Expression is not null && (position == "1" ? FitsCharacterPositionMapping(utf16Expression, call)
                : utf16Expression.Length + call.PrefixLength <= MaxFormulaLength)
            ? utf16Expression : scope.Finish(call, WithOperandErrors(legacySearch, $"({position}>{length})"));
        if (!pointwise && call.GeneratedLet is { } plan)
        { call.GeneratedLet = plan with { FindInputs = new(boundNeedle, boundText, fallbackPosition) }; }
        CheckNesting(expression, call.Name);
        return expression;

        static string Propagate(string value, string otherwise) => $"IF(ISERROR({value}),{value},{otherwise})";

        string ExceedsUtf16Length()
        {
            if (needleReference is null) { return "FALSE()"; }
            // A needle reference error loses to an invalid start. Only an
            // error with a start past LEN needs the exact UTF-16 length.
            var extra = SupplementaryPairCount(text, length);
            var utf16Length = $"IF(({length}>0)*({SupplementaryCharacterWidth}=1),{length}+{extra},{length})";
            return $"IF(ISERROR({rawNeedle})*({position}>{length}),{position}>{utf16Length},FALSE())";
        }

        string WithOperandErrors(string search, string exceedsLength)
        {
            var result = Propagate(rawNeedle, $"IF({needle}=\"\",#VALUE!,{search})");
            result = $"IF(({position}<1)+{exceedsLength},#VALUE!,{result})";
            result = Propagate(rawText, result);
            if (startError is not null) { result = Propagate(startError, result); }
            if (IsLiteralOperandError(arguments[1])) { result = Propagate(rawText, result); }
            else if (GeneratedLetOperand(arguments[1])?.Program.LiteralErrorResult is { } literalTextError)
            { result = $"IF(IFERROR({literalTextError},FALSE()),{rawText},{result})"; }

            // Eager expression errors precede Calc's coercion of stack operands.
            if (rawStart is not null) { result = PreserveExpressionError(arguments[2], rawStart, result); }
            result = PreserveExpressionError(arguments[1], rawText, result);
            result = PreserveExpressionError(arguments[0], rawNeedle, result);
            return result;
        }

        FindOperand BindText(int index, string stem, string? reference)
        {
            var argument = arguments[index];
            var raw = BindCalcScalarOperand(scope, stem, argument);
            return new(reference, raw, DelimiterOperandIsText(argument) ? raw : BindCalcText(scope, stem, raw, pointwise));
        }

        FindOperand? InheritedOperand(string? reference)
        {
            if (reference is null || inner?.Program.FindInputs is not { } inputs) { return null; }
            return inputs.Needle.Reference == reference ? inputs.Needle : inputs.Subject.Reference == reference ? inputs.Subject : null;
        }

        string? SingleCellReference((int Start, int End) argument)
        {
            var (first, last) = Unwrap(argument);
            return last == first + 1 && (tokens[first].ScalarCell || tokens[first].Area is { } area && IsSingleCell(area))
                ? Argument(argument) : null;
        }

        bool DirectCell((int Start, int End) argument) => argument.End == argument.Start + 1
            && tokens[argument.Start] is { AuthoredReference: true, DefinedName: false, ContainsAbsentWorksheet: false } token
            && !token.Text.Contains(':');

        string PreserveExpressionError((int Start, int End) argument, string raw, string otherwise)
        {
            var (first, last) = Unwrap(argument);
            if (last == first + 1 && (tokens[first].ScalarCell || tokens[first].Area is not null)
                || FormulaStringLiteral(argument) is not null || TrySortLiteral(argument, out _)) { return otherwise; }
            var program = GeneratedLetOperand(argument)?.Program;
            var reference = program?.ReferenceResult;
            var literalError = program?.LiteralErrorResult;
            if (reference is null && literalError is null)
            {
                return !pointwise ? PreserveEagerOperandError(argument, raw, otherwise, null)
                    : IsLiteralOperandError(argument) ? otherwise : $"IF(ISERROR({raw})*NOT(ISREF({raw})),{raw},{otherwise})";
            }
            var selection = reference is null ? literalError : literalError is null ? reference : $"OR({reference},{literalError})";
            return $"IF(IF(ISERROR({raw}),NOT(IFERROR({selection},FALSE())),FALSE()),{raw},{otherwise})";
        }
    }

    private string? TryCompileTextPositionFallback(Frame frame, ReadOnlySpan<char> remaining,
        (string Native, string Position)? search)
    {
        // The entire first argument must be the one completed FIND or SEARCH token.
        if (frame is not { Opening: 0, Separators: 1, Start: 3 } || tokens[0].Text != "IFERROR("
            || !remaining.Trim(" \t\r\n").IsEmpty
            || !TrySignedNumericLiteral((frame.Start, tokens.Count), out _))
        { return null; }
        string primary;
        if (search is { } position && ReferenceEquals(tokens[1].Text, position.Native))
        { primary = position.Position; }
        else if (tokens[1].GeneratedLet is { FindInputs.FallbackPosition: { } result } program
            && program.Declarations.Count <= MaxLetBindings)
        { primary = RenderProgram(program with { Result = result }); }
        else { return null; }
        var fallback = Argument((frame.Start, tokens.Count));
        var expression = $"IFERROR({primary},{fallback})";
        return expression.Length <= MaxFormulaLength && FitsNesting(expression) ? expression : null;
    }

    private bool FitsCharacterPositionMapping(string expression, MappedCall call)
        => expression.Length + call.PrefixLength <= MaxFormulaLength && FitsNesting(expression);

    private static string FindWithDefaultStart(string text, string native)
    {
        var legacy = FindLegacyPosition(new LetScope("_xlpm.findDefault.", nested: true), text, native);
        return DispatchUtf16Search(native, legacy, native);
    }

    private static string FindLegacyPosition(LetScope scope, string text, string native)
    {
        var found = scope.Bind("found", native);
        var pairedPrefix = SupplementaryPairCount(text, $"{found}-1");
        return scope.Finish($"IF({found}=1,1,{found}-{pairedPrefix})", logical: false, out _);
    }

    private string FindWithUtf16Start(string needle, string text, string position, string length, bool deferred)
    {
        // The outer IFERROR can still reject the conditional position carrier.
        // Leave the enclosing formula's binding sequence alone in that case.
        var next = variableBalanceBindings;
        string NextBinding() => CompactDistributionBinding(next++);
        var utf16 = new LetScope(VariableBalanceBindingPrefix, nested: true, NextBinding);
        var native = $"FIND({needle},{text},{position})";
        var legacy = FindLegacyPosition(utf16, text, native);

        // Excel v2 starts at a character boundary. Count the character starts
        // strictly before the requested UTF-16 offset.
        var forward = new LetScope(VariableBalanceBindingPrefix, nested: true, NextBinding);
        var (_, starts) = BindUtf16CharacterStarts(forward, text, length, "width", "end",
            NextBinding(), NextBinding(), NextBinding());
        var start = forward.Finish($"FIND({needle},{text},1+SUMPRODUCT(--({starts}<{position})))", logical: false, out _);
        var versionTwo = $"IF({position}=1,FIND({needle},{text}),{start})";
        if (!deferred) { variableBalanceBindings = next; }
        return $"IF({length}=0,#VALUE!,{DispatchUtf16Search(native, legacy, versionTwo)})";
    }

    private static string DispatchUtf16Search(string native, string versionOne, string versionTwo)
    {
        // Keep both probes inside the dispatch. Moving the width detector
        // around the v2 LET caused Calc to corrupt the dormant MAP and LAMBDA
        // call names when saving XLSX.
        var versionTwoOrCalc = $"IF({NativeBaseSupportsWideValues},{native},{versionTwo})";
        var usesVersionOne = $"IF({NativeBaseSupportsWideValues},FALSE(),{SupplementaryCharacterWidth}=2)";
        return $"IF({usesVersionOne},{versionOne},{versionTwoOrCalc})";
    }

    private static (string Width, string Starts) BindUtf16CharacterStarts(LetScope scope, string text, string length,
        string widthName, string endName, string index, string previous, string unit)
    {
        var scalars = FutureCall("UNICODE", [$"MID({text},{index},1)"]);
        var width = scope.Bind(widthName, FutureCall("MAP", [FutureCall("SEQUENCE", [length]),
            FutureCall("LAMBDA", [index, $"IF(IFERROR({scalars},0)>65535,2,1)"])]));
        var end = scope.Bind(endName, FutureCall("SCAN", ["0", width, FutureCall("LAMBDA", [previous, unit, $"{previous}+{unit}"])]));
        return (width, $"{end}-{width}+1");
    }

    private static string SupplementaryPairCount(string text, string length)
    {
        var places = FutureCall("SEQUENCE", [length]);
        var points = FutureCall("UNICODE", [$"MID({text},{places},2)"]);
        return $"SUMPRODUCT(--(IFERROR({points},0)>65535))";
    }
}
