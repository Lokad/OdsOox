namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileDays360(MappedCall call)
    {
        if (call.Arguments.Count is < 2 or > 3 || call.Arguments[0].Start == call.Arguments[0].End
            || call.Arguments[1].Start == call.Arguments[1].End) { Invalid(); }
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
        var startSerial = BindSerial(startStem, call.Arguments[0], startNumeric);
        var endSerial = BindSerial(endStem, call.Arguments[1], endNumeric);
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

        string BindSerial(string stem, (int Start, int End) argument, bool numeric)
        {
            var prefix = scope.Prefix + stem;
            if (numeric)
            {
                BindCalendarOperand(scope, stem + "number", argument);
                return prefix + "number";
            }
            BindCalendarOperand(scope, stem + "raw", argument);
            BindDateParameter(prefix, (name, expression) => scope.Bind(stem + name, expression));
            scope.Bind(stem + "serial", $"IF({prefix}iso,IF({prefix}year=0,#VALUE!,{prefix}number),{prefix}number)");
            return prefix + "serial";
        }

        void BindParts(string stem, string serial)
        {
            var prefix = scope.Prefix + stem;
            var quotient = prefix + "q";
            scope.Bind(stem + "q", $"QUOTIENT({serial},1)");
            // Calc can round QUOTIENT across an integer and then round away
            // the difference. STANDARDIZE with unit deviation preserves its sign.
            scope.Bind(stem + "whole", $"{quotient}+SIGN({quotient})*MIN(0,SIGN(STANDARDIZE(ABS({serial}),ABS({quotient}),1)))");
            scope.Bind(stem + "cycles", GregorianCycles(prefix + "whole"));
            scope.Bind(stem + "shifted", $"{prefix}whole-{GregorianCycleDays}*{prefix}cycles");
            scope.Bind(stem + "month", $"MONTH({prefix}shifted)");
            scope.Bind(stem + "day", $"DAY({prefix}shifted)");
            scope.Bind(stem + "basis", $"(YEAR({prefix}shifted)+400*{prefix}cycles)*360+{prefix}month*30");
        }
    }
}
