using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal static class DocumentAttribution
{
    public const string Dc = "http://purl.org/dc/elements/1.1/";
    public static async Task<string> ReadTextAsync(XmlPart xml, IMemoryBudget budget, ConversionContext context, bool trim, bool retain, int limit, Action<long> retainMemory)
    {
        xml.CheckAttributes();
        if (xml.Reader.IsEmptyElement) { return ""; }
        var depth = xml.Reader.Depth;
        using var temporary = context.Reserve(budget, 4096);
        var text = new StringBuilder();
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("Annotation metadata must contain character data only."); }
            if (xml.Reader.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)) { continue; }
            int size;
            while ((size = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
            {
                if (!retain) { continue; }
                if (limit != 0 && text.Length + (long)size > limit)
                { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Annotation attribution exceeds the native Word author/initials domain; it is not truncated."); }
                context.Grow(temporary, checked(4096 + (text.Length + (long)size) * 8));
                text.Append(xml.TextChunk(size));
            }
        }
        if (!retain) { return ""; }
        var start = 0; var end = text.Length;
        if (trim)
        {
            while (start < end && text[start] is ' ' or '\t' or '\r' or '\n') { start++; }
            while (end > start && text[end - 1] is ' ' or '\t' or '\r' or '\n') { end--; }
        }
        retainMemory(4096 + (end - start) * 8L);
        return text.ToString(start, end - start);
    }

    public static string Date(string date, ConversionContext context)
    {
        if (date.IndexOf('T') < 0 || !TemporalFieldValues.Valid(date, false)) { context.Invalid("An annotation date is not an XML date-time."); }
        if (date.IndexOf('T') != 10)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An annotation date exceeds the native four-digit calendar domain."); }
        if (date.AsSpan(11, 2).SequenceEqual("24"))
        {
            // XML Schema permits end-of-day midnight. Emit its equivalent
            // next-day spelling for readers that reject hour 24.
            var day = DateOnly.ParseExact(date.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (day == DateOnly.MaxValue)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The annotation's end-of-day midnight exceeds the native calendar domain."); }
            date = day.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00" + date[13..];
        }
        return date;
    }
}
