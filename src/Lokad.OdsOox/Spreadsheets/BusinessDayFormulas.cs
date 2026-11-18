using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    // Five Gregorian cycles shift every early date into the range shared by the
    // two date systems without changing its weekday.
    private const string EarlyBusinessDayShift = "730485";
    private sealed record BusinessCalendar(string Mask, string? Holidays, bool TruncateHolidays);

    private string? CompileNetworkdays(MappedCall call)
    {
        if (!BusinessDayArguments(call)) { return null; }
        var startArgument = call.Arguments[0];
        var endArgument = call.Arguments[1];
        var startArithmetic = GeneratedCalendarArithmetic(startArgument);
        var endArithmetic = GeneratedCalendarArithmetic(endArgument);
        var startNumeric = startArithmetic is not null || IsNumericOperand(startArgument);
        var endNumeric = endArithmetic is not null || IsNumericOperand(endArgument);
        if (!DateCalendarSupported || !(startNumeric && endNumeric) && NullYear != 1930)
        { return UnsupportedReference("NETWORKDAYS requires the default epoch and, for dates that can be text, the default text-year window; this formula is omitted."); }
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

        var calendar = BindBusinessCalendar(call, scope, truncateHolidays: false);
        if (calendar is null) { return null; }
        const string shift = EarlyBusinessDayShift;
        var early = BusinessDayCall("NETWORKDAYS.INTL", low + "+" + shift, $"MIN({high},60)+{shift}", calendar, "TRUE()");
        var late = BusinessDayCall("NETWORKDAYS.INTL", $"MAX({low},61)", high, calendar, "FALSE()");
        var count = $"IF({low}<61,{early},0)+IF({high}>=61,{late},0)";
        var result = $"IF(ISERROR({start}),{start},IF(ISERROR({end}),{end},"
            + $"IF(OR({low}<{MinGregorianSerial},{high}>{MaxDateSerial}),#NUM!,IF({start}>{end},-1,1)*({count}))))";
        var formula = scope.Finish(call, result);
        CheckNesting(formula, call.Name);
        return formula;
    }

    private string? CompileWorkday(MappedCall call)
    {
        if (!BusinessDayArguments(call)) { return null; }
        var startArgument = call.Arguments[0];
        var startArithmetic = GeneratedCalendarArithmetic(startArgument);
        var startNumeric = startArithmetic is not null || IsNumericOperand(startArgument);
        if (!DateCalendarSupported || !startNumeric && NullYear != 1930)
        { return UnsupportedReference("WORKDAY requires the default epoch and, for dates that can be text, the default text-year window; this formula is omitted."); }

        var scope = CalendarScope(call, "Workday");
        var prefix = scope.Prefix;
        var start = prefix + "start";
        var offset = prefix + "offset";
        scope.Bind("start", "TRUNC(" + BindDateSerial(scope, "s.", startArgument, startNumeric, startArithmetic) + ")");
        var offsetArgument = call.Arguments[1];
        scope.Bind("rawOffset", Argument(offsetArgument), GeneratedCalendarArithmetic(offsetArgument) ?? GeneratedCalendarOperand(offsetArgument));
        scope.Bind("offset", TruncateCalendarInteger(prefix + "rawOffset"));
        var calendar = BindBusinessCalendar(call, scope, truncateHolidays: true);
        if (calendar is null) { return null; }

        var allowed = prefix + "allowed";
        var sourceEarly = prefix + "sourceEarly";
        var towardBoundary = prefix + "towardBoundary";
        var available = prefix + "available";
        var crosses = prefix + "crosses";
        var targetEarly = prefix + "targetEarly";
        var targetShift = prefix + "targetShift";
        var origin = prefix + "origin";
        var remaining = prefix + "remaining";
        var date = prefix + "result";
        const string shift = EarlyBusinessDayShift;
        scope.Bind("allowed", $"AND({start}>={MinGregorianSerial},{start}<={MaxDateSerial},ABS({offset})<={MaxDateSerial}-({MinGregorianSerial}))");
        scope.Bind("sourceEarly", $"{start}<61");
        scope.Bind("towardBoundary", $"AND({offset}<>0,{sourceEarly}=({offset}>0))");

        // Count only days after/before the starting day in the current segment.
        // A crossing consumes that count, then starts just outside the other segment.
        var first = $"IF({sourceEarly},{start}+1+{shift},61)";
        var last = $"IF({sourceEarly},60+{shift},{start}-1)";
        var count = BusinessDayCall("NETWORKDAYS.INTL", first, last, calendar, sourceEarly);
        scope.Bind("available", $"IF(AND({allowed},{towardBoundary},{start}<>IF({sourceEarly},60,61)),{count},0)");
        scope.Bind("crosses", $"AND({towardBoundary},ABS({offset})>{available})");
        scope.Bind("targetEarly", $"IF({crosses},NOT({sourceEarly}),{sourceEarly})");
        scope.Bind("targetShift", $"IF({targetEarly},{shift},0)");
        // Native WORKDAY skips its origin, so the late segment can start after
        // serial 60 without counting it as a real date.
        scope.Bind("origin", $"IF({crosses},IF({targetEarly},61,60),{start})+{targetShift}");
        scope.Bind("remaining", $"{offset}-IF({crosses},SIGN({offset})*{available},0)");

        // A custom week with no working days is meaningful at offset zero in ODF.
        // Use an ordinary mask in that case so the native call still checks holidays.
        var mask = calendar.Mask;
        if (mask != "1") { mask = $"IF(AND({offset}=0,{mask}=\"1111111\"),1,{mask})"; }
        var native = BusinessDayCall("WORKDAY.INTL", origin, remaining, calendar with { Mask = mask }, targetEarly);
        scope.Bind("result", $"IF({allowed},{native}-{targetShift},#NUM!)");
        var result = scope.Finish(call, $"IF(OR({date}<{MinGregorianSerial},{date}>{MaxDateSerial}),#NUM!,{date})");
        CheckNesting(result, call.Name);
        return result;
    }

    private bool BusinessDayArguments(MappedCall call)
    {
        if (call.Arguments.Count is < 2 or > 4 || call.Arguments[0].Start == call.Arguments[0].End
            || call.Arguments[1].Start == call.Arguments[1].End) { Invalid(); }
        return ScalarArgument(call, call.Arguments[0]) && ScalarArgument(call, call.Arguments[1]);
    }

    private BusinessCalendar? BindBusinessCalendar(MappedCall call, CalendarLet scope, bool truncateHolidays)
    {
        string mask = "1";
        if (call.Arguments.Count == 4 && call.Arguments[3].Start != call.Arguments[3].End)
        {
            var translated = BusinessDayMask(call.Arguments[3], scope, call.Name);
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
                holidays = scope.Prefix + "holiday";
            }
            else if (last == first + 1 && (tokens[first].Text.StartsWith('{')
                || tokens[first].Area is { } range && SameWorksheet(range)))
            { holidays = tokens[first].Text; }
            else
            { UnsupportedReference(call.Name + " holidays require a numeric scalar, constant array or one worksheet range; this formula is omitted."); return null; }
        }
        return new(mask, holidays, truncateHolidays);
    }

    private static string BusinessDayCall(string function, string first, string second, BusinessCalendar calendar, string early)
    {
        var native = $"{function}({first},{second},{calendar.Mask}";
        if (calendar.Holidays is not { } holidays) { return native + ")"; }

        // Keep errors live and skip text and blank cells. Serial 1 lies outside
        // both target segments and stands in for excluded holiday entries.
        var rounding = calendar.TruncateHolidays ? "TRUNC" : "INT";
        var day = $"{rounding}({holidays}*1)";
        var earlyDates = $"({day}>={MinGregorianSerial})*({day}<61)";
        var lateDates = $"({day}>=61)*({day}<={MaxDateSerial})";
        var included = early switch { "TRUE()" => earlyDates, "FALSE()" => lateDates, _ => $"IF({early},{earlyDates},{lateDates})" };
        var date = early switch { "TRUE()" => day + "+" + EarlyBusinessDayShift, "FALSE()" => day, _ => $"{day}+IF({early},{EarlyBusinessDayShift},0)" };
        var sequence = $"IF(ISERROR({holidays}),{holidays},IF(ISNUMBER({holidays})+ISLOGICAL({holidays}),IF({included},{date},1),1))";
        // Force the native call to receive the entire transformed holiday matrix.
        return "SUMPRODUCT(" + native + "," + sequence + "))";
    }

    private string? BusinessDayMask((int Start, int End) argument, CalendarLet scope, string function)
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
        return UnsupportedReference(function + " workdays require seven constant flags or a worksheet row or column of seven cells; this formula is omitted.");
    }

    private string? ReadBusinessDayArray(string source, ref int position, bool weekend, string function)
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
                { return UnsupportedReference(function + " workday arrays require seven constant numeric or logical flags; this formula is omitted."); }
                flags[(count + 6) % 7] = isTrue || number != 0 ? '1' : '0';
            }
            else
            {
                if (array.Length + element.Length + 1 > MaxFormulaLength) { Limit("A holiday array exceeds the XLSX formula-length bound."); }
                if (numeric) { array.Append(element); }
                else if (isTrue || isFalse) { array.Append(isTrue ? '1' : '0'); }
                else if (IsError(element.ToString())) { array.Append(element); }
                else
                { return UnsupportedReference(function + " holiday arrays require constant numeric, logical or error entries; this formula is omitted."); }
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
                { return UnsupportedReference(function + " workday arrays require seven flags; this formula is omitted."); }
                return weekend ? "\"" + flags.ToString() + "\"" : array.ToString();
            }
            first = position;
        }
        Invalid();
        return null;
    }
}
