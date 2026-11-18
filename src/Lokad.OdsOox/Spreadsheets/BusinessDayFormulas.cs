using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileNetworkdays(MappedCall call)
    {
        if (call.Arguments.Count is < 2 or > 4 || call.Arguments[0].Start == call.Arguments[0].End
            || call.Arguments[1].Start == call.Arguments[1].End) { Invalid(); }
        var startArgument = call.Arguments[0];
        var endArgument = call.Arguments[1];
        var startArithmetic = GeneratedCalendarArithmetic(startArgument);
        var endArithmetic = GeneratedCalendarArithmetic(endArgument);
        var startNumeric = startArithmetic is not null || IsNumericOperand(startArgument);
        var endNumeric = endArithmetic is not null || IsNumericOperand(endArgument);
        if (!DateCalendarSupported || !(startNumeric && endNumeric) && NullYear != 1930)
        { return UnsupportedReference("NETWORKDAYS requires the default epoch and, for dates that can be text, the default text-year window; this formula is omitted."); }
        if (!ScalarArgument(call, startArgument) || !ScalarArgument(call, endArgument)) { return null; }

        var scope = CalendarScope(call, "Networkdays");
        var prefix = scope.Prefix;
        var start = prefix + "start";
        var end = prefix + "end";
        scope.Bind("start", "INT(" + BindDateSerial(scope, "s.", startArgument, startNumeric, startArithmetic) + ")");
        scope.Bind("end", "INT(" + BindDateSerial(scope, "e.", endArgument, endNumeric, endArithmetic) + ")");
        var low = prefix + "low";
        var high = prefix + "high";
        scope.Bind("low", $"MIN({start},{end})");
        scope.Bind("high", $"MAX({start},{end})");

        string mask = "1";
        if (call.Arguments.Count == 4 && call.Arguments[3].Start != call.Arguments[3].End)
        {
            var translated = NetworkdaysMask(call.Arguments[3], scope);
            if (translated is null) { return null; }
            mask = translated;
        }

        string? holidays = null;
        if (call.Arguments.Count >= 3 && call.Arguments[2].Start != call.Arguments[2].End)
        {
            var argument = call.Arguments[2];
            var (first, last) = Unwrap(argument);
            if (IsNumericOperand(argument))
            {
                BindCalendarOperand(scope, "holiday", argument);
                holidays = prefix + "holiday";
            }
            else if (last == first + 1 && (tokens[first].Text.StartsWith('{')
                || tokens[first].Area is { } range && SameWorksheet(range)))
            { holidays = tokens[first].Text; }
            else
            { return UnsupportedReference("NETWORKDAYS holidays require a numeric scalar, constant array or one worksheet range; this formula is omitted."); }
        }

        // Shift the early interval by five Gregorian cycles. The multiple of seven
        // preserves weekday identity. The late interval already has native serials.
        const string shift = "730485";
        var early = Count(low + "+" + shift, $"MIN({high},60)+{shift}", true);
        var late = Count($"MAX({low},61)", high, false);
        var count = $"IF({low}<61,{early},0)+IF({high}>=61,{late},0)";
        var result = $"IF(ISERROR({start}),{start},IF(ISERROR({end}),{end},"
            + $"IF(OR({low}<{MinGregorianSerial},{high}>{MaxDateSerial}),#NUM!,IF({start}>{end},-1,1)*({count}))))";
        var formula = scope.Finish(call, result);
        CheckNesting(formula, call.Name);
        return formula;

        string Count(string first, string last, bool earlyInterval)
        {
            var native = $"NETWORKDAYS.INTL({first},{last},{mask}";
            if (holidays is null) { return native + ")"; }

            // Keep errors live and skip text and blank cells. Serial 1 lies outside
            // both target intervals and stands in for excluded holiday entries.
            var day = $"INT({holidays}*1)";
            var included = earlyInterval ? $"({day}>={MinGregorianSerial})*({day}<61)" : $"({day}>=61)*({day}<={MaxDateSerial})";
            var date = earlyInterval ? day + "+" + shift : day;
            var sequence = $"IF(ISERROR({holidays}),{holidays},IF(ISNUMBER({holidays})+ISLOGICAL({holidays}),IF({included},{date},1),1))";
            // Force the native call to receive the entire transformed holiday
            // matrix even in an ordinary one-cell formula.
            return "SUMPRODUCT(" + native + "," + sequence + "))";
        }
    }

    private string? NetworkdaysMask((int Start, int End) argument, CalendarLet scope)
    {
        var (first, last) = Unwrap(argument);
        if (last == first + 1)
        {
            var token = tokens[first];
            if (token.WeekendMask) { return token.Text; }
            if (token.Area is { } range && SameWorksheet(range) && range.First.Shape == 0)
            {
                var rows = Math.Abs(range.Last.Row - range.First.Row) + 1;
                var columns = Math.Abs(range.Last.Column - range.First.Column) + 1;
                if (rows == 1 && columns == 7 || rows == 7 && columns == 1)
                {
                    string Axis(int index) => index.ToString(CultureInfo.InvariantCulture);
                    var reference = token.Text;
                    var flags = new StringBuilder();
                    for (var i = 0; i < 7; i++)
                    {
                        if (i != 0) { flags.Append('&'); }
                        var index = (i + 1) % 7 + 1; // Source starts on Sunday.
                        flags.Append("IF(INDEX(").Append(reference).Append(',')
                            .Append(Axis(rows == 1 ? 1 : index)).Append(',')
                            .Append(Axis(columns == 1 ? 1 : index)).Append("),1,0)");
                    }
                    var excluded = $"SUMPRODUCT(ISBLANK({reference})+ISTEXT({reference}))";
                    scope.Bind("week", $"IF(AND(ROWS({reference})={rows},COLUMNS({reference})={columns},{excluded}=0),{flags},#VALUE!)");
                    return scope.Prefix + "week";
                }
            }
        }
        return UnsupportedReference("NETWORKDAYS workdays require seven constant flags or a worksheet row or column of seven cells; this formula is omitted.");
    }

    private string? ReadBusinessDayArray(string source, ref int position, bool weekend)
    {
        const string whitespace = " \t\r\n";
        var array = new StringBuilder("{");
        Span<char> flags = stackalloc char[7];
        var count = 0;
        var columns = 0;
        var width = 0;
        var first = ++position;
        while (position < source.Length)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (position - first >= MaxFormulaLength) { Limit("A business-day array exceeds the XLSX formula-length bound."); }
            var delimiter = source[position++];
            if (delimiter is not (';' or '|' or '}')) { continue; }

            var element = source.AsSpan(first, position - first - 1).Trim(whitespace);
            if (element.IsEmpty) { Invalid(); }
            var isTrue = element.Equals("TRUE()", StringComparison.OrdinalIgnoreCase);
            var isFalse = element.Equals("FALSE()", StringComparison.OrdinalIgnoreCase);
            var numeric = TryFiniteNumber(element, out var number);
            if (weekend)
            {
                if (count >= flags.Length || !numeric && !isTrue && !isFalse)
                { return UnsupportedReference("NETWORKDAYS workday arrays require seven constant numeric or logical flags; this formula is omitted."); }
                flags[(count + 6) % 7] = isTrue || number != 0 ? '1' : '0';
            }
            else
            {
                if (array.Length + element.Length + 1 > MaxFormulaLength) { Limit("A holiday array exceeds the XLSX formula-length bound."); }
                if (numeric) { array.Append(element); }
                else if (isTrue || isFalse) { array.Append(isTrue ? '1' : '0'); }
                else if (IsError(element.ToString())) { array.Append(element); }
                else
                { return UnsupportedReference("NETWORKDAYS holiday arrays require constant numeric, logical or error entries; this formula is omitted."); }
                array.Append(delimiter is ';' ? ',' : delimiter is '|' ? ';' : '}');
            }
            count++;
            columns++;
            if (delimiter is '|' or '}')
            {
                if (width == 0) { width = columns; }
                else if (width != columns) { Invalid(); }
                columns = 0;
            }
            if (delimiter == '}')
            {
                if (weekend && count != flags.Length)
                { return UnsupportedReference("NETWORKDAYS workday arrays require seven flags; this formula is omitted."); }
                return weekend ? "\"" + flags.ToString() + "\"" : array.ToString();
            }
            first = position;
        }
        Invalid();
        return null;
    }
}
