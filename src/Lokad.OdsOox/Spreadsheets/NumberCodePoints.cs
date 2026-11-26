using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal static class NumberCodePoints
{
    public const string SheetPrefix = "_OdsOoxNumberCodePoints";
    public const string DefinedName = "_OdsOox.NumberCodePoints";
    public const int Rows = 2 * BelowOneRows + 1;
    public const int BelowOneRows = ExponentLimit * DigitsPerDecade;
    private const int ExponentLimit = 308;
    private const int DigitsPerDecade = 9;
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static async Task WriteAsync(XmlWriter writer, ConversionContext context, GeneratedSheetIndices? indices)
    {
        await writer.WriteStartElementAsync(null, "worksheet", Main).ConfigureAwait(false);
        await writer.WriteStartElementAsync(null, "sheetData", Main).ConfigureAwait(false);
        for (var index = 0; index < Rows; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            // Both the worksheet and its lookup vector are dense and in row order.
            await writer.WriteStartElementAsync(null, "row", Main).ConfigureAwait(false);
            await writer.WriteStartElementAsync(null, "c", Main).ConfigureAwait(false);
            await writer.WriteElementStringAsync(null, "v", Main, Threshold(index).ToString("R", CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await writer.WriteEndElementAsync().ConfigureAwait(false);
            if (indices is not null) { await indices.WriteCellAsync(writer, index + 1).ConfigureAwait(false); }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        if (indices is not null) { await indices.WriteRemainingRowsAsync(writer, Rows).ConfigureAwait(false); }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static double Threshold(int index)
    {
        if (index < 2) { return 0; } // The first two cutoffs lie below Excel's positive normal range.
        var digit = index % DigitsPerDecade + 1;
        var exponent = index / DigitsPerDecade - ExponentLimit;
        // Calc rounds the shortest round-trip decimal to fifteen digits. At a
        // decade boundary the rounding quantum is that of the previous decade.
        var mantissa = (digit == 1 ? 10 : digit) - 0.000000000000005m;
        if (digit == 1) { exponent--; }
        var boundary = double.Parse(FormattableString.Invariant($"{mantissa}E{exponent}"), CultureInfo.InvariantCulture);

        Span<char> buffer = stackalloc char[32];
        boundary.TryFormat(buffer, out var length, "R", CultureInfo.InvariantCulture);
        var shortest = buffer[..length];
        var separator = shortest.IndexOf('E');
        var actualExponent = separator < 0 ? 0 : int.Parse(shortest[(separator + 1)..], CultureInfo.InvariantCulture);
        var actualMantissa = decimal.Parse(separator < 0 ? shortest : shortest[..separator], CultureInfo.InvariantCulture);
        for (; actualExponent < exponent; actualExponent++) { actualMantissa /= 10; }
        for (; actualExponent > exponent; actualExponent--) { actualMantissa *= 10; }

        // The decimal cutoff rounds to this binary64 value. If its shortest
        // representation rounds down, the next binary64 value is the first match.
        return actualMantissa < mantissa ? Math.BitIncrement(boundary) : boundary;
    }
}

internal sealed partial class OpenFormula
{
    private static string BindNumberCodePoint(LetScope scope, string raw)
    {
        var prefix = scope.Prefix;
        var number = prefix + "num";
        var scale = prefix + "scale";
        var position = prefix + "pos";
        var nearest = prefix + "cut";
        var next = prefix + "next";
        var digit = prefix + "digit";
        const string minimum = "POWER(2,-1022)";
        var count = NumberCodePoints.Rows.ToString(CultureInfo.InvariantCulture);
        var belowOne = NumberCodePoints.BelowOneRows.ToString(CultureInfo.InvariantCulture);
        const string integerLimit = "POWER(2,53)";
        const string chunk = "1E15";
        const string table = NumberCodePoints.DefinedName;

        scope.Bind("num", $"IF(ISNUMBER({raw}),MAX(0,{raw}),0)");
        scope.Bind("scale", $"IF({number}<1E-290,POWER(2,54),1)");
        scope.Bind("pos", $"IF({number}>0,MATCH({number},{table},1),2)");
        scope.Bind("cut", $"IF({number}>0,INDEX({table},{position},1),0)");
        scope.Bind("next", $"IF({number}>0,INDEX({table},MIN({count},{position}+1),1),0)");
        // Native matching may consider adjacent binary values equal. Check
        // the selected cutoff and its successor with a signed difference.
        string CompareCutoff(string bound) => $"SIGN(STANDARDIZE({number}*{scale},{bound}*{scale},1))";
        var correction = $"IF({CompareCutoff(nearest)}<0,-1,IF(AND({position}<{count},{CompareCutoff(next)}>=0),1,0))";
        scope.Bind("digit", $"{position}+{correction}");

        var floor = $"QUOTIENT(MIN({number},{integerLimit}),1)";
        var exactInteger = $"AND({Difference(number, chunk)}>=0,{Difference(number, integerLimit)}<0,{Difference(number, floor)}=0)";
        var head = $"QUOTIENT({number},{chunk})";
        var integer = $"48+{head}+MIN(0,{Difference(number, head + "*" + chunk)})";
        var formatted = $"IF(AND({digit}<={belowOne},{Difference(number, "1E-14")}>=0),48,49+MOD({digit}-1,9))";
        return $"IF({raw}<0,45,IF({number}=0,48,IF({number}<{minimum},_xlfn.UNICODE({number}),IF({exactInteger},{integer},{formatted}))))";

        static string Difference(string value, string boundary) => $"SIGN(STANDARDIZE({value},{boundary},1))";
    }
}
