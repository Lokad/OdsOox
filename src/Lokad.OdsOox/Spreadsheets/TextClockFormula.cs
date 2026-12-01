using System.Text.RegularExpressions;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string CalcUnixEpochSerial = "25569";
    private const string MillisecondsPerDay = "86400000";
    private const string SecondsPerDay = "86400";
    private static readonly Regex TextClockPattern = new(
        @"\A(?:(?<h>hh?)(?::(?<m>mm?)(?::(?<s>ss?))?)?|(?<m>mm?):(?<s>ss?)|(?<s>ss?))(?<digits>\.0{1,9})?(?<meridiem> am/pm)?\z",
        TextPictureOptions);
    private static readonly Regex TextElapsedPattern = new(
        @"\A(?:\[(?<h>hh?)\](?::(?<m>mm?)(?::(?<s>ss?))?)?|\[(?<m>mm?)\](?::(?<s>ss?))?|\[(?<s>ss?)\])(?<digits>\.0{1,9})?\z",
        TextPictureOptions);

    private enum ElapsedClockField { None, Hours, Minutes, Seconds }
    private readonly record struct TextClockPicture(
        string? Date, char Separator, int Hours, int Minutes, int Seconds, int FractionDigits, bool Meridiem, ElapsedClockField Bracket)
    {
        public bool IsElapsed => Date is null && Bracket != ElapsedClockField.None;
    }
    private readonly record struct TextClockSeconds(string Whole, string Fraction);
    private readonly record struct TextCombinedClock(TextClockSeconds Time, TextCalendarFields Date);

    private static TextClockPicture? ParseTextClockPicture(string authored, string picture)
    {
        string? date = null;
        var separator = ' ';
        var split = picture.IndexOfAny([' ', '"', '\\']);
        if (split > 0 && picture[..split] is var prefix
            && IsTextCalendarPicture(prefix) && prefix.IndexOfAny(['-', '/', '.']) >= 0)
        {
            date = prefix;
            var tail = picture.AsSpan(split);
            var length = tail[0] == ' ' ? 1 : tail.StartsWith("\"t\"") ? 3 : tail.StartsWith("\\t") ? 2 : 0;
            if (length == 0) { return null; }
            separator = length == 1 ? ' ' : authored[split + 1];
            picture = picture[(split + length)..];
        }
        var elapsed = picture.StartsWith('[');
        var match = (elapsed ? TextElapsedPattern : TextClockPattern).Match(picture);
        if (!match.Success) { return null; }
        var meridiem = match.Groups["meridiem"].Success;
        var hours = match.Groups["h"].Length;
        var minutes = match.Groups["m"].Length;
        var seconds = match.Groups["s"].Length;
        var digits = Math.Max(0, match.Groups["digits"].Length - 1);
        if (meridiem && hours == 0 || digits > 0 && seconds == 0) { return null; }
        var elapsedField = !elapsed ? ElapsedClockField.None
            : hours != 0 ? ElapsedClockField.Hours : minutes != 0 ? ElapsedClockField.Minutes : ElapsedClockField.Seconds;
        return new(date, separator, hours, minutes, seconds, digits, meridiem, elapsedField);
    }

    private string BindTextClockNumber(LetScope scope, string value)
    {
        var text = BindValueText(scope, value);
        var (parsed, _, _) = BindValueCalendar(scope, text);
        return scope.Bind("number", $"IF(ISTEXT({value}),IF({text}=\"\",{value},"
            + $"IFERROR({parsed},IFERROR(VALUE({value}),{value}))),{value})");
    }

    private static TextClockSeconds BindClockSeconds(LetScope scope, string days, string stem)
    {
        var day = BindApproximateSignedFloor(scope, stem + "day", days, pointwise: false);
        var fraction = scope.Bind(stem + "fraction", $"STANDARDIZE({days},{day},1)");
        var raw = scope.Bind(stem + "raw", $"IF(OR(SIGN({fraction})<=0,SIGN(STANDARDIZE({fraction},1,1))>=0),0,{fraction}*{SecondsPerDay})");
        var precision = $"IF(ABS({days})<1,9,MAX(2,MIN(9,10+INT(-LOG10(ABS({days}))))))";
        var rounded = scope.Bind(stem + "rounded", $"ROUND({raw},{precision})");
        var seconds = scope.Bind(stem + "seconds", $"IF(SIGN(STANDARDIZE({rounded},{SecondsPerDay},1))>=0,{raw},{rounded})");
        return BindClockParts(scope, seconds, stem);
    }

    private static TextClockSeconds BindClockParts(LetScope scope, string seconds, string stem)
    {
        var whole = BindExactFloor(scope, stem + "whole", seconds);
        return new(whole, scope.Bind(stem + "sub", $"STANDARDIZE({seconds},{whole},1)"));
    }

    private static TextCombinedClock BindCombinedTextClock(LetScope scope, string number)
    {
        // Calc shifts the null date to the calendar epoch before formatting.
        var days = scope.Bind("epoch", $"STANDARDIZE({number},{CalcUnixEpochSerial},1)");
        var day = BindExactFloor(scope, "epoch", days);
        var rounded = scope.Bind("dayseconds", $"ROUND(STANDARDIZE({days},{day},1)*{SecondsPerDay},7)");
        var adjusted = scope.Bind("combined", $"IF(SIGN(STANDARDIZE({rounded},{SecondsPerDay},1))>=0,{day}+1,{days})");
        var time = BindClockSeconds(scope, adjusted, "combined");
        return new(time, BindCombinedClockDate(scope, number, adjusted));
    }

    private static TextCalendarFields BindCombinedClockDate(LetScope scope, string number, string days)
    {
        // The Gregorian calendar receives a whole number of milliseconds.
        var millisDays = scope.Bind("millis", $"ROUND({days}*{MillisecondsPerDay},0)/{MillisecondsPerDay}");
        var ordinal = BindExactFloor(scope, "calendar", millisDays);
        var serial = scope.Bind("serial", $"{ordinal}+{CalcUnixEpochSerial}");
        // Project Gregorian years into Excel's 2000–2399 cycle. Julian fields
        // use the actual ordinal, including years before the common era.
        var cycles = scope.Bind("cycles", $"INT(({serial}-36526)/{GregorianCycleDays})");
        var shifted = scope.Bind("shifted", $"{serial}-{cycles}*{GregorianCycleDays}");
        var fields = BindTextCalendarFields(scope, new(number, serial, shifted), $"YEAR({shifted})+400*{cycles}");
        var year = scope.Bind("signedyear", $"IF({fields.Year}<=0,{fields.Year}-1,{fields.Year})");
        return fields with { Year = year };
    }

    private static string FormatTextClock(LetScope scope, string number, TextClockSeconds parts, TextClockPicture picture, string fallback)
    {
        var clock = RenderTextClock(scope, parts, picture);
        return $"IF(ISNUMBER({number}),{clock},{fallback})";
    }

    private static string FormatElapsedTextClock(LetScope scope, string number, string duration, TextClockPicture picture, string fallback)
    {
        var precision = picture.FractionDigits;
        var round = $"ROUND({duration},{Dimension(precision)})";
        if (precision > 0)
        {
            // Calc keeps integers and skips integer rounding when the scaled
            // value is already separated from its neighbors by at least one.
            var scale = "1" + new string('0', precision);
            var scaled = scope.Bind("elapsedscaled", $"{duration}*{scale}");
            var integral = $"SIGN(STANDARDIZE({duration},QUOTIENT({duration},1),1))=0";
            var wide = $"SIGN(STANDARDIZE({scaled},{Binary64IntegralLimit},1))>=0";
            round = $"IF({integral},{duration},IF({wide},{scaled}/{scale},{round}))";
        }
        var rounded = scope.Bind("elapsed", round);
        var clock = RenderTextClock(scope, BindClockParts(scope, rounded, "elapsed"), picture);
        var sign = $"IF(AND(SIGN({number})<0,SIGN({rounded})>0),\"-\",\"\")";
        const string maxSeconds = "4294967295";
        return $"IF(ISNUMBER({number}),IF(SIGN(STANDARDIZE({rounded},{maxSeconds},1))>0,\"#FMT\",{sign}&{clock}),{fallback})";
    }

    private static string FormatCombinedTextClock(LetScope scope, string number, TextCombinedClock input,
        TextClockPicture picture, string date, string fallback)
    {
        var clock = RenderTextClock(scope, input.Time, picture);
        var calendar = RenderTextDate(input.Date, date, signedYear: true);
        var separator = WorkbookFormulaString(picture.Separator.ToString());
        // Calc's date interval spans civil years −32768 through 32767.
        return $"IF(ISNUMBER({number}),IF(AND({number}>=-12661859,{number}<=11274307),{calendar}&{separator}&{clock},\"#FMT\"),{fallback})";
    }

    private static string RenderTextClock(LetScope scope, TextClockSeconds parts, TextClockPicture picture)
    {
        var (whole, fraction) = parts;
        List<string> fields = [];
        string? hour = null;
        if (picture.Hours > 0)
        {
            hour = scope.Bind("hours", $"QUOTIENT({whole},3600)");
            fields.Add(Field(picture.Meridiem ? $"IF(MOD({hour},12)=0,12,MOD({hour},12))" : hour,
                picture.Hours, ElapsedClockField.Hours));
        }
        if (picture.Minutes > 0)
        {
            var minute = $"QUOTIENT({whole},60)";
            fields.Add(Field(picture.IsElapsed && picture.Bracket == ElapsedClockField.Minutes ? minute : $"MOD({minute},60)",
                picture.Minutes, ElapsedClockField.Minutes));
        }
        if (picture.Seconds > 0)
        {
            fields.Add(Field(picture.IsElapsed && picture.Bracket == ElapsedClockField.Seconds ? whole : $"MOD({whole},60)",
                picture.Seconds, ElapsedClockField.Seconds));
        }
        var rendered = string.Join("&\":\"&", fields);
        if (picture.FractionDigits > 0)
        {
            var scale = "1" + new string('0', picture.FractionDigits);
            var scaled = scope.Bind("digits", $"{fraction}*{scale}");
            var rounded = scope.Bind("rounddigits", $"ROUND({scaled},0)");
            var subsecond = !picture.IsElapsed
                ? $"IF({rounded}>={scale},{BindExactFloor(scope, "subseconds", scaled)},{rounded})" : rounded;
            rendered += $"&\".\"&{Digits(subsecond, picture.FractionDigits)}";
        }
        if (picture.Meridiem)
        {
            rendered += $"&\" \"&TEXT({hour}/24,\"AM/PM\")";
        }
        return rendered;

        string Field(string value, int width, ElapsedClockField kind)
        {
            var digits = Digits(value, width);
            // In a date-time picture Calc preserves the brackets around the clock field.
            return picture.Date is not null && picture.Bracket == kind ? $"CHAR(91)&{digits}&CHAR(93)" : digits;
        }

        static string Digits(string value, int width) => $"TEXT({value},\"{new string('0', width)}\")";
    }
}
