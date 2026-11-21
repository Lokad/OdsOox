namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string PeriodCountBindingPrefix = "_xlpm.p.";

    private static bool IsAnnuity(string name) => name is "FV" or "PV" or "PMT" or "NPER";

    private string? CompileAnnuity(MappedCall call)
    {
        if (call.Arguments.Count is < 3 or > 5) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }

        var periodCount = call.Name == "NPER";
        var compact = periodCount || call.Arguments.Any(HasPeriodCountBindings);
        var nested = InLetComposition();
        var prefix = CalendarPrefix(call, periodCount ? PeriodCountBindingPrefix : compact ? "_xlpm.a." : "_xlpm.an_", nested);
        // Shorten both scopes when a period count is used inside another annuity formula.
        var binding = 0;
        var scope = compact ? new LetScope(prefix, nested, () => prefix + Dimension(++binding)) : new LetScope(prefix, nested);
        List<((int Start, int End) Argument, string Raw, string Number)> supplied = [];
        var rate = Number(0, "rate");
        var second = Number(1, periodCount ? "pay" : "period");
        var amount = Number(2, "amt");
        var balance = Number(3, "bal");
        var advance = Number(4, "due");
        var result = periodCount ? BindPeriodCount(scope, rate, second, amount, balance, advance)
            : BindAnnuityValue(scope, call.Name, rate, second, amount, balance, advance);

        result = $"IFERROR({result},#NUM!)";
        // Calc evaluates expressions from left to right and coerces arguments in reverse order.
        foreach (var (_, _, value) in supplied) { result = $"IF(ISERROR({value}),{value},{result})"; }
        for (var i = supplied.Count - 1; i >= 0; i--)
        {
            var (argument, raw, _) = supplied[i];
            result = PreserveEagerOperandError(argument, raw, result, null);
        }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        bool HasPeriodCountBindings((int Start, int End) argument) => GeneratedLetOperand(argument) is { } operand
            && operand.Program.Declarations.Any(binding => binding.Name.StartsWith(PeriodCountBindingPrefix, StringComparison.Ordinal));

        string Number(int index, string stem)
        {
            if (index >= call.Arguments.Count || call.Arguments[index].Start == call.Arguments[index].End) { return "0"; }
            var argument = call.Arguments[index];
            var raw = BindCalcScalarOperand(scope, stem, argument);
            var number = BindCalcNumberWithBlankCells(scope, stem, raw);
            supplied.Add((argument, raw, number));
            return number;
        }
    }

    private static string BindAnnuityValue(LetScope scope, string name, string rate, string periods, string amount,
        string balance, string advance)
    {
        var basis = scope.Bind("base", $"1+{rate}");
        var timing = scope.Bind("timing", $"IF({advance}=0,1,{basis})");

        // The series approximate log(1+r)/r and (exp(x)-1)/x near zero.
        // Keeping the ratios avoids both cancellation and a tiny product lost to underflow.
        var smallRate = scope.Bind("sr", $"ABS({rate})<1E-4");
        var ordinaryLog = scope.Bind("ln", $"LN({basis})");
        var logRatio = scope.Bind("lr", $"IF({smallRate},{LogOnePlusRatioSeries(rate)},{ordinaryLog}/{rate})");
        var term = scope.Bind("term", $"{periods}*IF({smallRate},{rate}*{logRatio},{ordinaryLog})");
        var payment = name == "PMT";
        var present = name == "PV";
        var inverse = payment ? scope.Bind("inv", $"{term}>0") : present ? "TRUE()" : "FALSE()";
        var exponent = scope.Bind("exp", payment ? $"-ABS({term})" : present ? $"-{term}" : term);
        var growth = scope.Bind("growth", $"EXP({exponent})");
        var expRatio = $"1+{exponent}*(0.5+{exponent}*(1/6+{exponent}*(1/24+{exponent}/120)))";
        var change = present ? $"1-{growth}" : payment ? $"IF({inverse},1-{growth},{growth}-1)" : $"{growth}-1";
        var factor = scope.Bind("factor", $"{timing}*IF(ABS({exponent})<1E-4,{periods}*{logRatio}*({expRatio}),({change})/{rate})");

        string result;
        if (payment)
        {
            // Pick the equation with a decaying exponential when solving for payment.
            var solve = $"-IF({inverse},{amount}+{balance}*{growth},{amount}*{growth}+{balance})/{factor}";
            result = $"IF({periods}<=0,#NUM!,IF({basis}>0,{solve},IF(AND({basis}=0,{advance}=0),-{balance},#NUM!)))";
        }
        else
        {
            var signedExponent = present ? "-" + periods : periods;
            var signedGrowth = scope.Bind("sg", $"POWER({basis},{signedExponent})");
            var signedChange = present ? $"1-{signedGrowth}" : $"{signedGrowth}-1";
            var signedFactor = $"{timing}*({signedChange})/{rate}";
            var integralPeriod = $"SIGN(STANDARDIZE({periods},TRUNC({periods}),1))=0";
            var definedPower = $"IF({basis}=0,{signedExponent}>0,{integralPeriod})";
            var signed = $"IF({definedPower},{Balance(signedFactor, signedGrowth)},#NUM!)";
            result = $"IF({periods}=0,-{balance},IF({basis}>0,{Balance(factor, growth)},{signed}))";
        }

        return result;

        // Omit the contribution of zero cash flows even when their factor overflows.
        string Balance(string paymentFactor, string growthFactor)
            => $"-(IF({amount}=0,0,{amount}*({paymentFactor}))+IF({balance}=0,0,{balance}*{growthFactor}))";
    }

    private static string LogOnePlusRatioSeries(string x) => $"1+{x}*(-0.5+{x}*(1/3+{x}*(-0.25+{x}*(0.2-{x}/6))))";
}
