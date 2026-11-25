using System.Globalization;

namespace Lokad.OdsOox;

internal readonly record struct SpreadsheetConnectorSite(string Shape, uint? GluePoint);
internal readonly record struct NativeConnectorSite(uint ShapeId, uint Index);
internal sealed record SpreadsheetConnectorContent(SpreadsheetConnectorRoute Route, SpreadsheetConnectorSite? StartSite,
    SpreadsheetConnectorSite? EndSite, DrawingShapeFormat Format) : SpreadsheetDrawingContent;

internal readonly record struct SpreadsheetConnectorRoute(DrawingPathPoint Start, DrawingPathPoint End, string Preset,
    bool QuarterTurn, int? Adjustment1, int? Adjustment2, int? Adjustment3)
{
    // Calc saves connector path coordinates in hundredths of a millimeter.
    private const long EmusPerPathUnit = 360;
    public static bool Near(DrawingPathPoint left, DrawingPathPoint right)
        => Math.Abs(left.X - right.X) <= EmusPerPathUnit && Math.Abs(left.Y - right.Y) <= EmusPerPathUnit;

    public static SpreadsheetConnectorRoute? Read(string kind, string? path, DrawingPathPoint? start, DrawingPathPoint? end,
        IMemoryReservation memory, ConversionContext context)
    {
        if (kind is not ("line" or "standard")) { return null; }
        var points = new DrawingPathPoint[6];
        var count = 0;
        var fits = true;
        if (path is not null)
        {
            if (!new OdfDrawingPath("connector", path, memory, 0, context).VisitOpenLinearPath(Add)
                || !fits || count < 2 || start is { } first && !Near(first, points[0]) || end is { } last && !Near(last, points[count - 1]))
            { return null; }
        }
        else if (kind == "line" && start is { } first && end is { } last && first != last)
        {
            points[0] = first; points[1] = last; count = 2;
        }
        else { return null; }

        var a = points[0]; var b = points[count - 1];
        if (kind == "line")
        {
            return count == 2 ? new(a, b, "straightConnector1", false, null, null, null) : null;
        }
        if (count < 3 || b.X == a.X || b.Y == a.Y) { return null; }
        var verticalFirst = points[1].X == a.X;
        for (var index = 1; index < count; index++)
        {
            var horizontal = ((index & 1) != 0) != verticalFirst;
            if (horizontal ? points[index].Y != points[index - 1].Y : points[index].X != points[index - 1].X)
            { return null; }
        }
        // The adjustable guides are, in order, the first X bend, the
        // middle Y bend, and the last X bend in the horizontal-first preset.
        var adj1 = count >= 4 ? Guide(points[1], verticalFirst) : null;
        var adj2 = count >= 5 ? Guide(points[2], !verticalFirst) : null;
        var adj3 = count == 6 ? Guide(points[3], verticalFirst) : null;
        if (count >= 4 && adj1 is null || count >= 5 && adj2 is null || count == 6 && adj3 is null) { return null; }
        return new(a, b, "bentConnector" + (count - 1).ToString(CultureInfo.InvariantCulture), verticalFirst, adj1, adj2, adj3);

        int? Guide(DrawingPathPoint point, bool vertical)
        {
            var signedLength = vertical ? b.Y - a.Y : b.X - a.X;
            var offset = vertical ? point.Y - a.Y : point.X - a.X;
            var scaled = decimal.Round(100000m * offset / signedLength, 0, MidpointRounding.AwayFromZero);
            if (scaled < int.MinValue || scaled > int.MaxValue || Math.Abs(scaled * signedLength / 100000m - offset) > EmusPerPathUnit)
            { return null; }
            return (int)scaled;
        }

        void Add(decimal x, decimal y)
        {
            if (!fits) { return; }
            var point = new DrawingPathPoint(OdfDrawingLength.Round(x * EmusPerPathUnit, true, context),
                OdfDrawingLength.Round(y * EmusPerPathUnit, true, context));
            if (count > 0 && points[count - 1] == point) { return; }
            if (count >= 2 && IsBetween(points[count - 2], points[count - 1], point)) { points[count - 1] = point; }
            else if (count == points.Length) { fits = false; }
            else { points[count++] = point; }
        }

        static bool IsBetween(DrawingPathPoint a, DrawingPathPoint b, DrawingPathPoint c)
            => a.X == b.X && b.X == c.X && Between(a.Y, b.Y, c.Y)
                || a.Y == b.Y && b.Y == c.Y && Between(a.X, b.X, c.X);
        static bool Between(long a, long b, long c) => Math.Min(a, c) <= b && b <= Math.Max(a, c);
    }
}
