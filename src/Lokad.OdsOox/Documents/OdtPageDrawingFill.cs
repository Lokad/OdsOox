namespace Lokad.OdsOox;

internal readonly record struct OdtPageDrawingFill
{
    private enum FillMode { Inherit, None, Solid, Unmapped }

    private FillMode Mode { get; init; }
    private string? Color { get; init; }
    private int? Opacity { get; init; }
    public bool BorderOnly { get; init; }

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

    public WordBackground? Apply(WordBackground? layout, string? conflict, ConversionContext context)
    {
        if (Mode == FillMode.Inherit && Color is null && Opacity is null && (!BorderOnly || layout?.Color is null))
        { return layout; }
        if (Mode == FillMode.None) { return Select(null); }

        var solid = Mode == FillMode.Solid || Mode == FillMode.Inherit && layout?.Color is not null;
        var color = Color ?? layout?.Color;
        if (!solid || color is null)
        {
            context.Unsupported("The page drawing fill has no qualified solid color mapping. Lossy conversion retains the legacy background.");
            return layout;
        }
        if (BorderOnly && Opacity != 0)
        {
            context.Unsupported("Word's page color cannot retain a fill drawn only inside the page borders. Lossy conversion omits the fill.");
            return new WordBackground(null);
        }
        if (Opacity is not (null or 100000))
        {
            context.Unsupported("Word's page color cannot retain drawing fill opacity. Lossy conversion keeps the drawing color as a solid fill or clears a fully transparent fill.");
            return new WordBackground(Opacity == 0 ? null : color);
        }
        return Select(color);

        WordBackground Select(string? selected)
        {
            if (conflict is not null && layout is { } previous && previous.Color != selected) { context.Unsupported(conflict); }
            return new WordBackground(selected);
        }
    }
}
