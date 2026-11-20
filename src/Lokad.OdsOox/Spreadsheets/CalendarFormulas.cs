using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string MinGregorianSerial = "-693593"; // 0001-01-01

    private static string GregorianCycles(string day) => "INT((" + day + "-36586)/" + GregorianCycleDays + ")";

    private string? CompileCalendarPart(MappedCall call)
    {
        var weekday = call.Name == "WEEKDAY";
        if (call.Arguments.Count < 1 || call.Arguments.Count > (weekday || call.Name == "WEEKNUM" ? 2 : 1) || call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        if (!DateCalendarSupported || NullYear != 1930)
        { return UnsupportedReference("Calendar extraction requires the default epoch and qualified default text-year window; this formula is omitted."); }
        if (!ScalarArguments(call)) { return null; }
        const string prefix = "_xlpm.OdsOox.Calendar.";
        var output = new StringBuilder("_xlfn.LET(");
        AppendDateParamBindings(output, prefix, Argument(call.Arguments[0]));
        // SIGN of the retained remainder avoids approximate native INT/comparisons
        // moving a fractional serial across midnight, including negative serials.
        Bind("whole", "QUOTIENT(" + prefix + "number,1)+MIN(0,SIGN(" + prefix + "number-QUOTIENT(" + prefix + "number,1)))");
        if (weekday)
        {
            Bind("rawMode", call.Arguments.Count == 1 ? "1" : call.Arguments[1].Start == call.Arguments[1].End ? "0" : Argument(call.Arguments[1]));
            Bind("mode", "QUOTIENT(" + prefix + "rawMode*1,1)");
            BindSignificand();
            // 2^32 = 4 mod 7; powers of two repeat every three exponents mod 7.
            // Only small exact integers reach native MOD, even for huge serials.
            Bind("residue", "MOD(((" + prefix + "high-7*QUOTIENT(" + prefix + "high,7))*4+" + prefix + "low-7*QUOTIENT(" + prefix + "low,7))*POWER(2,MOD(" + prefix + "power,3)),7)");
            Bind("monday", "MOD(SIGN(" + prefix + "whole)*" + prefix + "residue+5,7)");
            Bind("result", "IF(" + prefix + "mode=3," + prefix + "monday,IF(OR(" + prefix + "mode=1," + prefix + "mode=17),MOD(" + prefix + "monday+1,7)+1,IF(" + prefix + "mode=2," + prefix + "monday+1,IF(AND(" + prefix + "mode>=11," + prefix + "mode<=16),MOD(" + prefix + "monday-" + prefix + "mode+11,7)+1,#VALUE!))))");
            output.Append("IF(ISERROR(").Append(prefix).Append("number),").Append(prefix).Append("number,IF(ISERROR(").Append(prefix).Append("mode),").Append(prefix).Append("mode,IF(").Append(prefix).Append("iso,IF(").Append(prefix).Append("year=0,#VALUE!,").Append(prefix).Append("result),").Append(prefix).Append("result))))");
            var weekdayFormula = output.ToString(); CheckNesting(weekdayFormula, call.Name); return weekdayFormula;
        }
        if (call.Name is "WEEKNUM" or "ISOWEEKNUM")
        {
            BindSignificand();
            // Reduce the exact integer significand and its binary exponent modulo
            // the Gregorian 400-year cycle. No huge quotient reaches native MOD.
            // 2^32 = 7690 mod 146097; all modular products stay below 2^35.
            Bind("wordResidue", "MOD((" + prefix + "high-146097*QUOTIENT(" + prefix + "high,146097))*7690+" + prefix + "low-146097*QUOTIENT(" + prefix + "low,146097),146097)");
            long factor = 2; var previous = "1";
            // Ten bits cover the exponent of every finite binary64 significand.
            for (var bit = 0; bit < 10; bit++)
            {
                var name = "powerResidue" + bit.ToString(CultureInfo.InvariantCulture);
                Bind(name, "MOD(" + previous + "*IF(MOD(QUOTIENT(" + prefix + "power," + (1 << bit).ToString(CultureInfo.InvariantCulture) + "),2)=1," + factor.ToString(CultureInfo.InvariantCulture) + ",1),146097)");
                previous = prefix + name; factor = factor * factor % 146097;
            }
            Bind("residue", "MOD(" + prefix + "wordResidue*" + previous + ",146097)");
            Bind("shifted", "36586+MOD(SIGN(" + prefix + "whole)*" + prefix + "residue-36586,146097)");
            Bind("thursday", prefix + "shifted+3-MOD(" + prefix + "shifted+5,7)");
            Bind("isoWeek", "QUOTIENT(" + prefix + "thursday-DATE(YEAR(" + prefix + "thursday),1,1),7)+1");
            var week = prefix + "isoWeek";
            if (call.Name == "WEEKNUM")
            {
                Bind("rawMode", call.Arguments.Count == 1 || call.Arguments[1].Start == call.Arguments[1].End ? "1" : Argument(call.Arguments[1]));
                Bind("mode", "QUOTIENT(" + prefix + "rawMode*1,1)"); var mode = prefix + "mode";
                Bind("january", "DATE(YEAR(" + prefix + "shifted),1,1)");
                Bind("firstDay", "IF(OR(" + mode + "=1," + mode + "=17),6,IF(" + mode + "=2,0," + mode + "-11))");
                Bind("ordinaryWeek", "QUOTIENT(" + prefix + "shifted-" + prefix + "january+MOD(" + prefix + "january+5-" + prefix + "firstDay,7),7)+1");
                // Calc can wrap a conventional December week into week 1. Compile
                // the January-1 rule explicitly; ISO modes use the week's Thursday.
                week = "IF(ISERROR(" + mode + ")," + mode + ",IF(OR(" + mode + "=1," + mode + "=2,AND(" + mode + ">=11," + mode + "<=17)," + mode + "=21," + mode + "=150),IF(OR(" + mode + "=21," + mode + "=150)," + prefix + "isoWeek," + prefix + "ordinaryWeek),#VALUE!))";
            }
            Bind("result", week);
            output.Append("IF(ISERROR(").Append(prefix).Append("number),").Append(prefix).Append("number,IF(").Append(prefix).Append("iso,IF(").Append(prefix).Append("year=0,#VALUE!,").Append(prefix).Append("result),").Append(prefix).Append("result)))");
            var weekFormula = output.ToString(); CheckNesting(weekFormula, call.Name); return weekFormula;
        }
        Bind("cycles", GregorianCycles(prefix + "whole"));
        Bind("shifted", prefix + "whole-" + GregorianCycleDays + "*" + prefix + "cycles");
        // The inverse cycle keeps native extraction within 2000-03-01..2400-02-29,
        // avoiding both negative-date rejection and the fictitious 1900 leap day.
        var result = call.Name + "(" + prefix + "shifted)" + (call.Name == "YEAR" ? "+400*" + prefix + "cycles" : "");
        output.Append("IF(ISERROR(").Append(prefix).Append("number),").Append(prefix).Append("number,IF(AND(")
            .Append(prefix).Append("whole>=").Append(MinDateSerial).Append(',').Append(prefix).Append("whole<=").Append(MaxDateSerial).Append("),")
            .Append(result).Append(",#VALUE!)))");
        var formula = output.ToString(); CheckNesting(formula, call.Name); return formula;
        void BindSignificand()
        {
            Bind("absolute", "IF(" + prefix + "whole<0,-" + prefix + "whole," + prefix + "whole)");
            // Scaling by a power of two is exact. The two-bit margin tolerates LOG
            // rounding at binade boundaries while keeping an integer significand.
            Bind("power", "IF(" + prefix + "absolute<18014398509481984,0,QUOTIENT(LOG(" + prefix + "absolute,2),1)-54)");
            Bind("significand", prefix + "absolute/POWER(2," + prefix + "power)");
            Bind("upper", "QUOTIENT(" + prefix + "significand,4294967296)");
            Bind("lower", prefix + "significand-" + prefix + "upper*4294967296");
            // A consumer may round a quotient just below an integer upwards.
            // The retained signed remainder corrects that single-word boundary.
            Bind("correction", "MIN(0,SIGN(" + prefix + "lower))");
            Bind("high", prefix + "upper+" + prefix + "correction");
            Bind("low", prefix + "lower-4294967296*" + prefix + "correction");
        }
        void Bind(string name, string expression) => output.Append(prefix).Append(name).Append(',').Append(expression).Append(',');
    }

    private string? CompileDays(MappedCall call)
    {
        RequireArguments(call, 2);
        if (!DateCalendarSupported || NullYear != 1930)
        { return UnsupportedReference("DAYS requires the default epoch and qualified default text-year window; this formula is omitted."); }
        if (!ScalarArguments(call)) { return null; }

        // DateParam keeps numeric serials intact and extracts the date from text.
        const string end = "_xlpm.OdsOox.End.";
        const string start = "_xlpm.OdsOox.Start.";
        var endArgument = call.Arguments[0];
        var startArgument = call.Arguments[1];
        var endExpression = Argument(endArgument);
        var startExpression = Argument(startArgument);
        var endNumeric = IsNumericOperand(endArgument);
        var startNumeric = IsNumericOperand(startArgument);
        string formula;
        if (endNumeric || startNumeric)
        {
            // Keep numeric expressions outside the coercion LET. This also lets
            // Calc evaluate a DATE operand with its own LET bindings.
            if (!endNumeric) { endExpression = Coerce(end, endExpression); }
            if (!startNumeric) { startExpression = Coerce(start, startExpression); }
            formula = "((" + endExpression + ")-(" + startExpression + "))";
        }
        else
        {
            var output = new StringBuilder("_xlfn.LET(");
            AppendOperand(output, end, endExpression);
            AppendOperand(output, start, startExpression);
            formula = output.Append("IF(ISERROR(").Append(end).Append("serial),").Append(end).Append("serial,")
                .Append(end).Append("serial-").Append(start).Append("serial))").ToString();
        }
        CheckNesting(formula, call.Name);
        return formula;

        static string Coerce(string prefix, string argument)
        {
            var output = new StringBuilder("_xlfn.LET(");
            AppendOperand(output, prefix, argument);
            return output.Append(prefix).Append("serial)").ToString();
        }

        static void AppendOperand(StringBuilder output, string prefix, string argument)
        {
            AppendDateParamBindings(output, prefix, argument);
            output.Append(prefix).Append("serial,IF(ISTEXT(").Append(prefix).Append("raw),IF(")
                .Append(prefix).Append("iso,IF(").Append(prefix).Append("year=0,#VALUE!,").Append(prefix)
                .Append("number),").Append(prefix).Append("number),").Append(prefix).Append("number),");
        }
    }

    private string? CompileMonthOffset(MappedCall call)
    {
        RequireArguments(call, 2);
        var start = call.Arguments[0];
        var numeric = IsNumericOperand(start);
        if (!DateCalendarSupported || !numeric && NullYear != 1930)
        { return UnsupportedReference("Month offsets require the default epoch and, for dates that can be text, the default text-year window; this formula is omitted."); }
        if (!ScalarArguments(call)) { return null; }

        var scope = CalendarScope(call, "MonthShift");
        var prefix = scope.Prefix;
        if (numeric) { BindCalendarOperand(scope, "number", start); }
        else
        {
            BindCalendarOperand(scope, "raw", start);
            BindDateParameter(prefix, (name, value) => scope.Bind(name, value));
        }
        scope.Bind("startDay", "TRUNC(" + prefix + "number)");
        BindCalendarOperand(scope, "rawMonths", call.Arguments[1]);
        scope.Bind("months", TruncateCalendarInteger(prefix + "rawMonths"));
        var day = prefix + "startDay";
        var months = prefix + "months";

        // Move the start into 2000-03..2400-02 and use only the remaining
        // months of the offset there. Gregorian cycles preserve end-of-month
        // clipping, including February, and avoid Excel's fictitious leap day.
        scope.Bind("startCycles", GregorianCycles(day));
        scope.Bind("offsetCycles", "INT(" + months + "/4800)");
        var startCycles = prefix + "startCycles";
        var offsetCycles = prefix + "offsetCycles";
        scope.Bind("serial", call.Name + "(" + day + "-" + GregorianCycleDays + "*" + startCycles
            + "," + months + "-4800*" + offsetCycles + ")+" + GregorianCycleDays + "*(" + startCycles + "+" + offsetCycles + ")");
        var serial = prefix + "serial";
        var result = new StringBuilder("IF(ISERROR(").Append(day).Append("),").Append(day)
            .Append(",IF(ISERROR(").Append(months).Append("),").Append(months)
            .Append(",IFERROR(IF(AND(").Append(day).Append(">=").Append(MinGregorianSerial)
            .Append(',').Append(day).Append("<=").Append(MaxDateSerial)
            .Append(',').Append(serial).Append(">=").Append(MinGregorianSerial).Append(',')
            .Append(serial).Append("<=").Append(MaxDateSerial).Append("),").Append(serial)
            .Append(",#VALUE!),#VALUE!)))").ToString();
        var formula = scope.Finish(call, result);
        CheckNesting(formula, call.Name);
        return formula;
    }

    private bool IsNumericOperand((int Start, int End) argument)
    {
        var (first, last, _, _) = UnwrapSignedOperand(argument);
        // A known error also bypasses DateParam. The consuming operation still
        // receives the same error at the authored operand position.
        return last == first + 1 && (tokens[first].Numeric || IsError(tokens[first].Text))
            || last == first + 2 && tokens[first].Text == "NA(" && tokens[first + 1].Text == ")";
    }

    private static void AppendDateParamBindings(StringBuilder output, string prefix, string argument)
    {
        output.Append(prefix).Append("raw,").Append(argument).Append(',');
        BindDateParameter(prefix, (name, expression) => output.Append(prefix).Append(name).Append(',').Append(expression).Append(','));
    }

    private static void BindDateParameter(string prefix, Action<string, string> bind)
    {
        bind("clean", "IF(ISTEXT(" + prefix + "raw),TRIM(" + prefix + "raw)," + prefix + "raw)");
        var iso = new StringBuilder("AND(LEN(" + prefix + "clean)>=10,OR(LEN(" + prefix + "clean)=10,MID(" + prefix + "clean,11,1)=\" \",MID(" + prefix + "clean,11,1)=\"T\"),MID(" + prefix + "clean,5,1)=\"-\",MID(" + prefix + "clean,8,1)=\"-\"");
        foreach (var position in new[] { "1", "2", "3", "4", "6", "7", "9", "10" })
        { iso.Append(",ISNUMBER(FIND(MID(").Append(prefix).Append("clean,").Append(position).Append(",1),\"0123456789\"))"); }
        iso.Append(')'); bind("iso", iso.ToString());
        bind("year", "LEFT(" + prefix + "clean,4)*1");
        bind("baseYear", "2000+MOD(" + prefix + "year-2000,400)");
        // Parse ISO date/time text in the same safe Gregorian cycle.
        bind("parsedDate", "DATEVALUE(IF(" + prefix + "iso," + prefix + "baseYear&MID(" + prefix + "clean,5,6)&IF(MID(" + prefix + "clean,11,1)=\"T\",\" \"&MID(" + prefix + "clean,12,LEN(" + prefix + "clean)),MID(" + prefix + "clean,11,LEN(" + prefix + "clean)))," + prefix + "clean))");
        // Native text parsing can round fractional seconds into the following day.
        // Retain its validation, then remove that irrelevant fraction before parsing
        // the date again. Extended whole hours still contribute their full days.
        bind("point", "IFERROR(FIND(\".\"," + prefix + "clean,12),LEN(" + prefix + "clean)+1)");
        bind("preciseDate", "IF(AND(" + prefix + "iso,NOT(ISERROR(" + prefix + "parsedDate))," + prefix + "point<=LEN(" + prefix + "clean)),DATEVALUE(" + prefix + "baseYear&MID(" + prefix + "clean,5,6)&\" \"&MID(" + prefix + "clean,12," + prefix + "point-12))," + prefix + "parsedDate)");
        bind("isoSerial", prefix + "preciseDate+" + GregorianCycleDays + "*INT((" + prefix + "year-2000)/400)");
        // Excel text dates before March 1900 differ from the ODF Gregorian serials.
        // Numeric text is a separate extension and keeps its literal serial value.
        bind("number", "IF(ISTEXT(" + prefix + "raw),IF(" + prefix + "clean=\"\",#VALUE!,IF(" + prefix + "iso," + prefix + "isoSerial,IF(ISERROR(" + prefix + "parsedDate)," + prefix + "clean*1,IF(" + prefix + "parsedDate=60,#VALUE!," + prefix + "parsedDate+IF(" + prefix + "parsedDate<60,1,0)))))," + prefix + "raw*1)");
    }
}
