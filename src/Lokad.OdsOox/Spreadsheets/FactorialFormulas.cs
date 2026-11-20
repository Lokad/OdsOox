namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsFactorial(string name) => name is "FACT" or "FACTDOUBLE";

    private string? CompileFactorial(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!ScalarArguments(call)) { return null; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.fact.", nested), nested);
        var prefix = scope.Prefix;
        var value = BindCalcScalarNumber(scope, "", call.Arguments[0], emptyTextIsZero: false);
        var magnitude = prefix + "arg";
        var scale = prefix + "scale";
        var whole = prefix + "whole";

        // Both functions have errored by 301. Bounding the magnitude keeps the
        // rounding arithmetic finite even for the largest admissible cell values.
        scope.Bind("arg", $"MIN(301,ABS({value}))");
        var floor = BindNonnegativeFloor(scope, "", magnitude);
        // Calc rounds to 15 significant decimal digits before truncating. In
        // this bounded domain, a value can only cross the next integer. Compare
        // with the exact scaled half-integer without a rounded subtraction.
        scope.Bind("scale", $"IF({floor}<1,1E15,IF({floor}<10,1E14,IF({floor}<100,1E13,1E12)))");
        scope.Bind("whole", $"{floor}+{RoundAcrossInteger(magnitude, floor, scale)}");
        var outside = call.Name == "FACT" ? $"SIGN({value})<0,{whole}>170" : $"AND(SIGN({value})<0,{whole}>0),{whole}>300";
        var expression = scope.Finish(call, $"IF(OR({outside}),#VALUE!,{call.Name}({whole}))");
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string BindCalcScalarNumber(LetScope scope, string stem, (int Start, int End) argument, bool emptyTextIsZero)
    {
        var raw = scope.Prefix + stem + "raw";
        var text = scope.Prefix + stem + "txt";
        scope.Bind(stem + "raw", Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        scope.Bind(stem + "txt", $"IF(ISTEXT({raw}),TRIM({raw}),{raw})");
        var number = CoerceCalcScalarText(text);
        scope.Bind(stem + "val", emptyTextIsZero ? $"IF({raw}=\"\",0,{number})" : number);
        return scope.Prefix + stem + "val";
    }

    private static string CoerceCalcScalarText(string text) => $"IF({text}=\"TRUE\",1,IF({text}=\"FALSE\",0,{text}*1))";

    private static string BindNonnegativeFloor(LetScope scope, string stem, string magnitude)
    {
        var quotient = scope.Prefix + stem + "q";
        scope.Bind(stem + "q", $"QUOTIENT({magnitude},1)");
        // Use STANDARDIZE to recover a small signed difference when the consumer rounds a quotient upward.
        scope.Bind(stem + "floor", $"{quotient}+MIN(0,SIGN(STANDARDIZE({magnitude},{quotient},1)))");
        return scope.Prefix + stem + "floor";
    }

    private static string RoundAcrossInteger(string magnitude, string floor, string scale)
        => $"IF(SIGN(STANDARDIZE({magnitude}*{scale},({floor}+1)*{scale}-0.5,1))>=0,1,0)";
}
