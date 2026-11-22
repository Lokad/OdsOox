namespace Lokad.OdsOox;

internal readonly record struct WordStrikethrough(OdfLinePattern? Pattern, OdfLineType? Type, OdfLineWidth? Width,
    bool? WordsOnly, bool? FixedColor, bool? TextSubstitution)
{
    public static WordStrikethrough Off => new() { EmitOffByDefault = true };
    private bool EmitOffByDefault { get; init; }

    public WordStrikethrough Overlay(WordStrikethrough child)
    {
        var pattern = child.Pattern ?? Pattern;
        var type = child.Type ?? Type;
        // A new line type or pattern can re-enable a line after an inherited off
        // declaration. An explicit off in the same patch still wins.
        if (child.Pattern is null && child.Type is OdfLineType.Single or OdfLineType.Double && pattern == OdfLinePattern.None)
        { pattern = OdfLinePattern.Solid; }
        if (child.Type is null && child.Pattern is not (null or OdfLinePattern.None) && type == OdfLineType.None)
        { type = OdfLineType.Single; }
        return new(pattern, type, child.Width ?? Width, child.WordsOnly ?? WordsOnly, child.FixedColor ?? FixedColor,
            child.TextSubstitution ?? TextSubstitution) { EmitOffByDefault = EmitOffByDefault || child.EmitOffByDefault };
    }

    public OdfLineType? Resolve(bool styleDefinition, ConversionContext context)
    {
        if (Pattern == OdfLinePattern.None || Type == OdfLineType.None) { return OdfLineType.None; }
        if (Pattern is null && Type is null && TextSubstitution != true) { return EmitOffByDefault ? OdfLineType.None : null; }
        if (!styleDefinition)
        {
            if (Pattern is not (null or OdfLinePattern.Solid))
            { context.Unsupported("Word strikethrough uses solid lines. The native line count is retained."); }
            if (Width is not (null or OdfLineWidth.Auto))
            { context.Unsupported("Word strikethrough uses automatic thickness. The authored line width is omitted."); }
            if (WordsOnly == true)
            { context.Unsupported("Word strikethrough includes interword spaces. The line count is retained across spaces."); }
            if (FixedColor == true)
            { context.Unsupported("Word strikethrough follows the font color. The fixed line color is omitted."); }
            if (TextSubstitution == true)
            { context.Unsupported("Word strikethrough has no glyph substitution. Native lines and the original text are retained."); }
        }
        return Type ?? OdfLineType.Single;
    }
}
