namespace Lokad.OdsOox;

internal enum NumberFormatKind { Number, Date, Time, ElapsedTime, Percentage, Currency, Text, Literal }
internal enum NumberSignSection { None, Positive, Negative, Zero }
internal enum CurrencySignLayout
{
    LeadingMinus,
    LeadingMinusWithSpacedPrefix,
    LeadingMinusWithSpacedSuffix,
    TrailingMinusWithSpacedPrefix,
    MinusAfterPrefix,
    MinusAfterSpacedPrefix,
    Parentheses
}

internal readonly record struct NumberStyleKey(StyleScope Scope, string Name);
internal readonly record struct NumberStyleReference(bool StylesDocument, string Name);
internal readonly record struct NumberFormatSpec(int Id, NumberFormatKind Kind, bool UsesMinguoEra)
{
    public NumberTextAffixes? TextAffixes { get; init; }
    public bool LegacyKoreanWon { get; init; }
}
internal readonly record struct NumberFormatPicture(string StandardCode, string? ExtendedCode);
internal readonly record struct NumberStyleDefinition(NumberFormatPicture Picture, NumberFormatKind Kind, bool UsesMinguoEra,
    NumberSignStyle? Sign, bool ZeroFilledWorksheetDenominator);
internal sealed record NumberSectionMap(string Positive, string Negative, string? Zero)
{
    public bool HasUnqualifiedZeroCurrency { get; init; }
}
internal sealed record NumberTextAffixes(string Prefix, string Suffix);

internal sealed record NumberSignStyle(string Mask, string LocaleId, string? NonnegativeStyle, NumberSectionColor Color, string Part, string? VolatileDiagnostic,
    string? NegativeBody)
{
    public NumberSectionMap? Sections { get; init; }
    public NumberTextAffixes? TextAffixes { get; init; }
    public NumberSignSection Section { get; init; }
    public bool DirectColorReported { get; set; }
    public bool DirectFallbackReported { get; set; }
    public bool WorksheetOnlyComposite { get; set; }
    public bool ThresholdAtOne { get; init; }
    public bool JapaneseLeadingMinus { get; init; }
    public bool AustralianWholeParentheses { get; init; }
    public bool RejectedPair { get; init; }
    public char CurrencyPrefixSpace { get; init; }
    public string? ClosingParenthesisWidthDiagnostic { get; set; }
    public (string First, string? Second)? FallbackFractionAttributes { get; set; }
    public bool DifferentialLossReported { get; set; }
    public string? Composite { get; set; }
    public NumberFormatKind? CompositeKind { get; set; }
    public bool BengaliGroupedDecimal { get; init; }
    public bool ExplicitPercentSign { get; init; }
    public bool EnglishPercentNumericZero { get; init; }
    public bool LegacyKoreanWon { get; set; }
    public NumberSignStyle? VolatilePartner { get; set; }
    public NumberSignStyle? NegativeVolatilePartner { get; set; }
    public NumberSignStyle? ZeroVolatilePartner { get; set; }
    public bool IsVolatilePartner { get; set; }
    public bool RetainedInComposite { get; set; }
}

internal sealed class SpreadsheetNumberFormats : IDisposable
{
    private const string FrenchEuroUnit = "\\ [$€-40C]";
    private const string SwedishKronaUnit = "\\ [$kr-41D]";
    private const string SwissFrancUnit = "[$CHF-807]";
    private const string DanishKroneUnit = "[$kr.-406]";
    internal const string FrenchSpacedPercentage = "0.00\" \"%";
    private const string RegionalSeparatorLoss = "Excel uses its configured decimal and grouping separators in this regional sign picture.";
    private const string JapaneseYenUnit = "[$￥-411]";
    internal const string ThaiKilogramUnit = "\" กก.\"";
    internal const string ThaiKilogramNegativeUnit = "\" กก.)\"";
    internal const string ThaiKilogramDash = "\"– กก.\"";
    private const string ThaiNumeralPrefix = "[$-" + OdsNumberStyleReader.ThaiNumeralLocale + "]";
    internal const string LegacyKoreanWonSymbol = "₩";
    internal const string IsraeliShekelSymbol = "\u200e₪";
    private const string LegacyKoreanWonUnit = "[$" + LegacyKoreanWonSymbol + "-" + OdsNumberStyleReader.KoreanLocale + "]";
    public const string UnsupportedFormatProperty = "Conditional, colored or extended number-format properties are not implemented.";
    public const string ThresholdFractionMask = "# ??/??";
    internal const string SaudiArabicIndicFractionLocale = "2000401";
    internal const string SaudiArabicSingleDigitNegativeMask = "# ?/?";
    internal const string SaudiArabicIndicFractionDisplayLoss =
        "Excel can display a Western zero for suppressed fractions and can round small nonzero values differently in this Arabic-Indic mixed fraction picture.";
    internal const string FixedThirtySecondSignMask = "# ?/32";
    internal const string ZeroFilledFixedSixteenthSignMask = "# 00/16";
    internal const string UngroupedQuarterSignMask = "# ?/4";
    internal const string GroupedQuarterSignMask = "#,##0 ?/4";
    private const string GroupedVariableFractionDisplayLoss =
        "Excel uses its configured grouping separator and can display zero for small nonzero values in this grouped fraction picture.";
    internal const string AlignedVariableFractionDisplayLoss = "Excel can round small nonzero values differently in this aligned variable fraction picture.";

    internal static bool IsNamedRegionalGroupedOptionalFraction(string? locale, string mask) => (locale, mask) is
        (OdsNumberStyleReader.FrenchLocale or OdsNumberStyleReader.SpanishLocale or OdsNumberStyleReader.ItalianLocale
            or OdsNumberStyleReader.NetherlandsDutchLocale, "#,##0 ??/??" or "#,##0 ???/???" or "#,##0 ??/??\" m\"" or "#,##0 ???/???\" m\"");

    internal static bool IsNamedRegionalGroupedFixedFraction(string? locale, string mask) =>
        RegionalGroupedFixedFractionDisplayLoss(locale, mask) is not null;

    private static string? RegionalGroupedFixedFractionDisplayLoss(string? locale, string mask)
    {
        if (locale is not (OdsNumberStyleReader.FrenchLocale or OdsNumberStyleReader.BritishEnglishLocale or OdsNumberStyleReader.GermanLocale
            or OdsNumberStyleReader.SpanishLocale or OdsNumberStyleReader.ItalianLocale or OdsNumberStyleReader.NetherlandsDutchLocale)) { return null; }
        return mask switch
        {
            GroupedQuarterSignMask or GroupedQuarterSignMask + "\" ft\""
                when locale == OdsNumberStyleReader.BritishEnglishLocale
                    || locale == OdsNumberStyleReader.GermanLocale && mask == GroupedQuarterSignMask =>
                "Excel uses its configured grouping separator and can round fixed-quarter midpoint captions differently in this grouped fraction picture.",
            GroupedQuarterSignMask + "\" m\"" when locale == OdsNumberStyleReader.BritishEnglishLocale =>
                "Excel uses its configured grouping separator and can change blank-fraction padding and fixed-quarter midpoint rounding in this grouped fraction picture.",
            "#,##0 ?/8\" m\"" or "#,##0 ?/8\" ft\"" when locale == OdsNumberStyleReader.BritishEnglishLocale =>
                "Spreadsheet editors can use their configured grouping separator and can differ in blank-fraction padding or midpoint rounding for this fixed-eighth picture.",
            // Bare British grouped eighths retain their separate sign-section profile.
            "#,##0 ?/8" or "#,##0 ?/8\" m\"" or "#,##0 ?/8\" ft\"" when locale != OdsNumberStyleReader.BritishEnglishLocale =>
                "Excel uses its configured grouping separator and can round fixed-eighth midpoint captions differently in this grouped fraction picture.",
            "#,##0 ?/16" or "#,##0 ?/16\" m\"" or "#,##0 ?/16\" ft\"" =>
                "Excel uses its configured grouping separator and can round fixed-sixteenth midpoint captions differently in this grouped fraction picture.",
            "#,##0 ??/32" or "#,##0 ??/32\" m\"" or "#,##0 ??/32\" ft\"" =>
                "Excel uses its configured grouping separator and can round fixed-thirty-second midpoint captions differently in this grouped fraction picture.",
            "#,##0 ??/64" or "#,##0 ??/64\" m\"" or "#,##0 ??/64\" ft\"" =>
                "Excel uses its configured grouping separator and can round fixed-sixty-fourth midpoint captions differently in this grouped fraction picture.",
            _ => null
        };
    }

    internal static string? FractionSignDisplayLoss(string? locale, string mask) => (locale, mask) switch
    {
        ("409", "?? ??/??" or "?? ???/???") => AlignedVariableFractionDisplayLoss,
        (OdsNumberStyleReader.UsEnglishLocale, ZeroFilledFixedSixteenthSignMask) =>
            "Excel can change zero padding and midpoint rounding in this fixed-sixteenth fraction picture.",
        (OdsNumberStyleReader.BrazilianPortugueseLocale, "# ?/16") =>
            "Excel can change blank-fraction padding and midpoint rounding in this Brazilian fixed-sixteenth fraction picture.",
        (SaudiArabicIndicFractionLocale, ThresholdFractionMask) => SaudiArabicIndicFractionDisplayLoss,
        (OdsNumberStyleReader.BritishEnglishLocale, UngroupedQuarterSignMask) =>
            "Excel can change blank-fraction padding and midpoint rounding in this ungrouped fixed-quarter picture.",
        (OdsNumberStyleReader.ItalianLocale, "??/??") =>
            "Excel can display 0/1 for small nonzero values in this improper fraction picture.",
        _ when IsNamedRegionalGroupedOptionalFraction(locale, mask) => GroupedVariableFractionDisplayLoss,
        (OdsNumberStyleReader.GermanLocale, "#,##0 ??/??" or "#,##0 ???/???")
            or (OdsNumberStyleReader.FrenchLocale or OdsNumberStyleReader.GermanLocale, "#,##0 ??/??\" ft\"" or "#,##0 ???/???\" ft\"")
            or (OdsNumberStyleReader.GermanLocale or OdsNumberStyleReader.BritishEnglishLocale,
                "#,##0 ??/??\" m\"" or "#,##0 ???/???\" m\"") => GroupedVariableFractionDisplayLoss,
        (OdsNumberStyleReader.FrenchLocale,
            "#,##0 00/??" or "#,##0 000/???" or "#,##0 00/??\" ft\"" or "#,##0 000/???\" ft\""
                or "#,##0 00/??\" m\"" or "#,##0 000/???\" m\"")
            or (OdsNumberStyleReader.BritishEnglishLocale, "#,##0 000/???\" ft\"" or "#,##0 000/???\" m\"")
            or (OdsNumberStyleReader.GermanLocale,
                "#,##0 00/??" or "#,##0 000/???" or "#,##0 00/??\" m\"" or "#,##0 000/???\" m\""
                    or "#,##0 00/??\" ft\"" or "#,##0 000/???\" ft\"") =>
            "Excel uses its configured grouping separator in this grouped fraction picture.",
        _ => RegionalGroupedFixedFractionDisplayLoss(locale, mask)
    };
    // Excel's custom format capacity varies by language version.
    private const int MaxCustomFormats = 200;
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    private readonly Dictionary<NumberStyleKey, NumberStyleDefinition> definitions = [];
    private readonly List<NumberFormatPicture> pictures = [];
    private readonly Dictionary<NumberFormatPicture, int> ids = [];
    private long strings;
    private int capacity;
    private bool frozen;
    private bool hasSignMappingsOrVolatileStyles;
    private bool hasVolatilePartners;
    public IReadOnlyList<NumberFormatPicture> Pictures => pictures;
    public bool HasCompositeTextSections { get; private set; }

    public SpreadsheetNumberFormats(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        // Includes the current bounded format compiler's tokens, text and string-builder overlap.
        reservation = context.Reserve(budget, 24 * 1024);
    }

    public void Add(NumberStyleKey key, NumberFormatPicture picture, NumberFormatKind kind, bool usesMinguoEra,
        NumberSignStyle? sign, bool zeroFilledWorksheetDenominator)
    {
        if (frozen) { context.Invalid("Number styles must precede the spreadsheet body."); }
        Admit(checked(key.Name.Length + PictureCharacters(picture) + (sign?.Mask.Length ?? 0)
            + (sign?.NonnegativeStyle?.Length ?? 0) + (sign?.VolatileDiagnostic?.Length ?? 0) + (sign?.NegativeBody?.Length ?? 0)
            + (sign?.ClosingParenthesisWidthDiagnostic?.Length ?? 0)
            + (sign?.FallbackFractionAttributes?.First.Length ?? 0) + (sign?.FallbackFractionAttributes?.Second?.Length ?? 0)
            + (sign?.Sections?.Positive.Length ?? 0) + (sign?.Sections?.Negative.Length ?? 0) + (sign?.Sections?.Zero?.Length ?? 0)
            + (sign?.TextAffixes?.Prefix.Length ?? 0) + (sign?.TextAffixes?.Suffix.Length ?? 0)));
        if (!definitions.TryAdd(key, new(picture, kind, usesMinguoEra, sign, zeroFilledWorksheetDenominator))) { context.Invalid("A number-style name is duplicated in its scope."); }
        hasSignMappingsOrVolatileStyles |= sign is { NonnegativeStyle: not null } or { VolatileDiagnostic: not null } or { Sections: not null };
    }

    public void Freeze()
    {
        frozen = true;
        if (!hasSignMappingsOrVolatileStyles) { return; }
        foreach (var (key, definition) in definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (definition.Sign is not { RejectedPair: false } sign) { continue; }
            if (sign.Sections is { } sections)
            {
                BindSections(definition, sign, sections);
                continue;
            }
            if (sign.NonnegativeStyle is not { } target) { continue; }
            var reference = new NumberStyleReference(sign.Part == "styles.xml", target);
            var currencySignProfile = definition.Kind == NumberFormatKind.Currency
                ? OdsNumberStyleReader.CurrencySignProfile(sign.LocaleId, key.Scope) : null;
            var leadingMinusSuffixCurrency = (definition.Kind, sign.LocaleId)
                is (NumberFormatKind.Currency, OdsNumberStyleReader.RussianLocale or OdsNumberStyleReader.CzechLocale
                    or OdsNumberStyleReader.PolishLocale or OdsNumberStyleReader.CanadianFrenchLocale);
            var dutchEuro = (definition.Kind, sign.LocaleId) is (NumberFormatKind.Currency, OdsNumberStyleReader.NetherlandsDutchLocale);
            var israeliShekel = (definition.Kind, sign.LocaleId) is (NumberFormatKind.Currency, OdsNumberStyleReader.HebrewLocale);
            var southAfricanRand = (definition.Kind, sign.LocaleId) is (NumberFormatKind.Currency, OdsNumberStyleReader.SouthAfricanEnglishLocale);
            var chineseYuan = (definition.Kind, sign.LocaleId) is (NumberFormatKind.Currency, OdsNumberStyleReader.MainlandChineseLocale);
            var sameScopeCurrency = currencySignProfile is not null || leadingMinusSuffixCurrency || dutchEuro || israeliShekel || southAfricanRand || chineseYuan || sign.JapaneseLeadingMinus || (definition.Kind, sign.LocaleId)
                is (NumberFormatKind.Currency, OdsNumberStyleReader.IndonesianLocale or OdsNumberStyleReader.ChileanSpanishLocale
                    or OdsNumberStyleReader.ArgentineSpanishLocale
                    or OdsNumberStyleReader.TurkishLocale or OdsNumberStyleReader.MalayLocale or OdsNumberStyleReader.AustralianEnglishLocale);
            var nonnegativeDefinition = sameScopeCurrency ? definitions.GetValueOrDefault(new(key.Scope, target)) : FindDefinition(reference);
            if (nonnegativeDefinition is not { Sign: { NonnegativeStyle: null, Section: NumberSignSection.None or NumberSignSection.Positive, Sections: null } nonnegative } partner
                || nonnegative.ExplicitPercentSign || partner.Kind != definition.Kind || nonnegative.LocaleId != sign.LocaleId
                || nonnegative.CurrencyPrefixSpace != sign.CurrencyPrefixSpace) { continue; }
            var differentMasks = nonnegative.Mask != sign.Mask;
            if (sign.AustralianWholeParentheses && (differentMasks || nonnegative.VolatileDiagnostic is null)) { continue; }
            var swedishMixedGrouping = differentMasks && (definition.Kind, sign.LocaleId, nonnegative.Mask, sign.Mask)
                is (NumberFormatKind.Currency, OdsNumberStyleReader.SwedishLocale, "0.00" or "#,##0.00", "0.00" or "#,##0.00");
            var hasParenthesisReserve = nonnegative.ClosingParenthesisWidthDiagnostic is not null;
            if (hasParenthesisReserve && (key.Scope != StyleScope.Named || differentMasks || sign.Color != NumberSectionColor.Red
                || sign.LocaleId == OdsNumberStyleReader.CanadianEnglishLocale))
            { continue; }
            var displayLoss = (definition.Kind, sign.LocaleId, sign.Mask) switch
            {
                (_, _, "#,##0" or "#,##0.00") when currencySignProfile is { } currency =>
                    $"Spreadsheet editors can use their configured {(sign.Mask == "#,##0" ? "grouping separator" : "grouping and decimal separators")} in this {currency.Name} sign picture."
                    + (currency.Layout == CurrencySignLayout.TrailingMinusWithSpacedPrefix
                        ? " Saving and reopening the XLSX in Calc with Arabic separators can misplace grouping or change the displayed precision." : ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.BrazilianPortugueseLocale, _) => RegionalSeparatorLoss,
                (NumberFormatKind.Currency, OdsNumberStyleReader.SwedishLocale, "0.00" or "#,##0.00") =>
                    sign.Mask == "#,##0.00" || swedishMixedGrouping
                        ? "Spreadsheet editors can use their configured grouping and decimal separators in this Swedish krona sign picture."
                        : "Spreadsheet editors can use their configured decimal separator in this ungrouped Swedish krona sign picture.",
                (NumberFormatKind.Currency, OdsNumberStyleReader.NetherlandsDutchLocale, "0.00" or "#,##0.00")
                    => $"Spreadsheet editors can use their configured {(sign.Mask == "0.00" ? "decimal separator" : "grouping and decimal separators")} in this Dutch euro sign picture.",
                (NumberFormatKind.Currency, OdsNumberStyleReader.FrenchLocale, "0.00")
                    => "Excel uses its configured decimal separator in this French euro sign picture.",
                (NumberFormatKind.Currency, OdsNumberStyleReader.IndonesianLocale, "#,##0") =>
                    "Spreadsheet editors can use their configured grouping separator in this Indonesian rupiah sign picture.",
                (NumberFormatKind.Currency, OdsNumberStyleReader.SouthAfricanEnglishLocale, "#,##0" or "#,##0.00") =>
                    $"Spreadsheet editors can use their configured {(sign.Mask == "#,##0" ? "grouping separator" : "grouping and decimal separators")} in this South African rand sign picture.",
                (NumberFormatKind.Currency, OdsNumberStyleReader.MainlandChineseLocale, "#,##0" or "#,##0.00") =>
                    $"Spreadsheet editors can use their configured {(sign.Mask == "#,##0" ? "grouping separator" : "grouping and decimal separators")} in this Chinese yuan sign picture.",
                (NumberFormatKind.Currency, OdsNumberStyleReader.PolishLocale or OdsNumberStyleReader.ArgentineSpanishLocale
                    or OdsNumberStyleReader.CanadianFrenchLocale, "#,##0" or "0.00" or "#,##0.00") => $"Spreadsheet editors can use their configured {sign.Mask switch
                    {
                        "#,##0" => "grouping separator",
                        "0.00" => "decimal separator",
                        _ => "grouping and decimal separators"
                    }} in this {sign.LocaleId switch
                    {
                        OdsNumberStyleReader.PolishLocale => "Polish zloty",
                        OdsNumberStyleReader.ArgentineSpanishLocale => "Argentine peso",
                        _ => "French-Canadian dollar"
                    }} sign picture.",
                (NumberFormatKind.Currency, OdsNumberStyleReader.ChileanSpanishLocale, "#,##0") =>
                    "Spreadsheet editors can use their configured grouping separator in this Chilean peso sign picture.",
                (NumberFormatKind.Currency, OdsNumberStyleReader.JapaneseLocale, "#,##0") when sign.JapaneseLeadingMinus =>
                    "Spreadsheet editors can use their configured grouping separator in this Japanese yen sign picture.",
                (NumberFormatKind.Currency, OdsNumberStyleReader.TurkishLocale or OdsNumberStyleReader.RussianLocale
                    or OdsNumberStyleReader.MalayLocale or OdsNumberStyleReader.AustralianEnglishLocale
                    or OdsNumberStyleReader.HebrewLocale or OdsNumberStyleReader.CzechLocale, "#,##0" or "0.00" or "#,##0.00") => $"Spreadsheet editors can use their configured {sign.Mask switch
                    {
                        "#,##0" => "grouping separator",
                        "0.00" => "decimal separator",
                        _ => "grouping and decimal separators"
                    }} in this {sign.LocaleId switch
                    {
                        OdsNumberStyleReader.RussianLocale => "Russian ruble",
                        OdsNumberStyleReader.CzechLocale => "Czech koruna",
                        OdsNumberStyleReader.MalayLocale => "Malaysian ringgit",
                        OdsNumberStyleReader.AustralianEnglishLocale => "Australian dollar",
                        OdsNumberStyleReader.HebrewLocale => "Israeli shekel",
                        _ => "Turkish lira"
                    }} sign picture.",
                _ => FractionSignDisplayLoss(sign.LocaleId, sign.Mask)
            };
            if ((definition.Kind, sign.LocaleId, sign.Mask) is (NumberFormatKind.Currency, OdsNumberStyleReader.SwissGermanLocale, "#,##0.00"))
            {
                displayLoss = "Excel uses its configured grouping separator in this Swiss franc sign picture.";
            }
            if (displayLoss is null && OdsNumberStyleReader.IsRegionalDecimalSignLocale(sign.LocaleId)
                && (definition.Kind is (NumberFormatKind.Number or NumberFormatKind.Percentage)
                    || (definition.Kind, sign.LocaleId) is (NumberFormatKind.Currency, OdsNumberStyleReader.GermanLocale)))
            {
                var quote = sign.NegativeBody is not null ? sign.Mask.IndexOf('"') : -1;
                var numericMask = quote >= 0 ? sign.Mask.AsSpan(0, quote) : sign.Mask.AsSpan();
                if (numericMask.IndexOfAnyExcept("0#,.") < 0)
                { displayLoss = RegionalSeparatorLoss; }
            }
            var permitsUnpaintedNegative = sign.Color == NumberSectionColor.None
                && (OdsNumberStyleReader.AllowsUnpaintedCurrencySign(key.Scope, currencySignProfile?.Layout)
                    || leadingMinusSuffixCurrency || dutchEuro || israeliShekel || southAfricanRand || chineseYuan || sign.JapaneseLeadingMinus
                    || (definition.Kind, sign.LocaleId) is (NumberFormatKind.Currency, OdsNumberStyleReader.IndonesianLocale
                        or OdsNumberStyleReader.MalayLocale or OdsNumberStyleReader.AustralianEnglishLocale or OdsNumberStyleReader.ArgentineSpanishLocale));
            if (displayLoss is not null && (differentMasks && !swedishMixedGrouping
                || sign.Color != NumberSectionColor.Red && !permitsUnpaintedNegative
                || nonnegative is not { Color: NumberSectionColor.None, VolatileDiagnostic: not null })) { continue; }
            if (sign.ThresholdAtOne && (differentMasks
                || nonnegative is not { Color: NumberSectionColor.None, VolatileDiagnostic: not null }
                || definitions.ContainsKey(new(StyleScope.StylesAutomatic, target)))) { continue; }
            if (differentMasks && !swedishMixedGrouping)
            {
                if (definition.Kind != NumberFormatKind.Number
                    || sign is not { Color: NumberSectionColor.Red, NegativeBody: null }
                    || nonnegative is not { Color: NumberSectionColor.None, VolatileDiagnostic: not null }) { continue; }
                if (sign.Mask == FixedThirtySecondSignMask)
                {
                    if (nonnegative.Mask != "# ?/16" || definitions.ContainsKey(new(StyleScope.StylesAutomatic, target))) { continue; }
                    displayLoss = "Excel can round exact midpoints differently in this fixed-sixteenth and fixed-thirty-second fraction picture.";
                }
                else if (sign is { LocaleId: SaudiArabicIndicFractionLocale, Mask: SaudiArabicSingleDigitNegativeMask })
                {
                    if (nonnegative.Mask != ThresholdFractionMask) { continue; }
                    displayLoss = "Excel can display Western zero and can round or align this asymmetric Arabic-Indic mixed fraction differently.";
                }
                else if (sign is not { Mask: "# ???/???", LocaleId: "409" or OdsNumberStyleReader.NetherlandsDutchLocale }
                    || nonnegative.Mask != "# ??/??") { continue; }
            }
            var (unit, trailingUnit) = (definition.Kind, sign.LocaleId) switch
            {
                (_, _) when currencySignProfile is { } currency => CurrencySignUnits(currency.Symbol, sign.LocaleId, currency.Layout),
                (NumberFormatKind.Currency, OdsNumberStyleReader.BritishEnglishLocale) => ("[$£-809]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.AustralianEnglishLocale) => ("[$$-C09]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.HebrewLocale) => ("[$" + IsraeliShekelSymbol + "-40D]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.CanadianEnglishLocale) => ("[$$-1009]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.MexicanSpanishLocale) => ("[$$-80A]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.IrishEnglishLocale) => ("[$€-1809]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.NetherlandsDutchLocale) => (@"[$€-413]\ ", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.IndonesianLocale) => ("[$Rp-421]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.ArgentineSpanishLocale) => ("[$$-2C0A]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.ChileanSpanishLocale) => ("[$$-340A]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.SouthAfricanEnglishLocale) => ("[$R-1C09]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.MainlandChineseLocale) => ("[$￥-804]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.TurkishLocale) => ("[$₺-41F]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.MalayLocale) => ("[$RM-43E]", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.RussianLocale) => ("", "\\ [$₽-419]"),
                (NumberFormatKind.Currency, OdsNumberStyleReader.CzechLocale) => ("", "\\ [$Kč-405]"),
                (NumberFormatKind.Currency, OdsNumberStyleReader.PolishLocale) => ("", "\\ [$zł-415]"),
                (NumberFormatKind.Currency, OdsNumberStyleReader.CanadianFrenchLocale) => ("", "\\ [$$-C0C]"),
                (NumberFormatKind.Currency, OdsNumberStyleReader.FrenchLocale) => ("", FrenchEuroUnit),
                (NumberFormatKind.Currency, OdsNumberStyleReader.SwedishLocale) => ("", SwedishKronaUnit),
                (NumberFormatKind.Currency, OdsNumberStyleReader.GermanLocale) => ("", "\\ [$€-407]"),
                (NumberFormatKind.Currency, OdsNumberStyleReader.JapaneseLocale) => (JapaneseYenUnit, ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.SwissGermanLocale) => (SwissFrancUnit + @"\ ", ""),
                (NumberFormatKind.Currency, OdsNumberStyleReader.BrazilianPortugueseLocale) => ($@"[$R$-416]\{sign.CurrencyPrefixSpace}", ""),
                (NumberFormatKind.Currency, _) => ("[$$-409]", ""),
                _ => ("", "")
            };
            var locale = unit.Length != 0 || trailingUnit.Length != 0 ? unit : $"[$-{sign.LocaleId}]";
            var body = definition.Kind == NumberFormatKind.Percentage ? sign.Mask + "%" : sign.Mask + trailingUnit;
            var positiveBody = differentMasks ? nonnegative.Mask + trailingUnit : hasParenthesisReserve ? body + "_)" : body;
            var positiveColor = nonnegative.Color.Token();
            var negativeColor = sign.Color.Token();
            // The explicit negative section suppresses Excel's automatic minus.
            var composite = (definition.Kind, sign.LocaleId) switch
            {
                (NumberFormatKind.Currency, OdsNumberStyleReader.ChileanSpanishLocale) => $"{locale}{positiveBody};{negativeColor}{locale}\" -\"{body}",
                _ when currencySignProfile is { Layout: CurrencySignLayout.TrailingMinusWithSpacedPrefix }
                    => $"{locale}{positiveBody};{negativeColor}{locale}{body}\" -\"",
                _ when currencySignProfile is { Layout: CurrencySignLayout.MinusAfterPrefix }
                    => $@"{locale}{positiveBody};{negativeColor}{locale}\-{body}",
                _ when currencySignProfile is { Layout: CurrencySignLayout.MinusAfterSpacedPrefix } spaced
                    => $"{locale}{positiveBody};{negativeColor}[${spaced.Symbol}-{sign.LocaleId}]\" -\"{body}",
                (NumberFormatKind.Currency, var currencyLocale) when sign.JapaneseLeadingMinus
                    || currencySignProfile is { Layout: CurrencySignLayout.LeadingMinus or CurrencySignLayout.LeadingMinusWithSpacedPrefix
                        or CurrencySignLayout.LeadingMinusWithSpacedSuffix }
                    || leadingMinusSuffixCurrency || chineseYuan || currencyLocale is OdsNumberStyleReader.TurkishLocale
                        or OdsNumberStyleReader.MalayLocale
                    || currencyLocale == OdsNumberStyleReader.AustralianEnglishLocale && !sign.AustralianWholeParentheses
                    => $"{locale}{positiveBody};{negativeColor}\\-{locale}{body}",
                _ when southAfricanRand => $"{locale}\\ {positiveBody};{negativeColor}{locale}\\-{body}",
                _ when israeliShekel => $"{locale}\\ {positiveBody};{negativeColor}{locale}\" -\"{body}",
                _ when dutchEuro => $"{locale}{positiveBody};{negativeColor}{locale}{body}\\-",
                (_, SaudiArabicIndicFractionLocale) => $"{locale}{positiveBody};{negativeColor}{locale}\\({body}\\)",
                _ when sign.ThresholdAtOne => $"[>=1]{locale}{positiveBody};{negativeColor}[<0]\\({body}\\);{negativeColor}\\({body}\\)",
                _ when sign.NegativeBody is { } negativeBody => $"{positiveColor}{locale}{positiveBody};{negativeColor}\\({unit}{negativeBody}",
                _ => $"{positiveColor}{locale}{positiveBody};{negativeColor}\\({unit}{body}\\)"
            };
            if (composite.Length > 255) { continue; }
            if (displayLoss is not null) { Report(sign, displayLoss); }
            Admit(composite.Length);
            sign.Composite = composite;
            sign.WorksheetOnlyComposite |= displayLoss is not null || sign.ThresholdAtOne || differentMasks || hasParenthesisReserve
                || nonnegative.Color != NumberSectionColor.None || IsNewPaletteColor(sign.Color);
            sign.VolatilePartner = RetainVolatilePartner(nonnegative);
        }
        foreach (var definition in definitions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (definition.Sign is not { Composite: null } sign) { continue; }
            if (!sign.IsVolatilePartner && sign.VolatileDiagnostic is { } diagnostic) { ReportVolatileFallback(sign, diagnostic); }
            else if (!sign.IsVolatilePartner) { ReportFractionAttributes(sign); }
            if (sign.Sections is { } sections)
            {
                ReportParenthesisWidthFallback(sign);
                Report(sign, UnsupportedFormatProperty);
                Report(sign, UnsupportedFormatProperty);
                if (sections.Zero is not null) { Report(sign, UnsupportedFormatProperty); }
                if (OdsNumberStyleReader.IndicAccountingLocalePrefix(sign.LocaleId) is not null && definition.Kind == NumberFormatKind.Currency)
                { Report(sign, OdsNumberStyleReader.UnsupportedDigitSystem); }
            }
            if (sign is { BengaliGroupedDecimal: true, Sections: not null })
            { Report(sign, OdsNumberStyleReader.UnsupportedDigitSystem); }
            if (sign.NonnegativeStyle is null) { continue; }
            if (sign.Color != NumberSectionColor.None) { Report(sign, UnsupportedFormatProperty); }
            Report(sign, UnsupportedFormatProperty);
        }
    }

    private static (string Prefix, string Suffix) CurrencySignUnits(string symbol, string locale, CurrencySignLayout layout)
    {
        var unit = "[$" + $"{symbol}-{locale}]";
        return layout switch
        {
            CurrencySignLayout.LeadingMinusWithSpacedPrefix or CurrencySignLayout.TrailingMinusWithSpacedPrefix
                or CurrencySignLayout.MinusAfterSpacedPrefix => (unit + @"\ ", ""),
            CurrencySignLayout.LeadingMinusWithSpacedSuffix => ("", @"\ " + unit),
            _ => (unit, "")
        };
    }

    private void BindSections(NumberStyleDefinition definition, NumberSignStyle sign, NumberSectionMap sections)
    {
        // Report the partner and map losses in their normal fallback order.
        if (sections.HasUnqualifiedZeroCurrency) { return; }
        var named = sign.Part == "styles.xml";
        var sterlingAccounting = named && sign.LocaleId == OdsNumberStyleReader.BritishEnglishLocale
            && sign.ClosingParenthesisWidthDiagnostic is not null;
        if (FindDefinition(new(named, sections.Positive)) is not { Sign: { } positiveSign } positive
            || (positiveSign.Section != NumberSignSection.Positive
                && !(sterlingAccounting && positiveSign is { Section: NumberSignSection.None, ClosingParenthesisWidthDiagnostic: not null }))
            || FindDefinition(new(named, sections.Negative)) is not { Sign: { Section: NumberSignSection.Negative } negativeSign } negative
            || positive.Kind != negative.Kind || positiveSign.LocaleId != sign.LocaleId || negativeSign.LocaleId != sign.LocaleId)
        { return; }
        var prefix = $"[$-{sign.LocaleId}]";
        var thaiKilograms = sign.LocaleId == OdsNumberStyleReader.ThaiLocale;
        var standalonePrefix = thaiKilograms && definition.Picture.StandardCode.StartsWith(ThaiNumeralPrefix, StringComparison.Ordinal)
            ? ThaiNumeralPrefix : prefix;
        var standalone = definition.Picture.StandardCode[standalonePrefix.Length..];
        var zero = standalone;
        var text = "";
        NumberSignStyle? zeroSign = null;
        var percentageZero = false;
        if (sections.Zero is { } target)
        {
            if (FindDefinition(new(named, target)) is not { Sign: { Section: NumberSignSection.Zero or NumberSignSection.Positive } matched } explicitZero
                || matched.LocaleId != sign.LocaleId || !(explicitZero.Kind is NumberFormatKind.Number or NumberFormatKind.Literal
                    || explicitZero.Kind == NumberFormatKind.Percentage && positive.Kind == NumberFormatKind.Percentage))
            { return; }
            zeroSign = matched;
            percentageZero = explicitZero.Kind == NumberFormatKind.Percentage;
            zero = explicitZero.Picture.StandardCode[prefix.Length..];
            text = ";" + standalone;
        }
        var positivePicture = positive.Picture.StandardCode.AsSpan(prefix.Length);
        var negativePicture = negative.Picture.StandardCode.AsSpan(prefix.Length);
        var french = sign.LocaleId == OdsNumberStyleReader.FrenchLocale;
        var swedish = sign.LocaleId == OdsNumberStyleReader.SwedishLocale;
        var swissFranc = sign.LocaleId == OdsNumberStyleReader.SwissGermanLocale && positive.Kind == NumberFormatKind.Currency;
        var danishKrone = sign.LocaleId == OdsNumberStyleReader.DanishLocale && positive.Kind == NumberFormatKind.Currency;
        var norwegianKrone = sign.LocaleId == OdsNumberStyleReader.NorwegianBokmalLocale && positive.Kind == NumberFormatKind.Currency;
        var indicAccountingPrefix = OdsNumberStyleReader.IndicAccountingLocalePrefix(sign.LocaleId);
        var localeZeroDash = french || swedish || sign.LocaleId == OdsNumberStyleReader.JapaneseLocale;
        var korean = sign.LocaleId == OdsNumberStyleReader.KoreanLocale;
        var canadian = sign.LocaleId == OdsNumberStyleReader.CanadianEnglishLocale && positive.Kind == NumberFormatKind.Currency;
        var groupedLeadingMinusEuro = named && positive.Kind == NumberFormatKind.Currency
            && OdsNumberStyleReader.CurrencySignProfile(sign.LocaleId, StyleScope.Named)
                is { Symbol: "€", Layout: CurrencySignLayout.LeadingMinusWithSpacedSuffix };
        var trailingEuro = positive.Kind == NumberFormatKind.Currency
            && (sign.LocaleId == OdsNumberStyleReader.AustrianGermanLocale
                || groupedLeadingMinusEuro || named && (sign.LocaleId == OdsNumberStyleReader.GermanLocale
                    || french && positiveSign.Mask is ("0.00" or "#,##0.00")));
        var frenchCanadian = sign.LocaleId == OdsNumberStyleReader.CanadianFrenchLocale && positive.Kind == NumberFormatKind.Currency;
        var vietnamese = sign.LocaleId == OdsNumberStyleReader.VietnameseLocale && positive.Kind == NumberFormatKind.Currency;
        var polish = sign.LocaleId == OdsNumberStyleReader.PolishLocale && positive.Kind == NumberFormatKind.Currency;
        var legacyKoreanWon = false;
        var negativePrefix = "";
        var signedPercent = positiveSign.ExplicitPercentSign || negativeSign.ExplicitPercentSign;
        if (signedPercent)
        {
            if (!named || !positiveSign.ExplicitPercentSign || positive.Kind != NumberFormatKind.Percentage
                || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red
                || negativeSign.Mask != "0.00" || sections.Zero is not null)
            { return; }
            var american = sign.LocaleId == OdsNumberStyleReader.UsEnglishLocale;
            if (american && negativeSign.ExplicitPercentSign && definition.Kind == NumberFormatKind.Percentage && standalone == "0.00%")
            { zero = standalone; }
            else if (standalone == "\"–\"") { zero = @"\–"; }
            else { return; }

            if (negativeSign.ExplicitPercentSign) { negativePicture = @"\-0.00%"; }
            else if (american && negativePicture.SequenceEqual("\"(\"0.00%\")\"")) { negativePicture = @"\(0.00%\)"; }
            else { return; }
            positivePicture = @"\+0.00%";
        }
        else if (sign.EnglishPercentNumericZero) { return; }
        if (thaiKilograms)
        {
            var mask = positiveSign.Mask;
            if (positive.Kind != NumberFormatKind.Number || mask != negativeSign.Mask || sections.Zero is not null
                || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red)
            { return; }
            var amount = mask + ThaiKilogramUnit;
            if (standalonePrefix == ThaiNumeralPrefix && standalone == amount) { zero = ThaiNumeralPrefix + amount; }
            else if (standalonePrefix == prefix && standalone == ThaiKilogramDash) { zero = standalone; }
            else { return; }
            prefix = negativePrefix = ThaiNumeralPrefix;
            positivePicture = amount;
            negativePicture = @"\(" + mask + ThaiKilogramNegativeUnit;
        }
        var bengaliDecimal = positiveSign.BengaliGroupedDecimal || negativeSign.BengaliGroupedDecimal;
        if (bengaliDecimal)
        {
            var mask = positiveSign.Mask;
            if (indicAccountingPrefix is null || !positiveSign.BengaliGroupedDecimal || !negativeSign.BengaliGroupedDecimal
                || negativeSign.Mask != mask || positiveSign.Color != NumberSectionColor.None
                || negativeSign.Color != NumberSectionColor.Red || sections.Zero is not null)
            { return; }
            if (sign.BengaliGroupedDecimal && definition.Kind == positive.Kind
                && mask.AsSpan("#,##".Length).SequenceEqual(standalone))
            { zero = indicAccountingPrefix + standalone; }
            else if (standalone == "\"–\"") { zero = @"\–"; }
            else { return; }
            prefix = negativePrefix = indicAccountingPrefix;
            positivePicture = mask;
            negativePicture = @"\(" + mask + @"\)";
        }
        else if (indicAccountingPrefix is not null)
        {
            if (positive.Kind != NumberFormatKind.Currency || positiveSign.Mask != negativeSign.Mask
                || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red
                || sections.Zero is not null) { return; }
            switch (positiveSign.Mask)
            {
                case OdsNumberStyleReader.GroupedTakaPrefix:
                    positivePicture = @"\৳#,##0.00";
                    negativePicture = "\"(৳\"#,##0.00\\)";
                    break;
                case OdsNumberStyleReader.GroupedTakaSuffix:
                    positivePicture = "#,##0.00\" ৳\"";
                    negativePicture = "\\(#,##0.00\" ৳)\"";
                    break;
                case OdsNumberStyleReader.UngroupedTakaPrefix:
                    positivePicture = @"\৳0.00";
                    negativePicture = "\"(৳\"0.00\\)";
                    break;
                case OdsNumberStyleReader.UngroupedRupeePrefix or OdsNumberStyleReader.UngroupedWholeRupeePrefix:
                    var prefixedAmount = positiveSign.Mask == OdsNumberStyleReader.UngroupedRupeePrefix ? "0.00" : "0";
                    positivePicture = @"\₹" + prefixedAmount;
                    negativePicture = "\"(₹\"" + prefixedAmount + @"\)";
                    break;
                case OdsNumberStyleReader.UngroupedRupeeSuffix or OdsNumberStyleReader.UngroupedWholeRupeeSuffix:
                    var suffixedAmount = positiveSign.Mask == OdsNumberStyleReader.UngroupedRupeeSuffix ? "0.00" : "0";
                    positivePicture = suffixedAmount + "\" ₹\"";
                    negativePicture = @"\(" + suffixedAmount + "\" ₹)\"";
                    break;
                default: return;
            }
            if (definition.Kind == NumberFormatKind.Currency)
            {
                if (!OdsNumberStyleReader.IsIndicAccountingNumericZero(sign.LocaleId, standalone) || positiveSign.Mask != standalone) { return; }
                zero = indicAccountingPrefix + positivePicture.ToString();
            }
            else
            {
                if (standalone != "\"–\"") { return; }
                zero = @"\–";
            }
            prefix = negativePrefix = indicAccountingPrefix;
        }
        if (korean)
        {
            var mask = positiveSign.Mask;
            var space = positiveSign.CurrencyPrefixSpace;
            if (positive.Kind != NumberFormatKind.Currency || mask != negativeSign.Mask || space != negativeSign.CurrencyPrefixSpace
                || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red
                || sections.Zero is not null || (mask, space) is not (("0", '\0' or ' ') or ("#,##0", '\0' or '\u00a0')))
            { return; }
            const string legacySymbol = "\"" + LegacyKoreanWonSymbol + "\"";
            var symbol = positivePicture.StartsWith(legacySymbol, StringComparison.Ordinal) ? legacySymbol : "\"￦\"";
            if (!negativePicture.StartsWith("\"(\"" + symbol, StringComparison.Ordinal)) { return; }
            legacyKoreanWon = symbol == legacySymbol;
            var unit = legacyKoreanWon ? LegacyKoreanWonUnit : "[$￦-412]";
            var spacer = space == '\0' ? "" : space.ToString();
            var amount = unit + (spacer.Length == 0 ? "" : "\\" + spacer) + mask;
            if (standalone == symbol + "0" && mask == "0" && space == '\0') { zero = amount; }
            else if (standalone == $"{symbol}\"{spacer}–\"")
            {
                zero = unit + (spacer.Length == 0 ? @"\–" : $"\"{spacer}–\"");
            }
            else { return; }
            prefix = "";
            positivePicture = amount;
            negativePicture = "\\(" + amount + "\\)";
        }
        if (sterlingAccounting)
        {
            if (definition.Kind != NumberFormatKind.Number || positive.Kind != NumberFormatKind.Currency
                || positiveSign.Mask != "#,##0.00" || negativeSign.Mask != positiveSign.Mask || sections.Zero is not null
                || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red
                || positiveSign.ClosingParenthesisWidthDiagnostic is null || standalone != "\"– \"") { return; }
            const string amount = "[$£-809]#,##0.00";
            prefix = "";
            positivePicture = amount + "_)";
            negativePicture = @"\(" + amount + @"\)";
            zero = @"\–_)";
        }
        if (canadian)
        {
            var mask = positiveSign.Mask;
            var reserved = sign.ClosingParenthesisWidthDiagnostic is not null;
            if (mask is not ("0" or "#,##0" or "0.00" or "#,##0.00") || mask != negativeSign.Mask || sections.Zero is not null
                || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red
                || reserved != (positiveSign.ClosingParenthesisWidthDiagnostic is not null))
            { return; }
            const string unit = "[$$-1009]";
            var amount = unit + mask;
            var reserve = reserved ? "_)" : "";
            var trailingText = reserved ? "\" \"" : "";
            if (standalone == (reserved ? "\"$\"\"– \"" : "\"$\"\"–\"")) { zero = unit + @"\–" + reserve; }
            else if (standalone == "\"$\"" + mask + trailingText) { zero = amount + reserve; }
            else { return; }
            prefix = "";
            positivePicture = amount + reserve;
            negativePicture = @"\(" + amount + @"\)";
        }
        if (trailingEuro || frenchCanadian || vietnamese)
        {
            var mask = positiveSign.Mask;
            var space = vietnamese ? positiveSign.CurrencyPrefixSpace : ' ';
            var frenchCanadianCents = frenchCanadian && mask == "0.00";
            var groupedVietnamese = vietnamese && mask == "#,##0" && space == ' ';
            if (!(trailingEuro ? mask is "0.00" or "#,##0.00" : mask == "0" || frenchCanadianCents || groupedVietnamese)
                || mask != negativeSign.Mask || sections.Zero is not null
                || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red
                || vietnamese && space != negativeSign.CurrencyPrefixSpace)
            { return; }
            var symbol = trailingEuro ? "€" : vietnamese ? "₫" : "$";
            var unit = $"[${symbol}-{sign.LocaleId}]";
            var amount = mask + (space == '\0' ? "" : "\\" + space) + unit;
            var spacing = space == '\0' ? "" : $"\"{space}\"";
            if (frenchCanadianCents)
            {
                if (definition.Kind != NumberFormatKind.Number || standalone != "\"–\"") { return; }
                zero = @"\–";
                Report(sign, "Excel uses its configured decimal separator in this French-Canadian dollar format.");
            }
            else if (!groupedVietnamese && space == ' ' && standalone == $"\"– \"\"{symbol}\"") { zero = "\"– \"" + unit; }
            else if (standalone == $"{mask}{spacing}\"{symbol}\"") { zero = amount; }
            else { return; }
            prefix = "";
            positivePicture = amount;
            negativePicture = groupedLeadingMinusEuro ? @"\-" + amount : @"\(" + amount + @"\)";
            if (trailingEuro) { Report(sign, RegionalSeparatorLoss); }
            if (groupedVietnamese)
            {
                Report(sign, "Spreadsheet editors can use their configured grouping separator in this Vietnamese đồng accounting picture.");
            }
        }
        if (swissFranc || danishKrone || norwegianKrone)
        {
            var positiveMask = positiveSign.Mask;
            var negativeMask = negativeSign.Mask;
            if ((positiveMask, negativeMask) is not ("0.00" or "#,##0.00", "0.00" or "#,##0.00") || sections.Zero is not null
                || (danishKrone || norwegianKrone) && positiveMask != negativeMask
                || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red
                || standalone != (swissFranc ? "\"CHF\"\" –\"" : norwegianKrone ? "\"kr\"\" –\"" : "\"kr.\"\" –\"")) { return; }
            var unit = swissFranc ? SwissFrancUnit : norwegianKrone ? "[$kr-414]" : DanishKroneUnit;
            var amountPrefix = unit + @"\ ";
            prefix = "";
            positivePicture = amountPrefix + positiveMask;
            negativePicture = norwegianKrone ? @"\-" + amountPrefix + negativeMask : @"\(" + amountPrefix + negativeMask + @"\)";
            zero = unit + "\" –\"";
            var ungrouped = (positiveMask, negativeMask) == ("0.00", "0.00");
            Report(sign, (swissFranc, ungrouped) switch
            {
                (true, true) => "Spreadsheet editors can use their configured decimal separator in this Swiss franc accounting picture.",
                (true, false) => "Spreadsheet editors can use their configured grouping and decimal separators in this Swiss franc accounting picture.",
                (false, true) when norwegianKrone => "Spreadsheet editors can use their configured decimal separator in this Norwegian krone accounting picture.",
                (false, false) when norwegianKrone => "Spreadsheet editors can use their configured grouping and decimal separators in this Norwegian krone accounting picture.",
                (false, true) => "Spreadsheet editors can use their configured decimal separator in this Danish krone accounting picture.",
                _ => "Spreadsheet editors can use their configured grouping and decimal separators in this Danish krone accounting picture."
            });
        }
        if (polish)
        {
            var mask = positiveSign.Mask;
            if (mask is not ("0.00" or "#,##0.00") || mask != negativeSign.Mask || sections.Zero is not null
                || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red)
            { return; }
            var amount = mask + "\" zł\"";
            if (standalone == "\"– \"\"zł\"") { zero = prefix + "\"– zł\""; }
            else if (standalone == mask + "\" \"\"zł\"") { zero = prefix + amount; }
            else { return; }
            negativePrefix = prefix;
            positivePicture = amount;
            negativePicture = @"\(" + amount + @"\)";
            Report(sign, RegionalSeparatorLoss);
        }
        if (localeZeroDash && !trailingEuro)
        {
            var mask = positiveSign.Mask;
            var frenchDecimal = french && positive.Kind == NumberFormatKind.Number;
            var frenchText = frenchDecimal && sign.TextAffixes is not null;
            var zeroPicture = frenchDecimal ? "\"-\"" : swedish ? "\"– \"\"kr\"" : "\"–\"";
            if (!swedish && negativeSign.Mask != mask || positiveSign.Color != NumberSectionColor.None || negativeSign.Color != NumberSectionColor.Red
                || sections.Zero is not null && !frenchText || (frenchText ? zero : standalone) != zeroPicture) { return; }
            if (swedish)
            {
                if (positive.Kind != NumberFormatKind.Currency
                    || (mask, negativeSign.Mask) is not ("0.00" or "#,##0.00", "0.00" or "#,##0.00")) { return; }
                prefix = "";
                positivePicture = mask + SwedishKronaUnit;
                negativePicture = @"\(" + negativeSign.Mask + SwedishKronaUnit + @"\)";
                zero = "\"– \"[$kr-41D]";
                Report(sign, RegionalSeparatorLoss);
            }
            else if (frenchDecimal)
            {
                if (mask != "0.00") { return; }
                negativePicture = @"\(0.00\)";
                Report(sign, frenchText
                    ? "Excel uses its configured decimal separator, and Calc can omit the text prefix in this French decimal picture."
                    : "Excel uses its configured decimal separator in this French decimal picture.");
            }
            else if (french && positive.Kind == NumberFormatKind.Percentage && positivePicture.SequenceEqual(FrenchSpacedPercentage)
                && negativePicture.SequenceEqual("\"(\"" + FrenchSpacedPercentage + "\")\""))
            {
                positivePicture = @"0.00\ %";
                negativePicture = @"\(0.00\ %\)";
                Report(sign, RegionalSeparatorLoss);
            }
            else
            {
                var qualifiedMask = french ? mask == "0" : mask is "0" or "#,##0";
                if (positive.Kind != NumberFormatKind.Currency || !qualifiedMask) { return; }
                prefix = "";
                var amount = french ? mask + FrenchEuroUnit : JapaneseYenUnit + mask;
                positivePicture = amount;
                negativePicture = "\\(" + amount + "\\)";
            }
            if (!swedish) { zero = frenchDecimal ? @"\-" : @"\–"; }
        }
        var zeroColor = (zeroSign?.Color ?? NumberSectionColor.None).Token();
        var composite = $"{positiveSign.Color.Token()}{prefix}{positivePicture};{negativeSign.Color.Token()}{negativePrefix}{negativePicture};{zeroColor}{zero}{text}";
        if (composite.Length > 255) { return; }
        Admit(composite.Length);
        sign.Composite = composite;
        sign.WorksheetOnlyComposite = signedPercent || bengaliDecimal || thaiKilograms || indicAccountingPrefix is not null || localeZeroDash || korean
            || sterlingAccounting || canadian || trailingEuro || frenchCanadian || vietnamese || polish || swissFranc || danishKrone || norwegianKrone || positiveSign.Color != NumberSectionColor.None || IsNewPaletteColor(negativeSign.Color)
            || zeroColor.Length != 0 || percentageZero;
        sign.CompositeKind = positive.Kind;
        sign.LegacyKoreanWon = legacyKoreanWon;
        HasCompositeTextSections |= sign.TextAffixes is not null;
        sign.VolatilePartner = RetainVolatilePartner(positiveSign);
        sign.NegativeVolatilePartner = RetainVolatilePartner(negativeSign);
        if (zeroSign is not null) { sign.ZeroVolatilePartner = RetainVolatilePartner(zeroSign); }
    }

    private NumberSignStyle? RetainVolatilePartner(NumberSignStyle partner)
    {
        if (partner.VolatileDiagnostic is null) { return null; }
        partner.IsVolatilePartner = true;
        hasVolatilePartners = true;
        return partner;
    }

    private static bool IsNewPaletteColor(NumberSectionColor color) => color is not (NumberSectionColor.None or NumberSectionColor.Red);

    public NumberFormatSpec Resolve(NumberStyleReference reference, bool differential)
    {
        var definition = Find(reference);
        if (!differential && definition.ZeroFilledWorksheetDenominator)
        {
            return Intern(new("[$-409]# ??/00", null), definition.Kind, definition.UsesMinguoEra);
        }
        if (definition.Sign is not { Composite: { } code } sign)
        {
            if (definition.Sign is { } standalone) { ReportParenthesisWidthFallback(standalone); }
            if (definition.Sign is { IsVolatilePartner: true, VolatileDiagnostic: { } diagnostic } partnerStyle
                && (partnerStyle.FallbackFractionAttributes is not null || partnerStyle.BengaliGroupedDecimal
                    || partnerStyle.LocaleId == OdsNumberStyleReader.ThaiLocale
                    || OdsNumberStyleReader.IndicAccountingLocalePrefix(partnerStyle.LocaleId) is not null))
            {
                if (!partnerStyle.DirectFallbackReported)
                {
                    ReportVolatileFallback(partnerStyle, diagnostic);
                    partnerStyle.DirectFallbackReported = true;
                }
            }
            else if (definition.Sign is { IsVolatilePartner: true, Color: not NumberSectionColor.None, DirectColorReported: false } colored)
            {
                Report(colored, UnsupportedFormatProperty);
                colored.DirectColorReported = true;
            }
            return Intern(definition.Picture, definition.Kind, definition.UsesMinguoEra);
        }
        if (differential && sign.WorksheetOnlyComposite)
        {
            if (!sign.DifferentialLossReported)
            {
                Report(sign, UnsupportedFormatProperty);
                sign.DifferentialLossReported = true;
            }
            return Intern(definition.Picture, definition.Kind, definition.UsesMinguoEra);
        }
        var format = Intern(new(code, null), sign.CompositeKind ?? definition.Kind, definition.UsesMinguoEra);
        if (sign.VolatilePartner is { } partner) { partner.RetainedInComposite = true; }
        if (sign.NegativeVolatilePartner is { } negativePartner) { negativePartner.RetainedInComposite = true; }
        if (sign.ZeroVolatilePartner is { } zeroPartner) { zeroPartner.RetainedInComposite = true; }
        return format with { TextAffixes = sign.TextAffixes, LegacyKoreanWon = sign.LegacyKoreanWon };
    }

    public bool TryQualifiedNamedDecimal(NumberStyleReference reference, out bool grouped)
    {
        const string us = "[$-" + OdsNumberStyleReader.UsEnglishLocale + "]";
        var definition = Find(reference);
        grouped = definition.Picture.StandardCode == us + "#,##0.00";
        return definition is { Kind: NumberFormatKind.Number, UsesMinguoEra: false, ZeroFilledWorksheetDenominator: false,
            Picture.ExtendedCode: null } && (grouped || definition.Picture.StandardCode == us + "0.00")
            && definition.Sign is null or { Composite: null, Sections: null, IsVolatilePartner: false,
                NonnegativeStyle: null, Color: NumberSectionColor.None, VolatileDiagnostic: null,
                TextAffixes: null, ClosingParenthesisWidthDiagnostic: null };
    }

    public void ValidateReference(NumberStyleReference reference) => _ = Find(reference);

    // A compatible definition pair can remain unused. Wait for streamed cells and other native styles to bind the composite.
    public void ReportUnusedVolatilePartners()
    {
        if (!hasVolatilePartners) { return; }
        foreach (var definition in definitions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (definition.Sign is { IsVolatilePartner: true, RetainedInComposite: false, DirectFallbackReported: false, VolatileDiagnostic: { } diagnostic } sign)
            { ReportVolatileFallback(sign, diagnostic); }
        }
    }

    private void ReportFractionAttributes(NumberSignStyle sign)
    {
        if (sign.FallbackFractionAttributes is not { } attributes) { return; }
        Report(sign, attributes.First);
        if (attributes.Second is { } second) { Report(sign, second); }
    }

    private void ReportVolatileFallback(NumberSignStyle sign, string diagnostic)
    {
        ReportFractionAttributes(sign);
        Report(sign, diagnostic);
        ReportParenthesisWidthFallback(sign);
        if (sign is { Color: not NumberSectionColor.None, DirectColorReported: false }) { Report(sign, UnsupportedFormatProperty); }
        if (sign.BengaliGroupedDecimal || OdsNumberStyleReader.IndicAccountingLocalePrefix(sign.LocaleId) is not null
            || sign.LocaleId == OdsNumberStyleReader.ThaiLocale)
        { Report(sign, OdsNumberStyleReader.UnsupportedDigitSystem); }
    }

    private void ReportParenthesisWidthFallback(NumberSignStyle sign)
    {
        if (sign.ClosingParenthesisWidthDiagnostic is not { } diagnostic) { return; }
        Report(sign, diagnostic);
        sign.ClosingParenthesisWidthDiagnostic = null;
    }

    private void Report(NumberSignStyle sign, string diagnostic)
    {
        var location = (context.Part, context.Sheet, context.Cell);
        (context.Part, context.Sheet, context.Cell) = (sign.Part, null, null);
        try { context.Unsupported(diagnostic); }
        finally { (context.Part, context.Sheet, context.Cell) = location; }
    }

    private NumberStyleDefinition Find(NumberStyleReference reference)
    {
        if (FindDefinition(reference) is { } definition) { return definition; }
        context.Invalid("A referenced number style is missing from its document scope.");
        return default;
    }

    public NumberStyleDefinition? FindDefinition(NumberStyleReference reference)
    {
        var key = new NumberStyleKey(reference.StylesDocument ? StyleScope.StylesAutomatic : StyleScope.ContentAutomatic, reference.Name);
        return definitions.TryGetValue(key, out var definition)
            || definitions.TryGetValue(key with { Scope = StyleScope.Named }, out definition) ? definition : null;
    }

    public NumberFormatSpec Intern(NumberFormatPicture picture, NumberFormatKind kind, bool usesMinguoEra)
    {
        if (picture == new NumberFormatPicture("General", null)) { return new(0, kind, usesMinguoEra); }
        if (!ids.TryGetValue(picture, out var id))
        {
            if (picture.StandardCode.Length > 255 || picture.ExtendedCode?.Length > 255)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    "A number format exceeds the supported 255-character bound.");
            }
            if (pictures.Count >= MaxCustomFormats)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit,
                    $"The workbook exceeds the supported limit of {MaxCustomFormats} distinct custom number formats.");
            }
            Admit(PictureCharacters(picture));
            id = pictures.Count + 164;
            pictures.Add(picture);
            ids.Add(picture, id);
        }
        return new(id, kind, usesMinguoEra);
    }

    private void Admit(int characters)
    {
        strings = checked(strings + characters * 4L);
        var count = checked(definitions.Count + pictures.Count + 1);
        if (count > capacity) { capacity = Math.Max(8, checked(capacity * 2)); }
        context.Grow(reservation, checked(24 * 1024 + strings + capacity * 512L));
    }

    private static int PictureCharacters(NumberFormatPicture picture)
        => checked(picture.StandardCode.Length + (picture.ExtendedCode?.Length ?? 0));

    public void Dispose() => reservation.Dispose();
}
