using System.Globalization;

namespace Lokad.OdsOox;

internal readonly record struct OdfCellReference(int Column, int Row, bool AbsoluteColumn, bool AbsoluteRow);

internal static class OdfCellAddress
{
    // Used by print areas and drawing endpoints; formulas have their own relative-reference grammar.
    public static (int Column, int Row)? Read(ReadOnlySpan<char> source, string sheet, ConversionContext context)
    {
        return ReadReference(source, sheet, context) is { } value ? (value.Column, value.Row) : null;
    }

    public static OdfCellReference? ReadReference(ReadOnlySpan<char> source, string sheet, ConversionContext context)
        => ReadReference(source, sheet, false, context, out _);

    public static OdfCellReference? ReadQualifiedReference(ReadOnlySpan<char> source, string defaultSheet, ConversionContext context, out string sheet)
        => ReadReference(source, defaultSheet, true, context, out sheet);

    private static OdfCellReference? ReadReference(ReadOnlySpan<char> source, string defaultSheet, bool allowOtherSheet, ConversionContext context, out string sheet)
    {
        sheet = defaultSheet;
        var text = source.Trim(); var quoted = false; var dot = -1;
        for (var i = 0; i < text.Length; i++)
        {
            if ((i & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
            if (text[i] == '\'')
            { if (quoted && i + 1 < text.Length && text[i + 1] == '\'') { i++; } else { quoted = !quoted; } }
            else if (!quoted && text[i] == '.') { dot = i; }
            else if (!quoted && text[i] == '#')
            { context.Unsupported("An external cell reference has no native mapping and is omitted."); return null; }
        }
        if (quoted) { context.Invalid("An ODF cell reference has an unclosed sheet-name quote."); }
        if (dot >= 0)
        {
            var name = text[..dot].TrimStart('$');
            if (!name.IsEmpty)
            {
                string decoded;
                if (name[0] == '\'' && name.Length >= 2 && name[^1] == '\'') { decoded = name[1..^1].ToString().Replace("''", "'", StringComparison.Ordinal); }
                else { if (name.IndexOf('\'') >= 0) { context.Invalid("An ODF cell-reference sheet name is malformed."); } decoded = name.ToString(); }
                if (!allowOtherSheet && !string.Equals(decoded, defaultSheet, StringComparison.Ordinal))
                { context.Unsupported("A cell reference points to another sheet and is omitted."); return null; }
                sheet = decoded;
            }
            text = text[(dot + 1)..];
        }
        var at = 0; var absoluteColumn = at < text.Length && text[at] == '$'; if (absoluteColumn) { at++; } var letters = at;
        while (at < text.Length && char.IsAsciiLetter(text[at])) { at++; }
        var endColumn = at; var absoluteRow = at < text.Length && text[at] == '$'; if (absoluteRow) { at++; } var digits = at;
        while (at < text.Length && text[at] is >= '0' and <= '9') { at++; }
        if (endColumn == letters || digits == at || at != text.Length || text[digits..].IndexOfAnyExcept('0') < 0) { context.Invalid("An ODF cell address is malformed."); }
        if (endColumn - letters > 3) { Limit(); }
        var column = 0; for (var i = letters; i < endColumn; i++) { column = column * 26 + char.ToUpperInvariant(text[i]) - 'A' + 1; }
        if (column > 16384) { Limit(); }
        if (!int.TryParse(text[digits..], NumberStyles.None, CultureInfo.InvariantCulture, out var row) || row > 1048576) { Limit(); }
        return new(column, row, absoluteColumn, absoluteRow);
        void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An ODF cell reference exceeds native worksheet bounds.");
    }
}
