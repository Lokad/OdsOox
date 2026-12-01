namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsElementaryMath(string name) => name is "SQRT" or "LN" or "LOG10" or "LOG" or "ASIN" or "ACOS" or "EXP";

    private string CompileElementaryMath(MappedCall call, ReadOnlySpan<char> remaining)
    {
        var hasBase = call.Name == "LOG" && call.Arguments.Count == 2;
        if (!hasBase) { RequireArguments(call, 1); }
        var classifiesResult = !InArrayCalculation()
            && CompleteArgumentFrame(call.Opening, remaining) is { Separators: 0, Mapped.Name: "ERROR.TYPE" };
        // Calc's domain error has no ERROR.TYPE class. A non-error value
        // makes the complete classifier return #N/A while operand errors propagate.
        var domainError = classifiesResult ? "0" : "#VALUE!";
        if (hasBase && classifiesResult && call.Arguments.All(static argument => argument.Start == argument.End))
        { return domainError; }
        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.math.", nested), nested);
        var (raw, value) = BindOperand(0, "n");
        var result = call.Name switch
        {
            "SQRT" => $"IF({value}<0,{domainError},SQRT({value}))",
            "LN" or "LOG10" => $"IF({value}<=0,{domainError},{call.Name}({value}))",
            "LOG" => Logarithm(),
            _ => $"{call.Name}({value})"
        };
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        string Logarithm()
        {
            if (!hasBase) { return $"IF({value}<=0,{domainError},LN({value})/LN(10))"; }
            var (rawBase, basis) = BindOperand(1, "b");
            if (raw is not null && IsLiteralOperandError(call.Arguments[0]))
            {
                // A direct classifier sees the first authored error before evaluating the base.
                if (classifiesResult || rawBase is null) { return raw; }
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
}
