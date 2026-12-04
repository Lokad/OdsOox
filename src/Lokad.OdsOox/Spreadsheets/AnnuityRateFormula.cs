namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? UnsupportedNestedRate()
        => UnsupportedReference("RATE in a function that combines LET scopes has no qualified recalculation mapping.");

    private MappedCall? DirectFutureValueRateParent(MappedCall call)
        => call.Opening == 1 && call.Arguments.Count == 6 && frames.Count == 2 && IsCalcWorksheetFormula()
            && frames[1] is { Mapped: { Name: "FV", Opening: 0, Arguments.Count: 0 } parent, Start: 1 }
            && call.Arguments.All(IsFutureValueRateArgument) ? parent : null;

    private bool IsFutureValueRateArgument((int Start, int End) argument)
        => IsDirectLocalFormulaCell(argument) || TrySignedNumericLiteral(argument, out _);

    private static string RenderFutureValueRate(string solver, string[] rate, string[] futureValue)
    {
        const string calcRate = "_xlpm.odsRate";
        const string calcValue = "_xlpm.odsValue";
        var nativeRate = NativeCall("RATE", rate);
        var nativeValue = NativeCall("FV", futureValue.Prepend(calcRate));
        // Repair lost references within the operand group that produced the error.
        // An earlier live #NAME? from RATE wins over a broken FV reference.
        var calc = $"{LetOpen}{calcRate},{nativeRate},{calcValue},{nativeValue},"
            + $"IF(ISERROR({calcRate}),{Repair(calcRate, rate)},{Repair(calcValue, futureValue)}))";
        return $"IF({CalcRegexAvailable},{calc},{solver})";

        static string Repair(string value, IEnumerable<string> arguments)
        {
            var broken = NativeCall("OR", arguments.Where(reference => reference.Length != 0).Distinct(StringComparer.Ordinal)
                .Select(reference => $"IFERROR(AND(NOT(ISREF({reference})),ERROR.TYPE({reference})=5),FALSE())"));
            return $"IF(IFERROR(ERROR.TYPE({value})=5,FALSE()),IF({broken},{ReferenceErrorFormula},{value}),{value})";
        }
    }

    private static string BindAnnuityRate(MappedCall call, LetScope scope, string periods, string payment,
        string present, string future, string advance, string? guess)
    {
        // Scaling the cash flows by a power of two preserves roots and prevents small
        // cash flows from satisfying the native residual tolerance at the initial guess.
        var magnitude = scope.Bind("m", $"MAX(ABS({payment}),ABS({present}),ABS({future}))");
        var scale = scope.Bind("k", $"IF({magnitude}=0,1,POWER(2,MAX(-1022,MIN(1023,INT(LOG({magnitude},2))))))");
        var pay = scope.Bind("p", $"{payment}/{scale}");
        var pv = scope.Bind("v", $"{present}/{scale}");
        var fv = scope.Bind("f", $"{future}/{scale}");

        // Advance moves one payment to the start and removes one from the end.
        var firstPayment = scope.Bind("adv", $"IF({advance}=0,0,{pay})");
        var initial = scope.Bind("v0", $"STANDARDIZE({pv},-{firstPayment},1)");
        var terminal = scope.Bind("f0", $"STANDARDIZE({fv},{firstPayment},1)");
        var discriminant = scope.Bind("disc", $"STANDARDIZE({pay}*{pay},4*{initial}*({terminal}+{pay}),1)");
        var repeatedRoot = scope.Bind("root", $"STANDARDIZE(-{pay}/(2*{initial}),1,1)");
        var repeated = $"AND({periods}=2,{initial}<>0,SIGN({discriminant})=0)";
        var undefined = $"AND({initial}=0,OR({periods}=1,{pay}=0))";
        var integral = scope.Bind("int", $"SIGN(STANDARDIZE({periods},TRUNC({periods}),1))=0");

        var native = $"RATE({periods},{pay},{pv},{fv},{advance}" + (guess is null ? ")" : $",{guess})");
        var solve = RateNewtonIterations(call, periods, pay, initial, terminal, integral, guess);
        // The default guess can restart in Calc. Its XLSX importer can skip the
        // REDUCE branch when the native function passes the restart control.
        const string nativeMatches = "IFERROR(ABS(RATE(10,0,-100,107374182400)-7)<1E-7,FALSE())";
        var result = $"IF({undefined},#NUM!,IF({repeated},IF({repeatedRoot}>-1,{repeatedRoot},#NUM!),IF({nativeMatches},{native},{solve})))";
        return $"IF({periods}<=0,#VALUE!,IFERROR({result},#NUM!))";
    }

    private static string RateNewtonIterations(MappedCall call, string periods, string payment,
        string present, string future, string integral, string? guess)
    {
        const string prefix = "_xlpm.rs.";
        var previous = prefix + "prev";
        var iteration = prefix + "i";
        var trial = prefix + "trial";
        var found = prefix + "found";

        var step = new LetScope(prefix, nested: false);
        var rate = step.Bind("r", $"INDEX({previous},1,1)");
        var basis = step.Bind("b", $"STANDARDIZE(1,-{rate},1)");
        var inverse = step.Bind("inv", $"{rate}>0");
        var smallRate = step.Bind("sr", $"ABS({rate})<1E-4");
        var ratio = step.Bind("lr", $"IF({smallRate},{LogOnePlusRatioSeries(rate)},LN({basis})/{rate})");

        // Positive rates use the equation and its derivative divided by (1+r)^n.
        // This leaves the Newton step unchanged while avoiding exponential growth.
        var exponent = step.Bind("ex", $"IF({inverse},-{periods},{periods})*IF({smallRate},{rate}*{ratio},LN({basis}))");
        var growth = step.Bind("g", $"IF({basis}>0,EXP({exponent}),POWER({basis},{periods}))");
        var nearby = step.Bind("near", $"IFERROR(AND({smallRate},ABS({exponent})<1E-4),FALSE())");
        var annuity = step.Bind("a", $"IF({nearby},{periods}*{ratio}*({ExpMinusOneRatioSeries(exponent)}),IF({inverse},1-{growth},{growth}-1)/{rate})");
        var signedSlope = $"IF({basis}=0,IF({periods}=1,1,0),POWER({basis},{periods}-1))";
        var powerSlope = step.Bind("gs", $"{periods}*IF({inverse},1/{basis},IF({basis}>0,{growth}/{basis},{signedSlope}))");
        // Differentiate the annuity factor with its series near zero.
        var nearSlope = $"{periods}*({periods}-1)*(0.5+(({periods}-2)*{rate})*(1/3+(({periods}-3)*{rate})*(1/8+(({periods}-4)*{rate})/30)))*IF({inverse},{growth},1)";
        var annuitySlope = step.Bind("as", $"IF({nearby},{nearSlope},STANDARDIZE({powerSlope},{annuity},1)/{rate})");
        var balance = step.Bind("bal", $"IF({inverse},{future},{present})*{growth}");
        var payments = step.Bind("pay", $"{payment}*{annuity}");
        var residual = step.Bind("rv", $"STANDARDIZE(IF({inverse},{present},{future}),-({balance}+{payments}),1)");
        var slope = step.Bind("sl", $"{present}*{powerSlope}+{payment}*{annuitySlope}");
        var next = step.Bind("nx", $"IF({slope}=0,{rate}+1.1E-7,STANDARDIZE({rate},{residual}/{slope},1))");
        var smallResidual = $"ABS({residual})<=1E-12*MAX(1,ABS({balance}),ABS({payments}))";
        var smallStep = $"ABS(STANDARDIZE({next},{rate},1))<=1E-12*(1+ABS({next}))";
        var solved = $"IF({residual}=0,{Pair(rate, "1")},{Pair(next, $"--AND({smallStep},{smallResidual})")})";
        var validStep = $"AND(OR({basis}>0,{integral}),OR({integral},{next}>=-1))";
        // Status 0 continues the iteration, 1 accepts a root, and -1 abandons the guess.
        var abandoned = Pair("0", "-1");
        var update = step.Finish(call, $"IFERROR(IF({validStep},{solved},{abandoned}),{abandoned})");
        var advance = FutureCall("LAMBDA", [previous, iteration, $"IF(INDEX({previous},1,2)<>0,{previous},{update})"]);

        var attempt = new LetScope(prefix, nested: false);
        var seed = guess;
        if (seed is null)
        {
            var restartIndex = attempt.Bind("j", $"QUOTIENT({trial}+1,2)+1");
            seed = attempt.Bind("seed", $"IF({trial}=0,0.1,IF(MOD({trial},2)=1,0.1*{restartIndex},0.1/{restartIndex}))");
        }
        var initialRate = $"IF({integral},{seed},MAX(-1,{seed}))";
        var state = attempt.Bind("state", FutureCall("REDUCE", [Pair(initialRate, "0"), "_xlfn.SEQUENCE(150)", advance]));
        var solution = attempt.Finish(call, $"IF(AND(INDEX({state},1,2)=1,INDEX({state},1,1)>-1),INDEX({state},1,1),#NUM!)");
        if (guess is not null) { return solution; }

        // An omitted guess tries 0.1 and then alternates 0.1*j and 0.1/j for j from 2 to 10.
        var restart = FutureCall("LAMBDA", [found, trial, $"IF(ISNUMBER({found}),{found},{solution})"]);
        return FutureCall("REDUCE", ["#NUM!", "_xlfn.SEQUENCE(19,1,0)", restart]);

        static string Pair(string rate, string status) => FutureCall("HSTACK", [rate, status]);
    }
}
