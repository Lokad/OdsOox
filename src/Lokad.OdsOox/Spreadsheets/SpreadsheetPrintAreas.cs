using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal static class SpreadsheetPrintAreas
{
    public static bool Read(string? source, string sheet, SheetNames sheets, int index, IMemoryBudget budget, ConversionContext context)
    {
        if (source is null) { return false; }
        using var scratch = context.Reserve(budget, checked(65536 + source.Length * 16L));
        var output = new StringBuilder(); var prefix = "'" + sheet.Replace("'", "''", StringComparison.Ordinal) + "'!"; var position = 0;
        var ranges = 0; var singleColumn = false;
        while (position < source.Length)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            while (position < source.Length && Space(source[position])) { if ((position & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); } position++; }
            if (position == source.Length) { break; }
            ranges++;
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
            var first = OdfCellAddress.Read(source.AsSpan(begin, (colon < 0 ? position : colon) - begin), sheet, context);
            var last = colon < 0 ? first : OdfCellAddress.Read(source.AsSpan(colon + 1, position - colon - 1), sheet, context);
            if (first is not { } a || last is not { } b) { continue; }
            singleColumn = ranges == 1 && a.Column == b.Column && a.Row != b.Row;
            var area = prefix + Address(Math.Min(a.Column, b.Column), Math.Min(a.Row, b.Row));
            if (a != b) { area += ":" + Address(Math.Max(a.Column, b.Column), Math.Max(a.Row, b.Row)); }
            if (output.Length + area.Length + 1 > 8192) { Limit("A native print-area expression exceeds the supported 8192-character formula bound."); }
            if (output.Length != 0) { output.Append(','); } output.Append(area);
        }
        if (output.Length != 0) { sheets.SetPrintArea(index, output.ToString()); }
        return ranges == 1 && singleColumn;

        static string Address(int column, int row) => "$" + XlsxWriter.ColumnName(column) + "$" + row.ToString(CultureInfo.InvariantCulture);
        void Limit(string message) => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, message);
        static bool Space(char c) => c is ' ' or '\t' or '\r' or '\n';
    }
}
