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
        var (year, month, day) = ThreeArguments(call);
        if (!DateCalendarSupported)
        { return UnsupportedReference("DATE requires a qualified null year and the default 1899-12-30 epoch; this formula is omitted."); }
        if (!ScalarArguments(call)) { return null; }
        // Dots are outside the admitted source-name grammar, so these lexical LET
        // parameters cannot capture authored or unresolved source identifiers.
        const string prefix = "_xlpm.OdsOox.Date.";
        var output = new StringBuilder("_xlfn.LET(");
        Bind("rawYear", year); Bind("rawMonth", month); Bind("rawDay", day);
        Coerce("year", "rawYear"); Coerce("month", "rawMonth"); Coerce("day", "rawDay");
        var y = prefix + "year"; var m = prefix + "month"; var d = prefix + "day";
        var century = NullYear - NullYear % 100;
        Bind("expandedYear", "IF(" + y + "<100," + century.ToString(CultureInfo.InvariantCulture) + "+" + y
            + "+IF(" + y + "<" + (NullYear % 100).ToString(CultureInfo.InvariantCulture) + ",100,0)," + y + ")");
        Bind("normalizedYear", prefix + "expandedYear+INT((" + m + "-1)/12)");
        Bind("cycles", "INT((" + prefix + "normalizedYear-2000)/400)");
        // Gregorian 400-year cycles contain exactly 146097 days. The only native
        // DATE call stays in 2000..2399, avoiding Excel's small-year and 1900 rules.
        Bind("serial", "DATE(2000+MOD(" + prefix + "normalizedYear-2000,400),MOD(" + m + "-1,12)+1,1)+" + GregorianCycleDays + "*"
            + prefix + "cycles+" + d + "-1");
        // Input errors retain their identity before calendar-domain errors are handled.
        output.Append("IF(ISERROR(").Append(y).Append("),").Append(y)
            .Append(",IF(ISERROR(").Append(m).Append("),").Append(m)
            .Append(",IF(ISERROR(").Append(d).Append("),").Append(d)
            .Append(",IF(").Append(y).Append("<0,#VALUE!,IFERROR(");
        output.Append("IF(AND(").Append(prefix).Append("serial>=").Append(MinDateSerial).Append(',').Append(prefix).Append("serial<=").Append(MaxDateSerial).Append("),")
            .Append(prefix).Append("serial,#VALUE!),#VALUE!))))))");
        var result = output.ToString();
        CheckNesting(result, call.Name);
        return result;

        void Bind(string name, string value) => output.Append(prefix).Append(name).Append(',').Append(value).Append(',');
        void Coerce(string name, string raw) => Bind(name, TruncateCalendarInteger(prefix + raw));
    }

    // Unlike a blank cell, an empty text value is not an integer.
    private static string TruncateCalendarInteger(string raw)
        => "IF(ISTEXT(" + raw + "),IF(" + raw + "=\"\",#VALUE!,TRUNC(" + raw + ")),TRUNC(" + raw + "))";
}
