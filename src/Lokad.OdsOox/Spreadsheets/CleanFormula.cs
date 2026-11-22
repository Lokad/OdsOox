namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static readonly string[] LargestNumberTexts =
    [
        "1.7976931348623157E+308", "1.7976931348623155E+308", "1.7976931348623153E+308",
        "1.7976931348623151E+308", "1.797693134862315E+308"
    ];

    private string? CompileClean(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        if (!ScalarArgument(call, argument)) { return null; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.cl.", nested), nested);
        var text = scope.Prefix + "text";
        var result = scope.Prefix + "result";
        var raw = BindGuardedScalarOperand(scope, argument, out var error);
        var numberText = BindCleanNumberText(scope, raw);
        var operandText = $"IF(ISBLANK({raw}),\"\",IF(ISLOGICAL({raw}),IF({raw},\"1\",\"0\"),IF(ISNUMBER({raw}),{numberText},{raw}&\"\")))";
        scope.Bind("text", operandText);

        const string pattern = "\"[\\p{Cc}\\p{Cn}]\"";
        scope.Bind("result", $"_xlfn.REGEXREPLACE({text},{pattern},\"\")");
        // Calc implements the same Unicode filter through its ICU regex function.
        var alternate = $"_xlfn.ORG.LIBREOFFICE.REGEX({text},{pattern},\"\",\"g\")";
        var clean = $"IF(IFERROR(ERROR.TYPE({result})=5,FALSE()),{alternate},{result})";
        var expression = scope.Finish(call, error is null ? clean : $"IF(ISERROR({error}),{error},{clean})");
        CheckNesting(expression, call.Name);
        return expression;
    }

    private static string BindCleanNumberText(LetScope scope, string raw)
    {
        const string integerLimit = "POWER(2,53)";
        const string chunk = "1E8";
        var prefix = scope.Prefix;
        var number = prefix + "number";
        var magnitude = prefix + "mag";
        var bounded = prefix + "bound";
        var quotient = prefix + "blocks";
        var leading = prefix + "lead";
        var tail = prefix + "tail";
        var sign = prefix + "sign";
        var scientific = prefix + "sci";

        scope.Bind("number", $"IF(ISNUMBER({raw}),{raw},0)");
        scope.Bind("mag", $"ABS({number})");
        scope.Bind("bound", $"MIN({magnitude},{integerLimit})");
        var floor = BindNonnegativeFloor(scope, "n", bounded);
        scope.Bind("blocks", $"QUOTIENT({bounded},{chunk})");
        scope.Bind("lead", $"{quotient}+MIN(0,{Difference(bounded, $"{quotient}*{chunk}")})");
        scope.Bind("tail", $"STANDARDIZE({bounded},{leading}*{chunk},1)");
        scope.Bind("sign", $"IF({number}<0,\"-\",\"\")");
        var separator = "MID(TEXT(1.5,\"0.0\"),2,1)";
        scope.Bind("sci", $"SUBSTITUTE(TEXT({number},\"0.##############E+000\"),{separator}&\"E\",\"E\")");

        // Excel's ordinary text conversion can round a 16-digit integer. Both chunks fit its precision.
        var exactInteger = $"AND({Difference(magnitude, integerLimit)}<0,{Difference(magnitude, floor)}=0)";
        var integerText = $"IF({leading}>0,{sign}&TEXT({leading},\"0\")&TEXT({tail},\"00000000\"),TEXT({number},\"0\"))";
        var useScientific = $"OR({Difference(magnitude, "1E-14")}<0,{Difference(magnitude, "1E15")}>=0)";

        // The largest five doubles use their round-trip text so rounding cannot turn them into overflow.
        var upperText = "\"" + LargestNumberTexts[^1] + "\"";
        for (var i = LargestNumberTexts.Length - 2; i >= 0; i--)
        {
            upperText = $"IF({Difference(magnitude, UpperMagnitude(i + 1))}=0,\"{LargestNumberTexts[i]}\",{upperText})";
        }
        var above = $"{Difference(magnitude, UpperMagnitude(LargestNumberTexts.Length))}>=0";
        var scientificText = $"IF({above},{sign}&{upperText},{scientific})";
        return $"IF({exactInteger},{integerText},IF({useScientific},{scientificText},{number}&\"\"))";

        static string Difference(string value, string boundary) => $"SIGN(STANDARDIZE({value},{boundary},1))";
        static string UpperMagnitude(int index) => FormattableString.Invariant($"(POWER(2,53)-{index})*POWER(2,971)");
    }
}
