namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string NumberValueBindingPrefix = "_xlpm.nv.";
    private const string LocalizedTextDecimalPoint = "\",\"";
    private const string SpaceGrouping = "\" \"";
    private const string NarrowNoBreakGrouping = "\"\u202f\"";
    private const string NoBreakGrouping = "\"\u00a0\"";
    private const string DotDecimalPoint = "\".\"";
    private const string StraightApostropheGrouping = "\"'\"";
    private const string CurlyApostropheGrouping = "\"\u2019\"";
    private const string ArabicDecimalPoint = "\"\u066b\"";
    private const string ArabicThousandsGrouping = "\"\u066c\"";
    internal const string CalcRegexAvailable = "IFERROR(_xlfn.ORG.LIBREOFFICE.REGEX(\"0\",\"0\",\"x\")=\"x\",FALSE())";

    private string? CompileNumberValue(MappedCall call, bool wholeCell)
    {
        var arity = call.Arguments.Count;
        if (arity is < 1 or > 3 || arity == 1 && call.Arguments[0] is var first && first.Start == first.End) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }
        if (TryCompileExplicitDecimal(call, wholeCell) is { } criterion) { return criterion; }

        // Each call can participate in a shared LET scope with a sibling expression.
        var scope = new LetScope(CalendarPrefix(call, NumberValueBindingPrefix, nested: true), nested: true);
        var group = scope.Bind("g", TextValue(Operand(2)));
        var decimalPoint = scope.Bind("d", TextValue(Operand(1)));
        var raw = scope.Bind("x", Operand(0), GeneratedLetOperand(call.Arguments[0]) ?? GeneratedLetArithmetic(call.Arguments[0]));
        var text = scope.Bind("t", TextValue(raw));
        var parsed = BindNumberValueText(scope, text, decimalPoint, group, fixedLocalizedSeparators: false,
            bindOverflowPrefix: false, compactOrdinarySpace: false);
        // Calc bypasses text conversion for numeric expressions, but dereferences a cell as text.
        var result = $"IF(ISERROR({raw}),{raw},IF(AND(ISNUMBER({raw}),NOT(ISREF({raw}))),{raw},{parsed}))";
        if (arity > 1)
        {
            var invalid = $"IFERROR(OR(LEN({decimalPoint})<>1,_xlfn.UNICODE({decimalPoint})>65535,ISNUMBER(FIND({decimalPoint},{group}))),TRUE())";
            result = $"IF(ISERROR({decimalPoint}),{decimalPoint},IF({invalid},#VALUE!,{result}))";
        }
        result = $"IF(ISERROR({group}),{group},{result})";

        // The pinned Calc editor implements the source call directly, including subnormal numbers.
        var input = call.Arguments[0] is var inputArgument && inputArgument.Start == inputArgument.End ? "" : raw;
        string[] sourceArguments = [input, decimalPoint, group];
        var expression = scope.Finish(call, $"IF({CalcRegexAvailable},{FutureCall(call.Name, sourceArguments.Take(arity))},{result})");
        CheckNesting(expression, call.Name);
        return expression;

        string Operand(int index)
            => index < arity && call.Arguments[index] is var argument && argument.Start != argument.End
                ? Argument(argument) : "\"\"";
        static string TextValue(string value)
            => $"IF(ISBLANK({value}),\"\",IF(ISLOGICAL({value}),IF({value},\"1\",\"0\"),{value}&\"\"))";
    }

    private static string BindNumberValueText(LetScope scope, string text, string decimalPoint, string group, bool fixedLocalizedSeparators,
        bool bindOverflowPrefix, bool compactOrdinarySpace)
    {
        // Whitespace removal below also removes the ordinary grouping space.
        // Splitting around the decimal first would produce the same cleaned text.
        var ungrouped = compactOrdinarySpace && group == SpaceGrouping ? text : BindUngrouped();
        var clean = scope.Bind("c", $"_xlfn.REGEXREPLACE({ungrouped},\"[\\x09\\x0a\\x0d ]\",\"\")");
        var body = scope.Bind("b", $"_xlfn.REGEXREPLACE({clean},\"%+\\z\",\"\")");
        // A sign and the integer digits take precedence when the decimal separator
        // is itself a sign, digit or exponent marker.
        var decimalPattern = fixedLocalizedSeparators ? $"\"\\A([+-]?+[0-9]*+){decimalPoint[1]}\""
            : $"\"\\A([+-]?+[0-9]*+)\\Q\"&{EscapeQuote(decimalPoint)}&\"\\E\"";
        var replacePoint = $"_xlfn.REGEXREPLACE({body},{decimalPattern},\"$1.\")";
        var fixedDotDecimal = fixedLocalizedSeparators && decimalPoint == DotDecimalPoint;
        var canonical = fixedDotDecimal ? body : scope.Bind("n", fixedLocalizedSeparators ? replacePoint
            : $"IF(OR({decimalPoint}=\"\",{decimalPoint}=\".\"),{body},{replacePoint})");
        var number = scope.Bind("v", $"_xlfn.NUMBERVALUE({canonical},\".\",\",\")");
        var upperNumber = BindUpperNumberValue(scope, canonical, bindOverflowPrefix);
        var scaled = $"IFERROR({number},{upperNumber})*POWER(10,-2*(LEN({clean})-LEN({body})))";
        var valid = $"_xlfn.REGEXTEST({canonical},\"\\A[+-]?(?:[0-9]+(?:\\.[0-9]*)?|\\.[0-9]+)(?:[Ee][+-]?[0-9]+)?\\z\")";
        var pointInBody = $"ISNUMBER(FIND(\".\",{body}))";
        var unexpectedPoint = fixedLocalizedSeparators ? pointInBody : $"AND({decimalPoint}<>\".\",{pointInBody})";
        var validated = $"IF({canonical}=\"\",0,IF(EXACT({body},\"NaN\"),#NUM!,IF({valid},{scaled},#VALUE!)))";
        var value = fixedDotDecimal ? validated : $"IF({unexpectedPoint},#VALUE!,{validated})";
        return $"IF({text}=\"\",#VALUE!,{value})";

        string BindUngrouped()
        {
            var pointFound = $"ISNUMBER(FIND({decimalPoint},{text}))";
            var hasPoint = scope.Bind("h", fixedLocalizedSeparators ? pointFound : $"AND({decimalPoint}<>\"\",{pointFound})");
            var integer = scope.Bind("i", $"IF({hasPoint},_xlfn.TEXTBEFORE({text},{decimalPoint}),{text})");
            var groupRemoved = $"SUBSTITUTE({integer},{group},\"\")";
            if (!fixedLocalizedSeparators)
            {
                // Quoting the character class keeps grouping characters literal, including \E.
                var groupPattern = scope.Bind("p", $"\"[\\Q\"&{EscapeQuote(group)}&\"\\E]\"");
                groupRemoved = $"IF({group}=\"\",{integer},IF(OR(LEN({group})=1,AND(LEN({group})=2,_xlfn.UNICODE({group})>65535)),"
                    + $"{groupRemoved},_xlfn.REGEXREPLACE({integer},{groupPattern},\"\")))";
            }
            return scope.Bind("u", groupRemoved + $"&IF({hasPoint},{decimalPoint}&_xlfn.TEXTAFTER({text},{decimalPoint}),\"\")");
        }

        static string EscapeQuote(string value) => $"SUBSTITUTE({value},\"\\E\",\"\\E\\\\E\\Q\")";
    }

    private static string CompileLocalizedTextNumber(string reference, string decimalPoint, string grouping,
        Func<string>? allocateName, bool bindOverflowPrefix, bool compactOrdinarySpace)
    {
        var scope = new LetScope(NumberValueBindingPrefix, nested: false, allocateName);
        var text = scope.Bind("t", $"T({reference})");
        var parsed = BindNumberValueText(scope, text, decimalPoint, grouping, fixedLocalizedSeparators: true,
            bindOverflowPrefix, compactOrdinarySpace);
        return scope.Finish($"IF(ISERROR({text}),{text},{parsed})", logical: false, out _);
    }

    private string? TryCompileExplicitDecimal(MappedCall call, bool wholeCell)
    {
        if (!IsCalcWorksheetFormula() || call.Arguments is not [var input, var point, var group])
        { return null; }

        var consumer = InnermostMappedCall();
        var fourth = consumer is not null && IsFourthValueCriterionPosition(consumer);
        if (!wholeCell && (consumer is null || !IsCriteriaFunction(consumer.Name) || !fourth && !IsOrderedCriterionPosition(consumer)))
        { return null; }

        var separator = LiteralToken(point);
        var grouping = LiteralToken(group);
        var localizedText = (separator, grouping) is (DotDecimalPoint, LocalizedTextDecimalPoint or StraightApostropheGrouping or CurlyApostropheGrouping
                or SpaceGrouping or ArabicThousandsGrouping)
            or (LocalizedTextDecimalPoint, DotDecimalPoint or NarrowNoBreakGrouping or NoBreakGrouping or SpaceGrouping)
            or (ArabicDecimalPoint, ArabicThousandsGrouping or SpaceGrouping);
        if ((consumer is { Name: "COUNTIFS", Arguments.Count: 1 or 3 or 5 or 7 }
                or { Name: MinIfs or MaxIfs or "SUMIFS" or "AVERAGEIFS", Arguments.Count: 2 or 4 or 6 }
                || consumer is not null && fourth && (separator, grouping) is (ArabicDecimalPoint, SpaceGrouping))
            && localizedText && separator is not null && grouping is not null
            && call.NumberValueTextInput is { } typed && Unwrap(input) == (typed.Opening, typed.Opening + 1)
            && tokens[typed.Opening].Text == NativeCall("T", [typed.Reference]))
        {
            var native = FutureCall(call.Name, [TokenText(input), separator, grouping]);
            consumer.LocalizedTextNumericCriterion = (call.Opening, typed.Reference, native, separator, grouping);
            return native;
        }
        if (fourth) { return null; }
        var text = LiteralToken(input);
        if (separator is not { Length: 3 } || grouping is not { Length: 3 } || text is not { Length: >= 5 })
        { return null; }

        var decimalPoint = separator[1];
        var groupCharacter = grouping[1];
        var content = text.AsSpan(1, text.Length - 2);
        if (!IsBoundedExplicitDecimal(content, decimalPoint, groupCharacter)) { return null; }
        var grouped = content.Contains(groupCharacter);
        var localized = grouped && IsLocalizedGrouping(decimalPoint, groupCharacter);
        var standard = decimalPoint is '.' or ',' && groupCharacter is '.' or ',' && decimalPoint != groupCharacter;
        if (!localized && (!standard || consumer is null || !IsMultipleCriteria(consumer.Name))) { return null; }

        if (wholeCell && content[0] == '-' && content.IndexOfAnyInRange('1', '9') < 0)
        { context.Unsupported("Excel recalculates this localized NUMBERVALUE negative zero as positive zero."); }
        if (consumer is not null) { consumer.ExplicitDecimalCriterion = (call.Opening, grouped); }
        return FutureCall(call.Name, [text, separator, grouping]);

        string? LiteralToken((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            return end == start + 1 && tokens[start].Text is { Length: >= 2 } token
                && token[0] == '"' && token[^1] == '"' ? token : null;
        }
    }

    private static bool IsLocalizedGrouping(char decimalPoint, char group) => decimalPoint switch
    {
        '.' or ',' => group is ' ' or '\u00A0' or '\u202F' or '\'' or '\u2019' or '\u066C',
        '\u066B' => group == '\u066C',
        _ => false
    };

    private static bool IsBoundedExplicitDecimal(ReadOnlySpan<char> text, char decimalPoint, char group)
    {
        const int maxDigits = 15;
        if (text[0] is '+' or '-') { text = text[1..]; }
        // Fifteen digits can carry at most four grouping separators and one decimal point.
        if (text.IsEmpty || text.Length > maxDigits + (maxDigits - 1) / 3 + 1) { return false; }
        var point = text.IndexOf(decimalPoint);
        var whole = point < 0 ? text : text[..point];
        var fraction = point < 0 ? default : text[(point + 1)..];
        if (whole.IsEmpty || point >= 0 && (fraction.IsEmpty || fraction.IndexOfAnyExceptInRange('0', '9') >= 0))
        { return false; }

        var firstGroup = whole.IndexOf(group);
        var digits = whole.Length + fraction.Length;
        if (firstGroup < 0)
        {
            return point >= 0 && digits <= maxDigits && whole.IndexOfAnyExceptInRange('0', '9') < 0;
        }
        if (firstGroup is < 1 or > 3 || whole[..firstGroup].IndexOfAnyExceptInRange('0', '9') >= 0)
        { return false; }

        // Restrict grouping to explicit three-digit groups before the decimal point.
        var remaining = whole[(firstGroup + 1)..];
        foreach (var range in remaining.Split(group))
        {
            var part = remaining[range];
            if (part.Length != 3 || part.IndexOfAnyExceptInRange('0', '9') >= 0) { return false; }
            digits--;
        }
        return digits <= maxDigits;
    }

    private static string BindUpperNumberValue(LetScope scope, string canonical, bool bindOverflowPrefix)
    {
        var (magnitude, significant, order) = BindNumberMagnitude(scope, canonical);
        var within = BindWithinBinary64(scope, significant, bindOverflowPrefix, out _);
        // Calc accepts the historical 15-digit rendering of the largest double.
        var legacy = scope.Bind("max", $"SUBSTITUTE({magnitude},\"E+\",\"E\")=\"1.79769313486232E308\"");
        // Keep 15 significant digits before multiplying by the large power of ten.
        var significand = $"_xlfn.NUMBERVALUE(LEFT({significant},1)&\".\"&MID({significant},2,14),\".\",\",\")";
        var truncated = $"IF({legacy},1.79769313486231,{significand})";
        return $"IF(AND({order}=308,OR({within},{legacy})),IF(LEFT({canonical},1)=\"-\",-1,1)*{truncated}*1E307*10,#VALUE!)";
    }

    private static (string Magnitude, string Significant, string Order) BindNumberMagnitude(LetScope scope, string canonical)
    {
        var magnitude = scope.Bind("m", $"_xlfn.REGEXREPLACE(UPPER({canonical}),\"\\A[+-]\",\"\")");
        var mantissa = scope.Bind("mt", $"_xlfn.TEXTBEFORE({magnitude}&\"E\",\"E\")");
        var exponent = scope.Bind("e", $"IFERROR(_xlfn.NUMBERVALUE(_xlfn.TEXTAFTER({magnitude},\"E\"),\".\",\",\"),0)");
        var digits = scope.Bind("dg", $"SUBSTITUTE({mantissa},\".\",\"\")");
        var significant = scope.Bind("s", $"_xlfn.REGEXREPLACE({digits},\"\\A0+\",\"\")");
        var order = scope.Bind("o", $"LEN(_xlfn.TEXTBEFORE({mantissa}&\".\",\".\"))-LEN({digits})+LEN({significant})+{exponent}-1");
        return (magnitude, significant, order);
    }

    private static string BindWithinBinary64(LetScope scope, string significant, bool bindOverflowPrefix, out string padded)
    {
        // The overflow midpoint is 2^1024 - 2^970. Split it to fit the XLSX string-token bound.
        const string head = "1797693134862315807937289714053034150799341327100378269361737789804449682927647509466490179775872070963302864166928879109465555478519404026306574886715058206819";
        const string tail = "08902000708383676273854845817711531764475730270069855571366959622842914819860834936475292719074168444365510704342711559699508093042880177904174497792";
        padded = scope.Bind("z", $"LEFT(LEFT({significant},309)&REPT(\"0\",309),309)");
        var leading = scope.Bind("hi", $"LEFT({padded},160)");
        var bound = $"\"{head}\"";
        if (bindOverflowPrefix) { bound = scope.Bind("mx", bound); }
        return $"OR({leading}<{bound},AND({leading}={bound},MID({padded},161,149)<\"{tail}\"))";
    }
}
