using System.Globalization;
using System.Text.RegularExpressions;

namespace Lokad.OdsOox.FixtureTool;

// Bounded native-calendar primitives for authored en-US calculation probes.
// These model the consumer's 1900 anomaly, independently of source-date intent.
internal static class NativeCalendarValues
{
    public static FormulaScalar Part(double serial, string component, bool date1904)
    {
        var day = Math.Floor(serial);
        if (day < 0 || day > (date1904 ? 2957003 : 2958465)) { return FormulaScalar.Failure("#NUM!"); }
        if (!date1904 && day is 0 or 60)
        { return FormulaScalar.Numeric(component == "YEAR" ? 1900 : component == "MONTH" ? day == 0 ? 1 : 2 : day == 0 ? 0 : 29); }
        var date = date1904 ? new DateTime(1904, 1, 1).AddDays(day)
            : new DateTime(1899, 12, 31).AddDays(day > 60 ? day - 1 : day);
        return FormulaScalar.Numeric(component == "YEAR" ? date.Year : component == "MONTH" ? date.Month : date.Day);
    }

    public static FormulaScalar MonthOffset(double serial, double months, bool monthEnd, bool date1904)
    {
        var day = Math.Truncate(serial);
        months = Math.Truncate(months);
        if (day < 0 || day > (date1904 ? 2957003 : 2958465) || months is < -120000 or > 120000)
        { return FormulaScalar.Failure("#NUM!"); }
        if (!date1904 && day < 61) { throw new FormatException("Native month-offset probes require the Gregorian serial range."); }
        var epoch = date1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 30);
        try
        {
            var result = epoch.AddDays(day).AddMonths((int)months);
            if (monthEnd) { result = new DateTime(result.Year, result.Month, DateTime.DaysInMonth(result.Year, result.Month)); }
            if (!date1904 && result < new DateTime(1900, 3, 1))
            { throw new FormatException("Native month-offset probes require the Gregorian serial range."); }
            return result < epoch ? FormulaScalar.Failure("#NUM!") : FormulaScalar.Numeric((result - epoch).Days);
        }
        catch (ArgumentOutOfRangeException) { return FormulaScalar.Failure("#NUM!"); }
    }

    public static FormulaScalar CountWorkdays(double start, double end, FormulaScalar weekend, IReadOnlyList<double> holidays, bool date1904)
    {
        if (WeekMask(weekend) is not { } mask) { return FormulaScalar.Failure("#VALUE!"); }
        start = Math.Floor(start);
        end = Math.Floor(end);
        var low = Math.Min(start, end);
        var high = Math.Max(start, end);
        if (low < 0 || high > (date1904 ? 2957003 : 2958465)) { return FormulaScalar.Failure("#NUM!"); }
        if (!date1904 && low < 61) { throw new FormatException("Native workday probes require real dates on or after March 1, 1900."); }
        var epoch = date1904 ? new DateOnly(1904, 1, 1) : new DateOnly(1899, 12, 30);
        var startDate = epoch.AddDays((int)low);
        var count = (int)(high - low) + 1;
        var workdays = count / 7 * mask.Count(c => c == '0');
        for (var day = 0; day < count % 7; day++)
        {
            if (Works(mask, startDate.AddDays(day))) { workdays++; }
        }
        foreach (var holiday in holidays.Select(Math.Floor).Distinct())
        {
            if (holiday >= low && holiday <= high && Works(mask, epoch.AddDays((int)holiday))) { workdays--; }
        }
        return FormulaScalar.Numeric(start <= end ? workdays : -workdays);
    }

    public static FormulaScalar MoveWorkdays(double start, double offset, FormulaScalar weekend, IReadOnlyList<double> holidays, bool date1904)
    {
        if (WeekMask(weekend) is not { } mask || mask == "1111111") { return FormulaScalar.Failure("#VALUE!"); }
        var last = date1904 ? 2957003 : 2958465;
        start = Math.Truncate(start);
        offset = Math.Truncate(offset);
        if (start < 0 || start > last || Math.Abs(offset) > last) { return FormulaScalar.Failure("#NUM!"); }
        // The one pre-March native origin exercised is the boundary just before
        // day 61. Its weekday is immaterial because the origin is excluded.
        if (!date1904 && start < 61 && !(start == 60 && offset > 0))
        { throw new FormatException("Native offset probes need a real origin or a forward crossing from serial 60."); }
        var epoch = date1904 ? new DateOnly(1904, 1, 1) : new DateOnly(1899, 12, 30);
        var direction = Math.Sign(offset);
        var remaining = (int)Math.Abs(offset);
        var serial = (int)start;
        var excluded = holidays.Select(value => (int)Math.Truncate(value)).ToHashSet();
        while (remaining > 0)
        {
            serial += direction;
            if (serial < (date1904 ? 0 : 61) || serial > last) { return FormulaScalar.Failure("#NUM!"); }
            if (Works(mask, epoch.AddDays(serial)) && !excluded.Contains(serial)) { remaining--; }
        }
        return FormulaScalar.Numeric(serial);
    }

    private static string? WeekMask(FormulaScalar value)
    {
        if (value.Text is { } text)
        { return text.Length == 7 && text.All(c => c is '0' or '1') ? text : null; }
        if (value.Number is not { } number || number != Math.Truncate(number)) { return null; }
        var first = number switch
        {
            >= 1 and <= 7 => ((int)number + 4) % 7,
            >= 11 and <= 17 => ((int)number + 2) % 7,
            _ => -1
        };
        if (first < 0) { return null; }
        Span<char> mask = stackalloc char[7];
        mask.Fill('0');
        mask[first] = '1';
        if (number <= 7) { mask[(first + 1) % 7] = '1'; }
        return mask.ToString();
    }

    private static bool Works(string mask, DateOnly date) => mask[((int)date.DayOfWeek + 6) % 7] == '0';

    public static FormulaScalar Parse(string text, bool date1904)
    {
        // Pin the probe's two-digit window; never use the machine's current year.
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.DateTimeFormat.Calendar.TwoDigitYearMax = 2029;
        // The native DATEVALUE parser accepts combined dates with extended hours.
        var extended = Regex.Match(text, @"^(\d{4}-\d{2}-\d{2}) (\d+):(\d{2}):(\d{2})(\.\d+)?$", RegexOptions.CultureInvariant);
        DateTime date; double time = 0;
        if (extended.Success)
        {
            if (!DateTime.TryParseExact(extended.Groups[1].Value, "yyyy-MM-dd", culture, DateTimeStyles.None, out date)
                || !int.TryParse(extended.Groups[2].Value, out var hours) || hours > 9999
                || int.Parse(extended.Groups[3].Value, CultureInfo.InvariantCulture) > 59
                || int.Parse(extended.Groups[4].Value, CultureInfo.InvariantCulture) > 59) { return FormulaScalar.Failure("#VALUE!"); }
            time = hours / 24.0 + int.Parse(extended.Groups[3].Value, CultureInfo.InvariantCulture) / 1440.0
                + double.Parse(extended.Groups[4].Value + extended.Groups[5].Value, CultureInfo.InvariantCulture) / 86400.0;
        }
        else if (text.Contains('/') || text.Contains('-'))
        {
            if (text.Contains('T') || !DateTime.TryParse(text, culture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault, out date))
            { return FormulaScalar.Failure("#VALUE!"); }
        }
        else if (!DateTime.TryParseExact(text, ["MMM yyyy", "MMMM yyyy"], culture, DateTimeStyles.None, out date))
        { return FormulaScalar.Failure("#VALUE!"); }
        var epoch = date1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 31);
        if (date.Date < epoch || !date1904 && date.Year < 1900) { return FormulaScalar.Failure("#VALUE!"); }
        return FormulaScalar.Numeric(Math.Floor((date.Date - epoch).Days + (!date1904 && date >= new DateTime(1900, 3, 1) ? 1 : 0) + time));
    }
}
