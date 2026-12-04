namespace Lokad.OdsOox;

internal enum PrintTextPosition { Baseline, Superscript, Subscript }

internal sealed record FontSpec(string Name, double Size, bool Bold, bool Italic, string UnderlineStyle, string UnderlineType, bool Strike, string? Color)
{
    public bool BoldShapeUnderline { get; init; }
    public FontFamilyKind? Family { get; init; }
    public bool? AutomaticColor { get; init; }
    public PrintTextPosition PrintPosition { get; init; }
    public bool? Kerning { get; init; }
    public int? LetterSpacing { get; init; }
    public string? UnderlineColor { get; init; }
    public bool ImplicitShapeUnderlineType { get; init; }
    public string Underline => UnderlineStyle == "none" || UnderlineType == "none" ? "none" : UnderlineType;
}

internal sealed record FontProfile
{
    public static FontProfile Empty { get; } = new();
    public string? Name { get; init; }
    public string? Alias { get; init; }
    public bool StylesDocument { get; init; }
    public double? Size { get; init; }
    public bool? Bold { get; init; }
    public bool? Italic { get; init; }
    public FontFamilyKind? Family { get; init; }
    public int Characters => checked((Name?.Length ?? 0) + (Alias?.Length ?? 0));
    public FontProfile ForBinding() => Alias is null && StylesDocument ? this with { StylesDocument = false } : this;
    public FontProfile PreferAlias() => Alias is null ? this : this with { Name = null };
    public FontProfile Overlay(FontProfile child) => new()
    {
        Name = child.Name ?? (child.Alias is null ? Name : null),
        Alias = child.Alias ?? (child.Name is null ? Alias : null),
        StylesDocument = child.Name is not null || child.Alias is not null ? child.StylesDocument : StylesDocument,
        Size = child.Size ?? Size, Bold = child.Bold ?? Bold, Italic = child.Italic ?? Italic,
        Family = child.Name is not null || child.Alias is not null ? child.Family : child.Family ?? Family
    };
}

internal sealed record FontPatch
{
    public bool? BoldShapeUnderline { get; init; }
    public static FontPatch Empty { get; } = new();
    public FontProfile Latin { get; init; } = FontProfile.Empty;
    public FontProfile Asian { get; init; } = FontProfile.Empty;
    public FontProfile Complex { get; init; } = FontProfile.Empty;
    public string? UnderlineStyle { get; init; }
    public string? UnderlineType { get; init; }
    public string? UnderlineColor { get; init; }
    public bool ImplicitShapeUnderlineType { get; init; }
    public bool? Strike { get; init; }
    public bool SingleShapeUnderline { get; init; }
    public string? Color { get; init; }
    public bool? AutomaticColor { get; init; }
    public PrintTextPosition? PrintPosition { get; init; }
    public bool? Kerning { get; init; }
    public int? LetterSpacing { get; init; }
    public SpreadsheetTextLanguages? Languages { get; init; }
    public int Characters => checked(Latin.Characters + Asian.Characters + Complex.Characters + (int)(Languages?.Characters ?? 0));
    public bool HasScriptProfiles => Asian != FontProfile.Empty || Complex != FontProfile.Empty;
    public bool HasLatinFormatting => Latin.ForBinding() != FontProfile.Empty || UnderlineStyle is not null
        || UnderlineType is not null || Strike is not null || Color is not null || AutomaticColor is not null;
    public FontProfile Profile(TextScript script) => script switch { TextScript.Asian => Asian, TextScript.Complex => Complex, _ => Latin };
    public FontPatch WithProfile(TextScript script, FontProfile value) => script switch
    { TextScript.Asian => this with { Asian = value }, TextScript.Complex => this with { Complex = value }, _ => this with { Latin = value } };
    public FontPatch ForBinding() => this with { Latin = Latin.ForBinding(), Asian = Asian.ForBinding(),
        Complex = Complex.ForBinding(), BoldShapeUnderline = null, ImplicitShapeUnderlineType = false, SingleShapeUnderline = false };
    public FontPatch PreferAliases() => this with { Latin = Latin.PreferAlias(), Asian = Asian.PreferAlias(), Complex = Complex.PreferAlias() };
    public void ReportShapeTypographyLoss(ConversionContext context, string story)
    {
        if (Languages is not null) { context.Unsupported($"Text languages in {story} have no native field. The text is retained."); }
        if (Kerning is not null) { context.Unsupported($"Pair kerning in {story} has no native field. The text is retained."); }
        if (UnderlineColor is not (null or "auto"))
        { context.Unsupported($"Separate underline color in {story} has no native field. The native line follows its text color. Source attribute style:text-underline-color."); }
    }

    public FontPatch WithoutShapeTypography(ConversionContext context, string story)
    {
        if (Languages is null && Kerning is null && UnderlineColor is null && !ImplicitShapeUnderlineType && !SingleShapeUnderline) { return this; }
        ReportShapeTypographyLoss(context, story);
        return this with { Languages = null, Kerning = null, UnderlineColor = null,
            BoldShapeUnderline = null, ImplicitShapeUnderlineType = false, SingleShapeUnderline = false };
    }

    public FontPatch Overlay(FontPatch child) => new()
    {
        Latin = Latin.Overlay(child.Latin), Asian = Asian.Overlay(child.Asian), Complex = Complex.Overlay(child.Complex),
        UnderlineStyle = child.UnderlineStyle ?? UnderlineStyle, UnderlineType = child.UnderlineType ?? UnderlineType,
        UnderlineColor = child.UnderlineColor ?? UnderlineColor,
        BoldShapeUnderline = child.ShapeUnderlineWeight(BoldShapeUnderline),
        ImplicitShapeUnderlineType = (child.UnderlineType ?? UnderlineType) == "double" && child.UsesImplicitShapeUnderlineType(ImplicitShapeUnderlineType),
        SingleShapeUnderline = child.SingleShapeUnderline || child.UnderlineStyle is null && child.UnderlineType is null && SingleShapeUnderline,
        Strike = child.Strike ?? Strike, Color = child.Color ?? Color,
        AutomaticColor = child.AutomaticColor ?? AutomaticColor,
        PrintPosition = child.PrintPosition ?? PrintPosition,
        Kerning = child.Kerning ?? Kerning, LetterSpacing = child.LetterSpacing ?? LetterSpacing,
        Languages = Languages?.Overlay(child.Languages) ?? child.Languages
    };

    // A solid override can select Calc's default single line even if the existing
    // component-wise overlay retains an inherited double type.
    public bool UsesImplicitShapeUnderlineType(bool inherited) => UnderlineType is not null ? ImplicitShapeUnderlineType
        : UnderlineStyle == "solid" || UnderlineStyle is null && inherited;

    public bool? ShapeUnderlineWeight(bool? inherited) => BoldShapeUnderline
        ?? (UnderlineStyle is null && UnderlineType is null ? inherited : null);
}

// Non-Latin properties stay partial so that an absent script size/face can still
// follow a later Latin span override. Native fonts are selected only at use sites.
internal readonly record struct FontSet
{
    public FontSpec Latin { get; }
    public FontProfile Asian { get; }
    public FontProfile Complex { get; }
    public SpreadsheetTextLanguages? Languages { get; init; }
    private FontSpec AsianFont { get; }
    private FontSpec ComplexFont { get; }
    public FontSet(FontSpec latin, FontProfile asian, FontProfile complex)
    {
        Latin = latin; Asian = asian; Complex = complex;
        AsianFont = Select(latin, asian); ComplexFont = Select(latin, complex);
    }
    public static FontSet Initial => new(SpreadsheetStyles.InitialFont, FontProfile.Empty, FontProfile.Empty);
    public bool HasProfiles => Asian != FontProfile.Empty || Complex != FontProfile.Empty;
    public bool HasVariants => AsianFont != Latin || ComplexFont != Latin;
    public FontSpec Select(TextScript script) => script switch { TextScript.Asian => AsianFont, TextScript.Complex => ComplexFont, _ => Latin };
    private static FontSpec Select(FontSpec latin, FontProfile profile)
    {
        if (profile == FontProfile.Empty) { return latin; }
        return latin with
        {
            Name = profile.Name ?? latin.Name, Size = profile.Size ?? latin.Size,
            Bold = profile.Bold ?? latin.Bold, Italic = profile.Italic ?? latin.Italic,
            Family = profile.Name is null ? latin.Family : profile.Family ?? (latin.Family is null ? null : FontFamilyKind.None)
        };
    }
}

internal sealed record SpreadsheetTextLanguages(TextLanguage Latin, TextLanguage Asian, TextLanguage Complex)
{
    public long Characters => Latin.Characters + Asian.Characters + Complex.Characters;
    public TextLanguage Select(TextScript script) => script switch { TextScript.Asian => Asian, TextScript.Complex => Complex, _ => Latin };

    public SpreadsheetTextLanguages Overlay(SpreadsheetTextLanguages? child)
    {
        if (child is null) { return this; }
        var latin = Latin.Overlay(child.Latin);
        var asian = Asian.Overlay(child.Asian);
        var complex = Complex.Overlay(child.Complex);
        return latin == Latin && asian == Asian && complex == Complex ? this : new(latin, asian, complex);
    }
}
