using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal static class SpreadsheetPrintAreas
{
    public static void Read(string? source, string sheet, SheetNames sheets, int index, IMemoryBudget budget, ConversionContext context)
    {
        if (source is null) { return; }
        using var scratch = context.Reserve(budget, checked(65536 + source.Length * 16L));
        var output = new StringBuilder(); var prefix = "'" + sheet.Replace("'", "''", StringComparison.Ordinal) + "'!"; var position = 0;
        while (position < source.Length)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            while (position < source.Length && Space(source[position])) { if ((position & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); } position++; }
            if (position == source.Length) { break; }
            var begin = position; var quote = false; var colon = -1;
            while (position < source.Length && (quote || !Space(source[position])))
            {
                if ((position & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
                var c = source[position];
                if (c == '\'')
                {
                    if (quote && position + 1 < source.Length && source[position + 1] == '\'') { position += 2; continue; }
                    quote = !quote;
                }
                else if (!quote && c == ':') { if (colon >= 0) { context.Invalid("A print range has multiple separators."); } colon = position; }
                position++;
            }
            if (quote) { context.Invalid("A print range has an unclosed sheet-name quote."); }
            var first = Endpoint(source.AsSpan(begin, (colon < 0 ? position : colon) - begin));
            var last = colon < 0 ? first : Endpoint(source.AsSpan(colon + 1, position - colon - 1));
            if (first is not { } a || last is not { } b) { continue; }
            var area = prefix + Address(Math.Min(a.Column, b.Column), Math.Min(a.Row, b.Row));
            if (a != b) { area += ":" + Address(Math.Max(a.Column, b.Column), Math.Max(a.Row, b.Row)); }
            if (output.Length + area.Length + 1 > 8192) { Limit("A native print-area expression exceeds the supported 8192-character formula bound."); }
            if (output.Length != 0) { output.Append(','); } output.Append(area);
        }
        if (output.Length != 0) { sheets.SetPrintArea(index, output.ToString()); }

        (int Column, int Row)? Endpoint(ReadOnlySpan<char> text)
        {
            var quoted = false; var dot = -1;
            for (var i = 0; i < text.Length; i++)
            {
                if ((i & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
                if (text[i] == '\'') { if (quoted && i + 1 < text.Length && text[i + 1] == '\'') { i++; } else { quoted = !quoted; } }
                else if (!quoted && text[i] == '.') { dot = i; }
                else if (!quoted && text[i] == '#') { context.Unsupported("External print ranges have no native workbook mapping; the range is omitted."); return null; }
            }
            if (dot >= 0)
            {
                var name = text[..dot].TrimStart('$');
                if (!name.IsEmpty)
                {
                    string decoded;
                    if (name[0] == '\'' && name.Length >= 2 && name[^1] == '\'') { decoded = name[1..^1].ToString().Replace("''", "'", StringComparison.Ordinal); }
                    else { if (name.IndexOf('\'') >= 0) { context.Invalid("A print-range sheet name is malformed."); } decoded = name.ToString(); }
                    if (!string.Equals(decoded, sheet, StringComparison.Ordinal)) { context.Unsupported("A print range refers to another sheet and is omitted."); return null; }
                }
                text = text[(dot + 1)..];
            }
            var at = 0; if (at < text.Length && text[at] == '$') { at++; } var letters = at;
            while (at < text.Length && char.IsAsciiLetter(text[at])) { at++; }
            var endColumn = at; if (at < text.Length && text[at] == '$') { at++; } var digits = at;
            while (at < text.Length && text[at] is >= '0' and <= '9') { at++; }
            if (endColumn == letters || digits == at || at != text.Length || text[digits..].IndexOfAnyExcept('0') < 0) { context.Invalid("A print-range cell address is malformed."); }
            if (endColumn - letters > 3) { Limit("A print range exceeds the native column bound."); }
            var column = 0; for (var i = letters; i < endColumn; i++) { column = column * 26 + char.ToUpperInvariant(text[i]) - 'A' + 1; }
            if (column > 16384) { Limit("A print range exceeds native worksheet bounds."); }
            if (!int.TryParse(text[digits..], NumberStyles.None, CultureInfo.InvariantCulture, out var row) || row > 1048576) { Limit("A print range exceeds native worksheet bounds."); }
            return (column, row);
        }
        static string Address(int column, int row) => "$" + XlsxWriter.ColumnName(column) + "$" + row.ToString(CultureInfo.InvariantCulture);
        void Limit(string message) => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, message);
        static bool Space(char c) => c is ' ' or '\t' or '\r' or '\n';
    }
}
