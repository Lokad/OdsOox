namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string CalcWeeks = "ORG.OPENOFFICE.WEEKS";
    private const string CalcMonths = "ORG.OPENOFFICE.MONTHS";
    private const string CalcYears = "ORG.OPENOFFICE.YEARS";

    private static bool IsCalendarDifference(string name) => name is CalcWeeks or CalcMonths or CalcYears;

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
        var mode = BindInteger("k.", operands[2]);
        var end = BindInteger("e.", operands[1]);
        var start = BindInteger("s.", operands[0]);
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

        // Calc reads the arguments from right to left and validates the mode
        // only after all three inputs have been converted to integers.
        var result = $"IF({validMode},{value},#VALUE!)";
        foreach (var operand in new[] { start, end, mode })
        { result = $"IF(ISERROR({operand}),{operand},{result})"; }
        var formula = scope.Finish(call, result);
        CheckNesting(formula, call.Name);
        return formula;

        string BindInteger(string stem, ((int Start, int End) Argument, LetOperand? Arithmetic) operand)
        {
            var (argument, arithmetic) = operand;
            var raw = scope.Bind(stem + "r", Argument(argument), arithmetic ?? GeneratedLetOperand(argument));
            var serial = arithmetic is not null || IsNumericOperand(argument) ? raw : BindCalendarDifferenceSerial(scope, stem, raw);
            var whole = scope.Bind(stem + "w", $"TRUNC({ApproximateDateSerial(serial)})");
            return scope.Bind(stem + "i", $"IF(AND({whole}>=-2147483648,{whole}<=2147483647),{whole},#VALUE!)");
        }

        (string Year, string Month, string Day) CalendarParts(string stem, string day)
        {
            var cycles = scope.Bind(stem + "c", GregorianCycles(day));
            var native = scope.Bind(stem + "n", $"{day}-{GregorianCycleDays}*{cycles}");
            return (scope.Bind(stem + "y", $"YEAR({native})+400*{cycles}"),
                scope.Bind(stem + "m", $"MONTH({native})"), scope.Bind(stem + "d", $"DAY({native})"));
        }
    }

    private static string BindCalendarDifferenceSerial(LetScope scope, string stem, string raw)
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
