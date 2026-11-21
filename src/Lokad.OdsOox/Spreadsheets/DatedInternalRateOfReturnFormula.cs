namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileXirr(MappedCall call)
    {
        if (call.Arguments.Count is not (2 or 3) || call.Arguments.Take(2).Any(a => a.Start == a.End)) { Invalid(); }
        if (call.Arguments.Count == 3 && !ScalarArgument(call, call.Arguments[2]) || !CheckSingleWorksheetAreas(call, "XIRR"))
        { return null; }
        if (frames.Exists(frame => frame.Mapped?.Name == "XIRR"))
        {
            context.Unsupported("Nested XIRR calls have no qualified recalculation mapping.");
            return null;
        }

        // Calc resolves the generated local names consistently across separate XIRR
        // calls in a cell when the LET/LAMBDA scopes use the same names.
        var scope = new LetScope("_xlpm.xr_", nested: false);
        var guess = "0.1";
        if (call.Arguments.Count == 3 && call.Arguments[2].Start != call.Arguments[2].End)
        {
            var raw = BindCalcScalarOperand(scope, "g", call.Arguments[2]);
            var number = BindCalcScalarCoercion(scope, "g", raw);
            guess = scope.Bind("guess", $"IF(AND(ISTEXT({raw}),{raw}=\"\"),0.1,{number})");
        }

        var schedule = BindDatedCashFlows(scope, call.Arguments[0], call.Arguments[1], iterative: true);
        var amounts = scope.Bind("amt", DatedCashFlowNumbers(schedule.Values));
        var invalid = $"OR({schedule.InvalidShape},{guess}<=-1,MIN({amounts})>=0,MAX({amounts})<=0,SUMPRODUCT(--ISERROR({schedule.Years}))>0)";
        var solve = XirrNewtonIterations(call, scope.Prefix, schedule, amounts, guess);

        // Native XIRR implementations differ in root selection and whether a date
        // can precede the first one. Calc can import the unused REDUCE branch.
        const string nativeMatches = "IFERROR(AND(ABS(XIRR({-100,230,-132},{45292,45657,46022},0.05)-0.1)<1E-7,"
            + "ABS(XIRR({-100,121},{45657,45292})+21/121)<1E-7),FALSE())";
        var calculation = $"IF({nativeMatches},XIRR({amounts},{schedule.Days},{guess}),{solve})";
        var result = $"IF(ISERROR({guess}),{guess},IFERROR(IF({invalid},#VALUE!,{calculation}),#VALUE!))";
        return FinishDatedCashFlowFormula(call, scope, result);
    }

    private static string XirrNewtonIterations(MappedCall call, string prefix, DatedCashFlows schedule, string amounts, string guess)
    {
        const string epsilon = "1E-10";
        var found = prefix + "found";
        var trial = prefix + "trial";
        var previous = prefix + "prev";
        var iteration = prefix + "iter";
        var firstPayment = $"{schedule.Positions}=0";

        var solver = new LetScope(prefix, nested: false);
        var weighted = solver.Bind("weight", $"-{schedule.Years}*{amounts}");
        var offset = solver.Bind("exp", $"{schedule.Years}+1");

        var step = new LetScope(prefix, nested: false);
        var rate = step.Bind("rate", $"INDEX({previous},1,1)");
        var basis = step.Bind("base", $"1+{rate}");
        var residual = step.Bind("value", $"SUM(IF({firstPayment},{amounts},{amounts}/IF({schedule.Years}=0,1,POWER({basis},{schedule.Years}))))");
        var slope = step.Bind("slope", $"SUM(IF({firstPayment},0,{weighted}/IF({offset}=0,1,POWER({basis},{offset}))))");
        var next = step.Bind("next", $"{rate}-{residual}/{slope}");
        var converged = $"--OR(ABS({next}-{rate})<={epsilon},ABS({residual})<={epsilon})";
        // Status 0 is active, 1 is converged, and -1 advances to the next guess.
        var update = step.Finish(call, $"IFERROR({Pair(next, converged)},{Pair("0", "-1")})");
        var advance = FutureCall("LAMBDA", [previous, iteration, $"IF(INDEX({previous},1,2)<>0,{previous},{update})"]);

        var attempt = new LetScope(prefix, nested: false);
        var seed = attempt.Bind("seed", $"IF({trial}=0,{guess},-0.99+({trial}-1)*0.01)");
        var state = attempt.Bind("state", FutureCall("REDUCE", [Pair(seed, "0"), "_xlfn.SEQUENCE(50)", advance]));
        var solution = attempt.Finish(call, $"IF(INDEX({state},1,2)=1,INDEX({state},1,1),#VALUE!)");

        // Try the authored guess, then scan -0.99 through +0.99 in 0.01 increments.
        var restart = FutureCall("LAMBDA", [found, trial, $"IF(ISNUMBER({found}),{found},{solution})"]);
        return solver.Finish(call, FutureCall("REDUCE", ["#VALUE!", "_xlfn.SEQUENCE(200,1,0)", restart]));

        static string Pair(string rate, string status) => FutureCall("HSTACK", [rate, status]);
    }
}
