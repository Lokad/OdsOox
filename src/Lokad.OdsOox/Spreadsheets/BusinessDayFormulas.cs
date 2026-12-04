using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string NetworkdaysIntl = "COM.MICROSOFT.NETWORKDAYS.INTL";
    private const string WorkdayIntl = "COM.MICROSOFT.WORKDAY.INTL";

    // Five Gregorian cycles shift every early date into the range shared by the
    // two date systems without changing its weekday.
    private const string EarlyBusinessDayShift = "730485";
    private sealed record BusinessCalendar(string Mask, string? Holidays, bool TruncateHolidays);
    private enum WeekendTextPolicy { PassThrough, Networkdays, Workday }

    private static bool IsIntlBusinessDay(string name) => name is NetworkdaysIntl or WorkdayIntl;
    private static bool IsBusinessDayFunction(string name) => name is "NETWORKDAYS" or "WORKDAY" || IsIntlBusinessDay(name);
    private static (int Weekend, int Holidays) BusinessDayArgumentIndexes(string name) => IsIntlBusinessDay(name) ? (2, 3) : (3, 2);

    private string? CompileNetworkdays(MappedCall call, bool complete)
    {
        if (!BusinessDayArguments(call)) { return null; }
        var startArgument = call.Arguments[0];
        var endArgument = call.Arguments[1];
        var startArithmetic = GeneratedLetArithmetic(startArgument);
        var endArithmetic = GeneratedLetArithmetic(endArgument);
        var startNumeric = startArithmetic is not null || IsNumericOperand(startArgument);
        var endNumeric = endArithmetic is not null || IsNumericOperand(endArgument);
        if (!DateCalendarSupported || !(startNumeric && endNumeric) && NullYear != 1930)
        { return UnsupportedReference(call.Name + " requires the default epoch and, for dates that can be text, the default text-year window; this formula is omitted."); }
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

        var intl = IsIntlBusinessDay(call.Name);
        var (weekendIndex, holidayIndex) = BusinessDayArgumentIndexes(call.Name);
        var completeHolidayColumn = complete && call.Opening == 0 && call.Arguments.Count == holidayIndex + 1
            && IsCalcWorksheetFormula() && IsDirectLocalFormulaCell(startArgument) && IsDirectLocalFormulaCell(endArgument)
            && (!intl || IsDirectLocalFormulaCell(call.Arguments[weekendIndex]));
        var holidayName = completeHolidayColumn ? ReadWorkbookHolidayColumn(call.Arguments[holidayIndex]) : null;
        var useHolidayArray = completeHolidayColumn && (holidayName is not null || IsLiveHolidayColumn(call.Arguments[holidayIndex]));
        var weekendText = intl && useHolidayArray ? WeekendTextPolicy.Networkdays : WeekendTextPolicy.PassThrough;
        var calendar = BindBusinessCalendar(call, scope, truncateHolidays: false, holidayName, weekendText);
        if (calendar is null) { return null; }
        const string shift = EarlyBusinessDayShift;
        var early = BusinessDayCall("NETWORKDAYS.INTL", low + "+" + shift, $"MIN({high},60)+{shift}", calendar, "TRUE()");
        var late = BusinessDayCall("NETWORKDAYS.INTL", $"MAX({low},61)", high, calendar, "FALSE()");
        var count = $"IF({low}<61,{early},0)+IF({high}>=61,{late},0)";
        var result = $"IF(OR({low}<{MinGregorianSerial},{high}>{MaxDateSerial}),#NUM!,IF({start}>{end},-1,1)*({count}))";
        if (useHolidayArray && calendar.Holidays is { } holidays)
        {
            // The one-cell array preserves the whole input vector in Excel instead
            // of allowing implicit intersection inside the holiday type tests.
            // Calc inspects holidays and the live weekend before the end and start dates.
            var holidayError = BindBusinessDayHolidayError(scope, holidays);
            result = $"IF(ISERROR({end}),{end},IF(ISERROR({start}),{start},{result}))";
            if (intl) { result = $"IF(ISERROR({calendar.Mask}),{calendar.Mask},{result})"; }
            result = $"IF(ISERROR({holidayError}),{holidayError},{result})";
        }
        else { result = $"IF(ISERROR({start}),{start},IF(ISERROR({end}),{end},{result}))"; }
        var formula = scope.Finish(call, result);
        if (holidayName is not null && formula.Length > MaxFormulaLength)
        { return UnsupportedReference(HolidayReferenceDiagnostic(call.Name)); }
        requiresSingleCellArray |= useHolidayArray;
        CheckNesting(formula, call.Name);
        return formula;
    }

    private string? ReadWorkbookHolidayColumn((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        return last == first + 1 && tokens[first] is { DefinedName: true } token
            && lookupNames.IsVisibleFixedWorkbookColumn(token.Text, context.Sheet) ? token.Text : null;
    }

    private bool IsLiveHolidayColumn((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        return last == first + 1 && tokens[first] is
            { AuthoredReference: true, ContainsAbsentWorksheet: false, Area: { } area }
            && area.First.Shape == 0 && area.Last.Shape == 0 && area.First.Column == area.Last.Column
            && area.First.Row < area.Last.Row && SameWorksheet(area);
    }

    private string? CompileWorkday(MappedCall call, bool complete)
    {
        if (!BusinessDayArguments(call)) { return null; }
        var startArgument = call.Arguments[0];
        var startArithmetic = GeneratedLetArithmetic(startArgument);
        var startNumeric = startArithmetic is not null || IsNumericOperand(startArgument);
        if (!DateCalendarSupported || !startNumeric && NullYear != 1930)
        { return UnsupportedReference(call.Name + " requires the default epoch and, for dates that can be text, the default text-year window; this formula is omitted."); }

        var intl = IsIntlBusinessDay(call.Name);
        // The producer extension floors negative fractions. The OpenFormula
        // function truncates the same operands toward zero.
        var rounding = intl ? "INT" : "TRUNC";
        var scope = CalendarScope(call, "Workday");
        var prefix = scope.Prefix;
        var start = prefix + "start";
        var offset = prefix + "offset";
        scope.Bind("start", rounding + "(" + BindDateSerial(scope, "s.", startArgument, startNumeric, startArithmetic) + ")");
        var offsetArgument = call.Arguments[1];
        scope.Bind("rawOffset", Argument(offsetArgument), GeneratedLetArithmetic(offsetArgument) ?? GeneratedLetOperand(offsetArgument));
        scope.Bind("offset", RoundCalendarInteger(prefix + "rawOffset", rounding));
        var completeHolidayColumn = intl && complete && call.Opening == 0 && call.Arguments.Count == 4 && IsCalcWorksheetFormula()
            && IsDirectLocalFormulaCell(startArgument) && IsDirectLocalFormulaCell(offsetArgument)
            && IsDirectLocalFormulaCell(call.Arguments[2]);
        var holidayName = completeHolidayColumn ? ReadWorkbookHolidayColumn(call.Arguments[3]) : null;
        var useHolidayArray = completeHolidayColumn && (holidayName is not null || IsLiveHolidayColumn(call.Arguments[3]));
        var weekendText = useHolidayArray ? WeekendTextPolicy.Workday : WeekendTextPolicy.PassThrough;
        var calendar = BindBusinessCalendar(call, scope, truncateHolidays: !intl, holidayName, weekendText);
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
        if (!intl && mask != "1") { mask = $"IF(AND({offset}=0,{mask}=\"1111111\"),1,{mask})"; }
        var native = BusinessDayCall("WORKDAY.INTL", origin, remaining, calendar with { Mask = mask }, targetEarly);
        scope.Bind("result", $"IF({allowed},{native}-{targetShift},#NUM!)");
        var result = $"IF(OR({date}<{MinGregorianSerial},{date}>{MaxDateSerial}),#NUM!,{date})";
        if (useHolidayArray && calendar.Holidays is { } holidays)
        {
            // Calc inspects holidays, the weekend, the offset and then the start date.
            var holidayError = BindBusinessDayHolidayError(scope, holidays);
            result = $"IF(ISERROR({holidayError}),{holidayError},IF(ISERROR({mask}),{mask},"
                + $"IF(ISERROR({offset}),{offset},IF(ISERROR({start}),{start},{result}))))";
        }
        result = scope.Finish(call, result);
        if (holidayName is not null && result.Length > MaxFormulaLength)
        { return UnsupportedReference(HolidayReferenceDiagnostic(call.Name)); }
        requiresSingleCellArray |= useHolidayArray;
        CheckNesting(result, call.Name);
        return result;
    }

    private bool BusinessDayArguments(MappedCall call)
    {
        if (call.Arguments.Count is < 2 or > 4 || call.Arguments[0].Start == call.Arguments[0].End
            || call.Arguments[1].Start == call.Arguments[1].End) { Invalid(); }
        return ScalarArgument(call, call.Arguments[0]) && ScalarArgument(call, call.Arguments[1]);
    }

    private BusinessCalendar? BindBusinessCalendar(MappedCall call, LetScope scope, bool truncateHolidays, string? holidayName,
        WeekendTextPolicy weekendText)
    {
        var (weekendIndex, holidayIndex) = BusinessDayArgumentIndexes(call.Name);
        string mask = "1";
        if (call.Arguments.Count > weekendIndex && call.Arguments[weekendIndex].Start != call.Arguments[weekendIndex].End)
        {
            var argument = call.Arguments[weekendIndex];
            var translated = IsIntlBusinessDay(call.Name) ? IntlWeekendMask(call, argument, scope, weekendText) : BusinessDayMask(argument, scope, call.Name);
            if (translated is null) { return null; }
            mask = translated;
        }

        var holidays = holidayName;
        if (holidays is null && call.Arguments.Count > holidayIndex && call.Arguments[holidayIndex].Start != call.Arguments[holidayIndex].End)
        {
            var argument = call.Arguments[holidayIndex];
            var (first, last) = Unwrap(argument);
            if (IsNumericOperand(argument)
                || last == first + 1 && tokens[first].ConstantArray && !tokens[first].Text.StartsWith('{'))
            {
                BindCalendarOperand(scope, "holiday", argument);
                holidays = scope.Prefix + "holiday";
            }
            else if (last == first + 1 && (tokens[first].ConstantArray
                || tokens[first].Area is { } range && SameWorksheet(range)))
            { holidays = tokens[first].Text; }
            else
            { UnsupportedReference(HolidayReferenceDiagnostic(call.Name)); return null; }
        }
        return new(mask, holidays, truncateHolidays);
    }

    private static string HolidayReferenceDiagnostic(string function)
        => function + " holidays require a numeric scalar, constant array or one worksheet range; this formula is omitted.";

    private string? IntlWeekendMask(MappedCall call, (int Start, int End) argument, LetScope scope, WeekendTextPolicy weekendText)
    {
        if (!ScalarArgument(call, argument)) { return null; }
        BindCalendarOperand(scope, "rawWeek", argument);
        var raw = scope.Prefix + "rawWeek";
        var code = scope.Prefix + "weekCode";
        scope.Bind("weekCode", raw + "*1");
        var numeric = $"AND({code}=INT({code}),OR(AND({code}>=1,{code}<=7),AND({code}>=11,{code}<=17)))";
        var text = raw;
        if (weekendText != WeekendTextPolicy.PassThrough)
        {
            // Validate before the date operands. Only WORKDAY.INTL rejects a closed week.
            var openWeek = weekendText == WeekendTextPolicy.Workday ? $",{raw}<>\"1111111\"" : "";
            text = $"IF(AND(LEN({raw})=7,SUBSTITUTE(SUBSTITUTE({raw},\"0\",\"\"),\"1\",\"\")=\"\"{openWeek}),{raw},#VALUE!)";
        }
        scope.Bind("week", $"IF(ISTEXT({raw}),{text},IF({numeric},{code},#VALUE!))");
        return scope.Prefix + "week";
    }

    private static string BindBusinessDayHolidayError(LetScope scope, string holidays)
        => scope.Bind("holidayError", $"SUMPRODUCT(IF(ISERROR({holidays}),{holidays},0))");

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

    private string? BusinessDayMask((int Start, int End) argument, LetScope scope, string function)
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

    private enum ConstantArrayKind { Weekend, Holidays, Statistic }

    private string? ReadConstantArray(string source, ref int position, string function, ConstantArrayKind kind,
        out string? scaledSubnormals)
    {
        scaledSubnormals = null;
        const string whitespace = " \t\r\n";
        var array = new StringBuilder("{");
        List<PreciseArrayEntry>? precise = null;
        Span<char> flags = stackalloc char[7];
        var count = 0;
        var columns = 0;
        var width = 0;
        var first = ++position;
        var quoted = false;
        var weekend = kind == ConstantArrayKind.Weekend;
        var statistic = kind == ConstantArrayKind.Statistic;
        var intl = IsIntlBusinessDay(function);
        var keepSubnormals = IsChiSquareTest(function) && InnermostMappedCall()?.Arguments.Count == 1;
        List<(int Index, double Value)>? subnormals = null;
        while (position < source.Length)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (position - first >= MaxFormulaLength)
            { Limit(statistic ? "A constant array exceeds the XLSX formula-length bound." : "A business-day array exceeds the XLSX formula-length bound."); }
            var delimiter = source[position++];
            if (delimiter == '"') { quoted = !quoted; continue; }
            if (quoted || delimiter is not (';' or '|' or '}')) { continue; }

            var element = source.AsSpan(first, position - first - 1).Trim(whitespace);
            if (element.IsEmpty) { Invalid(); }
            var standardLogical = authoredArray || function is "MODE" or "XOR" || HasMatrixOperands(function) || IsSampleTest(function) || IsZTest(function);
            var isTrue = element.Equals("TRUE()", StringComparison.OrdinalIgnoreCase)
                || standardLogical && element.Equals("TRUE", StringComparison.OrdinalIgnoreCase);
            var isFalse = element.Equals("FALSE()", StringComparison.OrdinalIgnoreCase)
                || standardLogical && element.Equals("FALSE", StringComparison.OrdinalIgnoreCase);
            var numeric = TryFiniteNumber(element, out var number);
            if (function is "GCD" or "LCM" && (!numeric || number != Math.Truncate(number)))
            { return UnsupportedReference(function + " has a mapping for integer constant arrays. Other constant arrays require loss permission."); }
            if (weekend)
            {
                if (count >= flags.Length || !numeric && !isTrue && !isFalse)
                { return UnsupportedReference(function + " workday arrays require seven constant numeric or logical flags; this formula is omitted."); }
                flags[(count + 6) % 7] = isTrue || number != 0 ? '1' : '0';
            }
            else
            {
                if (array.Length + element.Length + 1 > MaxFormulaLength)
                { Limit(statistic ? "A constant array exceeds the XLSX formula-length bound." : "A holiday array exceeds the XLSX formula-length bound."); }
                if (numeric)
                {
                    AppendArrayNumber(array, element, number, count, ref precise);
                    if (keepSubnormals && double.IsSubnormal(number))
                    { (subnormals ??= []).Add((count, Math.ScaleB(number, HalfSubnormalUnitExponent))); }
                }
                else if (isTrue || isFalse)
                {
                    if (statistic) { array.Append(isTrue ? "TRUE" : "FALSE"); }
                    else { array.Append(isTrue ? '1' : '0'); }
                }
                else if (IsError(element.ToString())) { array.Append(element); }
                else if (statistic)
                {
                    if (!IsArrayText(element))
                    { return UnsupportedReference(function + " requires constant entries in its data array; this formula is omitted."); }
                    array.Append(element);
                }
                else if (!intl || !TryAppendIntlHolidayText(array, element, count, ref precise))
                {
                    var extra = intl ? ", empty or locale-independent date and numeric text" : "";
                    return UnsupportedReference(function + " holiday arrays require constant numeric, logical or error entries" + extra + "; this formula is omitted.");
                }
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
                if (weekend) { return "\"" + flags.ToString() + "\""; }
                if (subnormals is not null) { scaledSubnormals = WriteScaledSubnormals(subnormals); }
                return precise is null ? array.ToString() : ExpandArrayNumbers(array, count, width, precise);
            }
            first = position;
        }
        Invalid();
        return null;

        string WriteScaledSubnormals(List<(int Index, double Value)> entries)
        {
            var grid = new StringBuilder("{");
            List<PreciseArrayEntry>? exact = null;
            Span<char> number = stackalloc char[32];
            var entry = 0;
            for (var index = 0; index < count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (index != 0) { grid.Append(index % width == 0 ? ';' : ','); }
                if (entry < entries.Count && entries[entry].Index == index)
                {
                    var value = entries[entry++].Value;
                    value.TryFormat(number, out var written, "R", CultureInfo.InvariantCulture);
                    AppendArrayNumber(grid, number[..written], value, index, ref exact);
                }
                else { grid.Append('0'); }
            }
            grid.Append('}');
            return exact is null ? grid.ToString() : ExpandArrayNumbers(grid, count, width, exact);
        }
    }

    private static bool IsArrayText(ReadOnlySpan<char> value)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"') { return false; }
        for (var i = 1; i < value.Length - 1; i++)
        {
            if (value[i] == '"' && (++i == value.Length - 1 || value[i] != '"')) { return false; }
        }
        return true;
    }

    private bool TryAppendIntlHolidayText(StringBuilder array, ReadOnlySpan<char> element, int index, ref List<PreciseArrayEntry>? precise)
    {
        if (element.Length < 2 || element[0] != '"' || element[^1] != '"') { return false; }
        var value = element[1..^1];
        // An empty text entry is skipped. A quoted numeric zero is a holiday on
        // the epoch day, so keep that distinction in the transformed array.
        if (value.IsEmpty) { array.Append(element); return true; }
        value = value.Trim(" \t\r\n");
        if (TryFiniteNumber(value, out var number)) { AppendArrayNumber(array, value, number, index, ref precise); return true; }
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            if (!OdsTemporalValues.TryIsoTimestamp(value, out var stamp)) { return false; }
            day = DateOnly.FromDateTime(stamp);
        }
        var serial = day.DayNumber - new DateOnly(1899, 12, 30).DayNumber;
        array.Append(serial.ToString(CultureInfo.InvariantCulture));
        return true;
    }

    private void AppendArrayNumber(StringBuilder array, ReadOnlySpan<char> text, double value, int index, ref List<PreciseArrayEntry>? precise)
    {
        if (Math.Abs(value) > MaxNumberLiteral) { Limit("A constant array number exceeds the XLSX numeric literal bound."); }
        if (!RequiresExactNumber(text, value)) { array.Append(text); return; }
        var (high, low, exponent) = BinarySignificand(value);
        (precise ??= []).Add(new(index, high, low, exponent));
        array.Append('0');
    }
}
