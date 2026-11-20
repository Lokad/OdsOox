using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsParityFunction(string name) => name is "ISEVEN" or "ISODD";

    private string? CompileParity(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        if (!ScalarArgument(call, argument)) { return null; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.par.", nested), nested);
        var raw = scope.Prefix + "raw";
        var value = scope.Prefix + "val";
        scope.Bind("raw", Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        scope.Bind("val", $"IF(ISERROR({raw}),{raw},IF(OR(ISBLANK({raw}),ISTEXT({raw})),#VALUE!,{raw}*1))");

        scope.Bind("boundary", "POWER(2,52)");
        var whole = BindApproximateNonnegativeFloor(scope, "n", value, scope.Prefix + "boundary");
        // Native parity functions can replace an error passed through LET with a generic error.
        var result = $"IF(ISERROR({value}),{value},{call.Name}({whole}))";
        var expression = scope.FinishLogical(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string? CompileParityIndex(MappedCall call)
    {
        // Zero and omitted indexes can return whole rows or columns.
        if (call.Arguments.Count != 3 || call.Arguments[0].Start == call.Arguments[0].End
            || !PositiveIntegerLiteral(call.Arguments[1]) || !PositiveIntegerLiteral(call.Arguments[2]))
        { return UnsupportedReference("INDEX in a parity operand requires positive literal row and column indexes."); }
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
