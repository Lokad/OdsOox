using System.Globalization;

namespace Lokad.OdsOox;

internal static class OdsRegularPolygon
{
    private const long Grid = 1L << 30;

    public static SpreadsheetShapePath? Read(string? corners, string? concave, string? sharpness,
        IMemoryReservation memory, long retainedBytes, ConversionContext context)
    {
        var countText = corners.AsSpan().Trim(" \t\r\n");
        if (OdfLexical.SignedDecimal(countText, context.CancellationToken) != DecimalSyntax.Valid
            || countText.Contains('.') || countText[0] == '-' || countText.TrimStart("+0").IsEmpty)
        { context.Invalid("A regular polygon requires a positive integral corner count."); }
        var star = concave.AsSpan().Trim(" \t\r\n") switch
        {
            "true" => true, "false" => false,
            _ => InvalidConcave()
        };
        if (!uint.TryParse(countText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var cornersCount)
            || cornersCount > (Array.MaxLength - 1L) / (star ? 2 : 1)) { Limit(); }
        var outer = 1d; var inner = 1d;
        if (sharpness is not null)
        {
            var value = sharpness.AsSpan().Trim(" \t\r\n");
            if (value.IsEmpty || value[^1] != '%' || OdfLexical.SignedDecimal(value[..^1], context.CancellationToken) != DecimalSyntax.Valid)
            { context.Invalid("Regular polygon sharpness requires a signed percentage."); }
            if (star && cornersCount == 2)
            {
                // With two tips the independent axis scaling cancels every nonzero
                // radius magnitude. Retain its exact sign even arbitrarily near 100%.
                inner = RadiusSign(value[..^1]);
            }
            else if (star)
            {
                if (!double.TryParse(value[..^1], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) { Limit(); }
                if (double.IsInfinity(number)) { outer = 0; inner = number < 0 ? 1 : -1; }
                else
                {
                    var ratio = 1 - number / 100; var scale = Math.Max(1, Math.Abs(ratio));
                    outer = 1 / scale; inner = ratio / scale;
                }
            }
        }
        else if (star) { context.Invalid("A star-shaped polygon requires explicit sharpness."); }
        var count = checked((int)cornersCount * (star ? 2 : 1));
        // Raw coordinates, final vertices and commands coexist until the path transfers to its sheet.
        context.Grow(memory, checked(65536 + retainedBytes + count * 40L + 128));
        var raw = new (double X, double Y)[count];
        var points = new DrawingPathPoint[count]; var commands = new DrawingPathSegment[count + 1];
        var left = double.PositiveInfinity; var top = left; var right = double.NegativeInfinity; var bottom = right;
        var odd = (cornersCount & 1) != 0;
        var phase = -0.25 + (!star && !odd ? 0.5 / cornersCount : 0);
        for (var index = 0; index < count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var turns = phase + index / (double)count; var quarter = turns * 4;
            // Keep mathematically axial and degenerate models exact before bounding-box scaling.
            var (sin, cos) = quarter == Math.Truncate(quarter) ? (((int)quarter % 4 + 4) % 4) switch
            {
                0 => (0d, 1d), 1 => (1d, 0d), 2 => (0d, -1d), _ => (-1d, 0d)
            } : Math.SinCos(turns * Math.Tau);
            var radius = star && ((index & 1) == 0) != odd ? inner : outer;
            var x = cos * radius; var y = sin * radius; raw[index] = (x, y);
            left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        if (left == right || top == bottom)
        { context.Unsupported("A degenerate regular polygon has no defined two-dimensional bounding model; the whole shape is omitted."); return null; }
        for (var index = 0; index < count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            points[index] = new(Quantize((raw[index].X - left) / (right - left)), Quantize((raw[index].Y - top) / (bottom - top)));
            commands[index] = new(index == 0 ? DrawingPathCommand.Move : DrawingPathCommand.Line, index);
        }
        commands[^1] = new(DrawingPathCommand.Close, count);
        return new(Grid, Grid, true, false, commands, points);

        bool InvalidConcave() { context.Invalid("A regular polygon requires an explicit true or false concavity."); return false; }
        void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Regular polygon geometry exceeds the native coordinate or managed array range.");
        static long Quantize(double value) => (long)Math.Round(value * Grid, MidpointRounding.AwayFromZero);
        static int RadiusSign(ReadOnlySpan<char> percent)
        {
            if (percent[0] == '-') { return 1; }
            percent = percent.TrimStart('+'); var dot = percent.IndexOf('.');
            var whole = (dot < 0 ? percent : percent[..dot]).TrimStart('0');
            if (whole.Length != 3) { return whole.Length < 3 ? 1 : -1; }
            var comparison = whole.SequenceCompareTo("100");
            if (comparison != 0) { return comparison < 0 ? 1 : -1; }
            return dot >= 0 && percent[(dot + 1)..].IndexOfAnyExcept('0') >= 0 ? -1 : 0;
        }
    }
}
