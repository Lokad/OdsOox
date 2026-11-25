using System.Globalization;

namespace Lokad.OdsOox;

internal sealed class WordStyleNames(IMemoryReservation scratch, ConversionContext context)
{
    internal const int MaximumLength = 253;
    internal const string AsianSuffix = " (East Asian)";
    internal const string ContextualSuffix = " (contextual spacing)";
    private readonly HashSet<string> occupied = new(StringComparer.Ordinal);
    private long retained = 65536;

    public static bool Fits(string name) => name.Length is > 0 and <= MaximumLength
        && name.AsSpan().Trim().Length == name.Length && !name.AsSpan().ContainsAny(",\t\r");

    public bool Add(string name)
    {
        if (occupied.Contains(name)) { return false; }
        retained = checked(retained + 256 + name.Length * 4L);
        context.Grow(scratch, retained);
        occupied.Add(name);
        return true;
    }

    public string Replacement(string source, string id, string suffix, string emptyName)
    {
        var stem = source.AsSpan().Trim();
        if (stem.IsEmpty) { stem = emptyName.AsSpan().Trim(); }
        if (stem.IsEmpty) { stem = "Style"; }
        // Keep a distinguishing marker even after trimming or truncation. It
        // also keeps a repaired label from accidentally becoming a Word built-in.
        Span<char> prefix = stackalloc char[MaximumLength];
        for (long attempt = 0; ; attempt++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var marker = attempt == 0 ? " (" + id + ")" : " (" + id + "-" + attempt.ToString(CultureInfo.InvariantCulture) + ")";
            var length = CopyPrefix(stem, prefix[..(MaximumLength - suffix.Length - marker.Length)]);
            var name = string.Concat(prefix[..length].TrimEnd(), marker, suffix);
            if (Add(name)) { return name; }
        }

        static int CopyPrefix(ReadOnlySpan<char> source, Span<char> output)
        {
            var written = 0;
            for (var i = 0; i < source.Length && written < output.Length; i++)
            {
                var value = source[i];
                if (char.IsHighSurrogate(value))
                {
                    if (written + 2 > output.Length) { break; }
                    source.Slice(i, 2).CopyTo(output[written..]);
                    written += 2;
                    i++;
                    continue;
                }
                if (value == '\r' && i + 1 < source.Length && source[i + 1] == '\n') { i++; }
                output[written++] = value switch { ',' => '\uff0c', '\t' => ' ', '\r' => '\n', _ => value };
            }
            return written;
        }
    }
}
