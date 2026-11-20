namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsElementaryMath(string name) => name is "SQRT" or "LN" or "LOG10" or "LOG" or "ASIN" or "ACOS" or "EXP";

    private string CompileElementaryMath(MappedCall call)
    {
        var hasBase = call.Name == "LOG" && call.Arguments.Count == 2;
        if (!hasBase) { RequireArguments(call, 1); }
        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.math.", nested), nested);
        var (raw, value) = BindOperand(0, "n");
        var result = call.Name switch
        {
            "SQRT" => $"IF({value}<0,#VALUE!,SQRT({value}))",
            "LN" or "LOG10" => $"IF({value}<=0,#VALUE!,{call.Name}({value}))",
            "LOG" => Logarithm(),
            _ => $"{call.Name}({value})"
        };
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        string Logarithm()
        {
            if (!hasBase) { return $"IF({value}<=0,#VALUE!,LN({value})/LN(10))"; }
            var (_, basis) = BindOperand(1, "b");
            // A present empty argument is zero. Calc treats a base exactly equal to one
            // as invalid. STANDARDIZE keeps an adjacent representable base distinct.
            var invalid = $"({value}<=0)+({basis}<=0)+(SIGN(STANDARDIZE({basis},1,1))=0)";
            // A scalar error must fill the array positions of the other operand.
            var logarithm = $"IF(ISERROR({value})+ISERROR({basis}),IF(ISERROR({basis}),{basis},{value}),IF({invalid},#VALUE!,LN({value})/LN({basis})))";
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
