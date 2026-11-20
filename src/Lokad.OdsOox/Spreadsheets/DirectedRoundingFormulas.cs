namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsDirectedRounding(string name) => name is "CEILING" or "FLOOR"
        or "COM.MICROSOFT.CEILING" or "COM.MICROSOFT.FLOOR"
        or "COM.MICROSOFT.CEILING.MATH" or "COM.MICROSOFT.FLOOR.MATH"
        or "COM.MICROSOFT.CEILING.PRECISE" or "COM.MICROSOFT.FLOOR.PRECISE" or "COM.MICROSOFT.ISO.CEILING";

    private string? CompileDirectedRounding(MappedCall call)
    {
        var openFormula = call.Name is "CEILING" or "FLOOR";
        var legacy = call.Name is "COM.MICROSOFT.CEILING" or "COM.MICROSOFT.FLOOR";
        var hasMode = openFormula || call.Name is "COM.MICROSOFT.CEILING.MATH" or "COM.MICROSOFT.FLOOR.MATH";
        var count = call.Arguments.Count;
        if (legacy) { RequireArguments(call, 2); }
        else if (count < 1 || count > (hasMode ? 3 : 2) || call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }

        var ceiling = call.Name.Contains("CEILING", StringComparison.Ordinal);
        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.dr.", nested), nested);
        var prefix = scope.Prefix;
        var (rawNumber, number) = BindOperand(0, "n", "0");
        var (rawStep, significance) = BindOperand(1, "s", "1");
        var (rawMode, mode) = BindOperand(2, "m", "0");

        var ratio = prefix + "ratio";
        var approximated = prefix + "apx";
        var bounded = prefix + "bound";
        const string integralLimit = "4503599627370496"; // 2^52
        scope.Bind("ratio", $"IF({significance}=0,0,ABS({number}/{significance}))");
        var decimalRatio = BindRoundingApproximation(scope, "a", ratio);
        // Preserve positive ratios close to zero. The approximation's scale is bounded at 0.1.
        scope.Bind("apx", $"IF({ratio}<0.1,{ratio},{decimalRatio})");
        scope.Bind("bound", $"MIN({approximated},{integralLimit})");
        var floor = BindNonnegativeFloor(scope, "", bounded);
        var reverse = legacy ? $"AND({number}<0,{significance}>0)" : $"AND({number}<0,{mode}=0)";
        var awayFromZero = ceiling ? $"NOT({reverse})" : reverse;
        var increment = $"IF(AND({awayFromZero},SIGN(STANDARDIZE({bounded},{floor},1))>0),1,0)";
        var units = $"IF(SIGN(STANDARDIZE({approximated},{integralLimit},1))>=0,{approximated},{floor}+{increment})";
        var result = $"IFERROR({units}*ABS({significance})*SIGN({number}),#NUM!)";
        if (openFormula && rawStep is not null)
        { result = $"IF(SIGN({number})<>SIGN({significance}),#VALUE!,{result})"; }
        else if (legacy)
        { result = $"IF(AND({number}>0,{significance}<0),#VALUE!,{result})"; }
        var zeroStep = legacy && !ceiling ? "#VALUE!" : "0";
        result = $"IF({number}=0,0,IF({significance}=0,{zeroStep},{result}))";

        // Coercion reads right to left. Evaluate errors from argument expressions first.
        result = KeepCoercionError(rawNumber, number, result);
        result = KeepCoercionError(rawStep, significance, result);
        result = KeepCoercionError(rawMode, mode, result);
        if (rawStep is not null && rawMode is not null)
        { result = PreserveEagerOperandError(call.Arguments[1], rawStep, result); }
        if (rawNumber is not null && (rawStep is not null || rawMode is not null))
        { result = PreserveEagerOperandError(call.Arguments[0], rawNumber, result); }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        (string? Raw, string Number) BindOperand(int index, string stem, string fallback)
        {
            if (index >= count || call.Arguments[index].Start == call.Arguments[index].End) { return (null, fallback); }
            var raw = BindCalcScalarOperand(scope, stem, call.Arguments[index]);
            return (raw, BindCalcNumberWithBlankCells(scope, stem, raw));
        }

        static string KeepCoercionError(string? raw, string value, string expression)
            => raw is null ? expression : $"IF(ISERROR({value}),{value},{expression})";
    }
}
