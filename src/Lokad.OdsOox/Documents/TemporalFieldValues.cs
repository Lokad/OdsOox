namespace Lokad.OdsOox;

// Validate XML Schema temporal lexical values without rounding, timezone conversion,
// consulting a clock, or imposing the spreadsheet serial-date range on document fields.
internal static class TemporalFieldValues
{
    public static bool Valid(string value, bool time)
    {
        var text = value.AsSpan().Trim();
        if (text.EndsWith("Z", StringComparison.Ordinal)) { text = text[..^1]; }
        else if (text.Length >= 6 && text[^3] == ':' && text[^6] is '+' or '-')
        {
            if (!Pair(text.Slice(text.Length - 5, 2), out var hours) || !Pair(text[^2..], out var minutes)
                || hours > 14 || minutes >= 60 || hours == 14 && minutes != 0) { return false; }
            text = text[..^6];
        }
        var split = text.IndexOf('T');
        if (split >= 0) { return Date(text[..split]) && Time(text[(split + 1)..]); }
        return time ? Time(text) : Date(text);
    }

    private static bool Date(ReadOnlySpan<char> text)
    {
        if (!text.IsEmpty && text[0] == '-') { text = text[1..]; }
        if (text.Length < 10 || text[^3] != '-' || text[^6] != '-') { return false; }
        var year = text[..^6];
        if (year.Length < 4 || year.Length > 4 && year[0] == '0' || year.IndexOfAnyExcept("0123456789") >= 0 || year.IndexOfAnyExcept('0') < 0) { return false; }
        var remainder = 0;
        foreach (var c in year[^4..]) { remainder = remainder * 10 + c - '0'; }
        if (!Pair(text.Slice(text.Length - 5, 2), out var month) || month is < 1 or > 12 || !Pair(text[^2..], out var day)) { return false; }
        var days = month == 2 ? remainder % 4 == 0 && (remainder % 100 != 0 || remainder % 400 == 0) ? 29 : 28 : month is 4 or 6 or 9 or 11 ? 30 : 31;
        return day >= 1 && day <= days;
    }

    private static bool Time(ReadOnlySpan<char> text)
    {
        if (text.Length < 8 || text[2] != ':' || text[5] != ':' || !Pair(text[..2], out var hours)
            || !Pair(text.Slice(3, 2), out var minutes) || !Pair(text.Slice(6, 2), out var seconds) || hours > 24 || minutes > 59 || seconds > 59) { return false; }
        var fraction = text.Length == 8 ? ReadOnlySpan<char>.Empty : text[8] == '.' ? text[9..] : text[8..];
        if (text.Length != 8 && (text[8] != '.' || fraction.IsEmpty || fraction.IndexOfAnyExcept("0123456789") >= 0)) { return false; }
        return hours != 24 || minutes == 0 && seconds == 0 && fraction.IndexOfAnyExcept('0') < 0;
    }

    public static bool Duration(string value, CancellationToken cancellationToken, out bool zero)
    {
        zero = true; var text = value.AsSpan().Trim();
        if (!text.IsEmpty && text[0] == '-') { text = text[1..]; }
        if (text.IsEmpty || text[0] != 'P') { return false; }
        var i = 1; var clock = false; var previous = -1; var fields = 0; var timeFields = 0;
        while (i < text.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (text[i] == 'T') { if (clock) { return false; } clock = true; i++; continue; }
            var start = i; Digits(text, ref i, ref zero);
            if (i == start) { return false; }
            var fraction = i < text.Length && text[i] == '.';
            if (fraction)
            {
                start = ++i; Digits(text, ref i, ref zero);
                if (i == start) { return false; }
            }
            if (i == text.Length) { return false; }
            var unit = text[i++]; var order = (clock, unit) switch { (false, 'Y') => 0, (false, 'M') => 1, (false, 'D') => 2, (true, 'H') => 3, (true, 'M') => 4, (true, 'S') => 5, _ => -1 };
            if (order <= previous || fraction && unit != 'S') { return false; }
            previous = order; fields++; if (clock) { timeFields++; }
        }
        return fields != 0 && (!clock || timeFields != 0);

    }

    private static void Digits(ReadOnlySpan<char> text, ref int index, ref bool zero)
    {
        var tail = text[index..]; var count = tail.IndexOfAnyExcept("0123456789");
        if (count < 0) { count = tail.Length; }
        zero &= tail[..count].IndexOfAnyExcept('0') < 0; index += count;
    }

    private static bool Pair(ReadOnlySpan<char> text, out int value)
    { value = 0; if (text.Length != 2 || !char.IsAsciiDigit(text[0]) || !char.IsAsciiDigit(text[1])) { return false; } value = (text[0] - '0') * 10 + text[1] - '0'; return true; }
}
