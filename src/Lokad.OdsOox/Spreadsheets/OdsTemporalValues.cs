using System.Globalization;

namespace Lokad.OdsOox;

internal static class OdsTemporalValues
{
    private const decimal MaximumDays = 2958466;
    public const int Date1904Offset = 1462;
    private static readonly string[] DateTimeFormats = ["yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"];

    public static bool TryIsoTimestamp(ReadOnlySpan<char> text, out DateTime stamp)
        => DateTime.TryParseExact(text, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp);

    public static (CellKind Kind, string Value, string SourceValue) Date(string? value, bool date1904, ConversionContext context)
    {
        if (value is null) { context.Invalid("A date cell has no calendar value."); }
        var text = value.AsSpan().Trim();
        if (text.Length > 10 && (text.EndsWith("Z") || text[10..].IndexOfAny('+', '-') >= 0))
        {
            context.Fail(ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent,
                "Zoned dates have no lossless mapping to an XLSX numeric date; timezone conversion is not implemented.");
        }
        var hasTime = text.Length > 10;
        if (text.StartsWith("-") || text.IndexOf('-') > 4) { Limit(context, "The year is outside the supported XLSX calendar range."); }
        if (text.Length < 10) { context.Invalid("A date cell has an invalid Gregorian calendar date."); }
        if (!DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            context.Invalid("A date cell has an invalid Gregorian calendar date.");
        }
        long ticks = 0;
        if (hasTime)
        {
            var time = text[10..];
            if (time.StartsWith("T24:00:00") && (time.Length == 9 || time.Length > 10 && time[9] == '.' && time[10..].IndexOfAnyExcept('0') < 0))
            {
                if (day == DateOnly.MaxValue) { Limit(context, "The midnight date exceeds the XLSX calendar range."); }
                day = day.AddDays(1);
            }
            else
            {
                var point = time.IndexOf('.');
                var normalized = text;
                if (point >= 0)
                {
                    var fraction = time[(point + 1)..];
                    if (fraction.IsEmpty || fraction.IndexOfAnyExceptInRange('0', '9') >= 0) { context.Invalid("A date fraction is invalid."); }
                    fraction = fraction.TrimEnd('0');
                    if (fraction.Length > 7) { Limit(context, "Date fractions finer than 100 nanoseconds are not implemented."); }
                    normalized = text[..(10 + point + (fraction.IsEmpty ? 0 : 1 + fraction.Length))];
                }
                if (!TryIsoTimestamp(normalized, out var stamp))
                {
                    context.Invalid("A date cell has an invalid clock time.");
                }
                ticks = stamp.TimeOfDay.Ticks;
            }
        }
        if (day.Year < 1900) { Limit(context, "Dates before 1900 are outside the supported XLSX calendar range."); }
        var serial = day.DayNumber - new DateOnly(1899, 12, 31).DayNumber;
        if (day >= new DateOnly(1900, 3, 1)) { serial++; }
        if (date1904) { serial -= Date1904Offset; }
        var result = serial + ticks / (decimal)TimeSpan.TicksPerDay;
        if (Math.Floor((double)result) != serial)
        {
            Limit(context, "The date rounds across a calendar-day boundary in XLSX numeric precision.");
        }
        var original = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (hasTime) { original += "T" + new TimeOnly(ticks).ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture); }
        return (hasTime ? CellKind.DateTime : CellKind.Date, Invariant(result), original);
    }

    public static (string Value, string SourceValue) Duration(string? value, ConversionContext context)
    {
        if (value is null) { context.Invalid("A time cell has no duration value."); }
        var text = value.AsSpan().Trim();
        var negative = text.StartsWith("-");
        if (negative) { text = text[1..]; }
        if (!text.StartsWith("P")) { context.Invalid("A time cell must contain an XML duration."); }
        var position = 1;
        var time = false;
        var previous = -1;
        var fields = 0;
        var timeFields = 0;
        decimal total = 0;
        while (position < text.Length)
        {
            if (text[position] == 'T')
            {
                if (time) { context.Invalid("A duration contains duplicate time markers."); }
                time = true; position++; continue;
            }
            var start = position;
            while (position < text.Length && char.IsAsciiDigit(text[position])) { position++; }
            if (position == start) { context.Invalid("A duration field has no numeric value."); }
            var fraction = false;
            if (position < text.Length && text[position] == '.')
            {
                fraction = true;
                var decimals = ++position;
                while (position < text.Length && char.IsAsciiDigit(text[position])) { position++; }
                if (position == decimals) { context.Invalid("A duration fraction has no digits."); }
                if (text[decimals..position].TrimEnd('0').Length > 7) { Limit(context, "Duration fractions finer than 100 nanoseconds are not implemented."); }
            }
            if (position >= text.Length) { context.Invalid("A duration field has no unit."); }
            var numberText = text[start..position];
            if (fraction) { numberText = numberText.TrimEnd('0').TrimEnd('.'); }
            numberText = numberText.TrimStart('0');
            if (numberText.IsEmpty) { numberText = "0"; }
            var unit = text[position++];
            if (!time && unit is 'Y' or 'M')
            {
                context.Fail(ConversionFailure.UnsupportedContent, ConversionDiagnosticCode.UnsupportedContent, "Calendar-month/year durations have no fixed XLSX numeric duration mapping.");
            }
            var order = (time, unit) switch { (false, 'D') => 0, (true, 'H') => 1, (true, 'M') => 2, (true, 'S') => 3, _ => -1 };
            if (order <= previous || order < 0 || fraction && unit != 'S') { context.Invalid("Duration fields are invalid, duplicated or out of order."); }
            if (numberText.Length > 40) { Limit(context, "A duration exceeds the supported XLSX numeric range or precision."); }
            if (!decimal.TryParse(numberText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            {
                Limit(context, "A duration exceeds the supported XLSX numeric range or precision.");
            }
            var divisor = unit switch { 'D' => 1, 'H' => 24, 'M' => 1440, _ => 86400 };
            if (number >= MaximumDays * divisor) { Limit(context, "A duration exceeds the supported XLSX numeric range."); }
            total += number * (TimeSpan.TicksPerDay / divisor);
            if (total >= MaximumDays * TimeSpan.TicksPerDay) { Limit(context, "A duration exceeds the supported XLSX numeric range."); }
            previous = order; fields++;
            if (time) { timeFields++; }
        }
        if (fields == 0 || time && timeFields == 0) { context.Invalid("A duration must contain a value after its marker."); }
        if (negative && total != 0) { Limit(context, "Negative durations cannot display as time in the XLSX 1900 system."); }
        var days = total / TimeSpan.TicksPerDay;
        if ((double)days >= (double)MaximumDays) { Limit(context, "The duration rounds outside the supported XLSX numeric range."); }
        return (Invariant(days), System.Xml.XmlConvert.ToString(TimeSpan.FromTicks((long)total)));
    }

    private static string Invariant(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void Limit(ConversionContext context, string message) => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, message);
}
