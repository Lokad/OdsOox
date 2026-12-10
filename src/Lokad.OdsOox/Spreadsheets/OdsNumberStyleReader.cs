using System.Globalization;
using System.Text;
using System.Xml;

namespace Lokad.OdsOox;

internal sealed class OdsNumberStyleReader(SpreadsheetNumberFormats formats, ConversionContext context, bool chart)
{
    public const string Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private const string Style = OdsStyleReader.Style;
    private const string Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private const string Loext = OdfPackage.LibreOfficeExtension;
    internal const string UsEnglishLocale = "409";
    internal const string BritishEnglishLocale = "809";
    internal const string AustralianEnglishLocale = "C09";
    internal const string CanadianEnglishLocale = "1009";
    internal const string CanadianFrenchLocale = "C0C";
    internal const string IrishEnglishLocale = "1809";
    internal const string FrenchLocale = "40C";
    internal const string SpanishLocale = "C0A";
    internal const string MexicanSpanishLocale = "80A";
    internal const string BrazilianPortugueseLocale = "416";
    internal const string SwedishLocale = "41D";
    internal const string PolishLocale = "415";
    internal const string NetherlandsDutchLocale = "413";
    internal const string HebrewLocale = "40D";
    private const string HindiIndiaLocale = "439";
    private const string BengaliIndiaLocale = "445";
    internal const string BengaliBangladeshLocale = "845";
    internal const string VietnameseLocale = "42A";
    internal const string GroupedTakaPrefix = "\"৳\"#,##0.00";
    internal const string GroupedTakaSuffix = "#,##0.00\" \"\"৳\"";
    internal const string UngroupedTakaPrefix = "\"৳\"0.00";
    internal const string UngroupedRupeePrefix = "\"₹\"0.00";
    internal const string UngroupedRupeeSuffix = "0.00\" \"\"₹\"";
    internal const string UngroupedWholeRupeePrefix = "\"₹\"0";
    internal const string UngroupedWholeRupeeSuffix = "0\" \"\"₹\"";
    internal const string JapaneseLocale = "411";
    internal const string KoreanLocale = "412";
    internal const string ItalianLocale = "410";
    internal const string GermanLocale = "407";
    internal const string AustrianGermanLocale = "C07";
    internal const string SwissGermanLocale = "807";
    internal const string DanishLocale = "406";
    internal const string NorwegianBokmalLocale = "414";
    internal const string IndonesianLocale = "421";
    internal const string ArgentineSpanishLocale = "2C0A";
    internal const string ChileanSpanishLocale = "340A";

    internal static (string Symbol, string Name, CurrencySignLayout Layout)? CurrencySignProfile(string? locale, StyleScope scope)
    {
        var regional = RegionalCurrencySignProfile(locale);
        return scope switch
        {
            StyleScope.ContentAutomatic => regional,
            StyleScope.Named when regional is { Layout: CurrencySignLayout.TrailingMinusWithSpacedPrefix } => regional,
            StyleScope.Named when locale is SpanishLocale or "408" or "40B" or "41A" or "41B"
                or "424" or "425" or "427" or "80C" or "816" or "1007"
                => ("€", "regional euro", CurrencySignLayout.LeadingMinusWithSpacedSuffix),
            StyleScope.Named when locale == ItalianLocale
                => ("€", "regional euro", CurrencySignLayout.LeadingMinusWithSpacedPrefix),
            StyleScope.Named when locale is "426" or "813"
                => ("€", "regional euro", CurrencySignLayout.MinusAfterSpacedPrefix),
            _ => null
        };
    }

    internal static bool AllowsUnpaintedCurrencySign(StyleScope scope, CurrencySignLayout? layout) =>
        layout == CurrencySignLayout.TrailingMinusWithSpacedPrefix || scope == StyleScope.ContentAutomatic && layout is not null;

    private static (string Symbol, string Name, CurrencySignLayout Layout)? RegionalCurrencySignProfile(string? locale) => locale switch
    {
        CanadianEnglishLocale => ("$", "English Canadian dollar", CurrencySignLayout.LeadingMinus),
        "1409" => ("$", "New Zealand dollar", CurrencySignLayout.LeadingMinus),
        "3C09" => ("HK$", "Hong Kong dollar", CurrencySignLayout.LeadingMinus),
        "2009" => ("J$", "Jamaican dollar", CurrencySignLayout.LeadingMinus),
        "2C09" => ("TT$", "Trinidad and Tobago dollar", CurrencySignLayout.LeadingMinus),
        "3409" => ("Php", "Philippine peso", CurrencySignLayout.LeadingMinus),
        "2809" => ("BZ$", "Belize dollar", CurrencySignLayout.LeadingMinus),
        "480A" => ("L", "Honduran lempira", CurrencySignLayout.LeadingMinus),
        "1004" => ("S$", "Singapore dollar", CurrencySignLayout.LeadingMinus),
        "400A" => ("Bs", "Bolivian boliviano", CurrencySignLayout.LeadingMinusWithSpacedPrefix),
        "140A" => ("₡", "Costa Rican colón", CurrencySignLayout.LeadingMinusWithSpacedPrefix),
        "422" => ("грн.", "Ukrainian hryvnia", CurrencySignLayout.LeadingMinusWithSpacedSuffix),
        "3801" => ("د.إ\u200f", "United Arab Emirates dirham", CurrencySignLayout.TrailingMinusWithSpacedPrefix),
        "C01" => ("ج.م.\u200f", "Egyptian pound", CurrencySignLayout.TrailingMinusWithSpacedPrefix),
        "1801" => ("د.م.\u200f", "Moroccan dirham", CurrencySignLayout.TrailingMinusWithSpacedPrefix),
        "280A" => ("S/", "Peruvian sol", CurrencySignLayout.MinusAfterPrefix),
        "240A" => ("$", "Colombian peso", CurrencySignLayout.Parentheses),
        "380A" => ("$", "Uruguayan peso", CurrencySignLayout.Parentheses),
        "3C0A" => ("₲", "Paraguayan guaraní", CurrencySignLayout.Parentheses),
        "100A" => ("Q", "Guatemalan quetzal", CurrencySignLayout.Parentheses),
        _ => null
    };
    internal const string TurkishLocale = "41F";
    internal const string RussianLocale = "419";
    internal const string CzechLocale = "405";
    internal const string SouthAfricanEnglishLocale = "1C09";
    internal const string MainlandChineseLocale = "804";
    internal const string MalayLocale = "43E";
    private const string MyanmarLocale = "455";
    private const string PersianLocale = "429";
    private const string SaudiArabicLocale = "401";
    private const string TaiwaneseLocale = "404";
    internal const string ThaiLocale = "41E";
    internal const string ThaiNumeralLocale = "D00041E";
    private const string ThaiBahtPicture = "[$฿-41E]";
    private const string UnsupportedEra = "An era field requires an explicit Japanese calendar in ja-JP or a Minguo calendar in zh-TW. The field is omitted.";
    internal const string UnsupportedDigitSystem = "This numeral transliteration has no qualified mapping; Western digits are used.";
    private const string NonzeroSection = "[<>0]";
    private static readonly (string Namespace, string Name)[] FractionAttributes =
        [(Number, "min-integer-digits"), (Number, "min-numerator-digits"), (Number, "min-denominator-digits"),
         (Number, "grouping"), (Number, "denominator-value"), (Number, "max-denominator-value")];
    private static readonly (string Namespace, string Name)[] ExtendedFractionAttributes =
        [.. FractionAttributes, (Loext, "max-numerator-digits"), (Loext, "zeros-numerator-digits")];
    private static readonly (string Namespace, string Name)[] ZeroDenominatorFractionAttributes =
        [.. ExtendedFractionAttributes, (Loext, "zeros-denominator-digits")];
    private static readonly (string Namespace, string Name)[] BlankIntegerFractionAttributes =
        [.. ExtendedFractionAttributes, (Loext, "max-blank-integer-digits")];
    private static readonly (string Namespace, string Name)[] NumberStyleAttributes =
        [(Style, "name"), (Number, "language"), (Number, "country"), (Number, "script"), (Number, "rfc-language-tag"),
         (Number, "automatic-order"), (Number, "truncate-on-overflow"), (Number, "format-source"),
         (Number, "transliteration-format"), (Number, "transliteration-language"), (Number, "transliteration-country"), (Number, "transliteration-style")];
    private static readonly (string Namespace, string Name)[] VolatileNumberStyleAttributes = [.. NumberStyleAttributes, (Style, "volatile")];

    private const string AngolanPortugueseTag = "pt-AO";

    private readonly record struct FormatLocale(string? FixedId, string? Name);

    internal static bool IsRegionalDecimalSignLocale(string? locale) =>
        locale is FrenchLocale or GermanLocale or SpanishLocale or ItalianLocale or NetherlandsDutchLocale;

    internal static string? IndicAccountingLocalePrefix(string? locale) => locale switch
    {
        HindiIndiaLocale => "[$-4000439]",
        BengaliIndiaLocale => "[$-5000445]",
        BengaliBangladeshLocale => "[$-5000845]",
        _ => null
    };

    internal static bool IsIndicAccountingNumericZero(string locale, string code) =>
        locale == BengaliBangladeshLocale ? code == GroupedTakaPrefix : code is UngroupedRupeePrefix or UngroupedWholeRupeePrefix;

    public async Task ReadAsync(XmlPart xml, StyleScope scope)
    {
        var kind = xml.Reader.LocalName switch
        {
            "number-style" => (NumberFormatKind?)NumberFormatKind.Number, "date-style" => NumberFormatKind.Date,
            "time-style" => NumberFormatKind.Time, "percentage-style" => NumberFormatKind.Percentage,
            "currency-style" => NumberFormatKind.Currency, "text-style" => NumberFormatKind.Text, _ => null
        };
        if (kind is null)
        {
            var fallbackName = xml.Reader.GetAttribute("name", Style);
            context.Unsupported("This number-style family has no preservation mapping.");
            await xml.SkipElementAsync().ConfigureAwait(false);
            if (!string.IsNullOrEmpty(fallbackName)) { formats.Add(new(scope, fallbackName), new("General", null), NumberFormatKind.Number, false, null, false); }
            return;
        }
        var name = xml.Reader.GetAttribute("name", Style);
        if (string.IsNullOrEmpty(name)) { context.Invalid("A number style requires a name."); }
        var initialWarnings = context.WarningsReported;
        var selection = ReadLocale(xml.Reader, kind is NumberFormatKind.Number or NumberFormatKind.Percentage);
        var locale = selection.FixedId;
        var thaiDate = kind == NumberFormatKind.Date && locale == ThaiLocale;
        var persianDate = kind == NumberFormatKind.Date && locale == PersianLocale;
        var arabic = IsArabicLocale(locale);
        var digits = ReadDigits(xml.Reader, locale, kind.Value);
        var truncateSource = xml.Reader.GetAttribute("truncate-on-overflow", Number);
        var taiwaneseElapsed = kind == NumberFormatKind.Time && locale == TaiwaneseLocale
            && truncateSource?.Trim(' ', '\t', '\r', '\n') is "false" or "0";
        var thaiTime = digits == DigitSystem.Thai && kind == NumberFormatKind.Time;
        var burmeseTime = digits == DigitSystem.Burmese && kind == NumberFormatKind.Time;
        var thaiNumeric = digits == DigitSystem.Thai && !thaiDate && !thaiTime;
        var namedThaiNumber = !chart && kind == NumberFormatKind.Number && scope == StyleScope.Named
            && locale == ThaiLocale && selection.Name is null;
        var thaiVolatilePartner = namedThaiNumber && thaiNumeric && xml.Reader.GetAttribute("volatile", Style) == "true";
        var indicCurrencySymbol = kind == NumberFormatKind.Currency && digits is DigitSystem.Devanagari or DigitSystem.Bengali
            ? IndicCurrencySymbol(locale) : null;
        var explicitIndicCurrencySymbol = false;
        var arabicHijriDate = kind == NumberFormatKind.Date && locale == SaudiArabicLocale && digits == DigitSystem.Western && !chart;
        if (Boolean(xml.Reader.GetAttribute("automatic-order", Number), false))
        {
            RejectTentativeNumeralPicture();
            context.Unsupported("Automatic locale-dependent format ordering is not implemented.");
        }
        var truncate = Boolean(truncateSource, true);
        var formatSource = xml.Reader.GetAttribute("format-source", Number);
        if (formatSource is not (null or "fixed"))
        {
            RejectTentativeNumeralPicture();
            context.Unsupported("Language-selected short/long date and time fields are not implemented.");
        }
        var englishSignLocale = locale is UsEnglishLocale or BritishEnglishLocale;
        var regionalSignLocale = IsRegionalDecimalSignLocale(locale);
        var regionalMixedFractionLocale = regionalSignLocale && locale != FrenchLocale;
        var regionalDecimalSignProfile = regionalSignLocale && scope == StyleScope.Named
            && kind is (NumberFormatKind.Number or NumberFormatKind.Percentage);
        var currencySignProfile = !chart && kind == NumberFormatKind.Currency
            ? CurrencySignProfile(locale, scope) : null;
        var namedGroupedEuro = scope == StyleScope.Named && currencySignProfile is { Symbol: "€" };
        var namedGroupedTrailingEuro = namedGroupedEuro
            && currencySignProfile?.Layout == CurrencySignLayout.LeadingMinusWithSpacedSuffix;
        var regionalCurrencySymbol = currencySignProfile?.Symbol ?? (kind == NumberFormatKind.Currency
            && (scope == StyleScope.Named || locale is (IndonesianLocale or ChileanSpanishLocale or TurkishLocale or RussianLocale
                or JapaneseLocale or MalayLocale or AustralianEnglishLocale or HebrewLocale or CzechLocale or SouthAfricanEnglishLocale
                or MainlandChineseLocale or PolishLocale or ArgentineSpanishLocale or CanadianFrenchLocale)
                && scope == StyleScope.ContentAutomatic)
            ? locale switch
            {
                BritishEnglishLocale => "£",
                AustralianEnglishLocale or CanadianEnglishLocale or CanadianFrenchLocale or MexicanSpanishLocale => "$",
                FrenchLocale or GermanLocale or AustrianGermanLocale or IrishEnglishLocale or NetherlandsDutchLocale => "€",
                JapaneseLocale => "￥",
                KoreanLocale => "￦",
                HebrewLocale => SpreadsheetNumberFormats.IsraeliShekelSymbol,
                VietnameseLocale => "₫",
                SwissGermanLocale => "CHF",
                DanishLocale => "kr.",
                IndonesianLocale => "Rp",
                ChileanSpanishLocale => "$",
                ArgentineSpanishLocale => "$",
                TurkishLocale => "₺",
                RussianLocale => "₽",
                CzechLocale => "Kč",
                SouthAfricanEnglishLocale when scope == StyleScope.ContentAutomatic => "R",
                MainlandChineseLocale when scope == StyleScope.ContentAutomatic => "￥",
                MalayLocale => "RM",
                BrazilianPortugueseLocale => "R$",
                SwedishLocale or NorwegianBokmalLocale => "kr",
                PolishLocale => "zł",
                _ => null
            }
            : null);
        var namedSwedishKrona = locale == SwedishLocale && regionalCurrencySymbol is not null;
        var namedSwissFranc = locale == SwissGermanLocale && regionalCurrencySymbol is not null;
        var namedDanishKrone = locale == DanishLocale && regionalCurrencySymbol is not null;
        var namedNorwegianKrone = locale == NorwegianBokmalLocale && regionalCurrencySymbol is not null;
        var namedCanadianDollar = scope == StyleScope.Named && locale == CanadianEnglishLocale && regionalCurrencySymbol is not null;
        var namedFrenchCanadianDollar = scope == StyleScope.Named && locale == CanadianFrenchLocale && regionalCurrencySymbol is not null;
        var automaticFrenchCanadianDollar = scope == StyleScope.ContentAutomatic && locale == CanadianFrenchLocale && regionalCurrencySymbol is not null;
        var namedTrailingCurrencyCents = scope == StyleScope.Named && locale is (AustrianGermanLocale or PolishLocale) && regionalCurrencySymbol is not null;
        var namedTrailingCurrencyZero = namedTrailingCurrencyCents || namedGroupedTrailingEuro
            || scope == StyleScope.Named && locale is (GermanLocale or FrenchLocale) && regionalCurrencySymbol is not null;
        var automaticPolishZloty = scope == StyleScope.ContentAutomatic && locale == PolishLocale && regionalCurrencySymbol is not null;
        var namedKoreanWon = locale == KoreanLocale && regionalCurrencySymbol is not null;
        var namedVietnameseDong = locale == VietnameseLocale && regionalCurrencySymbol is not null;
        var arabicFractionSignProfile = !chart && scope == StyleScope.Named && locale == SaudiArabicLocale
            && digits == DigitSystem.ArabicIndic && kind == NumberFormatKind.Number && selection.Name is null;
        var brazilianMixedSixteenth = !chart && scope == StyleScope.Named && locale == BrazilianPortugueseLocale
            && digits == DigitSystem.Western && kind == NumberFormatKind.Number && selection.Name is null;
        var indicAccountingLocale = IndicAccountingLocalePrefix(locale) is not null;
        var indicAccountingCurrency = !chart && scope == StyleScope.Named && indicAccountingLocale
            && kind == NumberFormatKind.Currency && digits is (DigitSystem.Bengali or DigitSystem.Devanagari) && selection.Name is null;
        var namedBengaliDecimal = !chart && scope == StyleScope.Named && locale == BengaliBangladeshLocale
            && digits == DigitSystem.Bengali && selection.Name is null && kind is (NumberFormatKind.Number or NumberFormatKind.Percentage);
        var bengaliVolatilePartner = namedBengaliDecimal && xml.Reader.GetAttribute("volatile", Style) == "true";
        var signProfile = bengaliVolatilePartner || indicAccountingCurrency || arabicFractionSignProfile || brazilianMixedSixteenth || thaiVolatilePartner || !chart && (englishSignLocale && kind is (NumberFormatKind.Number or NumberFormatKind.Percentage)
            || kind == NumberFormatKind.Currency && (locale == UsEnglishLocale || regionalCurrencySymbol is not null)
            || regionalSignLocale && kind == NumberFormatKind.Number || regionalDecimalSignProfile)
            && selection.Name is null && digits == DigitSystem.Western;
        var signedEnglishPercent = signProfile && englishSignLocale && kind == NumberFormatKind.Percentage && scope == StyleScope.Named;
        var textSectionsProfile = !chart && (englishSignLocale || locale == FrenchLocale && scope == StyleScope.Named)
            && kind == NumberFormatKind.Text
            && selection.Name is null && digits == DigitSystem.Western;
        string? volatileDiagnostic = null;
        if (signProfile && xml.Reader.GetAttribute("volatile", Style) == "true"
            && xml.FirstUnsupportedAttribute(VolatileNumberStyleAttributes) is null)
        {
            xml.Reader.MoveToAttribute("volatile", Style);
            volatileDiagnostic = xml.DescribeUnsupported("Unsupported XML attribute.");
            xml.Reader.MoveToElement();
        }
        var styleAttributes = volatileDiagnostic is null ? NumberStyleAttributes : VolatileNumberStyleAttributes;
        if (IsTentativeNumeralPicture() && xml.FirstUnsupportedAttribute(styleAttributes) is not null) { RejectTentativeNumeralPicture(); }
        xml.CheckAttributes(styleAttributes);
        var accountingWidthProfile = signProfile && englishSignLocale && kind == NumberFormatKind.Currency && scope == StyleScope.Named;
        var sterlingAccounting = !chart && scope == StyleScope.Named && locale == BritishEnglishLocale
            && selection.Name is null && digits == DigitSystem.Western;
        string? parenthesisWidthDiagnostic = null;
        string? signMask = null;
        var fractionDisplayLoss = false;
        string? nonnegativeStyle = null;
        var thresholdAtOne = false;
        string? positiveStyle = null;
        string? negativeStyle = null;
        string? zeroStyle = null;
        var decimalSignMask = false;
        var blueFractionPicture = false;
        var blankWholeFraction = false;
        (string First, string? Second)? pendingZeroDenominator = null;
        (string First, string? Second)? fixedNumeratorFallback = null;
        var zeroFilledWorksheetDenominator = false;
        var signMaps = 0;
        var signColors = 0;
        var sectionColor = NumberSectionColor.None;
        var palettePicture = signProfile && englishSignLocale && kind is (NumberFormatKind.Number or NumberFormatKind.Percentage);
        var usdSymbols = 0;
        var regionalCurrencySymbols = 0;
        var frenchCanadianForeignDollar = false;
        var koreanWonSymbol = '\0';
        var thaiBahtPrefix = false;
        var thaiDecimalIndex = -1;
        var thaiMixedFraction = false;
        var tokens = new List<(string Code, char Field)>();
        var characters = 0;
        var percent = false;
        var numericFields = 0;
        var textFields = 0;
        var textPrefix = "";
        var textSuffix = "";
        (int Index, int Decimals, int Exponent)? displayScale = null;
        (int Index, string Code)? scientificZero = null;
        (int Index, char Character)? fill = null;
        var omittedFields = false;
        var buddhistField = false;
        var buddhistYear = false;
        var gregorianYear = false;
        var thaiBuddhistFieldsOnly = true;
        bool? thaiEraLong = null;
        var persianField = false;
        var otherCalendarField = false;
        var hijriWeekdayField = false;
        var otherSaudiDateField = false;
        var usesMinguoEra = false;
        var japaneseGengouOnly = true;
        var explicitGregorianOnly = true;
        var japaneseGregorianOnly = true;
        var depth = xml.Reader.Depth;
        if (!xml.Reader.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                var endOfStyle = xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth;
                if (pendingZeroDenominator is { } pending
                    && (endOfStyle || xml.Reader.NodeType is XmlNodeType.Element or XmlNodeType.Text or XmlNodeType.CDATA))
                {
                    if (endOfStyle)
                    {
                        context.Unsupported("Excel omits the fraction when it rounds to zero, even with a zero-filled denominator.");
                        zeroFilledWorksheetDenominator = true;
                    }
                    else
                    {
                        context.Unsupported(pending.First);
                        if (pending.Second is { } second) { context.Unsupported(second); }
                    }
                    pendingZeroDenominator = null;
                }
                if (endOfStyle) { break; }
                if (xml.Reader.NodeType == XmlNodeType.Element && xml.Reader.NamespaceURI == Number)
                {
                    var element = xml.Reader.LocalName;
                    if (element is "text" or "currency-symbol")
                    {
                        if (element == "currency-symbol" && kind != NumberFormatKind.Currency) { Unsupported("A currency symbol outside a currency style has no preservation mapping."); }
                        FormatLocale currency = default;
                        string? reservedText = null;
                        if (element == "currency-symbol")
                        {
                            ExcludeExtendedPalette();
                            currency = ReadLocale(xml.Reader, false);
                            if (signProfile && locale == UsEnglishLocale && currency is { FixedId: UsEnglishLocale, Name: null }) { usdSymbols++; }
                            CheckFieldAttributes((Number, "language"), (Number, "country"), (Number, "script"), (Number, "rfc-language-tag"));
                        }
                        else if (parenthesisWidthDiagnostic is null && xml.Reader.GetAttribute("blank-width-char", Loext) is { } width
                            && (reservedText = ParenthesisReserveText(width)) is not null
                            && xml.FirstUnsupportedAttribute((Loext, "blank-width-char")) is null)
                        {
                            xml.Reader.MoveToAttribute("blank-width-char", Loext);
                            parenthesisWidthDiagnostic = xml.DescribeUnsupported("Unsupported XML attribute.");
                            xml.Reader.MoveToElement();
                        }
                        else { CheckFieldAttributes(); }
                        var text = await ReadTextAsync(xml).ConfigureAwait(false);
                        if (parenthesisWidthDiagnostic is not null && text != (reservedText ?? " ")) { ReportPendingSignProperties(); }
                        frenchCanadianForeignDollar |= namedFrenchCanadianDollar && currency.FixedId is not null
                            && currency.FixedId != locale && currency.Name is null && text == "$";
                        if (regionalCurrencySymbol is not null && currency.FixedId == locale && currency.Name is null
                            && (text == regionalCurrencySymbol || namedKoreanWon && text == SpreadsheetNumberFormats.LegacyKoreanWonSymbol))
                        {
                            regionalCurrencySymbols++;
                            if (namedKoreanWon) { koreanWonSymbol = text[0]; }
                        }
                        if (textSectionsProfile && element == "text")
                        {
                            if (textFields == 0) { textPrefix += text; }
                            else { textSuffix += text; }
                        }
                        if (element == "currency-symbol" && text.Length == 0) { Unsupported("A locale-selected implicit currency symbol has no preservation mapping."); }
                        thaiBahtPrefix |= thaiNumeric && kind == NumberFormatKind.Currency && tokens.Count == 0
                            && element == "currency-symbol" && currency is { FixedId: ThaiLocale, Name: null } && text == "฿";
                        explicitIndicCurrencySymbol |= element == "currency-symbol" && text == indicCurrencySymbol
                            && currency.FixedId == locale && currency.Name is null;
                        var start = 0;
                        for (var index = 0; index < text.Length; index++)
                        {
                            if (kind != NumberFormatKind.Percentage || text[index] != '%' || percent) { continue; }
                            Literal(text[start..index]); Add("%", '\0'); percent = true; start = index + 1;
                        }
                        Literal(text[start..]);
                    }
                    else if (element == "fill-character")
                    {
                        ExcludeExtendedPalette();
                        CheckFieldAttributes();
                        var text = await ReadTextAsync(xml).ConfigureAwait(false);
                        if (chart || fill is not null || text.Length != 1 || char.GetUnicodeCategory(text[0]) is
                            UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.LineSeparator
                            or UnicodeCategory.ParagraphSeparator or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
                        {
                            Unsupported("A number-format fill requires one spacing character in a worksheet picture. This fill is omitted.");
                            omittedFields = true;
                            continue;
                        }
                        fill = (tokens.Count, text[0]);
                        tokens.Add(("", '\0'));
                    }
                    else if (element is "number" or "scientific-number" or "fraction")
                    {
                        if (element != "number" && IsGujaratiDecimal()) { RejectTentativeNumeralPicture(); }
                        if (kind is NumberFormatKind.Date or NumberFormatKind.Time or NumberFormatKind.Text
                            || element == "fraction" && kind != NumberFormatKind.Number) { Unsupported("A numeric field in this style family has no preservation mapping."); }
                        if (++numericFields > 1)
                        {
                            Unsupported("Multiple numeric fields in one format are not implemented; only the first is retained.");
                            await xml.SkipElementAsync().ConfigureAwait(false);
                            continue;
                        }
                        if (element == "fraction")
                        {
                            blueFractionPicture = palettePicture && locale == UsEnglishLocale && kind == NumberFormatKind.Number
                                && IsBlueFractionField(xml);
                            if (!blueFractionPicture || sectionColor is not (NumberSectionColor.None or NumberSectionColor.Red or NumberSectionColor.Blue))
                            { ExcludeExtendedPalette(); }
                            var worksheetUsNumber = signProfile && locale == UsEnglishLocale && kind == NumberFormatKind.Number;
                            var standalone = worksheetUsNumber && tokens.Count == 0 && !omittedFields
                                && volatileDiagnostic is null && signMaps == 0 && signColors == 0 && context.WarningsReported == initialWarnings;
                            var saudiRedFraction = arabicFractionSignProfile && sectionColor == NumberSectionColor.Red
                                && tokens.Count == 1 && tokens[0].Code == "\"(\"";
                            var fixedNumeratorSign = worksheetUsNumber && scope == StyleScope.Named
                                && !omittedFields && context.WarningsReported == initialWarnings && signMaps == 0
                                && (volatileDiagnostic is not null && tokens.Count == 0 && signColors == 0
                                    || volatileDiagnostic is null && tokens.Count == 1 && tokens[0].Code == "\"(\""
                                        && signColors == 1 && sectionColor == NumberSectionColor.Red);
                            var fraction = ReadFraction(xml, worksheetUsNumber, standalone, saudiRedFraction, fixedNumeratorSign,
                                out blankWholeFraction, out pendingZeroDenominator, out var fractionGrouping, out var numeratorFallback);
                            fixedNumeratorFallback ??= numeratorFallback;
                            var signFraction = numeratorFallback is null ? fraction : SpreadsheetNumberFormats.ZeroFilledFixedSixteenthSignMask;
                            var namedFractionOnly = locale == FrenchLocale
                                || locale == BritishEnglishLocale && fraction == SpreadsheetNumberFormats.UngroupedQuarterSignMask
                                || SpreadsheetNumberFormats.IsNamedRegionalGroupedOptionalFraction(locale, fraction)
                                || SpreadsheetNumberFormats.IsNamedRegionalGroupedFixedFraction(locale, fraction)
                                || (locale, fraction) is (GermanLocale, "#,##0 ???/???" or "#,##0 00/??" or "#,##0 000/???");
                            fractionDisplayLoss = signProfile && (locale != ItalianLocale || !fractionGrouping || fraction != "??/??")
                                && (!namedFractionOnly || scope == StyleScope.Named)
                                && SpreadsheetNumberFormats.FractionSignDisplayLoss(
                                    arabicFractionSignProfile ? SpreadsheetNumberFormats.SaudiArabicIndicFractionLocale : locale, signFraction) is not null;
                            if (brazilianMixedSixteenth && !fractionDisplayLoss) { ReportPendingSignProperties(); }
                            if (brazilianMixedSixteenth ? fractionDisplayLoss : signProfile && kind == NumberFormatKind.Number
                                && (blankWholeFraction || fraction is ("# ??/??" or "# ?/16")
                                    || locale is (SpanishLocale or NetherlandsDutchLocale) && fraction == "# ???/???"
                                    || !regionalMixedFractionLocale && fraction is ("??/??" or "# ???/???" or "???/???" or "# ?/8" or "# ??/32"
                                        or "# 00/??" or "00/??" or "# 000/???" or "000/???")
                                    || locale == UsEnglishLocale && scope == StyleScope.Named
                                        && fraction == SpreadsheetNumberFormats.FixedThirtySecondSignMask
                                    || fractionDisplayLoss
                                    || saudiRedFraction && fraction == SpreadsheetNumberFormats.SaudiArabicSingleDigitNegativeMask
                                    || IsGroupedSignFraction(fraction)
                                    || englishSignLocale && fraction is ("#,##0 00/??" or "#,##0 000/???" or "#,##0 ?/8" or "#,##0 ???/100")))
                            { signMask = signFraction; }
                            thaiMixedFraction = thaiNumeric && fraction == "# ??/??" && tokens.Count == 0 && !fractionGrouping;
                            Add(fraction, '\0');
                            await EmptyAsync(xml).ConfigureAwait(false);
                            continue;
                        }
                        if (element != "number" || !xml.Reader.IsEmptyElement) { ExcludeExtendedPalette(); }
                        var decimals = Integer(xml.Reader.GetAttribute("decimal-places", Number), -1, 30);
                        var replacement = element == "number" ? xml.Reader.GetAttribute("decimal-replacement", Number) : null;
                        var defaultMinimum = decimals >= 0 && replacement is ("" or " ") ? 0 : decimals;
                        var minimumDecimals = Integer(xml.Reader.GetAttribute("min-decimal-places", Number), defaultMinimum, 30);
                        var minimumIntegers = Integer(xml.Reader.GetAttribute("min-integer-digits", Number), 1, 30);
                        var grouping = Boolean(xml.Reader.GetAttribute("grouping", Number), false);
                        if (element == "number")
                        {
                            var scaleSource = xml.Reader.GetAttribute("display-factor", Number);
                            if (scaleSource is not null) { ExcludeExtendedPalette(); }
                            var scaleExponent = DisplayScaleExponent(scaleSource,
                                scaleSource is not null && IsGujaratiDecimal() ? RejectTentativeNumeralPicture : null);
                            if (scaleExponent != 0) { displayScale = (tokens.Count, decimals, scaleExponent); }
                        }
                        string code;
                        if (decimals < 0)
                        {
                            if (replacement is not null) { Unsupported("A decimal replacement requires explicit decimal places. The default precision is retained."); }
                            if (grouping || minimumIntegers != 1 || minimumDecimals >= 0) { Unsupported("A default-decimal format combined with other digit constraints is not implemented."); }
                            code = "General";
                            if (kind is NumberFormatKind.Currency or NumberFormatKind.Percentage || element == "scientific-number")
                            {
                                Unsupported("Currency, percentage and scientific formats require explicit decimal places; two places are used in lossy mode.");
                                code = "0.00";
                            }
                        }
                        else
                        {
                            if (minimumDecimals > decimals) { context.Invalid("Minimum decimal places exceed the displayed decimal places."); }
                            code = Digits(minimumIntegers, grouping);
                            if (decimals != 0)
                            {
                                if (replacement == "" && minimumDecimals == 0)
                                { Unsupported("An empty decimal replacement leaves a decimal point in Excel on whole numbers. Optional decimal digits are retained."); }
                                else if (chart && element == "number" && kind is (NumberFormatKind.Number or NumberFormatKind.Percentage)
                                    && replacement is null && minimumDecimals == 0)
                                { Unsupported("An optional-decimal chart format leaves a decimal point in Excel on whole numbers. Optional decimal digits are retained."); }
                                else if (replacement is not (null or "" or " "))
                                { Unsupported("This decimal replacement has no native picture. Ordinary decimal digits are retained."); }
                                code += "." + new string('0', minimumDecimals) + new string(replacement == " " ? '?' : '#', decimals - minimumDecimals);
                            }
                        }
                        if (element == "scientific-number")
                        {
                            var exponent = Integer(xml.Reader.GetAttribute("min-exponent-digits", Number), 1, 30);
                            if (exponent == 0) { context.Invalid("A scientific exponent requires at least one digit."); }
                            var interval = Integer(xml.Reader.GetAttribute("exponent-interval", Number), 1, 30);
                            if (interval == 0) { context.Invalid("A scientific exponent interval must be positive."); }
                            var sign = Boolean(xml.Reader.GetAttribute("forced-exponent-sign", Number), true);
                            var suffix = (sign ? "E+" : "E-") + new string('0', exponent);
                            if (interval > 1 && grouping && minimumIntegers > interval)
                            {
                                Unsupported("Grouped mantissa padding wider than the exponent interval has no native picture. The existing mantissa width is retained.");
                            }
                            else if (interval > 1)
                            {
                                var decimalIndex = code.IndexOf('.');
                                var fraction = decimalIndex < 0 ? "" : code[decimalIndex..];
                                var prefix = EngineeringMantissa(interval, minimumIntegers, grouping);
                                code = prefix + fraction;
                                if (minimumIntegers < interval)
                                {
                                    // Excel fills every engineering slot for zero. Keep only the authored minimum.
                                    var zeroDigits = Math.Max(1, minimumIntegers);
                                    scientificZero = (tokens.Count, EngineeringMantissa(zeroDigits, zeroDigits, grouping) + fraction + suffix);
                                }
                            }
                            code += suffix;
                            CheckFieldAttributes((Number, "decimal-places"), (Number, "min-decimal-places"), (Number, "min-integer-digits"), (Number, "grouping"), (Number, "display-factor"), (Number, "min-exponent-digits"), (Number, "forced-exponent-sign"), (Number, "exponent-interval"));
                            await EmptyAsync(xml).ConfigureAwait(false);
                        }
                        else
                        {
                            CheckFieldAttributes((Number, "decimal-places"), (Number, "min-decimal-places"), (Number, "min-integer-digits"), (Number, "grouping"), (Number, "display-factor"), (Number, "decimal-replacement"));
                            var ordinary = code;
                            code = await ReadEmbeddedTextAsync(xml, code, decimals, minimumIntegers, grouping,
                                !xml.Reader.IsEmptyElement && IsGujaratiDecimal() ? RejectTentativeNumeralPicture : null).ConfigureAwait(false);
                            var fixedPrecision = decimals >= 0 && minimumDecimals == decimals && replacement is null;
                            var optionalPrecision = minimumDecimals > 0 && minimumDecimals < decimals && replacement is (null or "");
                            var groupedOptionalPrecision = regionalDecimalSignProfile && grouping && minimumIntegers == 1 && optionalPrecision;
                            if (thaiNumeric && minimumIntegers == 1 && minimumDecimals > 0
                                && (fixedPrecision || optionalPrecision) && displayScale is null && code == ordinary)
                            { thaiDecimalIndex = tokens.Count; }
                            if (signProfile && (englishSignLocale || regionalDecimalSignProfile || regionalCurrencySymbol is not null) && minimumIntegers > 0
                                && (fixedPrecision || groupedOptionalPrecision) && displayScale is null && code == ordinary)
                            {
                                signMask = code;
                                decimalSignMask = true;
                            }
                        }
                        Add(code, '\0');
                    }
                    else if (element is "year" or "era" or "month" or "day" or "day-of-week" or "hours" or "minutes" or "seconds" or "am-pm")
                    {
                        if (kind is not (NumberFormatKind.Date or NumberFormatKind.Time)) { Unsupported("Date/time fields in this style family have no preservation mapping."); }
                        var longStyle = xml.Reader.GetAttribute("style", Number) switch
                        {
                            null or "short" => false, "long" => true, _ => InvalidStyle()
                        };
                        var calendar = xml.Reader.GetAttribute("calendar", Number);
                        if (element == "era" && thaiDate && !chart && calendar == "buddhist"
                            && tokens.Count == 0 && thaiEraLong is null)
                        {
                            thaiEraLong = longStyle;
                            CheckFieldAttributes((Number, "style"), (Number, "calendar"));
                            await EmptyAsync(xml).ConfigureAwait(false);
                            continue;
                        }
                        var dateField = element is "year" or "month" or "day" or "day-of-week";
                        var japaneseEra = calendar == "gengou" && locale == JapaneseLocale && kind == NumberFormatKind.Date;
                        if (dateField || element == "era")
                        {
                            explicitGregorianOnly &= calendar == "gregorian";
                            if (digits == DigitSystem.Fullwidth)
                            {
                                japaneseGengouOnly &= japaneseEra;
                                japaneseGregorianOnly &= !japaneseEra;
                            }
                        }
                        var minguo = calendar == "ROC" && locale == TaiwaneseLocale && kind == NumberFormatKind.Date
                            && (dateField || element == "era");
                        var buddhist = calendar == "buddhist" && thaiDate && dateField;
                        var persian = calendar == "persian" && persianDate && dateField;
                        var hijriWeekday = arabicHijriDate && calendar == "hijri" && element == "day-of-week";
                        if (element == "era" && !japaneseEra && !minguo)
                        {
                            Unsupported(UnsupportedEra);
                            omittedFields = true;
                            await xml.SkipElementAsync().ConfigureAwait(false);
                            continue;
                        }
                        if (!japaneseEra && !minguo && !buddhist && !persian && !hijriWeekday && calendar is not (null or "gregorian"))
                        { Unsupported("This calendar has no native mapping in the chosen style; Gregorian fields are used."); }
                        usesMinguoEra |= minguo && element is "year" or "era";
                        if (arabicHijriDate)
                        {
                            hijriWeekdayField |= hijriWeekday;
                            otherSaudiDateField |= !hijriWeekday;
                        }
                        if (thaiDate)
                        {
                            if (dateField) { thaiBuddhistFieldsOnly &= buddhist; }
                            buddhistField |= buddhist;
                            buddhistYear |= element == "year" && buddhist;
                            gregorianYear |= element == "year" && !buddhist;
                        }
                        if (persianDate && dateField)
                        {
                            persianField |= persian;
                            otherCalendarField |= !persian;
                        }
                        var textual = Boolean(xml.Reader.GetAttribute("textual", Number), false);
                        var decimals = Integer(xml.Reader.GetAttribute("decimal-places", Number), 0, 7);
                        var code = element switch
                        {
                            "year" when japaneseEra || minguo => longStyle ? "ee" : "e",
                            "year" => longStyle ? "yyyy" : "yy", "era" => longStyle ? "ggg" : "g",
                            "month" => textual ? longStyle ? "mmmm" : "mmm" : longStyle ? "mm" : "m",
                            "day" => longStyle ? "dd" : "d", "day-of-week" => longStyle ? "dddd" : "ddd",
                            "hours" => longStyle ? "hh" : "h", "minutes" => longStyle ? "mm" : "m",
                            "seconds" => (longStyle ? "ss" : "s") + (decimals == 0 ? "" : "." + new string('0', decimals)), _ => "AM/PM"
                        };
                        var field = element switch { "hours" => 'h', "minutes" => 'm', "seconds" => 's', "month" => 'M', "year" or "era" => 'y', "day" or "day-of-week" => 'd', _ => 'a' };
                        Add(code, field);
                        if (element == "seconds") { CheckFieldAttributes((Number, "style"), (Number, "decimal-places")); }
                        else if (element == "month") { CheckFieldAttributes((Number, "style"), (Number, "textual"), (Number, "calendar")); }
                        else if (element is "year" or "era" or "day" or "day-of-week") { CheckFieldAttributes((Number, "style"), (Number, "calendar")); }
                        else if (element == "am-pm") { CheckFieldAttributes(); }
                        else { CheckFieldAttributes((Number, "style")); }
                        await EmptyAsync(xml).ConfigureAwait(false);
                    }
                    else if (element == "text-content" && kind == NumberFormatKind.Text)
                    {
                        textFields++;
                        CheckFieldAttributes(); Add("@", 't'); await EmptyAsync(xml).ConfigureAwait(false);
                    }
                    else
                    {
                        Unsupported("This number-format field has no preservation mapping.");
                        omittedFields = true;
                        await xml.SkipElementAsync().ConfigureAwait(false);
                    }
                }
                else if (xml.Reader.NodeType == XmlNodeType.Element)
                {
                    var mappedTextSections = textSectionsProfile
                        && (locale != FrenchLocale || textFields == 1 && textPrefix.Length != 0 && textSuffix.Length == 0);
                    var unqualifiedLeadingZero = UnqualifiedLeadingCurrencyZeroPicture();
                    if ((signProfile || mappedTextSections || NamedZeroDashPicture() || unqualifiedLeadingZero
                        || ThaiKilogramZeroPicture() || BengaliNumericZeroPicture()) && xml.Reader.IsEmptyElement && xml.Is(Style, "map")
                        && xml.Reader.GetAttribute("apply-style-name", Style) is { Length: > 0 } target
                        && xml.FirstUnsupportedAttribute((Style, "condition"), (Style, "apply-style-name")) is null)
                    {
                        var condition = xml.Reader.GetAttribute("condition", Style);
                        var hasExplicitSigns = mappedTextSections || englishSignLocale && kind == NumberFormatKind.Number
                            || EnglishPercentNumericZeroPicture() || NamedZeroDashPicture() || NamedIndicAccountingNumericZeroPicture() || NamedRegionalCurrencyNumericZeroPicture()
                            || ThaiKilogramZeroPicture() || BengaliNumericZeroPicture() || FrenchCanadianForeignDollarZeroPicture() || unqualifiedLeadingZero;
                        if (signProfile && !namedBengaliDecimal && !indicAccountingCurrency && condition == "value()>=0"
                            && (!brazilianMixedSixteenth || fractionDisplayLoss && sectionColor == NumberSectionColor.Red))
                        { nonnegativeStyle = target; }
                        else if (condition == "value()>=1" && scope == StyleScope.Named && signProfile && locale == UsEnglishLocale
                            && kind == NumberFormatKind.Number && signMask == SpreadsheetNumberFormats.ThresholdFractionMask
                            && volatileDiagnostic is null && signMaps == 0 && signColors == 1 && sectionColor == NumberSectionColor.Red
                            && !omittedFields && context.WarningsReported == initialWarnings
                            && tokens.Count == 3 && tokens[0].Code == "\"(\"" && tokens[1].Code == signMask && tokens[2].Code == "\")\"")
                        {
                            nonnegativeStyle = target;
                            thresholdAtOne = true;
                        }
                        else if (hasExplicitSigns && condition == "value()>0") { positiveStyle = target; }
                        else if (hasExplicitSigns && condition == "value()<0") { negativeStyle = target; }
                        else if (mappedTextSections && condition == "value()=0") { zeroStyle = target; }
                        else { condition = null; }
                        if (condition is not null)
                        {
                            signMaps++;
                            continue;
                        }
                    }
                    if (signProfile && xml.Reader.IsEmptyElement && xml.Is(Style, "text-properties")
                        && xml.FirstUnsupportedAttribute((Fo, "color")) is null)
                    {
                        var declared = NumberSectionColors.Read(xml.Reader.GetAttribute("color", Fo).AsSpan());
                        if (declared != NumberSectionColor.None && (declared == NumberSectionColor.Red || palettePicture
                            && (!blueFractionPicture || declared == NumberSectionColor.Blue) && !omittedFields && context.WarningsReported == initialWarnings))
                        {
                            if (signColors != 0 && (declared != NumberSectionColor.Red || sectionColor != NumberSectionColor.Red))
                            {
                                ExcludeExtendedPalette();
                                Unsupported(SpreadsheetNumberFormats.UnsupportedFormatProperty);
                                continue;
                            }
                            sectionColor = declared;
                            signColors++;
                            continue;
                        }
                    }
                    Unsupported(SpreadsheetNumberFormats.UnsupportedFormatProperty);
                    omittedFields = true;
                    await xml.SkipElementAsync().ConfigureAwait(false);
                }
                else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text outside a number-format field."); }
            }
        }
        if (fill is { } repeat)
        {
            if ((numericFields == 0 && tokens.All(t => t.Field == '\0')) || tokens.Any(t => t.Code == "General"))
            {
                Unsupported("A number-format fill requires an explicit native field. This fill is omitted.");
                omittedFields = true;
            }
            else { tokens[repeat.Index] = ("*" + repeat.Character, '\0'); }
        }
        if (displayScale is { } scale)
        {
            // Excel drops scaling commas beyond this exponent for the picture's precision.
            var maximumExponent = 128 + scale.Decimals + (percent ? 2 : 0);
            if (scale.Decimals < 0 || scale.Exponent > maximumExponent)
            {
                Unsupported("The display factor needs explicit decimal places and a scale within the native picture limit. The unscaled format is retained.");
            }
            else
            {
                var token = tokens[scale.Index];
                tokens[scale.Index] = (token.Code + new string(',', scale.Exponent / 3), token.Field);
            }
        }
        if (kind == NumberFormatKind.Percentage && numericFields != 0 && !percent) { Unsupported("A percentage style must contain a percent symbol to preserve numeric scaling in XLSX."); }
        var elapsed = !truncate && kind == NumberFormatKind.Time
            ? tokens.Any(t => t.Field == 'h') ? 'h' : tokens.Any(t => t.Field == 'm') ? 'm' : 's' : '\0';
        if (elapsed != '\0' && tokens.Any(t => t.Field == 'a')) { Unsupported("Elapsed time combined with AM/PM has no preservation mapping."); }
        var thaiKilogramPartner = ReadThaiKilogramPartner();
        var hasDateField = kind == NumberFormatKind.Date && tokens.Any(t => t.Field is 'y' or 'M' or 'd');
        if (thaiDate && hasDateField)
        {
            // Thai Buddhist and Gregorian dates share month and day fields. An
            // extended XLSX locale selects a calendar for the entire picture.
            if (buddhistYear && gregorianYear)
            { Unsupported("The date style combines Buddhist and Gregorian years; Gregorian years are used in lossy mode."); }
            locale = (digits == DigitSystem.Thai, buddhistField && !gregorianYear) switch
            {
                (true, true) => "D07041E",
                (true, false) => "D01041E",
                (false, true) => "107041E",
                _ => "101041E"
            };
        }
        else if (locale == PersianLocale)
        {
            // The extended locale applies to the entire date picture.
            if (persianField && otherCalendarField)
            { Unsupported("The date style combines Persian and Gregorian fields; Gregorian dates are retained in lossy mode."); }
            locale = (digits == DigitSystem.Persian, persianField && !otherCalendarField) switch
            {
                (true, true) => "3160429",
                (true, false) => "3010429",
                (false, true) => "1160429",
                _ => locale
            };
        }
        else if (thaiNumeric)
        {
            var simpleDecimal = thaiDecimalIndex == 0 && (tokens.Count == 1 || tokens.Count == 2 && tokens[1].Code.StartsWith('"'));
            var plainInteger = !chart && tokens is [{ Code: "0" or "#,##0" }];
            var display = kind switch
            {
                NumberFormatKind.Number => plainInteger || simpleDecimal || thaiMixedFraction && tokens.Count == 1,
                NumberFormatKind.Percentage => thaiDecimalIndex == 0 && tokens.Count == 2 && tokens[1].Code == "%",
                NumberFormatKind.Currency => thaiBahtPrefix && thaiDecimalIndex == 1 && tokens.Count == 2,
                _ => false
            };
            if (display && !thaiVolatilePartner && numericFields == 1 && fill is null
                && !omittedFields && context.WarningsReported == initialWarnings)
            {
                locale = ThaiNumeralLocale;
                if (kind == NumberFormatKind.Currency) { tokens[0] = (ThaiBahtPicture, '\0'); }
            }
            // A volatile branch receives the native digit selector only when its sections bind.
            else if (thaiKilogramPartner.Mask is null) { Unsupported(UnsupportedDigitSystem); }
        }
        else if (digits == DigitSystem.Thai && !thaiTime) { Unsupported("Thai numerals in a style without date fields have no qualified mapping; Western digits are used."); }
        else if (IsBurmesePercentage())
        {
            if (numericFields == 1 && fill is null && !omittedFields && context.WarningsReported == initialWarnings
                && tokens is [{ Code: "0" or "0.0" or "0.00" or "#,##0.00" }, { Code: "%" }])
            { locale = "10000455"; }
            else { RejectTentativeNumeralPicture(); }
        }
        else if (digits == DigitSystem.Burmese && !burmeseTime) { locale = "10010455"; } // Burmese numerals, Gregorian calendar, Myanmar locale.
        else if (locale is not null && (digits == DigitSystem.ArabicIndic || hasDateField && (arabic || locale == HebrewLocale)))
        {
            // A Hijri weekday has the Gregorian name in this locale. The native calendar applies to the whole picture.
            var calendar = hijriWeekdayField && !otherSaudiDateField ? "06" : "01";
            var numeral = digits == DigitSystem.ArabicIndic ? '2' : '1';
            locale = $"{numeral}{calendar}{locale.PadLeft(4, '0')}";
        }
        var result = new StringBuilder();
        var nextFields = new char[tokens.Count];
        var next = '\0';
        for (var index = tokens.Count - 1; index >= 0; index--)
        {
            nextFields[index] = next;
            if (tokens[index].Field != '\0') { next = tokens[index].Field; }
        }
        var previous = '\0';
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Field == elapsed && elapsed != '\0')
            {
                var decimals = token.Code.IndexOf('.');
                var length = decimals < 0 ? token.Code.Length : decimals;
                result.Append('[').Append(token.Code.AsSpan(0, length)).Append(']').Append(token.Code.AsSpan(length));
            }
            else if (token.Field == 'm' && previous != 'h' && nextFields[index] != 's'
                || token.Field == 'M' && token.Code.Length <= 2 && (previous == 'h' || nextFields[index] == 's'))
            {
                Unsupported("A minute/month field has an ambiguous context in the XLSX format language.");
                result.Append(token.Code);
            }
            else { result.Append(token.Code); }
            if (token.Field != '\0') { previous = token.Field; }
        }
        var mainCode = result.ToString();
        var bengaliPartner = ReadBengaliGroupedPartner();
        var bengaliMappedZero = BengaliNumericZeroPicture() && signMaps == 2 && positiveStyle is not null && negativeStyle is not null
            && signColors == 0 && volatileDiagnostic is null && !omittedFields && context.WarningsReported == initialWarnings;
        var indicAccountingPartner = ReadIndicAccountingPartner();
        var indicAccountingMappedZero = NamedIndicAccountingNumericZeroPicture() && signMaps == 2 && positiveStyle is not null && negativeStyle is not null;
        if (thaiEraLong is { } longEra)
        {
            const string date = "\" \"yyyy\"-\"mm\"-\"dd";
            const string timestamp = date + "\" \"hh\":\"mm\":\"ss";
            var qualified = mainCode == timestamp && (longEra || digits == DigitSystem.Thai)
                || mainCode == date && longEra && digits == DigitSystem.Thai;
            if (qualified && thaiBuddhistFieldsOnly && fill is null && !omittedFields && context.WarningsReported == initialWarnings)
            {
                // Excel suppresses the Buddhist era field. The era name is fixed over the supported dates.
                var era = longEra ? "\"พุทธศักราช\"" : "\"พ.ศ.\"";
                mainCode = era + mainCode.Replace("\" \"", @"\ ", StringComparison.Ordinal)
                    .Replace("\"-\"", @"\-", StringComparison.Ordinal).Replace("\":\"", @"\:", StringComparison.Ordinal);
            }
            else { Unsupported(UnsupportedEra); }
        }
        if (thaiTime || burmeseTime)
        {
            const string clockMinutes = """hh":"mm""";
            const string elapsedMinutes = """[hh]":"mm""";
            const string seconds = "\":\"ss";
            const string clock = clockMinutes + seconds;
            const string milliseconds = clock + ".000";
            const string elapsedHours = elapsedMinutes + seconds;
            const string leadingPeriod = "AM/PM\" \"";
            const string trailingPeriod = "\" \"AM/PM";
            var meridiem = truncate && (thaiTime && mainCode is (leadingPeriod + clock or clock + trailingPeriod
                or leadingPeriod + milliseconds or milliseconds + trailingPeriod)
                || burmeseTime && mainCode is (clockMinutes + trailingPeriod or clock + trailingPeriod or milliseconds + trailingPeriod));
            var hundredths = truncate
                && mainCode == clock + ".00" + trailingPeriod;
            if ((mainCode is (clock or milliseconds or elapsedHours or elapsedHours + ".000")
                || meridiem || hundredths || thaiTime && mainCode is ("[mm]\":\"ss" or "[mm]\":\"ss.000" or "[ss].000")
                || burmeseTime && mainCode is (clockMinutes or elapsedMinutes))
                && fill is null && !omittedFields && context.WarningsReported == initialWarnings)
            {
                if (hundredths)
                {
                    mainCode = @"hh:mm:ss.00\ AM/PM";
                    context.Unsupported(thaiTime
                        ? "Excel and Calc can round hundredth-second displays differently in this Thai clock picture."
                        : "Excel and Calc can round hundredth-second displays differently in this Burmese clock picture.");
                }
                else
                {
                    mainCode = mainCode.Replace("\":\"", @"\:", StringComparison.Ordinal);
                    if (meridiem) { mainCode = mainCode.Replace("\" \"", @"\ ", StringComparison.Ordinal); }
                }
                locale = thaiTime ? ThaiNumeralLocale : "10000455";
            }
            else { Unsupported(UnsupportedDigitSystem); }
        }
        else if (digits is (DigitSystem.Devanagari or DigitSystem.Bengali or DigitSystem.Gujarati) && indicAccountingPartner is null && !indicAccountingMappedZero && bengaliPartner is null && !bengaliMappedZero)
        {
            var literalCurrency = $"\"{indicCurrencySymbol}\"";
            var qualifiedCurrency = explicitIndicCurrencySymbol
                && (mainCode == literalCurrency + "0.00"
                    || mainCode == literalCurrency + "\" \"0.00"
                    || mainCode == "0.00\" \"" + literalCurrency);
            var groupedTaka = explicitIndicCurrencySymbol && locale == BengaliBangladeshLocale && digits == DigitSystem.Bengali && fill is null
                ? mainCode switch
                {
                    GroupedTakaPrefix => @"\৳#,##0.00",
                    GroupedTakaSuffix => "#,##0.00\" ৳\"",
                    _ => null
                }
                : null;
            var millisecondClock = (kind, mainCode) is (NumberFormatKind.Time, """hh":"mm":"ss.000""") && fill is null;
            var indicElapsedClock = !chart && (kind, locale, mainCode) is
                ((NumberFormatKind.Time, "439" or BengaliBangladeshLocale or "447", """[hh]":"mm":"ss""")
                or (NumberFormatKind.Time, "439" or BengaliIndiaLocale, """[hh]":"mm":"ss.000""")
                or (NumberFormatKind.Time, BengaliBangladeshLocale, """[mm]":"ss.000"""));
            const string minuteClock = """hh":"mm""";
            const string leadingPeriod = "AM/PM\" \"";
            const string trailingPeriod = "\" \"AM/PM";
            var indicMeridiemClock = !chart && truncate && fill is null && (kind, digits, locale, mainCode) is
                ((NumberFormatKind.Time, DigitSystem.Devanagari, "439", minuteClock + trailingPeriod or leadingPeriod + minuteClock)
                or (NumberFormatKind.Time, DigitSystem.Bengali, BengaliBangladeshLocale, minuteClock + trailingPeriod));
            const string indicLongMonth = @"d\ mmmm\ yyyy";
            const string indicShortMonth = @"d\ mmm\ yyyy";
            var gregorianDate = kind == NumberFormatKind.Date && explicitGregorianOnly && fill is null
                ? (mainCode, locale) switch
                {
                    ("""yyyy"-"mm"-"dd""", _) => @"yyyy\-mm\-dd",
                    ("""dd"/"mm"/"yyyy""", "439" or "445") => @"dd\/mm\/yyyy",
                    ("""d"/"m"/"yyyy""", "447" or BengaliBangladeshLocale) => @"d\/m\/yyyy",
                    ("""d" "mmmm" "yyyy""", "439" or "447") when !chart => indicLongMonth,
                    ("""d" "mmm" "yyyy""", "447") when !chart && scope == StyleScope.Named => indicShortMonth,
                    _ => null
                }
                : null;
            var decimalPicture = (kind, mainCode) is (NumberFormatKind.Number, "0.00") or (NumberFormatKind.Percentage, "0.00%")
                || locale == BengaliBangladeshLocale && digits == DigitSystem.Bengali
                && (kind, mainCode) is (NumberFormatKind.Number, "#,##0.00") or (NumberFormatKind.Percentage, "#,##0.00%");
            var qualified = gregorianDate is not null || millisecondClock || indicElapsedClock || indicMeridiemClock || groupedTaka is not null || decimalPicture
                || digits != DigitSystem.Gujarati && ((kind, mainCode) is (NumberFormatKind.Time, """hh":"mm":"ss""") || qualifiedCurrency);
            if (qualified && !omittedFields && context.WarningsReported == initialWarnings)
            {
                if (groupedTaka is not null) { mainCode = groupedTaka; }
                else if (qualifiedCurrency)
                {
                    mainCode = mainCode.Replace(literalCurrency, $"[${indicCurrencySymbol}-{locale}]", StringComparison.Ordinal)
                        .Replace("\" \"", "\\ ", StringComparison.Ordinal);
                }
                locale = (digits switch
                {
                    DigitSystem.Devanagari => "4000",
                    DigitSystem.Bengali => "5000",
                    _ => "7000"
                }) + locale;
                if (gregorianDate is not null)
                {
                    mainCode = gregorianDate;
                    if (gregorianDate is indicLongMonth or indicShortMonth)
                    {
                        var language = digits == DigitSystem.Devanagari ? "Hindi" : "Gujarati";
                        context.Unsupported($"Excel can spell Gregorian month names differently in this {language} date picture.");
                    }
                }
                else if (indicMeridiemClock)
                {
                    mainCode = mainCode.Replace("\":\"", ":", StringComparison.Ordinal)
                        .Replace("\" \"", @"\ ", StringComparison.Ordinal);
                    context.Unsupported("Excel and Calc use different AM/PM labels in this localized clock picture.");
                }
                else if (indicElapsedClock) { mainCode = mainCode.Replace("\":\"", ":", StringComparison.Ordinal); }
                else if (kind == NumberFormatKind.Time) { mainCode = millisecondClock ? @"hh\:mm\:ss.000" : "hh:mm:ss"; }
            }
            else { Unsupported(UnsupportedDigitSystem); }
        }
        if (digits == DigitSystem.Fullwidth)
        {
            var japaneseWeekdayPicture = !chart && locale == JapaneseLocale && kind == NumberFormatKind.Date && mainCode is
                ("yyyy\"年\"m\"月\"d\"日（\"ddd\"）\"" or "yyyy\"年\"mm\"月\"dd\"日（\"dddd\"）\""
                    or "yyyy\"-\"mm\"-\"dd\" \"ddd" or "ggge\"年\"mm\"月\"dd\"日（\"ddd\"）\"" or "ggge\"年\"mm\"月\"dd\"日（\"dddd\"）\"");
            const string paddedEastAsianDate = "yyyy\"年\"mm\"月\"dd\"日\"";
            const string unpaddedEastAsianDate = "yyyy\"年\"m\"月\"d\"日\"";
            const string taiwaneseElapsedClock = """[hh]":"mm":"ss""";
            var fullwidthLocale = (locale, kind, mainCode) switch
            {
                (JapaneseLocale, NumberFormatKind.Time, "hh\":\"mm\":\"ss" or "hh\":\"mm\":\"ss.000") => "1D000411",
                (JapaneseLocale, NumberFormatKind.Date, "yyyy\"-\"mm\"-\"dd" or paddedEastAsianDate or unpaddedEastAsianDate)
                    when japaneseGregorianOnly => "1D000411",
                (JapaneseLocale, NumberFormatKind.Date, "ggge\"/\"mm\"/\"dd" or "ggge\"年\"mm\"月\"dd\"日\"")
                    when japaneseGengouOnly => "1D030411",
                (JapaneseLocale, NumberFormatKind.Date, _) when japaneseWeekdayPicture && japaneseGregorianOnly => "1D000411",
                (JapaneseLocale, NumberFormatKind.Date, _) when japaneseWeekdayPicture && japaneseGengouOnly => "1D030411",
                (TaiwaneseLocale, NumberFormatKind.Date, "yyyy\"-\"mm\"-\"dd") when explicitGregorianOnly => "23000404",
                (TaiwaneseLocale, NumberFormatKind.Date, paddedEastAsianDate or unpaddedEastAsianDate
                    or "yyyy\"年\"mm\"月\"d\"日\"" or "yyyy\"年\"m\"月\"dd\"日\"")
                    when !chart && explicitGregorianOnly && fill is null => "23000404",
                (TaiwaneseLocale, NumberFormatKind.Time, taiwaneseElapsedClock) when fill is null => "23000404",
                (TaiwaneseLocale, NumberFormatKind.Time, "hh\":\"mm\":\"ss" or "hh\":\"mm\":\"ss.000"
                    or "AM/PM\" \"hh\":\"mm\":\"ss" or "AM/PM\" \"hh\":\"mm\":\"ss.000") => "23000404",
                _ => null
            };
            if (fullwidthLocale is not null && !omittedFields && context.WarningsReported == initialWarnings)
            {
                if ((locale, kind, mainCode) is (TaiwaneseLocale, NumberFormatKind.Date, "yyyy\"-\"mm\"-\"dd"))
                {
                    mainCode = @"yyyy\-mm\-dd";
                }
                else if (locale == TaiwaneseLocale && kind == NumberFormatKind.Time)
                {
                    if (mainCode == taiwaneseElapsedClock)
                    { context.Unsupported("Excel can display elapsed hours with Chinese numeral-unit characters in this Taiwanese fullwidth time picture."); }
                    mainCode = mainCode.Replace("\":\"", @"\:", StringComparison.Ordinal).Replace("\" \"", @"\ ", StringComparison.Ordinal);
                }
                else if ((locale, kind, mainCode) is (JapaneseLocale, NumberFormatKind.Time, "hh\":\"mm\":\"ss.000"))
                {
                    mainCode = @"hh\:mm\:ss.000";
                }
                else if (japaneseWeekdayPicture)
                {
                    mainCode = mainCode.Replace("\"年\"", @"\年", StringComparison.Ordinal)
                        .Replace("\"月\"", @"\月", StringComparison.Ordinal).Replace("\"）\"", @"\）", StringComparison.Ordinal)
                        .Replace("\"-\"", @"\-", StringComparison.Ordinal).Replace("\" \"", @"\ ", StringComparison.Ordinal);
                }
                else if (kind == NumberFormatKind.Date && mainCode.EndsWith("\"日\"", StringComparison.Ordinal))
                {
                    mainCode = mainCode.Replace("\"年\"", @"\年", StringComparison.Ordinal)
                        .Replace("\"月\"", @"\月", StringComparison.Ordinal).Replace("\"日\"", @"\日", StringComparison.Ordinal);
                }
                locale = fullwidthLocale;
            }
            else { Unsupported(UnsupportedDigitSystem); }
        }
        if (selection.Name == AngolanPortugueseTag && (omittedFields || context.WarningsReported != initialWarnings
            || !(kind == NumberFormatKind.Number && tokens is [{ Code: "0.00" }]
                || kind == NumberFormatKind.Percentage && tokens is [{ Code: "0.00" }, { Code: "%" }])))
        {
            selection = UnsupportedLocale();
            locale = selection.FixedId;
        }
        var standardPrefix = locale is not null && tokens.Count != 0 ? $"[$-{locale}]" : "";
        var extendedPrefix = selection.Name is not null && tokens.Count != 0 ? $"[$-{selection.Name}]" : null;
        var localeLength = Math.Max(standardPrefix.Length, extendedPrefix?.Length ?? 0);
        if (result.Length + localeLength > 255) { Limit(); }
        string? zeroCode = null;
        if (scientificZero is { } zero)
        {
            var zeroPicture = new StringBuilder();
            for (var index = 0; index < tokens.Count; index++)
            { zeroPicture.Append(index == zero.Index ? zero.Code : tokens[index].Code); }

            // The condition applies to both signs in Excel and Calc.
            if (NonzeroSection.Length + result.Length + 1 + zeroPicture.Length + 2 * localeLength > 255)
            {
                Unsupported("The engineering picture has no room for a separate zero section. Zero uses the full mantissa width.");
            }
            else { zeroCode = zeroPicture.ToString(); }
        }
        var signStyle = bengaliPartner ?? indicAccountingPartner ?? SignStyle();
        if (signStyle is null && (kind, locale, scope) is (NumberFormatKind.Currency, FrenchLocale, StyleScope.Named)
            && fill is null && !omittedFields && context.WarningsReported == initialWarnings
            && numericFields == 1 && signMaps == 1 && signColors == 1 && sectionColor == NumberSectionColor.Red
            && nonnegativeStyle is not null && formats.FindDefinition(new(true, nonnegativeStyle)) is
                { Kind: NumberFormatKind.Currency, Sign: { LocaleId: FrenchLocale, Mask: "0.00", Section: NumberSignSection.Positive,
                    VolatileDiagnostic: not null } })
        {
            // Let the known partner finish binding before reporting this incompatible owner.
            signStyle = new(signMask ?? "", FrenchLocale, nonnegativeStyle, sectionColor, context.Part, null, null)
                { RejectedPair = true };
        }
        if (signStyle is null)
        {
            if (fixedNumeratorFallback is { } attributes)
            {
                context.Unsupported(attributes.First);
                if (attributes.Second is { } second) { context.Unsupported(second); }
            }
            if (blankWholeFraction && fractionDisplayLoss && signMaps == 0 && signColors == 0
                && volatileDiagnostic is null && mainCode == signMask)
            { context.Unsupported(SpreadsheetNumberFormats.AlignedVariableFractionDisplayLoss); }
            ReportPendingSignProperties();
        }
        else { signStyle.FallbackFractionAttributes = fixedNumeratorFallback; }
        var outputKind = kind.Value;
        if (kind == NumberFormatKind.Date && !hasDateField) { outputKind = NumberFormatKind.Time; }
        if (elapsed != '\0') { outputKind = NumberFormatKind.ElapsedTime; }
        if (numericFields == 0 && tokens.All(t => t.Field == '\0'))
        {
            // An unbound zero map still has the numeric fallback of the rejected format.
            outputKind = omittedFields || signStyle?.Sections is { } sections
                && (sections.HasUnqualifiedZeroCurrency || NamedZeroDashPicture() || ThaiKilogramZeroPicture())
                ? NumberFormatKind.Number : NumberFormatKind.Literal;
        }
        var picture = mainCode.Length == 0 ? new NumberFormatPicture(omittedFields ? "General" : ";;;", null)
            : new NumberFormatPicture(FormatCode(standardPrefix), extendedPrefix is null ? null : FormatCode(extendedPrefix));
        formats.Add(new(scope, name), picture, outputKind, usesMinguoEra, signStyle, zeroFilledWorksheetDenominator);

        void ReportPendingSignProperties()
        {
            if (volatileDiagnostic is not null)
            {
                context.Unsupported(volatileDiagnostic);
                volatileDiagnostic = null;
            }
            if (parenthesisWidthDiagnostic is { } widthDiagnostic)
            {
                context.Unsupported(widthDiagnostic);
                parenthesisWidthDiagnostic = null;
            }
            omittedFields |= signMaps != 0 || signColors != 0;
            for (var index = 0; index < signMaps + signColors; index++) { context.Unsupported(SpreadsheetNumberFormats.UnsupportedFormatProperty); }
            signMaps = signColors = 0;
            sectionColor = NumberSectionColor.None;
        }

        void ExcludeExtendedPalette()
        {
            palettePicture = false;
            if (sectionColor is not (NumberSectionColor.None or NumberSectionColor.Red)) { ReportPendingSignProperties(); }
        }

        bool IsGujaratiDecimal() => digits == DigitSystem.Gujarati && kind is NumberFormatKind.Number or NumberFormatKind.Percentage;

        bool IsBurmesePercentage() => digits == DigitSystem.Burmese && kind == NumberFormatKind.Percentage;

        bool IsTentativeNumeralPicture() => IsGujaratiDecimal() || IsBurmesePercentage()
            || kind == NumberFormatKind.Date && digits is DigitSystem.Devanagari or DigitSystem.Bengali or DigitSystem.Gujarati
            || taiwaneseElapsed && digits == DigitSystem.Fullwidth;

        void RejectTentativeNumeralPicture()
        {
            if (!IsTentativeNumeralPicture()) { return; }
            digits = DigitSystem.Western;
            context.Unsupported(UnsupportedDigitSystem);
        }

        void Unsupported(string message)
        {
            ReportPendingSignProperties();
            // Preserve the leading numeral diagnostic when a tentative picture encounters an incompatible field.
            if (message != UnsupportedDigitSystem) { RejectTentativeNumeralPicture(); }
            context.Unsupported(message);
        }

        void CheckFieldAttributes(params ReadOnlySpan<(string Namespace, string Name)> allowed)
        {
            if ((volatileDiagnostic is not null || signMaps != 0 || signColors != 0 || IsTentativeNumeralPicture())
                && xml.FirstUnsupportedAttribute(allowed) is not null)
            {
                ReportPendingSignProperties();
                RejectTentativeNumeralPicture();
            }
            xml.CheckAttributes(allowed);
        }

        bool IsGroupedSignFraction(string mask) => englishSignLocale && mask is ("#,##0 ??/??" or "#,##0 ???/???");

        string? ParenthesisReserveText(string width)
        {
            var cents = signMask is "0.00" or "#,##0.00";
            if (accountingWidthProfile && volatileDiagnostic is not null && width == ")" && cents && tokens.Count == 2) { return " "; }
            if (sterlingAccounting && kind == NumberFormatKind.Number && width == ")1"
                && volatileDiagnostic is null && tokens.Count == 0) { return "– "; }
            if (!namedCanadianDollar || !signProfile || regionalCurrencySymbols != 1 || fill is not null
                || signMaps != 0 || tokens.Count == 0 || tokens[0].Code != "\"$\"")
            { return null; }
            // Calc pairs a reserve glyph with its offset when the blank follows literal text in the same field.
            if (width == ")1" && tokens.Count == 1 && volatileDiagnostic is null) { return "– "; }
            return width == ")" && cents && tokens.Count == 2 ? " " : null;
        }

        string? ThaiKilogramMask(int index, string finalToken)
        {
            if (fill is not null || numericFields != 1 || thaiDecimalIndex != index || tokens.Count != index + 2
                || tokens[index + 1].Code != finalToken)
            { return null; }
            return tokens[index].Code is "0.00" or "#,##0.00" ? tokens[index].Code : null;
        }

        bool ThaiKilogramZeroPicture() => namedThaiNumber && fill is null
            && (digits == DigitSystem.Thai && ThaiKilogramMask(0, SpreadsheetNumberFormats.ThaiKilogramUnit) is not null
                || digits == DigitSystem.Western && tokens.Count == 1 && tokens[0].Code == SpreadsheetNumberFormats.ThaiKilogramDash);

        (string? Mask, NumberSignSection Section) ReadThaiKilogramPartner()
        {
            if (!thaiVolatilePartner || volatileDiagnostic is null || omittedFields || signMaps != 0
                || context.WarningsReported != initialWarnings)
            { return default; }
            if (signColors == 0 && ThaiKilogramMask(0, SpreadsheetNumberFormats.ThaiKilogramUnit) is { } positive)
            { return (positive, NumberSignSection.Positive); }
            if (signColors == 1 && sectionColor == NumberSectionColor.Red
                && ThaiKilogramMask(1, SpreadsheetNumberFormats.ThaiKilogramNegativeUnit) is { } negative && tokens[0].Code == "\"(\"")
            { return (negative, NumberSignSection.Negative); }
            return default;
        }

        bool EnglishPercentNumericZeroPicture() => signedEnglishPercent && fill is null && numericFields == 1
            && signMask == "0.00" && tokens.Count == 2 && tokens[0].Code == signMask && tokens[1].Code == "%";

        bool FrenchCanadianForeignDollarZeroPicture() => !chart && frenchCanadianForeignDollar
            && digits == DigitSystem.Western && selection.Name is null && fill is null && regionalCurrencySymbols == 0
            && tokens.Count == 2 && tokens[0].Code == "\"– \"" && tokens[1].Code == "\"$\"";

        bool UnqualifiedLeadingCurrencyZeroPicture() => !chart && scope == StyleScope.Named && locale is (SwissGermanLocale or DanishLocale or NorwegianBokmalLocale)
            && digits == DigitSystem.Western && selection.Name is null && fill is null && regionalCurrencySymbols == 0
            && (kind == NumberFormatKind.Number && tokens.Count == 1
                && tokens[0].Code == (locale switch
                {
                    SwissGermanLocale => "\"CHF –\"",
                    DanishLocale => "\"kr. –\"",
                    _ => "\"kr –\""
                })
                || kind == NumberFormatKind.Currency && tokens.Count == 2 && tokens[1].Code == "\" –\"");

        bool NamedZeroDashPicture() => !chart && scope == StyleScope.Named && selection.Name is null && fill is null
            && ((locale is FrenchLocale or CanadianFrenchLocale or JapaneseLocale || indicAccountingLocale && digits == DigitSystem.Western)
                && kind == NumberFormatKind.Number && tokens.Count == 1
                && (tokens[0].Code == "\"–\"" || locale == FrenchLocale && tokens[0].Code == "\"-\"")
                || sterlingAccounting && kind == NumberFormatKind.Number && tokens.Count == 1
                    && tokens[0].Code == "\"– \"" && parenthesisWidthDiagnostic is not null
                || (namedSwedishKrona || namedTrailingCurrencyZero) && digits == DigitSystem.Western && regionalCurrencySymbols == 1
                && tokens.Count == 2 && tokens[0].Code == "\"– \"" && tokens[1].Code == $"\"{regionalCurrencySymbol}\""
                || (namedFrenchCanadianDollar || namedVietnameseDong) && digits == DigitSystem.Western && regionalCurrencySymbols == 1
                && tokens.Count == 2 && tokens[0].Code == "\"– \""
                && tokens[1].Code == (namedVietnameseDong ? "\"₫\"" : "\"$\"")
                || (namedSwissFranc || namedDanishKrone || namedNorwegianKrone) && digits == DigitSystem.Western && regionalCurrencySymbols == 1
                && tokens.Count == 2 && tokens[0].Code == $"\"{regionalCurrencySymbol}\"" && tokens[1].Code == "\" –\""
                || namedCanadianDollar && digits == DigitSystem.Western && regionalCurrencySymbols == 1
                && tokens.Count == 2 && tokens[0].Code == "\"$\""
                && (tokens[1].Code == "\"–\"" || parenthesisWidthDiagnostic is not null && tokens[1].Code == "\"– \"")
                || namedKoreanWon && digits == DigitSystem.Western && regionalCurrencySymbols == 1
                && tokens.Count == 2 && tokens[0].Code is ("\"￦\"" or "\"" + SpreadsheetNumberFormats.LegacyKoreanWonSymbol + "\"")
                && tokens[1].Code is ("\"–\"" or "\" –\"" or "\"\u00a0–\""));

        bool NamedRegionalCurrencyNumericZeroPicture() => (namedKoreanWon || namedCanadianDollar || namedTrailingCurrencyZero
                || namedFrenchCanadianDollar || namedVietnameseDong)
            && signProfile
            && regionalCurrencySymbols == 1 && fill is null && volatileDiagnostic is null && signColors == 0
            && !omittedFields && context.WarningsReported == initialWarnings
            && (namedTrailingCurrencyZero || namedFrenchCanadianDollar || namedVietnameseDong
                ? decimalSignMask && (namedGroupedTrailingEuro ? signMask == "#,##0.00"
                    : namedTrailingCurrencyZero ? signMask is "0.00" or "#,##0.00"
                    : signMask == "0" || namedVietnameseDong && signMask == "#,##0" && tokens.Count == 3 && tokens[1].Code == "\" \"")
                    && (tokens.Count == 2 && namedVietnameseDong || tokens.Count == 3
                        && (tokens[1].Code == "\" \"" || namedVietnameseDong && tokens[1].Code == "\"\u00a0\""))
                    && tokens[0].Code == signMask
                    && tokens[^1].Code == $"\"{regionalCurrencySymbol}\""
                : namedCanadianDollar
                ? decimalSignMask && tokens.Count == (parenthesisWidthDiagnostic is null ? 2 : 3)
                    && tokens[0].Code == "\"$\"" && tokens[1].Code == signMask && signMask is ("0" or "#,##0" or "0.00" or "#,##0.00")
                    && (tokens.Count == 2 || tokens[2].Code == "\" \"")
                : tokens.Count == 2 && tokens[0].Code is ("\"￦\"" or "\"" + SpreadsheetNumberFormats.LegacyKoreanWonSymbol + "\"")
                    && tokens[1].Code == "0");

        bool NamedIndicAccountingNumericZeroPicture() => indicAccountingCurrency && explicitIndicCurrencySymbol && fill is null
            && volatileDiagnostic is null && signColors == 0 && !omittedFields && context.WarningsReported == initialWarnings
            && tokens.Count == 2 && (locale == BengaliBangladeshLocale
                ? tokens[0].Code == "\"৳\"" && tokens[1].Code == "#,##0.00"
                : tokens[0].Code == "\"₹\"" && tokens[1].Code is ("0" or "0.00"));

        bool BengaliNumericZeroPicture() => namedBengaliDecimal && fill is null && numericFields == 1
            && (kind == NumberFormatKind.Number ? tokens.Count == 1 : tokens.Count == 2 && tokens[1].Code == "%")
            && tokens[0].Code is ("0.00" or "0.000");

        NumberSignStyle? ReadBengaliGroupedPartner()
        {
            if (!bengaliVolatilePartner || volatileDiagnostic is null || fill is not null || numericFields != 1
                || signMaps != 0 || omittedFields || context.WarningsReported != initialWarnings)
            { return null; }
            if (signColors > 1 || SignedPartnerBody() is not { } mask || (kind, mask) is not
                ((NumberFormatKind.Number, "#,##0.00" or "#,##0.000")
                or (NumberFormatKind.Percentage, "#,##0.00%" or "#,##0.000%")))
            { return null; }
            return new(mask, BengaliBangladeshLocale, null, sectionColor, context.Part, volatileDiagnostic, null)
            {
                BengaliGroupedDecimal = true,
                Section = signColors == 0 ? NumberSignSection.Positive : NumberSignSection.Negative
            };
        }

        string? SignedPartnerBody() => sectionColor == NumberSectionColor.None ? mainCode
            : mainCode.StartsWith("\"(\"", StringComparison.Ordinal) && mainCode.EndsWith("\")\"", StringComparison.Ordinal)
                ? mainCode[3..^3] : null;

        NumberSignStyle? ReadIndicAccountingPartner()
        {
            if (!indicAccountingCurrency || locale is null || !explicitIndicCurrencySymbol || fill is not null || volatileDiagnostic is null
                || signMaps != 0 || signColors > 1 || omittedFields || context.WarningsReported != initialWarnings) { return null; }
            var body = SignedPartnerBody();
            if (body is not (GroupedTakaPrefix or GroupedTakaSuffix or UngroupedTakaPrefix or UngroupedRupeePrefix or UngroupedRupeeSuffix
                or UngroupedWholeRupeePrefix or UngroupedWholeRupeeSuffix))
            { return null; }
            return new(body, locale, null, sectionColor, context.Part, volatileDiagnostic, null)
            {
                Section = sectionColor == NumberSectionColor.Red ? NumberSignSection.Negative : NumberSignSection.Positive
            };
        }

        NumberSignStyle? SignStyle()
        {
            if (locale is null || omittedFields || context.WarningsReported != initialWarnings) { return null; }
            if (namedThaiNumber)
            {
                if (thaiKilogramPartner.Mask is { } kilogramMask)
                {
                    return new(kilogramMask, ThaiLocale, null, sectionColor, context.Part, volatileDiagnostic, null)
                        { Section = thaiKilogramPartner.Section };
                }
                if (positiveStyle is not null && negativeStyle is not null && signMaps == 2 && signColors == 0
                    && volatileDiagnostic is null && ThaiKilogramZeroPicture())
                {
                    return new("", ThaiLocale, null, NumberSectionColor.None, context.Part, null, null)
                        { Sections = new(positiveStyle, negativeStyle, null) };
                }
                return null;
            }
            var simpleZeroPicture = kind == NumberFormatKind.Number && fill is null && tokens.Count != 0
                && (numericFields == 0 || decimalSignMask) && tokens.All(token => token.Code == signMask || token.Code.StartsWith('"'));
            var percentageZero = palettePicture && kind == NumberFormatKind.Percentage && fill is null && numericFields == 1
                && decimalSignMask && tokens.Count > 1 && tokens[^1].Code == "%"
                && tokens.All(token => token.Code == signMask || token.Code == "%" || token.Code.StartsWith('"'));
            if (positiveStyle is not null || negativeStyle is not null || zeroStyle is not null)
            {
                var unqualifiedZeroCurrency = FrenchCanadianForeignDollarZeroPicture() || UnqualifiedLeadingCurrencyZeroPicture();
                var sectionsMatch = textSectionsProfile
                    ? zeroStyle is not null && signMaps == 3 && textFields == 1 && fill is null
                        && tokens.All(token => token.Field == 't' || token.Code.StartsWith('"'))
                    : signMaps == 2 && (indicAccountingMappedZero || NamedZeroDashPicture() || NamedRegionalCurrencyNumericZeroPicture()
                        || unqualifiedZeroCurrency || bengaliMappedZero || EnglishPercentNumericZeroPicture() || simpleZeroPicture && locale is not (FrenchLocale or JapaneseLocale));
                if (positiveStyle is null || negativeStyle is null || !sectionsMatch || signColors != 0 || volatileDiagnostic is not null)
                { return null; }
                return new("", locale, null, NumberSectionColor.None, context.Part, null, null)
                {
                    Sections = new(positiveStyle, negativeStyle, zeroStyle) { HasUnqualifiedZeroCurrency = unqualifiedZeroCurrency },
                    BengaliGroupedDecimal = bengaliMappedZero,
                    EnglishPercentNumericZero = EnglishPercentNumericZeroPicture(),
                    ClosingParenthesisWidthDiagnostic = parenthesisWidthDiagnostic,
                    TextAffixes = textSectionsProfile ? new(textPrefix, textSuffix) : null
                };
            }
            if ((namedSwedishKrona || namedKoreanWon) && (fill is not null
                || signMaps != 0 && (!namedSwedishKrona || signMaps != 1 || signMask is not ("0.00" or "#,##0.00")))) { return null; }
            if (signMask is null || numericFields != 1) { return ReadStandaloneZeroSection(); }
            if (namedGroupedEuro && signMask != "#,##0.00") { return null; }
            if (arabicFractionSignProfile && (fill is not null || (signMaps == 0
                ? signMask != SpreadsheetNumberFormats.ThresholdFractionMask || volatileDiagnostic is null
                : signMask is not (SpreadsheetNumberFormats.ThresholdFractionMask or SpreadsheetNumberFormats.SaudiArabicSingleDigitNegativeMask)
                    || sectionColor != NumberSectionColor.Red))) { return null; }
            var signLocale = arabicFractionSignProfile ? SpreadsheetNumberFormats.SaudiArabicIndicFractionLocale : locale;
            // These pictures are qualified only as red negative mapped branches.
            if ((locale == NetherlandsDutchLocale && signMask == "# ???/???"
                || signMask == SpreadsheetNumberFormats.FixedThirtySecondSignMask)
                && (signMaps != 1 || sectionColor != NumberSectionColor.Red)) { return null; }
            if ((fractionDisplayLoss || regionalDecimalSignProfile && decimalSignMask)
                && signMaps == 0 && volatileDiagnostic is null) { return null; }
            var currencyPrefixSpace = (kind, locale) switch
            {
                (NumberFormatKind.Currency, BrazilianPortugueseLocale) => mainCode.Contains('\u00a0') ? '\u00a0' : ' ',
                (NumberFormatKind.Currency, KoreanLocale or VietnameseLocale) => mainCode.Contains('\u00a0') ? '\u00a0'
                    : mainCode.Contains("\" \"", StringComparison.Ordinal) ? ' ' : '\0',
                _ => '\0'
            };
            var canadianWholePartner = namedCanadianDollar && signMask is ("0" or "#,##0");
            var namedUngroupedCurrencyPair = scope == StyleScope.Named && signMask is ("0" or "0.00")
                && locale is (CanadianFrenchLocale or PolishLocale or ArgentineSpanishLocale)
                && fill is null && parenthesisWidthDiagnostic is null;
            var body = kind switch
            {
                NumberFormatKind.Currency when usdSymbols == 1 => "\"$\"" + signMask,
                NumberFormatKind.Currency when regionalCurrencySymbols == 1 => (locale, signMask) switch
                {
                    (BritishEnglishLocale, "0" or "0.00" or "#,##0.00") => "\"£\"" + signMask,
                    (IndonesianLocale or ChileanSpanishLocale, "0" or "#,##0") when fill is null && parenthesisWidthDiagnostic is null
                        => $"\"{regionalCurrencySymbol}\"{signMask}",
                    (TurkishLocale or MalayLocale or AustralianEnglishLocale, "0" or "#,##0" or "0.00" or "#,##0.00")
                        when fill is null && parenthesisWidthDiagnostic is null => $"\"{regionalCurrencySymbol}\"{signMask}",
                    (ArgentineSpanishLocale, _) when namedUngroupedCurrencyPair
                        || scope == StyleScope.ContentAutomatic && signMask is ("#,##0" or "#,##0.00")
                            && fill is null && parenthesisWidthDiagnostic is null => "\"$\"" + signMask,
                    (CanadianFrenchLocale or PolishLocale, _) when namedUngroupedCurrencyPair
                        => $"{signMask}\" \"\"{regionalCurrencySymbol}\"",
                    (MainlandChineseLocale, "#,##0" or "#,##0.00")
                        when fill is null && parenthesisWidthDiagnostic is null => "\"￥\"" + signMask,
                    (SouthAfricanEnglishLocale, "#,##0" or "#,##0.00")
                        when fill is null && parenthesisWidthDiagnostic is null => "\"R\"\" \"" + signMask,
                    (HebrewLocale, "0" or "#,##0" or "0.00" or "#,##0.00")
                        when fill is null && parenthesisWidthDiagnostic is null => $"\"{regionalCurrencySymbol}\"\" \"{signMask}",
                    (PolishLocale, "#,##0" or "#,##0.00") when automaticPolishZloty && fill is null && parenthesisWidthDiagnostic is null
                        => signMask + "\" \"\"zł\"",
                    (RussianLocale or CzechLocale, "0" or "#,##0" or "0.00" or "#,##0.00")
                        when fill is null && parenthesisWidthDiagnostic is null
                        => $"{signMask}\" \"\"{regionalCurrencySymbol}\"",
                    (_, "#,##0" or "#,##0.00") when currencySignProfile is { } profile && fill is null && parenthesisWidthDiagnostic is null
                         => profile.Layout switch
                         {
                             CurrencySignLayout.LeadingMinusWithSpacedPrefix or CurrencySignLayout.TrailingMinusWithSpacedPrefix
                                 or CurrencySignLayout.MinusAfterSpacedPrefix => $"\"{profile.Symbol}\"\" \"{signMask}",
                             CurrencySignLayout.LeadingMinusWithSpacedSuffix => $"{signMask}\" \"\"{profile.Symbol}\"",
                             _ => $"\"{profile.Symbol}\"{signMask}"
                         },
                    (CanadianEnglishLocale, "0" or "#,##0") when namedCanadianDollar && signMaps == 0 && fill is null => "\"$\"" + signMask,
                    (CanadianFrenchLocale, "#,##0" or "#,##0.00")
                        when automaticFrenchCanadianDollar && fill is null && parenthesisWidthDiagnostic is null => signMask + "\" \"\"$\"",
                    (CanadianFrenchLocale, "0" or "0.00") when namedFrenchCanadianDollar && signMaps == 0 && fill is null => signMask + "\" \"\"$\"",
                    (VietnameseLocale, "0") when signMaps == 0 && fill is null => currencyPrefixSpace == '\0'
                        ? signMask + "\"₫\"" : $"{signMask}\"{currencyPrefixSpace}\"\"₫\"",
                    (VietnameseLocale, "#,##0") when signMaps == 0 && fill is null && currencyPrefixSpace == ' ' => "#,##0\" \"\"₫\"",
                    (CanadianEnglishLocale, "0.00" or "#,##0.00") when namedCanadianDollar => "\"$\"" + signMask,
                    (MexicanSpanishLocale, "0.00" or "#,##0.00") => "\"$\"" + signMask,
                    (IrishEnglishLocale, "0.00" or "#,##0.00") => "\"€\"" + signMask,
                    (SwissGermanLocale or DanishLocale or NorwegianBokmalLocale or NetherlandsDutchLocale, "0.00" or "#,##0.00") => $"\"{regionalCurrencySymbol}\"\" \"{signMask}",
                    (SwedishLocale, "0.00" or "#,##0.00") => signMask + "\" \"\"kr\"",
                    (BrazilianPortugueseLocale, "0.00" or "#,##0.00") => $"\"R$\"\"{currencyPrefixSpace}\"{signMask}",
                    (FrenchLocale, "0") or (GermanLocale, "0.00" or "#,##0.00") => signMask + "\" \"\"€\"",
                    (FrenchLocale, "0.00" or "#,##0.00") when fill is null && (namedTrailingCurrencyZero && signMaps == 0
                        || signMask == "0.00" && (signMaps == 0 ? signColors == 0 : signMaps == 1 && nonnegativeStyle is not null))
                        => signMask + "\" \"\"€\"",
                    (AustrianGermanLocale or PolishLocale, "0.00" or "#,##0.00") when signMaps == 0 && fill is null
                        => $"{signMask}\" \"\"{regionalCurrencySymbol}\"",
                    (JapaneseLocale, "0" or "#,##0") => "\"￥\"" + signMask,
                    (KoreanLocale, "0" or "#,##0") => currencyPrefixSpace == '\0'
                        ? $"\"{koreanWonSymbol}\"{signMask}" : $"\"{koreanWonSymbol}\"\"{currencyPrefixSpace}\"{signMask}",
                    _ => null
                },
                NumberFormatKind.Percentage when locale == FrenchLocale && scope == StyleScope.Named
                    && signMaps == 0 && volatileDiagnostic is not null
                    && mainCode is (SpreadsheetNumberFormats.FrenchSpacedPercentage or "\"(\"" + SpreadsheetNumberFormats.FrenchSpacedPercentage + "\")\"")
                    => SpreadsheetNumberFormats.FrenchSpacedPercentage,
                NumberFormatKind.Percentage => signMask + "%",
                NumberFormatKind.Number when signMask == SpreadsheetNumberFormats.ZeroFilledFixedSixteenthSignMask => "# ??/16",
                NumberFormatKind.Number => signMask,
                _ => null
            };
            var japaneseLeadingMinus = (kind, locale) is (NumberFormatKind.Currency, JapaneseLocale)
                && signMaps == 1 && mainCode == "\"-\"" + body;
            if (signProfile && scope == StyleScope.Named && (kind, locale, signMask) is
                (NumberFormatKind.Currency, AustralianEnglishLocale, "0")
                && regionalCurrencySymbols == 1 && fill is null && parenthesisWidthDiagnostic is null
                && signMaps == 1 && signColors == 1 && sectionColor == NumberSectionColor.Red
                && volatileDiagnostic is null && nonnegativeStyle is not null && mainCode == "\"(\"" + body + "\")\"")
            {
                return new(signMask, locale, nonnegativeStyle, sectionColor, context.Part, null, null)
                    { WorksheetOnlyComposite = true, AustralianWholeParentheses = true };
            }
            var permitsUnpaintedNegative = sectionColor == NumberSectionColor.None
                && (locale is RussianLocale or IndonesianLocale or MalayLocale or AustralianEnglishLocale or NetherlandsDutchLocale or HebrewLocale
                    or CzechLocale or SouthAfricanEnglishLocale or MainlandChineseLocale or ArgentineSpanishLocale
                    || japaneseLeadingMinus || automaticPolishZloty || automaticFrenchCanadianDollar || namedUngroupedCurrencyPair
                    || AllowsUnpaintedCurrencySign(scope, currencySignProfile?.Layout));
            if (body is null || regionalCurrencySymbol is not null && (signMaps == 0 ? volatileDiagnostic is null
                : sectionColor != NumberSectionColor.Red && !permitsUnpaintedNegative))
            { return null; }
            if (parenthesisWidthDiagnostic is not null)
            {
                return signMaps == 0 && signColors == 0 && fill is null && tokens.Count == 3 && mainCode == body + "\" \""
                    && volatileDiagnostic is not null
                    ? new(signMask, locale, null, NumberSectionColor.None, context.Part, volatileDiagnostic, null)
                        {
                            ClosingParenthesisWidthDiagnostic = parenthesisWidthDiagnostic,
                            Section = namedCanadianDollar ? NumberSignSection.Positive : NumberSignSection.None
                        }
                    : null;
            }
            var currencyZeroPartner = namedTrailingCurrencyZero || namedFrenchCanadianDollar || namedVietnameseDong || canadianWholePartner || namedCanadianDollar && signMask is ("0.00" or "#,##0.00")
                || sterlingAccounting && regionalCurrencySymbol is not null && sectionColor == NumberSectionColor.Red && signMask == "#,##0.00"
                || namedSwissFranc || namedDanishKrone || namedNorwegianKrone
                || regionalCurrencySymbol is not null && (locale is FrenchLocale or SwedishLocale or KoreanLocale
                    || locale == JapaneseLocale && scope == StyleScope.Named);
            if (signedEnglishPercent && signMask == "0.00" && signMaps == 0 && fill is null && volatileDiagnostic is not null)
            {
                if (sectionColor == NumberSectionColor.None && mainCode == "\"+\"0.00%")
                {
                    return new(signMask, locale, null, sectionColor, context.Part, volatileDiagnostic, null)
                        { Section = NumberSignSection.Positive, ExplicitPercentSign = true };
                }
                if (sectionColor == NumberSectionColor.Red && mainCode == "\"-\"0.00%")
                {
                    return new(signMask, locale, null, sectionColor, context.Part, volatileDiagnostic, null)
                        { Section = NumberSignSection.Negative, ExplicitPercentSign = true };
                }
            }
            if (decimalSignMask && (kind is (NumberFormatKind.Number or NumberFormatKind.Percentage) || currencyZeroPartner)
                && signMaps == 0 && signColors <= 1 && volatileDiagnostic is not null)
            {
                var literalDollar = kind == NumberFormatKind.Number && locale == UsEnglishLocale;
                if (namedNorwegianKrone || namedGroupedTrailingEuro
                    ? sectionColor == NumberSectionColor.Red && mainCode == "\"-\"" + body
                    : (!currencyZeroPartner || sectionColor == NumberSectionColor.Red) && mainCode == "\"(\"" + body + "\")\""
                        || literalDollar && mainCode == "\"($\"" + body + "\")\"")
                {
                    return new(signMask, locale, null, sectionColor, context.Part, volatileDiagnostic, null)
                        { Section = NumberSignSection.Negative, CurrencyPrefixSpace = currencyPrefixSpace };
                }
                if ((signColors == 0 || palettePicture) && (mainCode == body || literalDollar && mainCode == "\"$\"" + body))
                {
                    return new(signMask, locale, null, sectionColor, context.Part, volatileDiagnostic, null)
                        { Section = NumberSignSection.Positive, CurrencyPrefixSpace = currencyPrefixSpace };
                }
            }
            if ((namedDanishKrone || namedNorwegianKrone) && signMaps == 1 && signColors == 1 && nonnegativeStyle is not null
                && mainCode == (namedDanishKrone ? "\"(\"" + body + "\")\"" : "\"-\"" + body))
            {
                return new(signMask, locale, nonnegativeStyle, sectionColor, context.Part, null, null) { RejectedPair = true };
            }
            if (canadianWholePartner || (namedTrailingCurrencyCents || namedFrenchCanadianDollar) && !namedUngroupedCurrencyPair
                || namedVietnameseDong || namedDanishKrone || namedNorwegianKrone) { return null; }
            var britishGroupedEighthWithUnits = (locale, signMask, scope) is (BritishEnglishLocale, "#,##0 ?/8", StyleScope.Named)
                && (signMaps == 0 ? volatileDiagnostic is not null : signMaps == 1 && sectionColor == NumberSectionColor.Red);
            var regionalGroupedFixedWithUnits = britishGroupedEighthWithUnits || fractionDisplayLoss
                && (signMask != SpreadsheetNumberFormats.GroupedQuarterSignMask || locale == BritishEnglishLocale)
                && SpreadsheetNumberFormats.IsNamedRegionalGroupedFixedFraction(locale, signMask);
            var groupedZeroFilled = fractionDisplayLoss && signMask is ("#,##0 00/??" or "#,##0 000/???");
            var britishGroupedThreeDigitZeroFilled = locale == BritishEnglishLocale && signMask == "#,##0 000/???"
                && scope == StyleScope.Named && (signMaps == 1 || volatileDiagnostic is not null);
            var feet = locale is (FrenchLocale or GermanLocale) && groupedZeroFilled || britishGroupedThreeDigitZeroFilled
                || locale is (BritishEnglishLocale or FrenchLocale) && signMask is ("# ??/??" or "# 00/??")
                || IsGroupedSignFraction(signMask) || englishSignLocale && signMask == "#,##0 00/??"
                || locale == FrenchLocale && signMask is ("#,##0 ??/??" or "#,##0 ???/???")
                || regionalGroupedFixedWithUnits
                || locale == GermanLocale && fractionDisplayLoss && signMask is ("#,##0 ??/??" or "#,##0 ???/???")
                    && scope == StyleScope.Named && (signMaps == 1 || volatileDiagnostic is not null);
            var metres = locale is (FrenchLocale or GermanLocale) && groupedZeroFilled || britishGroupedThreeDigitZeroFilled
                || (locale, signMask) is (GermanLocale, "#,##0 ???/???")
                || regionalGroupedFixedWithUnits
                || fractionDisplayLoss && SpreadsheetNumberFormats.IsNamedRegionalGroupedOptionalFraction(locale, signMask)
                || (locale == BritishEnglishLocale && IsGroupedSignFraction(signMask)
                    || (locale, signMask) is (GermanLocale, "#,##0 ??/??"))
                && scope == StyleScope.Named && (signMaps == 1 || volatileDiagnostic is not null);
            var unit = metres && MatchesFractionSuffix(" m") ? " m" : feet && MatchesFractionSuffix(" ft") ? " ft"
                : regionalDecimalSignProfile && decimalSignMask && kind == NumberFormatKind.Number ? ReadMeasurementSuffix() : null;
            var suffix = unit is not null;
            var mask = suffix ? signMask + "\"" + unit + "\"" : signMask;
            if ((britishGroupedEighthWithUnits && suffix
                    || unit == " m" && signLocale == BritishEnglishLocale && signMask == SpreadsheetNumberFormats.GroupedQuarterSignMask)
                && nonnegativeStyle is not null && formats.FindDefinition(new(true, nonnegativeStyle)) is { Sign: { } knownPartner }
                && knownPartner.Mask != mask
                && !(britishGroupedEighthWithUnits && knownPartner.LocaleId == signLocale
                    && knownPartner.Mask is ("#,##0 ?/8\" m\"" or "#,##0 ?/8\" ft\"")))
            { return null; }
            if (signMaps == 0 && signColors == 0 && (mainCode == body || suffix))
            {
                return new(mask, signLocale, null, NumberSectionColor.None, context.Part, volatileDiagnostic, null)
                    { CurrencyPrefixSpace = currencyPrefixSpace };
            }
            if (signMaps == 1 && signColors <= 1 && volatileDiagnostic is null
                && ((kind, locale) switch
                {
                    (NumberFormatKind.Currency, _) when currencySignProfile is { } profile => profile.Layout switch
                    {
                        CurrencySignLayout.TrailingMinusWithSpacedPrefix => mainCode == body + "\" -\"",
                        CurrencySignLayout.MinusAfterPrefix => mainCode == $"\"{profile.Symbol}\"\"-\"{signMask}",
                        CurrencySignLayout.MinusAfterSpacedPrefix => mainCode == $"\"{profile.Symbol}\"\" -\"{signMask}",
                        CurrencySignLayout.Parentheses => mainCode == "\"(\"" + body + "\")\"",
                        _ => mainCode == "\"-\"" + body
                    },
                    (NumberFormatKind.Currency, ChileanSpanishLocale) => mainCode == "\"$\"\" -\"" + signMask,
                    (NumberFormatKind.Currency, TurkishLocale or RussianLocale or MalayLocale or AustralianEnglishLocale or CzechLocale
                        or MainlandChineseLocale) => mainCode == "\"-\"" + body,
                    (NumberFormatKind.Currency, SouthAfricanEnglishLocale) => mainCode == "\"R\"\"-\"" + signMask,
                    (NumberFormatKind.Currency, PolishLocale or CanadianFrenchLocale)
                        when automaticPolishZloty || automaticFrenchCanadianDollar || namedUngroupedCurrencyPair => mainCode == "\"-\"" + body,
                    (NumberFormatKind.Currency, HebrewLocale) => mainCode == $"\"{regionalCurrencySymbol}\"\" -\"{signMask}",
                    (NumberFormatKind.Currency, NetherlandsDutchLocale) => mainCode == body + "\"-\"",
                    (NumberFormatKind.Currency, JapaneseLocale) => japaneseLeadingMinus
                        || scope == StyleScope.Named && mainCode == "\"(\"" + body + "\")\"",
                    _ => mainCode == "\"(\"" + body + "\")\"" || suffix
                }))
            {
                return new(mask, signLocale, nonnegativeStyle, sectionColor, context.Part, null, suffix ? signMask + "\"" + unit + ")\"" : null)
                {
                    WorksheetOnlyComposite = blankWholeFraction || regionalCurrencySymbol is not null,
                    JapaneseLeadingMinus = japaneseLeadingMinus,
                    ThresholdAtOne = thresholdAtOne,
                    CurrencyPrefixSpace = currencyPrefixSpace
                };
            }
            return ReadStandaloneZeroSection();

            NumberSignStyle? ReadStandaloneZeroSection() => (englishSignLocale && (simpleZeroPicture || percentageZero)
                    || locale == FrenchLocale && NamedZeroDashPicture() && mainCode == "\"-\"")
                && signMaps == 0 && (signColors == 0 || signColors == 1 && palettePicture) && volatileDiagnostic is not null
                ? new NumberSignStyle("", locale, null, sectionColor, context.Part, volatileDiagnostic, null) { Section = NumberSignSection.Zero }
                : null;

            string? ReadMeasurementSuffix()
            {
                if (signMaps > 1 || tokens.Count <= signMaps + 1 || tokens[signMaps].Code != signMask
                    || signMaps == 1 && tokens[0].Code != "\"(\"") { return null; }

                Span<char> buffer = stackalloc char[255];
                var length = 0;
                for (var index = signMaps + 1; index < tokens.Count; index++)
                {
                    var literal = tokens[index].Code.AsSpan();
                    if (literal.Length < 2 || literal[0] != '"' || literal[^1] != '"') { return null; }
                    var text = literal[1..^1];
                    text.CopyTo(buffer[length..]);
                    length += text.Length;
                }
                var suffix = buffer[..length];
                if (signMaps == 1)
                {
                    if (suffix.IsEmpty || suffix[^1] != ')') { return null; }
                    suffix = suffix[..^1];
                }
                if (suffix.Length < 2 || suffix[0] != ' ') { return null; }
                if (locale == GermanLocale && (signMask == "#,##0.00" && suffix is " m²"
                    || signMask == "0.00" && suffix is " m³")) { return suffix.ToString(); }
                var symbol = suffix[(suffix[1] == '°' ? 2 : 1)..];
                if (symbol.IsEmpty) { return null; }
                foreach (var character in symbol)
                {
                    if (!char.IsAsciiLetter(character)) { return null; }
                }
                return suffix.ToString();
            }

            bool MatchesFractionSuffix(string unit) => signMaps == 0 ? MatchesFractionLiteralTail(0, unit)
                : tokens.Count > 1 && tokens[0].Code == "\"(\"" && MatchesFractionLiteralTail(1, unit + ")");

            bool MatchesFractionLiteralTail(int fieldIndex, ReadOnlySpan<char> expected)
            {
                if (tokens.Count <= fieldIndex + 1 || tokens[fieldIndex].Code != signMask) { return false; }
                for (var index = fieldIndex + 1; index < tokens.Count; index++)
                {
                    var literal = tokens[index].Code.AsSpan();
                    if (literal.Length < 2 || literal[0] != '"' || literal[^1] != '"'
                        || !expected.StartsWith(literal[1..^1], StringComparison.Ordinal)) { return false; }
                    expected = expected[(literal.Length - 2)..];
                }
                return expected.IsEmpty;
            }
        }

        string FormatCode(string localePrefix) => zeroCode is null ? localePrefix + mainCode
            : NonzeroSection + localePrefix + mainCode + ";" + localePrefix + zeroCode;

        void Add(string code, char field)
        {
            if (code.Length == 0) { return; }
            characters = checked(characters + code.Length);
            if (characters > 255) { Limit(); }
            tokens.Add((code, field));
        }
        void Literal(string text)
        {
            if (text.Length == 0) { return; }
            if ((sectionColor is not (NumberSectionColor.None or NumberSectionColor.Red) || IsTentativeNumeralPicture())
                && text.AsSpan().IndexOfAnyInRange('\0', '\u001f') >= 0)
            {
                ExcludeExtendedPalette();
                RejectTentativeNumeralPicture();
            }
            Add(LiteralCode(text), '\0');
        }
    }

    private string LiteralCode(string text)
    {
        var literal = new StringBuilder("\"");
        foreach (var character in text)
        {
            if (character < ' ') { context.Unsupported("Control characters in number-format literals are replaced by spaces."); literal.Append(' '); }
            else if (character is '"' or '\\') { literal.Append('"').Append('\\').Append(character).Append('"'); }
            else { literal.Append(character); }
        }
        return literal.Append('"').ToString();
    }

    private async Task<string> ReadEmbeddedTextAsync(XmlPart xml, string picture, int decimals, int minimumIntegers, bool grouping,
        Action? beforeUnsupported)
    {
        if (xml.Reader.IsEmptyElement) { return picture; }
        SortedDictionary<int, StringBuilder>? literals = null;
        var length = 0;
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { break; }
            if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a number-format field."); }
            if (xml.Reader.NodeType != XmlNodeType.Element) { continue; }
            if (xml.Reader.NamespaceURI != Number || xml.Reader.LocalName != "embedded-text")
            {
                beforeUnsupported?.Invoke();
                context.Unsupported("Embedded number-format fields have no preservation mapping.");
                await xml.SkipElementAsync().ConfigureAwait(false);
                continue;
            }
            if (!int.TryParse(xml.Reader.GetAttribute("position", Number), NumberStyles.Integer, CultureInfo.InvariantCulture, out var position))
            { context.Invalid("An embedded number-format literal requires an integer position."); }
            if (beforeUnsupported is not null && xml.FirstUnsupportedAttribute((Number, "position")) is not null)
            { beforeUnsupported(); }
            xml.CheckAttributes((Number, "position"));
            var text = await ReadTextAsync(xml).ConfigureAwait(false);
            if (text.Length == 0) { continue; }
            if (position is < 1 or > 30 || decimals < 0 || grouping)
            {
                beforeUnsupported?.Invoke();
                context.Unsupported("Embedded number-format literals require explicit decimal places, no grouping and a position from 1 to 30. The literal is omitted.");
                continue;
            }
            length += text.Length;
            if (length > 255) { Limit(); }
            literals ??= new();
            if (!literals.TryGetValue(position, out var literal)) { literals.Add(position, literal = new()); }
            literal.Append(text);
        }
        if (literals is null) { return picture; }

        // Include a slot to the left of every literal so larger numbers can grow past it.
        var width = Math.Max(minimumIntegers, literals.Last().Key + 1);
        var result = new StringBuilder().Append('#', width - minimumIntegers).Append('0', minimumIntegers);
        foreach (var (position, literal) in literals)
        { result.Insert(width - position, LiteralCode(literal.ToString())); }
        var decimalIndex = picture.IndexOf('.');
        if (decimalIndex >= 0) { result.Append(picture.AsSpan(decimalIndex)); }
        return result.ToString();
    }

    private int DisplayScaleExponent(string? source, Action? beforeUnsupported)
    {
        if (source is null) { return 0; }
        if (OdfLexical.TryDouble(source.AsSpan().Trim(" \t\r\n"), out var divisor))
        {
            if (divisor == 1) { return 0; }
            if (divisor > 1 && double.IsFinite(divisor))
            {
                var exponent = (int)Math.Round(Math.Log10(divisor));
                if (exponent is >= 3 and <= 306 && exponent % 3 == 0
                    && divisor == double.Parse("1e" + exponent.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture))
                { return exponent; }
            }
        }
        beforeUnsupported?.Invoke();
        context.Unsupported("The display factor has no native scaling picture. The unscaled format is retained.");
        return 0;
    }

    private enum DigitSystem { Western, Thai, ArabicIndic, Persian, Burmese, Devanagari, Bengali, Gujarati, Fullwidth }

    private static string? IndicCurrencySymbol(string? locale) => locale switch
    {
        HindiIndiaLocale or "44E" or BengaliIndiaLocale => "₹",
        BengaliBangladeshLocale => "৳",
        _ => null
    };

    // The fixed Arabic locale IDs have primary language ID 0x01.
    private static bool IsArabicLocale(string? locale) => locale?.EndsWith("01", StringComparison.Ordinal) == true;

    private DigitSystem ReadDigits(XmlReader reader, string? locale, NumberFormatKind kind)
    {
        var format = reader.GetAttribute("transliteration-format", Number);
        // ODF ignores the remaining transliteration attributes when the digit is absent.
        if (format is null) { return DigitSystem.Western; }
        var language = reader.GetAttribute("transliteration-language", Number);
        var country = reader.GetAttribute("transliteration-country", Number);
        var style = reader.GetAttribute("transliteration-style", Number);
        if (style is null or "short")
        {
            if (locale == ThaiLocale && (kind == NumberFormatKind.Date && format is ("1" or "\u0e51")
                || !chart && format == "\u0e51" && kind is (NumberFormatKind.Number or NumberFormatKind.Percentage or NumberFormatKind.Currency or NumberFormatKind.Time))
                && (language is null && country is null
                || string.Equals(language, "th", StringComparison.OrdinalIgnoreCase) && string.Equals(country, "TH", StringComparison.OrdinalIgnoreCase)))
            { return format == "\u0e51" ? DigitSystem.Thai : DigitSystem.Western; }
            if (IsArabicLocale(locale) && kind != NumberFormatKind.Text && (format is "1" or "\u0661") && ArabicTransliterationLocale(language, country))
            { return format == "\u0661" ? DigitSystem.ArabicIndic : DigitSystem.Western; }
            if (locale == PersianLocale && kind != NumberFormatKind.Text && (format is "1" or "\u06f1")
                && (language is null || language.Equals("fa", StringComparison.OrdinalIgnoreCase))
                && (country is null || country.Equals("IR", StringComparison.OrdinalIgnoreCase)))
            { return format == "\u06f1" ? DigitSystem.Persian : DigitSystem.Western; }
            if (locale == MyanmarLocale && kind is (NumberFormatKind.Number or NumberFormatKind.Currency or NumberFormatKind.Date)
                && (format is "1" or "\u1041") && (language is null && country is null
                    || string.Equals(language, "my", StringComparison.OrdinalIgnoreCase)
                        && (country is null || string.Equals(country, "MM", StringComparison.OrdinalIgnoreCase))))
            { return format == "\u1041" ? DigitSystem.Burmese : DigitSystem.Western; }
        }
        if (!chart && locale == MyanmarLocale && kind is (NumberFormatKind.Time or NumberFormatKind.Percentage) && format == "\u1041"
            && style == "short" && Matches("my", "MM"))
        { return DigitSystem.Burmese; }
        if (!chart && format == "\uff11" && style == "short"
            && (locale == JapaneseLocale && kind is (NumberFormatKind.Date or NumberFormatKind.Time) && Matches("ja", "JP")
                || locale == TaiwaneseLocale && Matches("zh", "TW") && (kind == NumberFormatKind.Date
                    || kind == NumberFormatKind.Time && reader.GetAttribute("truncate-on-overflow", Number)?.Trim(' ', '\t', '\r', '\n') is null or "true" or "1" or "false" or "0")))
        { return DigitSystem.Fullwidth; }
        if (!chart && style == "short" && (kind is NumberFormatKind.Number or NumberFormatKind.Percentage or NumberFormatKind.Date or NumberFormatKind.Time
            || kind == NumberFormatKind.Currency && IndicCurrencySymbol(locale) is not null))
        {
            if (format == "\u0967" && (locale == HindiIndiaLocale && Matches("hi", "IN") || locale == "44E" && Matches("mr", "IN")
                || locale == "461" && Matches("ne", "NP"))) { return DigitSystem.Devanagari; }
            if (format == "\u09e7" && (locale == BengaliIndiaLocale && Matches("bn", "IN") || locale == BengaliBangladeshLocale && Matches("bn", "BD")))
            { return DigitSystem.Bengali; }
            if (format == "\u0ae7" && locale == "447" && Matches("gu", "IN"))
            { return DigitSystem.Gujarati; }
        }
        context.Unsupported(UnsupportedDigitSystem);
        return DigitSystem.Western;

        bool Matches(string expectedLanguage, string expectedCountry) =>
            string.Equals(language, expectedLanguage, StringComparison.OrdinalIgnoreCase)
            && string.Equals(country, expectedCountry, StringComparison.OrdinalIgnoreCase);

        static bool ArabicTransliterationLocale(string? language, string? country)
        {
            if (language is not null && !language.Equals("ar", StringComparison.OrdinalIgnoreCase)) { return false; }
            if (country is null) { return true; }
            if (country.Length != 2) { return false; }
            Span<char> tag = stackalloc char[5];
            "ar-".AsSpan().CopyTo(tag);
            country.AsSpan().CopyTo(tag[3..]);
            return IsArabicLocale(FixedLocaleId(tag));
        }
    }

    // Check the qualified source before field parsing can report anything after a pending paint.
    private static bool IsBlueFractionField(XmlPart xml) =>
        xml.Reader.IsEmptyElement
        && xml.Reader.GetAttribute("min-integer-digits", Number) == "0"
        && xml.Reader.GetAttribute("min-numerator-digits", Number) == "2"
        && xml.Reader.GetAttribute("min-denominator-digits", Number) == "2"
        && xml.Reader.GetAttribute("max-denominator-value", Number) == "99"
        && xml.Reader.GetAttribute("grouping", Number) is null or "false"
        && xml.Reader.GetAttribute("denominator-value", Number) is null
        && xml.Reader.GetAttribute("max-numerator-digits", Loext) is null or "2"
        && xml.Reader.GetAttribute("zeros-numerator-digits", Loext) is null
        && xml.FirstUnsupportedAttribute(ExtendedFractionAttributes) is null;

    private string ReadFraction(XmlPart xml, bool worksheetUsNumber, bool standalone, bool saudiRedFraction, bool fixedNumeratorSign,
        out bool blankWhole, out (string First, string? Second)? pendingZeroDenominator, out bool grouping,
        out (string First, string? Second)? fixedNumeratorFallback)
    {
        var integers = xml.Reader.GetAttribute("min-integer-digits", Number);
        var minimumIntegers = Integer(integers, 0, 30);
        var numeratorValue = xml.Reader.GetAttribute("min-numerator-digits", Number);
        var denominatorValue = xml.Reader.GetAttribute("min-denominator-digits", Number);
        var numerator = Integer(numeratorValue, 1, 30);
        var denominator = Integer(denominatorValue, 0, 30);
        grouping = Boolean(xml.Reader.GetAttribute("grouping", Number), false);
        var fixedValue = xml.Reader.GetAttribute("denominator-value", Number);
        var maximumValue = xml.Reader.GetAttribute("max-denominator-value", Number);
        var fixedDigits = fixedValue is null ? ReadOnlySpan<char>.Empty : Positive(fixedValue);
        var maximumDigits = maximumValue is null ? ReadOnlySpan<char>.Empty : Positive(maximumValue);
        var maximumNumerator = xml.Reader.GetAttribute("max-numerator-digits", Loext);
        var zeroNumeratorValue = xml.Reader.GetAttribute("zeros-numerator-digits", Loext);
        var zeroDenominatorValue = xml.Reader.GetAttribute("zeros-denominator-digits", Loext);
        var maximumNumeratorDigits = 0;
        var hasMaximumNumerator = maximumNumerator is not null
            && int.TryParse(maximumNumerator, NumberStyles.Integer, CultureInfo.InvariantCulture, out maximumNumeratorDigits);
        var maximumNumeratorMatchesMinimum = hasMaximumNumerator && maximumNumeratorDigits == numerator;
        var worksheetNumerator = !chart && numeratorValue is not null && numerator > 0 && zeroDenominatorValue is null;
        var zeroNumerator = 0;
        var extendedDigits = (maximumNumerator is not null || zeroNumeratorValue is not null) && worksheetNumerator && fixedValue is null
            && maximumDigits.Length is 2 or 3 && maximumDigits.IndexOfAnyExcept('9') < 0
            && denominatorValue is not null && denominator <= maximumDigits.Length
            && (maximumNumerator is null || hasMaximumNumerator && maximumNumeratorDigits >= numerator && maximumNumeratorDigits <= 30)
            && (zeroNumeratorValue is null || int.TryParse(zeroNumeratorValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out zeroNumerator)
                && zeroNumerator >= 0 && zeroNumerator <= numerator);
        var redundantFixedWidth = worksheetNumerator && fixedValue is not null && maximumValue is null
            && maximumNumeratorMatchesMinimum && zeroNumeratorValue is null;
        var redundantSaudiWidth = saudiRedFraction && worksheetNumerator && fixedValue is null && maximumValue == "9"
            && integers is not null && minimumIntegers == 0 && numerator == 1 && denominatorValue is not null && denominator == 1
            && maximumNumeratorMatchesMinimum && zeroNumeratorValue is null && !grouping;
        var alignedFixed = fixedValue == "16" && maximumValue is null && denominatorValue is null && numerator == 2;
        var alignedVariable = fixedValue is null && denominatorValue is not null && numerator is 2 or 3 && denominator == numerator
            && maximumDigits.Length == denominator && maximumDigits.IndexOfAnyExcept('9') < 0;
        blankWhole = worksheetUsNumber && !grouping && minimumIntegers == 2 && numeratorValue is not null
            && (alignedFixed || alignedVariable) && zeroNumeratorValue is null && zeroDenominatorValue is null
            && (maximumNumerator is null || maximumNumeratorMatchesMinimum) && xml.Reader.GetAttribute("max-blank-integer-digits", Loext) == "2"
            && xml.Reader.IsEmptyElement && xml.FirstUnsupportedAttribute(BlankIntegerFractionAttributes) is null;
        var fullZeroDenominator = standalone && zeroDenominatorValue == "2" && fixedValue is null
            && maximumDigits.SequenceEqual("99") && denominator == 2 && numerator == 2 && !grouping
            && integers is not null && minimumIntegers == 0 && zeroNumeratorValue is null
            && (maximumNumerator is null || maximumNumeratorMatchesMinimum) && xml.Reader.IsEmptyElement
            && xml.FirstUnsupportedAttribute(ZeroDenominatorFractionAttributes) is null;
        var zeroFilledFixedNumerator = fixedNumeratorSign && alignedFixed && integers is not null && minimumIntegers == 0
            && numeratorValue is not null && !grouping && maximumNumeratorMatchesMinimum && zeroNumeratorValue == "2"
            && zeroDenominatorValue is null && xml.Reader.IsEmptyElement && xml.FirstUnsupportedAttribute(ExtendedFractionAttributes) is null;
        pendingZeroDenominator = fullZeroDenominator ? DeferredFractionAttributes(xml, "zeros-denominator-digits") : null;
        fixedNumeratorFallback = zeroFilledFixedNumerator ? DeferredFractionAttributes(xml, "zeros-numerator-digits") : null;
        if (!extendedDigits) { zeroNumerator = 0; }
        if (!fullZeroDenominator)
        {
            xml.CheckAttributes(blankWhole ? BlankIntegerFractionAttributes
                : extendedDigits || redundantFixedWidth || redundantSaudiWidth || zeroFilledFixedNumerator ? ExtendedFractionAttributes : FractionAttributes);
        }
        string divisor;
        if (fixedValue is not null)
        {
            // Larger literals can open with a silently changed divisor in Excel.
            if (!int.TryParse(fixedDigits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > 32768)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A fixed fraction denominator exceeds the supported native bound of 32768."); }
            if (denominator > fixedDigits.Length)
            { context.Unsupported("Padding a fixed fraction denominator has no qualified native picture; the unpadded denominator is retained."); }
            divisor = fixedDigits.ToString();
        }
        else
        {
            const string maximumCalcDenominator = "99999999";
            var width = maximumDigits.Length;
            var overpadded = denominator > width;
            if (maximumValue is null && numeratorValue is not null && denominatorValue is not null
                && denominator <= maximumCalcDenominator.Length)
            {
                // Calc derives this picture only when both digit minima were authored, including zero.
                width = Math.Max(1, denominator);
                var fallbackMaximum = maximumCalcDenominator.AsSpan(0, width);
                context.Unsupported($"A variable fraction with explicit digit minima has no maximum denominator. This fraction allows denominators through {fallbackMaximum} in lossy mode.");
            }
            else if (maximumValue is null || maximumDigits.IndexOfAnyExcept('9') >= 0)
            {
                if (width < 1 || width > maximumCalcDenominator.Length)
                {
                    context.Unsupported("Variable fractions require an explicit maximum denominator of 9, 99, 999 or another all-nine integer; this fraction uses General in lossy mode.");
                    return "General";
                }

                var widenedMaximum = maximumCalcDenominator.AsSpan(0, width);
                context.Unsupported(overpadded
                    ? $"Fraction denominator padding of {denominator} exceeds the width of maximum denominator {maximumDigits}. In lossy mode, the padding is limited to {width}, and the fraction allows denominators through {widenedMaximum}."
                    : $"A maximum fraction denominator of {maximumDigits} has no exact native picture. This fraction allows denominators through {widenedMaximum} in lossy mode.");
            }
            else if (width > 30) { Limit(); }
            else if (overpadded)
            {
                // Calc retains its active fraction picture through eight denominator digits.
                if (width > maximumCalcDenominator.Length)
                {
                    context.Unsupported("Fraction denominator padding wider than its maximum has no qualified native picture; this fraction uses General in lossy mode.");
                    return "General";
                }
                context.Unsupported($"Fraction denominator padding of {denominator} exceeds the width of maximum denominator {maximumDigits}. In lossy mode, the padding is limited to {width}.");
            }
            denominator = Math.Min(denominator, width);
            divisor = new string('#', width - denominator) + new string('?', denominator);
        }
        var optionalNumerator = extendedDigits && hasMaximumNumerator ? maximumNumeratorDigits - numerator : 0;
        return (blankWhole ? "?? " : integers is null ? "" : Digits(minimumIntegers, grouping) + " ")
            + (numerator == 0 ? "#" : new string('#', optionalNumerator) + new string('?', numerator - zeroNumerator)
                + new string('0', zeroNumerator)) + "/" + divisor;

        ReadOnlySpan<char> Positive(string source)
        {
            var token = source.AsSpan().Trim(" \t\r\n");
            if (!token.IsEmpty && token[0] == '+') { token = token[1..]; }
            if (token.IsEmpty || token.IndexOfAnyExceptInRange('0', '9') >= 0)
            { context.Invalid("A fraction denominator requires a positive integer."); }
            token = token.TrimStart('0');
            if (token.IsEmpty) { context.Invalid("A fraction denominator must be positive."); }
            return token;
        }
    }

    private static (string First, string? Second)? DeferredFractionAttributes(XmlPart xml, string zeroDigits)
    {
        if (!xml.Reader.MoveToFirstAttribute()) { return null; }
        string? first = null;
        string? second = null;
        do
        {
            if (xml.Reader.NamespaceURI != Loext || (xml.Reader.LocalName != "max-numerator-digits" && xml.Reader.LocalName != zeroDigits))
            { continue; }
            var diagnostic = xml.DescribeUnsupported("Unsupported XML attribute.");
            if (first is null) { first = diagnostic; }
            else { second = diagnostic; }
        } while (xml.Reader.MoveToNextAttribute());
        xml.Reader.MoveToElement();
        return first is null ? null : (first, second);
    }

    private static string Digits(int minimum, bool grouping)
    {
        if (!grouping) { return minimum == 0 ? "#" : new string('0', minimum); }
        if (minimum <= 3) { return "#," + new string('#', 3 - minimum) + new string('0', minimum); }
        var result = new StringBuilder("#,");
        for (var index = 0; index < minimum; index++)
        {
            if (index != 0 && (minimum - index) % 3 == 0) { result.Append(','); }
            result.Append('0');
        }
        return result.ToString();
    }

    private static string EngineeringMantissa(int interval, int minimum, bool grouping)
    {
        var digits = new StringBuilder();
        if (minimum > interval)
        {
            // Quoted padding does not change the number of slots that select the exponent.
            digits.Append('"').Append('0', minimum - interval).Append('"');
        }
        for (var index = 0; index < interval; index++)
        {
            if (grouping && index > 0 && (interval - index) % 3 == 0) { digits.Append(','); }
            digits.Append(index < interval - minimum ? '#' : '0');
        }
        return digits.ToString();
    }

    private FormatLocale ReadLocale(XmlReader reader, bool angolanNumeric)
    {
        const string whitespace = " \t\r\n";
        if (reader.GetAttribute("rfc-language-tag", Number) is { } explicitTag)
        {
            // An explicit tag defines the locale. The other attributes may carry legacy fallbacks.
            var tag = explicitTag.AsSpan().Trim(whitespace);
            if (!OdfLexical.IsLanguageTag(tag)) { context.Invalid("A number-format language tag is invalid."); }
            return FindLocale(tag, angolanNumeric);
        }

        var language = reader.GetAttribute("language", Number);
        var script = reader.GetAttribute("script", Number);
        var country = reader.GetAttribute("country", Number);
        if (language is null && script is null && country is null) { return default; }

        var languageCode = language.AsSpan().Trim(whitespace);
        var scriptCode = script.AsSpan().Trim(whitespace);
        var countryCode = country.AsSpan().Trim(whitespace);
        if (language is not null && !Letters(languageCode, 2)
            || country is not null && !Letters(countryCode, 2)
            || script is not null && !Letters(scriptCode, 4)) { return UnsupportedLocale(); }
        if (script is null
            && (language is null || languageCode.Equals("en", StringComparison.OrdinalIgnoreCase))
            && (country is null || countryCode.Equals("us", StringComparison.OrdinalIgnoreCase))) { return new(UsEnglishLocale, null); }
        if (language is null || country is null) { return UnsupportedLocale(); }

        Span<char> key = stackalloc char[10];
        languageCode.CopyTo(key);
        key[2] = '-';
        var regionOffset = 3;
        if (script is not null)
        {
            scriptCode.CopyTo(key[3..]);
            key[7] = '-';
            regionOffset = 8;
        }
        countryCode.CopyTo(key[regionOffset..]);
        return FindLocale(key[..(regionOffset + 2)], angolanNumeric);

        static bool Letters(ReadOnlySpan<char> code, int length)
        {
            if (code.Length != length) { return false; }
            foreach (var c in code) { if (!char.IsAsciiLetter(c)) { return false; } }
            return true;
        }
    }

    private FormatLocale FindLocale(ReadOnlySpan<char> tag, bool angolanNumeric)
    {
        if (FixedLocaleId(tag) is { } id) { return new(id, null); }
        // These named locales use the corresponding fixed regional language in readers without formatCode16.
        if (tag.Equals("fr-DZ", StringComparison.OrdinalIgnoreCase)) { return new("40C", "fr-DZ"); }
        if (tag.Equals("sw-TZ", StringComparison.OrdinalIgnoreCase)) { return new("441", "sw-TZ"); }
        if (tag.Equals("gsw-CH", StringComparison.OrdinalIgnoreCase)) { return new("807", "gsw-CH"); }
        // These tags use the worksheet format extension. Chart format codes need a fixed locale.
        if (!chart)
        {
            if (tag.Equals("en-KE", StringComparison.OrdinalIgnoreCase)) { return new("809", "en-KE"); }
            if (tag.Equals("ca-AD", StringComparison.OrdinalIgnoreCase)) { return new("403", "ca-AD"); }
            // Only ungrouped numeric captions match in the standard Portuguese fallback.
            if (angolanNumeric && tag.Equals(AngolanPortugueseTag, StringComparison.OrdinalIgnoreCase))
            { return new("816", AngolanPortugueseTag); }
        }
        return UnsupportedLocale();
    }

    private FormatLocale UnsupportedLocale()
    {
        context.Unsupported("This number-format locale has no preservation mapping; en-US formatting is retained in lossy mode.");
        return new(UsEnglishLocale, null);
    }

    private static string? FixedLocaleId(ReadOnlySpan<char> tag)
    {
        // Fixed MS-LCID identities, independent of host culture or ICU.
        Span<char> lower = stackalloc char[14];
        if (tag.Length > lower.Length) { return null; }
        tag.ToLowerInvariant(lower);
        return lower[..tag.Length] switch
        {
            "ar-ae" => "3801",
            "ar-bh" => "3C01",
            "ar-dz" => "1401",
            "ar-eg" => "C01",
            "ar-iq" => "801",
            "ar-jo" => "2C01",
            "ar-kw" => "3401",
            "ar-lb" => "3001",
            "ar-ly" => "1001",
            "ar-ma" => "1801",
            "ar-om" => "2001",
            "ar-qa" => "4001",
            "ar-sa" => "401",
            "ar-sy" => "2801",
            "ar-tn" => "1C01",
            "ar-ye" => "2401",
            "az-az" or "az-latn-az" => "42C",
            "az-cyrl-az" => "82C",
            "be-by" => "423",
            "bg-bg" => "402",
            "bs-cyrl-ba" => "201A",
            "bs-latn-ba" => "141A",
            "ca-es" => "403",
            "ca-es-valencia" => "803",
            "cs-cz" => CzechLocale,
            "el-gr" => "408",
            "en-us" => UsEnglishLocale,
            "en-gb" => BritishEnglishLocale,
            "en-au" => AustralianEnglishLocale,
            "en-ca" => CanadianEnglishLocale,
            "en-nz" => "1409",
            "en-ie" => IrishEnglishLocale,
            "en-za" => SouthAfricanEnglishLocale,
            "en-jm" => "2009",
            "en-bz" => "2809",
            "en-tt" => "2C09",
            "en-zw" => "3009",
            "en-ph" => "3409",
            "en-hk" => "3C09",
            "en-in" => "4009",
            "en-my" => "4409",
            "fr-029" => "1C0C",
            "fr-be" => "80C",
            "fr-ca" => CanadianFrenchLocale,
            "fr-cd" => "240C",
            "fr-ch" => "100C",
            "fr-ci" => "300C",
            "fr-cm" => "2C0C",
            "fr-fr" => FrenchLocale,
            "fr-ht" => "3C0C",
            "fr-lu" => "140C",
            "fr-ma" => "380C",
            "fr-mc" => "180C",
            "fr-ml" => "340C",
            "fr-re" => "200C",
            "fr-sn" => "280C",
            "de-at" => AustrianGermanLocale,
            "de-ch" => SwissGermanLocale,
            "de-de" => GermanLocale,
            "de-li" => "1407",
            "de-lu" => "1007",
            "es-419" => "580A",
            "es-ar" => ArgentineSpanishLocale,
            "es-bo" => "400A",
            "es-cl" => ChileanSpanishLocale,
            "es-co" => "240A",
            "es-cr" => "140A",
            "es-cu" => "5C0A",
            "es-do" => "1C0A",
            "es-ec" => "300A",
            "es-es" => SpanishLocale,
            "es-gt" => "100A",
            "es-hn" => "480A",
            "es-mx" => MexicanSpanishLocale,
            "es-ni" => "4C0A",
            "es-pa" => "180A",
            "es-pe" => "280A",
            "es-pr" => "500A",
            "es-py" => "3C0A",
            "es-sv" => "440A",
            "es-us" => "540A",
            "es-uy" => "380A",
            "es-ve" => "200A",
            "et-ee" => "425",
            "eu-es" => "42D",
            "gl-es" => "456",
            "hr-ba" => "101A",
            "hr-hr" => "41A",
            "he-il" => HebrewLocale,
            "hu-hu" => "40E",
            "hy-am" => "42B",
            "it-it" => ItalianLocale,
            "it-ch" => "810",
            "ja-jp" => JapaneseLocale,
            "ka-ge" => "437",
            "ko-kr" => KoreanLocale,
            "lt-lt" => "427",
            "lv-lv" => "426",
            "mk-mk" => "42F",
            "nl-be" => "813",
            "nl-nl" => NetherlandsDutchLocale,
            "pl-pl" => PolishLocale,
            "pt-br" => BrazilianPortugueseLocale,
            "pt-pt" => "816",
            "ro-md" => "818",
            "ro-ro" => "418",
            "ru-md" => "819",
            "ru-ru" => RussianLocale,
            "da-dk" => DanishLocale,
            "fi-fi" => "40B",
            "fo-fo" => "438",
            "is-is" => "40F",
            "nb-no" => NorwegianBokmalLocale,
            "nn-no" => "814",
            "sk-sk" => "41B",
            "sl-si" => "424",
            "sq-al" => "41C",
            "sr-cyrl-ba" => "1C1A",
            "sr-cyrl-me" => "301A",
            "sr-cyrl-rs" => "281A",
            "sr-latn-ba" => "181A",
            "sr-latn-me" => "2C1A",
            "sr-latn-rs" => "241A",
            "sv-fi" => "81D",
            "sv-se" => SwedishLocale,
            "th-th" => ThaiLocale,
            "tr-tr" => TurkishLocale,
            "uk-ua" => "422",
            "bn-bd" => "845",
            "bn-in" => "445",
            "gu-in" => "447",
            "hi-in" => "439",
            "id-id" => IndonesianLocale,
            "km-kh" => "453",
            "kn-in" => "44B",
            "lo-la" => "454",
            "ml-in" => "44C",
            "mr-in" => "44E",
            "ms-my" => MalayLocale,
            "my-mm" => MyanmarLocale,
            "ne-np" => "461",
            "or-in" => "448",
            "pa-in" => "446",
            "ta-in" => "449",
            "te-in" => "44A",
            "ur-pk" => "420",
            "vi-vn" => VietnameseLocale,
            "zh-cn" or "zh-hans-cn" => MainlandChineseLocale,
            "zh-hk" or "zh-hant-hk" => "C04",
            "zh-mo" or "zh-hant-mo" => "1404",
            "zh-sg" or "zh-hans-sg" => "1004",
            "zh-tw" or "zh-hant-tw" => TaiwaneseLocale,
            "af-za" => "436",
            "am-et" => "45E",
            "arn-cl" => "47A",
            "as-in" => "44D",
            "ba-ru" => "46D",
            "bo-cn" => "451",
            "br-fr" => "47E",
            "chr-cher-us" => "45C",
            "co-fr" => "483",
            "cy-gb" => "452",
            "dsb-de" => "82E",
            "dv-mv" => "465",
            "dz-bt" => "C51",
            "en-029" => "2409",
            "en-ae" => "4C09",
            "en-sg" => "4809",
            "fa-ir" => PersianLocale,
            "ff-latn-ng" or "ff-ng" => "467",
            "ff-latn-sn" => "867",
            "fil-ph" => "464",
            "fy-nl" => "462",
            "ga-ie" => "83C",
            "gd-gb" => "491",
            "gn-py" => "474",
            "gsw-fr" => "484",
            "ha-latn-ng" => "468",
            "haw-us" => "475",
            "hsb-de" => "42E",
            "ig-ng" => "470",
            "ii-cn" => "478",
            "iu-cans-ca" => "45D",
            "iu-latn-ca" => "85D",
            "kk-kz" => "43F",
            "kl-gl" => "46F",
            "kok-in" => "457",
            "kr-latn-ng" => "471",
            "ks-deva-in" => "860",
            "ku-arab-iq" => "492",
            "ky-kg" => "440",
            "la-va" => "476",
            "lb-lu" => "46E",
            "mi-nz" => "481",
            "mn-mn" => "450",
            "mn-mong-cn" => "850",
            "mn-mong-mn" => "C50",
            "moh-ca" => "47C",
            "ms-bn" => "83E",
            "mt-mt" => "43A",
            "ne-in" => "861",
            "nso-za" => "46C",
            "oc-fr" => "482",
            "om-et" => "472",
            "pa-arab-pk" => "846",
            "prs-af" => "48C",
            "ps-af" => "463",
            "quc-latn-gt" => "486",
            "quz-bo" => "46B",
            "quz-ec" => "86B",
            "quz-pe" => "C6B",
            "rm-ch" => "417",
            "rw-rw" => "487",
            "sa-in" => "44F",
            "sah-ru" => "485",
            "sd-arab-pk" => "859",
            "se-fi" => "C3B",
            "se-no" => "43B",
            "se-se" => "83B",
            "si-lk" => "45B",
            "sma-no" => "183B",
            "sma-se" => "1C3B",
            "smj-no" => "103B",
            "smj-se" => "143B",
            "smn-fi" => "243B",
            "sms-fi" => "203B",
            "so-so" => "477",
            "sr-cyrl-cs" => "C1A",
            "sr-latn-cs" => "81A",
            "st-za" => "430",
            "sw-ke" => "441",
            "syr-sy" => "45A",
            "ta-lk" => "849",
            "tg-cyrl-tj" => "428",
            "ti-er" => "873",
            "ti-et" => "473",
            "tk-tm" => "442",
            "tn-bw" => "832",
            "tn-za" => "432",
            "ts-za" => "431",
            "tt-ru" => "444",
            "tzm-arab-ma" => "45F",
            "tzm-latn-dz" => "85F",
            "ug-cn" => "480",
            "ur-in" => "820",
            "uz-cyrl-uz" => "843",
            "uz-latn-uz" => "443",
            "ve-za" => "433",
            "wo-sn" => "488",
            "xh-za" => "434",
            "yi-001" => "43D",
            "yo-ng" => "46A",
            "zu-za" => "435",
            _ => null
        };
    }

    private bool InvalidStyle() { context.Invalid("A number-field style must be short or long."); return false; }
    private bool Boolean(string? value, bool fallback)
    {
        if (value is null) { return fallback; }
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var result)) { context.Invalid("A number-format boolean is invalid."); }
        return result;
    }
    private int Integer(string? value, int fallback, int maximum)
    {
        if (value is null) { return fallback; }
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < 0) { context.Invalid("A number-format digit count is invalid."); }
        if (number > maximum) { Limit(); }
        return number;
    }
    private async Task<string> ReadTextAsync(XmlPart xml)
    {
        var text = new StringBuilder();
        if (xml.Reader.IsEmptyElement) { return ""; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return text.ToString(); }
            if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
            {
                int count;
                while ((count = await xml.ReadTextChunkAsync().ConfigureAwait(false)) != 0)
                {
                    if (count > 255 - text.Length) { Limit(); }
                    text.Append(xml.TextChunk(count));
                }
            }
            else if (xml.Reader.NodeType == XmlNodeType.Element) { context.Invalid("Number-format literal text cannot contain elements."); }
        }
        return text.ToString();
    }
    private async Task EmptyAsync(XmlPart xml)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Reader.NodeType == XmlNodeType.Element)
            {
                context.Unsupported("Embedded number-format fields have no preservation mapping.");
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a number-format field."); }
        }
    }
    private void Limit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The number format exceeds a supported XLSX digit or 255-character bound.");
}
