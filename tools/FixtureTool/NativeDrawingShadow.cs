using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Cartesian source intent is independent of the converter's polar representation.
internal static class NativeDrawingShadow
{
    public static IReadOnlyList<string> Check(XElement drawing, JsonElement shadow)
    {
        XNamespace x = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing", a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var errors = new List<string>(); var props = drawing.Element(x + "spPr"); var effects = props?.Element(a + "effectLst"); var native = effects?.Element(a + "outerShdw");
        Require(props?.Element(a + "effectDag") is null, "A shape shadow has an unqualified effect graph.");
        var style = drawing.Element(x + "style")?.Element(a + "effectRef");
        Require(style is null || Number(style, "idx") == 0, "A shape shadow depends on an unqualified live effect-style binding.");
        if (shadow.ValueKind == JsonValueKind.Null)
        { Require(effects is null || !effects.Elements().Any(), "A hidden shape shadow is visible."); return errors; }
        Require(native is not null && effects?.Elements().Count() == 1, "The shape shadow effect is missing or duplicated.");
        var angle = Number(native, "dir") * Math.PI / 10800000; var distance = Number(native, "dist");
        Require(Math.Abs(distance * Math.Cos(angle) - shadow.GetProperty("x").GetDouble()) <= 1
            && Math.Abs(distance * Math.Sin(angle) - shadow.GetProperty("y").GetDouble()) <= 1, "Shape shadow Cartesian offsets differ.");
        Require(Number(native, "blurRad") == 0 && (string?)native?.Attribute("rotWithShape") is "false" or "0", "The shape shadow blur or page-vector policy differs.");
        Require(new[] { "sx", "sy" }.All(n => native?.Attribute(n) is null || (string?)native.Attribute(n) is "100000" or "100%")
            && new[] { "kx", "ky" }.All(n => native?.Attribute(n) is null || Number(native, n) == 0), "The shape shadow is scaled or skewed.");
        var rgb = native?.Element(a + "srgbClr"); Require(rgb is not null && native?.Elements().Count() == 1, "A shape paint color has no qualified RGB binding.");
        decimal opacity = 100000;
        foreach (var effect in rgb?.Elements() ?? [])
        {
            if (effect.Name == a + "alpha" && decimal.TryParse((string?)effect.Attribute("val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) { opacity = value; }
            else { errors.Add("A shape color transform is outside the qualified intent reader."); }
        }
        Require(((string?)rgb?.Attribute("val"))?.ToUpperInvariant() == shadow.GetProperty("color").GetString() && opacity == shadow.GetProperty("opacity").GetDecimal(), "Shape shadow color/opacity differs.");
        return errors;
        void Require(bool condition, string message) { if (!condition) { errors.Add(message); } }
        static long Number(XElement? node, string name) => long.TryParse((string?)node?.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }
}
