using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileDate(MappedCall call)
    {
        var (year, month, day) = ThreeArguments(call);
        if (!DateCalendarSupported)
        { return UnsupportedReference("DATE requires a qualified null year and the default 1899-12-30 epoch; this formula is omitted."); }
        foreach (var argument in call.Arguments)
        {
            var (start, end) = Unwrap(argument);
            if (end == start + 1 && tokens[start].Area is { } area && (area.First.Shape != 0 || area.Last.Shape != 0
                || area.First.Row != area.Last.Row || area.First.Column != area.Last.Column || !string.Equals(area.First.Sheet, area.Last.Sheet, StringComparison.OrdinalIgnoreCase)))
            { return UnsupportedReference("DATE arguments require scalar values; explicit area arguments have no qualified mapping."); }
        }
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
        Bind("serial", "DATE(2000+MOD(" + prefix + "normalizedYear-2000,400),MOD(" + m + "-1,12)+1,1)+146097*"
            + prefix + "cycles+" + d + "-1");
        // Input errors retain their identity before calendar-domain errors are handled.
        output.Append("IF(ISERROR(").Append(y).Append("),").Append(y)
            .Append(",IF(ISERROR(").Append(m).Append("),").Append(m)
            .Append(",IF(ISERROR(").Append(d).Append("),").Append(d)
            .Append(",IF(").Append(y).Append("<0,#VALUE!,IFERROR(");
        output.Append("IF(AND(").Append(prefix).Append("serial>=-115858,").Append(prefix).Append("serial<=2958465),")
            .Append(prefix).Append("serial,#VALUE!),#VALUE!))))))");
        var result = output.ToString();
        CheckNesting(result);
        return result;

        void Bind(string name, string value) => output.Append(prefix).Append(name).Append(',').Append(value).Append(',');
        void Coerce(string name, string raw)
        {
            var value = prefix + raw;
            // Unlike a blank cell, an empty text value is not an integer.
            Bind(name, "IF(ISTEXT(" + value + "),IF(" + value + "=\"\",#VALUE!,TRUNC(" + value + ")),TRUNC(" + value + "))");
        }
        void CheckNesting(string expression)
        {
            List<bool> groups = []; var nested = functions; var quoted = false; var text = false;
            for (var index = 0; index < expression.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var c = expression[index];
                if (!quoted && c == '"')
                { if (text && index + 1 < expression.Length && expression[index + 1] == '"') { index++; } else { text = !text; } }
                else if (!text && c == '\'')
                { if (quoted && index + 1 < expression.Length && expression[index + 1] == '\'') { index++; } else { quoted = !quoted; } }
                else if (!quoted && !text && c == '(')
                {
                    var function = index > 0 && (char.IsAsciiLetterOrDigit(expression[index - 1]) || expression[index - 1] is '_' or '.');
                    groups.Add(function);
                    if (function && ++nested > 64) { Limit("A translated DATE formula exceeds the XLSX 64-function nesting bound."); }
                }
                else if (!quoted && !text && c == ')')
                {
                    if (groups.Count == 0) { throw new InvalidOperationException("Unbalanced generated DATE expression."); }
                    if (groups[^1]) { nested--; } groups.RemoveAt(groups.Count - 1);
                }
            }
            if (groups.Count != 0) { throw new InvalidOperationException("Unbalanced generated DATE expression."); }
        }
    }
}
