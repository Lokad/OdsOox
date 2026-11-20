namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsStepComparison(string name) => name is "DELTA" or "GESTEP";

    private string? CompileStepComparison(MappedCall call)
    {
        if (call.Arguments.Count is < 1 or > 2 || call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.sd.", nested), nested);
        var value = BindCalcScalarNumber(scope, "x", call.Arguments[0], emptyTextIsZero: false);
        var step = call.Arguments.Count == 2 && call.Arguments[1].Start != call.Arguments[1].End
            ? BindCalcScalarNumber(scope, "y", call.Arguments[1], emptyTextIsZero: true)
            : "0";

        // These native functions compare the numeric operands directly, including very close values.
        var expression = scope.Finish(call, $"{call.Name}({value},{step})");
        CheckNesting(expression, call.Name);
        return expression;
    }
}
