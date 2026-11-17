using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal static class NativeDrawingArc
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private readonly record struct Point(double X, double Y);

    public static bool Check(XElement? properties, long width, long height, string kind, double sourceStart, double sourceEnd)
    {
        return AtSize(width, height) && AtSize(width * 1.75 + 113, height * .625 + 77);

        bool AtSize(double w, double h)
        {
            var custom = properties?.Element(A + "custGeom");
            if (custom is null || properties?.Element(A + "prstGeom") is not null
                || !NativeGeometryGuides.TryRead(custom, w, h, out var values)) { return false; }
            var paths = custom.Element(A + "pathLst")?.Elements(A + "path").ToArray() ?? [];
            if (paths.Length != 2) { return false; }
            var active = paths[0]; var bounds = paths[1];
            if (active.Attribute("w") is not null || active.Attribute("h") is not null
                || (string?)active.Attribute("stroke") is "0" or "false") { return false; }
            if (kind == "arc" ? (string?)active.Attribute("fill") != "none" : (string?)active.Attribute("fill") is not (null or "norm")) { return false; }
            if ((string?)bounds.Attribute("fill") != "none" || (string?)bounds.Attribute("stroke") is not ("0" or "false")) { return false; }
            var border = bounds.Elements().ToArray();
            if (border.Length != 5 || border[0].Name != A + "moveTo" || border[^1].Name != A + "close"
                || !border.Skip(1).Take(3).All(n => n.Name == A + "lnTo")) { return false; }
            Point[] box = [new(0, 0), new(w, 0), new(w, h), new(0, h)];
            for (var i = 0; i < 4; i++) { if (!ReadPoint(border[i], out var point) || !Same(point, box[i])) { return false; } }
            var commands = active.Elements().ToArray();
            var pie = kind == "pie";
            if (commands.Length != (pie ? 4 : kind == "arc" ? 2 : 3) || commands[0].Name != A + "moveTo") { return false; }
            if (kind != "arc" && commands[^1].Name != A + "close") { return false; }
            if (pie && (commands[1].Name != A + "lnTo" || !ReadPoint(commands[0], out var center) || !Same(center, new(w / 2, h / 2)))) { return false; }
            if (!ReadPoint(commands[pie ? 1 : 0], out var beginning)) { return false; }
            var arc = commands[pie ? 2 : 1];
            if (arc.Name != A + "arcTo" || !Value(arc, "wR", out var rx) || !Value(arc, "hR", out var ry)
                || !Value(arc, "stAng", out var start) || !Value(arc, "swAng", out var sweep)
                || !Equal(rx, w / 2) || !Equal(ry, h / 2) || sweep < 0 || sweep > 21600000) { return false; }
            var sourceFirst = Ellipse(-sourceEnd); var sourceLast = Ellipse(-sourceStart);
            if (!Same(beginning, sourceFirst)) { return false; }
            var initialOffset = Offset(start); var lastOffset = Offset(start + sweep);
            var actualCenter = new Point(beginning.X - initialOffset.X, beginning.Y - initialOffset.Y);
            var ending = new Point(actualCenter.X + lastOffset.X, actualCenter.Y + lastOffset.Y);
            if (!Same(actualCenter, new(w / 2, h / 2)) || !Same(ending, sourceLast)) { return false; }
            var expectedSweep = (Polar(sourceLast) - Polar(sourceFirst) + 360) % 360;
            return Math.Abs(sweep / 60000 - expectedSweep) < .00005;

            Point Ellipse(double degrees)
            {
                var radians = (degrees % 360) * Math.PI / 180;
                return new(w / 2 + w / 2 * Math.Cos(radians), h / 2 + h / 2 * Math.Sin(radians));
            }
            Point Offset(double angle)
            {
                var radians = angle * Math.PI / 10800000;
                var parameter = Math.Atan2(rx * Math.Sin(radians), ry * Math.Cos(radians));
                return new(rx * Math.Cos(parameter), ry * Math.Sin(parameter));
            }
            double Polar(Point point) => Math.Atan2(point.Y - h / 2, point.X - w / 2) * 180 / Math.PI;
            bool ReadPoint(XElement element, out Point point)
            {
                point = default; var node = element.Element(A + "pt");
                if (node is null || !Value(node, "x", out var x) || !Value(node, "y", out var y)) { return false; }
                point = new(x, y); return true;
            }
            bool Value(XElement element, string attribute, out double value)
                => NativeGeometryGuides.TryValue(values, (string?)element.Attribute(attribute), out value);
            bool Equal(double first, double second) => Math.Abs(first - second) <= Math.Max(1, Math.Max(w, h) * .0000002);
            bool Same(Point first, Point second) => Equal(first.X, second.X) && Equal(first.Y, second.Y);
        }
    }
}
