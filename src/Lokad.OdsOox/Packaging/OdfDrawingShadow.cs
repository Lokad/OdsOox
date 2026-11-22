namespace Lokad.OdsOox;

internal sealed record DrawingShadow(string Color, int Opacity, long X, long Y)
{
    public static (long Distance, long Direction) PolarOffset(decimal horizontal, decimal vertical)
    {
        // DrawingML and Word convert the EMU vector to a radius and 60,000ths of a degree.
        var x = (double)horizontal;
        var y = (double)vertical;
        var distance = (long)Math.Round(Math.Sqrt(x * x + y * y), MidpointRounding.AwayFromZero);
        if (distance == 0) { return (0, 0); }
        var direction = (long)Math.Round(Math.Atan2(y, x) * 10800000 / Math.PI, MidpointRounding.AwayFromZero);
        return (distance, (direction + 21600000) % 21600000);
    }
}

// Retain incomplete inherited patches until the actual drawing resolves its style.
internal readonly record struct OdfDrawingShadow
{
    public bool? Visible { get; init; }
    public string? Color { get; init; }
    public int? Opacity { get; init; }
    public long? X { get; init; }
    public long? Y { get; init; }

    public bool TryRead(string name, string value, ConversionContext context, out OdfDrawingShadow result)
    {
        result = this;
        switch (name)
        {
            case "shadow":
                var visibility = value.AsSpan().Trim(" \t\r\n");
                if (visibility is not ("visible" or "hidden")) { context.Invalid("A shape shadow visibility is invalid."); }
                result = this with { Visible = visibility is "visible" }; break;
            case "shadow-color":
                if (!OdfLexical.TryRgbColor(value, out var rgb)) { context.Invalid("An RGB style color is invalid."); }
                result = this with { Color = "FF" + rgb }; break;
            case "shadow-opacity": result = this with { Opacity = OdfOpacity.Read(value, context) }; break;
            case "shadow-offset-x": result = this with { X = OdfDrawingLength.Read(value, true, context) }; break;
            case "shadow-offset-y": result = this with { Y = OdfDrawingLength.Read(value, true, context) }; break;
            default: return false;
        }
        return true;
    }

    public OdfDrawingShadow Overlay(OdfDrawingShadow child) => new()
    {
        Visible = child.Visible ?? Visible, Color = child.Color ?? Color,
        Opacity = child.Opacity ?? Opacity, X = child.X ?? X, Y = child.Y ?? Y
    };

    public DrawingShadow? Resolve(ConversionContext context)
    {
        if (Visible != true) { return null; }
        if (Color is null || X is null || Y is null)
        {
            context.Unsupported("A visible drawing shadow requires an explicit or inherited color and both offsets; the incomplete shadow is omitted.");
            return null;
        }
        return new(Color, Opacity ?? 100000, X.Value, Y.Value);
    }
}
