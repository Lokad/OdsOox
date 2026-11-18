using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Bounded source-intent reader for the authored primitive-shape fixtures. It resolves
// live relationships and native geometry/text, independently of runtime model names.
public static class SpreadsheetShapes
{
    public static IReadOnlyList<string> Check(string path, JsonElement intent)
    {
        using var zip = ZipFile.OpenRead(path); List<string> errors = [];
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace x = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing", a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var aspect = intent.TryGetProperty("shapeAspect", out var selected) ? selected.GetString() : "all";
        if (aspect is not ("all" or "geometry" or "text")) { errors.Add("The shape check aspect is unknown."); return errors; }
        var checkGeometry = aspect != "text"; var checkText = aspect != "geometry";
        var binding = NativeWorksheet.Bind(zip, intent.GetProperty("sheet").GetString() ?? "", errors);
        if (binding is null) { return errors; }
        var links = binding.Value.Sheet.Root?.Elements(s + "drawing").ToArray() ?? [];
        Require(links.Length == 1, "The shape worksheet drawing is missing or ambiguous."); if (links.Length != 1) { return errors; }
        var part = DocumentPackage.RelatedPart(zip, binding.Value.Part, "drawing", (string?)links[0].Attribute(r + "id"), errors, true);
        if (part is null) { return errors; }
        XDocument drawing; using (var stream = (zip.GetEntry(part) ?? throw new InvalidDataException()).Open()) { drawing = XDocument.Load(stream); }
        Require(drawing.Root?.Name == x + "wsDr", "The live shape drawing has another root.");
        var anchors = drawing.Root?.Elements().Where(e => e.Name != x + "extLst").ToArray() ?? [];
        var expected = intent.GetProperty("shapes").EnumerateArray().ToArray();
        Require(anchors.Length == expected.Length, "The primitive-shape count differs."); HashSet<long> ids = [];
        for (var index = 0; index < Math.Min(anchors.Length, expected.Length); index++)
        {
            var anchor = anchors[index]; var e = expected[index]; var shapes = anchor.Elements(x + "sp").ToArray();
            Require(shapes.Length == 1 && !anchor.Elements().Any(n => n.Name == x + "pic" || n.Name == x + "graphicFrame"), "A drawing anchor is not exactly one primitive shape.");
            if (shapes.Length != 1) { continue; }
            var shape = shapes[0]; var identity = shape.Element(x + "nvSpPr")?.Element(x + "cNvPr");
            if (e.TryGetProperty("textBox", out var textBox))
            { Require(Flag(shape.Element(x + "nvSpPr")?.Element(x + "cNvSpPr"), "txBox") == textBox.GetBoolean(), "The editable text-box identity differs."); }
            Require(identity is not null && ids.Add(Number(identity, "id")) && Number(identity, "id") > 0, "Shape identities are missing or duplicated.");
            Require((string?)identity?.Attribute("name") == e.GetProperty("name").GetString(), "Shape name or stacking order differs.");
            if (checkText)
            {
                foreach (var (property, attribute) in new[] { ("title", "title"), ("description", "descr") })
                { Require((string?)identity?.Attribute(attribute) == (e.TryGetProperty(property, out var text) ? text.GetString() : null), "Shape alternative metadata differs: " + property); }
            }
            var kind = e.GetProperty("anchor").GetString();
            Require(anchor.Name == x + (kind switch { "absolute" => "absoluteAnchor", "oneCell" => "oneCellAnchor", "twoCell" => "twoCellAnchor", _ => throw new InvalidDataException() }), "Shape anchoring policy differs.");
            Require(anchor.Attribute("editAs") is null or { Value: "twoCell" }, "Shape move/resize policy differs.");
            if (checkGeometry)
            {
                foreach (var (property, node, fields) in new[]
                {
                    ("position", anchor.Element(x + "pos"), new[]{"@x","@y"}), ("extent", anchor.Element(x + "ext"), new[]{"@cx","@cy"}),
                    ("start", anchor.Element(x + "from"), new[]{"col","row","colOff","rowOff"}), ("end", anchor.Element(x + "to"), new[]{"col","row","colOff","rowOff"})
                })
                {
                    if (!e.TryGetProperty(property, out var values)) { continue; }
                    Require(node is not null && fields.Select(f => f[0] == '@' ? Number(node, f[1..]) : Scalar(node?.Element(x + f))).SequenceEqual(values.EnumerateArray().Select(v => v.GetInt64())), "Shape geometry differs: " + property);
                }
                var props = shape.Element(x + "spPr"); var transform = props?.Element(a + "xfrm");
                Require(Number(transform, "rot") == 0, "Shape rotation differs.");
                Require(Flag(transform, "flipH") == (e.TryGetProperty("flipHorizontal", out var horizontal) && horizontal.GetBoolean())
                    && Flag(transform, "flipV") == (e.TryGetProperty("flipVertical", out var vertical) && vertical.GetBoolean()), "Shape orientation differs.");
                if (transform?.Element(a + "ext") is { } ext)
                { Require(e.TryGetProperty("extent", out var size) && new[] { Number(ext, "cx"), Number(ext, "cy") }.SequenceEqual(size.EnumerateArray().Select(v => v.GetInt64())), "The shape's internal extent conflicts with its anchor."); }
                var preset = props?.Element(a + "prstGeom"); var native = (string?)preset?.Attribute("prst");
                if (e.GetProperty("geometry").GetString() == "path") { CheckPath(props, e); }
                else if (e.GetProperty("geometry").GetString() == "roundRect")
                {
                    var size = e.TryGetProperty("extent", out var fixedSize) ? fixedSize.EnumerateArray().Select(v => v.GetInt64()).ToArray()
                        : e.GetProperty("geometryProbeExtent").EnumerateArray().Select(v => v.GetInt64()).ToArray();
                    Require(NativeRoundedRectangle.Check(props, size[0], size[1], e.GetProperty("cornerRadius").GetDecimal()), "The rounded contour or its physical radius differs, including after resizing.");
                }
                else if (e.GetProperty("geometry").GetString() is "arc" or "chord" or "pie")
                {
                    var size = e.TryGetProperty("extent", out var fixedSize) ? fixedSize.EnumerateArray().Select(v => v.GetInt64()).ToArray()
                        : e.GetProperty("geometryProbeExtent").EnumerateArray().Select(v => v.GetInt64()).ToArray();
                    var angles = e.GetProperty("arcAngles").EnumerateArray().Select(v => v.GetDouble()).ToArray();
                    Require(NativeDrawingArc.Check(props, size[0], size[1], e.GetProperty("geometry").GetString() ?? "", angles[0], angles[1]),
                        "The partial ellipse contour, closure or parametric resizing differs.");
                }
                else { Require(native == e.GetProperty("geometry").GetString() && props?.Element(a + "custGeom") is null, "The primitive geometry differs."); }
                CheckPaint(props, e.GetProperty("fill"), "fill");
                var line = props?.Element(a + "ln"); var stroke = e.GetProperty("stroke"); CheckPaint(line, stroke, "stroke");
                if (stroke.ValueKind != JsonValueKind.Null) { Require((line?.Attribute("w") is null ? 9525 : Number(line, "w")) == e.GetProperty("strokeWidth").GetInt64(), "The shape line width differs."); }
                if (e.TryGetProperty("strokeCap", out var cap))
                {
                    var actual = ((string?)line?.Attribute("cap") ?? "flat") switch { "flat" => "butt", "rnd" => "round", "sq" => "square", _ => "invalid" };
                    Require(actual == cap.GetString(), "The shape line cap differs.");
                }
                if (e.TryGetProperty("strokeJoin", out var join))
                {
                    var nodes = line?.Elements().Where(n => n.Name == a + "round" || n.Name == a + "bevel" || n.Name == a + "miter").ToArray() ?? [];
                    Require(nodes.Length <= 1 && (nodes.Length == 0 ? "round" : nodes[0].Name.LocalName) == join.GetString(), "The shape line join differs.");
                    if (join.GetString() == "miter") { Require(nodes.Length == 1 && Number(nodes[0], "lim") == 400000, "The shape miter limit differs."); }
                }
                if (e.TryGetProperty("shadow", out var shadow)) { errors.AddRange(NativeDrawingShadow.Check(shape, shadow)); }
            }
            if (!checkText) { continue; }
            var body = shape.Element(x + "txBody"); var bodyPr = body?.Element(a + "bodyPr");
            if (e.TryGetProperty("autoFit", out var autoFit))
            {
                var modes = bodyPr?.Elements().Where(n => n.Name == a + "noAutofit" || n.Name == a + "normAutofit" || n.Name == a + "spAutoFit").ToArray() ?? [];
                Require(modes.Length == 1 && modes[0].Name.LocalName == autoFit.GetString(), "The text-box fitting policy differs.");
            }
            if (e.TryGetProperty("wrap", out var wrap))
            { Require(((string?)bodyPr?.Attribute("wrap") ?? "square") == wrap.GetString(), "Shape text wrapping differs."); }
            if (e.TryGetProperty("orientation", out var orientation))
            { Require(((string?)bodyPr?.Attribute("vert") ?? "horz") == orientation.GetString(), "Shape text orientation differs."); }
            if (e.TryGetProperty("rightToLeftColumns", out var columns))
            { Require(Flag(bodyPr, "rtlCol") == columns.GetBoolean(), "Shape column direction differs."); }
            var paragraphDefaults = body?.Element(a + "lstStyle")?.Element(a + "defPPr");
            if (e.TryGetProperty("defaultRightToLeft", out var defaultDirection))
            { Require(Flag(paragraphDefaults, "rtl") == defaultDirection.GetBoolean(), "Shape default paragraph direction differs."); }
            var paragraphs = body?.Elements(a + "p").ToArray() ?? [];
            var wanted = e.GetProperty("paragraphs").EnumerateArray().ToArray();
            if (wanted.Length != 0 || e.TryGetProperty("emptyFont", out _))
            {
                Require(((string?)bodyPr?.Attribute("anchor") ?? "t") == e.GetProperty("vertical").GetString(), "Shape text vertical alignment differs.");
                var insets = e.GetProperty("insets").EnumerateArray().Select(v => v.GetInt64());
                Require(new[] { bodyPr?.Attribute("lIns") is null ? 91440 : Number(bodyPr, "lIns"), bodyPr?.Attribute("tIns") is null ? 45720 : Number(bodyPr, "tIns"),
                    bodyPr?.Attribute("rIns") is null ? 91440 : Number(bodyPr, "rIns"), bodyPr?.Attribute("bIns") is null ? 45720 : Number(bodyPr, "bIns") }.SequenceEqual(insets), "Shape text insets differ.");
            }
            if (wanted.Length == 0)
            {
                Require(paragraphs.All(p => p.Value.Length == 0 && p.Elements().All(n => n.Name == a + "endParaRPr"
                    || n.Name == a + "pPr" && n.Elements().All(c => c.Name == a + "defRPr" || c.Name == a + "buNone"))), "A shape without authored text contains additional label content.");
                if (e.TryGetProperty("emptyFont", out var emptyFont))
                {
                    Require(paragraphs.Length != 0, "The empty shape has no insertion paragraph.");
                    foreach (var paragraph in paragraphs)
                    { CheckFont(paragraph.Element(a + "endParaRPr"), paragraph.Element(a + "pPr")?.Element(a + "defRPr") ?? paragraphDefaults?.Element(a + "defRPr"), emptyFont); }
                }
                continue;
            }
            Require(paragraphs.Length == wanted.Length, "The shape paragraph count differs.");
            for (var p = 0; p < Math.Min(paragraphs.Length, wanted.Length); p++)
            {
                var paragraph = paragraphs[p]; var spec = wanted[p]; var defaults = paragraph.Element(a + "pPr")?.Element(a + "defRPr") ?? body?.Element(a + "lstStyle")?.Element(a + "defPPr")?.Element(a + "defRPr");
                Require(((string?)paragraph.Element(a + "pPr")?.Attribute("algn") ?? "l") == spec.GetProperty("alignment").GetString(), "Shape paragraph alignment differs.");
                if (spec.TryGetProperty("rightToLeft", out var rightToLeft))
                { Require(Flag(paragraph.Element(a + "pPr")?.Attribute("rtl") is null ? paragraphDefaults : paragraph.Element(a + "pPr"), "rtl") == rightToLeft.GetBoolean(), "Shape paragraph direction differs."); }
                StringBuilder text = new(); List<(int Start, int Length, XElement? Properties)> runs = [];
                foreach (var item in paragraph.Elements())
                {
                    if (item.Name == a + "pPr" || item.Name == a + "endParaRPr") { continue; }
                    var content = item.Name == a + "r" ? item.Element(a + "t")?.Value : item.Name == a + "br" ? "\n" : null;
                    if (content is null) { errors.Add("The shape contains unqualified live text content."); continue; }
                    runs.Add((text.Length, content.Length, item.Element(a + "rPr"))); text.Append(content);
                }
                Require(text.ToString() == spec.GetProperty("text").GetString(), "The original shape text differs.");
                foreach (var run in spec.GetProperty("runs").EnumerateArray())
                {
                    var start = run.GetProperty("start").GetInt32(); var end = start + run.GetProperty("length").GetInt32(); var covered = 0;
                    foreach (var actual in runs.Where(v => v.Start < end && v.Start + v.Length > start))
                    {
                        covered += Math.Min(end, actual.Start + actual.Length) - Math.Max(start, actual.Start);
                        CheckFont(actual.Properties, defaults, run);
                    }
                    Require(covered == end - start, "An intended shape text range is missing.");
                }
            }
        }
        return errors;

        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        void CheckFont(XElement? properties, XElement? defaults, JsonElement expected)
        {
            var latin = properties?.Element(a + "latin") ?? defaults?.Element(a + "latin");
            Require((string?)latin?.Attribute("typeface") == expected.GetProperty("font").GetString(), "The shape's selected font differs.");
            Require((decimal)Number(properties?.Attribute("sz") is null ? defaults : properties, "sz") / 100 == expected.GetProperty("size").GetDecimal(), "The shape's selected font size differs.");
            Require(Flag(properties?.Attribute("b") is null ? defaults : properties, "b") == expected.GetProperty("bold").GetBoolean(), "The shape's selected font weight differs.");
            var color = properties?.Element(a + "solidFill") ?? defaults?.Element(a + "solidFill");
            Require(Color(color) == (expected.GetProperty("color").GetString(), 100000m), "The shape's selected font color differs.");
        }
        void CheckPath(XElement? properties, JsonElement expectedPath)
        {
            Require(NativeDrawingPath.Check(properties, expectedPath), "The path contour, viewport, fill region or stroke applicability differs.");
        }
        long Number(XElement? node, string name) => long.TryParse((string?)node?.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
        long Scalar(XElement? node) => long.TryParse(node?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : long.MinValue;
        bool Flag(XElement? node, string name) => (string?)node?.Attribute(name) is "1" or "true";
        (string? Rgb, decimal Opacity) Color(XElement? solid)
        {
            var rgb = solid?.Element(a + "srgbClr");
            Require(rgb is not null && solid?.Elements().Count() == 1, "A shape paint color has no qualified RGB binding.");
            decimal opacity = 100000;
            foreach (var effect in rgb?.Elements() ?? [])
            {
                if (effect.Name == a + "alpha" && decimal.TryParse((string?)effect.Attribute("val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var alpha)) { opacity = alpha; }
                else { errors.Add("A shape color transform is outside the qualified intent reader."); }
            }
            return (((string?)rgb?.Attribute("val"))?.ToUpperInvariant(), opacity);
        }
        void CheckPaint(XElement? properties, JsonElement wanted, string kind)
        {
            var solid = properties?.Element(a + "solidFill"); var none = properties?.Element(a + "noFill");
            if (wanted.ValueKind == JsonValueKind.Null) { Require(none is not null && solid is null, "An unpainted shape " + kind + " differs."); }
            else { Require(none is null && Color(solid) == (wanted.GetProperty("color").GetString(), wanted.GetProperty("opacity").GetDecimal()), "Shape " + kind + " color/opacity differs."); }
        }
    }
}
