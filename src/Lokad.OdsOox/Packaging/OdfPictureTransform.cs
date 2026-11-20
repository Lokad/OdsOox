namespace Lokad.OdsOox;

internal readonly record struct PictureTransform(decimal X, decimal Y, int Rotation);

internal readonly record struct OdfPictureTransform(double X, double Y, double Radians)
{
    private const int AngleUnitsPerTurn = 21600000;
    private const string Whitespace = " \t\r\n";

    public static OdfPictureTransform? Read(string value, ConversionContext context)
    {
        var text = value.AsSpan().Trim(Whitespace);
        var x = 0.0;
        var y = 0.0;
        var angle = 0.0;
        Span<Range> arguments = stackalloc Range[3];
        if (text.IsEmpty) { context.Invalid("A drawing transform list is empty."); }
        while (!text.IsEmpty)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var open = text.IndexOf('(');
            if (open < 0) { context.Invalid("A drawing transform requires a parenthesized argument list."); }
            var name = text[..open].TrimEnd(Whitespace);
            if (name is not ("translate" or "rotate"))
            {
                context.Unsupported("The picture transform list contains an operation other than a physical translation or rotation. The list is omitted.");
                return null;
            }
            text = text[(open + 1)..];
            var close = text.IndexOf(')');
            if (close < 0) { context.Invalid("A drawing transform has no closing parenthesis."); }
            var parameters = text[..close].Trim(Whitespace);
            var count = parameters.Contains(',')
                ? parameters.Split(arguments, ',', StringSplitOptions.TrimEntries)
                : parameters.SplitAny(arguments, Whitespace, StringSplitOptions.RemoveEmptyEntries);
            if (name is "rotate")
            {
                if (count != 1) { context.Invalid("A picture rotation requires one angle in radians."); }
                if (!OdfLexical.TryDouble(parameters[arguments[0]], out var radians) || !double.IsFinite(radians))
                { context.Invalid("A picture rotation requires one finite angle in radians."); }
                // ODF producer angles increase counterclockwise on the page.
                var (sin, cos) = Math.SinCos(-radians);
                (x, y) = (cos * x - sin * y, sin * x + cos * y);
                angle = Math.IEEERemainder(angle + Math.Atan2(sin, cos), Math.Tau);
            }
            else
            {
                if (count is < 1 or > 2) { context.Invalid("A picture translation requires one or two lengths."); }
                var vertical = 0m;
                if (!TryLength(parameters[arguments[0]], out var horizontal)
                    || count == 2 && !TryLength(parameters[arguments[1]], out vertical))
                {
                    context.Unsupported("A picture translation requires physical lengths. The transform list is omitted.");
                    return null;
                }
                x += (double)horizontal;
                y += (double)vertical;
            }
            text = text[(close + 1)..];
            if (text.IsEmpty) { break; }
            if (!Whitespace.Contains(text[0]) && text[0] != ',')
            { context.Invalid("Drawing transforms require a space or comma between operations."); }
            text = text.TrimStart(Whitespace);
            if (!text.IsEmpty && text[0] == ',')
            {
                text = text[1..].TrimStart(Whitespace);
                if (text.IsEmpty || text[0] == ',') { context.Invalid("A drawing transform comma requires another operation."); }
            }
        }
        return new(x, y, angle);

        bool TryLength(ReadOnlySpan<char> token, out decimal length)
        {
            if (token.IsEmpty) { context.Invalid("A picture translation is missing a length."); }
            if (token is "0") { length = 0; return true; }
            return OdfDrawingLength.TryReadValue(token, context, out length, "A picture translation length");
        }
    }

    public PictureTransform Place(long x, long y, long width, long height)
    {
        var (sin, cos) = Math.SinCos(Radians);
        // ODF applies the list to the already positioned box. DrawingML rotates
        // about the box center, so place that center at its transformed point.
        var centerX = x + width / 2.0;
        var centerY = y + height / 2.0;
        var left = cos * centerX - sin * centerY + X - width / 2.0;
        var top = sin * centerX + cos * centerY + Y - height / 2.0;
        var rotation = (int)Math.Round(Radians * AngleUnitsPerTurn / Math.Tau, MidpointRounding.AwayFromZero);
        return new((decimal)left, (decimal)top, rotation < 0 ? rotation + AngleUnitsPerTurn : rotation);
    }
}
