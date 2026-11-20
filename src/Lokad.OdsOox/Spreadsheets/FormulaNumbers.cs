using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const int SignificandRadix = 1 << 26;

    private static bool RequiresExactNumber(ReadOnlySpan<char> source, double value)
    {
        if (Math.Abs(value) > MaxNumberLiteral) { return true; }
        if (source.Length <= 15 || !double.IsNormal(value)) { return false; }

        // Excel's formula parser drops digits beyond the first fifteen. Count
        // from the first nonzero digit and keep the original decimal scale.
        Span<char> truncated = stackalloc char[26];
        var written = 0;
        if (source[0] is '+' or '-')
        {
            if (source[0] == '-') { truncated[written++] = '-'; }
            source = source[1..];
        }
        var exponentAt = source.IndexOfAny('e', 'E');
        var significand = exponentAt < 0 ? source : source[..exponentAt];
        var point = significand.IndexOf('.');
        var decimalPlaces = point < 0 ? 0 : significand.Length - point - 1;
        var digits = 0;
        var discarded = false;
        foreach (var digit in significand)
        {
            if (digit == '.' || digits == 0 && digit == '0') { continue; }
            if (digits++ < 15) { truncated[written++] = digit; }
            else if (digit != '0') { discarded = true; }
        }
        if (!discarded) { return false; }

        var scale = 0;
        if (exponentAt >= 0 && !int.TryParse(source[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out scale))
        { return true; }
        scale += digits - 15 - decimalPlaces;
        truncated[written++] = 'E';
        // The source lexeme is bounded to 8192 characters and has a finite normal value.
        scale.TryFormat(truncated[written..], out var length, provider: CultureInfo.InvariantCulture);
        return !TryFiniteNumber(truncated[..(written + length)], out var native) || native != value;
    }

    private string ExpandNumber(double value)
    {
        expandedNumbers = true;
        var (high, low, exponent) = BinarySignificand(value);
        // Restore the exact significand with integers small enough for Excel's parser.
        // At the bottom of the normal range, divide first to keep POWER normal.
        return exponent >= -970
            ? FormattableString.Invariant($"(({high}*{SignificandRadix}+{low})*POWER(2,{exponent - 52}))")
            : FormattableString.Invariant($"((({high}*{SignificandRadix}+{low})/{Binary64IntegralLimit})*POWER(2,{exponent}))");
    }

    private static (int High, int Low, int Exponent) BinarySignificand(double value)
    {
        const ulong leadingBit = 1UL << 52;
        var bits = BitConverter.DoubleToUInt64Bits(value);
        var significand = (bits & (leadingBit - 1)) | leadingBit;
        var sign = value < 0 ? -1 : 1;
        return (sign * (int)(significand / SignificandRadix), sign * (int)(significand % SignificandRadix),
            (int)((bits >> 52) & 0x7ff) - 1023);
    }

    private bool TryNumericLiteral((int Start, int End) argument, out double value)
    {
        var (first, last) = Unwrap(argument);
        var negative = false;
        if (last == first + 2 && tokens[first].Text is "+" or "-")
        {
            negative = tokens[first].Text == "-";
            first++;
        }
        if (last == first + 1 && tokens[first].TryNumericLiteral(out value))
        {
            if (negative) { value = -value; }
            return true;
        }
        value = 0;
        return false;
    }

    private readonly record struct PreciseArrayEntry(int Index, int High, int Low, int Exponent);

    private string ExpandArrayNumbers(StringBuilder values, int count, int width, List<PreciseArrayEntry> entries)
    {
        expandedNumbers = true;
        arrayFormula = true;
        // Select reconstructed numbers only at the changed positions. The
        // ordinary constant array retains all other values and their types.
        var expression = new StringBuilder("IF(");
        AppendGrid(static _ => 1);
        expression.Append(",(");
        AppendGrid(static entry => entry.High);
        expression.Append(CultureInfo.InvariantCulture, $"*{SignificandRadix}+");
        AppendGrid(static entry => entry.Low);
        expression.Append(")/").Append(Binary64IntegralLimit).Append("*POWER(2,");
        AppendGrid(static entry => entry.Exponent);
        expression.Append("),").Append(values).Append(')');
        return expression.ToString();

        void AppendGrid(Func<PreciseArrayEntry, int> select)
        {
            expression.Append('{');
            var next = 0;
            for (var index = 0; index < count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (expression.Length + values.Length >= MaxFormulaLength)
                { Limit("A translated constant array exceeds the XLSX formula-length bound."); }
                if (index != 0) { expression.Append(index % width == 0 ? ';' : ','); }
                if (next < entries.Count && entries[next].Index == index)
                { expression.Append(CultureInfo.InvariantCulture, $"{select(entries[next++])}"); }
                else { expression.Append('0'); }
            }
            expression.Append('}');
        }
    }
}
