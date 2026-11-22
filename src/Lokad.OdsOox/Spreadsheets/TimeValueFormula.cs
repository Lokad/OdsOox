namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string TimeValueBindingPrefix = "_xlpm.tv";
    private const string ClockTextPattern = @"([+-]?)([0-9]+)((?::[0-9]*)?)((?::[0-9]*)?)([.,][0-9]*|) *(AM|PM|)";
    private const string IsoDateTextPattern = @"([+-]?[0-9]{4,})-([0-9]{1,2})-([0-9]{1,2})";

    private string? CompileTimeValue(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!DateCalendarSupported || NullYear != 1930)
        { return UnsupportedReference("TIMEVALUE requires the default date calculation settings; this formula is omitted."); }
        if (!ScalarArguments(call)) { return null; }

        var scope = new LetScope(CalendarPrefix(call, TimeValueBindingPrefix, nested: true), nested: true);
        var argument = call.Arguments[0];
        var raw = scope.Bind("x", Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        var spaced = $"TRIM(SUBSTITUTE({raw},_xlfn.UNICHAR(160),\" \"))";
        var compact = $"_xlfn.REGEXREPLACE({spaced},\" *: *\",\":\")";
        var text = scope.Bind("s", $"_xlfn.REGEXREPLACE({compact},\"\\A([+-]?[0-9]+) ([0-9]+:[0-9]+)\\z\",\"$1:$2\")");
        var isoTime = scope.Bind("i", TimeTextMatches(text, @"\A" + IsoDateTextPattern + "T"));
        var timeSuffix = scope.Bind("t", ExtractTimeText(text, @"(?:\A| )[+-]?[0-9:.,]+ *(?:AM|PM)?\z", 0));
        var isoSeparator = scope.Bind("p", $"FIND(\"T\",UPPER({text}))");
        var clock = scope.Bind("c", $"IF({isoTime},MID({text},{isoSeparator}+1,LEN({text})),TRIM({timeSuffix}))");
        var date = scope.Bind("d", $"IF({isoTime},LEFT({text},{isoSeparator}-1),TRIM(LEFT({text},LEN({text})-LEN({timeSuffix}))))");
        var serial = BindTimeValueDate(scope, date);

        // An explicitly empty capture retains its slot in Excel's group array.
        var fields = scope.Bind("g", ExtractTimeText(clock, @"\A" + ClockTextPattern + @"\z", 2));
        var sign = scope.Bind("n", CapturedTimeField(fields, 1));
        var first = scope.Bind("u", ClockInteger(CapturedTimeField(fields, 2)));
        var second = scope.Bind("v", ClockInteger($"SUBSTITUTE({CapturedTimeField(fields, 3)},\":\",\"\")"));
        var third = scope.Bind("k", ClockInteger($"SUBSTITUTE({CapturedTimeField(fields, 4)},\":\",\"\")"));
        var separator = scope.Bind("q", CapturedTimeField(fields, 5));
        var meridiem = scope.Bind("a", CapturedTimeField(fields, 6));
        var subsecond = scope.Bind("f", $"IF(LEN({separator})<=1,0,_xlfn.NUMBERVALUE(SUBSTITUTE({separator},\",\",\".\"),\".\",\",\"))");
        // With two fields and fractional seconds, the fields are minutes and seconds.
        var minuteSecond = scope.Bind("m", $"AND({CapturedTimeField(fields, 4)}=\"\",LEN({separator})>1)");
        var hours = scope.Bind("h", $"IF({minuteSecond},0,{first})");
        var minutes = $"IF({minuteSecond},{first},{second})";
        var seconds = $"IF({minuteSecond},{second},{third})";
        var clockHours = $"IF({meridiem}=\"\",{hours},MOD({hours},12)+IF({meridiem}=\"PM\",12,0))";
        var total = scope.Bind("w", $"{serial}+IF({sign}=\"-\",-1,1)*(({clockHours})*3600+({minutes})*60+({seconds})+{subsecond})/86400");
        // Calc floors the 15-significant-digit approximation before taking the
        // clock fraction, then snaps within 300 ns of a whole second.
        var floor = $"INT(IF({total}=0,0,ROUND({total},14-INT(LOG10(ABS({total}))))))";
        var remainder = scope.Bind("r", $"{total}-{floor}");
        var nearest = scope.Bind("z", $"ROUND({remainder}*86400,0)/86400");
        var result = $"IF(ABS({remainder}-{nearest})<=300/86400000000000,{nearest},{remainder})";
        var clockMarker = $"OR(ISNUMBER(FIND(\":\",{clock})),{meridiem}<>\"\")";
        var emptyField = TimeTextMatches(clock, @":[ :.,]");
        var paddedZero = TimeTextMatches(clock, @"(?:\A[+-]?|:)0{3,}(?:[:., ]|\z)");
        var decimalMatches = $"OR({isoTime},{separator}=\"\",LEFT({separator},1)=MID(1.1&\"\",2,1))";
        var valid = $"AND({clockMarker},NOT({emptyField}),NOT({paddedZero}),OR({date}=\"\",{sign}=\"\"),"
            + $"OR({meridiem}=\"\",{hours}<=12),MAX({first},{second},{third})<=2147483647,{decimalMatches})";
        var parsed = $"IFERROR(IF({valid},{result},#VALUE!),#VALUE!)";
        var expression = scope.Finish(call, $"IF({CalcRegexAvailable},TIMEVALUE({raw}),IF(ISERROR({raw}),{raw},IF(ISTEXT({raw}),{parsed},#VALUE!)))");
        CheckNesting(expression, call.Name);
        return expression;

        static string ClockInteger(string field) => $"IF({field}=\"\",0,{field}*1)";
    }

    private static string BindTimeValueDate(LetScope scope, string date)
    {
        var fields = scope.Bind("dg", ExtractTimeText(date, @"\A" + IsoDateTextPattern + @"\z", 2));
        var year = scope.Bind("y", CapturedTimeField(fields, 1) + "*1");
        var month = scope.Bind("dm", CapturedTimeField(fields, 2) + "*1");
        var day = scope.Bind("dd", CapturedTimeField(fields, 3) + "*1");
        var astronomicalYear = scope.Bind("cy", $"{year}+IF({year}<0,1,0)");
        var safeDate = scope.Bind("b", $"DATE(2000+MOD({astronomicalYear}-2000,400),{month},{day})");
        var key = scope.Bind("dk", $"{year}*10000+{month}*100+{day}");
        var julian = scope.Bind("j", $"{key}<15821005");
        // Calc's date parser uses the Julian calendar before the 1582 cutover.
        var adjustedYear = scope.Bind("ay", $"{astronomicalYear}-IF({month}<=2,1,0)");
        var julianOffset = $"IF({julian},INT({adjustedYear}/100)-INT({adjustedYear}/400)-2,0)";
        var serial = $"{safeDate}+{GregorianCycleDays}*INT(({astronomicalYear}-2000)/400)+{julianOffset}";
        var validDate = $"AND({year}<>0,OR({julian},{key}>=15821015),OR(AND({month}=MONTH({safeDate}),{day}=DAY({safeDate})),"
            + $"AND({julian},{month}=2,{day}=29,MOD({astronomicalYear},4)=0)))";
        // Excel expects a comma in some month-name dates that Calc accepts without one.
        var withComma = $"_xlfn.REGEXREPLACE({date},\"\\A([a-z]+)\\.? ([0-9]{{1,2}}),? ([0-9]{{2,4}})\\z\",\"$1 $2, $3\",0,1)";
        var localDate = $"IF(ISNUMBER(FIND(\":\",{date})),#VALUE!,IFERROR(DATEVALUE({date}),DATEVALUE({withComma})))";
        return scope.Bind("dt", $"IF(IFERROR(ISNUMBER({year}),FALSE),IF({validDate},{serial},#VALUE!),IF({date}=\"\",0,{localDate}))");
    }

    private static string TimeTextMatches(string text, string pattern) => $"_xlfn.REGEXTEST({text},\"{pattern}\",1)";

    private static string ExtractTimeText(string text, string pattern, int mode) => $"_xlfn.REGEXEXTRACT({text},\"{pattern}\",{mode},1)";

    private static string CapturedTimeField(string fields, int position) => $"INDEX({fields},1,{position})";
}
