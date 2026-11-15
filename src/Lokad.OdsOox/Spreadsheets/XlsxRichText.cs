using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal static class XlsxRichText
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static bool Required(string value, IReadOnlyList<TextRun> runs, SpreadsheetStyles styles, int style, ConversionContext context)
    {
        if (runs.Any(run => run.Font.HasLatinFormatting)) { return true; }
        var fonts = styles.CellFonts(style);
        var previous = TextScript.Latin;
        if (runs.Count == 0) { return fonts.HasVariants && Different(0, value.Length, fonts); }
        foreach (var run in runs)
        {
            if (Different(run.Start, run.Length, styles.RunFonts(style, run.Font))) { return true; }
        }
        return false;

        bool Different(int offset, int length, FontSet current)
        {
            var end = offset + length;
            while (offset < end)
            {
                var segment = OdfTextScript.Next(value.AsSpan(offset, end - offset), previous, context);
                if (current.Select(segment.Script) != fonts.Latin) { return true; }
                previous = segment.Script; offset += segment.Length;
            }
            return false;
        }
    }

    public static async Task<TextScript> WriteAsync(XmlWriter writer, string value, int start, int length, FontSet fonts, TextScript previous, bool trackScripts, ConversionContext context)
    {
        if (!trackScripts || !fonts.HasVariants || length == 0)
        {
            await Run(start, length, fonts.Latin).ConfigureAwait(false);
            if (trackScripts)
            { foreach (var rune in value.AsSpan(start, length).EnumerateRunes()) { context.CancellationToken.ThrowIfCancellationRequested(); previous = OdfTextScript.Advance(rune, previous); } }
            return previous;
        }
        var end = start + length;
        while (start < end)
        {
            var segment = OdfTextScript.Next(value.AsSpan(start, end - start), previous, context);
            await Run(start, segment.Length, fonts.Select(segment.Script)).ConfigureAwait(false);
            previous = segment.Script; start += segment.Length;
        }
        return previous;

        async Task Run(int offset, int count, FontSpec font)
        {
            await writer.WriteStartElementAsync(null, "r", Main).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "rPr", Main).ConfigureAwait(false);
            await XlsxStyleWriter.WriteFontAsync(writer, font, true).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "t", Main).ConfigureAwait(false);
            await writer.WriteAttributeStringAsync("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve").ConfigureAwait(false);
            await XlsxWriter.WriteTextAsync(writer, offset == 0 && count == value.Length ? value : value.Substring(offset, count)).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
    }
}
