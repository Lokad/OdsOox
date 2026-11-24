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
