namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record MathClassifierOperand(MappedCall Call, LetScope Scope, string Result);

    private static bool IsElementaryMath(string name) => name is "SQRT" or "LN" or "LOG10" or "LOG" or "ASIN" or "ACOS" or "EXP";

    private string CompileElementaryMath(MappedCall call, ReadOnlySpan<char> remaining)
    {
        var hasBase = call.Name == "LOG" && call.Arguments.Count == 2;
        if (!hasBase) { RequireArguments(call, 1); }
        var consumerIndex = -1;
        var consumer = InArrayCalculation() ? null : CompleteArgumentFrame(call.Opening, remaining, out consumerIndex);
        var classifiesResult = consumer is { Separators: 0, Mapped.Name: "ERROR.TYPE" };
        if (hasBase && classifiesResult && call.Arguments.All(static argument => argument.Start == argument.End))
        { return "0"; }
        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.math.", nested), nested);
        var (raw, value) = BindOperand(0, "n");
        var (rawBase, basis) = hasBase ? BindOperand(1, "b") : (null, "0");
        if (call.Name is ("SQRT" or "LN" or "LOG10" or "LOG")
            && consumer is { } frame
            && InspectsReferenceOperandError(out var nestedErrorType) && nestedErrorType)
        {
            if (frame is { Separators: 0, Mapped: { Name: "IFNA" } wrapper })
            { wrapper.ClassifyingMathPrimary = new(call, scope, Result(classify: true)); }
            else if (tokens[frame.Opening].Text is "IF(" && frame.Separators is 1 or 2
                || tokens[frame.Opening].Text is ("IFERROR(" or "IFNA(") && frame.Separators == 1
                || frame.QualifiedMathChooseSelector && frame.Separators > 0
                || frame is { Mapped.Name: Ifs, Separators: 1 or 3 }
                || frame is { Mapped.Name: Switch, Separators: >= 2 } && frame.Separators % 2 == 0)
            {
                if (call.Arguments.All(argument => argument.Start == argument.End || IsQualifiedClassifierScalar(argument)))
                {
                    // Store the alternative on the native frame until its complete classifier argument is known.
                    var branches = frame.ClassifyingMathBranches ?? [];
                    branches.Add(new(call, scope, Result(classify: true)));
                    frames[consumerIndex] = frames[consumerIndex] with { ClassifyingMathBranches = branches };
                }
            }
        }
        var expression = scope.Finish(call, Result(classifiesResult));
        CheckNesting(expression, call.Name);
        return expression;

        string Result(bool classify)
        {
            // A non-error value passes through IFNA and has no ERROR.TYPE class,
            // matching Calc's domain error without changing an operand's own error.
            var domainError = classify ? "0" : "#VALUE!";
            return call.Name switch
            {
                "SQRT" => $"IF({value}<0,{domainError},SQRT({value}))",
                "LN" or "LOG10" => $"IF({value}<=0,{domainError},{call.Name}({value}))",
                "LOG" => Logarithm(classify, domainError),
                _ => $"{call.Name}({value})"
            };
        }

        string Logarithm(bool classify, string domainError)
        {
            if (!hasBase) { return $"IF({value}<=0,{domainError},LN({value})/LN(10))"; }
            if (classify && raw is null && rawBase is null) { return domainError; }
            if (raw is not null && IsLiteralOperandError(call.Arguments[0]))
            {
                // A classifier sees the first authored error before evaluating the base.
                if (classify || rawBase is null) { return raw; }
                // A computed error takes precedence over a literal. References and other
                // literals still supply the shape of the result.
                var computedBase = IsLiteralOperandError(call.Arguments[1]) ? "FALSE()" : $"NOT(ISREF({rawBase}))";
                return $"IF(ISERROR({rawBase})*{computedBase},{rawBase},{raw})";
            }
            // A present empty argument is zero. Calc treats a base exactly equal to one
            // as invalid. STANDARDIZE keeps an adjacent representable base distinct.
            var invalid = $"({value}<=0)+({basis}<=0)+(SIGN(STANDARDIZE({basis},1,1))=0)";
            // A scalar error must fill the array positions of the other operand.
            var logarithm = $"IF(ISERROR({value})+ISERROR({basis}),IF(ISERROR({basis}),{basis},{value}),IF({invalid},{domainError},LN({value})/LN({basis})))";
            return raw is null ? logarithm : PreserveEagerOperandError(call.Arguments[0], raw, logarithm, basis);
        }

        (string? Raw, string Number) BindOperand(int index, string stem)
        {
            var argument = call.Arguments[index];
            if (argument.Start == argument.End) { return (null, "0"); }
            var operand = BindCalcScalarOperand(scope, stem, argument);
            return (operand, BindCalcNumberWithBlankCells(scope, stem, operand));
        }
    }

    private bool ProjectClassifyingMathBranches(Frame frame, List<MathClassifierOperand> operands, ReadOnlySpan<char> remaining)
    {
        if (!IsCompleteErrorClassifierArgument(frame.Opening, remaining)) { return false; }
        var function = tokens[frame.Opening].Text;
        var first = frame.Mapped?.Arguments[0] ?? (Start: frame.Opening + 1, End: frame.IfConditionEnd);
        if (function == "IF(" && (first.Start >= first.End || !IsScalarTest(first))
            || function == "IFNA(" && !IsQualifiedClassifierScalar(first)
            || frame.Mapped is { Name: Ifs } ifs && !IsQualifiedMathIfs(ifs, operands)
            || frame.Mapped is { Name: Switch } choice && !IsQualifiedMathSwitch(choice))
        { return false; }

        // Keep the native branch and handler. The handler's primary argument must
        // still raise its original errors so it can select the fallback.
        foreach (var operand in operands)
        {
            var expression = operand.Scope.Finish(operand.Call, operand.Result);
            var start = operand.Call.Opening;
            characters = checked(characters - tokens[start].Text.Length + expression.Length);
            tokens[start] = tokens[start] with { Text = expression, GeneratedLet = operand.Call.GeneratedLet };
        }
        CheckLength();
        return true;
    }

    private bool IsQualifiedMathIfs(MappedCall call, List<MathClassifierOperand> operands)
    {
        return IsLiveAuthoredCell(call.Arguments[0]) && QualifiedResult(call.Arguments[1])
            && (call.Arguments.Count == 2 || call.Arguments.Count == 4
                && Argument(call.Arguments[2]) == "TRUE()" && QualifiedResult(call.Arguments[3]));

        bool QualifiedResult((int Start, int End) argument)
        {
            if (IsQualifiedClassifierConstant(argument)) { return true; }
            var (start, end) = Unwrap(argument);
            return end == start + 1 && operands.Exists(operand => operand.Call.Opening == start);
        }
    }

    private bool IsQualifiedMathSwitch(MappedCall call)
    {
        if (!IsQualifiedClassifierScalar(call.Arguments[0])) { return false; }
        // Paired numeric keys preserve the tested selector and match behavior.
        for (var key = 1; key + 1 < call.Arguments.Count; key += 2)
        {
            if (!TrySignedNumericLiteral(call.Arguments[key], out _)) { return false; }
        }
        return true;
    }

    private string? CompileTypedMathSwitch(MappedCall call)
    {
        var arguments = call.Arguments.Select(Argument).ToArray();
        var cell = arguments[0];
        arguments[0] = $"IF(ISBLANK({cell}),\"\",IF(ISLOGICAL({cell}),--{cell},{cell}))";
        // Calc compares a text selector with the locale's rendering of each numeric key.
        // Keep native SWITCH for first-match order and lazy result selection.
        for (var key = 1; key + 1 < arguments.Length; key += 2)
        {
            var number = arguments[key];
            arguments[key] = $"IF(ISTEXT({cell}),({number})&\"\",{number})";
        }
        var formula = FutureCall("SWITCH", arguments);
        return call.PrefixLength + formula.Length <= MaxFormulaLength && FitsNesting(formula) ? formula : null;
    }

    private string? CompileClassifyingMathIfNa(MappedCall call, MathClassifierOperand primary, (int Start, int End) fallback)
    {
        if (!ScalarArguments(call)) { return null; }
        var result = primary.Scope.Finish(primary.Call, primary.Result);
        return NativeCall("_xlfn.IFNA", [result, Argument(fallback)]);
    }
}
