namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string CalcWeeks = "ORG.OPENOFFICE.WEEKS";
    private const string CalcMonths = "ORG.OPENOFFICE.MONTHS";
    private const string CalcYears = "ORG.OPENOFFICE.YEARS";
    private const string CalcDaysInMonth = "ORG.OPENOFFICE.DAYSINMONTH";
    private const string CalcDaysInYear = "ORG.OPENOFFICE.DAYSINYEAR";
    private const string CalcWeeksInYear = "ORG.OPENOFFICE.WEEKSINYEAR";
    private const string CalcIsLeapYear = "ORG.OPENOFFICE.ISLEAPYEAR";

    private static bool IsCalendarDifference(string name) => name is CalcWeeks or CalcMonths or CalcYears;
    private static bool IsCalendarSize(string name) => name is CalcDaysInMonth or CalcDaysInYear or CalcWeeksInYear or CalcIsLeapYear;
    private static bool IsCalcCalendarAddIn(string name) => IsCalendarDifference(name) || IsCalendarSize(name);

    private string? CompileCalendarSize(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!ScalarArguments(call)) { return null; }
        var argument = call.Arguments[0];
        var arithmetic = GeneratedLetArithmetic(argument);
        if (!DateCalendarSupported || NullYear != 1930 && arithmetic is null && !IsNumericOperand(argument))
        {
            return UnsupportedReference(call.Name + " requires the default epoch and, for text operands, the default text-year window; this formula is omitted.");
        }

        var scope = CalendarScope(call, "CalendarSize");
        var (day, _) = BindCalcCalendarInteger(scope, "s.", argument, arithmetic);
        var (native, _) = BindCalcCalendarDate(scope, "a", day);
        var year = scope.Bind("y", $"YEAR({native})");
        var february = $"DAY(DATE({year},3,0))";
        var value = call.Name switch
        {
            CalcDaysInMonth => $"DAY(DATE({year},MONTH({native})+1,0))",
            CalcDaysInYear => $"365+({february}=29)",
            CalcWeeksInYear => WeeksInYear(),
            _ => $"IF({february}=29,1,0)"
        };
        var formula = scope.Finish(call, $"IF(ISERROR({day}),{day},IF(AND({day}>={MinGregorianSerial},{day}<={MaxDateSerial}),{value},#VALUE!))");
        CheckNesting(formula, call.Name);
        return formula;

        string WeeksInYear()
        {
            // The shifted year starts on the same weekday. Serial zero is Saturday.
            var january = scope.Bind("j", $"MOD(DATE({year},1,1)+5,7)");
            return $"52+OR({january}=3,AND({january}=2,{february}=29))";
        }
    }

    private string? CompileCalendarDifference(MappedCall call)
    {
        RequireArguments(call, 3);
        if (!ScalarArguments(call)) { return null; }
        var operands = call.Arguments.Select(argument => (Argument: argument, Arithmetic: GeneratedLetArithmetic(argument))).ToArray();
        if (!DateCalendarSupported || NullYear != 1930
            && operands.Any(operand => operand.Arithmetic is null && !IsNumericOperand(operand.Argument)))
        {
            return UnsupportedReference(call.Name + " requires the default epoch and, for text operands, the default text-year window; this formula is omitted.");
        }

        var scope = CalendarScope(call, "CalendarDifference");
        var (mode, modeInput) = BindCalcCalendarInteger(scope, "k.", operands[2].Argument, operands[2].Arithmetic);
        var (end, endInput) = BindCalcCalendarInteger(scope, "e.", operands[1].Argument, operands[1].Arithmetic);
        var (start, startInput) = BindCalcCalendarInteger(scope, "s.", operands[0].Argument, operands[0].Arithmetic);
        var distance = scope.Bind("n", $"{end}-{start}");
        var validMode = $"OR({mode}=0,{mode}=1)";
        string value;
        if (call.Name == CalcWeeks)
        {
            // Serial -693593 is Monday 0001-01-01. Permit signed serials, subject
            // to the add-in's integer bounds for the subtraction or epoch shift.
            var interval = $"IF(AND({distance}>=-2147483648,{distance}<=2147483647),QUOTIENT({distance},7),#VALUE!)";
            var weeks = $"INT(({end}-({MinGregorianSerial}))/7)-INT(({start}-({MinGregorianSerial}))/7)";
            var calendar = $"IF(MAX({start},{end})<2147483647+({MinGregorianSerial}),{weeks},#VALUE!)";
            value = $"IF({mode}=0,{interval},{calendar})";
        }
        else
        {
            var first = CalendarParts("a", start);
            var last = CalendarParts("b", end);
            var years = scope.Bind("y", $"{last.Year}-{first.Year}");
            var months = scope.Bind("m", $"12*{years}+{last.Month}-{first.Month}");
            var sign = scope.Bind("d", $"SIGN({distance})");
            var elapsedMonths = scope.Bind("f", $"{months}-{sign}*({sign}*({first.Day}-{last.Day})>0)");
            var elapsed = call.Name == CalcYears ? $"QUOTIENT({elapsedMonths},12)" : elapsedMonths;
            var calendar = call.Name == CalcYears ? years : months;
            var domain = $"AND(MIN({start},{end})>={MinGregorianSerial},MAX({start},{end})<={MaxDateSerial})";
            value = $"IF({domain},IF({mode}=0,{elapsed},{calendar}),#VALUE!)";
        }

        // Calc evaluates expressions in source order before the add-in reads
        // and coerces its arguments from right to left.
        var result = $"IF({validMode},{value},#VALUE!)";
        foreach (var operand in new[] { start, end, mode })
        { result = $"IF(ISERROR({operand}),{operand},{result})"; }
        var inputs = new[] { startInput, endInput, modeInput };
        for (var index = inputs.Length - 1; index >= 0; index--)
        {
            var argument = operands[index].Argument;
            var (first, last) = Unwrap(argument);
            var token = tokens[first];
            var single = last == first + 1;
            if (single && (token.ScalarCell || IsError(token.Text))) { continue; }
            var input = inputs[index];
            var failed = $"ISERROR({input})";
            if (token.MayReturnReference)
            { failed = $"IF({failed},NOT(IFERROR({CalendarReferenceTest(argument)},FALSE())),FALSE())"; }
            result = $"IF({failed},{input},{result})";
        }
        var formula = scope.Finish(call, result);
        CheckNesting(formula, call.Name);
        return formula;

        (string Year, string Month, string Day) CalendarParts(string stem, string day)
        {
            var (native, cycles) = BindCalcCalendarDate(scope, stem, day);
            return (scope.Bind(stem + "y", $"YEAR({native})+400*{cycles}"),
                scope.Bind(stem + "m", $"MONTH({native})"), scope.Bind(stem + "d", $"DAY({native})"));
        }
    }

    private static (string Date, string Cycles) BindCalcCalendarDate(LetScope scope, string stem, string day)
    {
        var cycles = scope.Bind(stem + "c", GregorianCycles(day));
        var date = scope.Bind(stem + "n", $"{day}-{GregorianCycleDays}*{cycles}");
        return (date, cycles);
    }

    private (string Value, string Input) BindCalcCalendarInteger(LetScope scope, string stem, (int Start, int End) argument, LetOperand? arithmetic)
    {
        var raw = scope.Bind(stem + "r", Argument(argument), arithmetic ?? GeneratedLetOperand(argument));
        var serial = arithmetic is not null || IsNumericOperand(argument) ? raw : BindCalcCalendarSerial(scope, stem, raw);
        var whole = scope.Bind(stem + "w", $"TRUNC({ApproximateDateSerial(serial)})");
        return (scope.Bind(stem + "i", $"IF(AND({whole}>=-2147483648,{whole}<=2147483647),{whole},#VALUE!)"), raw);
    }

    private bool InCalendarDifference()
        => frames.Exists(static frame => frame.Mapped is { } call && IsCalendarDifference(call.Name));

    private string? CalendarConditionalReference(MappedCall call)
    {
        if (call.Name is "IFERROR" or "IFNA" && call.Arguments.Count == 2)
        {
            // Excel reads IFERROR as a value even when a selected branch is a cell.
            var first = call.Arguments[0];
            if (first.Start == first.End) { return "FALSE()"; }
            var isError = call.Name == "IFNA" ? "ISNA" : "ISERROR";
            return $"IF({isError}({Argument(first)}),{CalendarReferenceTest(call.Arguments[1])},{CalendarReferenceTest(first)})";
        }
        if (call.Name == "IF" && call.Arguments.Count is 2 or 3)
        {
            var otherwise = call.Arguments.Count == 3 ? CalendarReferenceTest(call.Arguments[2]) : "FALSE()";
            return $"IF({Argument(call.Arguments[0])},{CalendarReferenceTest(call.Arguments[1])},{otherwise})";
        }
        if (call.Name == "CHOOSE" && call.Arguments.Count >= 2)
        {
            var choices = string.Join(',', call.Arguments.Skip(1).Select(CalendarReferenceTest));
            return $"CHOOSE({Argument(call.Arguments[0])},{choices})";
        }
        return null;
    }

    private string CalendarReferenceTest((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        if (first == last) { return "FALSE()"; }
        var token = tokens[first];
        if (last == first + 1 && token.ScalarCell) { return "TRUE()"; }
        if (!token.MayReturnReference) { return "FALSE()"; }
        return last == first + 1 && token.ReferenceTest is { } test ? test : $"ISREF({Argument(argument)})";
    }

    private static string BindCalcCalendarSerial(LetScope scope, string stem, string raw)
    {
        var clean = scope.Bind(stem + "t", $"TRIM({raw})");
        var iso = scope.Bind(stem + "z", $"AND(LEN({clean})>=10,MID({clean},5,1)=\"-\",MID({clean},8,1)=\"-\"," +
            $"OR(LEN({clean})=10,MID({clean},11,1)=\" \",MID({clean},11,1)=\"T\"))");
        var year = scope.Bind(stem + "y", $"LEFT({clean},4)*1");
        var month = scope.Bind(stem + "m", $"MID({clean},6,2)*1");
        var day = scope.Bind(stem + "d", $"MID({clean},9,2)*1");
        var (date, valid) = BindCivilDate(scope, year, month, day, stem);
        var clock = $"IF(LEN({clean})=10,0,MID({clean},12,LEN({clean}))*1)";
        var text = $"IF({clean}=\"TRUE\",1,IF({clean}=\"FALSE\",0," +
            $"IF({iso},IF({valid},{date}+{clock},#VALUE!),IF({clean}=\"\",#VALUE!,{raw}*1))))";
        return scope.Bind(stem + "v", $"IF(ISTEXT({raw}),{text},{raw}*1)");
    }
}
