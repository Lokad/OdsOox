using System.Globalization;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal static class NativeRoundedRectangle
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private readonly record struct Point(double X, double Y);
    private readonly record struct Edge(Point Start, Point End, Point? Center, double Radius);

    // Read native guides and the actual contour at two sizes. This distinguishes a
    // physical source radius from a proportional preset that matches only initially.
    public static bool Check(XElement? properties, long width, long height, decimal sourceRadius)
    {
        return AtSize(width, height) && AtSize(width * 2d, height * 2d);

        bool AtSize(double w, double h)
        {
            var radius = Math.Min((double)sourceRadius, Math.Min(w, h) / 2);
            if (properties?.Element(A + "prstGeom") is { } preset)
            {
                if ((string?)preset.Attribute("prst") != "roundRect") { return false; }
                var guide = preset.Element(A + "avLst")?.Elements(A + "gd").Where(g => (string?)g.Attribute("name") == "adj").ToArray() ?? [];
                var adjustment = 16667d;
                if (guide.Length == 1 && ((string?)guide[0].Attribute("fmla")) is { } text && text.StartsWith("val ", StringComparison.Ordinal))
                { if (!Numeric(text[4..], out adjustment)) { return false; } }
                else if (guide.Length != 0) { return false; }
                return Equal(Math.Min(w, h) * Math.Clamp(adjustment, 0, 50000) / 100000, radius);
            }
            var custom = properties?.Element(A + "custGeom"); if (custom is null) { return false; }
            Dictionary<string, double> values = new(StringComparer.Ordinal)
            {
                ["w"] = w, ["h"] = h, ["ss"] = Math.Min(w, h), ["ssd2"] = Math.Min(w, h) / 2,
                ["hc"] = w / 2, ["vc"] = h / 2, ["l"] = 0, ["t"] = 0, ["r"] = w, ["b"] = h,
                ["cd4"] = 5400000, ["cd2"] = 10800000, ["3cd4"] = 16200000
            };
            foreach (var guide in (custom.Element(A + "avLst")?.Elements(A + "gd") ?? []).Concat(custom.Element(A + "gdLst")?.Elements(A + "gd") ?? []))
            {
                var name = (string?)guide.Attribute("name"); var terms = ((string?)guide.Attribute("fmla") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (name is null || terms.Length < 2 || !Value(terms[1], out var first)) { return false; }
                var result = first;
                if (terms[0] != "val")
                {
                    if (terms.Length < 3 || !Value(terms[2], out var second)) { return false; }
                    if (terms[0] is "min" or "max")
                    { if (terms.Length != 3) { return false; } result = terms[0] == "min" ? Math.Min(first, second) : Math.Max(first, second); }
                    else
                    {
                        if (terms.Length != 4 || !Value(terms[3], out var third)) { return false; }
                        switch (terms[0])
                        {
                            case "+-": result = first + second - third; break;
                            case "*/" when third != 0: result = first * second / third; break;
                            case "pin" when first <= third: result = Math.Clamp(second, first, third); break;
                            default: return false;
                        }
                    }
                }
                else if (terms.Length != 2) { return false; }
                if (!double.IsFinite(result) || !values.TryAdd(name, result)) { return false; }
            }
            var paths = custom.Element(A + "pathLst")?.Elements(A + "path").ToArray() ?? [];
            if (paths.Length != 1) { return false; }
            var path = paths[0];
            if ((string?)path.Attribute("fill") is not (null or "norm") || (string?)path.Attribute("stroke") is "false" or "0") { return false; }
            if (path.Attribute("w") is not null || path.Attribute("h") is not null) { return false; }
            List<Edge> edges = []; Point? current = null, initial = null; var closed = false;
            foreach (var command in path.Elements())
            {
                if (command.Name == A + "moveTo" || command.Name == A + "lnTo")
                {
                    var point = command.Element(A + "pt");
                    if (!Value((string?)point?.Attribute("x"), out var x) || !Value((string?)point?.Attribute("y"), out var y)) { return false; }
                    var next = new Point(x, y);
                    if (command.Name == A + "moveTo") { if (initial is not null) { return false; } initial = next; }
                    else { if (current is not { } previous) { return false; } edges.Add(new(previous, next, null, 0)); }
                    current = next;
                }
                else if (command.Name == A + "arcTo" && current is { } previous)
                {
                    if (!Value((string?)command.Attribute("wR"), out var rx) || !Value((string?)command.Attribute("hR"), out var ry)
                        || !Value((string?)command.Attribute("stAng"), out var start) || !Value((string?)command.Attribute("swAng"), out var sweep)
                        || rx < 0 || !Equal(rx, ry) || !Equal(Math.Abs(sweep), 5400000) || start % 5400000 != 0) { return false; }
                    var begin = Unit(start); var end = Unit(start + sweep);
                    var center = new Point(previous.X - rx * begin.X, previous.Y - ry * begin.Y);
                    var next = new Point(center.X + rx * end.X, center.Y + ry * end.Y);
                    edges.Add(new(previous, next, center, rx)); current = next;
                }
                else if (command.Name == A + "close" && current is { } last && initial is { } first)
                { if (!Same(last, first)) { edges.Add(new(last, first, null, 0)); } closed = true; }
                else { return false; }
            }
            if (!closed || edges.Count != 8) { return false; }
            Edge[] expected =
            [
                new(new(radius, 0), new(w - radius, 0), null, 0), new(new(w, radius), new(w, h - radius), null, 0),
                new(new(w - radius, h), new(radius, h), null, 0), new(new(0, h - radius), new(0, radius), null, 0),
                new(new(w - radius, 0), new(w, radius), new(w - radius, radius), radius),
                new(new(w, h - radius), new(w - radius, h), new(w - radius, h - radius), radius),
                new(new(radius, h), new(0, h - radius), new(radius, h - radius), radius),
                new(new(0, radius), new(radius, 0), new(radius, radius), radius)
            ];
            foreach (var wanted in expected)
            {
                var index = edges.FindIndex(e => (Same(e.Start, wanted.Start) && Same(e.End, wanted.End) || Same(e.Start, wanted.End) && Same(e.End, wanted.Start))
                    && (e.Center is null && wanted.Center is null || e.Center is { } c && wanted.Center is { } wc && Same(c, wc) && Equal(e.Radius, wanted.Radius)));
                if (index < 0) { return false; } edges.RemoveAt(index);
            }
            return edges.Count == 0;

            bool Value(string? text, out double value)
            { value = 0; return text is not null && (values.TryGetValue(text, out value) || Numeric(text, out value)); }
        }
    }

    private static bool Numeric(string text, out double value) => double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    private static bool Equal(double first, double second) => Math.Abs(first - second) < 0.000001;
    private static bool Same(Point first, Point second) => Equal(first.X, second.X) && Equal(first.Y, second.Y);
    private static Point Unit(double angle)
    {
        var quadrant = ((long)(angle / 5400000) % 4 + 4) % 4;
        return quadrant switch { 0 => new(1, 0), 1 => new(0, 1), 2 => new(-1, 0), _ => new(0, -1) };
    }
}
