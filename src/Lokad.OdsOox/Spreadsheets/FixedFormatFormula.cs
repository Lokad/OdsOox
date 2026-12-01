namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string FixedFormatBindingPrefix = "_xlpm.fx.";

    private string? CompileFixed(MappedCall call)
    {
        if (call.Arguments.Count is < 1 or > 3) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }

        usesGeneratedText = true;
        var scope = new LetScope(CalendarPrefix(call, FixedFormatBindingPrefix, nested: true), nested: true);
        var (rawValue, value) = Number(0, "v", "0");
        var (rawDigits, digits) = Number(1, "d", "2");
        var (rawOmitSeparators, omitSeparators) = Number(2, "s", "0");
        // The native formatter floors fractional precision before checking its range.
        var places = digits;
        if (rawDigits is not null)
        {
            var limited = scope.Bind("limit", $"MIN(16,MAX(-16,{digits}))");
            places = BindApproximateSignedFloor(scope, "p", limited, pointwise: false);
        }
        var factor = scope.Bind("scale", $"POWER(10,MAX(-15,MIN(15,{places})))");
        // Round the scaled binary64 input before giving it to Excel's formatter.
        var shifted = scope.Bind("shift", $"ABS({value})*{factor}+0.5");
        var bounded = scope.Bind("bound", $"MIN({shifted},POWER(2,53))");
        var floor = BindNonnegativeFloor(scope, "r", bounded, pointwise: false);
        var rounded = $"SIGN({value})*IF({shifted}>POWER(2,53),{shifted},{floor})/{factor}";
        var formatted = $"FIXED({rounded},MAX(0,{places}),{omitSeparators}<>0)";
        var result = $"IF(ISERROR({omitSeparators}),{omitSeparators},IF(ISERROR({digits}),{digits},"
            + $"IF(ABS({places})>15,#VALUE!,IF(ISERROR({value}),{value},{formatted}))))";
        if (rawDigits is not null) { result = PreserveEagerOperandError(call.Arguments[1], rawDigits, result, null); }
        if (rawValue is not null) { result = PreserveEagerOperandError(call.Arguments[0], rawValue, result, null); }
        var native = $"FIXED({rawValue ?? "0"},{rawDigits ?? "2"},{rawOmitSeparators ?? "FALSE()"})";
        var expression = scope.Finish(call, $"IF({CalcRegexAvailable},{native},{result})");
        CheckNesting(expression, call.Name);
        return expression;

        (string? Raw, string Number) Number(int index, string stem, string fallback)
        {
            if (index >= call.Arguments.Count) { return (null, fallback); }
            var argument = call.Arguments[index];
            if (argument.Start == argument.End) { return (null, fallback); }
            var raw = BindCalcScalarOperand(scope, stem, argument);
            return (raw, BindCalcNumberWithBlankCells(scope, stem, raw));
        }
    }
}
