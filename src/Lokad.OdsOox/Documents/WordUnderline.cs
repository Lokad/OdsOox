namespace Lokad.OdsOox;

internal readonly record struct WordUnderline(OdfLinePattern? Pattern, OdfLineType? Type, bool? Bold, bool? WordsOnly, string? Color)
{
    public static WordUnderline Off => new(OdfLinePattern.None, OdfLineType.Single, null, null, null);

    public WordUnderline Overlay(WordUnderline child) => new(child.Pattern ?? Pattern, child.Type ?? Type,
        child.Bold ?? Bold, child.WordsOnly ?? WordsOnly, child.Color ?? Color);

    public (string? Value, string? Color) Resolve(bool styleDefinition, ConversionContext context)
    {
        var value = NativeValue(styleDefinition, context);
        // Word removes explicit automatic underline color on save. Keeping fixed
        // colors on the applied runs prevents native styles from reviving them.
        return (value, styleDefinition || Color == "auto" ? null : Color);
    }

    private string? NativeValue(bool styleDefinition, ConversionContext context)
    {
        if (Pattern == OdfLinePattern.None || Type == OdfLineType.None) { return "none"; }
        if (Pattern is null && Type is null) { return null; }
        var pattern = Pattern ?? OdfLinePattern.Solid;
        var heavy = Bold == true;
        var doubleLine = Type == OdfLineType.Double;
        if (WordsOnly == true)
        {
            if (!heavy && !doubleLine && pattern == OdfLinePattern.Solid) { return "words"; }
            if (!styleDefinition) { context.Unsupported("Word skips spaces only for a single ordinary solid underline. The line style is retained across spaces."); }
        }
        if (doubleLine && pattern is OdfLinePattern.Solid or OdfLinePattern.Wave)
        {
            if (heavy && !styleDefinition) { context.Unsupported("Word has no bold double underline. The double line is retained with ordinary weight."); }
            return pattern == OdfLinePattern.Wave ? "wavyDouble" : "double";
        }
        if (doubleLine && !styleDefinition)
        { context.Unsupported("Word has no double underline for this pattern. A single line retains the pattern and weight."); }
        return (pattern, heavy) switch
        {
            (OdfLinePattern.Dotted, false) => "dotted", (OdfLinePattern.Dotted, true) => "dottedHeavy",
            (OdfLinePattern.Dash, false) => "dash", (OdfLinePattern.Dash, true) => "dashedHeavy",
            (OdfLinePattern.LongDash, false) => "dashLong", (OdfLinePattern.LongDash, true) => "dashLongHeavy",
            (OdfLinePattern.DotDash, false) => "dotDash", (OdfLinePattern.DotDash, true) => "dashDotHeavy",
            (OdfLinePattern.DotDotDash, false) => "dotDotDash", (OdfLinePattern.DotDotDash, true) => "dashDotDotHeavy",
            (OdfLinePattern.Wave, false) => "wave", (OdfLinePattern.Wave, true) => "wavyHeavy",
            _ => heavy ? "thick" : "single"
        };
    }
}
