namespace Lokad.OdsOox;

internal static class DrawingConnectorCurve
{
    // The ODF route and its smooth reflected controls can accumulate producer rounding.
    private const long Tolerance = 2 * DrawingConnectorRoute.EmusPerPathUnit;
    private readonly record struct Point(decimal X, decimal Y);
    private readonly record struct FitResult(decimal Error, DrawingConnectorRoute Route);

    public static DrawingConnectorRoute? Fit(ReadOnlySpan<DrawingPathPoint> points)
    {
        if (points[0] == points[^1]) { return null; }
        var horizontal = FitOrientation(points, false);
        var vertical = FitOrientation(points, true);
        if (horizontal is not { } first) { return vertical?.Route; }
        return vertical is { } second && second.Error < first.Error ? second.Route : first.Route;
    }

    private static FitResult? FitOrientation(ReadOnlySpan<DrawingPathPoint> points, bool vertical)
    {
        var start = points[0];
        var end = points[^1];
        var relativeEnd = Relative(end);
        var width = relativeEnd.X;
        var height = relativeEnd.Y;
        var segments = (points.Length - 1) / 3;
        var adj1 = segments >= 2 ? Adjustment(Relative(points[3]).X, width) : null;
        var adj2 = segments >= 3 ? Adjustment(Relative(points[6]).Y, height) : null;
        var adj3 = segments == 4 ? Adjustment(Relative(points[9]).X, width) : null;
        if (segments >= 2 && adj1 is null || segments >= 3 && adj2 is null || segments == 4 && adj3 is null) { return null; }

        Span<Point> expected = stackalloc Point[points.Length];
        expected[0] = default;
        var preset = Model(expected, width, height, adj1.GetValueOrDefault(), adj2.GetValueOrDefault(), adj3.GetValueOrDefault());
        var error = 0m;
        for (var index = 1; index < points.Length; index++)
        {
            var actual = Relative(points[index]);
            error = Math.Max(error, Math.Max(Math.Abs(expected[index].X - actual.X), Math.Abs(expected[index].Y - actual.Y)));
            if (error > Tolerance) { return null; }
        }

        // Each preset cubic is monotone along both axes. Its segment endpoints bound the curve.
        var minimum = start;
        var maximum = start;
        for (var index = 3; index < expected.Length; index += 3)
        {
            var point = expected[index];
            var x = start.X + (vertical ? point.Y : point.X);
            var y = start.Y + (vertical ? point.X : point.Y);
            minimum = new(Math.Min(minimum.X, (long)decimal.Floor(x)), Math.Min(minimum.Y, (long)decimal.Floor(y)));
            maximum = new(Math.Max(maximum.X, (long)decimal.Ceiling(x)), Math.Max(maximum.Y, (long)decimal.Ceiling(y)));
        }
        return new(error, new(start, end, preset, vertical, adj1, adj2, adj3, minimum, maximum));

        (long X, long Y) Relative(DrawingPathPoint point)
            => vertical ? (point.Y - start.Y, point.X - start.X) : (point.X - start.X, point.Y - start.Y);

        static int? Adjustment(long offset, long extent)
        {
            if (extent == 0) { return 50000; }
            var value = DrawingConnectorRoute.ScaleAdjustment(offset, extent);
            return value is >= -int.MaxValue and <= int.MaxValue ? (int)value : null;
        }
    }

    // ECMA-376 Part 1, DrawingML preset shape definitions. The guide values
    // are quantized before comparing all authored Bézier control points.
    private static string Model(Span<Point> points, long width, long height, int adj1, int adj2, int adj3)
    {
        var x1 = width * (decimal)adj1 / 100000;
        var y = height * (decimal)adj2 / 100000;
        var x2 = width * (decimal)adj3 / 100000;
        switch (points.Length)
        {
            case 4:
                points[1] = new(width / 2m, 0);
                points[2] = new(width, height / 2m);
                points[3] = new(width, height);
                return "curvedConnector2";
            case 7:
                points[1] = new(x1 / 2, 0);
                points[2] = new(x1, height / 4m);
                points[3] = new(x1, height / 2m);
                points[4] = new(x1, height * .75m);
                points[5] = new((x1 + width) / 2, height);
                points[6] = new(width, height);
                return "curvedConnector3";
            case 10:
                var midX = (x1 + width) / 2;
                points[1] = new(x1 / 2, 0);
                points[2] = new(x1, y / 4);
                points[3] = new(x1, y / 2);
                points[4] = new(x1, y * .75m);
                points[5] = new((x1 + midX) / 2, y);
                points[6] = new(midX, y);
                points[7] = new((midX + width) / 2, y);
                points[8] = new(width, (height + y) / 2);
                points[9] = new(width, height);
                return "curvedConnector4";
            case 13:
                var middle = (x1 + x2) / 2;
                var lastY = (y + height) / 2;
                points[1] = new(x1 / 2, 0);
                points[2] = new(x1, y / 4);
                points[3] = new(x1, y / 2);
                points[4] = new(x1, y * .75m);
                points[5] = new((x1 + middle) / 2, y);
                points[6] = new(middle, y);
                points[7] = new((middle + x2) / 2, y);
                points[8] = new(x2, (y + lastY) / 2);
                points[9] = new(x2, lastY);
                points[10] = new(x2, (lastY + height) / 2);
                points[11] = new((x2 + width) / 2, height);
                points[12] = new(width, height);
                return "curvedConnector5";
            default:
                throw new InvalidOperationException("Unexpected number of cubic connector points.");
        }
    }
}
