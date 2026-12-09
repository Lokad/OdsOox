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
        var numberText = BindCalcNumberText(scope, raw, pointwise: false);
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

    private static string BindCalcNumberText(LetScope scope, string raw, bool pointwise)
        => BindCalcNumberText(scope, "", raw, pointwise);

    private static string BindCalcNumberText(LetScope scope, string stem, string raw, bool pointwise)
        => BindCalcNumberText(scope, stem, raw, pointwise, out _);

    private static string BindCalcNumberText(LetScope scope, string stem, string raw, bool pointwise, out string exactInteger)
        => BindCalcNumberText(scope, stem, raw, pointwise, forOrderedThreshold: false, out exactInteger);

    private static string BindCalcNumberText(LetScope scope, string stem, string raw, bool pointwise, bool forOrderedThreshold,
        out string exactInteger)
    {
        const string integerLimit = "POWER(2,53)";
        var number = scope.Bind(stem + "number", $"IF(ISNUMBER({raw}),{raw},0)");
        var magnitude = scope.Bind(stem + "mag", $"ABS({number})");
        var bounded = scope.Bind(stem + "bound", pointwise
            ? $"IF({Difference(magnitude, integerLimit)}<0,{magnitude},{integerLimit})"
            : $"MIN({magnitude},{integerLimit})");
        var floor = BindExactFloor(scope, stem + "n", bounded, pointwise);
        var (leading, tail) = forOrderedThreshold ? ("", "") : BindIntegerTextChunks(scope, stem, "blocks", bounded, pointwise);
        var sign = forOrderedThreshold ? "" : scope.Bind(stem + "sign", $"IF({number}<0,\"-\",\"\")");
        var separator = "MID(TEXT(1.5,\"0.0\"),2,1)";
        var scientific = scope.Bind(stem + "sci", $"SUBSTITUTE(TEXT({number},\"0.##############E+000\"),{separator}&\"E\",\"E\")");

        // Excel's ordinary text conversion can round a 16-digit integer. Both chunks fit its precision.
        exactInteger = pointwise
            ? $"({Difference(magnitude, integerLimit)}<0)*({Difference(magnitude, floor)}=0)"
            : $"AND({Difference(magnitude, integerLimit)}<0,{Difference(magnitude, floor)}=0)";
        var integerText = $"IF({leading}>0,{sign}&TEXT({leading},\"0\")&TEXT({tail},\"00000000\"),TEXT({number},\"0\"))";
        var belowScientific = $"{Difference(magnitude, "1E-14")}<0";
        var aboveScientific = $"{Difference(magnitude, "1E15")}>=0";
        var useScientific = pointwise ? $"({belowScientific})+({aboveScientific})" : $"OR({belowScientific},{aboveScientific})";

        // Ordered criteria consume exact integers and the upper decimal decade
        // directly, so their text path only needs the remaining numbers.
        if (forOrderedThreshold) { return $"IF({useScientific},{scientific},{number}&\"\")"; }

        // The largest five doubles use their round-trip text so rounding cannot turn them into overflow.
        var upperText = "\"" + LargestNumberTexts[^1] + "\"";
        for (var i = LargestNumberTexts.Length - 2; i >= 0; i--)
        {
            upperText = $"IF({Difference(magnitude, CalcRoundTripMagnitude(i + 1))}=0,\"{LargestNumberTexts[i]}\",{upperText})";
        }
        var above = $"{Difference(magnitude, CalcRoundTripMagnitude(LargestNumberTexts.Length))}>=0";
        var scientificText = $"IF({above},{sign}&{upperText},{scientific})";
        return $"IF({exactInteger},{integerText},IF({useScientific},{scientificText},{number}&\"\"))";

        static string Difference(string value, string boundary) => $"SIGN(STANDARDIZE({value},{boundary},1))";
    }

    private static (string Leading, string Tail) BindIntegerTextChunks(LetScope scope, string stem,
        string quotientSuffix, string magnitude, bool pointwise)
    {
        const string chunk = "1E8";
        var quotient = scope.Bind(stem + quotientSuffix, $"QUOTIENT({magnitude},{chunk})");
        var remainderSign = Difference(magnitude, $"{quotient}*{chunk}");
        var leading = scope.Bind(stem + "lead", pointwise ? $"{quotient}-({remainderSign}<0)" : $"{quotient}+MIN(0,{remainderSign})");
        var tail = scope.Bind(stem + "tail", $"STANDARDIZE({magnitude},{leading}*{chunk},1)");
        return (leading, tail);

        static string Difference(string value, string boundary) => $"SIGN(STANDARDIZE({value},{boundary},1))";
    }

    private static string CalcRoundTripMagnitude(int index)
        => FormattableString.Invariant($"(POWER(2,53)-{index})*POWER(2,971)");
}
