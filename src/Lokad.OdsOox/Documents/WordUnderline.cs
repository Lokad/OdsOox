namespace Lokad.OdsOox;

internal enum OdtUnderlinePattern { None, Solid, Dotted, Dash, LongDash, DotDash, DotDotDash, Wave }
internal enum OdtUnderlineType { None, Single, Double }

internal readonly record struct WordUnderline(OdtUnderlinePattern? Pattern, OdtUnderlineType? Type, bool? Bold, bool? WordsOnly, string? Color)
{
    public static WordUnderline Off => new(OdtUnderlinePattern.None, OdtUnderlineType.Single, null, null, null);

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
        if (Pattern == OdtUnderlinePattern.None || Type == OdtUnderlineType.None) { return "none"; }
        if (Pattern is null && Type is null) { return null; }
        var pattern = Pattern ?? OdtUnderlinePattern.Solid;
        var heavy = Bold == true;
        var doubleLine = Type == OdtUnderlineType.Double;
        if (WordsOnly == true)
        {
            if (!heavy && !doubleLine && pattern == OdtUnderlinePattern.Solid) { return "words"; }
            if (!styleDefinition) { context.Unsupported("Word skips spaces only for a single ordinary solid underline. The line style is retained across spaces."); }
        }
        if (doubleLine && pattern is OdtUnderlinePattern.Solid or OdtUnderlinePattern.Wave)
        {
            if (heavy && !styleDefinition) { context.Unsupported("Word has no bold double underline. The double line is retained with ordinary weight."); }
            return pattern == OdtUnderlinePattern.Wave ? "wavyDouble" : "double";
        }
        if (doubleLine && !styleDefinition)
        { context.Unsupported("Word has no double underline for this pattern. A single line retains the pattern and weight."); }
        return (pattern, heavy) switch
        {
            (OdtUnderlinePattern.Dotted, false) => "dotted", (OdtUnderlinePattern.Dotted, true) => "dottedHeavy",
            (OdtUnderlinePattern.Dash, false) => "dash", (OdtUnderlinePattern.Dash, true) => "dashedHeavy",
            (OdtUnderlinePattern.LongDash, false) => "dashLong", (OdtUnderlinePattern.LongDash, true) => "dashLongHeavy",
            (OdtUnderlinePattern.DotDash, false) => "dotDash", (OdtUnderlinePattern.DotDash, true) => "dashDotHeavy",
            (OdtUnderlinePattern.DotDotDash, false) => "dotDotDash", (OdtUnderlinePattern.DotDotDash, true) => "dashDotDotHeavy",
            (OdtUnderlinePattern.Wave, false) => "wave", (OdtUnderlinePattern.Wave, true) => "wavyHeavy",
            _ => heavy ? "thick" : "single"
        };
    }
}
