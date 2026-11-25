using System.Globalization;

namespace Lokad.OdsOox;

internal static class OdfDrawingCoordinates
{
    private const string Whitespace = " \t\r\n";

    public static ReadOnlySpan<char> Take(ref ReadOnlySpan<char> text)
    {
        var end = text.IndexOfAny(Whitespace);
        if (end < 0) { var result = text; text = []; return result; }
        var token = text[..end]; text = text[end..].TrimStart(Whitespace); return token;
    }

    public static (long X, long Y, long Width, long Height) ViewBox(string box, ConversionContext context)
    {
        var remaining = box.AsSpan().Trim(Whitespace);
        Span<long> bounds = stackalloc long[4];
        for (var index = 0; index < bounds.Length; index++)
        {
            bounds[index] = Integer(Take(ref remaining), "A drawing path integer is malformed.",
                "A drawing path coordinate or decimal precision exceeds the native range.", context);
        }
        if (!remaining.IsEmpty || bounds[2] < 0 || bounds[3] < 0)
        { context.Invalid("A drawing path view box requires four integers and nonnegative dimensions."); }
        return (bounds[0], bounds[1], bounds[2], bounds[3]);
    }

    public static long Integer(ReadOnlySpan<char> text, string invalid, string limit, ConversionContext context)
    {
        var digits = text.Length > 0 && text[0] is '+' or '-' ? text[1..] : text;
        if (digits.IsEmpty) { context.Invalid(invalid); }
        for (var index = 0; index < digits.Length;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(4096, digits.Length - index);
            if (digits.Slice(index, count).IndexOfAnyExceptInRange('0', '9') >= 0) { context.Invalid(invalid); }
            index += count;
        }
        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, limit); }
        return value;
    }
}
