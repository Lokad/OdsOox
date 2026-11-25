using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct OdfConnectorSite(string Shape, uint? GluePoint);
internal readonly record struct NativeConnectorSite(uint ShapeId, uint Index);
internal readonly record struct ConnectorRectangle(uint Id, long X, long Y, long Width, long Height)
{
    public DrawingPathPoint Site(uint index) => index switch
    {
        0 => new(X + Width / 2, Y),
        1 => new(X + Width, Y + Height / 2),
        2 => new(X + Width / 2, Y + Height),
        _ => new(X, Y + Height / 2)
    };
}
internal readonly record struct ConnectorPageEdges(long Left, long Right);
internal readonly record struct ConnectorTranslation(long X, long Y, ConnectorPageEdges? Edges);
internal readonly record struct ConnectorTargets(DrawingPathPoint Start, DrawingPathPoint End, ConnectorPageEdges? Edges)
{
    // Writer rounds saved route points and rectangle bounds separately.
    public const long SiteTolerance = 2 * 635;

    public ConnectorTranslation? Translate(DrawingPathPoint first, DrawingPathPoint last)
    {
        var start = new DrawingPathPoint(Start.X - first.X, Start.Y - first.Y);
        var end = new DrawingPathPoint(End.X - last.X, End.Y - last.Y);
        return DrawingConnectorRoute.Near(start, end, SiteTolerance) ? new((start.X + end.X) / 2, (start.Y + end.Y) / 2, Edges) : null;
    }
}
internal enum ConnectorPlacement { Native, Detached, Inline }
internal readonly record struct ConnectorFreeform(long X, long Y, long Width, long Height, DrawingPathGeometry Path)
{
    public bool BaselineRelative { get; init; }
}

internal readonly record struct OdfConnector(DrawingConnectorRoute Route, OdfConnectorSite? StartSite, OdfConnectorSite? EndSite)
{
    private const string Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    public const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
    public long SiteMemory => 8L * ((StartSite?.Shape.Length ?? 0) + (long)(EndSite?.Shape.Length ?? 0));

    public static string? ShapeId(XmlReader reader, ConversionContext context)
    {
        var identity = reader.GetAttribute("id", XmlNamespace) ?? reader.GetAttribute("id", Draw);
        if (identity is "") { context.Invalid("A connection shape identifier must not be empty."); }
        return identity;
    }

    public static OdfConnector? Read(XmlPart xml, IMemoryReservation memory, long retained, ConversionContext context,
        ConnectorPlacement placement, ConnectorTargets? targets, out ConnectorFreeform? freeform)
    {
        freeform = null;
        var reader = xml.Reader;
        var kind = reader.GetAttribute("type", Draw)?.Trim() ?? "standard";
        if (kind is not ("line" or "lines" or "standard" or "curve")) { context.Invalid("The connector route type is invalid."); }
        var x1 = reader.GetAttribute("x1", Svg); var y1 = reader.GetAttribute("y1", Svg);
        var start = Coordinate(x1, y1);
        var end = Coordinate(reader.GetAttribute("x2", Svg), reader.GetAttribute("y2", Svg));
        var path = reader.GetAttribute("d", Svg);
        var startSite = Site("start-shape", "start-glue-point");
        var endSite = Site("end-shape", "end-glue-point");
        var hasLocalViewBox = false;
        if (reader.GetAttribute("viewBox", Svg) is { } box)
        {
            var (x, y, width, height) = OdfDrawingCoordinates.ViewBox(box, context);
            hasLocalViewBox = x == 0 && y == 0 && width > 0 && height > 0;
        }
        // Writer omits both start coordinates for inline connectors and saves the
        // end as a displacement. The open path still records the baseline-relative geometry.
        var inlineOffsets = placement == ConnectorPlacement.Inline && hasLocalViewBox && path is not null
            && x1 is null && y1 is null && startSite is null && end is not null && endSite is null;
        var detached = placement != ConnectorPlacement.Native;
        var route = inlineOffsets || (start is not null || startSite is not null) && (end is not null || endSite is not null)
            ? DrawingConnectorRoute.Read(kind, path, start, end, memory, retained, context, detached, inlineOffsets, targets, out freeform) : null;
        if (route is null && freeform is null) { return null; }
        if (detached)
        { xml.Unsupported("The standalone connector is retained as an editable drawing without connector routing or endpoint attachments."); }
        else if (freeform is not null)
        { xml.Unsupported("The saved curve is retained as an editable freeform without connector routing or endpoint attachments."); }
        ReadOnlySpan<(string Namespace, string Name)> attributes =
            [(Draw, "name"), (Draw, "style-name"), (Draw, "text-style-name"), (Draw, "z-index"), (Draw, "type"),
            (Draw, "start-shape"), (Draw, "end-shape"), (Draw, "start-glue-point"), (Draw, "end-glue-point"), (Draw, "id"), (XmlNamespace, "id"),
            (Svg, "x1"), (Svg, "y1"), (Svg, "x2"), (Svg, "y2"), (Svg, "viewBox"), (Svg, "d")];
        xml.CheckAttributes(detached
            ? [.. attributes, (OdfPackage.Text, "anchor-type"), (OdfPackage.Text, "anchor-page-number")]
            : attributes);
        return route is { } geometry ? new(geometry, startSite, endSite) : null;

        DrawingPathPoint? Coordinate(string? xText, string? yText)
        {
            if (xText is null && yText is null) { return null; }
            if (!OdfDrawingLength.TryReadValue(xText, context, out var xValue, "A connector endpoint")
                || !OdfDrawingLength.TryReadValue(yText, context, out var yValue, "A connector endpoint"))
            {
                context.Unsupported("Connector endpoints with incomplete or relative coordinates have no native position.");
                return null;
            }
            return new(OdfDrawingLength.Round(xValue, true, context), OdfDrawingLength.Round(yValue, true, context));
        }

        OdfConnectorSite? Site(string shapeAttribute, string glueAttribute)
        {
            var shape = reader.GetAttribute(shapeAttribute, Draw);
            var glue = reader.GetAttribute(glueAttribute, Draw);
            if (shape is null)
            {
                if (glue is not null) { context.Invalid("A connector glue point requires a target shape."); }
                return null;
            }
            if (shape.Length == 0) { context.Invalid("A connector target shape identifier must not be empty."); }
            if (glue is null) { return new(shape, null); }
            if (!uint.TryParse(glue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            { context.Invalid("A connector glue point must be a nonnegative integer."); }
            return new(shape, index);
        }
    }

    public static NativeConnectorSite? Bind(OdfConnectorSite? source, DrawingPathPoint point,
        IReadOnlyDictionary<string, ConnectorRectangle> rectangles, long explicitSiteTolerance, ConversionContext context)
    {
        if (source is not { } site) { return null; }
        if (rectangles.TryGetValue(site.Shape, out var rect) && rect.Width > 0 && rect.Height > 0)
        {
            var match = -1;
            var tolerance = site.GluePoint is null ? DrawingConnectorRoute.EmusPerPathUnit : explicitSiteTolerance;
            for (var i = 0U; i < 4; i++)
            {
                if (site.GluePoint is { } requested && requested != i) { continue; }
                if (!DrawingConnectorRoute.Near(rect.Site(i), point, tolerance)) { continue; }
                if (match >= 0) { match = -1; break; }
                match = (int)i;
            }
            if (match >= 0) { return new(rect.Id, (uint)((4 - match) % 4)); }
        }
        context.Unsupported("A connector endpoint cannot bind to a matching rectangle connection site; the saved route is retained without that attachment.");
        return null;
    }
}

internal readonly record struct DrawingConnectorRoute(DrawingPathPoint Start, DrawingPathPoint End, string Preset,
    bool QuarterTurn, int? Adjustment1, int? Adjustment2, int? Adjustment3, DrawingPathPoint Minimum, DrawingPathPoint Maximum)
{
    // LibreOffice saves connector path coordinates in hundredths of a millimeter.
    public const long EmusPerPathUnit = 360;
    public long Left => Math.Min(Start.X, End.X);
    public long Top => Math.Min(Start.Y, End.Y);
    public long Width => Math.Abs(End.X - Start.X);
    public long Height => Math.Abs(End.Y - Start.Y);
    public bool FlipHorizontal => QuarterTurn ? End.Y < Start.Y : End.X < Start.X;
    public bool FlipVertical => QuarterTurn ? End.X >= Start.X : End.Y < Start.Y;
    public static bool Near(DrawingPathPoint left, DrawingPathPoint right, long tolerance)
        => Math.Abs(left.X - right.X) <= tolerance && Math.Abs(left.Y - right.Y) <= tolerance;

    public static DrawingConnectorRoute? Read(string kind, string? path, DrawingPathPoint? start, DrawingPathPoint? end,
        IMemoryReservation memory, long retained, ConversionContext context, bool detached, bool inlineOffsets,
        ConnectorTargets? targets, out ConnectorFreeform? freeform)
    {
        freeform = null;
        if (!detached && kind == "lines") { return null; }
        var curved = kind == "curve";
        var preserveVertices = curved || detached;
        var points = new DrawingPathPoint[curved ? 13 : 6];
        var count = 0;
        var fits = true;
        DrawingPathPoint lastPoint = default;
        if (path is not null)
        {
            DrawingPathCommand? segment = detached ? null : curved ? DrawingPathCommand.Cubic : DrawingPathCommand.Line;
            var parser = new OdfDrawingPath("connector", path, memory, retained, context);
            if (!parser.VisitOpenPath(segment, Add) || count < 2) { return null; }
            var pathEnd = inlineOffsets ? new DrawingPathPoint(lastPoint.X - points[0].X, lastPoint.Y - points[0].Y) : lastPoint;
            if (start is { } first && !Near(first, points[0], EmusPerPathUnit)
                || end is { } last && !Near(last, pathEnd, EmusPerPathUnit))
            { return null; }
            if (detached)
            {
                freeform = parser.ConnectorFreeform(inlineOffsets, targets?.Translate(points[0], lastPoint));
                return null;
            }
            if (curved)
            {
                var preset = fits ? DrawingConnectorCurve.Fit(points.AsSpan(0, count)) : null;
                if (preset is null) { freeform = parser.ConnectorFreeform(false, null); }
                return preset;
            }
            if (!fits) { return null; }
        }
        else if (kind == "line" && start is { } first && end is { } last && first != last)
        {
            points[0] = first; points[1] = last; count = 2;
        }
        else { return null; }

        var a = points[0]; var b = points[count - 1];
        var minimum = a; var maximum = a;
        for (var index = 1; index < count; index++)
        {
            minimum = new(Math.Min(minimum.X, points[index].X), Math.Min(minimum.Y, points[index].Y));
            maximum = new(Math.Max(maximum.X, points[index].X), Math.Max(maximum.Y, points[index].Y));
        }
        if (kind == "line")
        {
            if (count != 2) { return null; }
            if (targets?.Translate(a, b) is { } shift)
            {
                a = Apply(a); b = Apply(b); minimum = Apply(minimum); maximum = Apply(maximum);
                DrawingPathPoint Apply(DrawingPathPoint p) => new(p.X + shift.X, p.Y + shift.Y);
            }
            return new(a, b, "straightConnector1", false, null, null, null, minimum, maximum);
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
        return new(a, b, "bentConnector" + (count - 1).ToString(CultureInfo.InvariantCulture), verticalFirst, adj1, adj2, adj3, minimum, maximum);

        int? Guide(DrawingPathPoint point, bool vertical)
        {
            var signedLength = vertical ? b.Y - a.Y : b.X - a.X;
            var offset = vertical ? point.Y - a.Y : point.X - a.X;
            var scaled = ScaleAdjustment(offset, signedLength);
            if (scaled < int.MinValue || scaled > int.MaxValue || Math.Abs(scaled * signedLength / 100000m - offset) > EmusPerPathUnit)
            { return null; }
            return (int)scaled;
        }

        void Add(decimal x, decimal y)
        {
            if (!fits && !preserveVertices) { return; }
            var point = new DrawingPathPoint(OdfDrawingLength.Round(x * EmusPerPathUnit, true, context),
                OdfDrawingLength.Round(y * EmusPerPathUnit, true, context));
            lastPoint = point;
            if (!fits) { return; }
            if (!preserveVertices && count > 0 && points[count - 1] == point) { return; }
            if (!preserveVertices && count >= 2 && IsBetween(points[count - 2], points[count - 1], point)) { points[count - 1] = point; }
            else if (count == points.Length) { fits = false; }
            else { points[count++] = point; }
        }

        static bool IsBetween(DrawingPathPoint a, DrawingPathPoint b, DrawingPathPoint c)
            => a.X == b.X && b.X == c.X && Between(a.Y, b.Y, c.Y)
                || a.Y == b.Y && b.Y == c.Y && Between(a.X, b.X, c.X);
        static bool Between(long a, long b, long c) => Math.Min(a, c) <= b && b <= Math.Max(a, c);
    }

    public static decimal ScaleAdjustment(long offset, long extent)
        => decimal.Round(100000m * offset / extent, 0, MidpointRounding.AwayFromZero);
}
