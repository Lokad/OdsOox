namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileMatrixUnit(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        if (!IsScalarTest(argument))
        { return UnsupportedReference("MUNIT requires a dimension with a qualified scalar shape."); }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.mu.", nested), nested);
        var input = BindCalcScalarOperand(scope, "d", argument);
        var dimension = scope.Bind("dimension", BindCalcScalarCoercion(scope, "d", input));
        const string unsigned32Limit = "4294967296";
        var whole = BindApproximateNonnegativeFloor(scope, "size", dimension, unsigned32Limit);
        var result = $"_xlfn.MUNIT(IF(({dimension}<0)+({whole}>={unsigned32Limit}),#VALUE!,{whole}))";
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }
}
