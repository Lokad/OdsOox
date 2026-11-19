using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsBitwiseOperation(string name)
        => name is "BITAND" or "BITOR" or "BITXOR" or "BITLSHIFT" or "BITRSHIFT";

    private bool InBitwiseArgument()
        => mappedFunctions != 0 && frames.Any(static frame => frame.Mapped is { } call && IsBitwiseOperation(call.Name));

    private string? CompileBitwiseOperation(MappedCall call)
    {
        const string Limit48 = "281474976710656";
        RequireArguments(call, 2);
        if (!ScalarArguments(call)) { return null; }
        var prefix = "_xlpm.bits" + call.Sequence.ToString(CultureInfo.InvariantCulture) + ".";
        var scope = new LetScope(prefix, InLetComposition());
        var first = prefix + "first";
        var second = prefix + "second";
        // Calc floors scalar operands. Arithmetic coercion also accepts logicals,
        // empty references and numeric text before the bit function sees them.
        BindInteger("second", call.Arguments[1]);
        BindInteger("first", call.Arguments[0]);
        var outside = $"{first}<0,{first}>={Limit48}";
        string result;
        if (call.Name is "BITLSHIFT" or "BITRSHIFT")
        {
            // A right shift of 48 or more always clears an unsigned 48-bit value.
            // Power-of-two scaling avoids the native signed shift-count limit.
            var shift = call.Name == "BITLSHIFT" ? second : "-" + second;
            result = $"IF({shift}<=-48,0,IF({shift}<0,INT({first}/POWER(2,-({shift}))),{first}*POWER(2,{shift})))";
        }
        else
        {
            outside += $",{second}<0,{second}>={Limit48}";
            result = $"_xlfn.{call.Name}({first},{second})";
        }
        // Preserve existing errors before checking the unsigned domain.
        var expression = scope.Finish(call, $"IF(ISERROR({second}),{second},IF(ISERROR({first}),{first},IF(OR({outside}),FIND(\"x\",\"\"),{result})))");
        CheckNesting(expression, call.Name);
        return expression;

        void BindInteger(string name, (int Start, int End) argument)
        {
            var operand = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
            scope.Bind(name, Integer(Argument(argument)), operand is { } value
                ? new LetOperand(new LetProgram(value.Program.Declarations, Integer(value.Result)), false) : null);
        }

        static string Integer(string expression) => $"INT(({expression})*1)";
    }
}
