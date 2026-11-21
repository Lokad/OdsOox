namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string PeriodCountBindingPrefix = "_xlpm.p.";
    private const string RateBindingPrefix = "_xlpm.r.";

    private static bool IsAnnuity(string name) => name is "FV" or "PV" or "PMT" or "NPER" or "RATE";

    private string? CompileAnnuity(MappedCall call)
    {
        var solveRate = call.Name == "RATE";
        if (call.Arguments.Count < 3 || call.Arguments.Count > (solveRate ? 6 : 5)) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }

        var periodCount = call.Name == "NPER";
        var nested = InLetComposition();
        if (solveRate && nested)
        {
            // Calc can import RATE's dormant REDUCE branch in a result expression,
            // but cannot resolve the parent LET bindings when the branch is embedded there.
            context.Unsupported("RATE in a function that combines LET scopes has no qualified recalculation mapping.");
            return null;
        }

        var compact = periodCount || solveRate || call.Arguments.Any(HasPeriodCountBindings);
        var stem = solveRate ? RateBindingPrefix : periodCount ? PeriodCountBindingPrefix : compact ? "_xlpm.a." : "_xlpm.an_";
        var prefix = CalendarPrefix(call, stem, nested);
        // Leave room for the solver when annuity formulas are composed.
        var binding = 0;
        var scope = compact ? new LetScope(prefix, nested, () => prefix + Dimension(++binding)) : new LetScope(prefix, nested);
        List<((int Start, int End) Argument, string Raw, string Number)> supplied = [];
        var first = Number(0, solveRate ? "period" : "rate");
        var second = Number(1, periodCount || solveRate ? "pay" : "period");
        var amount = Number(2, "amt");
        var balance = Number(3, "bal");
        var advance = Number(4, "due");
        var result = call.Name switch
        {
            "RATE" => BindAnnuityRate(call, scope, first, second, amount, balance, advance,
                call.Arguments.Count == 6 ? Number(5, "guess") : null),
            "NPER" => BindPeriodCount(scope, first, second, amount, balance, advance),
            _ => BindAnnuityValue(scope, call.Name, first, second, amount, balance, advance)
        };

        if (!solveRate) { result = $"IFERROR({result},#NUM!)"; }
        // Calc evaluates expressions from left to right and coerces arguments in reverse order.
        foreach (var (_, _, value) in supplied) { result = $"IF(ISERROR({value}),{value},{result})"; }
        for (var i = supplied.Count - 1; i >= 0; i--)
        {
            var (argument, raw, _) = supplied[i];
            result = PreserveEagerOperandError(argument, raw, result, null);
        }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        // RATE's iteration state contains two array elements even though the result is scalar.
        if (solveRate) { arrayFormula = true; }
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
        var expRatio = ExpMinusOneRatioSeries(exponent);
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

    private static string ExpMinusOneRatioSeries(string x) => $"1+{x}*(0.5+{x}*(1/6+{x}*(1/24+{x}/120)))";
}
