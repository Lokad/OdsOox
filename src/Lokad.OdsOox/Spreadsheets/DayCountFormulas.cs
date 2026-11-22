namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileDateDif(MappedCall call)
    {
        RequireArguments(call, 3);
        if (!ScalarArguments(call)) { return null; }
        var start = call.Arguments[0];
        var end = call.Arguments[1];
        var startArithmetic = GeneratedLetArithmetic(start);
        var endArithmetic = GeneratedLetArithmetic(end);
        var startNumeric = IsNumericOperand(start) || startArithmetic is not null;
        var endNumeric = IsNumericOperand(end) || endArithmetic is not null;
        if (!DateCalendarSupported || !(startNumeric && endNumeric) && NullYear != 1930)
        { return UnsupportedReference("DATEDIF requires the default epoch and, for dates that can be text, the default text-year window; this formula is omitted."); }

        var scope = CalendarScope(call, "DateDif");
        var startSerial = BindDateSerial(scope, "s.", start, startNumeric, startArithmetic);
        var endSerial = BindDateSerial(scope, "e.", end, endNumeric, endArithmetic);
        BindCalendarOperand(scope, "u", call.Arguments[2]);
        var unit = Bind("k", $"LOWER({scope.Prefix}u)");
        var first = Bind("a", ApproximateDateFloor(startSerial));
        var last = Bind("b", ApproximateDateFloor(endSerial));
        var distance = Bind("n", $"{last}-{first}");
        // Shift each date into a safe native 400-year cycle. Roll anniversaries
        // and borrowed months within that cycle, preserving Gregorian overflow.
        var startCycle = Bind("ac", GregorianCycles(first));
        var endCycle = Bind("bc", GregorianCycles(last));
        var firstNative = Bind("an", $"{first}-{GregorianCycleDays}*{startCycle}");
        var lastNative = Bind("bn", $"{last}-{GregorianCycleDays}*{endCycle}");
        var firstMonth = Bind("am", $"MONTH({firstNative})");
        var lastMonth = Bind("bm", $"MONTH({lastNative})");
        var firstDay = Bind("ad", $"DAY({firstNative})");
        var lastDay = Bind("bd", $"DAY({lastNative})");
        var lastYear = Bind("by", $"YEAR({lastNative})");
        var years = Bind("y", $"{lastYear}-YEAR({firstNative})+400*({endCycle}-{startCycle})");
        var incompleteYear = Bind("iy", $"100*{lastMonth}+{lastDay}<100*{firstMonth}+{firstDay}");
        var months = Bind("m", $"12*{years}+{lastMonth}-{firstMonth}-({lastDay}<{firstDay})");
        var monthDays = $"IF({lastDay}>={firstDay},{lastDay}-{firstDay},{lastNative}-DATE({lastYear},{lastMonth}-1,{firstDay}))";
        var yearDays = $"{lastNative}-DATE({lastYear}-{incompleteYear},{firstMonth},{firstDay})";
        var calendar = Select("y", $"{years}-{incompleteYear}", Select("m", months,
            Select("ym", $"MOD({months},12)", Select("md", monthDays, Select("yd", yearDays, "#VALUE!")))));
        var domain = $"AND({first}>={MinGregorianSerial},{last}<={MaxDateSerial})";
        var byUnit = Select("d", distance, $"IF({domain},{calendar},#VALUE!)");
        var invalid = $"OR({distance}<0,{first}<-2147483648,{last}>2147483647)";
        var result = $"IF({invalid},#VALUE!,IF({distance}=0,0,{byUnit}))";
        var formula = scope.Finish(call, $"IF(ISERROR({unit}),{unit},IF(ISERROR({last}),{last},IF(ISERROR({first}),{first},{result})))");
        CheckNesting(formula, call.Name);
        return formula;

        string Bind(string name, string expression) => scope.Bind(name, expression);
        string Select(string code, string value, string otherwise) => $"IF(EXACT({unit},\"{code}\"),{value},{otherwise})";
    }

    private string? CompileDays360(MappedCall call)
    {
        RequireDayCountArguments(call);
        var startNumeric = IsNumericOperand(call.Arguments[0]);
        var endNumeric = IsNumericOperand(call.Arguments[1]);
        if (!DateCalendarSupported || !(startNumeric && endNumeric) && NullYear != 1930)
        { return UnsupportedReference("DAYS360 requires the default epoch and, for dates that can be text, the default text-year window; this formula is omitted."); }
        if (!ScalarArguments(call)) { return null; }

        // Two date parameters share the formula-length budget with their operands.
        var scope = CalendarScope(call, "Days360");
        const string startStem = "s.";
        const string endStem = "e.";
        var start = scope.Prefix + startStem;
        var end = scope.Prefix + endStem;
        var method = scope.Prefix + "method";
        var startSerial = BindDateSerial(scope, startStem, call.Arguments[0], startNumeric, null);
        var endSerial = BindDateSerial(scope, endStem, call.Arguments[1], endNumeric, null);
        if (call.Arguments.Count == 2 || call.Arguments[2].Start == call.Arguments[2].End)
        { scope.Bind("method", "0"); }
        else
        {
            BindCalendarOperand(scope, "rawMethod", call.Arguments[2]);
            var raw = scope.Prefix + "rawMethod";
            var clean = scope.Prefix + "cleanMethod";
            scope.Bind("cleanMethod", $"IF(ISTEXT({raw}),TRIM({raw}),{raw})");
            scope.Bind("method", $"IF({clean}=\"TRUE\",1,IF({clean}=\"FALSE\",0,SIGN({clean}*1)))");
        }
        BindParts(startStem, startSerial);
        BindParts(endStem, endSerial);

        // The U.S. rule adjusts the starting date and is deliberately directional.
        // For Europe, clipping both days and taking a signed difference is equivalent
        // to swapping reversed operands and negating the result.
        scope.Bind(startStem + "adjusted", $"IF(AND({method}=0,{start}month=2,DAY({start}shifted+1)=1),30,MIN({start}day,30))");
        scope.Bind(endStem + "adjusted", $"IF(AND({end}day=31,OR({method}<>0,{start}adjusted=30)),30,{end}day)");
        var difference = $"{end}basis-{start}basis+{end}adjusted-{start}adjusted";
        var domain = $"AND({start}whole>={MinGregorianSerial},{start}whole<={MaxDateSerial},{end}whole>={MinGregorianSerial},{end}whole<={MaxDateSerial})";
        var output = $"IF(ISERROR({startSerial}),{startSerial},IF(ISERROR({endSerial}),{endSerial},IF(ISERROR({method}),{method},"
            + $"IFERROR(IF({domain},{difference},#VALUE!),#VALUE!))))";
        var formula = scope.Finish(call, output);
        CheckNesting(formula, call.Name);
        return formula;

        void BindParts(string stem, string serial)
        {
            var prefix = scope.Prefix + stem;
            BindTruncatedDayCountOperand(scope, stem, serial);
            scope.Bind(stem + "cycles", GregorianCycles(prefix + "whole"));
            scope.Bind(stem + "shifted", $"{prefix}whole-{GregorianCycleDays}*{prefix}cycles");
            scope.Bind(stem + "month", $"MONTH({prefix}shifted)");
            scope.Bind(stem + "day", $"DAY({prefix}shifted)");
            scope.Bind(stem + "basis", $"(YEAR({prefix}shifted)+400*{prefix}cycles)*360+{prefix}month*30");
        }
    }

    private string? CompileYearFrac(MappedCall call)
    {
        RequireDayCountArguments(call);
        if (!ScalarArguments(call)) { return null; }
        var start = call.Arguments[0];
        var end = call.Arguments[1];
        var startArithmetic = GeneratedLetArithmetic(start);
        var endArithmetic = GeneratedLetArithmetic(end);
        var startNumeric = IsNumericOperand(start) || startArithmetic is not null;
        var endNumeric = IsNumericOperand(end) || endArithmetic is not null;
        if (!DateCalendarSupported || !(startNumeric && endNumeric) && NullYear != 1930)
        { return UnsupportedReference("YEARFRAC requires the default epoch and, for dates that can be text, the default text-year window; this formula is omitted."); }

        var scope = CalendarScope(call, "YearFrac");
        var prefix = scope.Prefix;
        var startSerial = BindDateSerial(scope, "s.", start, startNumeric, startArithmetic);
        var endSerial = BindDateSerial(scope, "e.", end, endNumeric, endArithmetic);
        // Calc's add-in rounds off binary noise before truncating date arguments.
        var startDay = Bind("s", $"TRUNC({ApproximateDateSerial(startSerial)})");
        var endDay = Bind("e", $"TRUNC({ApproximateDateSerial(endSerial)})");
        var basis = "0";
        if (call.Arguments.Count == 3 && call.Arguments[2].Start != call.Arguments[2].End)
        {
            BindCalendarOperand(scope, "r", call.Arguments[2]);
            var raw = prefix + "r";
            var clean = Bind("t", $"IF(ISTEXT({raw}),LOWER(TRIM({raw})),{raw})");
            var number = Bind("k", $"IF({raw}=\"\",0,IF(EXACT({clean},\"true\"),1,IF(EXACT({clean},\"false\"),0,IF({clean}=\"\",#VALUE!,{clean}*1))))");
            basis = BindTruncatedDayCountOperand(scope, "k.", number);
        }
        var firstDay = Bind("a", $"MIN({startDay},{endDay})");
        var lastDay = Bind("b", $"MAX({startDay},{endDay})");
        var first = CalendarParts("a", firstDay);
        var last = CalendarParts("b", lastDay);
        var days = Bind("n", $"{lastDay}-{firstDay}");

        var base360 = Bind("m", $"360*({last.Year}-{first.Year})+30*({last.Month}-{first.Month})");
        var firstFebruary = Bind("af", $"AND({first.Month}=2,DAY({first.Native}+1)=1)");
        var lastFebruary = $"AND({last.Month}=2,DAY({last.Native}+1)=1)";
        var usEnd = $"IF({first.Day}>=30,MIN({last.Day},30),IF(AND({firstFebruary},{lastFebruary}),30,{last.Day}))";
        var usDays = $"{base360}+{usEnd}-IF({firstFebruary},30,MIN({first.Day},30))";
        var europeanDays = $"{base360}+MIN({last.Day},30)-MIN({first.Day},30)";

        var years = Bind("y", $"{last.Year}-{first.Year}+1");
        var firstMonthDay = $"100*{first.Month}+{first.Day}";
        var lastMonthDay = $"100*{last.Month}+{last.Day}";
        var average = $"({years}*365+{LeapYearsThrough(last.Year)}-{LeapYearsThrough(first.Year + "-1")})/{years}";
        var leapStart = $"AND({first.Leap},OR({years}=1,{first.Month}<=2))";
        var leapEnd = $"AND({last.Leap},{lastMonthDay}>=229)";
        // Actual/actual uses the inclusive mean for long periods. Within one
        // leap year the denominator remains 366 even outside February.
        var actualYear = $"IF(OR({years}>2,AND({years}=2,{lastMonthDay}>{firstMonthDay})),{average},365+OR({leapStart},{leapEnd}))";
        var fraction = $"CHOOSE({basis}+1,({usDays})/360,{days}/{actualYear},{days}/360,{days}/365,({europeanDays})/360)";
        var valid = $"AND({basis}>=0,{basis}<=4,{firstDay}>={MinGregorianSerial},{lastDay}<={MaxDateSerial})";
        var result = $"IF({valid},{fraction},#VALUE!)";
        var formula = scope.Finish(call, $"IF(ISERROR({basis}),{basis},IF(ISERROR({endDay}),{endDay},IF(ISERROR({startDay}),{startDay},{result})))");
        CheckNesting(formula, call.Name);
        return formula;

        string Bind(string name, string expression) => scope.Bind(name, expression);

        (string Native, string Year, string Month, string Day, string Leap) CalendarParts(string stem, string day)
        {
            var cycles = Bind(stem + "c", GregorianCycles(day));
            var native = Bind(stem + "n", $"{day}-{GregorianCycleDays}*{cycles}");
            var year = Bind(stem + "y", $"YEAR({native})");
            return (native, Bind(stem + "g", $"{year}+400*{cycles}"), Bind(stem + "m", $"MONTH({native})"),
                Bind(stem + "d", $"DAY({native})"), Bind(stem + "l", $"DAY(DATE({year},3,0))=29"));
        }

        static string LeapYearsThrough(string year) => $"(QUOTIENT({year},4)-QUOTIENT({year},100)+QUOTIENT({year},400))";
    }

    private void RequireDayCountArguments(MappedCall call)
    {
        if (call.Arguments.Count is < 2 or > 3 || call.Arguments[0].Start == call.Arguments[0].End
            || call.Arguments[1].Start == call.Arguments[1].End) { Invalid(); }
    }

    private static string BindTruncatedDayCountOperand(LetScope scope, string stem, string serial)
    {
        var quotient = scope.Bind(stem + "q", $"QUOTIENT({serial},1)");
        // A reader can round the quotient across an integer. The sign of the
        // remainder, obtained with STANDARDIZE, corrects that boundary.
        return scope.Bind(stem + "whole", $"{quotient}+SIGN({quotient})*MIN(0,SIGN(STANDARDIZE(ABS({serial}),ABS({quotient}),1)))");
    }
}
