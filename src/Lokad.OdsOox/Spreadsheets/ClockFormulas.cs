using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileCurrentDateTime(MappedCall call)
    {
        // The parser records empty parentheses as one empty argument range.
        if (call.Arguments.Count != 1 || call.Arguments[0].Start != call.Arguments[0].End) { Invalid(); }
        if (!DateCalendarSupported)
        { return UnsupportedReference("Current date and time formulas require supported date calculation settings; this formula is omitted."); }
        return call.Name + "()";
    }

    private string? CompileClock(MappedCall call)
    {
        if (call.Arguments.Count != 1 || call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }
        // Bind the authored expression once. Generated names cannot capture source names.
        const string prefix = "_xlpm.OdsOox.Clock.";
        var output = new StringBuilder("_xlfn.LET(");
        Bind("raw", Argument(call.Arguments[0]));
        Bind("clean", "IF(ISTEXT(" + prefix + "raw),TRIM(" + prefix + "raw)," + prefix + "raw)");
        Bind("time", prefix + "clean*1");
        if (call.Name == "HOUR")
        {
            Bind("fraction", prefix + "time-INT(" + prefix + "time)");
            Bind("clock", "IF(" + prefix + "fraction<0,1+" + prefix + "fraction," + prefix + "fraction)");
            // Excel INT may round up just below an integer. Wrap that negative remainder;
            // QUOTIENT retains a strict final floor. Tiny negative days can round to one.
            Bind("result", "IF(" + prefix + "clock=1,23,QUOTIENT(" + prefix + "clock*24,1))");
        }
        else
        {
            // Whole days contribute multiples of 3600 seconds. Remove them before
            // scaling, avoiding overflow and retaining the sign at negative half ties.
            Bind("fraction", prefix + "time-TRUNC(" + prefix + "time)");
            Bind("scaled", prefix + "fraction*86400");
            // Doubling is exact; only integers reach the final addition/division.
            // Native comparisons/ROUND can treat a value below a half tie as equal.
            Bind("ticks", "QUOTIENT(QUOTIENT(" + prefix + "scaled*2,1)+IF(" + prefix + "scaled<0,-1,1),2)");
            Bind("result", call.Name == "MINUTE" ? "QUOTIENT(MOD(" + prefix + "ticks,3600),60)" : "MOD(" + prefix + "ticks,60)");
        }
        Bind("iso", "IF(AND(MID(" + prefix + "clean,5,1)=\"-\",MID(" + prefix + "clean,8,1)=\"-\",MID(" + prefix + "clean,11,1)=\" \"),MID(" + prefix + "clean,12,LEN(" + prefix + "clean))," + prefix + "clean)");
        Bind("first", "FIND(\":\"," + prefix + "iso)");
        Bind("last", "IFERROR(FIND(\":\"," + prefix + "iso," + prefix + "first+1),LEN(" + prefix + "iso)+1)");
        Bind("hours", "LEFT(" + prefix + "iso," + prefix + "first-1)*1");
        Bind("minutes", "MID(" + prefix + "iso," + prefix + "first+1," + prefix + "last-" + prefix + "first-1)*1");
        Bind("seconds", "IF(" + prefix + "last>LEN(" + prefix + "iso),0,MID(" + prefix + "iso," + prefix + "last+1,LEN(" + prefix + "iso))*1)");
        Bind("valid", "IFERROR(AND(" + prefix + "hours>=0," + prefix + "hours=TRUNC(" + prefix + "hours)," + prefix
            + "minutes>=0," + prefix + "minutes<60," + prefix + "minutes=TRUNC(" + prefix + "minutes)," + prefix + "seconds>=0," + prefix + "seconds<60),FALSE)");
        if (call.Name != "HOUR")
        {
            Bind("roundedSecond", "QUOTIENT(QUOTIENT(" + prefix + "seconds*2,1)+1,2)");
        }
        // Read valid ISO fields directly, before a large day count can erase clock precision.
        var isoResult = call.Name switch
        {
            "HOUR" => "MOD(" + prefix + "hours,24)",
            "MINUTE" => "MOD(" + prefix + "minutes+QUOTIENT(" + prefix + "roundedSecond,60),60)",
            _ => "MOD(" + prefix + "roundedSecond,60)"
        };
        output.Append("IF(ISTEXT(").Append(prefix).Append("raw),IF(AND(NOT(ISERROR(").Append(prefix).Append("time)),")
            .Append(prefix).Append("valid),").Append(isoResult).Append(',').Append(prefix).Append("result),")
            .Append(prefix).Append("result))");
        var result = output.ToString();
        CheckNesting(result, call.Name);
        return result;

        void Bind(string name, string expression) => output.Append(prefix).Append(name).Append(',').Append(expression).Append(',');
    }
}
