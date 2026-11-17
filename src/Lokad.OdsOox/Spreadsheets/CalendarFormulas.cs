using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileCalendarPart(MappedCall call)
    {
        var weekday = call.Name == "WEEKDAY";
        if (call.Arguments.Count < 1 || call.Arguments.Count > (weekday ? 2 : 1) || call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        if (!DateCalendarSupported || NullYear != 1930)
        { return UnsupportedReference("Calendar extraction requires the default epoch and qualified default text-year window; this formula is omitted."); }
        if (!ScalarArguments(call)) { return null; }
        const string prefix = "_xlpm.OdsOox.Calendar.";
        var output = new StringBuilder("_xlfn.LET(");
        Bind("raw", Argument(call.Arguments[0]));
        Bind("clean", "IF(ISTEXT(" + prefix + "raw),TRIM(" + prefix + "raw)," + prefix + "raw)");
        var iso = new StringBuilder("AND(LEN(" + prefix + "clean)>=10,OR(LEN(" + prefix + "clean)=10,MID(" + prefix + "clean,11,1)=\" \",MID(" + prefix + "clean,11,1)=\"T\"),MID(" + prefix + "clean,5,1)=\"-\",MID(" + prefix + "clean,8,1)=\"-\"");
        foreach (var position in new[] { "1", "2", "3", "4", "6", "7", "9", "10" })
        { iso.Append(",ISNUMBER(FIND(MID(").Append(prefix).Append("clean,").Append(position).Append(",1),\"0123456789\"))"); }
        iso.Append(')'); Bind("iso", iso.ToString());
        Bind("year", "LEFT(" + prefix + "clean,4)*1");
        Bind("baseYear", "2000+MOD(" + prefix + "year-2000,400)");
        // Parse ISO date/time text in the same safe Gregorian cycle.
        Bind("parsedDate", "DATEVALUE(IF(" + prefix + "iso," + prefix + "baseYear&MID(" + prefix + "clean,5,6)&IF(MID(" + prefix + "clean,11,1)=\"T\",\" \"&MID(" + prefix + "clean,12,LEN(" + prefix + "clean)),MID(" + prefix + "clean,11,LEN(" + prefix + "clean)))," + prefix + "clean))");
        // Native text parsing can round fractional seconds into the following day.
        // Retain its validation, then remove that irrelevant fraction before parsing
        // the date again. Extended whole hours still contribute their full days.
        Bind("point", "IFERROR(FIND(\".\"," + prefix + "clean,12),LEN(" + prefix + "clean)+1)");
        Bind("preciseDate", "IF(AND(" + prefix + "iso,NOT(ISERROR(" + prefix + "parsedDate))," + prefix + "point<=LEN(" + prefix + "clean)),DATEVALUE(" + prefix + "baseYear&MID(" + prefix + "clean,5,6)&\" \"&MID(" + prefix + "clean,12," + prefix + "point-12))," + prefix + "parsedDate)");
        Bind("isoSerial", prefix + "preciseDate+" + GregorianCycleDays + "*INT((" + prefix + "year-2000)/400)");
        // Excel text dates before March 1900 differ from the ODF Gregorian serials.
        // Numeric text is a separate extension and keeps its literal serial value.
        Bind("number", "IF(ISTEXT(" + prefix + "raw),IF(" + prefix + "clean=\"\",#VALUE!,IF(" + prefix + "iso," + prefix + "isoSerial,IF(ISERROR(" + prefix + "parsedDate)," + prefix + "clean*1,IF(" + prefix + "parsedDate=60,#VALUE!," + prefix + "parsedDate+IF(" + prefix + "parsedDate<60,1,0)))))," + prefix + "raw*1)");
        // SIGN of the retained remainder avoids approximate native INT/comparisons
        // moving a fractional serial across midnight, including negative serials.
        Bind("whole", "QUOTIENT(" + prefix + "number,1)+MIN(0,SIGN(" + prefix + "number-QUOTIENT(" + prefix + "number,1)))");
        if (weekday)
        {
            Bind("rawMode", call.Arguments.Count == 1 ? "1" : call.Arguments[1].Start == call.Arguments[1].End ? "0" : Argument(call.Arguments[1]));
            Bind("mode", "QUOTIENT(" + prefix + "rawMode*1,1)");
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
            // 2^32 = 4 mod 7; powers of two repeat every three exponents mod 7.
            // Only small exact integers reach native MOD, even for huge serials.
            Bind("residue", "MOD(((" + prefix + "high-7*QUOTIENT(" + prefix + "high,7))*4+" + prefix + "low-7*QUOTIENT(" + prefix + "low,7))*POWER(2,MOD(" + prefix + "power,3)),7)");
            Bind("monday", "MOD(SIGN(" + prefix + "whole)*" + prefix + "residue+5,7)");
            Bind("result", "IF(" + prefix + "mode=3," + prefix + "monday,IF(OR(" + prefix + "mode=1," + prefix + "mode=17),MOD(" + prefix + "monday+1,7)+1,IF(" + prefix + "mode=2," + prefix + "monday+1,IF(AND(" + prefix + "mode>=11," + prefix + "mode<=16),MOD(" + prefix + "monday-" + prefix + "mode+11,7)+1,#VALUE!))))");
            output.Append("IF(ISERROR(").Append(prefix).Append("number),").Append(prefix).Append("number,IF(ISERROR(").Append(prefix).Append("mode),").Append(prefix).Append("mode,IF(").Append(prefix).Append("iso,IF(").Append(prefix).Append("year=0,#VALUE!,").Append(prefix).Append("result),").Append(prefix).Append("result))))");
            var weekdayFormula = output.ToString(); CheckNesting(weekdayFormula, call.Name); return weekdayFormula;
        }
        Bind("cycles", "INT((" + prefix + "whole-36586)/" + GregorianCycleDays + ")");
        Bind("shifted", prefix + "whole-" + GregorianCycleDays + "*" + prefix + "cycles");
        // The inverse cycle keeps native extraction within 2000-03-01..2400-02-29,
        // avoiding both negative-date rejection and the fictitious 1900 leap day.
        var result = call.Name + "(" + prefix + "shifted)" + (call.Name == "YEAR" ? "+400*" + prefix + "cycles" : "");
        output.Append("IF(ISERROR(").Append(prefix).Append("number),").Append(prefix).Append("number,IF(AND(")
            .Append(prefix).Append("whole>=").Append(MinDateSerial).Append(',').Append(prefix).Append("whole<=").Append(MaxDateSerial).Append("),")
            .Append(result).Append(",#VALUE!)))");
        var formula = output.ToString(); CheckNesting(formula, call.Name); return formula;
        void Bind(string name, string expression) => output.Append(prefix).Append(name).Append(',').Append(expression).Append(',');
    }
}
