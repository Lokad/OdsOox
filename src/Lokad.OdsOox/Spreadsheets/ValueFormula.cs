namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string ValueBindingPrefix = "_xlpm.vx";
    private const string LargestBinary64 = "POWER(2,1023)*(2-POWER(2,-52))";
    private const string ValueDateFields = @"\A(?:([+-]?[0-9]{3,})-([0-9]{1,2})-([0-9]{1,2})"
        + @"|([0-9]{1,2})/([0-9]{1,2})/([0-9]{2}|[0-9]{4})"
        + @"|([A-Za-z]{3,}) ([0-9]{1,2}),? ([0-9]{2}|[0-9]{4}))\z";

    private static bool HasValueSyntax(string formula)
    {
        var remaining = formula.AsSpan();
        while (remaining.IndexOf("VALUE(", StringComparison.OrdinalIgnoreCase) is var index && index >= 0)
        {
            if (index == 0 || !IdentifierCharacter(remaining[index - 1])) { return true; }
            remaining = remaining[(index + "VALUE(".Length)..];
        }
        return false;
    }

    private string? CompileValue(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!NumeralOperandsStayWithinSheets(call)) { return null; }
        var argument = call.Arguments[0];
        if (IsNumericOperand(argument)) { return Argument(argument); }
        if (!DateCalendarSupported)
        { return UnsupportedReference("VALUE requires a qualified null year and the default 1899-12-30 epoch."); }
        if (namedDefinition || validationScalar || validationRange)
        { return UnsupportedReference("VALUE with an editable text operand requires a worksheet formula."); }

        var ordinal = call.Sequence * (MaxLetBindings + 1);
        var pointwise = InArrayCalculation();
        string expression;
        if (pointwise)
        {
            var raw = Argument(argument);
            var input = Allocate();
            var parser = new LetScope(ValueBindingPrefix, nested: false, Allocate);
            var mapped = parser.Finish(Parse(parser, input, null, calcPath: false), logical: false, out _);
            var values = raw;
            var (first, last) = Unwrap(argument);
            // MAP receives the element value. Check formula presence before losing the address.
            if (last == first + 1 && tokens[first].Area is not null)
            { values = $"IF(({raw}=\"\")*NOT(_xlfn.ISFORMULA({raw})),0,{raw})"; }
            var array = FutureCall("MAP", [values, FutureCall("LAMBDA", [input, mapped])]);
            expression = $"IF({CalcRegexAvailable},{CalcValue(raw)},{array})";
        }
        else
        {
            var scope = new LetScope(ValueBindingPrefix, nested: true, Allocate);
            var (raw, reference) = BindNumeralOperand(scope, "v", argument, pointwise: false);
            expression = scope.Finish(call, Parse(scope, raw, reference, calcPath: true));
        }
        requiresSingleCellArray = true;
        CheckNesting(expression, call.Name);
        return expression;

        string Allocate() => ValueBindingPrefix + XlsxWriter.ColumnName(++ordinal);

        string Parse(LetScope parser, string item, string? address, bool calcPath)
        {
            var noText = "#VALUE!";
            var calc = calcPath ? parser.Bind("calc", CalcRegexAvailable) : null;
            if (calcPath)
            {
                var isReference = address is null ? $"ISREF({item})" : "TRUE()";
                var isFormula = address is null ? $"IFERROR(_xlfn.ISFORMULA({item}),FALSE())" : $"_xlfn.ISFORMULA({address})";
                noText = $"IF({isReference},IF({isFormula},#VALUE!,0),#VALUE!)";
            }
            var text = parser.Bind("text", $"TRIM(SUBSTITUTE(SUBSTITUTE({item},_xlfn.UNICHAR(160),\" \"),\"−\",\"-\"))");
            var spacedClock = $"_xlfn.REGEXREPLACE({text},\" *: *\",\":\")";
            var clockText = parser.Bind("clocktext", $"_xlfn.REGEXREPLACE({spacedClock},\"\\A([+-]?[0-9]+) ([0-9]+:[0-9]+)\\z\",\"$1:$2\")");
            var isoTime = parser.Bind("iso", TimeTextMatches(clockText, DateValueIso + "T"));
            var suffix = parser.Bind("suffix", $"IFERROR({ExtractTimeText(clockText, DateValueClock, 0)},\"\")");
            var separator = parser.Bind("sep", $"FIND(\"T\",UPPER({clockText}))");
            var date = parser.Bind("date", $"IF({isoTime},LEFT({clockText},{separator}-1),TRIM(LEFT({clockText},LEN({clockText})-LEN({suffix}))))");
            var (serial, dateSyntax) = BindValueDate(parser, date);
            var clock = parser.Bind("clock", $"IF({isoTime},MID({clockText},{separator}+1,LEN({clockText})),TRIM({suffix}))");
            var clockDate = parser.Bind("day", $"IF({date}=\"\",0,{serial})");
            var (total, validClock) = BindTextDateTime(parser, clock, date, isoTime, clockDate, ClockParse.Value);
            var calendar = parser.Bind("dateTime", $"IF(OR({isoTime},{clock}<>\"\"),IF({validClock},{total},#VALUE!),{serial})");
            const string forbidden = @"[\x09\x0a\x0d]|(?!\$)\p{Sc}|(?![0-9])\p{Nd}";
            var native = parser.Bind("number", BindValueNumber(parser, text));
            var numericSyntax = TimeTextMatches(text, @"\A[ (]*[+$-]?\$? *[0-9.,]+(?:[Ee][+-]?[0-9]+)? *[%)-]?\z");
            const string unsupportedDate = @"\A(?:[0-9]{1,2}[.-][0-9]{1,2}[.-][0-9]{4}|[0-9]{1,2}/[0-9]{4}|[0-9]{1,2} [A-Za-z]{3,},? [0-9]{4})\z";
            var excel = parser.Bind("result", $"IF(OR({TimeTextMatches(text, forbidden)},{TimeTextMatches(date, unsupportedDate)}),#VALUE!,"
                + $"IF({numericSyntax},{native},IF(OR({isoTime},{clock}<>\"\",{dateSyntax}),{calendar},IFERROR({calendar},{native}))))");
            var portable = $"IFERROR({excel},IF(ERROR.TYPE({excel})=6,#NUM!,#VALUE!))";
            var selected = calc is null ? portable : $"IF({calc},{CalcValue(item)},{portable})";
            return $"IF(ISERROR({item}),{item},IF(NOT(ISTEXT({item})),{item}*1,"
                + $"IF({item}=\"\",{noText},IF({text}=\"TRUE\",1,IF({text}=\"FALSE\",0,{selected})))))";
        }
    }

    private string CalcValue(string text)
    {
        var cutoff = Dimension(NullYear);
        const string shortDate = "\"\\A( *(?:[0-9]{1,2}/[0-9]{1,2}/|[A-Za-z]{3,} [0-9]{1,2},? ))([0-9]{2})( [0-9].*)? *\\z\"";
        var shortYear = $"IFERROR({CalcRegex(text, shortDate, "$2")}*1,0)";
        var replacement = $"\"$1\"&({cutoff}+MOD({shortYear}-{cutoff},100))&\"$3\"";
        var expanded = FutureCall("ORG.LIBREOFFICE.REGEX", [text, shortDate, replacement]);
        return $"IF(ISTEXT({text}),VALUE({expanded}),{text}*1)";
    }

    private (string Serial, string Matched) BindValueDate(LetScope scope, string date)
    {
        var fields = scope.Bind("dateFields", ExtractTimeText(date, ValueDateFields, 2));
        var iso = scope.Bind("isoDate", $"LEN({Field(1)})>0");
        var slash = scope.Bind("slashDate", $"LEN({Field(4)})>0");
        var monthName = scope.Bind("monthName", Field(7));
        var match = scope.Bind("dateMatch", $"OR({iso},{slash},{monthName}<>\"\")");
        var yearText = scope.Bind("yearText", $"IF({iso},{Field(1)},IF({slash},{Field(6)},{Field(9)}))");
        var cutoff = Dimension(NullYear);
        var year = scope.Bind("year", $"IF(OR({iso},LEN({yearText})>2),{yearText}*1,{cutoff}+MOD({yearText}*1-{cutoff},100))");
        var month = scope.Bind("month", $"IF({iso},{Field(2)}*1,IF({slash},{Field(4)}*1,MONTH(DATEVALUE({monthName}&\" 2000\"))))");
        var day = scope.Bind("day", $"IF({iso},{Field(3)},IF({slash},{Field(5)},{Field(8)}))*1");
        var (serial, valid) = BindCivilDate(scope, year, month, day, "civil");
        var native = scope.Bind("nativeDate", $"DATEVALUE({date})");
        var fallback = $"IF(OR({native}=0,{native}=60),#VALUE!,{native}+({native}<60))";
        return (scope.Bind("serial", $"IF({match},IF({valid},{serial},#VALUE!),{fallback})"), match);

        string Field(int index) => $"IFERROR({CapturedTimeField(fields, index)},\"\")";
    }

    private static string BindValueNumber(LetScope scope, string text)
    {
        const string grouped = @"[0-9]{1,3}(?:,[0-9]{3})+";
        const string decimalDigits = @"(?:(?:[0-9]+|" + grouped + @")(?:\.[0-9]*)?|\.[0-9]+)";
        var normalized = scope.Bind("canonical",
            $"_xlfn.REGEXREPLACE({text},\"\\A({decimalDigits}) *([-+$])\\z\",\"$2$1\",0,1)");
        var native = scope.Bind("native", $"VALUE({normalized})");
        var scientific = scope.Bind("scientific", TimeTextMatches(normalized, @"\A[+-]?" + decimalDigits + @"E[+-]?[0-9]+\z"));
        var groupedNumber = TimeTextMatches(normalized, @"\A[+-]?" + grouped + @"(?:\.[0-9]+)? *%?\z");
        var canonical = scope.Bind("clean", $"SUBSTITUTE({normalized},\",\",\"\")");
        var (magnitude, significant, order) = BindNumberMagnitude(scope, canonical);
        var sign = scope.Bind("sign", $"IF(LEFT({canonical},1)=\"-\",-1,1)");
        var within = BindWithinBinary64(scope, significant, out var padded);
        var significand = scope.Bind("mantissa", $"LEFT({padded},15)*1E-14+MID({padded},16,15)*1E-29");
        var legacy = $"SUBSTITUTE({magnitude},\"E+\",\"E\")=\"1.79769313486232E308\"";
        var maximum = scope.Bind("maximum", LargestBinary64);
        // Calc saturates exponent overflow before applying the input sign.
        var high = $"IF({legacy},{sign}*{maximum},IF(OR({order}>308,NOT({within})),"
            + $"{maximum},{sign}*IFERROR({significand}*1E307*10,{maximum})))";
        var leading = scope.Bind("leading", $"LEFT({padded},20)");
        // Zero-rounding inputs and nonzero subnormals need different Excel results.
        var low = $"IF(OR({order}<-324,AND({order}=-324,{leading}<\"24703282292062327209\")),0,"
            + $"IF(AND({order}=-308,{leading}>=\"22250738585072011361\"),"
            + $"{sign}*IF({significand}<2.22507385850721,POWER(2,-1022),{significand}*1E-307/10),#NUM!))";
        var special = $"IF({significant}=\"\",0,IF({order}>=308,{high},IF({order}<=-308,{low},{native})))";
        var invalid = TimeTextMatches(normalized, @"(?:E[+-]?[0-9]+ *%|\([^)]+%\))\z");
        return $"IF({invalid},#VALUE!,IF({scientific},{special},IFERROR({native},IF({groupedNumber},_xlfn.NUMBERVALUE({normalized},\".\",\",\"),#VALUE!))))";
    }
}
