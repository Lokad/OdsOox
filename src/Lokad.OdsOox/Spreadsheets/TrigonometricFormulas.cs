namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsMappedTrigonometricFunction(string name)
        => name is "ACOT" or "DEGREES" or "RADIANS" or "SINH" or "COSH" or "TANH" or "ASINH" or "ACOSH" or "ATANH" or "ACOTH"
            || UsesHyperbolicBindings(name);

    private static bool UsesHyperbolicBindings(string name) => name is "COTH" or "SECH" or "CSCH";

    private bool InMappedTrigonometricArgument()
        => mappedFunctions != 0 && frames.Any(static frame => frame.Mapped is { } call && IsMappedTrigonometricFunction(call.Name));

    private string? CompileTrigonometric(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!ScalarArguments(call)) { return null; }
        var argument = call.Arguments[0];
        var text = Argument(argument);
        var reciprocal = UsesHyperbolicBindings(call.Name);
        var nested = InLetComposition();
        var operand = reciprocal || nested ? GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument) : null;
        if (!reciprocal)
        {
            var name = call.Name is "ACOT" or "ACOTH" ? "_xlfn." + call.Name : call.Name;
            if (operand is { } value)
            {
                // Carry the generated bindings through a scalar native function.
                call.GeneratedLet = new(value.Program.Declarations, $"{name}({value.Result})");
            }
            return $"{name}({text})";
        }

        // The native reciprocal functions cap the input magnitude.
        var prefix = "_xlpm." + call.Name.ToLowerInvariant() + ".";
        var scope = new LetScope(CalendarPrefix(call, prefix, nested), nested);
        scope.Bind("x", Numeric(text), operand is { } generated
            ? new LetOperand(new(generated.Program.Declarations, Numeric(generated.Result)), false) : null);
        var x = scope.Prefix + "x";
        var result = call.Name switch
        {
            "COTH" => $"IF({x}=0,#NUM!,1/TANH({x}))",
            "SECH" => $"IF(ISERROR({x}),{x},IFERROR(1/COSH({x}),0))",
            _ => Cosecant()
        };
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        string Cosecant()
        {
            var denominator = scope.Prefix + "s";
            scope.Bind("s", $"SINH({x})");
            // A finite argument can overflow SINH at large magnitudes. Keep
            // division overflow at tiny magnitudes and errors in the input.
            return $"IF(ISERROR({x}),{x},IF({x}=0,#NUM!,IF(ISERROR({denominator}),SIGN({x})*0,1/{denominator})))";
        }

        static string Numeric(string expression) => $"({expression})*1";
    }
}
