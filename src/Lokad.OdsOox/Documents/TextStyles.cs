using System.Globalization;

namespace Lokad.OdsOox;

// A present value with no color explicitly clears inherited shading.
internal readonly record struct WordBackground(string? Color);
internal readonly record struct WordParagraphMark(WordRunFormat Font, bool Authored);
internal enum WordFontRelief { None, Embossed, Engraved }
[Flags]
internal enum WordLabelScripts { None = 0, Latin = 1, Asian = 2, Complex = 4 }

internal sealed record WordRunFormat
{
    public string? Font { get; init; }
    public string? AsianFont { get; init; }
    public string? ComplexFont { get; init; }
    public OdtFontSize? Size { get; init; }
    public OdtFontSize? AsianSize { get; init; }
    public OdtFontSize? ComplexSize { get; init; }
    public bool? Bold { get; init; }
    public bool? AsianBold { get; init; }
    public bool? ComplexBold { get; init; }
    public bool? Italic { get; init; }
    public bool? AsianItalic { get; init; }
    public bool? ComplexItalic { get; init; }
    public WordStrikethrough Strike { get; init; }
    public bool? SmallCaps { get; init; }
    public OdtTextTransform? TextTransform { get; init; }
    public WordFontRelief? Relief { get; init; }
    public bool? Outline { get; init; }
    public OdtTextShadow? Shadow { get; init; }
    public WordEmphasis? AsianEmphasis { get; init; }
    public WordEmphasis? Emphasis { get; init; }
    public bool? Kerning { get; init; }
    public int? CharacterSpacing { get; init; }
    public OdtTextPosition? Position { get; init; }
    public OdtTextCombination Combination { get; init; }
    public string? Color { get; init; }
    public bool? AutomaticColor { get; init; }
    public int? Opacity { get; init; }
    public bool HasUnboundOpacity => Opacity is not null && Color is null && AutomaticColor is null;
    public WordBackground? Background { get; init; }
    public TextLanguage LatinLanguage { get; init; }
    public TextLanguage AsianLanguage { get; init; }
    public TextLanguage ComplexLanguage { get; init; }
    public long Characters => (long)(Font?.Length ?? 0) + (AsianFont?.Length ?? 0) + (ComplexFont?.Length ?? 0)
        + LatinLanguage.Characters + AsianLanguage.Characters + ComplexLanguage.Characters + (Background?.Color?.Length ?? 0) + (Shadow?.Color?.Length ?? 0)
        + (Underline.Color?.Length ?? 0);
    public void ValidateLanguages(ConversionContext context)
    { LatinLanguage.ValidateActive(context); AsianLanguage.ValidateActive(context); ComplexLanguage.ValidateActive(context); }
    public bool? Hidden { get; init; }
    public WordUnderline Underline { get; init; }
    public bool HasRelativeSizes => Size is { Relative: true } || AsianSize is { Relative: true } || ComplexSize is { Relative: true };
    public bool HasAsianFormatting => AsianSize is not null || AsianBold is not null || AsianItalic is not null || AsianEmphasis is not null;
    public bool HasComplexFormatting => ComplexFont is not null || ComplexSize is not null || ComplexBold is not null
        || ComplexItalic is not null || ComplexLanguage.Value is not null;
    private bool NeedsAsianMetrics => (AsianSize ?? Size)?.HalfPoints != Size?.HalfPoints || (AsianBold ?? Bold) != Bold || (AsianItalic ?? Italic) != Italic;
    private bool NeedsAsianEmphasis => AsianEmphasis is not (null or WordEmphasis.None) && AsianEmphasis != Emphasis;
    public bool NeedsAsianFormatting => NeedsAsianMetrics || NeedsAsianEmphasis;
    public WordRunFormat ForAsian() => this with { Size = AsianSize ?? Size, Bold = AsianBold ?? Bold, Italic = AsianItalic ?? Italic, Emphasis = AsianEmphasis ?? Emphasis };
    public bool NeedsComplexPosition => Position is { UsesFontBasis: true } && (ComplexSize ?? Size)?.Value != Size?.Value;
    public WordRunFormat ForComplexPosition() => this with { Size = ComplexSize ?? Size };
    public WordRunFormat WithoutGlyphEffects() => Relief is null && Outline is null && TextTransform is null && Shadow is null ? this
        : this with { Relief = null, Outline = null, TextTransform = null, Shadow = null };
    public WordRunFormat ForTextCase(ReadOnlySpan<char> text, ConversionContext context)
    {
        if (TextTransform is null or OdtTextTransform.None) { return this; }
        var loss = (TextTransform, SmallCaps) switch
        {
            (_, true) => "Active text transformation with small caps has undefined display in ODF. Small caps and stored characters are retained.",
            (OdtTextTransform.Lowercase, _) => "Lowercase display requires a transformation without an editable Word run mapping. Stored characters are retained.",
            (OdtTextTransform.Capitalize, _) => "Capitalized display requires a transformation without an editable Word run mapping. Stored characters are retained.",
            _ => WordTextCase.UppercaseLoss(text, LatinLanguage.Value, context.CancellationToken)
        };
        if (loss is null) { return this; }
        context.Unsupported(loss);
        return this with { TextTransform = null };
    }
    // A relative character-style placement cannot be compiled before its use-site
    // font is known. Every actual run emits the resolved placement directly.
    public WordRunFormat ForStyle()
    {
        var format = Size is null && Position is { NeedsFont: true } ? this with { Position = null } : this;
        // A native fill also selects its color. Bind color-dependent opacity at actual use sites.
        return format.HasUnboundOpacity ? format with { Opacity = null } : format;
    }
    public WordLabelScripts ScriptsForLabel(string text, ConversionContext context)
    {
        var result = WordLabelScripts.None;
        if (!NeedsAsianFormatting && !NeedsComplexPosition) { return result; }
        var previous = TextScript.Latin;
        foreach (var rune in text.EnumerateRunes())
        {
            context.CancellationToken.ThrowIfCancellationRequested(); previous = OdfTextScript.Advance(rune, previous);
            result |= previous switch { TextScript.Asian => WordLabelScripts.Asian, TextScript.Complex => WordLabelScripts.Complex, _ => WordLabelScripts.Latin };
        }
        return result;
    }
    public WordRunFormat ForLabel(string text, ConversionContext context)
        => ForLabel(ScriptsForLabel(text, context), context).ForTextCase(text, context);
    public WordRunFormat ForLabel(WordLabelScripts scripts, ConversionContext context)
    {
        if (Combination.Active.Mode is not null)
        { context.Unsupported("Text combining has no native mapping for a generated label; the label is retained."); }
        if (!NeedsAsianFormatting && !NeedsComplexPosition) { return this; }
        var latin = (scripts & WordLabelScripts.Latin) != 0; var asian = (scripts & WordLabelScripts.Asian) != 0; var complex = (scripts & WordLabelScripts.Complex) != 0;
        var mixedEmphasis = NeedsAsianEmphasis && asian && (latin || complex);
        if (NeedsAsianMetrics && latin && asian)
        {
            context.Unsupported("Different East Asian and Latin metrics within one native label require loss permission; Latin metrics are retained.");
            if (mixedEmphasis) { EmphasisLoss(); }
            return this;
        }
        if (Position is { UsesFontBasis: true } && complex
            && ((latin && (ComplexSize ?? Size)?.Value != Size?.Value)
                || (asian && (ComplexSize ?? Size)?.Value != (AsianSize ?? Size)?.Value)))
        {
            context.Unsupported("Different script-relative baseline offsets within one native label require loss permission; the Latin offset is retained.");
            if (mixedEmphasis) { EmphasisLoss(); }
            return this;
        }
        if (mixedEmphasis) { EmphasisLoss(); return this; }
        return asian ? ForAsian() : complex && NeedsComplexPosition ? ForComplexPosition() : this;
        void EmphasisLoss() => context.Unsupported("East Asian-only emphasis cannot be selected separately within one mixed-script native label; emphasis is omitted.");
    }
    public WordRunFormat Overlay(WordRunFormat child) => new()
    {
        Font = child.Font ?? Font, AsianFont = child.AsianFont ?? AsianFont, ComplexFont = child.ComplexFont ?? ComplexFont,
        Size = child.Size ?? Size, AsianSize = child.AsianSize ?? AsianSize, ComplexSize = child.ComplexSize ?? ComplexSize,
        Bold = child.Bold ?? Bold, AsianBold = child.AsianBold ?? AsianBold, ComplexBold = child.ComplexBold ?? ComplexBold,
        Italic = child.Italic ?? Italic, AsianItalic = child.AsianItalic ?? AsianItalic, ComplexItalic = child.ComplexItalic ?? ComplexItalic,
        Strike = Strike.Overlay(child.Strike),
        SmallCaps = child.SmallCaps ?? SmallCaps, TextTransform = child.TextTransform ?? TextTransform,
        Relief = child.Relief ?? Relief, Outline = child.Outline ?? Outline, Shadow = child.Shadow ?? Shadow,
        AsianEmphasis = child.AsianEmphasis ?? AsianEmphasis, Emphasis = child.Emphasis ?? Emphasis,
        Kerning = child.Kerning ?? Kerning, CharacterSpacing = child.CharacterSpacing ?? CharacterSpacing,
        Position = child.Position ?? Position, Combination = Combination.Overlay(child.Combination),
        Color = child.Color ?? Color, AutomaticColor = child.AutomaticColor ?? (child.Color is null ? AutomaticColor : false),
        Opacity = child.Opacity ?? Opacity,
        Background = child.Background ?? Background, LatinLanguage = LatinLanguage.Overlay(child.LatinLanguage),
        AsianLanguage = AsianLanguage.Overlay(child.AsianLanguage), ComplexLanguage = ComplexLanguage.Overlay(child.ComplexLanguage),
        Hidden = child.Hidden ?? Hidden, Underline = Underline.Overlay(child.Underline)
    };
}

internal enum WordLineSpacingRule { Auto, Exact, AtLeast }
internal readonly record struct WordLineSpacing(int Value, WordLineSpacingRule Rule)
{
    // Writer rounds a proportional source line height to a whole percent for trailing spacing.
    public int RoundedPercent { get; init; }
    public bool HasCompetingLeading { get; init; }
}
internal enum ParagraphDirection { LeftToRight, RightToLeft, ContainingLayout }
internal readonly record struct WordTabStop(int Position, string Alignment, string Leader, string? Delimiter);
internal readonly record struct WordHyphenationBoundary(bool Allow, bool MoveLine);
internal readonly record struct WordHyphenation(bool? Enabled, int? ConsecutiveLineLimit, bool? DoNotCaps, int? Zone, bool? Keep, string? KeepScope, bool? KeepLine)
{
    public WordHyphenation Overlay(WordHyphenation child) => new(child.Enabled ?? Enabled,
        child.ConsecutiveLineLimit ?? ConsecutiveLineLimit, child.DoNotCaps ?? DoNotCaps, child.Zone ?? Zone,
        child.Keep ?? Keep, child.KeepScope ?? KeepScope, child.KeepLine ?? KeepLine);
}

internal sealed record WordParagraphFormat
{
    public WordBackground? Background { get; init; }
    public WordParagraphBorders? Borders { get; init; }
    public int LeadingIndent(WordListParagraph? list, bool sourceTabs, ConversionContext context)
    {
        var leading = (sourceTabs ? list?.SourceTabIndent : null) ?? Left ?? list?.Layout.Left ?? 0;
        return WordParagraphBorders.AddInset(leading, 0, Borders?.LeftInset(Direction) ?? 0, 0, context).GetValueOrDefault();
    }
    public IReadOnlyList<WordTabStop>? Tabs { get; init; }
    public bool? AutoSpace { get; init; }
    public bool? ForbiddenLineBreaks { get; init; }
    public bool? HangingPunctuation { get; init; }
    public WordHyphenation Hyphenation { get; init; }
    public ParagraphDirection? Direction { get; init; }
    public WordLineSpacing? LineSpacing { get; init; }
    public bool? SnapToGrid { get; init; }
    public bool? ContextualSpacing { get; init; }
    public byte? Orphans { get; init; }
    public byte? Widows { get; init; }
    public bool? SuppressLineNumbers { get; init; }
    public int? OutlineLevel { get; init; }
    public bool? KeepNext { get; init; }
    public bool? KeepLines { get; init; }
    public string? BreakBefore { get; init; }
    public string? BreakAfter { get; init; }
    public int? PageNumber { get; init; }
    public string? Alignment { get; init; }
    public bool HasLogicalAlignment => Alignment is "start" or "end";
    public string? GlyphAlignment { get; init; }
    public int? Before { get; init; }
    public int? After { get; init; }
    public int? Left { get; init; }
    public int? Right { get; init; }
    public int? FirstLine { get; init; }
    public bool? AutomaticFirstLineIndent { get; init; }
    public WordParagraphFormat Overlay(WordParagraphFormat child) => new()
    {
        Background = child.Background ?? Background,
        Borders = child.Borders is null ? Borders : Borders?.Overlay(child.Borders) ?? child.Borders,
        Tabs = child.Tabs ?? Tabs,
        AutoSpace = child.AutoSpace ?? AutoSpace,
        ForbiddenLineBreaks = child.ForbiddenLineBreaks ?? ForbiddenLineBreaks,
        HangingPunctuation = child.HangingPunctuation ?? HangingPunctuation,
        Hyphenation = Hyphenation.Overlay(child.Hyphenation),
        Direction = child.Direction ?? Direction,
        LineSpacing = child.LineSpacing ?? LineSpacing,
        SnapToGrid = child.SnapToGrid ?? SnapToGrid,
        ContextualSpacing = child.ContextualSpacing ?? ContextualSpacing,
        Orphans = child.Orphans ?? Orphans, Widows = child.Widows ?? Widows,
        SuppressLineNumbers = child.SuppressLineNumbers ?? SuppressLineNumbers,
        Alignment = child.Alignment ?? Alignment, GlyphAlignment = child.GlyphAlignment ?? GlyphAlignment,
        Before = child.Before ?? Before, After = child.After ?? After,
        Left = child.Left ?? Left, Right = child.Right ?? Right, FirstLine = child.FirstLine ?? FirstLine,
        AutomaticFirstLineIndent = child.AutomaticFirstLineIndent ?? AutomaticFirstLineIndent,
        OutlineLevel = child.OutlineLevel ?? OutlineLevel, KeepNext = child.KeepNext ?? KeepNext, KeepLines = child.KeepLines ?? KeepLines,
        BreakBefore = child.BreakBefore ?? BreakBefore, BreakAfter = child.BreakAfter ?? BreakAfter, PageNumber = child.PageNumber ?? PageNumber
    };

    public bool? PaginationControl(ConversionContext context)
    {
        if (Orphans is null && Widows is null) { return null; }
        // XSL/ODF defaults are two lines. DOCX exposes one paired switch, so
        // independent one-sided constraints cannot be represented by this flag.
        var first = (Orphans ?? 2) == 2; var last = (Widows ?? 2) == 2;
        if (first == last) { return first; }
        context.Unsupported("Independent widow and orphan limits have no single native flag; inherited native control is retained.");
        return null;
    }
}

internal enum RubyPlacement { Above, Below, InterCharacter }

internal sealed record WordStyleFormat(WordRunFormat Run, WordParagraphFormat Paragraph)
{
    public void ValidateTabDelimiters(ConversionContext context)
    {
        if (Paragraph.Tabs is null) { return; }
        foreach (var tab in Paragraph.Tabs)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (tab.Alignment == "decimal" && !HasNativeTabDelimiter(tab))
            { context.Unsupported("Character-aligned tabs outside an explicit dot/en-US context have no qualified native delimiter; native decimal alignment is retained."); }
        }
    }
    public bool HasNativeTabDelimiter(WordTabStop tab) => tab.Delimiter == "."
        && string.Equals(Run.LatinLanguage.Value, "en-US", StringComparison.OrdinalIgnoreCase);

    public TextStyleReference? ListStyle { get; init; }
    public int? DefaultOutline { get; init; }
    public int? NativeOutlineLevel => DefaultOutline is { } level ? (level == 0 ? 9 : level - 1) : Paragraph.OutlineLevel;
    public string? MasterPage { get; init; }
    public string? RubyAlignment { get; init; }
    public RubyPlacement? RubyPosition { get; init; }
    public bool ControlsLayout => MasterPage is not null || Paragraph.PageNumber is not null
        || Paragraph.BreakBefore is "page" or "column" || Paragraph.BreakAfter is "page" or "column";
    public static WordStyleFormat Empty { get; } = new(new(), new());
    public WordStyleFormat Overlay(WordStyleFormat child) => new(Run.Overlay(child.Run), Paragraph.Overlay(child.Paragraph))
    {
        ListStyle = child.ListStyle ?? ListStyle, DefaultOutline = child.DefaultOutline ?? DefaultOutline, MasterPage = child.MasterPage ?? MasterPage,
        RubyAlignment = child.RubyAlignment ?? RubyAlignment, RubyPosition = child.RubyPosition ?? RubyPosition
    };
}

internal sealed record TextStyleReference(bool StylesDocument, string Name);
internal enum TextStyleScope { Named, ContentAutomatic, StylesAutomatic }
internal enum TextStyleFamily { Character, Paragraph, Ruby }
internal enum StyleIndentOwnership { Materialized, NamedRoot, NamedChild, Automatic, AutomaticMarginPair }
internal enum NamedAlignmentUse { None, Alignment, AlignmentWithLocalDirection, AlignmentAndContextualSpacing, AlignmentAndIndents, AlignmentIndentsAndDirection }
internal enum NamedAlignmentOverrides { None, LeftReset, Other }
internal enum NamedAlignmentGraph { None, Declared, Used }
internal enum NamedAlignmentPath : byte { None, Owner, Child, Descendant }
internal enum NamedBridgedTabUse : byte { Cell, ExistingNote, FutureNote }
[Flags]
internal enum NamedTabChildIndent : byte { None = 0, FirstLine = 1, Trailing = 2 }
internal readonly record struct TextStyleKey(TextStyleFamily Family, TextStyleScope Scope, string Name)
{
    public bool Paragraph => Family == TextStyleFamily.Paragraph;
}
internal readonly record struct TextFontAliases(string? Latin, string? Asian, string? Complex)
{
    public bool Any => Latin is not null || Asian is not null || Complex is not null;
    public long Characters => (long)(Latin?.Length ?? 0) + (Asian?.Length ?? 0) + (Complex?.Length ?? 0);
}
internal sealed class TextStyleDefinition(TextStyleKey key, string? parent, string? next, string displayName,
    WordStyleFormat patch, TextFontAliases fontAliases, bool stylesDocument, string id, string part,
    bool authorsOnlyTopMargin, bool authorsHalfToSingleLineHeight, StyleIndentOwnership indentOwnership, bool authorsPairedMarginsWithContextualReset,
    bool authorsPairedMarginsWithLocalDirection, bool plainNamedLineChild)
{
    public TextStyleKey Key { get; } = key;
    public string? Parent { get; } = parent;
    public string? Next { get; } = next;
    public string DisplayName { get; } = displayName;
    public WordStyleFormat Patch { get; } = patch;
    public TextFontAliases FontAliases { get; } = fontAliases;
    public bool StylesDocument { get; } = stylesDocument;
    public string Id { get; } = id;
    public string Part { get; } = part;
    public bool AuthorsOnlyTopMargin { get; } = authorsOnlyTopMargin;
    public bool AuthorsPairedMarginsWithContextualReset { get; } = authorsPairedMarginsWithContextualReset;
    public bool AuthorsPairedMarginsWithLocalDirection { get; } = authorsPairedMarginsWithLocalDirection;
    public bool AuthorsPairedMarginsForAlignment => AuthorsPairedMarginsWithContextualReset || AuthorsPairedMarginsWithLocalDirection;
    public bool AuthorsHalfToSingleLineHeight { get; } = authorsHalfToSingleLineHeight;
    public bool AuthorsInheritableLineHeight => Key.Scope == TextStyleScope.Named
        && (AuthorsHalfToSingleLineHeight
            || Patch.Paragraph.LineSpacing is { Rule: WordLineSpacingRule.Exact } or { Rule: WordLineSpacingRule.Auto, Value: > 240 });
    public bool PlainNamedLineChild { get; } = plainNamedLineChild;
    public bool HasNamedFixedLineChain { get; set; }
    public bool InheritsNamedLine { get; set; }
    public TextStyleDefinition? NamedKeepOwner { get; set; }
    public bool HasNamedKeepOverride { get; set; }
    public bool UsesInheritedNamedKeep { get; set; }
    public TextStyleDefinition? NamedKeepLinesOwner { get; set; }
    public bool HasNamedKeepLinesOverride { get; set; }
    public bool HasPlainNamedKeepLinesChild { get; set; }
    public bool UsesInheritedNamedKeepLines { get; set; }
    public bool FollowsNamedPagination => Patch == WordStyleFormat.Empty
        || Patch.Paragraph.Left is > 0 and { } left
            && Patch == WordStyleFormat.Empty with { Paragraph = new() { Left = left } };
    public TextStyleDefinition? NamedKeepPathAncestor { get; set; }
    public bool NamedKeepPathHasLeftIndent { get; set; }
    public bool UsesNamedKeepPathIndents { get; set; }
    public bool IsUsedByNonemptyNamedBodyParagraph { get; set; }
    public TextStyleDefinition? NearestFormattedNamedParagraph { get; set; }
    public TextStyleDefinition? ObservedWidowControlOwner { get; set; }
    public bool HasDerivedParagraphStyle { get; set; }
    public TextStyleDefinition? ContextualNextSource { get; set; }
    public bool HasMultipleContextualNextSources { get; set; }
    public bool RequiresLocalContextualParagraphAlias { get; set; }
    public bool RequiresContextualParagraphAlias => RequiresLocalContextualParagraphAlias || ContextualNextSource is not null;
    public bool UsesIndependentAuthoredContextualSpacing { get; set; }
    public bool UsesNamedContextualNextGeometry { get; set; }
    public bool HasContextualNextDirectBodyUse { get; set; }
    public bool HasShareableContextualSibling { get; set; }
    public bool HasContextualResetSibling { get; set; }
    public bool IsUsedByBodyParagraph { get; set; }
    public bool HasIncompatibleWidowContextualGroup { get; set; }
    public bool UsesInheritedNamedLatinSize { get; set; }
    public bool UsesInheritedNoteParagraphPaint { get; set; }
    public bool UsesPlainOpaqueCharacterPaint { get; set; }
    public bool UsesInheritedNoteParagraphIndents { get; set; }
    public bool UsesInheritedNamedGridSnap { get; set; }
    public TextStyleDefinition? NamedAlignmentOwner { get; set; }
    public bool HasPlainNamedRightAlignmentChain { get; set; }
    public NamedAlignmentOverrides AlignmentOverrides { get; set; }
    public bool HasNamedAlignmentSpacingChild { get; set; }
    public bool HasPlainNamedAlignmentChild { get; set; }
    public NamedAlignmentUse InheritedNamedAlignment { get; set; }
    public NamedAlignmentGraph AlignmentGraph { get; set; }
    public NamedAlignmentPath AlignmentPath { get; set; }
    public TextStyleDefinition? NamedPageBreakOwner { get; set; }
    public bool HasIncompatiblePageBreakChild { get; set; }
    public bool HasPlainPageBreakChild { get; set; }
    public bool HasPlannedNamedPageBreak { get; set; }
    public TextStyleDefinition? NamedTabOwner { get; set; }
    public bool HasNamedTabReplacement { get; set; }
    public bool HasPlainNamedTabChild { get; set; }
    public bool UsesInheritedNamedTabs { get; set; }
    public bool HasPlainNamedTabPath { get; set; }
    public bool UsesNamedTabPath { get; set; }
    public bool UsesInheritedWriterStandardFace { get; set; }
    public bool UsesInheritedWriterHeadingFace { get; set; }
    public bool UsesInheritedWriterListFace { get; set; }
    public bool UsesInheritedWriterQuotationSize { get; set; }
    public bool UsesInheritedWriterStandardComplexSize { get; set; }
    public bool UsesInheritedWriterStandardKerning { get; set; }
    public TextStyleDefinition? NamedTabIndentAncestor { get; set; }
    public bool UsesInheritedNamedTabIndents { get; set; }
    public StyleIndentOwnership IndentOwnership { get; } = indentOwnership;
    public bool HasIsolatedVerticalMargins => AuthorsOnlyTopMargin || IndentOwnership == StyleIndentOwnership.AutomaticMarginPair;
    public bool HasNamedIndentChain { get; set; }
    public bool UseStyleIndents { get; set; }
    public bool UsesDirectMargins { get; set; }
    public WordStyleFormat? Resolved { get; set; }
}

internal sealed class TextStyles : IDisposable
{
    public static OdtFontSize InitialFontSize { get; } = new(24, FontSizeKind.Absolute);
    private static WordStyleFormat Initial { get; } = new(new()
    {
        Font = "Liberation Serif", Size = InitialFontSize, Bold = false, Italic = false, Strike = WordStrikethrough.Off,
        Color = "000000", Underline = WordUnderline.Off
    }, new() { Before = 0, After = 0 });
    private readonly ConversionContext context;
    private readonly IMemoryReservation reservation;
    private readonly Dictionary<TextStyleKey, TextStyleDefinition> definitions = [];
    private readonly Dictionary<(bool Document, string Name), string?> fonts = [];
    private Dictionary<string, (string Family, string Pitch)>? plainSystemFontFaces;
    private readonly Dictionary<TextStyleFamily, TextStyleDefinition> defaults = [];
    private readonly Dictionary<string, FontHints> fontHints = new(StringComparer.OrdinalIgnoreCase);
    public IEnumerable<FontFace> FontFaces => fontHints.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new FontFace(pair.Key, pair.Value));
    public bool HasFontFaces => fontHints.Count != 0;
    public void EnsureFontFace(string family)
    {
        if (fontHints.ContainsKey(family)) { return; }
        Admit(family.Length); fontHints.Add(family, default);
    }
    public bool AutomaticHyphenation { get; private set; }
    private HyphenationPolicy<int> hyphenLimit;
    private HyphenationPolicy<bool> hyphenCaps;
    private HyphenationPolicy<int> hyphenZone;
    private HyphenationPolicy<WordHyphenationBoundary> hyphenBoundary;
    private bool pageOnlyHyphenation, unmappedHyphenBoundary;
    public bool MultipleColumns { get; set; }
    public int? ConsecutiveHyphenLimit => hyphenLimit.Value;
    public bool? DoNotHyphenateCaps => hyphenCaps.Value;
    public int? HyphenationZone => hyphenZone.UniformValue;
    public bool HasPositiveHyphenationZoneDeclaration { get; private set; }
    public bool HasJustifiedParagraphs { get; private set; }
    public bool AutomaticIndentIgnoresLineSpacing { get; set; }
    public bool InvertParagraphBorderSpacing { get; set; }

    public int? AutomaticIndentCharacters(WordStyleFormat format)
    {
        if (!AutomaticIndentIgnoresLineSpacing || format.Paragraph.AutomaticFirstLineIndent != true) { return null; }
        var language = format.Run.AsianLanguage.Value.AsSpan();
        var separator = language.IndexOf('-');
        if (separator >= 0) { language = language[..separator]; }
        return language.Equals("ja", StringComparison.OrdinalIgnoreCase) || language.Equals("ko", StringComparison.OrdinalIgnoreCase) ? 100 : 200;
    }

    public static int? AutomaticIndentOverride(int? characters, int? inherited, bool explicitlyEnabled)
    {
        if (characters is { } indent) { return explicitlyEnabled || indent != inherited ? indent : null; }
        // Zero cancels an inherited native character indent before the length is considered.
        return inherited is not null ? 0 : null;
    }

    public void ObserveJustification(WordParagraphFormat paragraph)
        => HasJustifiedParagraphs |= paragraph.Alignment == "both";

    public void ObserveHyphenation(WordParagraphFormat paragraph)
    {
        var policy = paragraph.Hyphenation;
        var enabled = policy.Enabled == true;
        if (!hyphenLimit.Observe(policy.ConsecutiveLineLimit, 0, enabled))
        { context.Unsupported("Different paragraph hyphenation ladder counts have no single document-wide native mapping; the consecutive-line limit is omitted."); }
        if (!hyphenCaps.Observe(policy.DoNotCaps, false, enabled))
        { context.Unsupported("Different paragraph capital-word hyphenation policies have no single document-wide native mapping; the capital-word restriction is omitted."); }
        if (!hyphenZone.Observe(policy.Zone, 0, enabled))
        { context.Unsupported("Different paragraph hyphenation zones have no single document-wide native mapping; the zone is omitted and the native default applies."); }
        if (policy.KeepScope is not (null or "page" or "column") && !unmappedHyphenBoundary)
        {
            context.Unsupported("This hyphenation region has no qualified native mapping; boundary keeping is omitted.");
            unmappedHyphenBoundary = true;
        }
        pageOnlyHyphenation |= policy.Keep == true && policy.KeepScope is null or "page";
        WordHyphenationBoundary? boundary = policy.Keep is not null || policy.KeepScope is not null || policy.KeepLine is not null
            ? new(policy.Keep != true, policy.KeepLine == false) : null;
        // Standard keeping constrains the word. Moving one whole line can leave an earlier
        // consecutive hyphen split across the boundary, so require that explicit extension.
        if (!hyphenBoundary.Observe(boundary, new(true, false), enabled))
        { context.Unsupported("Different paragraph boundary hyphenation policies have no single document-wide native mapping; boundary keeping is omitted."); }
    }

    public WordHyphenationBoundary? PrepareHyphenationBoundary(bool legacyLeading, bool pageStartSpacing)
    {
        var boundary = hyphenBoundary.UniformValue;
        if (unmappedHyphenBoundary || boundary is null) { return null; }
        if (!boundary.Value.Allow && pageOnlyHyphenation && MultipleColumns)
        { context.Unsupported("Page-only hyphenation keeping cannot be combined with selected multi-column layouts; the native boundary policy is omitted."); return null; }
        if (!boundary.Value.Allow && (HyphenationZone is > 0 || legacyLeading))
        { context.Unsupported("Boundary hyphenation keeping requires Word mode 15, which cannot preserve positive hyphenation zones or disabled external leading; the boundary policy is omitted."); return null; }
        if (!boundary.Value.Allow && pageStartSpacing)
        { context.Unsupported("Boundary hyphenation keeping requires Word mode 15, which suppresses explicit-break paragraph spacing required by AddParaTableSpacingAtStart=true; the boundary policy is omitted."); return null; }
        return boundary;
    }

    // Word has independent document-wide policies. A conflict in one must not erase another.
    private struct HyphenationPolicy<T> where T : struct, IEquatable<T>
    {
        private T? observed;
        private bool declared, conflicting;
        public readonly T? UniformValue => conflicting ? null : observed;
        public readonly T? Value => declared ? UniformValue : null;
        public bool Observe(T? declaration, T fallback, bool enabled)
        {
            if (conflicting || !enabled && declaration is null) { return true; }
            declared |= declaration is not null;
            var value = declaration ?? fallback;
            if (observed is null) { observed = value; }
            else if (!observed.Value.Equals(value)) { conflicting = true; return false; }
            return true;
        }
    }
    private long retained;
    private Dictionary<string, string>? repairedWordNames;
    private TextStyleDefinition? writerBodyText;
    private TextStyleDefinition? writerPreformatted;
    private const string WriterHeaderName = "Header";
    private const string WriterFooterName = "Footer";
    private const string WriterHeaderFooterName = "Header_20_and_20_Footer";
    private bool writerHeaderHasChildren;
    private bool writerFooterHasChildren;
    private TextStyleDefinition? writerStandard;
    private TextStyleDefinition? writerContextualStandard;
    private bool writerContextualStandardOwnsSize;
    private TextStyleDefinition? writerHyperlink;
    private bool writerHyperlinkNameChecked;
    private const string NativeHyperlinkName = "Hyperlink";
    private bool writerStandardSingleSpacing;
    private bool hasNamedParagraphDisplayAliases;
    private bool? declaredRelativeTabs;
    private bool hasTabOrigin;
    public bool RelativeTabs { get; private set; } = true;
    public int? DefaultTabStop { get; private set; }
    public DocumentTheme? Theme { get; private set; }
    private bool themeSeen;
    public async Task ReadThemeAsync(XmlPart xml)
    {
        if (themeSeen) { context.Invalid("A document theme is duplicated."); }
        themeSeen = true; Theme = await DocumentTheme.ReadAsync(xml, characters => Admit(characters), context).ConfigureAwait(false);
    }
    public void SetDefaultTabStop(int value) => DefaultTabStop = value;
    public void SetRelativeTabs(bool value) => declaredRelativeTabs = value;
    public void AdmitTabStorage() => Retain(512);
    public bool HasListReferences { get; private set; }
    public bool HasLayoutControls { get; private set; }
    public bool HasAsianFormatting { get; private set; }
    public void UseAsianFormatting() => HasAsianFormatting = true;
    public bool HasTextOpacity { get; private set; }
    public void UseTextOpacity() => HasTextOpacity = true;
    public bool HasDoubleStrikethrough { get; private set; }
    public void UseDoubleStrikethrough() => HasDoubleStrikethrough = true;
    private bool hasTextPosition;
    private bool hasComplexFormatting;
    public void UseComplexFormatting() => hasComplexFormatting = true;
    public bool NeedsScriptTracking => HasAsianFormatting || hasTextPosition || hasComplexFormatting;
    public void UseTextPosition() => hasTextPosition = true;
    public bool HasContextualSpacing { get; private set; }
    public void UseContextualSpacing() => HasContextualSpacing = true;
    public IEnumerable<TextStyleDefinition> Definitions => definitions.Values.Where(value => value.Key.Family != TextStyleFamily.Ruby);
    public string DefaultSourcePart => defaults.TryGetValue(TextStyleFamily.Paragraph, out var value) ? value.Part : "styles.xml";
    private bool useNamedKeepGraph;
    private bool useNamedKeepLinesGraph;
    private bool useNamedAlignmentGraph;
    private bool useNamedPageBreakGraph;
    private bool useNamedTabGraph;
    public bool AllowNamedPageBreaks { get; set; }
    private WordStyleFormat SourceDefault => defaults.TryGetValue(TextStyleFamily.Paragraph, out var value) ? Resolve(value) : WordStyleFormat.Empty;
    public WordStyleFormat Default => Initial.Overlay(SourceDefault);
    public WordRunFormat TextDefault => defaults.TryGetValue(TextStyleFamily.Character, out var value) ? Initial.Run.Overlay(Resolve(value).Run) : Initial.Run;

    public TextStyles(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        reservation = context.Reserve(budget, 64 * 1024);
    }

    public void AddFont(bool document, string name, string? family, FontHints hints)
    {
        Admit(name.Length + (long)(family?.Length ?? 0));
        if (!fonts.TryAdd((document, name), family)) { context.Invalid("A font-face name is duplicated."); }
        if (family is not null) { MergeFontHints(family, hints); }
    }

    public void RememberPlainSystemFontFace(string name, string family, string pitch)
    {
        Retain(checked(256L + family.Length * 2L));
        (plainSystemFontFaces ??= new(StringComparer.Ordinal)).Add(name, (family, pitch));
    }

    public bool MatchesPlainSystemFontFace(string name, string family, string pitch)
        => plainSystemFontFaces is not null && plainSystemFontFaces.TryGetValue(name, out var previous) && previous == (family, pitch);

    public void ReleasePlainSystemFontFaces() => plainSystemFontFaces = null;

    public void AddFontHints(string family, FontHints hints)
    {
        if (hints.Any && !fontHints.ContainsKey(family)) { Admit(family.Length); }
        MergeFontHints(family, hints);
    }

    public void SetEmbeddedFontFamily(bool document, string alias, string family, FontHints hints)
    { fonts[(document, alias)] = family; AddFontHints(family, hints); }

    private void MergeFontHints(string family, FontHints hints)
    {
        if (!hints.Any) { return; }
        if (fontHints.TryGetValue(family, out var existing))
        {
            if (existing.Family is not null && hints.Family is not null && existing.Family != hints.Family
                || existing.Pitch is not null && hints.Pitch is not null && existing.Pitch != hints.Pitch)
            { context.Unsupported("Conflicting hints for one native font name require loss permission; the first declared value of each hint is retained."); }
            hints = new(existing.Family ?? hints.Family, existing.Pitch ?? hints.Pitch);
        }
        fontHints[family] = hints;
    }

    public TextStyleDefinition Add(TextStyleKey key, string? parent, string? next, string? displayName, WordStyleFormat patch, TextFontAliases aliases, bool document, bool isDefault,
        bool authorsOnlyTopMargin, bool authorsHalfToSingleLineHeight, StyleIndentOwnership indentOwnership, bool authorsPairedMarginsWithContextualReset,
        bool authorsPairedMarginsWithLocalDirection, bool plainNamedLineChild)
    {
        Admit(key.Name.Length + (long)(parent?.Length ?? 0) + (next?.Length ?? 0) + (displayName?.Length ?? 0) + aliases.Characters + patch.Run.Characters + (patch.Paragraph.Background?.Color?.Length ?? 0) + (patch.ListStyle?.Name.Length ?? 0) + (patch.MasterPage?.Length ?? 0));
        hasNamedParagraphDisplayAliases |= !isDefault && key.Paragraph && key.Scope == TextStyleScope.Named
            && displayName is not null && displayName != key.Name;
        writerHeaderHasChildren |= key.Paragraph && parent == WriterHeaderName;
        writerFooterHasChildren |= key.Paragraph && parent == WriterFooterName;
        HasListReferences |= patch.ListStyle is { Name.Length: > 0 };
        HasLayoutControls |= patch.ControlsLayout;
        AutomaticHyphenation |= patch.Paragraph.Hyphenation.Enabled == true;
        HasPositiveHyphenationZoneDeclaration |= patch.Paragraph.Hyphenation.Zone is > 0;
        if (key.Paragraph && (isDefault || key.Scope == TextStyleScope.Named)) { ObserveJustification(patch.Paragraph); }
        var value = new TextStyleDefinition(key, parent, next, displayName ?? key.Name, patch, aliases, document,
            "S" + definitions.Count.ToString(CultureInfo.InvariantCulture), context.Part, authorsOnlyTopMargin, authorsHalfToSingleLineHeight,
            indentOwnership, authorsPairedMarginsWithContextualReset, authorsPairedMarginsWithLocalDirection, plainNamedLineChild);
        if (isDefault)
        {
            if (!defaults.TryAdd(key.Family, value)) { context.Invalid("A default text style is duplicated."); }
        }
        else if (!definitions.TryAdd(key, value)) { context.Invalid("A text style identity is duplicated."); }
        return value;
    }

    public void Prepare(bool? configuredRelativeTabs, bool hasMasterStyles)
    {
        RelativeTabs = declaredRelativeTabs ?? configuredRelativeTabs ?? true;
        hasTabOrigin = declaredRelativeTabs is not null || configuredRelativeTabs is not null;
        if (declaredRelativeTabs is { } declared && configuredRelativeTabs is { } configured && declared != configured)
        { context.Part = DefaultSourcePart; context.Unsupported("Conflicting paragraph and application tab origins require loss permission; the default paragraph declaration is retained."); }
        foreach (var value in defaults.Values) { Resolve(value); }
        if (SourceDefault.Paragraph.Borders is { } borders)
        {
            var part = context.Part; context.Part = DefaultSourcePart;
            try { borders.Validate(context); }
            finally { context.Part = part; }
        }
        var useNamedLineGraph = hasMasterStyles && SupportsNamedLineGeometry(Default);
        useNamedKeepGraph = hasMasterStyles && SourceDefault.Paragraph.KeepNext is null;
        useNamedKeepLinesGraph = hasMasterStyles && SourceDefault.Paragraph.KeepLines is null;
        useNamedAlignmentGraph = hasMasterStyles && SourceDefault.Paragraph.Alignment is null;
        useNamedPageBreakGraph = hasMasterStyles
            && SourceDefault.Paragraph is { BreakBefore: null, BreakAfter: null, PageNumber: null };
        useNamedTabGraph = hasMasterStyles && SourceDefault.Paragraph.Tabs is null;
        foreach (var value in definitions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested(); Resolve(value);
            if (value.Patch.Paragraph.Borders is { } declaredBorders)
            {
                var part = context.Part; context.Part = value.Part;
                try
                {
                    var parent = FindNamed(true, value.Parent);
                    var inherited = parent is null ? Default.Paragraph : ParagraphFormat(parent).Paragraph;
                    if (inherited.Borders is { } inheritedBorders && declaredBorders.InheritsPartOfBox(inheritedBorders))
                    { context.Unsupported("Writer can discard inherited sides when a style changes part of a paragraph border box. OpenDocument property inheritance is retained."); }
                    (inherited.Borders?.Overlay(declaredBorders) ?? declaredBorders).Validate(context);
                }
                finally { context.Part = part; }
            }
            value.UsesDirectMargins = RequiresDirectMargins(value);
            var indentParent = value.IndentOwnership is StyleIndentOwnership.Automatic or StyleIndentOwnership.AutomaticMarginPair
                ? FindNamed(true, value.Parent) : null;
            // Writer only retains the named parent graph when it loads the master-style group.
            value.UseStyleIndents = (value.IndentOwnership == StyleIndentOwnership.NamedRoot
                || value.IndentOwnership == StyleIndentOwnership.NamedChild && hasMasterStyles && value.HasNamedIndentChain
                || value.IndentOwnership == StyleIndentOwnership.Automatic && indentParent is { IndentOwnership: StyleIndentOwnership.NamedRoot }
                || value.HasIsolatedVerticalMargins && hasMasterStyles
                    && indentParent is { IndentOwnership: StyleIndentOwnership.NamedChild, HasNamedIndentChain: true })
                && ParagraphFormat(value) is
                {
                    ControlsLayout: false, ListStyle: null,
                    Paragraph: { Borders: null, Tabs: null, Direction: null or ParagraphDirection.LeftToRight,
                        AutomaticFirstLineIndent: not true, ContextualSpacing: not true, SnapToGrid: not true }
                };
            if (useNamedLineGraph && value.PlainNamedLineChild
                && (value.HasNamedFixedLineChain || InheritsNamedMinimum(value)))
            {
                // Style edits must also reach descendants applied after conversion.
                value.InheritsNamedLine = true;
            }
            else if (!value.UsesDirectMargins
                && (value.HasIsolatedVerticalMargins || value.AuthorsPairedMarginsWithContextualReset)
                && FindNamed(true, value.Parent) is { AuthorsInheritableLineHeight: true, Patch.Paragraph.LineSpacing: { } namedLine }
                && (value.AuthorsOnlyTopMargin || namedLine.Rule == WordLineSpacingRule.Exact
                    || value.AuthorsPairedMarginsWithContextualReset && namedLine is { Rule: WordLineSpacingRule.Auto, Value: > 240 }))
            {
                var format = ParagraphFormat(value);
                value.InheritsNamedLine = format.Paragraph.LineSpacing == namedLine
                    && format.Paragraph.ContextualSpacing != true && !format.ControlsLayout;
            }
            if (value.Next is not null)
            {
                var part = context.Part; context.Part = value.Part;
                if (FindNamed(true, value.Next) is { } next && ParagraphFormat(next).Paragraph.ContextualSpacing == true)
                {
                    if (next.ContextualNextSource is null) { next.ContextualNextSource = value; }
                    else { next.HasMultipleContextualNextSources = true; }
                    UseContextualSpacing();
                }
                context.Part = part;
            }
        }

        bool InheritsNamedMinimum(TextStyleDefinition child)
        {
            if (child.Patch != WordStyleFormat.Empty) { return false; }
            var parent = FindNamed(true, child.Parent);
            // Keep a plain intermediate editable without flattening its edge to the minimum owner.
            var owner = parent is { PlainNamedLineChild: true } && parent.Patch == WordStyleFormat.Empty
                ? FindNamed(true, parent.Parent) : parent;
            return owner is { Patch.Paragraph.LineSpacing: { Rule: WordLineSpacingRule.AtLeast, HasCompetingLeading: false } }
                && SupportsNamedLineGeometry(ParagraphFormat(child));
        }
    }

    public bool UseNamedNoteLine(TextStyleDefinition? definition, WordStyleFormat format, out bool inheritsMargins)
    {
        inheritsMargins = false;
        if (definition is not { Key.Scope: TextStyleScope.Named }
            || format.Paragraph.LineSpacing is not { HasCompetingLeading: false } line)
        { return false; }
        var local = definition.Patch.Paragraph;
        var hasMarginPair = definition.PlainNamedLineChild
            && local is { Before: > 0, After: 0, ContextualSpacing: false };
        var usesNamedParent = definition.PlainNamedLineChild && (hasMarginPair
            || definition.InheritsNamedLine && definition.Patch == WordStyleFormat.Empty);
        var owner = usesNamedParent ? FindNamed(true, definition.Parent) : definition;
        if (usesNamedParent && owner is { PlainNamedLineChild: true } && owner.Patch == WordStyleFormat.Empty
            && (definition.Patch == WordStyleFormat.Empty && line.Rule is WordLineSpacingRule.Exact or WordLineSpacingRule.AtLeast
                || line.Rule == WordLineSpacingRule.AtLeast && owner.InheritsNamedLine && hasMarginPair
                && definition.Patch == WordStyleFormat.Empty with
                { Paragraph = new() { Before = local.Before, After = 0, ContextualSpacing = false } }))
        { owner = FindNamed(true, owner.Parent); }
        if (owner is null || owner.Patch != WordStyleFormat.Empty with { Paragraph = new() { LineSpacing = line } })
        { return false; }
        var ancestor = FindNamed(true, owner.Parent);
        var useNamedLine = line.Rule switch
        {
            WordLineSpacingRule.Exact => definition.HasNamedFixedLineChain && owner.AuthorsInheritableLineHeight
                && ancestor is not { HasNamedFixedLineChain: true },
            WordLineSpacingRule.AtLeast => SupportsNamedLineGeometry(format)
                && (ancestor is null || ParagraphFormat(ancestor).Paragraph.LineSpacing?.Rule is null or WordLineSpacingRule.Auto),
            _ => false
        };
        if (useNamedLine && hasMarginPair)
        {
            definition.InheritsNamedLine = true;
            inheritsMargins = true;
        }
        return useNamedLine;
    }

    public (bool KeepNext, bool KeepLines) UseNamedKeeps(TextStyleDefinition? definition, WordStyleFormat format,
        bool keepNext, bool keepLines)
    {
        if (definition is not { Key.Scope: TextStyleScope.Named }) { return default; }
        var nextOwner = keepNext && definition.NamedKeepOwner is { HasNamedKeepOverride: false } next
            && SupportsNamedLineGeometry(format) ? next : null;
        if (nextOwner is not null && keepLines
            && definition.NamedKeepLinesOwner is { HasNamedKeepLinesOverride: false } splitOwner
            && UseSplitNamedKeeps(definition, format, nextOwner, splitOwner))
        { return (true, true); }

        var linesOwner = keepLines
            && definition.NamedKeepLinesOwner is { HasNamedKeepLinesOverride: false, HasPlainNamedKeepLinesChild: true } lines
            && (lines.Patch.Paragraph.KeepNext != true || !lines.HasNamedKeepOverride)
            && SupportsNamedKeepLines(format, lines, definition.NamedKeepOwner) ? lines : null;
        if (nextOwner is not null && ReferenceEquals(nextOwner, linesOwner))
        {
            var follows = UseNamedKeepPath(definition, nextOwner, keepNext: true, keepLines: true);
            return (follows, follows);
        }

        return (nextOwner is not null && UseNamedKeepPath(definition, nextOwner, keepNext: true, keepLines: false),
            linesOwner is not null && UseNamedKeepPath(definition, linesOwner, keepNext: false, keepLines: true));
    }

    public bool UseNamedAutomaticIndentLatinSize(TextStyleDefinition definition, WordRunFormat format, int? automaticIndent,
        bool supportsSideIndents)
    {
        if (definition.Key.Scope != TextStyleScope.Named || format.Position is not null) { return false; }
        var fixedReset = definition.Parent is not null && automaticIndent is null
            && definition.Patch.Paragraph is { AutomaticFirstLineIndent: false, FirstLine: not null } reset
            && definition.Patch == WordStyleFormat.Empty with
            { Paragraph = new() { AutomaticFirstLineIndent = false, FirstLine = reset.FirstLine } };
        if (automaticIndent != 200 && !fixedReset) { return false; }
        var hasTrailingIndent = IsTrailingIndentChild(definition);
        var parent = IsPlainChild(definition) || fixedReset || hasTrailingIndent ? FindNamed(true, definition.Parent) : null;
        var parentOwnsTrailingIndent = IsTrailingIndentChild(parent);
        var intermediate = IsPlainChild(parent) || parentOwnsTrailingIndent ? parent : null;
        var owner = intermediate is not null ? FindNamed(true, intermediate.Parent) : parent ?? definition;
        if (owner is not { Parent: null, Patch: { Run.Size: { Relative: false } size,
            Paragraph: { AutomaticFirstLineIndent: true, FirstLine: null or 0 } paragraph } }
            || format.Size != size
            || fixedReset && AutomaticIndentCharacters(ParagraphFormat(owner)) != 200
            || owner.Patch != WordStyleFormat.Empty with
            {
                Run = WordStyleFormat.Empty.Run with { Size = size },
                Paragraph = new() { AutomaticFirstLineIndent = true, FirstLine = paragraph.FirstLine, Left = paragraph.Left }
            })
        { return false; }

        if (paragraph.Left is > 0)
        {
            if (!supportsSideIndents || SourceDefault.Paragraph is not { Left: null, Right: null, FirstLine: null, Borders: null,
                    Direction: null or ParagraphDirection.LeftToRight or ParagraphDirection.ContainingLayout, Tabs: null }
                || hasTrailingIndent && parentOwnsTrailingIndent)
            { return false; }
            definition.UseStyleIndents = true;
            if (intermediate is not null) { intermediate.UseStyleIndents = true; }
        }
        else if (paragraph.Left is not null || hasTrailingIndent || parentOwnsTrailingIndent) { return false; }

        if (definition != owner) { definition.UsesInheritedNamedLatinSize = true; }
        if (intermediate is not null) { intermediate.UsesInheritedNamedLatinSize = true; }
        return true;

        static bool IsPlainChild(TextStyleDefinition? style)
            => style is { PlainNamedLineChild: true } && style.Patch == WordStyleFormat.Empty;
    }

    private static bool IsTrailingIndentChild(TextStyleDefinition? style)
        => style is { Parent: not null, Patch.Paragraph.Right: { } right }
            && style.Patch == WordStyleFormat.Empty with { Paragraph = new() { Right = right } };

    private bool hasObservedWidowControlOwner;
    private bool hasWidowControlChildRequiringAuthoredContext;
    public bool PreserveNamedWidowControl { get; set; }

    public void ObserveWidowControlStyles(string? name, bool nonemptyElement, bool hasMarkerStyle)
    {
        if (name is null || LookupParagraph(name, false) is not { } child) { return; }
        child.IsUsedByBodyParagraph = true;
        if (child.Key.Scope != TextStyleScope.Named)
        {
            if (child.Parent is { } parentName
                && LookupNamed(true, parentName) is { Patch.Paragraph.ContextualSpacing: true } namedParent)
            {
                if (child.Patch.Paragraph.ContextualSpacing == false) { namedParent.HasContextualResetSibling = true; }
                else if (IsShareableContextualSibling(child, namedParent)) { namedParent.HasShareableContextualSibling = true; }
                else { namedParent.RequiresLocalContextualParagraphAlias = true; }
            }
            return;
        }
        child.IsUsedByNonemptyNamedBodyParagraph |= nonemptyElement;
        child.HasContextualNextDirectBodyUse |= hasMarkerStyle;
    }

    private static bool IsShareableContextualSibling(TextStyleDefinition child, TextStyleDefinition parent)
        => child is { Key.Scope: TextStyleScope.ContentAutomatic, Next: null,
            Patch.Paragraph: { Before: >= 0, After: >= 0, ContextualSpacing: true } local }
            && parent.Patch.Paragraph is { KeepLines: true, Before: >= 0, After: >= 0, ContextualSpacing: true }
            && child.Patch == WordStyleFormat.Empty with
            { Paragraph = new() { Before = local.Before, After = local.After, ContextualSpacing = true } };

    private void BindObservedWidowControlOwner(TextStyleDefinition child)
    {
        if (child.Patch.Paragraph.KeepLines != true) { return; }
        var parent = FindNamed(true, child.Parent);
        var owner = parent?.NearestFormattedNamedParagraph;
        var trailingOwner = child is { FontAliases.Any: false, Patch.Paragraph.Right: null }
            && owner is { FontAliases.Any: false, Patch.Paragraph.Right: not (null or 0) }
            && (IsTrailingIndentChild(owner) || IsPairedSideIndentChild(owner, child.Patch.Paragraph)) ? owner : null;
        if (trailingOwner is not null) { owner = FindNamed(true, trailingOwner.Parent)?.NearestFormattedNamedParagraph; }
        var inheritsTrailing = trailingOwner is not null;
        var intermediateLeading = trailingOwner?.Patch.Paragraph.Left;
        var hasSignedLeading = intermediateLeading is < 0
            && (child.Patch.Paragraph.FirstLine is > 0 || trailingOwner?.Patch.Paragraph.FirstLine is > 0);
        if (owner is not
            {
                Parent: { } root,
                Patch: { Run.Size: { Relative: false } size,
                    Paragraph: { KeepNext: true, Widows: 0 or 2, Before: null or 0, After: null or 0,
                        ContextualSpacing: not true, LineSpacing: { Value: > 0,
                            HasCompetingLeading: false } line } layout } patch
            }
            || (owner != parent && !hasSignedLeading && (intermediateLeading ?? layout.Left) is not > 0)
            || intermediateLeading is not null && line.Rule != WordLineSpacingRule.AtLeast
            || !UsesQualifiedChildIndents(child, layout.Left, intermediateLeading, inheritsTrailing, hasSignedLeading, line)
            || !(line.Rule == WordLineSpacingRule.Exact
                || (line is { Rule: WordLineSpacingRule.Auto, RoundedPercent: > 100 } or { Rule: WordLineSpacingRule.AtLeast })
                    && (inheritsTrailing || child.Patch.Paragraph.Right is not (null or 0)))
            || layout.Orphans != layout.Widows
            || LookupNamed(true, root) is not { Parent: null, Patch: var basis } || basis != WordStyleFormat.Empty
            || patch != WordStyleFormat.Empty with
            {
                Paragraph = new()
                {
                    KeepNext = true, Orphans = layout.Orphans, Widows = layout.Widows, LineSpacing = line,
                    Before = layout.Before, After = layout.After, ContextualSpacing = layout.ContextualSpacing, Left = layout.Left
                },
                Run = WordStyleFormat.Empty.Run with { Font = patch.Run.Font, Size = size }
            })
        { return; }
        for (var item = child; item != owner && item is { ObservedWidowControlOwner: null }; item = FindNamed(true, item.Parent))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            item.ObservedWidowControlOwner = owner;
        }
        hasObservedWidowControlOwner = true;
        hasWidowControlChildRequiringAuthoredContext |= RequiresAuthoredWidowContext(child, layout);

        static bool IsPairedSideIndentChild(TextStyleDefinition style, WordParagraphFormat child)
        {
            if (style is not { Parent: not null, Patch.Paragraph: { Left: not (null or 0) and { } left, Right: { } right } local })
            { return false; }
            // Word drops an explicit zero on save when it equals the inherited first-line indent.
            var resetsFirstLine = left < 0 && child is { FirstLine: 0, AutomaticFirstLineIndent: false }
                && local is { FirstLine: > 0, AutomaticFirstLineIndent: false };
            return style.Patch == WordStyleFormat.Empty with
            {
                Paragraph = new()
                {
                    Left = left, Right = right, FirstLine = resetsFirstLine ? local.FirstLine : null,
                    AutomaticFirstLineIndent = resetsFirstLine ? false : null
                }
            };
        }

        static bool UsesQualifiedChildIndents(TextStyleDefinition child, int? inheritedLeft, int? intermediateLeading,
            bool inheritsTrailing, bool hasSignedLeading, WordLineSpacing ownerLine)
        {
            var patch = child.Patch;
            var local = patch.Paragraph;
            var ownerLeft = intermediateLeading ?? inheritedLeft;
            var hasTrailing = inheritsTrailing || local.Right is not (null or 0);
            var inheritsLeading = (ownerLeft > 0 || hasSignedLeading) && local.Left is null && hasTrailing;
            var ownsFixedFirstLine = local is { FirstLine: { } first, AutomaticFirstLineIndent: false }
                && hasTrailing
                && (first >= 0 ? inheritsLeading : (local.Left ?? ownerLeft) is > 0 and { } left && first >= -left);
            var hasContextualMargins = ownerLeft > 0 && inheritsLeading
                && local is { Before: >= 0, After: >= 0, ContextualSpacing: not null };
            var ownsLocalHeight = inheritsTrailing && ownerLine.Rule == WordLineSpacingRule.AtLeast
                && local.LineSpacing is { Value: > 0, HasCompetingLeading: false } height
                && height.Value != ownerLine.Value
                && (hasSignedLeading && local.FirstLine > 0
                    && height.Rule is WordLineSpacingRule.AtLeast or WordLineSpacingRule.Exact
                    || intermediateLeading is > 0 && ownsFixedFirstLine && local.FirstLine < 0
                        && height.Rule == WordLineSpacingRule.Exact && !child.HasDerivedParagraphStyle);
            return (ownerLeft is null || inheritsLeading)
                && local.Right != 0 && patch == WordStyleFormat.Empty with
            {
                Paragraph = new()
                {
                    KeepLines = true, Right = local.Right, Left = ownsFixedFirstLine ? local.Left : null,
                    FirstLine = ownsFixedFirstLine ? local.FirstLine : null,
                    AutomaticFirstLineIndent = ownsFixedFirstLine ? false : null,
                    Before = hasContextualMargins ? local.Before : null, After = hasContextualMargins ? local.After : null,
                    ContextualSpacing = hasContextualMargins ? local.ContextualSpacing : null,
                    LineSpacing = ownsLocalHeight ? local.LineSpacing : null
                }
            };
        }
    }

    public static bool UsesLiveWidowPathLineSpacing(TextStyleDefinition? owner)
        => owner?.Patch.Paragraph is { LineSpacing.Rule: WordLineSpacingRule.Auto or WordLineSpacingRule.AtLeast }
            or { Left: > 0, LineSpacing.Rule: WordLineSpacingRule.Exact };

    private static bool RequiresAuthoredWidowContext(TextStyleDefinition child, WordParagraphFormat? owner)
        => child.Patch.Paragraph.FirstLine is < 0
            || owner is { Left: > 0 } or { LineSpacing.Rule: WordLineSpacingRule.Auto or WordLineSpacingRule.AtLeast };

    public void PrepareWidowContextualGroups(bool allowsNamedContextualNext)
    {
        if (!PreserveNamedWidowControl) { return; }
        foreach (var use in definitions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (use.HasShareableContextualSibling && use.HasContextualResetSibling)
            { use.RequiresLocalContextualParagraphAlias = true; }
            if (use.IsUsedByNonemptyNamedBodyParagraph) { BindObservedWidowControlOwner(use); }
        }
        if (!HasContextualSpacing) { return; }
        foreach (var use in definitions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!use.IsUsedByBodyParagraph || ParagraphFormat(use).Paragraph.ContextualSpacing != true) { continue; }
            if (HasIndependentContextualOwner(use, allowsNamedContextualNext, out var nextSource))
            {
                use.UsesIndependentAuthoredContextualSpacing = true;
                if (nextSource is not null)
                {
                    use.UsesNamedContextualNextGeometry = true;
                    nextSource.UsesNamedContextualNextGeometry = true;
                }
            }
            if (use.UsesIndependentAuthoredContextualSpacing || !hasWidowControlChildRequiringAuthoredContext
                || UsesAuthoredWidowContextualSpacing(use)) { continue; }
            var common = CommonParagraphStyle(use);
            if (UsesSharedWidowContextualSpacing(use, common)) { continue; }

            // An attached contextual alias can disrupt the inherited values of the deeper
            // branch in Word. Keep the existing mapping for this owner if any use needs one.
            for (var item = common; item is not null; item = FindNamed(true, item.Parent))
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (item.ObservedWidowControlOwner is { } owner && RequiresAuthoredWidowContext(item, owner.Patch.Paragraph))
                {
                    owner.HasIncompatibleWidowContextualGroup = true;
                    break;
                }
            }
        }
    }

    // Word can lose inherited fixed layout on reopen when a contextual paragraph uses a synthetic style.
    // A qualified incoming next edge can use the authored identity as well.
    private bool HasIndependentContextualOwner(TextStyleDefinition definition, bool allowsNamedContextualNext,
        out TextStyleDefinition? nextSource)
    {
        nextSource = null;
        if (definition is not
            {
                Key.Scope: TextStyleScope.Named, Next: null, IsUsedByNonemptyNamedBodyParagraph: true,
                RequiresLocalContextualParagraphAlias: false, HasDerivedParagraphStyle: false,
                Patch.Paragraph: { Before: > 0, After: > 0, ContextualSpacing: true, Right: < 0, FirstLine: < 0,
                    AutomaticFirstLineIndent: false, LineSpacing: { Rule: WordLineSpacingRule.Auto,
                        Value: 240, HasCompetingLeading: false } line } local
            }
            || SourceDefault.Paragraph.ContextualSpacing == true
            || definition.Patch != WordStyleFormat.Empty with
            {
                Paragraph = new()
                {
                    Before = local.Before, After = local.After, ContextualSpacing = true, Right = local.Right,
                    FirstLine = local.FirstLine, AutomaticFirstLineIndent = false, LineSpacing = line
                }
            }
            || FindNamed(true, definition.Parent) is not { IsUsedByNonemptyNamedBodyParagraph: true } parent
            || parent.Patch != WordStyleFormat.Empty || NamedWidowControlOwner(parent).Owner is not null)
        { return false; }
        var inherited = ParagraphFormat(parent);
        if (inherited.Paragraph.LineSpacing is not { Rule: WordLineSpacingRule.Exact, Value: > 0, HasCompetingLeading: false })
        { return false; }
        if (definition.ContextualNextSource is not { } source) { return true; }
        // The next link is style-wide. Keep the alias when any observed use
        // needs a direct paragraph copy of the geometry.
        if (!allowsNamedContextualNext || definition.HasMultipleContextualNextSources
            || definition.HasContextualNextDirectBodyUse || source.HasContextualNextDirectBodyUse
            || !SupportsNamedLineGeometry(inherited)
            || source is not
            {
                Key.Scope: TextStyleScope.Named, IsUsedByNonemptyNamedBodyParagraph: true, HasDerivedParagraphStyle: false,
                Patch.Paragraph.LineSpacing: { Rule: WordLineSpacingRule.Auto, Value: 192, HasCompetingLeading: false } sourceLine
            }
            || source.Parent != definition.Parent
            || source.Patch != WordStyleFormat.Empty with { Paragraph = new() { LineSpacing = sourceLine } }
            || inherited.Paragraph is not { Left: > 0, Right: > 0, FirstLine: < 0, AutomaticFirstLineIndent: false,
                KeepLines: true, KeepNext: true, Widows: 2, Orphans: 2 }
            || inherited.Paragraph.FirstLine < -inherited.Paragraph.Left
            || local.FirstLine < -inherited.Paragraph.Left)
        { return false; }

        nextSource = source;
        return true;
    }

    public bool UsesAuthoredWidowContextualSpacing(TextStyleDefinition? definition)
        => definition is { Key.Scope: TextStyleScope.Named, Patch.Paragraph.ContextualSpacing: true,
            Next: null, RequiresContextualParagraphAlias: false }
            && NamedWidowControlOwner(definition).RequiresAuthoredContext;

    public bool UsesSharedWidowContextualSpacing(TextStyleDefinition? definition, TextStyleDefinition? common)
        => definition is not null && common is { HasShareableContextualSibling: true }
            && IsShareableContextualSibling(definition, common) && UsesAuthoredWidowContextualSpacing(common);

    public TextStyleDefinition? NamedDirectMarginParent(TextStyleDefinition? definition)
    {
        if (definition is not { Key.Scope: TextStyleScope.ContentAutomatic, Next: null,
                Patch.Paragraph: { Before: >= 0 and { } before, After: >= 0 and { } after, ContextualSpacing: false } }
            || definition.Patch != WordStyleFormat.Empty with
            { Paragraph = new() { Before = before, After = after, ContextualSpacing = false } }
            || FindNamed(true, definition.Parent) is not { Patch.Paragraph:
                { KeepLines: true, Before: >= 0 and { } namedBefore, After: >= 0 and { } namedAfter, ContextualSpacing: false } } parent)
        { return null; }

        var differentBefore = before > 0 && namedBefore > 0 && before != namedBefore && after == 0 && namedAfter == 0;
        var differentAfter = after > 0 && namedAfter > 0 && after != namedAfter && before == 0 && namedBefore == 0;
        var differentPair = before > 0 && namedBefore > 0 && before != namedBefore
            && after > 0 && namedAfter > 0 && after != namedAfter;
        return (differentBefore || differentAfter || differentPair)
            && NamedWidowControlOwner(parent) is { Owner: not null, UseStyleIndents: true }
            ? parent : null;
    }

    public (TextStyleDefinition? Owner, bool UseStyleIndents, bool RequiresAuthoredContext) NamedWidowControlOwner(TextStyleDefinition? definition)
    {
        if (!PreserveNamedWidowControl || !hasObservedWidowControlOwner) { return default; }

        for (var item = definition; item is { Key.Scope: TextStyleScope.Named }; item = FindNamed(true, item.Parent))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (item.ObservedWidowControlOwner is { } owner && (item == definition || item.Patch != WordStyleFormat.Empty))
            {
                var useStyleIndents = item.Patch.Paragraph.Right is not null
                    || ParagraphFormat(item).Paragraph.Left is not (null or 0);
                if (useStyleIndents && SourceDefault.Paragraph is not
                    { Left: null, Right: null, FirstLine: null, Borders: null, Tabs: null, AutomaticFirstLineIndent: not true })
                { return default; }
                var requiresAuthoredContext = RequiresAuthoredWidowContext(item, owner.Patch.Paragraph);
                if (requiresAuthoredContext && owner.HasIncompatibleWidowContextualGroup) { return default; }
                return (owner, useStyleIndents, requiresAuthoredContext);
            }

            // Keep each authored size and widow limit at its original owner. The named path may
            // independently own indents, spacing and line height.
            var p = item.Patch.Paragraph;
            if (item.Patch != WordStyleFormat.Empty with
                {
                    Paragraph = new()
                    {
                        Left = p.Left, Right = p.Right, FirstLine = p.FirstLine,
                        AutomaticFirstLineIndent = p.AutomaticFirstLineIndent is false ? false : null,
                        Before = p.Before, After = p.After, ContextualSpacing = p.ContextualSpacing,
                        LineSpacing = p.LineSpacing is { HasCompetingLeading: false } ? p.LineSpacing : null
                    }
                })
            { return default; }
        }
        return default;
    }

    public bool UseNamedPaginationLatinSize(TextStyleDefinition definition, WordRunFormat format)
    {
        if (definition is not { UsesNamedKeepPathIndents: true, NamedKeepOwner: { } owner }
            || owner.Patch.Run is not { AsianSize: null, ComplexSize: null } || format.Position is not null)
        { return false; }
        var size = owner.Patch.Run.Size;
        if (size is null && (writerStandard ?? writerContextualStandard) is { } standard && owner.Parent == standard.Key.Name)
        {
            owner = standard;
            size = SourceDefault.Run.Size;
        }
        if (size is not { Relative: false } || format.Size != size) { return false; }
        if (definition.UsesInheritedNamedLatinSize) { return true; }

        // Every native basedOn link must leave the size with the same authored owner.
        for (var item = definition; item != owner; item = FindNamed(true, item.Parent))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (item is not { Patch.Run: { Size: null, AsianSize: null, ComplexSize: null } })
            { return false; }
        }
        if (owner == writerContextualStandard && !BindContextualWriterStandardSize(owner)) { return false; }
        for (var item = definition; item != owner && item is not null && !item.UsesInheritedNamedLatinSize;
            item = FindNamed(true, item.Parent))
        { item.UsesInheritedNamedLatinSize = true; }
        return true;
    }

    public bool UseWriterContextualDefaultLatinSize(TextStyleDefinition definition, WordRunFormat format)
        => definition == writerContextualStandard && format.Position is null
            && SourceDefault.Run.Size is { Relative: false } size && format.Size == size
            && BindContextualWriterStandardSize(definition);

    private bool BindContextualWriterStandardSize(TextStyleDefinition owner)
    {
        if (writerContextualStandardOwnsSize) { return true; }
        // Bind the sole plain Writer root to native Normal. Keep this identity
        // separate from the broader built-in style and spacing resolutions.
        if (!HasContextualSpacing || SourceDefault.Paragraph is not
            { Left: null, Right: null, FirstLine: null, AutomaticFirstLineIndent: null,
                Before: null, After: null, LineSpacing: null, Borders: null,
                SnapToGrid: not true, ContextualSpacing: not true })
        { return false; }
        foreach (var style in Definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (style != owner && (string.Equals(style.Key.Name, WriterBodyTextStyle.NormalName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(WordName(style), WriterBodyTextStyle.NormalName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(WordName(style), WriterBodyTextStyle.StandardName, StringComparison.OrdinalIgnoreCase)))
            {
                writerContextualStandard = null;
                return false;
            }
        }
        writerContextualStandardOwnsSize = true;
        return true;
    }

    private bool UseSplitNamedKeeps(TextStyleDefinition definition, WordStyleFormat format,
        TextStyleDefinition nextOwner, TextStyleDefinition linesOwner)
    {
        if (!SupportsNamedKeepLineGeometry(format) || !definition.FollowsNamedPagination)
        { return false; }

        var nextFar = IsSplitKeepLinesOwner(linesOwner, nextOwner);
        if (!nextFar && (nextOwner.Parent != linesOwner.Key.Name
            || nextOwner.Patch != WordStyleFormat.Empty with { Paragraph = new() { KeepNext = true } }))
        { return false; }

        var nearerOwner = nextFar ? linesOwner : nextOwner;
        if (definition.Parent == nearerOwner.Key.Name
            || !UseNamedKeepPath(definition, nearerOwner, keepNext: true, keepLines: true))
        { return false; }

        nearerOwner.UsesInheritedNamedKeep |= nextFar;
        nearerOwner.UsesInheritedNamedKeepLines |= !nextFar;
        return true;
    }

    private bool UseNamedKeepPath(TextStyleDefinition definition, TextStyleDefinition owner, bool keepNext, bool keepLines)
    {
        if (ReferenceEquals(definition, owner)) { return true; }
        var keepPathIndents = keepNext && keepLines && definition.NamedKeepPathHasLeftIndent;
        if (definition.Parent != owner.Key.Name)
        {
            if (keepNext && keepLines)
            {
                if (definition.NamedKeepPathAncestor != owner) { return false; }
                // An ancestor already marked for this path also has its eligible ancestors marked.
                for (var style = FindNamed(true, definition.Parent); style is not null && style != owner
                    && (!style.UsesInheritedNamedKeep || !style.UsesInheritedNamedKeepLines
                        || keepPathIndents && style.NamedKeepPathHasLeftIndent && !style.UsesNamedKeepPathIndents);
                    style = FindNamed(true, style.Parent))
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    Inherit(style);
                }
            }
            else
            {
                if (definition.Patch != WordStyleFormat.Empty
                    || FindNamed(true, definition.Parent) is not { Patch: var patch } intermediate
                    || patch != WordStyleFormat.Empty || intermediate.Parent != owner.Key.Name)
                { return false; }
                Inherit(intermediate);
            }
        }
        Inherit(definition);
        return true;

        void Inherit(TextStyleDefinition style)
        {
            style.UsesInheritedNamedKeep |= keepNext;
            style.UsesInheritedNamedKeepLines |= keepLines;
            style.UsesNamedKeepPathIndents |= keepPathIndents && style.NamedKeepPathHasLeftIndent;
        }
    }

    public bool UseNamedGridSnap(TextStyleDefinition? definition, WordStyleFormat format, out bool inheritsSpacing)
    {
        inheritsSpacing = false;
        if (definition is not { Key.Scope: TextStyleScope.Named }
            || format is not { ListStyle: null, DefaultOutline: null,
                Paragraph: { SnapToGrid: not null, Direction: not ParagraphDirection.RightToLeft,
                    LineSpacing: null or { Rule: WordLineSpacingRule.Auto, Value: 240, HasCompetingLeading: false },
                    Tabs: null, Borders: null, AutomaticFirstLineIndent: not true } })
        { return false; }
        if (definition.Patch.Paragraph.SnapToGrid is not null) { return true; }
        var parent = FindNamed(true, definition.Parent);
        var bridge = parent is { Patch: var patch } && patch == WordStyleFormat.Empty
            && FindNamed(true, parent.Parent)?.Patch.Paragraph.SnapToGrid is not null ? parent : null;
        if (parent?.Patch.Paragraph.SnapToGrid is null && bridge is null) { return false; }
        if (definition.Patch != WordStyleFormat.Empty)
        {
            if (!OwnsNamedPositiveMarginsWithContextualReset(definition)
                || format.Paragraph is not { Alignment: null or "left" or "start",
                    Left: null or 0, Right: null or 0, FirstLine: null or 0 })
            { return false; }
            inheritsSpacing = true;
        }
        definition.UsesInheritedNamedGridSnap = true;
        if (bridge is not null) { bridge.UsesInheritedNamedGridSnap = true; }
        return true;
    }

    public NamedAlignmentUse UseNamedAlignment(TextStyleDefinition? definition, WordStyleFormat format)
    {
        if (definition is not { NamedAlignmentOwner: { HasPlainNamedAlignmentChild: true } owner }
            || owner.AlignmentOverrides != NamedAlignmentOverrides.None && !HasEditableNamedAlignmentSpacing(owner)
            || definition.Key.Scope != TextStyleScope.Named && !definition.AuthorsPairedMarginsForAlignment)
        { return NamedAlignmentUse.None; }
        var use = ResolveNamedAlignmentUse(definition, owner, format, out var followsGraph);
        if (followsGraph) { owner.AlignmentGraph = NamedAlignmentGraph.Used; }
        if (use != NamedAlignmentUse.None && !ReferenceEquals(definition, owner))
        { definition.InheritedNamedAlignment = use; }
        return use;
    }

    public NamedAlignmentUse StyleNamedAlignment(TextStyleDefinition definition, WordStyleFormat format)
    {
        if (definition is { Key.Scope: TextStyleScope.Named, NamedAlignmentOwner: { AlignmentGraph: NamedAlignmentGraph.Used } owner }
            && !ReferenceEquals(definition, owner))
        {
            var use = ResolveNamedAlignmentUse(definition, owner, format, out var followsGraph);
            if (followsGraph) { return use; }
        }
        return definition.InheritedNamedAlignment;
    }

    private NamedAlignmentUse ResolveNamedAlignmentUse(TextStyleDefinition definition, TextStyleDefinition owner,
        WordStyleFormat format, out bool followsGraph)
    {
        followsGraph = false;
        var indented = OwnsNamedAlignmentIndents(owner.Patch.Paragraph, format);
        if (!indented && !SupportsNamedAlignment(format)) { return NamedAlignmentUse.None; }

        var localDirection = definition.AuthorsPairedMarginsWithLocalDirection;
        var direction = localDirection ? definition.Patch.Paragraph.Direction : owner.Patch.Paragraph.Direction;
        var logical = owner.Patch.Paragraph.HasLogicalAlignment
            && (format.Paragraph.Alignment, format.Paragraph.Direction) == (owner.Patch.Paragraph.Alignment, direction);
        var plainPath = (indented || logical) && owner.AlignmentGraph != NamedAlignmentGraph.None
            && definition.AlignmentPath != NamedAlignmentPath.None;
        var namedSpacing = HasEditableNamedAlignmentSpacing(owner);
        var localSpacing = false;
        if (!ReferenceEquals(definition, owner))
        {
            localSpacing = namedSpacing && IsNamedAlignmentSpacingChild(definition, owner);
            if (definition.Patch != WordStyleFormat.Empty && !localSpacing
                && !(logical && plainPath && definition.AuthorsPairedMarginsForAlignment)
                || indented && definition.IndentOwnership != StyleIndentOwnership.NamedChild)
            { return NamedAlignmentUse.None; }
            if (definition.Parent != owner.Key.Name && !plainPath) { return NamedAlignmentUse.None; }
        }
        followsGraph = plainPath || namedSpacing;
        if (localSpacing) { return NamedAlignmentUse.AlignmentAndContextualSpacing; }
        // A right-aligned style can reload as logical end, so keep its explicit LTR direction.
        if (plainPath && owner.Patch.Paragraph.Alignment == "center") { return NamedAlignmentUse.AlignmentIndentsAndDirection; }
        if (localDirection) { return NamedAlignmentUse.AlignmentWithLocalDirection; }
        return indented ? NamedAlignmentUse.AlignmentAndIndents : NamedAlignmentUse.Alignment;
    }

    public bool FollowsNamedPageBreak(TextStyleDefinition? definition) => AllowNamedPageBreaks
        && definition?.NamedPageBreakOwner is { HasPlannedNamedPageBreak: true,
            HasPlainPageBreakChild: true, HasIncompatiblePageBreakChild: false };

    public bool? StylePageBreakBefore(TextStyleDefinition definition) => FollowsNamedPageBreak(definition)
        ? definition.Patch.Paragraph.BreakBefore switch { "page" => true, "auto" => false, _ => null }
        : null;

    public bool UsesWriterStoryTabs(TextStyleDefinition? definition, WordStyleFormat format, int storyWidth, bool footer)
    {
        var owner = footer ? WriterFooterName : WriterHeaderName;
        // Word clears inherited stops by position. Exclude competing child declarations
        // whose replacement set could acquire the owner's new positions after an edit.
        return !(footer ? writerFooterHasChildren : writerHeaderHasChildren)
            && definition is { Key: { Scope: TextStyleScope.Named, Paragraph: true },
                StylesDocument: true, Parent: WriterHeaderFooterName }
            && definition.Key.Name == owner && definition.DisplayName == owner && WordName(definition) == owner
            && SupportsNamedTabGeometry(format)
            && format.Paragraph is { Left: null or 0, Right: null or 0, FirstLine: null or 0,
                Tabs: [{ Alignment: "center", Leader: "none", Position: > 0 } center, { Alignment: "right", Leader: "none" } right] }
            && center.Position < right.Position && right.Position < storyWidth
            && ReferenceEquals(format.Paragraph.Tabs, definition.Patch.Paragraph.Tabs);
    }

    public bool UseNamedTabs(TextStyleDefinition? definition, WordStyleFormat format)
        => UseNamedTabs(definition, format, allowLocalFormatting: false, NamedTabChildIndent.None);

    private bool UseNamedTabs(TextStyleDefinition? definition, WordStyleFormat format, bool allowLocalFormatting, NamedTabChildIndent localIndent)
    {
        if (definition is not { Key.Scope: TextStyleScope.Named,
                NamedTabOwner: { HasNamedTabReplacement: false, HasPlainNamedTabChild: true } owner }
            || !SupportsNamedTabGeometry(format)) { return false; }
        var paragraph = format.Paragraph;
        if (paragraph.Left is > 0)
        {
            if ((!definition.HasPlainNamedTabPath && !allowLocalFormatting && localIndent == NamedTabChildIndent.None)
                || owner.Resolved?.Paragraph is not { } native || native.Left != paragraph.Left
                || (HasAdditionalTabIndents(paragraph) || HasAdditionalTabIndents(native))
                    && ((localIndent & NamedTabChildIndent.Trailing) == 0 && native.Right != paragraph.Right
                        || (localIndent & NamedTabChildIndent.FirstLine) == 0 && native.FirstLine != paragraph.FirstLine))
            { return false; }
            if (!owner.UsesNamedTabPath && owner.NamedTabIndentAncestor is { } ancestor)
            {
                for (var parent = FindNamed(true, owner.Parent); parent is not null && parent != ancestor
                    && !parent.UsesInheritedNamedTabIndents; parent = FindNamed(true, parent.Parent))
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    parent.UsesInheritedNamedTabIndents = true;
                }
            }
            if (allowLocalFormatting || localIndent != NamedTabChildIndent.None)
            {
                definition.UsesInheritedNamedTabs = true;
                definition.UsesInheritedNamedTabIndents = true;
            }
            owner.UsesNamedTabPath = true;
        }
        else if (!ReferenceEquals(definition, owner))
        {
            if (definition.Parent == owner.Key.Name) { definition.UsesInheritedNamedTabs = true; }
            else
            {
                if (!definition.HasPlainNamedTabPath) { return false; }
                owner.UsesNamedTabPath = true;
            }
        }
        return true;
    }

    public bool UseNamedBridgedTabs(TextStyleDefinition? definition, WordStyleFormat format, NamedBridgedTabUse use,
        int noteTextWidth, bool qualifyLocalLine, out bool usesLocalLine)
    {
        usesLocalLine = false;
        if (RelativeTabs || format.Paragraph is not { Left: > 0, Right: >= 0, FirstLine: >= 0,
                Tabs: [{ Alignment: "left", Leader: "none", Position: > 0 }]
                    or [{ Alignment: "left", Leader: "none", Position: > 0 }, { Alignment: "center", Leader: "dot", Position: > 0 }] }
            || definition is not { NamedTabOwner: { NamedTabIndentAncestor: { } indentOwner,
                Patch.Paragraph: { Left: null, FirstLine: null } } tabOwner }
            || !HasPlainBridges(tabOwner, indentOwner,
                use == NamedBridgedTabUse.ExistingNote && format.Paragraph.Tabs is { Count: 2 } ? 3 : 2))
        { return false; }

        if (tabOwner.Patch.Paragraph.Right is { } tabOwnerRight)
        {
            // Keep the trailing indent on the tab owner and the other indents on its ancestor.
            return use == NamedBridgedTabUse.ExistingNote && tabOwnerRight > 0
                && format.Paragraph is { Left: > 0 and var leadingIndent, FirstLine: > 0 and var firstIndent,
                    Tabs: [var firstOwnerStop, var lastOwnerStop] }
                && leadingIndent + (long)firstIndent < firstOwnerStop.Position
                && lastOwnerStop.Position < (long)noteTextWidth - tabOwnerRight
                && tabOwner.Patch == WordStyleFormat.Empty with
                { Paragraph = new() { Right = tabOwnerRight, Tabs = tabOwner.Patch.Paragraph.Tabs } }
                && (definition == tabOwner || definition.Parent == tabOwner.Key.Name && definition.Patch == WordStyleFormat.Empty)
                && UseNamedTabs(definition, format);
        }

        if (definition == tabOwner) { return format.Paragraph is { Right: > 0, FirstLine: > 0 } && UseNamedTabs(definition, format); }
        if (definition.Parent != tabOwner.Key.Name) { return false; }

        // A newly inserted note can reach this style through Return. Its local
        // spacing remains editable while its tab and indents stay on their owners.
        var local = definition.Patch.Paragraph;
        var keepLocalMargins = use == NamedBridgedTabUse.FutureNote && format.Paragraph.Tabs is { Count: 1 }
            && definition.PlainNamedLineChild && local.Before is > 0 && local.After == 0
            && definition.Patch == WordStyleFormat.Empty with
            { Paragraph = new() { Before = local.Before, After = 0, ContextualSpacing = false } };
        // Keep the exact or minimum line height on the applied note style and the
        // indents and paired stops on their existing named owners.
        var keepsLocalLine = qualifyLocalLine && use == NamedBridgedTabUse.ExistingNote
            && format.Paragraph is { Left: > 0 and var leading, FirstLine: > 0 and var firstLine,
                Right: > 0 and var trailing, Tabs: [var leadingStop, var trailingStop],
                LineSpacing: { Rule: WordLineSpacingRule.Exact or WordLineSpacingRule.AtLeast, HasCompetingLeading: false } line }
            && leading + (long)firstLine < leadingStop.Position && trailingStop.Position < (long)noteTextWidth - trailing
            && tabOwner.Resolved?.Paragraph.LineSpacing?.Rule is null or WordLineSpacingRule.Auto
            && local.LineSpacing == line;
        if (keepsLocalLine && definition.Patch == WordStyleFormat.Empty with
            { Paragraph = new() { LineSpacing = local.LineSpacing } })
        {
            usesLocalLine = UseNamedTabs(definition, format, allowLocalFormatting: true, NamedTabChildIndent.None);
            return usesLocalLine;
        }
        // A paired-stop note child can own either or both indents. The leading
        // indent and tab stops remain on their respective named owners.
        if (use == NamedBridgedTabUse.ExistingNote
            && format.Paragraph is { Left: { } left, FirstLine: { } first, Right: { } right, Tabs: [var firstStop, var lastStop] }
            && left + (long)first < firstStop.Position && tabOwner.Resolved?.Paragraph is { } ownerFormat)
        {
            var keepFirst = local.FirstLine == first && local.AutomaticFirstLineIndent != true
                && ownerFormat.FirstLine is > 0 && ownerFormat.FirstLine != first;
            var keepTrailing = local.Right == right && ownerFormat.Right is > 0 && ownerFormat.Right != right
                && lastStop.Position < (long)noteTextWidth - right;
            var localIndent = (keepFirst ? NamedTabChildIndent.FirstLine : NamedTabChildIndent.None)
                | (keepTrailing ? NamedTabChildIndent.Trailing : NamedTabChildIndent.None);
            if (localIndent != NamedTabChildIndent.None && (keepFirst || first > 0) && (keepTrailing || right > 0)
                && definition.Patch == WordStyleFormat.Empty with
                {
                    Paragraph = new()
                    {
                        FirstLine = keepFirst ? first : null,
                        AutomaticFirstLineIndent = keepFirst ? local.AutomaticFirstLineIndent : null,
                        Right = keepTrailing ? right : null,
                        LineSpacing = keepsLocalLine ? local.LineSpacing : null,
                    },
                })
            {
                var usesNamedTabs = UseNamedTabs(definition, format, allowLocalFormatting: keepsLocalLine, localIndent);
                usesLocalLine = usesNamedTabs && keepsLocalLine;
                return usesNamedTabs;
            }
        }
        return format.Paragraph is { Right: > 0, FirstLine: > 0 }
            && (keepLocalMargins || definition.Patch == WordStyleFormat.Empty || PassesNamedTabIndents(definition))
            && UseNamedTabs(definition, format, keepLocalMargins, NamedTabChildIndent.None);

        bool HasPlainBridges(TextStyleDefinition style, TextStyleDefinition indentOwner, int limit)
        {
            for (var depth = 1; depth <= limit; depth++)
            {
                if (FindNamed(true, style.Parent) is not { Parent: { } parent } bridge
                    || bridge.Patch != WordStyleFormat.Empty) { return false; }
                if (parent == indentOwner.Key.Name) { return true; }
                style = bridge;
            }
            return false;
        }
    }

    public (WordRunFormat? Paint, bool UseStyleIndents) UseNamedNoteParagraphPaint(TextStyleDefinition definition,
        WordRunFormat sourceFont, bool canUseStyleIndents, bool hasFixedFirstLine)
    {
        if (definition.Patch.Run is { Color: not null } ownPaint) { return (ownPaint, false); }

        var local = definition.Patch.Paragraph;
        var ownsIndent = canUseStyleIndents && (local.FirstLine is null || hasFixedFirstLine)
            && HasOnlyNoteIndents(definition);
        // Keep the side and first-line values on their separate basedOn links.
        var splitOwner = ownsIndent && hasFixedFirstLine && FindNamed(true, definition.Parent) is { } geometryParent
            && HasOnlyNoteIndents(geometryParent) && (local, geometryParent.Patch.Paragraph) is
                ({ Left: null, Right: null, FirstLine: not null }, { FirstLine: null }) or
                ({ FirstLine: null }, { Left: null, Right: null, FirstLine: not null })
            ? geometryParent : null;
        var owner = definition;
        while ((owner.Patch == WordStyleFormat.Empty || owner == definition && ownsIndent || owner == splitOwner)
            && !owner.FontAliases.Any && FindNamed(true, owner.Parent) is { } parent)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            owner = parent;
        }
        var paint = owner.Patch.Run;
        if (owner == definition || paint.Color is null || owner.FontAliases.Any
            || owner.Patch != WordStyleFormat.Empty with { Run = new() { Color = paint.Color, Opacity = paint.Opacity } }
            || (sourceFont.Color, sourceFont.Opacity) != (paint.Color, paint.Opacity)
            || sourceFont is not { AutomaticColor: not true, Outline: not true, Relief: null or WordFontRelief.None, Shadow: null })
        { return default; }

        // Every native basedOn link must leave paint at the same authored owner.
        for (var item = definition; item != owner && item is not null && !item.UsesInheritedNoteParagraphPaint;
            item = FindNamed(true, item.Parent))
        { item.UsesInheritedNoteParagraphPaint = true; }
        if (splitOwner is not null)
        {
            definition.UsesInheritedNoteParagraphIndents = true;
            splitOwner.UsesInheritedNoteParagraphIndents = true;
        }
        return (paint, ownsIndent);

        static bool HasOnlyNoteIndents(TextStyleDefinition style)
        {
            var local = style.Patch.Paragraph;
            return (local.FirstLine is null ? local.AutomaticFirstLineIndent is null : local.AutomaticFirstLineIndent != true)
                && local is { Left: > 0, Right: null } or { Left: null, Right: > 0 } or { Left: null, Right: null, FirstLine: not null }
                && style.Patch == WordStyleFormat.Empty with
                {
                    Paragraph = new()
                    {
                        Left = local.Left, Right = local.Right, FirstLine = local.FirstLine,
                        AutomaticFirstLineIndent = local.AutomaticFirstLineIndent
                    }
                };
        }
    }

    public bool UseNamedNoteEmphasis(TextStyleDefinition? definition, WordRunFormat format)
    {
        if (definition is not { Key.Scope: TextStyleScope.Named, NamedTabOwner: { } owner,
                Patch.Run: { Bold: true, Italic: true, Color: not null } local }
            || definition.Parent != owner.Key.Name
            || SourceDefault.Run is { Bold: true } or { Italic: true }
            || format is not { Shadow: null, Outline: null, Relief: null, Combination.Active.Mode: null,
                AutomaticColor: false, Opacity: null or 100000 }
            || format.Opacity != local.Opacity) { return false; }
        // Native style bold and italic toggle. An already emphatic ancestor would
        // change the initial rendering when the direct run overrides are removed.
        for (var parent = owner; parent is not null; parent = FindNamed(true, parent.Parent))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (parent.Patch.Run is { Bold: true } or { Italic: true }) { return false; }
        }
        return true;
    }

    public bool StyleInheritsNamedTabs(TextStyleDefinition definition) => definition.UsesInheritedNamedTabs
        || definition.HasPlainNamedTabPath && definition.NamedTabOwner is { UsesNamedTabPath: true } owner
            && !ReferenceEquals(definition, owner);

    public bool StyleUsesNamedTabIndents(TextStyleDefinition definition, WordParagraphFormat paragraph)
        => definition.UsesInheritedNamedTabIndents
            || !RelativeTabs && paragraph.Left is > 0 && definition.HasPlainNamedTabPath
                && definition.NamedTabOwner is { UsesNamedTabPath: true };

    public void UseWriterBodyTextName(TextStyleDefinition body) => writerBodyText = body;
    public void UseWriterStandardName(TextStyleDefinition standard, bool keepSingleSpacingLive)
    { writerStandard = standard; writerStandardSingleSpacing = keepSingleSpacingLive; }

    public void RecordWriterContextualStandard(TextStyleDefinition standard) => writerContextualStandard = standard;

    public bool InheritsWriterBodyFace(TextStyleDefinition? definition, WordStyleFormat format)
        => writerBodyText is { StylesDocument: true } owner
            && definition is { StylesDocument: true, Key: { Scope: TextStyleScope.Named, Paragraph: true, Name: WriterBodyFormattingDefaults.BodyIndentSourceKey },
                DisplayName: WriterBodyFormattingDefaults.BodyIndentSourceName, Parent: WriterBodyTextStyle.SourceKey, FontAliases.Any: false }
            && definition.Patch.Run == WordStyleFormat.Empty.Run
            && format is { ControlsLayout: false, ListStyle: null, DefaultOutline: null,
                Paragraph: { Left: 283, FirstLine: 0, Direction: not ParagraphDirection.RightToLeft, Borders: null } }
            && format.Run.Font is { Length: <= 31 } font && ParagraphFormat(owner).Run.Font == font;

    public bool InheritsWriterListFace(TextStyleDefinition? definition, WordStyleFormat format)
        => writerBodyText is { StylesDocument: true } owner
            && definition is { StylesDocument: true, Key: { Scope: TextStyleScope.Named, Paragraph: true, Name: "List" },
                DisplayName: "List", Parent: WriterBodyTextStyle.SourceKey, FontAliases.Latin: null, Patch.Run.Font: null }
            && WordName(definition) == "List"
            && definition.Patch.Paragraph == WordStyleFormat.Empty.Paragraph
            && format is { ControlsLayout: false, ListStyle: null, DefaultOutline: null,
                Paragraph: { Before: 0, After: 140, LineSpacing: { Value: 276, Rule: WordLineSpacingRule.Auto },
                    Direction: not ParagraphDirection.RightToLeft, Borders: null },
                Run.Font: { Length: > 0 and <= 31 } font }
            && ParagraphFormat(owner).Run.Font == font;

    public bool UseWriterNumberedListFace(TextStyleDefinition? definition, WordStyleFormat format)
    {
        if (definition is not { StylesDocument: false, Key: { Scope: TextStyleScope.ContentAutomatic, Paragraph: true },
                Parent: "List", FontAliases.Any: false, Patch.ListStyle: { Name: "Numbering_20_123" } numbering }
            || definition.Patch != (WordStyleFormat.Empty with { ListStyle = numbering })
            || FindNamed(true, definition.Parent) is not { } nativeList)
        { return false; }
        var parent = ParagraphFormat(nativeList);
        if (!InheritsWriterListFace(nativeList, parent) || format.Run.Font != parent.Run.Font) { return false; }
        definition.UsesInheritedWriterListFace = true;
        return true;
    }

    public bool UseWriterStandardFace(TextStyleDefinition? definition, WordStyleFormat format,
        out bool usesStandardAsianFace, out bool usesStandardComplexSize, out bool usesStandardKerning)
    {
        usesStandardAsianFace = false;
        usesStandardComplexSize = false;
        usesStandardKerning = false;
        if (writerStandard is not { StylesDocument: true } owner || definition is null
            || format is not { ControlsLayout: false, ListStyle: null, DefaultOutline: null,
                Paragraph: { Direction: not ParagraphDirection.RightToLeft, Borders: null },
                Run.Font: { Length: > 0 and <= 31 } font }) { return false; }
        var standardRun = ParagraphFormat(owner).Run;
        if (standardRun.Font != font) { return false; }
        var sameComplexSize = format.Run is { Position: null, ComplexSize.Relative: false }
            && format.Run.ComplexSize == standardRun.ComplexSize;
        var inheritsKerning = standardRun.Kerning is true && format.Run.Kerning is true;
        if (definition == owner)
        {
            usesStandardAsianFace = format.Run.AsianFont is not null;
            usesStandardComplexSize = sameComplexSize;
            usesStandardKerning = inheritsKerning;
            return true;
        }
        if (definition is { StylesDocument: true, Key: { Scope: TextStyleScope.Named, Paragraph: true, Name: "Quotations" },
                DisplayName: "Quotations", Parent: WriterBodyTextStyle.StandardName, FontAliases.Any: false }
            && definition.Patch.Run == WordStyleFormat.Empty.Run
            && format.Run.Size is { Relative: false } && format.Run.Size == standardRun.Size)
        {
            definition.UsesInheritedWriterStandardFace = true;
            definition.UsesInheritedWriterQuotationSize = true;
            return true;
        }
        if (definition is not { StylesDocument: false, Key: { Scope: TextStyleScope.ContentAutomatic, Paragraph: true },
                Parent: WriterBodyTextStyle.StandardName, FontAliases.Any: false }
            || definition.Patch.Paragraph != WordStyleFormat.Empty.Paragraph
            || definition.Patch.Run != WordStyleFormat.Empty.Run with { Bold = true }) { return false; }
        definition.UsesInheritedWriterStandardFace = true;
        definition.UsesInheritedWriterStandardComplexSize = sameComplexSize;
        definition.UsesInheritedWriterStandardKerning = inheritsKerning;
        usesStandardComplexSize = sameComplexSize;
        usesStandardKerning = inheritsKerning;
        return true;
    }

    public bool UseWriterHeadingFace(TextStyleDefinition? definition, WordStyleFormat format, bool title)
    {
        if (definition is not { StylesDocument: true, Key: { Scope: TextStyleScope.Named, Paragraph: true },
                Parent: "Heading", Next: WriterBodyTextStyle.SourceKey, FontAliases.Latin: null, Patch.Run.Font: null }
            || !(title ? IsTitleRole(definition, format) : IsHeadingRole(definition, format))
            || format is not { ControlsLayout: false, ListStyle: null, Paragraph: { Borders: null,
                Direction: not ParagraphDirection.RightToLeft }, Run.Font: { Length: > 0 and <= 31 } font }
            || LookupNamed(true, "Heading") is not { StylesDocument: true, Parent: WriterBodyTextStyle.StandardName } owner
            || WordName(owner) != "Heading" || ParagraphFormat(owner).Run.Font != font)
        { return false; }
        definition.UsesInheritedWriterHeadingFace = true;
        return true;

        bool IsTitleRole(TextStyleDefinition style, WordStyleFormat resolved)
            => style.Key.Name is ("Title" or "Subtitle") && WordName(style) == style.Key.Name
                && style.Patch.Run.Size is { Relative: false }
                && resolved is { DefaultOutline: null, Paragraph: { OutlineLevel: null, Alignment: "center" } };

        bool IsHeadingRole(TextStyleDefinition style, WordStyleFormat resolved)
            => style.Patch.DefaultOutline is >= 1 and <= 9 && style.Key.Name is { Length: 12 } name
                && name.StartsWith("Heading_20_", StringComparison.Ordinal) && name[^1] - '0' == style.Patch.DefaultOutline
                && style.DisplayName == "Heading " + name[^1] && WordName(style).Equals(style.DisplayName, StringComparison.Ordinal)
                && resolved.Paragraph.OutlineLevel == style.Patch.DefaultOutline - 1;
    }

    public bool InheritsWriterCaptionFace(TextStyleDefinition? definition, WordStyleFormat format)
        => definition is { StylesDocument: true, Key: { Scope: TextStyleScope.Named, Paragraph: true, Name: "Caption" },
                Parent: WriterBodyTextStyle.StandardName, Patch.Run.Font: null }
            && WordName(definition) == "Caption"
            && FindNamed(true, definition.Parent) is { StylesDocument: true, Parent: null } owner
            && WordName(owner) is (WriterBodyTextStyle.StandardName or WriterBodyTextStyle.NormalName)
            && format is { ControlsLayout: false, ListStyle: null, DefaultOutline: null,
                Paragraph: { Before: 120, After: 120, SuppressLineNumbers: true, ContextualSpacing: false,
                    Direction: not ParagraphDirection.RightToLeft, Borders: null },
                Run: { Font: { Length: > 0 and <= 31 } font, Italic: true } }
            && ParagraphFormat(owner).Run.Font == font;

    public void UseWriterPreformattedFace(TextStyleDefinition style) => writerPreformatted = style;

    public bool InheritsWriterPreformattedFace(TextStyleDefinition? definition, WordStyleFormat format)
        => writerStandard is not null && definition is not null && definition == writerPreformatted
            && WordName(definition) == definition.DisplayName
            && definition.Patch.Run.Font is { Length: > 0 and <= 31 } font && format.Run.Font == font
            && format is { ControlsLayout: false, ListStyle: null, DefaultOutline: null,
                Paragraph: { Before: 0, After: 0, ContextualSpacing: false, Borders: null,
                    Direction: not ParagraphDirection.RightToLeft } };

    public bool UseWriterHyperlinkStyle(TextStyleDefinition definition, WordRunFormat format)
    {
        if (definition is not { StylesDocument: true, Key: { Scope: TextStyleScope.Named, Family: TextStyleFamily.Character, Name: "Internet_20_link" },
                DisplayName: "Internet link", Parent: null, FontAliases.Any: false }
            || format is not { Color: not null, AutomaticColor: false, Opacity: 100000,
                Underline: { Pattern: OdfLinePattern.Solid, Type: null or OdfLineType.Single,
                    Bold: not true, WordsOnly: not true, Color: null or "auto" } }
            || format != WordStyleFormat.Empty.Run with
                { Color = format.Color, AutomaticColor = false, Opacity = format.Opacity, Underline = format.Underline })
        { return false; }
        if (writerHyperlinkNameChecked) { return writerHyperlink == definition; }
        writerHyperlinkNameChecked = true;
        foreach (var existing in Definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (WordName(existing).Equals(NativeHyperlinkName, StringComparison.OrdinalIgnoreCase))
            { return false; }
        }
        writerHyperlink = definition;
        return true;
    }

    public bool InheritsWriterStandardSingleSpacing(TextStyleDefinition? value) => writerStandardSingleSpacing && value == writerStandard;

    public string EmittedWordName(TextStyleDefinition value)
        => writerContextualStandardOwnsSize && value == writerContextualStandard
            ? WriterBodyTextStyle.NormalName : WordName(value);

    public string WordName(TextStyleDefinition value) => value == writerStandard ? WriterBodyTextStyle.NormalName
        : value == writerBodyText ? WriterBodyTextStyle.NativeName
        : value == writerHyperlink ? NativeHyperlinkName
        : repairedWordNames?.GetValueOrDefault(value.Id) ?? value.DisplayName;
    public string WordAsianName(TextStyleDefinition? value) => value is null ? "Default" + WordStyleNames.AsianSuffix
        : repairedWordNames?.GetValueOrDefault(DocxWriter.AsianStyleId(value.Id)) ?? value.DisplayName + WordStyleNames.AsianSuffix;
    public string WordContextualName(TextStyleDefinition? value) => value is null ? "Default" + WordStyleNames.ContextualSuffix
        : repairedWordNames?.GetValueOrDefault(DocxWriter.ContextualStyleId(value.Id)) ?? value.DisplayName + WordStyleNames.ContextualSuffix;
    public bool HasContextualVariant(TextStyleDefinition value)
        => HasContextualSpacing && value.Key.Paragraph && value.Key.Scope == TextStyleScope.Named
            && !value.UsesIndependentAuthoredContextualSpacing;

    public void PrepareWordNames(IMemoryBudget budget)
    {
        using var displayMemory = hasNamedParagraphDisplayAliases ? context.Reserve(budget, 0) : null;
        var hasCollisions = false;
        Dictionary<string, (TextStyleDefinition Primary, bool Reported)>? displayOwners = null;
        if (displayMemory is not null)
        {
            foreach (var value in Definitions)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var name = value.DisplayName;
                if (!IsNamedParagraph(value) || name == value.Key.Name || !WordStyleNames.Fits(name)) { continue; }
                if (displayOwners?.ContainsKey(name) == true) { hasCollisions = true; continue; }

                // An unchanged key already owns this display name, even if it is declared later.
                var primary = LookupNamed(true, name) is { } exact && exact.DisplayName == name ? exact : value;
                hasCollisions |= primary != value;
                context.Grow(displayMemory, 256L * ((displayOwners?.Count ?? 0L) + 1));
                (displayOwners ??= new(StringComparer.Ordinal)).Add(name, (primary, false));
            }
        }
        if (!hasCollisions && !Definitions.Any(value => !WordStyleNames.Fits(value.DisplayName)
            || HasAsianFormatting && !FitsVariant(value.DisplayName, WordStyleNames.AsianSuffix)
            || HasContextualVariant(value) && !FitsVariant(value.DisplayName, WordStyleNames.ContextualSuffix))) { return; }

        using var scratch = context.Reserve(budget, 65536);
        var names = new WordStyleNames(scratch, context);
        if (HasAsianFormatting) { names.Add(WordAsianName(null)); }
        if (HasContextualSpacing) { names.Add(WordContextualName(null)); }
        foreach (var value in Definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var name = value.DisplayName;
            if (!WordStyleNames.Fits(name)) { continue; }
            names.Add(WordName(value));
            if (HasAsianFormatting && FitsVariant(name, WordStyleNames.AsianSuffix)) { names.Add(WordAsianName(value)); }
            if (HasContextualVariant(value) && FitsVariant(name, WordStyleNames.ContextualSuffix)) { names.Add(WordContextualName(value)); }
        }

        var part = context.Part;
        try
        {
            foreach (var value in Definitions)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var renamed = !WordStyleNames.Fits(value.DisplayName);
                if (renamed)
                {
                    context.Part = value.Part;
                    context.Unsupported("Word cannot preserve the declared text style name. Lossy conversion uses a distinct native name and keeps the style bindings.");
                    RetainName(value.Id, names.Replacement(value.DisplayName, value.Id, "", value.Key.Name));
                }
                else if (hasCollisions && IsNamedParagraph(value)
                    && displayOwners?.TryGetValue(value.DisplayName, out var owner) == true && owner.Primary != value)
                {
                    if (!owner.Reported)
                    {
                        context.Part = value.Part;
                        context.Unsupported("Named paragraph styles share a declared text style name. Lossy conversion uses distinct native names and keeps the style bindings.");
                        displayOwners[value.DisplayName] = (owner.Primary, true);
                    }
                    renamed = true;
                    RetainName(value.Id, names.Replacement(value.DisplayName, value.Id, "", value.Key.Name));
                }
                if (HasAsianFormatting) { PrepareVariant(value, renamed, DocxWriter.AsianStyleId(value.Id), WordStyleNames.AsianSuffix); }
                if (HasContextualVariant(value)) { PrepareVariant(value, renamed, DocxWriter.ContextualStyleId(value.Id), WordStyleNames.ContextualSuffix); }
            }
        }
        finally { context.Part = part; }

        static bool IsNamedParagraph(TextStyleDefinition value) => value.Key.Paragraph && value.Key.Scope == TextStyleScope.Named;
        static bool FitsVariant(string name, string suffix) => name.Length <= WordStyleNames.MaximumLength - suffix.Length;

        void PrepareVariant(TextStyleDefinition value, bool renamed, string id, string suffix)
        {
            var primary = WordName(value);
            if (!renamed && FitsVariant(primary, suffix)) { return; }
            if (FitsVariant(primary, suffix))
            {
                var generated = primary + suffix;
                if (names.Add(generated)) { RetainName(id, generated); return; }
            }
            RetainName(id, names.Replacement(value.DisplayName, id, suffix, value.Key.Name));
        }

        void RetainName(string id, string name)
        {
            Retain(512 + name.Length * 4L);
            (repairedWordNames ??= new(StringComparer.Ordinal)).Add(id, name);
        }
    }

    private bool RequiresDirectMargins(TextStyleDefinition style)
    {
        if (!style.Key.Paragraph || style.Key.Scope == TextStyleScope.Named) { return false; }
        var local = style.Patch.Paragraph;
        if ((local.Before is null) == (local.After is null) || FindNamed(true, style.Parent) is not { Parent: not null } parent) { return false; }
        var declared = parent.Patch.Paragraph;
        var inherited = ParagraphFormat(parent).Paragraph;
        // Writer can lose the opposite margin if the immediate style doesn't declare it.
        // Word can drop equal-valued direct overrides when editing that base style.
        return local.Before is { } before
            ? declared.After is null && inherited.After != 0 && before != inherited.Before
            : declared.Before is null && inherited.Before != 0 && local.After != inherited.After;
    }

    public TextStyleDefinition? Find(bool paragraph, string? name)
        => Find(paragraph, name, false);

    public TextStyleDefinition? FindNamed(bool paragraph, string? name)
    {
        if (name is null) { return null; }
        if (LookupNamed(paragraph, name) is { } value) { return value; }
        context.Invalid("A referenced named text style is missing or belongs to another family.");
        return null;
    }

    public TextStyleDefinition? LookupNamed(bool paragraph, string name)
        => definitions.GetValueOrDefault(new(paragraph ? TextStyleFamily.Paragraph : TextStyleFamily.Character, TextStyleScope.Named, name));

    public TextStyleDefinition? LookupParagraph(string name, bool document) => FindDefined(TextStyleFamily.Paragraph, name, document);

    public TextStyleDefinition? CommonParagraphStyle(TextStyleDefinition? value)
        => value?.Key.Scope == TextStyleScope.Named ? value : FindNamed(true, value?.Parent);

    // Next-paragraph links are editing metadata, not inherited formatting. An automatic
    // style's named parent supplies its editor identity; a named child defaults to itself.
    public TextStyleDefinition? NextParagraphStyle(TextStyleDefinition value)
        => FindNamed(true, CommonParagraphStyle(value)?.Next);

    public TextStyleDefinition? Find(bool paragraph, string? name, bool stylesDocument)
        => Find(paragraph ? TextStyleFamily.Paragraph : TextStyleFamily.Character, name, stylesDocument);

    public WordStyleFormat RubyFormat(string? name, bool stylesDocument)
    {
        var baseline = defaults.TryGetValue(TextStyleFamily.Ruby, out var value) ? Resolve(value) : WordStyleFormat.Empty;
        return Find(TextStyleFamily.Ruby, name, stylesDocument) is { } style ? baseline.Overlay(Resolve(style)) : baseline;
    }

    private TextStyleDefinition? Find(TextStyleFamily family, string? name, bool stylesDocument)
    {
        if (name is null) { return null; }
        if (FindDefined(family, name, stylesDocument) is { } value) { return value; }
        context.Invalid("A referenced text style is missing or belongs to another family.");
        return null;
    }

    public TextStyleDefinition? FindRevisionStyle(string name)
    {
        if (FindDefined(TextStyleFamily.Character, name, false) is { } character) { return character; }
        if (FindDefined(TextStyleFamily.Paragraph, name, false) is not null)
        { context.Unsupported("Tracked paragraph formatting has no qualified native mapping; the current formatting is retained."); }
        else { context.Invalid("A formatting change references a missing prior text style."); }
        return null;
    }

    private TextStyleDefinition? FindDefined(TextStyleFamily family, string name, bool stylesDocument)
        => definitions.GetValueOrDefault(new(family, stylesDocument ? TextStyleScope.StylesAutomatic : TextStyleScope.ContentAutomatic, name))
            ?? definitions.GetValueOrDefault(new(family, TextStyleScope.Named, name));
    private WordStyleFormat Resolve(TextStyleDefinition value)
    {
        if (value.Resolved is { } known) { return known; }
        // The table reservation covers a full inheritance path, hash set and resolved copies.
        // Walk iteratively: arbitrary source depth must not consume the native call stack.
        var path = new List<TextStyleDefinition>();
        var visiting = new HashSet<TextStyleKey>();
        var current = value;
        var hasNamedIndentChain = false;
        var hasNamedFixedLineChain = false;
        TextStyleDefinition? namedKeepOwner = null;
        TextStyleDefinition? namedKeepLinesOwner = null;
        TextStyleDefinition? namedAlignmentOwner = null;
        var hasPlainNamedRightAlignmentChain = false;
        var alignmentPath = NamedAlignmentPath.None;
        TextStyleDefinition? namedPageBreakOwner = null;
        TextStyleDefinition? namedTabOwner = null;
        var hasPlainNamedTabPath = false;
        WordStyleFormat result;
        while (true)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (current.Resolved is { } cached)
            {
                result = cached;
                hasNamedIndentChain = current.HasNamedIndentChain;
                hasNamedFixedLineChain = current.HasNamedFixedLineChain;
                namedKeepOwner = current.NamedKeepOwner;
                namedKeepLinesOwner = current.NamedKeepLinesOwner;
                namedAlignmentOwner = current.NamedAlignmentOwner;
                hasPlainNamedRightAlignmentChain = current.HasPlainNamedRightAlignmentChain;
                alignmentPath = current.AlignmentPath;
                namedPageBreakOwner = current.NamedPageBreakOwner;
                namedTabOwner = current.NamedTabOwner;
                hasPlainNamedTabPath = current.HasPlainNamedTabPath;
                break;
            }
            if (!visiting.Add(current.Key)) { context.Part = current.Part; context.Invalid("Text style inheritance contains a cycle."); }
            path.Add(current);
            if (current.Parent is { } parent)
            {
                if (!definitions.TryGetValue(new(current.Key.Family, TextStyleScope.Named, parent), out var ancestor))
                {
                    context.Part = current.Part;
                    context.Invalid("The named parent of a text style is missing.");
                }
                current = ancestor;
            }
            else { result = WordStyleFormat.Empty; break; }
        }
        for (var index = path.Count - 1; index >= 0; index--)
        {
            var item = path[index];
            var patch = item.Patch;
            if (item.Key.Paragraph && FindNamed(true, item.Parent) is { } paragraphParent)
            { paragraphParent.HasDerivedParagraphStyle = true; }
            if (item.Key is { Paragraph: true, Scope: TextStyleScope.Named })
            {
                item.NearestFormattedNamedParagraph = patch == WordStyleFormat.Empty && !item.FontAliases.Any
                    ? FindNamed(true, item.Parent)?.NearestFormattedNamedParagraph : item;
            }
            var part = context.Part; context.Part = item.Part;
            if (item.FontAliases.Any)
            {
                patch = patch with { Run = ResolveFonts(patch.Run, item.FontAliases, item.StylesDocument) };
            }
            if (patch.Run.HasRelativeSizes)
            {
                var fallback = defaults.TryGetValue(item.Key.Family, out var standard) && !ReferenceEquals(standard, item)
                    ? Resolve(standard).Run : Initial.Run;
                patch = patch with { Run = ResolveSizes(patch.Run, result.Run, fallback) };
            }
            context.Part = part;
            var inheritsKeep = result.Paragraph.KeepNext is not null;
            var inheritsKeepLines = result.Paragraph.KeepLines is not null;
            var inheritedAlignment = result.Paragraph.Alignment;
            var inheritsPageBreak = result.Paragraph.BreakBefore is not null;
            var inheritsTabs = result.Paragraph.Tabs is not null;
            result = result.Overlay(patch);
            if (useNamedKeepGraph && item.Key.Paragraph && patch.Paragraph.KeepNext is { } ownKeep)
            {
                // Word can normalize local values during the owner's edit/save cycle.
                // Keep the entire inherited path materialized when any descendant overrides it.
                if (namedKeepOwner is not null) { namedKeepOwner.HasNamedKeepOverride = true; }
                else if (ownKeep && !inheritsKeep && item.Key.Scope == TextStyleScope.Named && SupportsNamedLineGeometry(result))
                { namedKeepOwner = item; }
            }
            item.NamedKeepOwner = namedKeepOwner;
            if (useNamedKeepLinesGraph && item.Key.Paragraph)
            {
                if (patch.Paragraph.KeepLines is { } ownKeepLines)
                {
                    if (namedKeepLinesOwner is not null) { namedKeepLinesOwner.HasNamedKeepLinesOverride = true; }
                    else if (ownKeepLines && !inheritsKeepLines && item.Key.Scope == TextStyleScope.Named
                        && (SupportsNamedKeepLines(result, item, namedKeepOwner)
                            || namedKeepOwner is not null && IsSplitKeepLinesOwner(item, namedKeepOwner)
                                && SupportsNamedKeepLineGeometry(result)))
                    { namedKeepLinesOwner = item; }
                }
                else if (namedKeepLinesOwner is not null && item.Key.Scope == TextStyleScope.Named
                    && item.Parent == namedKeepLinesOwner.Key.Name
                    && SupportsNamedKeepLines(result, namedKeepLinesOwner, namedKeepOwner))
                { namedKeepLinesOwner.HasPlainNamedKeepLinesChild = true; }
            }
            item.NamedKeepLinesOwner = namedKeepLinesOwner;
            if (namedKeepOwner is not null && namedKeepLinesOwner is not null
                && item.Key is { Paragraph: true, Scope: TextStyleScope.Named }
                && item.FollowsNamedPagination
                && (item.Patch.Paragraph.Left is null || result.Paragraph is { Right: null or 0, FirstLine: null or 0 })
                && FindNamed(true, item.Parent) is { } keepParent)
            {
                var followsParent = keepParent.FollowsNamedPagination;
                item.NamedKeepPathAncestor = followsParent ? keepParent.NamedKeepPathAncestor : keepParent;
                item.NamedKeepPathHasLeftIndent = result.Paragraph is { Right: null or 0, FirstLine: null or 0 }
                    && (item.Patch.Paragraph.Left is > 0 || followsParent && keepParent.NamedKeepPathHasLeftIndent);
            }
            if (useNamedAlignmentGraph && item.Key.Paragraph)
            {
                if (patch.Paragraph.Alignment is { } alignment)
                {
                    var startsAlignment = inheritedAlignment is null && (alignment is "center" or "right" or "both"
                        || patch.Paragraph.HasLogicalAlignment
                            && patch.Paragraph.Direction is ParagraphDirection.LeftToRight or ParagraphDirection.RightToLeft);
                    // A physical left reset can own its plain child across an unchanged named right chain.
                    var resetsRight = alignment == "left" && inheritedAlignment == "right" && hasPlainNamedRightAlignmentChain;
                    if (namedAlignmentOwner is { AlignmentOverrides: not NamedAlignmentOverrides.Other } previous)
                    {
                        var simpleReset = resetsRight && item.Key.Scope == TextStyleScope.Named && item.Parent == previous.Key.Name
                            && patch == WordStyleFormat.Empty with { Paragraph = new() { Alignment = "left" } };
                        previous.AlignmentOverrides = simpleReset ? NamedAlignmentOverrides.LeftReset : NamedAlignmentOverrides.Other;
                    }
                    var ownsIndents = startsAlignment && OwnsNamedAlignmentIndents(patch.Paragraph, result);
                    if ((startsAlignment || resetsRight) && item.Key.Scope == TextStyleScope.Named
                        && (ownsIndents || SupportsNamedAlignment(result)))
                    { namedAlignmentOwner = item; }
                    hasPlainNamedRightAlignmentChain = alignment == "right" && !ownsIndents && ReferenceEquals(namedAlignmentOwner, item);
                    alignmentPath = (ownsIndents || patch.Paragraph.HasLogicalAlignment) && ReferenceEquals(namedAlignmentOwner, item)
                        ? NamedAlignmentPath.Owner : NamedAlignmentPath.None;
                }
                else
                {
                    var plainNamed = item.Key.Scope == TextStyleScope.Named && patch == WordStyleFormat.Empty;
                    if (namedAlignmentOwner is { Patch.Paragraph.Alignment: "center" or "right" } spacingOwner
                        && IsNamedAlignmentSpacingChild(item, spacingOwner) && SupportsNamedAlignment(result))
                    { spacingOwner.HasNamedAlignmentSpacingChild = true; }
                    hasPlainNamedRightAlignmentChain &= plainNamed;
                    if (plainNamed && namedAlignmentOwner is not null && item.Parent == namedAlignmentOwner.Key.Name)
                    { namedAlignmentOwner.HasPlainNamedAlignmentChild = true; }

                    alignmentPath = plainNamed && item.IndentOwnership == StyleIndentOwnership.NamedChild
                        && item.Patch == WordStyleFormat.Empty
                        ? alignmentPath switch
                        {
                            NamedAlignmentPath.Owner => NamedAlignmentPath.Child,
                            NamedAlignmentPath.Child or NamedAlignmentPath.Descendant => NamedAlignmentPath.Descendant,
                            _ => NamedAlignmentPath.None
                        }
                        // A terminal automatic child follows the graph without declaring it.
                        : alignmentPath != NamedAlignmentPath.None && item.AuthorsPairedMarginsForAlignment
                            ? NamedAlignmentPath.Child
                            : NamedAlignmentPath.None;
                    if (alignmentPath == NamedAlignmentPath.Descendant
                        && namedAlignmentOwner is { AlignmentGraph: NamedAlignmentGraph.None })
                    {
                        // Direction must stay live from the first ordinary use, even when deeper descendants appear later.
                        namedAlignmentOwner.AlignmentGraph = NamedAlignmentGraph.Declared;
                    }
                }
            }
            item.NamedAlignmentOwner = namedAlignmentOwner;
            item.HasPlainNamedRightAlignmentChain = hasPlainNamedRightAlignmentChain;
            item.AlignmentPath = alignmentPath;
            if (useNamedPageBreakGraph && item.Key.Paragraph)
            {
                if (namedPageBreakOwner is null)
                {
                    if (!inheritsPageBreak && item.Key.Scope == TextStyleScope.Named
                        && patch.Paragraph.BreakBefore == "page" && SupportsNamedPageBreak(result))
                    { namedPageBreakOwner = item; }
                }
                else if (item.Key.Scope != TextStyleScope.Named || item.Parent != namedPageBreakOwner.Key.Name)
                { namedPageBreakOwner.HasIncompatiblePageBreakChild = true; }
                else if (item.Patch == WordStyleFormat.Empty)
                { namedPageBreakOwner.HasPlainPageBreakChild = true; }
                else if (!IsPlainPageBreakReset(item.Patch))
                { namedPageBreakOwner.HasIncompatiblePageBreakChild = true; }
            }
            item.NamedPageBreakOwner = namedPageBreakOwner;
            if (useNamedTabGraph && item.Key.Paragraph)
            {
                var passesTabIndents = PassesNamedTabIndents(item);
                if (passesTabIndents && FindNamed(true, item.Parent) is { } tabParent)
                { item.NamedTabIndentAncestor = tabParent.NamedTabIndentAncestor ?? tabParent; }
                if (patch.Paragraph.Tabs is { } ownTabs)
                {
                    hasPlainNamedTabPath = false;
                    // Word clears inherited stops by position. Moving the owner's stops can
                    // expose them again, even when the descendant's source set is empty.
                    if (namedTabOwner is not null) { namedTabOwner.HasNamedTabReplacement = true; }
                    else if (!inheritsTabs && item.Key.Scope == TextStyleScope.Named && SupportsNamedTabOwner(item, result)
                        && ownTabs.All(stop => stop.Position > 0
                            && (stop.Alignment is "left" or "center" or "right"
                                || !RelativeTabs && result.Paragraph.Left is > 0 && stop.Alignment == "decimal"
                                    && result.HasNativeTabDelimiter(stop))
                            && (stop.Leader is "none" or "dot"
                                || !RelativeTabs && stop.Leader is "hyphen" or "underscore" or "middleDot")))
                    {
                        namedTabOwner = item;
                        hasPlainNamedTabPath = true;
                    }
                }
                else if (namedTabOwner is not null)
                {
                    if (item.Key.Scope == TextStyleScope.Named && item.Parent == namedTabOwner.Key.Name
                        && SupportsNamedTabGeometry(result))
                    { namedTabOwner.HasPlainNamedTabChild = true; }
                    hasPlainNamedTabPath &= passesTabIndents;
                }
            }
            item.NamedTabOwner = namedTabOwner;
            item.HasPlainNamedTabPath = hasPlainNamedTabPath;
            item.HasNamedIndentChain = hasNamedIndentChain = item.IndentOwnership == StyleIndentOwnership.NamedRoot
                || item.IndentOwnership == StyleIndentOwnership.NamedChild && hasNamedIndentChain;
            item.HasNamedFixedLineChain = hasNamedFixedLineChain =
                (item.AuthorsInheritableLineHeight && patch.Paragraph.LineSpacing is { Rule: WordLineSpacingRule.Exact }
                    || item.PlainNamedLineChild && hasNamedFixedLineChain)
                && SupportsNamedLineGeometry(result);
            item.Resolved = result;
        }
        return result;
    }

    public static bool SupportsNamedLineGeometry(WordStyleFormat format) =>
        format.Paragraph is { Tabs: null, Direction: not ParagraphDirection.RightToLeft }
        && SupportsNamedStyleGeometry(format);

    private static bool SupportsNamedKeepLines(WordStyleFormat format, TextStyleDefinition owner, TextStyleDefinition? keepNextOwner)
        => SupportsNamedKeepLineGeometry(format)
            && (format.Paragraph.KeepNext != true || ReferenceEquals(owner, keepNextOwner));

    private static bool SupportsNamedKeepLineGeometry(WordStyleFormat format)
        => SupportsNamedLineGeometry(format)
            && format.Paragraph is { Orphans: <= 1, Widows: <= 1,
                LineSpacing: { Rule: WordLineSpacingRule.Exact, HasCompetingLeading: false } };

    private static bool IsSplitKeepLinesOwner(TextStyleDefinition linesOwner, TextStyleDefinition nextOwner)
        => linesOwner.Parent == nextOwner.Key.Name
            && linesOwner.Patch == WordStyleFormat.Empty with { Paragraph = new() { KeepLines = true } };

    private static bool HasEditableNamedAlignmentSpacing(TextStyleDefinition owner)
        => owner is { HasNamedAlignmentSpacingChild: true, Patch.Paragraph.Direction: ParagraphDirection.LeftToRight }
            && owner is { Patch.Paragraph.Alignment: "center", AlignmentOverrides: NamedAlignmentOverrides.None }
                or { Patch.Paragraph.Alignment: "right", AlignmentOverrides: NamedAlignmentOverrides.LeftReset };

    private static bool IsNamedAlignmentSpacingChild(TextStyleDefinition definition, TextStyleDefinition owner)
        => definition.Parent == owner.Key.Name && OwnsNamedPositiveMarginsWithContextualReset(definition);

    private static bool OwnsNamedPositiveMarginsWithContextualReset(TextStyleDefinition definition)
        => definition.PlainNamedLineChild
            && definition.Patch.Paragraph is { Before: > 0, After: > 0, ContextualSpacing: false } local
            && definition.Patch == WordStyleFormat.Empty with
            { Paragraph = new() { Before = local.Before, After = local.After, ContextualSpacing = false } };

    private static bool SupportsNamedAlignment(WordStyleFormat format) => SupportsNamedStyleGeometry(format)
        && format.Paragraph is { Tabs: null, Left: null or 0, Right: null or 0, FirstLine: null or 0 } paragraph
        && (paragraph.HasLogicalAlignment
            ? paragraph.Direction is ParagraphDirection.LeftToRight or ParagraphDirection.RightToLeft
            : paragraph is { Alignment: "center" or "left" or "right" or "both", Direction: not ParagraphDirection.RightToLeft });

    private static bool OwnsNamedAlignmentIndents(WordParagraphFormat local, WordStyleFormat format)
        => local is { Alignment: "center" or "right", Direction: ParagraphDirection.LeftToRight,
                Left: { } left, Right: > 0, FirstLine: { } first }
            && left > 0 && first >= -left && SupportsNamedStyleGeometry(format)
            && format.Paragraph is { Direction: ParagraphDirection.LeftToRight, Tabs: null }
            && (format.Paragraph.Alignment, format.Paragraph.Left, format.Paragraph.Right, format.Paragraph.FirstLine)
                == (local.Alignment, local.Left, local.Right, local.FirstLine);

    private static bool SupportsNamedPageBreak(WordStyleFormat format)
        => SupportsNamedLineGeometry(format with { Paragraph = format.Paragraph with { BreakBefore = null } });

    private static bool IsPlainPageBreakReset(WordStyleFormat patch)
        => patch.Paragraph is { BreakBefore: "auto", BreakAfter: null or "auto" }
            && patch with { Paragraph = patch.Paragraph with { BreakBefore = null, BreakAfter = null } } == WordStyleFormat.Empty;

    private bool SupportsNamedTabOwner(TextStyleDefinition definition, WordStyleFormat format)
    {
        if (!SupportsNamedTabGeometry(format)) { return false; }
        if (format.Paragraph.Left is not > 0) { return true; }
        if (definition.Parent is null) { return false; }
        var local = definition.Patch.Paragraph;
        var parent = FindNamed(true, definition.Parent);
        var indentParent = local.Left is null && parent?.NamedTabIndentAncestor is { } ancestorStyle
            ? ancestorStyle : parent;

        // Word inherits omitted w:ind attributes independently, including local zero overrides.
        var partial = indentParent is { Parent: not null, Patch.Paragraph: { Left: > 0, Right: > 0, FirstLine: > 0 } ancestor }
            && ancestor.Left == format.Paragraph.Left && local.Left is null
            && local is { Right: >= 0, FirstLine: null or >= 0 } or { Right: null, FirstLine: >= 0 };
        var indent = local is { Left: null, Right: null, FirstLine: null } && indentParent is { Parent: not null }
            ? indentParent.Patch.Paragraph : local;
        var complete = indent.Left == format.Paragraph.Left
            && (!HasAdditionalTabIndents(format.Paragraph)
                || indent is { Right: not null, FirstLine: not null }
                    && (indent.Right, indent.FirstLine) == (format.Paragraph.Right, format.Paragraph.FirstLine));
        if ((partial || complete) && parent != indentParent) { definition.NamedTabIndentAncestor = indentParent; }
        return partial || complete;
    }

    private static bool PassesNamedTabIndents(TextStyleDefinition item)
    {
        if (item is not { Key.Scope: TextStyleScope.Named, Parent: not null }) { return false; }
        if (item.Patch == WordStyleFormat.Empty) { return item.IndentOwnership == StyleIndentOwnership.NamedChild; }
        // Local emphasis and opaque color leave the tab and indent declarations on their named owners.
        var run = item.Patch.Run;
        return (run.Opacity is null || run is { Opacity: 100000, Color: not null })
            && item.Patch == WordStyleFormat.Empty with
            { Run = new() { Bold = run.Bold, Italic = run.Italic, Color = run.Color, Opacity = run.Opacity } };
    }

    private static bool HasAdditionalTabIndents(WordParagraphFormat paragraph)
        => paragraph.Right is > 0 || paragraph.FirstLine is > 0;

    private bool SupportsNamedTabGeometry(WordStyleFormat format) => SupportsNamedStyleGeometry(format)
        && format.Paragraph is { Tabs.Count: > 0, Alignment: null or "left" or "start",
            Direction: not ParagraphDirection.RightToLeft } paragraph
        && (paragraph is { Left: null or 0, Right: null or 0, FirstLine: null or 0 }
            || !RelativeTabs && paragraph is { Left: > 0, Right: null or >= 0, FirstLine: null or >= 0 });

    private static bool SupportsNamedStyleGeometry(WordStyleFormat format) => format is
    {
        ControlsLayout: false, ListStyle: null, DefaultOutline: null,
        Paragraph: { Borders: null, ContextualSpacing: not true, SnapToGrid: not true, AutomaticFirstLineIndent: not true }
    };

    private void Admit(long characters)
        => Retain(checked(4096 + characters * 8));

    private void Retain(long bytes)
    {
        retained = checked(retained + bytes);
        context.Grow(reservation, checked((retained + 65535) / 65536 * 65536));
    }

    public void CheckAutomaticTabGrid(int leadingIndent)
    {
        // An absent source interval/origin leaves editor defaults unspecified. Diagnose
        // a declared periodic grid rather than guessing its phase from those defaults.
        if (DefaultTabStop == 0)
        { context.Unsupported("Zero-distance automatic tab advance has no qualified native layout; the stored interval is retained."); }
        else if (RelativeTabs && (DefaultTabStop is not null || hasTabOrigin) && leadingIndent % (DefaultTabStop ?? 720) != 0)
        { context.Unsupported("An indent-relative automatic tab grid with this phase has no native paragraph origin; explicit stops and the global interval are retained."); }
    }

    public WordStyleFormat Format(TextStyleDefinition value) => Resolve(value);
    public WordStyleFormat ParagraphFormat(TextStyleDefinition value) => Default.Overlay(Resolve(value));
    public WordRunFormat ParagraphSourceFont(TextStyleDefinition? value) => value is null ? SourceDefault.Run : SourceDefault.Run.Overlay(Resolve(value).Run);
    public WordStyleFormat ParagraphFormat(TextStyleDefinition? value, WordStyleFormat inherited)
        => Default.Overlay(inherited).Overlay(value is null ? WordStyleFormat.Empty : Resolve(value));
    public WordRunFormat ParagraphSourceFont(TextStyleDefinition? value, WordRunFormat inherited)
        => SourceDefault.Run.Overlay(inherited).Overlay(value is null ? WordStyleFormat.Empty.Run : Resolve(value).Run);
    public WordRunFormat ResolveFonts(WordRunFormat run, TextFontAliases aliases, bool document) => !aliases.Any ? run : run with
    {
        Font = FontName(document, aliases.Latin) ?? run.Font,
        AsianFont = FontName(document, aliases.Asian) ?? run.AsianFont,
        ComplexFont = FontName(document, aliases.Complex) ?? run.ComplexFont
    };
    public string? FontName(bool document, string? alias)
    {
        if (alias is null) { return null; }
        if (!fonts.TryGetValue((document, alias), out var family) && (document || !fonts.TryGetValue((true, alias), out family)))
        { context.Invalid("A referenced font-face declaration is missing."); }
        return family;
    }
    public WordRunFormat ResolveSizes(WordRunFormat patch, WordRunFormat parent, WordRunFormat fallback)
        => !patch.HasRelativeSizes ? patch : patch with
        {
            Size = patch.Size?.Resolve(parent.Size ?? fallback.Size, context),
            AsianSize = patch.AsianSize?.Resolve(parent.AsianSize ?? fallback.AsianSize, context),
            ComplexSize = patch.ComplexSize?.Resolve(parent.ComplexSize ?? fallback.ComplexSize, context)
        };
    public void Dispose() => reservation.Dispose();
}
