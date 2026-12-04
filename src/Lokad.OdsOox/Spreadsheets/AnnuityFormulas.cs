namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string PeriodCountBindingPrefix = "_xlpm.p.";
    private const string RateBindingPrefix = "_xlpm.r.";
    private const string PaymentComponentBindingPrefix = "_xlpm._";
    private const string DepreciationBindingPrefix = "_xlpm.dp.";

    private static bool IsScalarFinance(string name)
        => name is "FV" or "PV" or "PMT" or "NPER" or "RATE" or "IPMT" or "PPMT" or "CUMIPMT" or "CUMPRINC"
            or "EFFECT" or "NOMINAL" or "RRI" or "PDURATION" or "ISPMT" or "SLN" or "SYD" or "DB" or "DDB" or "VDB";

    private string? CompileScalarFinance(MappedCall call, ReadOnlySpan<char> remaining)
    {
        if (call.Name == "VDB") { return CompileVariableBalance(call); }

        var rateConversion = call.Name is "EFFECT" or "NOMINAL";
        var investmentGrowth = call.Name is "RRI" or "PDURATION";
        var constantPrincipal = call.Name == "ISPMT";
        var decliningBalance = call.Name is "DB" or "DDB";
        var depreciation = decliningBalance || call.Name is "SLN" or "SYD";
        var solveRate = call.Name == "RATE";
        var paymentComponent = call.Name is "IPMT" or "PPMT";
        var cumulative = call.Name is "CUMIPMT" or "CUMPRINC";
        var (minimum, maximum) = call.Name switch
        {
            "EFFECT" or "NOMINAL" => (2, 2),
            "RRI" or "PDURATION" or "SLN" => (3, 3),
            "ISPMT" or "SYD" => (4, 4),
            "DB" or "DDB" => (4, 5),
            "CUMIPMT" or "CUMPRINC" => (6, 6),
            "IPMT" or "PPMT" => (4, 6),
            "RATE" => (3, 6),
            _ => (3, 5)
        };
        if (call.Arguments.Count < minimum || call.Arguments.Count > maximum) { Invalid(); }
        var futureValueRate = call.FutureValueRateOperands;
        if (futureValueRate is not null
            && (!remaining.TrimStart().IsEmpty || GeneratedLetOperand(call.Arguments[0]) is null
                || !IsFutureValueRateArgument(call.Arguments[1])
                || call.Arguments.Skip(2).Any(argument => argument.Start != argument.End && !IsFutureValueRateArgument(argument))))
        { return UnsupportedNestedRate(); }
        if (call.HasFutureValueIrr
            && (!remaining.TrimStart().IsEmpty || GeneratedLetOperand(call.Arguments[0]) is null
                || call.Arguments.Skip(1).Any(argument => argument.Start != argument.End
                    && !IsDirectLocalFormulaCell(argument) && !TrySignedNumericLiteral(argument, out _))))
        { return UnsupportedReference(FutureValueAreaDiagnostic); }
        if (call.FinanceArrayOperandCount > 0) { return CompileArrayDepreciation(call); }
        var intersections = call.FinanceIntersectionCount == 0 ? null : call.Arguments.Select(IntersectionCount).ToArray();
        if (intersections is not null && intersections.Sum() != call.FinanceIntersectionCount)
        { return UnsupportedReference("Scalar depreciation requires worksheet areas as complete operands or inputs to supported arithmetic."); }
        for (var index = 0; index < call.Arguments.Count; index++)
        {
            if (intersections?[index] is not > 0 && !ScalarArgument(call, call.Arguments[index])) { return null; }
        }

        var periodCount = call.Name == "NPER";
        // Expose worksheet-level depreciation bindings so Calc can evaluate
        // multiple depreciation calls in a single LET.
        var nested = depreciation || InLetComposition();
        var futureValueParent = solveRate && nested ? DirectFutureValueRateParent(call) : null;
        if (solveRate && nested && futureValueParent is null) { return UnsupportedNestedRate(); }
        if (futureValueParent is not null)
        { futureValueParent.FutureValueRateOperands = call.Arguments.Select(Argument).ToArray(); }

        var compact = periodCount || solveRate || paymentComponent || cumulative || rateConversion || investmentGrowth || constantPrincipal || depreciation
            || call.Arguments.Any(HasLargeAnnuityBindings);
        var stem = call.Name switch
        {
            "RATE" => RateBindingPrefix,
            "NPER" => PeriodCountBindingPrefix,
            "IPMT" or "PPMT" or "CUMIPMT" or "CUMPRINC" => PaymentComponentBindingPrefix,
            "EFFECT" or "NOMINAL" => "_xlpm.rc.",
            "RRI" or "PDURATION" => "_xlpm.ig.",
            "ISPMT" => "_xlpm.cp.",
            "SLN" or "SYD" or "DB" or "DDB" => DepreciationBindingPrefix,
            _ => compact ? "_xlpm.a." : "_xlpm.an_"
        };
        var prefix = CalendarPrefix(call, stem, nested);
        // Leave room for the solver when annuity formulas are composed.
        var binding = 0;
        var scope = call.HasFutureValueIrr || futureValueRate is not null || futureValueParent is not null
            ? new LetScope("", nested, NextVariableBalanceBinding)
            : decliningBalance ? new LetScope(prefix, nested, NextDecliningBalanceBinding)
            : compact ? new LetScope(prefix, nested, () => prefix + Dimension(++binding)) : new LetScope(prefix, nested);
        List<((int Start, int End) Argument, string Raw, string Number, bool Eager, string? SelectionFailure)> supplied = [];
        var first = Number(0, depreciation ? "cost" : solveRate || call.Name == "RRI" ? "period" : "rate");
        var second = Number(1, depreciation ? "salvage" : investmentGrowth ? "pv" : periodCount || solveRate ? "pay" : cumulative ? "count" : "period");
        string result;
        if (rateConversion)
        {
            result = BindInterestRateConversion(scope, call.Name == "EFFECT", first, second);
        }
        else if (investmentGrowth)
        {
            result = BindInvestmentGrowth(scope, call.Name == "RRI", first, second, Number(2, "fv"));
        }
        else if (constantPrincipal)
        {
            result = BindConstantPrincipalInterest(scope, first, second, Number(2, "count"), Number(3, "pv"));
        }
        else if (depreciation)
        {
            var life = Number(2, "life");
            result = call.Name switch
            {
                "DB" => BindFixedDecliningBalance(scope, first, second, life, Number(3, "period"),
                    call.Arguments.Count == 5 ? Number(4, "months") : null),
                "DDB" => BindDecliningBalance(scope, first, second, life, Number(3, "period"),
                    call.Arguments.Count == 5 ? Number(4, "factor") : "2"),
                _ => BindDepreciation(scope, first, second, life, call.Name == "SYD" ? Number(3, "period") : null, pointwise: false, compactLiterals: false)
            };
        }
        else if (cumulative)
        {
            result = BindCumulativePayment(scope, call.Name == "CUMIPMT", first, second, Number(2, "pv"),
                Number(3, "start"), Number(4, "end"), Number(5, "due"));
        }
        else if (paymentComponent)
        {
            result = BindPaymentComponent(scope, call.Name == "IPMT", first, second, Number(2, "count"),
                Number(3, "pv"), Number(4, "fv"), Number(5, "due"));
        }
        else
        {
            var amount = Number(2, "amt");
            var balance = Number(3, "bal");
            var advance = Number(4, "due");
            result = call.Name switch
            {
                "RATE" => BindAnnuityRate(call, scope, first, second, amount, balance, advance,
                    call.Arguments.Count == 6 ? Number(5, "guess") : null),
                "NPER" => BindPeriodCount(scope, first, second, amount, balance, advance),
                _ => BindAnnuityValue(scope, call.Name, first, second, amount, balance, advance)
            };
            if (!solveRate) { result = $"IFERROR({result},#NUM!)"; }
        }

        // Calc evaluates expressions from left to right and coerces arguments in reverse order.
        foreach (var (_, _, value, _, _) in supplied) { result = $"IF(ISERROR({value}),{value},{result})"; }
        for (var i = supplied.Count - 1; i >= 0; i--)
        {
            var (argument, raw, _, eager, selectionFailure) = supplied[i];
            if (eager) { result = PreserveFinanceOperandError(argument, raw, result, selectionFailure); }
        }
        var expression = scope.Finish(call, result);
        if (futureValueRate is not null)
        {
            expression = RenderFutureValueRate(expression, futureValueRate, call.Arguments.Skip(1).Select(Argument).ToArray());
            if (expression.Length > MaxFormulaLength || !FitsNesting(expression)) { return UnsupportedNestedRate(); }
        }
        if (call.HasFutureValueIrr && (expression.Length > MaxFormulaLength
            || expression.AsSpan(LetOpen.Length).Contains(LetOpen, StringComparison.Ordinal)))
        { return UnsupportedReference(FutureValueAreaDiagnostic); }
        CheckNesting(expression, call.Name);
        // RATE's iteration state contains two array elements even though the result is scalar.
        if (solveRate) { arrayFormula = true; }
        return expression;

        bool HasLargeAnnuityBindings((int Start, int End) argument) => GeneratedLetOperand(argument) is { } operand
            && operand.Program.Declarations.Any(binding => binding.Name.StartsWith(PeriodCountBindingPrefix, StringComparison.Ordinal)
                || binding.Name.StartsWith(PaymentComponentBindingPrefix, StringComparison.Ordinal));

        string Number(int index, string stem)
        {
            if (index >= call.Arguments.Count || call.Arguments[index].Start == call.Arguments[index].End)
            {
                // Calc defaults a missing cumulative timing argument to an invalid flag.
                return cumulative && index == 5 ? "(-1)" : "0";
            }
            var argument = call.Arguments[index];
            var (start, end) = cumulative || rateConversion || investmentGrowth || constantPrincipal || depreciation ? Unwrap(argument) : default;
            if (intersections?[index] is > 0)
            {
                requiresSingleCellArray = true;
                if (end == start + 1)
                {
                    var (selected, projection) = BindWorksheetCellIntersection(scope, "", tokens[start]);
                    var coerced = BindCalcNumberWithBlankCells(scope, stem, selected, projection);
                    supplied.Add((argument, selected, coerced, false, null));
                    return coerced;
                }
                var value = BindDepreciationArithmetic(scope, start, end, pointwise: false, out _, out _);
                supplied.Add((argument, value, value, true, null));
                return value;
            }
            var directReference = end == start + 1 && tokens[start].Area is { } area && IsSingleCell(area);
            string? selectionFailure = null;
            string raw;
            if (call.HasFutureValueIrr && IsDirectLocalFormulaCell(argument))
            {
                var reference = Argument(argument);
                raw = scope.Bind(stem + "raw", PreserveScalarReference(reference, reference));
            }
            else { raw = BindFinanceOperand(scope, stem, argument, out selectionFailure); }
            var number = BindCalcNumberWithBlankCells(scope, stem, raw, directReference);
            // A direct reference can produce a coercion error, never an earlier expression error.
            supplied.Add((argument, raw, number, !directReference, selectionFailure));
            return number;
        }

        int IntersectionCount((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            return end == start + 1 && tokens[start].Area is { } area && IsDepreciationArea(area, pointwise: false)
                ? 1 : ExplicitArithmeticAreaCount(argument, pointwise: false);
        }
    }

    private static string BindInterestRateConversion(LetScope scope, bool effective, string rate, string count)
    {
        var periods = BindApproximateNonnegativeFloor(scope, "periods", count, Binary64IntegralLimit);
        var invalidRate = effective ? $"SIGN({rate})<0" : $"SIGN({rate})<=0";
        var invalid = $"OR({invalidRate},SIGN(STANDARDIZE({count},1,1))<0)";

        // Factor the rate or logarithm out of the series so a tiny per-period quotient can underflow safely.
        var perPeriodRate = effective ? scope.Bind("per", $"{rate}/{periods}") : rate;
        var logScale = effective ? periods : "1";
        var log = scope.Bind("log", $"IF({perPeriodRate}<1E-4,{rate}*({LogOnePlusRatioSeries(perPeriodRate)}),"
            + $"{logScale}*LN(STANDARDIZE(1,-{perPeriodRate},1)))");
        var exponent = effective ? log : scope.Bind("exp", $"{log}/{periods}");
        var ordinary = $"STANDARDIZE(EXP({exponent}),1,1)";
        var change = effective ? ordinary : $"{periods}*{ordinary}";
        var converted = $"IF({exponent}<1E-4,{log}*({ExpMinusOneRatioSeries(exponent)}),{change})";
        return $"IF({invalid},#VALUE!,IFERROR(IF({periods}=1,{rate},{converted}),#NUM!))";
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

    private static string LogOnePlusRatioSeries(string x) => $"1+{x}*({LogOnePlusRatioCorrectionFactor(x)})";

    private static string LogOnePlusRatioCorrectionFactor(string x) => $"-0.5+{x}*(1/3+{x}*(-0.25+{x}*(0.2-{x}/6)))";

    private static string ExpMinusOneRatioSeries(string x) => $"1+{ExpMinusOneRatioCorrection(x)}";

    private static string ExpMinusOneRatioCorrection(string x) => $"{x}*({ExpMinusOneRatioCorrectionFactor(x)})";

    private static string ExpMinusOneRatioCorrectionFactor(string x) => $"0.5+{x}*(1/6+{x}*(1/24+{x}/120))";
}
