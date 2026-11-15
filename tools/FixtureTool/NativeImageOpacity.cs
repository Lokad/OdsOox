using System.Globalization;
using System.Numerics;
using System.Xml.Linq;

namespace Lokad.OdsOox.FixtureTool;

internal static class NativeImageOpacity
{
    public static decimal Read(XElement? blip, ICollection<string> errors)
    {
        XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var numerator = new BigInteger(100000);
        var denominator = BigInteger.One;
        foreach (var effect in blip?.Elements() ?? [])
        {
            if (effect.Name == drawing + "alphaModFix")
            {
                var text = (string?)effect.Attribute("amt") ?? "100000";
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount) || amount is < 0 or > 100000)
                { errors.Add("A picture alpha multiplier exceeds the qualified opacity range."); continue; }
                numerator *= amount; denominator *= 100000;
                var common = BigInteger.GreatestCommonDivisor(numerator, denominator);
                numerator /= common; denominator /= common;
            }
            else if (effect.Name.Namespace == drawing && effect.Name.LocalName.StartsWith("alpha", StringComparison.Ordinal))
            { errors.Add("A picture uses an unqualified alpha effect."); }
        }
        var opacity = BigInteger.DivRem(numerator, denominator, out var remainder);
        if (!remainder.IsZero) { errors.Add("A picture opacity exceeds the exact source precision."); }
        return (decimal)opacity;
    }
}
