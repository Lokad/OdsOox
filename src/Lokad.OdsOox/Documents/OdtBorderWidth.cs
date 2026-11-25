using System.Globalization;
using System.Numerics;

namespace Lokad.OdsOox;

// Preserve ordering before native eighth-point rounding. Decimal coefficients and scales bound
// the rational cross products to fewer than 256 bits, independently of source token length.
internal readonly record struct OdtBorderWidth(decimal Number, OdfLengthUnit Unit, bool Exact)
{
    public decimal Emus => Number * EmusPerUnit;

    private int EmusPerUnit
    {
        get
        {
            var (numerator, denominator) = Factor(Unit);
            return numerator * (12700 / denominator);
        }
    }

    // A decimal length in EMUs scaled by 10^28 has an integer coefficient.
    public BigInteger ScaledEmus
    {
        get
        {
            var (coefficient, scale) = Coefficient(Number);
            return coefficient * EmusPerUnit * BigInteger.Pow(10, 28 - scale);
        }
    }

    public long Twips
    {
        get
        {
            var (numerator, denominator) = Factor(Unit);
            return (long)decimal.Round(Number * numerator * 20 / denominator, 0, MidpointRounding.AwayFromZero);
        }
    }

    public int CompareTo(OdtBorderWidth other)
    {
        var (a, scaleA) = Coefficient(Number); var (b, scaleB) = Coefficient(other.Number);
        var (numeratorA, denominatorA) = Factor(Unit); var (numeratorB, denominatorB) = Factor(other.Unit);
        return (a * numeratorA * denominatorB * BigInteger.Pow(10, scaleB)).CompareTo(b * numeratorB * denominatorA * BigInteger.Pow(10, scaleA));
    }

    public static bool IsExact(ReadOnlySpan<char> token, decimal number)
    {
        if (!token.IsEmpty && token[0] is '+' or '-') { token = token[1..]; }
        var dot = token.IndexOf('.'); var integer = (dot < 0 ? token : token[..dot]).TrimStart('0');
        var fraction = dot < 0 ? ReadOnlySpan<char>.Empty : token[(dot + 1)..].TrimEnd('0');
        if (integer.IsEmpty) { integer = "0"; }
        var formatted = number.ToString("0.############################", CultureInfo.InvariantCulture).AsSpan();
        return fraction.IsEmpty ? formatted.SequenceEqual(integer)
            : formatted.Length == integer.Length + 1 + fraction.Length && formatted[..integer.Length].SequenceEqual(integer)
                && formatted[integer.Length] == '.' && formatted[(integer.Length + 1)..].SequenceEqual(fraction);
    }

    private static (BigInteger Number, int Scale) Coefficient(decimal value)
    {
        Span<int> bits = stackalloc int[4]; decimal.GetBits(value, bits);
        return ((BigInteger)(uint)bits[0] + ((BigInteger)(uint)bits[1] << 32) + ((BigInteger)(uint)bits[2] << 64), (bits[3] >> 16) & 255);
    }
    private static (int Numerator, int Denominator) Factor(OdfLengthUnit unit) => unit switch
    {
        OdfLengthUnit.Point => (1, 1), OdfLengthUnit.Inch => (72, 1), OdfLengthUnit.Pica => (12, 1),
        OdfLengthUnit.Centimeter => (3600, 127), OdfLengthUnit.Millimeter => (360, 127),
        _ => throw new InvalidOperationException("A parsed border width requires an absolute unit.")
    };
}
