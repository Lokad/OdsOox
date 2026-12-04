using System.Globalization;

namespace Lokad.OdsOox;

internal enum PagePaint { None, TransparentFill, Unmapped }

internal readonly record struct PageBackground(string? Color, PagePaint Paint)
{
    public bool Prints => Color is not null || Paint == PagePaint.Unmapped;
}

internal readonly record struct OdtPageDrawingFill
{
    private enum FillMode { Inherit, None, Solid, Unmapped }

    private FillMode Mode { get; init; }
    private string? Color { get; init; }
    private int? Opacity { get; init; }
    public bool BorderOnly { get; init; }
    public bool HasUnmappedProperties { get; init; }
    public bool ClearsImage => Mode == FillMode.None && !HasUnmappedProperties;

    public bool TryRead(string name, string value, ConversionContext context, out OdtPageDrawingFill fill)
    {
        fill = this;
        switch (name)
        {
            case "fill":
                fill = this with { Mode = value switch { "none" => FillMode.None, "solid" => FillMode.Solid, _ => FillMode.Unmapped } };
                return true;
            case "fill-color":
                if (!OdfLexical.TryRgbColor(value, out var color)) { context.Invalid("The page drawing fill color is invalid."); }
                fill = this with { Color = color };
                return true;
            case "opacity":
                fill = this with { Opacity = OdfOpacity.Read(value, context) };
                return true;
            default: return false;
        }
    }

    public PageBackground? Apply(PageBackground? layout, string? conflict, ConversionContext context)
    {
        var unmapped = HasUnmappedProperties;
        if (Mode == FillMode.Inherit && Color is null && Opacity is null && (!BorderOnly || layout?.Color is null))
        { return HasUnmappedProperties ? new(layout?.Color, PagePaint.Unmapped) : layout; }
        if (Mode == FillMode.None) { return Select(null); }

        var solid = Mode == FillMode.Solid || Mode == FillMode.Inherit && layout?.Color is not null;
        var color = Color ?? layout?.Color;
        if (!solid || color is null)
        {
            context.Unsupported("The page drawing fill has no qualified solid color mapping. Lossy conversion retains the legacy background.");
            return Mode is FillMode.Solid or FillMode.Unmapped || HasUnmappedProperties
                ? new(layout?.Color, PagePaint.Unmapped) : layout;
        }
        if (BorderOnly && Opacity != 0)
        {
            context.Unsupported("Word's page color cannot retain a fill drawn only inside the page borders. Lossy conversion omits the fill.");
            return new PageBackground(null, PagePaint.Unmapped);
        }
        if (Opacity is not (null or 100000))
        {
            if (Opacity.Value > 0 && Mode == FillMode.Solid && Color is not null
                && !unmapped && layout?.Paint != PagePaint.Unmapped)
            {
                var composite = BlendOverWhite(color, Opacity.Value);
                // Writer can repeat its drawing fill in the layout and the
                // master, alongside the unblended legacy color.
                if (layout?.Color is not { } previous || previous == color || previous == composite)
                {
                    context.Unsupported("Word's page color cannot retain drawing fill opacity. Lossy conversion blends the color against white.");
                    return Background(composite, PagePaint.None);
                }
            }
            context.Unsupported("Word's page color cannot retain drawing fill opacity. Lossy conversion keeps the drawing color as a solid fill or clears a fully transparent fill.");
            return Opacity == 0 ? Background(null, PagePaint.TransparentFill) : Background(color, PagePaint.None);
        }
        return Select(color);

        PageBackground Select(string? selected)
        {
            if (conflict is not null && layout is { } previous && previous.Color != selected) { context.Unsupported(conflict); }
            return Background(selected, PagePaint.None);
        }

        PageBackground Background(string? selected, PagePaint paint)
            => new(selected, unmapped ? PagePaint.Unmapped : paint);
    }

    private static string BlendOverWhite(string color, int opacity)
    {
        var rgb = int.Parse(color, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture, $"{Blend(rgb >> 16):X2}{Blend(rgb >> 8):X2}{Blend(rgb):X2}");

        int Blend(int channel) => ((channel & 255) * opacity + 255 * (100000 - opacity) + 50000) / 100000;
    }
}
