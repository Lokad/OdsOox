namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record FindOperand(string? Reference, string Raw, string Text);
    private sealed record FindOperands(FindOperand Needle, FindOperand Subject);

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

    private string CompileFind(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 3 || arguments.Take(2).Any(argument => argument.Start == argument.End)) { Invalid(); }
        var pointwise = InArrayCalculation() && arguments.Any(HasCalcArrayArgument);
        if (arguments.Any(HasThreeDimensionalMatrixOperand) || !pointwise && arguments.Any(HasCalcArrayArgument))
        { return CompileComposedNative(call, call.Name, TokenText((call.Opening, tokens.Count)) + ")"); }

        var start = arguments.Count == 2 ? 1 : arguments[2].Start == arguments[2].End ? 0
            : TrySortLiteral(arguments[2], out var literal) ? Math.Truncate(literal) : (double?)null;
        if (start == 1 && FormulaStringLiteral(arguments[0]) is { Length: > 0 } && FormulaStringLiteral(arguments[1]) is not null)
        { return NativeCall(call.Name, [Argument(arguments[0]), Argument(arguments[1])]); }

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
            position = BindNonnegativeFloor(scope, "s.", bounded, pointwise);
            startError = converted;
        }

        var length = scope.Bind("size", $"LEN({text})");
        // Slice on character positions before calling FIND. Calc's explicit
        // native start uses a UTF-16 offset even though it returns a position.
        var search = position == "1" ? $"FIND({needle},{text})"
            : $"(FIND({needle},MID({text},{position},{length}))+{position}-1)";
        var result = Propagate(rawNeedle, $"IF({needle}=\"\",#VALUE!,{search})");
        result = $"IF(({position}<1)+({position}>{length}),#VALUE!,{result})";
        result = Propagate(rawText, result);
        if (startError is not null) { result = Propagate(startError, result); }
        if (IsLiteralOperandError(arguments[1])) { result = Propagate(rawText, result); }
        else if (GeneratedLetOperand(arguments[1])?.Program.LiteralErrorResult is { } literalTextError)
        { result = $"IF(IFERROR({literalTextError},FALSE()),{rawText},{result})"; }

        // Eager expression errors precede Calc's coercion of stack operands.
        if (rawStart is not null) { result = PreserveExpressionError(arguments[2], rawStart, result); }
        result = PreserveExpressionError(arguments[1], rawText, result);
        result = PreserveExpressionError(arguments[0], rawNeedle, result);
        var expression = scope.Finish(call, result);
        if (!pointwise && call.GeneratedLet is { } plan)
        { call.GeneratedLet = plan with { FindInputs = new(boundNeedle, boundText) }; }
        CheckNesting(expression, call.Name);
        return expression;

        static string Propagate(string value, string otherwise) => $"IF(ISERROR({value}),{value},{otherwise})";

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
}
