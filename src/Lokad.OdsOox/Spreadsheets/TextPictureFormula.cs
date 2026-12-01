using System.Text.RegularExpressions;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string TextPictureBindingPrefix = "_xlpm.tp.";
    private const string TextPictureAffix = """(?:"[^"\r\n]*"|\\[a-zA-Z]| )*""";
    private const string TextPictureDigits = @"(?:[#0]+(?:,[#0]+)*(?:\.[#0]+)?|\.[#0]+),*(?:[Ee][+-]0+)?%?";
    private const string TextPictureNumber = TextPictureAffix + TextPictureDigits + TextPictureAffix;
    private const string TextPictureSection = "(?:" + TextPictureNumber + @"|\(" + TextPictureNumber + @"\)|" + TextPictureAffix + ")";
    private const RegexOptions TextPictureOptions = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex TextNumberPicture = new(
        @"\A(?:\[\$(?:\$-409|-407)\])?" + TextPictureSection + "(?:;" + TextPictureSection
        + "(?:;" + TextPictureSection + "(?:;" + TextPictureAffix + "@" + TextPictureAffix + @")?)?)?\z",
        TextPictureOptions);
    private static readonly Regex TextConditionalPicture = new(
        @"\A\[<(?:0|-[1-9][0-9]*)\]" + TextPictureDigits + TextPictureAffix + ";" + TextPictureNumber + @"\z", TextPictureOptions);
    private static readonly Regex TextFractionPicture = new(
        @"\A# (\?{1,3})/(\?{1,3}|[1-9][0-9]{0,3})\z", TextPictureOptions);

    private readonly record struct TextPicturePlan(string Excel, string? Calendar, Match Fraction, TextClockPicture? Clock);
    private readonly record struct TextCalendarInput(string Number, string Serial, string Shifted);
    private readonly record struct TextCalendarFields(string Year, string Month, string Day);

    private bool InTextPictureValueOperand() => frames.FindLast(static frame => frame.Mapped?.Name == "TEXT").Mapped
        is { Arguments.Count: 0 };

    private bool InTextPictureChoiceOperand() => frames.FindLast(static frame => frame.Mapped?.Name == "TEXT").Mapped
        is { Arguments.Count: 1 };

    private string? CompileTextPicture(MappedCall call)
    {
        RequireArguments(call, 2);
        if (!ScalarArguments(call)) { return null; }
        if (namedDefinition || validationScalar || validationRange || InArrayCalculation())
        { return UnsupportedReference("TEXT requires a scalar worksheet formula."); }
        var choices = ReadAuthoredTextChoices(call.Arguments[1]);
        if (choices is null || choices.Values.Any(static picture => picture.Length > 128))
        { return UnsupportedReference("TEXT requires a literal format or a choice among authored formats of at most 128 characters."); }

        var valueArgument = call.Arguments[0];
        var numeric = IsNumericOperand(valueArgument);
        var plans = new TextPicturePlan[choices.Values.Count];
        for (var index = 0; index < plans.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (PlanTextPicture(choices.Values[index], numeric, out plans[index]) is { } error)
            { return UnsupportedReference(error); }
        }

        usesGeneratedText = true;
        var prefix = CalendarPrefix(call, TextPictureBindingPrefix, nested: true);
        var counter = 0;
        var scope = !choices.Literal || plans[0].Fraction.Success || plans[0].Clock is not null ? new LetScope(prefix, nested: true, Allocate)
            : new LetScope(prefix, nested: true);
        var valueProgram = choices.Literal ? null : GeneratedLetOperand(valueArgument);
        var reference = valueProgram is { Negative: false } ? valueProgram.Value.Program.ReferenceResult : null;
        var literalError = valueProgram is { Negative: false } ? valueProgram.Value.Program.LiteralErrorResult : null;
        string raw;
        if (valueProgram is { } selected && (reference is not null || literalError is not null))
        {
            foreach (var binding in selected.Program.Declarations) { scope.BindName(binding.Name, binding.Value); }
            raw = scope.Bind("vraw", selected.Result);
        }
        else { raw = BindCalcScalarOperand(scope, "v", valueArgument); }
        var text = scope.Bind("trim", $"TRIM({raw})");
        var value = scope.Bind("value", $"IF(ISBLANK({raw}),0,IF(ISLOGICAL({raw}),N({raw}),"
            + $"IF(ISTEXT({raw}),IF({text}=\"TRUE\",1,IF({text}=\"FALSE\",0,{raw})),{raw})))");

        string? number = null;
        TextCalendarInput? calendar = null;
        TextCalendarFields? fields = null;
        TextFractionInput? fraction = null;
        TextClockSeconds? clock = null;
        TextCombinedClock? combined = null;
        string? duration = null;
        var hasClock = plans.Any(static plan => plan.Clock is not null);
        string? calc = null;
        string expression;
        if (choices.Literal)
        {
            var native = $"TEXT({raw},{WorkbookFormulaString(choices.Values[0])})";
            var excel = Render(plans[0], null);
            expression = $"IF({calc ?? CalcRegexAvailable},{native},IF(ISERROR({raw}),{raw},{excel}))";
        }
        else
        {
            var format = choices.Program is { } program
                ? scope.Bind("picture", RenderProgram(program), new(program, false))
                : BindCalcScalarOperand(scope, "p", call.Arguments[1]);
            if (choices.EncodesLiteralError)
            { format = scope.Bind("decoded", $"IF(ISNUMBER({format}),CHOOSE({format},{string.Join(',', Errors)}),{format})"); }
            var ordinal = BindAuthoredTextChoiceOrdinal(scope, "pictureindex", format, choices.Values, call.Name);
            var alternatives = new string[plans.Length];
            for (var index = 0; index < alternatives.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                alternatives[index] = Render(plans[index], alternatives.Length == 1 ? null : $"{ordinal}<>{Dimension(index + 1)}");
            }
            var excel = alternatives.Length switch
            {
                0 => "#VALUE!",
                1 => alternatives[0],
                _ => $"CHOOSE({ordinal},{string.Join(',', alternatives)})"
            };
            expression = $"IF({calc ?? CalcRegexAvailable},TEXT({raw},{format}),{excel})";
            expression = $"IF(ISERROR({format}),{format},IF(ISERROR({raw}),{raw},{expression}))";
            if (reference is not null || literalError is not null)
            {
                var delayed = reference is null ? literalError : literalError is null ? reference : $"OR({reference},{literalError})";
                expression = $"IF(IF(ISERROR({raw}),NOT(IFERROR({delayed},FALSE())),FALSE()),{raw},{expression})";
            }
            else { expression = PreserveEagerOperandError(valueArgument, raw, expression, null); }
        }
        var result = scope.Finish(call, expression);
        CheckNesting(result, call.Name);
        return result;

        string Allocate() => prefix + XlsxWriter.ColumnName(++counter);
        string Number() => number ??= numeric && (!choices.Literal || hasClock) ? value
            : hasClock ? BindTextClockNumber(scope, value) : BindTextPictureNumber(scope, value);

        string Render(TextPicturePlan plan, string? unselected)
        {
            var fallback = $"TEXT({value},{WorkbookFormulaString(plan.Excel)})";
            if (plan.Clock is { } time)
            {
                var serial = Number();
                if (time.Date is { } datePicture)
                {
                    return FormatCombinedTextClock(scope, serial, combined ??= BindCombinedTextClock(scope, serial),
                        time, datePicture, fallback);
                }
                if (time.IsElapsed)
                {
                    // This day cap is above Calc's unsigned 32-bit seconds range.
                    duration ??= scope.Bind("duration", $"MIN(ABS({serial}),49711)*{SecondsPerDay}");
                    return FormatElapsedTextClock(scope, serial, duration, time, fallback);
                }
                return FormatTextClock(scope, serial, clock ??= BindClockSeconds(scope, serial, "clock"), time, fallback);
            }
            if (plan.Calendar is { } date)
            {
                var input = calendar ??= BindTextCalendar(scope, Number());
                if (date is "ddd" or "dddd" or "nnnn") { return FormatTextWeekday(input, date, fallback); }
                return FormatTextCalendar(input, fields ??= BindTextCalendarFields(scope, input), date, fallback);
            }
            if (!plan.Fraction.Success) { return fallback; }
            calc ??= scope.Bind("calc", CalcRegexAvailable);
            var skipArray = unselected is null ? calc : $"IFERROR(OR({calc},{unselected}),TRUE())";
            var fractions = fraction ??= BindTextFractionInput(scope, numeric ? value : Number());
            return FormatTextFraction(scope, fractions, plan.Fraction, fallback, skipArray);
        }
    }

    private string? PlanTextPicture(string picture, bool numeric, out TextPicturePlan plan)
    {
        plan = default;
        var date = picture.ToLowerInvariant();
        var calendar = IsTextCalendarPicture(date);
        var clock = ParseTextClockPicture(picture, date);
        var fraction = TextFractionPicture.Match(picture);
        var excelPicture = picture;
        if (calendar && !DateCalendarSupported)
        { return "Calendar TEXT formats require the default epoch and a qualified two-digit year window."; }
        if (clock is { } time && (time.Date is not null || !numeric) && !DateCalendarSupported)
        { return "Clock TEXT date formats and editable inputs require the default epoch and a qualified two-digit year window."; }
        if (fraction.Success && !numeric && !DateCalendarSupported)
        { return "Editable fraction TEXT inputs require the default epoch and a qualified two-digit year window for date text."; }
        if (!calendar && clock is null && !fraction.Success && date != "general"
            && date is not "\"@\"@" && !TextNumberPicture.IsMatch(picture))
        {
            if (!TextConditionalPicture.IsMatch(picture))
            { return "The literal TEXT format is outside the supported number, calendar and clock syntax."; }
            if (picture.StartsWith("[<-", StringComparison.Ordinal))
            {
                // Calc retains the sign below a negative threshold. Both
                // editors suppress it in the first section below zero.
                excelPicture = picture.Insert(picture.IndexOf(']') + 1, "-");
            }
        }

        plan = new(excelPicture, calendar ? date : null, fraction, clock);
        return null;
    }

    private static bool IsTextCalendarPicture(string picture)
        => picture is "yyyy-mm-dd" or "yyyy/mm/dd" or "mm/dd/yyyy" or "dd/mm/yyyy" or "dd.mm.yyyy"
            or "mm/dd/yy" or "dd/mm/yy" or "yyyy" or "yy" or "mmm" or "mmmm" or "ddd" or "dddd" or "nnnn";

    private static TextCalendarInput BindTextCalendar(LetScope scope, string number)
    {
        var serial = scope.Bind("ordinal", ApproximateDateFloor(number));
        // Five 400-year cycles avoid Excel's early serials and preserve weekdays.
        var shifted = scope.Bind("shifted", $"{serial}+IF({serial}<61,5*{GregorianCycleDays},0)");
        return new(number, serial, shifted);
    }

    private static TextCalendarFields BindTextCalendarFields(LetScope scope, TextCalendarInput input)
        => BindTextCalendarFields(scope, input, $"YEAR({input.Shifted})-IF({input.Serial}<61,2000,0)");

    private static TextCalendarFields BindTextCalendarFields(LetScope scope, TextCalendarInput input, string gregorianYear)
    {
        var (_, serial, shifted) = input;
        var historic = $"{serial}<{MinDateSerial}";
        // Invert the Julian day number before the Gregorian cutover. The
        // epoch 1899-12-30 is JDN 2415019, plus 32082 for this Julian algorithm.
        var julian = scope.Bind("julian", $"{serial}+2447101");
        var cycle = scope.Bind("cycle", $"INT((4*{julian}+3)/1461)");
        var rest = scope.Bind("rest", $"{julian}-INT(1461*{cycle}/4)");
        var march = scope.Bind("march", $"INT((5*{rest}+2)/153)");
        var offset = scope.Bind("offset", $"INT({march}/10)");
        var year = scope.Bind("outyear", $"IF({historic},{cycle}-4800+{offset},{gregorianYear})");
        var month = scope.Bind("outmonth", $"IF({historic},{march}+3-12*{offset},MONTH({shifted}))");
        var day = scope.Bind("outday", $"IF({historic},{rest}-INT((153*{march}+2)/5)+1,DAY({shifted}))");
        return new(year, month, day);
    }

    private static string FormatTextWeekday(TextCalendarInput input, string picture, string fallback)
    {
        var shifted = input.Shifted;
        var rendered = picture == "nnnn" ? $"TEXT({shifted},\"dddd\")&\", \"" : $"TEXT({shifted},\"{picture}\")";
        return BoundTextCalendar(input, rendered, fallback);
    }

    private static string FormatTextCalendar(TextCalendarInput input, TextCalendarFields fields, string picture, string fallback)
        => BoundTextCalendar(input, RenderTextDate(fields, picture, signedYear: false), fallback);

    private static string RenderTextDate(TextCalendarFields fields, string picture, bool signedYear)
    {
        var (year, month, day) = fields;
        var yearMagnitude = signedYear ? $"ABS({year})" : year;
        var shortYear = $"IF({yearMagnitude}<100,{yearMagnitude}&\"\",TEXT(MOD({yearMagnitude},100),\"00\"))";
        if (signedYear) { shortYear = $"IF({year}<0,\"-\",\"\")&{shortYear}"; }
        var fullYear = $"TEXT({year},\"0000\")";
        var mm = $"TEXT({month},\"00\")";
        var dd = $"TEXT({day},\"00\")";
        return picture switch
        {
            "yyyy" => fullYear,
            "yy" => shortYear,
            "mmm" or "mmmm" => $"TEXT(DATE(2000,{month},1),\"{picture}\")",
            "yyyy-mm-dd" => $"{fullYear}&\"-\"&{mm}&\"-\"&{dd}",
            "yyyy/mm/dd" => $"{fullYear}&\"/\"&{mm}&\"/\"&{dd}",
            "mm/dd/yyyy" => $"{mm}&\"/\"&{dd}&\"/\"&{fullYear}",
            "dd/mm/yyyy" => $"{dd}&\"/\"&{mm}&\"/\"&{fullYear}",
            "dd.mm.yyyy" => $"{dd}&\".\"&{mm}&\".\"&{fullYear}",
            "mm/dd/yy" => $"{mm}&\"/\"&{dd}&\"/\"&{shortYear}",
            "dd/mm/yy" => $"{dd}&\"/\"&{mm}&\"/\"&{shortYear}",
            _ => throw new InvalidOperationException("The TEXT calendar format was not classified.")
        };
    }

    private static string BoundTextCalendar(TextCalendarInput input, string rendered, string fallback)
        => $"IF(ISNUMBER({input.Number}),IF(AND({input.Serial}>=-693595,{input.Serial}<={MaxDateSerial}),{rendered},#VALUE!),{fallback})";

    private string BindTextPictureNumber(LetScope scope, string value)
    {
        var (date, _) = BindValueDate(scope, $"TRIM({value})");
        return scope.Bind("number", $"IF(ISTEXT({value}),IF(TRIM({value})=\"\",{value},"
            + $"IFERROR({date},IFERROR(VALUE({value}),{value}))),{value})");
    }
}
