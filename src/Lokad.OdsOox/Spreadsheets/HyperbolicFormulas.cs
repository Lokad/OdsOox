namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsHyperbolicFunction(string name)
        => name is "SINH" or "COSH" or "TANH" or "ASINH" or "ACOSH" or "ATANH" or "COTH";

    private bool InHyperbolicArgument()
        => mappedFunctions != 0 && frames.Any(static frame => frame.Mapped is { } call && IsHyperbolicFunction(call.Name));

    private string? CompileHyperbolic(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!ScalarArguments(call)) { return null; }
        var argument = call.Arguments[0];
        var text = Argument(argument);
        var coth = call.Name == "COTH";
        var nested = InLetComposition();
        var operand = coth || nested ? GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument) : null;
        if (!coth)
        {
            if (operand is { } value)
            {
                // Carry the generated bindings through a scalar native function.
                call.GeneratedLet = new(value.Program.Declarations, $"{call.Name}({value.Result})");
            }
            return $"{call.Name}({text})";
        }

        // Excel's COTH caps the input magnitude. Reciprocal TANH preserves
        // the source result at large magnitudes and uses a numeric error at zero.
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.coth.", nested), nested);
        scope.Bind("x", Numeric(text), operand is { } generated
            ? new LetOperand(new(generated.Program.Declarations, Numeric(generated.Result)), false) : null);
        var x = scope.Prefix + "x";
        var expression = scope.Finish(call, $"IF({x}=0,#NUM!,1/TANH({x}))");
        CheckNesting(expression, call.Name);
        return expression;

        static string Numeric(string expression) => $"({expression})*1";
    }
}
