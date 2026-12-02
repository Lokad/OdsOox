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
        var floor = BindExactFloor(scope, "", magnitude);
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
        var raw = BindCalcScalarOperand(scope, stem, argument);
        var number = BindCalcScalarCoercion(scope, stem, raw);
        return scope.Bind(stem + "val", emptyTextIsZero ? $"IF({raw}=\"\",0,{number})" : number);
    }

    private string BindCalcScalarOperand(LetScope scope, string stem, (int Start, int End) argument)
        => BindCalcScalarOperand(scope, stem, argument, out _);

    private string BindCalcScalarOperand(LetScope scope, string stem, (int Start, int End) argument, out string? arrayError)
        => BindCalcScalarOperand(scope, stem, argument, null, out arrayError);

    private string BindCalcScalarOperand(LetScope scope, string stem, (int Start, int End) argument, string? expression, out string? arrayError)
    {
        var operand = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
        arrayError = operand?.Program.ArrayEagerError;
        return scope.Bind(stem + "raw", expression ?? Argument(argument), operand);
    }

    private static string BindCalcScalarCoercion(LetScope scope, string stem, string raw)
    {
        var text = scope.Bind(stem + "txt", $"IF(ISTEXT({raw}),TRIM({raw}),{raw})");
        return CoerceCalcScalarText(text);
    }

    private static string CoerceCalcScalarText(string text) => CoerceCalcScalarText(text, text);

    private static string CoerceCalcScalarText(string text, string numericInput)
        => CoerceCalcLogicalText(text, numericInput, "*1");

    private static string CoerceCalcLogicalText(string text, string otherwise, string suffix)
        => $"IF({text}=\"TRUE\",1,IF({text}=\"FALSE\",0,{otherwise}{suffix}))";
}
