using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string GregorianCycleDays = "146097";
    private const string MinDateSerial = "-115858";
    private const string MaxDateSerial = "2958465";

    private string? CompileDate(MappedCall call)
    {
        RequireArguments(call, 3);
        if (!DateCalendarSupported)
        { return UnsupportedReference("DATE requires a qualified null year and the default 1899-12-30 epoch; this formula is omitted."); }
        if (!ScalarArguments(call)) { return null; }
        // Dots are outside the admitted source-name grammar, so these lexical LET
        // parameters cannot capture authored or unresolved source identifiers.
        var scope = CalendarScope(call, "Date");
        var prefix = scope.Prefix;
        BindCalendarOperand(scope, "rawYear", call.Arguments[0]);
        BindCalendarOperand(scope, "rawMonth", call.Arguments[1]);
        BindCalendarOperand(scope, "rawDay", call.Arguments[2]);
        Coerce("year", "rawYear"); Coerce("month", "rawMonth"); Coerce("day", "rawDay");
        var y = prefix + "year"; var m = prefix + "month"; var d = prefix + "day";
        scope.Bind("expandedYear", ExpandCalendarYear(y, $"{y}<100"));
        scope.Bind("normalizedYear", prefix + "expandedYear+INT((" + m + "-1)/12)");
        scope.Bind("cycles", "INT((" + prefix + "normalizedYear-2000)/400)");
        // Gregorian 400-year cycles contain exactly 146097 days. The only native
        // DATE call stays in 2000..2399, avoiding Excel's small-year and 1900 rules.
        scope.Bind("serial", "DATE(2000+MOD(" + prefix + "normalizedYear-2000,400),MOD(" + m + "-1,12)+1,1)+" + GregorianCycleDays + "*"
            + prefix + "cycles+" + d + "-1");
        // Input errors retain their identity before calendar-domain errors are handled.
        var output = new StringBuilder("IF(ISERROR(").Append(y).Append("),").Append(y)
            .Append(",IF(ISERROR(").Append(m).Append("),").Append(m)
            .Append(",IF(ISERROR(").Append(d).Append("),").Append(d)
            .Append(",IF(").Append(y).Append("<0,#VALUE!,IFERROR(");
        output.Append("IF(AND(").Append(prefix).Append("serial>=").Append(MinDateSerial).Append(',').Append(prefix).Append("serial<=").Append(MaxDateSerial).Append("),")
            .Append(prefix).Append("serial,#VALUE!),#VALUE!)))))");
        var result = scope.Finish(call, output.ToString());
        CheckNesting(result, call.Name);
        return result;

        void Coerce(string name, string raw) => scope.Bind(name, TruncateCalendarInteger(prefix + raw));
    }

    private string ExpandCalendarYear(string year, string shortYear)
    {
        var century = (NullYear - NullYear % 100).ToString(CultureInfo.InvariantCulture);
        var cutoff = (NullYear % 100).ToString(CultureInfo.InvariantCulture);
        return $"IF({shortYear},{century}+{year}+IF({year}<{cutoff},100,0),{year})";
    }

    // Unlike a blank cell, an empty text value is not an integer.
    private static string TruncateCalendarInteger(string raw) => RoundCalendarInteger(raw, "TRUNC");

    private static string RoundCalendarInteger(string raw, string rounding)
        => $"IF(ISTEXT({raw}),IF({raw}=\"\",#VALUE!,{rounding}({raw})),{rounding}({raw}))";
}
