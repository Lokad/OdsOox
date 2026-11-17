using System.Globalization;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Development-only native guide evaluation shared by contour checks. No runtime
// compiler names or formula construction are used to establish expected geometry.
internal static class NativeGeometryGuides
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static bool TryRead(XElement custom, double width, double height, out Dictionary<string, double> values)
    {
        values = new(StringComparer.Ordinal)
        {
            ["w"] = width, ["h"] = height, ["wd2"] = width / 2, ["hd2"] = height / 2,
            ["ss"] = Math.Min(width, height), ["ssd2"] = Math.Min(width, height) / 2,
            ["hc"] = width / 2, ["vc"] = height / 2, ["l"] = 0, ["t"] = 0, ["r"] = width, ["b"] = height,
            ["cd4"] = 5400000, ["cd2"] = 10800000, ["3cd4"] = 16200000
        };
        foreach (var guide in (custom.Element(A + "avLst")?.Elements(A + "gd") ?? []).Concat(custom.Element(A + "gdLst")?.Elements(A + "gd") ?? []))
        {
            var name = (string?)guide.Attribute("name");
            var terms = ((string?)guide.Attribute("fmla") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (name is null || terms.Length < 2 || !TryValue(values, terms[1], out var first)) { return false; }
            var result = first;
            if (terms[0] == "val") { if (terms.Length != 2) { return false; } }
            else
            {
                if (terms.Length < 3 || !TryValue(values, terms[2], out var second)) { return false; }
                if (terms[0] is "min" or "max" or "sin" or "cos" or "at2")
                {
                    if (terms.Length != 3) { return false; }
                    result = terms[0] switch
                    {
                        "min" => Math.Min(first, second), "max" => Math.Max(first, second),
                        "sin" => first * Math.Sin(second * Math.PI / 10800000),
                        "cos" => first * Math.Cos(second * Math.PI / 10800000),
                        _ => Math.Atan2(second, first) * 10800000 / Math.PI
                    };
                }
                else
                {
                    if (terms.Length != 4 || !TryValue(values, terms[3], out var third)) { return false; }
                    switch (terms[0])
                    {
                        case "+-": result = first + second - third; break;
                        case "*/" when third != 0: result = first * second / third; break;
                        case "pin" when first <= third: result = Math.Clamp(second, first, third); break;
                        case "?:": result = first > 0 ? second : third; break;
                        default: return false;
                    }
                }
            }
            if (!double.IsFinite(result) || !values.TryAdd(name, result)) { return false; }
        }
        return true;
    }

    public static bool TryValue(IReadOnlyDictionary<string, double> values, string? source, out double value)
    {
        value = 0;
        return source is not null && (values.TryGetValue(source, out value)
            || double.TryParse(source, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && double.IsFinite(value));
    }
}
