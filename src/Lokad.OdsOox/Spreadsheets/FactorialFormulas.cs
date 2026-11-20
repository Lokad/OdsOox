namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsFactorial(string name) => name is "FACT" or "FACTDOUBLE";

    private string? CompileFactorial(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!ScalarArguments(call)) { return null; }

        var argument = call.Arguments[0];
        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.fact.", nested), nested);
        var prefix = scope.Prefix;
        var raw = prefix + "raw";
        var text = prefix + "txt";
        var value = prefix + "val";
        var magnitude = prefix + "arg";
        var quotient = prefix + "q";
        var floor = prefix + "floor";
        var scale = prefix + "scale";
        var whole = prefix + "whole";

        scope.Bind("raw", Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        scope.Bind("txt", $"IF(ISTEXT({raw}),TRIM({raw}),{raw})");
        scope.Bind("val", $"IF({text}=\"TRUE\",1,IF({text}=\"FALSE\",0,{text}*1))");
        // Both functions have errored by 301. Bounding the magnitude keeps the
        // rounding arithmetic finite even for the largest admissible cell values.
        scope.Bind("arg", $"MIN(301,ABS({value}))");
        scope.Bind("q", $"QUOTIENT({magnitude},1)");
        scope.Bind("floor", $"{quotient}+MIN(0,SIGN(STANDARDIZE({magnitude},{quotient},1)))");
        // Calc rounds to 15 significant decimal digits before truncating. In
        // this bounded domain, a value can only cross the next integer. Compare
        // with the exact scaled half-integer without a rounded subtraction.
        scope.Bind("scale", $"IF({floor}<1,1E15,IF({floor}<10,1E14,IF({floor}<100,1E13,1E12)))");
        scope.Bind("whole", $"{floor}+IF(SIGN(STANDARDIZE({magnitude}*{scale},({floor}+1)*{scale}-0.5,1))>=0,1,0)");
        var outside = call.Name == "FACT" ? $"SIGN({value})<0,{whole}>170" : $"AND(SIGN({value})<0,{whole}>0),{whole}>300";
        var expression = scope.Finish(call, $"IF(OR({outside}),#VALUE!,{call.Name}({whole}))");
        CheckNesting(expression, call.Name);
        return expression;
    }
}
