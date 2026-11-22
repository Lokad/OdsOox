using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal enum OdtTextTransform { None, Uppercase, Lowercase, Capitalize }

internal static class WordTextCase
{
    public static string? UppercaseLoss(ReadOnlySpan<char> text, string? language, CancellationToken cancellationToken)
    {
        var primaryLanguage = language.AsSpan();
        var separator = primaryLanguage.IndexOf('-');
        if (separator >= 0) { primaryLanguage = primaryLanguage[..separator]; }
        var greek = primaryLanguage.Equals("el", StringComparison.OrdinalIgnoreCase);
        var azerbaijani = primaryLanguage.Equals("az", StringComparison.OrdinalIgnoreCase);
        foreach (var rune in text.EnumerateRunes())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var value = rune.Value;
            if (value < 128)
            {
                if (value == 'i' && azerbaijani) { return Loss(value); }
                continue;
            }
            if (greek && (value is >= 0x03AC and <= 0x03AF or >= 0x03CC and <= 0x03CE)
                || value is 0x0345 or >= 0x2170 and <= 0x217F or >= 0x24D0 and <= 0x24E9)
            { return Loss(value); }
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                && !QualifiedLowercase(value)) { return Loss(value); }
        }
        return null;

        static string Loss(int scalar) => $"Word All Caps has no qualified uppercase display for U+{scalar.ToString("X4", CultureInfo.InvariantCulture)} in this text. Its original characters and case are retained.";
    }

    // Keep the casing boundary independent of the host ICU/NLS version. These ranges
    // cover the normal Latin, Greek, Cyrillic, Armenian and fullwidth pairs where Word
    // and Writer agree. The exclusions include older special cases and newer pairings.
    private static bool QualifiedLowercase(int value) => value switch
    {
        0x00B5 or 0x00DF or 0x0149 or 0x017F or 0x01F0 or 0x023F or 0x0240
            or 0x0250 or 0x0251 or 0x0252 or 0x025C or 0x0261 or 0x0265 or 0x0266
            or 0x026A or 0x026C or 0x0271 or 0x0282 or 0x0287 or 0x029D or 0x029E => false,
        0x0371 or 0x0373 or 0x0377 or >= 0x037B and <= 0x037D or 0x0390 or 0x03B0
            or 0x03D7 or 0x03D9 or 0x03F2 or 0x03F3 or 0x03F5 or 0x03F8 or 0x03FB => false,
        >= 0x1E96 and <= 0x1E9B => false,
        <= 0x02FF or >= 0x0370 and <= 0x0514 or >= 0x0561 and <= 0x0586
            or >= 0x1E00 and <= 0x1EFA or >= 0xFF41 and <= 0xFF5A => true,
        0x1D7D or 0x2C61 or 0x2C65 or 0x2C66 or 0x2C68 or 0x2C6A or 0x2C6C or 0x2C76 => true,
        _ => false
    };
}
