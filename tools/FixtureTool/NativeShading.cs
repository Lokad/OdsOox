using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

// Finite literal-color checks: themes and patterned fills need a separate oracle.
internal static class NativeShading
{
    private static readonly XNamespace W = NativeParagraphProperties.W;

    public static string Background(XElement? shading)
    {
        if (shading is null) { return "transparent"; }
        if ((string?)shading.Attribute(W + "val") == "nil")
        {
            // A colored nil is not a qualified transparent reset: reference readers
            // can paint its color despite the no-pattern spelling.
            return shading.Attributes().Any(attribute => attribute.Name == W + "themeFill" || attribute.Name == W + "themeColor"
                || (attribute.Name == W + "fill" || attribute.Name == W + "color") && attribute.Value != "auto") ? "unqualified" : "transparent";
        }
        var attribute = (string?)shading.Attribute(W + "val") switch { "clear" => "fill", "solid" => "color", _ => null };
        if (attribute is null || shading.Attribute(W + (attribute == "fill" ? "themeFill" : "themeColor")) is not null) { return "unqualified"; }
        var color = (string?)shading.Attribute(W + attribute);
        return color is { Length: 6 } && color.All(char.IsAsciiHexDigit) ? color.ToUpperInvariant() : "unqualified";
    }
}
