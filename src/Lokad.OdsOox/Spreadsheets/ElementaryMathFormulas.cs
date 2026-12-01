namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record MathClassifierOperand(MappedCall Call, LetScope Scope, string Result);

    private static bool IsElementaryMath(string name) => name is "SQRT" or "LN" or "LOG10" or "LOG" or "ASIN" or "ACOS" or "EXP";

    private string CompileElementaryMath(MappedCall call, ReadOnlySpan<char> remaining)
    {
        var hasBase = call.Name == "LOG" && call.Arguments.Count == 2;
        if (!hasBase) { RequireArguments(call, 1); }
        var consumer = InArrayCalculation() ? null : CompleteArgumentFrame(call.Opening, remaining);
        var classifiesResult = consumer is { Separators: 0, Mapped.Name: "ERROR.TYPE" };
        if (hasBase && classifiesResult && call.Arguments.All(static argument => argument.Start == argument.End))
        { return "0"; }
        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.math.", nested), nested);
        var (raw, value) = BindOperand(0, "n");
        var (rawBase, basis) = hasBase ? BindOperand(1, "b") : (null, "0");
        if (call.Name is ("SQRT" or "LN" or "LOG10" or "LOG")
            && consumer is { Separators: 0, Mapped: { Name: "IFNA" } wrapper }
            && InspectsReferenceOperandError(out var nestedErrorType) && nestedErrorType)
        {
            // The fallback and outer argument boundary are only known when IFNA closes.
            wrapper.ClassifyingMathPrimary = new(call, scope, Result(classify: true));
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

    private string? CompileClassifyingMathIfNa(MappedCall call, MathClassifierOperand primary, (int Start, int End) fallback)
    {
        if (!ScalarArguments(call)) { return null; }
        var result = primary.Scope.Finish(primary.Call, primary.Result);
        return NativeCall("_xlfn.IFNA", [result, Argument(fallback)]);
    }
}
