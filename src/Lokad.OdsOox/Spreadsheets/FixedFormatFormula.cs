namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string FixedFormatBindingPrefix = "_xlpm.fx.";
    private const string CurrencyFormatBindingPrefix = "_xlpm.cy.";

    private string? CompileDecimalFormat(MappedCall call)
    {
        var currency = call.Name == "DOLLAR";
        if (call.Arguments.Count < 1 || call.Arguments.Count > (currency ? 2 : 3)) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }

        usesGeneratedText = true;
        var prefix = currency ? CurrencyFormatBindingPrefix : FixedFormatBindingPrefix;
        var scope = new LetScope(CalendarPrefix(call, prefix, nested: true), nested: true);
        var (rawValue, value) = Number(0, "v", "0", "0");
        var (rawDigits, digits) = Number(1, "d", "2", currency ? "0" : "2");
        var (rawOmitSeparators, omitSeparators) = Number(2, "s", "0", "0");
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
        var floor = BindExactFloor(scope, "r", bounded, pointwise: false);
        var rounded = $"SIGN({value})*IF({shifted}>POWER(2,53),{shifted},{floor})/{factor}";
        var formatted = currency ? Currency() : $"FIXED({rounded},MAX(0,{places}),{omitSeparators}<>0)";
        var result = $"IF(ISERROR({digits}),{digits},IF(ABS({places})>15,#VALUE!,IF(ISERROR({value}),{value},{formatted})))";
        if (!currency) { result = $"IF(ISERROR({omitSeparators}),{omitSeparators},{result})"; }
        result = PreserveError(1, rawDigits, result);
        result = PreserveError(0, rawValue, result);
        var native = currency ? $"DOLLAR({NativeCurrencyOperand(0, rawValue, value)},{NativeCurrencyOperand(1, rawDigits, digits)})"
            : $"FIXED({rawValue ?? "0"},{rawDigits ?? "2"},{rawOmitSeparators ?? "FALSE()"})";
        var expression = scope.Finish(call, $"IF({CalcRegexAvailable},{native},{result})");
        CheckNesting(expression, call.Name);
        return expression;

        (string? Raw, string Number) Number(int index, string stem, string fallback, string missing)
        {
            if (index >= call.Arguments.Count) { return (null, fallback); }
            var argument = call.Arguments[index];
            if (argument.Start == argument.End) { return (null, missing); }
            if (currency && TrySignedNumericLiteral(argument, out var literal)
                && (index == 0 || literal == Math.Truncate(literal) && literal is >= -15 and <= 15))
            {
                return (null, "(" + TokenText(argument) + ")");
            }
            var raw = BindCalcScalarOperand(scope, stem, argument);
            return (raw, BindCalcNumberWithBlankCells(scope, stem, raw));
        }

        string Currency()
        {
            var amount = scope.Bind("amount", rounded);
            var decimals = $"MAX(0,{places})";
            // Excel's US currency format uses parentheses by default. Keep the Calc
            // sign for that pattern and use the editor's other currency patterns.
            return $"IF(AND({amount}<0,DOLLAR(-1,2)=\"($1.00)\"),\"-\"&DOLLAR(-{amount},{decimals}),DOLLAR({amount},{decimals}))";
        }

        string PreserveError(int index, string? raw, string otherwise)
        {
            if (raw is null) { return otherwise; }
            var argument = call.Arguments[index];
            if (currency && IsLiteralOperandError(argument)) { return raw; }
            return PreserveEagerOperandError(argument, raw, otherwise, null);
        }

        string NativeCurrencyOperand(int index, string? raw, string fallback)
        {
            if (raw is null) { return fallback; }
            var argument = call.Arguments[index];
            var expression = Argument(argument);
            // Binding a native selector to LET dereferences its result in Calc.
            // Keep the selector at the call site for Calc's argument error order.
            return !expression.Contains(LetOpen, StringComparison.Ordinal)
                && (expression.StartsWith("IF(", StringComparison.Ordinal) || expression.StartsWith("IFERROR(", StringComparison.Ordinal)
                    || expression.StartsWith("_xlfn.IFNA(", StringComparison.Ordinal) || expression.StartsWith("CHOOSE(", StringComparison.Ordinal))
                ? expression : raw;
        }
    }
}
