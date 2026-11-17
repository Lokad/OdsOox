using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal static class NativeDrawingPath
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private readonly record struct Point(BigInteger X, BigInteger Y)
    {
        public static Point operator +(Point left, Point right) => new(left.X + right.X, left.Y + right.Y);
        public static Point operator *(Point point, int scale) => new(point.X * scale, point.Y * scale);
    }
    private sealed record Command(string Kind, Point[] Points);

    // Compare the entire polynomial, not sampled pixels or just segment endpoints.
    // Multiplying cubic control points by three also represents lines and quadratics exactly.
    public static bool Check(XElement? properties, JsonElement expected)
    {
        var paths = properties?.Element(A + "custGeom")?.Element(A + "pathLst")?.Elements().ToArray() ?? [];
        if (properties?.Element(A + "prstGeom") is not null || paths.Length != 1 || paths[0].Name != A + "path") { return false; }
        var path = paths[0];
        if (!Integer(path, "w", out var width) || !Integer(path, "h", out var height) || width <= 0 || height <= 0) { return false; }
        var fill = expected.TryGetProperty("fillRegion", out var region) ? region.GetString()
            : expected.GetProperty("closed").GetBoolean() ? "norm" : "none";
        if (((string?)path.Attribute("fill") ?? "norm") != fill || path.Attribute("stroke") is not (null or { Value: "1" or "true" })) { return false; }
        var box = expected.GetProperty("viewBox").EnumerateArray().Select(v => v.GetInt64()).ToArray();
        if (box.Length != 4 || box[2] <= 0 || box[3] <= 0) { return false; }
        var original = new List<Command>();
        if (expected.TryGetProperty("commands", out var authored))
        {
            foreach (var instruction in authored.EnumerateArray())
            {
                var values = instruction.EnumerateArray().ToArray(); var points = new List<Point>();
                if (values.Length % 2 != 1) { return false; }
                for (var index = 1; index < values.Length; index += 2)
                { points.Add(new((BigInteger)values[index].GetInt64() - box[0], (BigInteger)values[index + 1].GetInt64() - box[1])); }
                original.Add(new(values[0].GetString() ?? "", points.ToArray()));
            }
        }
        else
        {
            foreach (var point in expected.GetProperty("points").EnumerateArray())
            {
                var values = point.EnumerateArray().Select(v => v.GetInt64()).ToArray();
                if (values.Length != 2) { return false; }
                original.Add(new(original.Count == 0 ? "M" : "L", [new((BigInteger)values[0] - box[0], (BigInteger)values[1] - box[1])]));
            }
            if (expected.GetProperty("closed").GetBoolean()) { original.Add(new("Z", [])); }
        }
        var actual = new List<Command>();
        foreach (var instruction in path.Elements())
        {
            var kind = instruction.Name == A + "moveTo" ? "M" : instruction.Name == A + "lnTo" ? "L"
                : instruction.Name == A + "quadBezTo" ? "Q" : instruction.Name == A + "cubicBezTo" ? "C"
                : instruction.Name == A + "close" ? "Z" : "";
            var points = new List<Point>();
            foreach (var point in instruction.Elements())
            {
                if (point.Name != A + "pt" || !Integer(point, "x", out var x) || !Integer(point, "y", out var y)) { return false; }
                points.Add(new(x, y));
            }
            actual.Add(new(kind, points.ToArray()));
        }
        var left = Polynomial(original, true); var right = Polynomial(actual, false);
        if (left is null || right is null || left.Count != right.Count) { return false; }
        for (var index = 0; index < left.Count; index++)
        {
            if (left[index].Kind != right[index].Kind || left[index].Points.Length != right[index].Points.Length) { return false; }
            for (var point = 0; point < left[index].Points.Length; point++)
            {
                if (left[index].Points[point].X * width != right[index].Points[point].X * box[2]
                    || left[index].Points[point].Y * height != right[index].Points[point].Y * box[3]) { return false; }
            }
        }
        return true;
    }

    private static List<Command>? Polynomial(List<Command> commands, bool sourceRestarts)
    {
        if (commands.Count == 0 || commands[0].Kind != "M") { return null; }
        List<Command> result = []; Point current = default, start = default; var closed = false;
        foreach (var command in commands)
        {
            var points = command.Points;
            var count = command.Kind switch { "M" or "L" => 1, "Q" => 2, "C" => 3, "Z" => 0, _ => -1 };
            if (points.Length != count) { return null; }
            if (command.Kind == "M") { current = start = points[0]; closed = false; result.Add(new("M", [current * 3])); }
            else if (command.Kind == "Z") { current = start; closed = true; result.Add(new("Z", [])); }
            else
            {
                if (closed)
                {
                    // SVG starts another subpath here. Excel needs its native move explicitly.
                    if (!sourceRestarts) { return null; }
                    result.Add(new("M", [current * 3])); closed = false;
                }
                result.Add(new("C", command.Kind switch
                {
                    "L" => [current * 3, current * 2 + points[0], current + points[0] * 2, points[0] * 3],
                    "Q" => [current * 3, current + points[0] * 2, points[1] + points[0] * 2, points[1] * 3],
                    _ => [current * 3, points[0] * 3, points[1] * 3, points[2] * 3]
                }));
                current = points[^1];
            }
        }
        return result;
    }

    private static bool Integer(XElement node, string name, out long value)
        => long.TryParse((string?)node.Attribute(name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
}
