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
    private static bool IsEasterSunday(string name) => name is "EASTERSUNDAY" or "ORG.OPENOFFICE.EASTERSUNDAY";
    private static bool IsCalcCalendarAddIn(string name) => IsCalendarDifference(name) || IsCalendarSize(name) || IsEasterSunday(name);

    private string? CompileEasterSunday(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!ScalarArguments(call)) { return null; }
        if (!DateCalendarSupported)
        { return UnsupportedReference(call.Name + " requires a qualified null year and the default 1899-12-30 epoch; this formula is omitted."); }

        var scope = CalendarScope(call, "EasterSunday");
        var argument = call.Arguments[0];
        var arithmetic = GeneratedLetArithmetic(argument);
        var raw = scope.Bind("n.r", Argument(argument), arithmetic ?? GeneratedLetOperand(argument));
        var number = arithmetic is not null || IsNumericOperand(argument) ? raw : BindCalcCalendarSerial(scope, "n.", raw, pointwise: false);
        // No magnitude at or above 10000 can round into the supported year domain.
        var magnitude = scope.Bind("m", $"MIN(ABS({number}),10000)");
        var rounded = BindApproximateFloorOfBoundedMagnitude(scope, "r.", magnitude);
        var input = scope.Bind("n.i", $"SIGN({number})*{rounded}");
        var year = scope.Bind("y", ExpandCalendarYear(input, $"AND({input}>=0,{input}<100)"));
        var century = scope.Bind("b", $"INT({year}/100)");
        var yearInCentury = scope.Bind("c", $"MOD({year},100)");
        var golden = scope.Bind("g", $"MOD({year},19)");
        var epact = scope.Bind("h",
            $"MOD(19*{golden}+{century}-INT({century}/4)-INT(({century}-INT(({century}+8)/25)+1)/3)+15,30)");
        var weekday = scope.Bind("w", $"MOD(32+2*MOD({century},4)+2*INT({yearInCentury}/4)-{epact}-MOD({yearInCentury},4),7)");
        var offset = scope.Bind("d", $"{epact}+{weekday}-7*INT(({golden}+11*{epact}+22*{weekday})/451)");
        // Gregorian Easter is this many days after March 22. Move the native
        // DATE into 2000..2399 so Excel never sees a small year or February 1900.
        var serial = $"DATE(2000+MOD({year}-2000,400),3,22)+{GregorianCycleDays}*INT(({year}-2000)/400)+{offset}";
        var formula = scope.Finish(call, $"IF(ISERROR({year}),{year},IF(AND({year}>=1583,{year}<=9956),{serial},#VALUE!))");
        CheckNesting(formula, call.Name);
        return formula;
    }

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
            { failed = $"IF({failed},NOT(IFERROR({ReferenceSelectionTest(argument, includeAreas: false)},FALSE())),FALSE())"; }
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
        var serial = arithmetic is not null || IsNumericOperand(argument) ? raw : BindCalcCalendarSerial(scope, stem, raw, pointwise: false);
        var whole = scope.Bind(stem + "w", $"TRUNC({ApproximateDateSerial(serial)})");
        return (scope.Bind(stem + "i", $"IF(AND({whole}>=-2147483648,{whole}<=2147483647),{whole},#VALUE!)"), raw);
    }

    private static string BindCalcCalendarSerial(LetScope scope, string stem, string raw, bool pointwise)
    {
        var clean = scope.Bind(stem + "t", $"TRIM({raw})");
        var separator = DateCondition(pointwise, all: false, $"LEN({clean})=10", $"MID({clean},11,1)=\" \"", $"MID({clean},11,1)=\"T\"");
        var iso = scope.Bind(stem + "z", DateCondition(pointwise, all: true,
            $"LEN({clean})>=10", $"MID({clean},5,1)=\"-\"", $"MID({clean},8,1)=\"-\"", separator));
        var year = scope.Bind(stem + "y", $"LEFT({clean},4)*1");
        var month = scope.Bind(stem + "m", $"MID({clean},6,2)*1");
        var day = scope.Bind(stem + "d", $"MID({clean},9,2)*1");
        var (date, valid) = BindCivilDate(scope, year, month, day, stem, pointwise);
        var clock = $"IF(LEN({clean})=10,0,MID({clean},12,LEN({clean}))*1)";
        var text = $"IF({clean}=\"TRUE\",1,IF({clean}=\"FALSE\",0," +
            $"IF({iso},IF({valid},{date}+{clock},#VALUE!),IF({clean}=\"\",#VALUE!,{raw}*1))))";
        return scope.Bind(stem + "v", $"IF(ISTEXT({raw}),{text},{raw}*1)");
    }
}
