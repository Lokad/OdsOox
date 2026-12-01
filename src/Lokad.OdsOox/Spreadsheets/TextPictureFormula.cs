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

    private string? CompileTextPicture(MappedCall call)
    {
        RequireArguments(call, 2);
        if (!ScalarArguments(call)) { return null; }
        if (namedDefinition || validationScalar || validationRange || InArrayCalculation())
        { return UnsupportedReference("TEXT requires a scalar worksheet formula."); }
        if (FormulaStringLiteral(call.Arguments[1]) is not { Length: <= 128 } picture)
        { return UnsupportedReference("TEXT requires a literal format of at most 128 characters."); }

        var date = picture.ToLowerInvariant();
        var calendar = date is "yyyy-mm-dd" or "yyyy/mm/dd" or "mm/dd/yyyy" or "dd/mm/yyyy" or "dd.mm.yyyy"
            or "mm/dd/yy" or "dd/mm/yy" or "yyyy" or "yy" or "mmm" or "mmmm" or "ddd" or "dddd" or "nnnn";
        var fraction = TextFractionPicture.Match(picture);
        var numericFraction = fraction.Success && IsNumericOperand(call.Arguments[0]);
        var excelPicture = picture;
        if (calendar && !DateCalendarSupported)
        { return UnsupportedReference("Calendar TEXT formats require the default epoch and a qualified two-digit year window."); }
        if (fraction.Success && !numericFraction && !DateCalendarSupported)
        { return UnsupportedReference("Editable fraction TEXT inputs require the default epoch and a qualified two-digit year window for date text."); }
        if (!calendar && !fraction.Success && date != "general"
            && date is not "\"@\"@" && !TextNumberPicture.IsMatch(picture))
        {
            if (!TextConditionalPicture.IsMatch(picture))
            { return UnsupportedReference("The literal TEXT format is outside the supported number and calendar syntax."); }
            if (picture.StartsWith("[<-", StringComparison.Ordinal))
            {
                // Calc retains the sign below a negative threshold. Both
                // editors suppress it in the first section below zero.
                excelPicture = picture.Insert(picture.IndexOf(']') + 1, "-");
            }
        }

        usesGeneratedText = true;
        var prefix = CalendarPrefix(call, TextPictureBindingPrefix, nested: true);
        var ordinal = 0;
        var scope = fraction.Success ? new LetScope(prefix, nested: true, Allocate)
            : new LetScope(prefix, nested: true);
        var raw = BindCalcScalarOperand(scope, "v", call.Arguments[0]);
        var text = scope.Bind("trim", $"TRIM({raw})");
        var value = scope.Bind("value", $"IF(ISBLANK({raw}),0,IF(ISLOGICAL({raw}),N({raw}),"
            + $"IF(ISTEXT({raw}),IF({text}=\"TRUE\",1,IF({text}=\"FALSE\",0,{raw})),{raw})))");
        var native = $"TEXT({raw},{WorkbookFormulaString(picture)})";
        var excel = $"TEXT({value},{WorkbookFormulaString(excelPicture)})";
        var calc = CalcRegexAvailable;
        if (calendar) { excel = FormatTextCalendar(scope, value, date, excel); }
        if (fraction.Success)
        {
            calc = scope.Bind("calc", CalcRegexAvailable);
            excel = FormatTextFraction(scope, value, fraction, excel, calc, numericFraction);
        }
        var result = scope.Finish(call, $"IF({calc},{native},IF(ISERROR({raw}),{raw},{excel}))");
        CheckNesting(result, call.Name);
        return result;

        string Allocate() => prefix + XlsxWriter.ColumnName(++ordinal);
    }

    private string FormatTextCalendar(LetScope scope, string value, string picture, string fallback)
    {
        var number = BindTextPictureNumber(scope, value);
        var serial = scope.Bind("ordinal", ApproximateDateFloor(number));
        // Five 400-year cycles avoid Excel's early serials and preserve weekdays.
        var shifted = scope.Bind("shifted", $"{serial}+IF({serial}<61,5*{GregorianCycleDays},0)");
        var historic = $"{serial}<{MinDateSerial}";
        string rendered;
        if (picture is "ddd" or "dddd" or "nnnn")
        {
            rendered = picture == "nnnn" ? $"TEXT({shifted},\"dddd\")&\", \"" : $"TEXT({shifted},\"{picture}\")";
        }
        else
        {
            // Invert the Julian day number before the Gregorian cutover. The
            // epoch 1899-12-30 is JDN 2415019, plus 32082 for this Julian algorithm.
            var julian = scope.Bind("julian", $"{serial}+2447101");
            var cycle = scope.Bind("cycle", $"INT((4*{julian}+3)/1461)");
            var rest = scope.Bind("rest", $"{julian}-INT(1461*{cycle}/4)");
            var march = scope.Bind("march", $"INT((5*{rest}+2)/153)");
            var offset = scope.Bind("offset", $"INT({march}/10)");
            var year = scope.Bind("outyear", $"IF({historic},{cycle}-4800+{offset},YEAR({shifted})-IF({serial}<61,2000,0))");
            var month = scope.Bind("outmonth", $"IF({historic},{march}+3-12*{offset},MONTH({shifted}))");
            var day = scope.Bind("outday", $"IF({historic},{rest}-INT((153*{march}+2)/5)+1,DAY({shifted}))");
            var shortYear = $"IF({year}<100,{year}&\"\",TEXT(MOD({year},100),\"00\"))";
            var fullYear = $"TEXT({year},\"0000\")";
            var mm = $"TEXT({month},\"00\")";
            var dd = $"TEXT({day},\"00\")";
            rendered = picture switch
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
        return $"IF(ISNUMBER({number}),IF(AND({serial}>=-693595,{serial}<={MaxDateSerial}),{rendered},#VALUE!),{fallback})";
    }

    private string BindTextPictureNumber(LetScope scope, string value)
    {
        var (date, _) = BindValueDate(scope, $"TRIM({value})");
        return scope.Bind("number", $"IF(ISTEXT({value}),IF(TRIM({value})=\"\",{value},"
            + $"IFERROR({date},IFERROR(VALUE({value}),{value}))),{value})");
    }
}
