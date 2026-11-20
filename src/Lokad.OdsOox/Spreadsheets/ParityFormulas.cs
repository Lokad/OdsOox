using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsParityFunction(string name) => name is "ISEVEN" or "ISODD" or "EVEN" or "ODD";

    private string? CompileParity(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        if (!ScalarArgument(call, argument)) { return null; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.par.", nested), nested);
        var expression = call.Name is "EVEN" or "ODD"
            ? CompileParityRounding(call, argument, scope) : CompileParityTest(call, argument, scope);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string CompileParityTest(MappedCall call, (int Start, int End) argument, LetScope scope)
    {
        var raw = scope.Prefix + "raw";
        var value = scope.Prefix + "val";
        scope.Bind("raw", Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        scope.Bind("val", $"IF(ISERROR({raw}),{raw},IF(OR(ISBLANK({raw}),ISTEXT({raw})),#VALUE!,{raw}*1))");

        scope.Bind("boundary", "POWER(2,52)");
        var whole = BindApproximateNonnegativeFloor(scope, "n", value, scope.Prefix + "boundary");
        // Native parity functions can replace an error passed through LET with a generic error.
        var result = $"IF(ISERROR({value}),{value},{call.Name}({whole}))";
        return scope.FinishLogical(call, result);
    }

    private string CompileParityRounding(MappedCall call, (int Start, int End) argument, LetScope scope)
    {
        var value = BindCalcScalarNumber(scope, "", argument, emptyTextIsZero: false);
        var magnitude = scope.Prefix + "arg";
        var boundary = scope.Prefix + "boundary";
        // EVEN approximates the magnitude in units of two, while ODD uses units of one.
        var unit = call.Name == "EVEN" ? "2" : "1";
        scope.Bind("arg", $"ABS({value})/{unit}");
        scope.Bind("boundary", "POWER(2,52)");
        var (bounded, floor, scale, skipApproximation) = BindIntegerApproximation(scope, "n", magnitude, boundary);
        var roundsToFloor = $"SIGN(STANDARDIZE({bounded}*{scale},{floor}*{scale}+0.5,1))<0";
        var adjusted = $"IF(AND({floor}>0,NOT({skipApproximation}),{roundsToFloor}),SIGN({value})*{floor}*{unit},{value})";
        return scope.Finish(call, $"{call.Name}({adjusted})");
    }

    private string? CompileScalarIndex(MappedCall call)
    {
        // Zero and omitted indexes can return whole rows or columns.
        if (call.Arguments.Count != 3 || call.Arguments[0].Start == call.Arguments[0].End
            || !PositiveIntegerLiteral(call.Arguments[1]) || !PositiveIntegerLiteral(call.Arguments[2]))
        {
            var owner = InnermostMappedCall() is { } parent && IsMappedTextFunction(parent.Name) ? parent.Name : "parity";
            return UnsupportedReference("INDEX in a " + owner + " operand requires positive literal row and column indexes.");
        }
        return NativeCall(call.Name, call.Arguments.Select(Argument));

        bool PositiveIntegerLiteral((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            return end == start + 1 && tokens[start].Numeric
                && double.TryParse(tokens[start].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                && double.IsFinite(value) && value > 0 && value == Math.Truncate(value);
        }
    }
}
