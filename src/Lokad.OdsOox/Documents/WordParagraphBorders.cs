using System.Xml;
using static Lokad.OdsOox.DocxWriter;

namespace Lokad.OdsOox;

internal readonly record struct WordParagraphBorderSide(WordBorder? Stroke, int? Padding, OdtDoubleBorderWidths? Widths)
{
    private (string Style, int Size, bool Exact)? NativeWidths { get; } =
        Stroke?.Style == "double" && Widths is { Absolute: true } physical ? physical.Native() : null;
    public WordBorder? NativeStroke => NativeWidths is { } width && Stroke is { } stroke
        ? stroke with { Style = width.Style, Size = width.Size } : Stroke;
    public bool Visible => Stroke?.Visible == true;
    public bool HasUnmatchedWidths => NativeWidths is { Exact: false };
    public bool HasPixelWidths => Stroke?.Style == "double" && Widths is { Absolute: false };
    public bool HasClampedImplicitWidth => NativeWidths is null && Stroke?.DeferredWidthWarning == true;
    public int Space => Math.Min(31, (int)((Padding.GetValueOrDefault() + 10L) / 20));
    public long Inset => Padding.GetValueOrDefault() +
        (NativeWidths is not null ? Widths.GetValueOrDefault().Twips : Stroke is { Visible: true, SourceWidth: { } width } ? width.Twips : 0);
    public WordParagraphBorderSide Overlay(WordParagraphBorderSide child) =>
        new(child.Stroke ?? Stroke, child.Padding ?? Padding, child.Widths ?? Widths);
    public bool InheritsFrom(WordParagraphBorderSide parent) =>
        Stroke is null && parent.Visible || Padding is null && parent.Padding > 0 ||
        Widths is null && parent.Widths is not null && (Stroke ?? parent.Stroke)?.Style == "double";
    public bool SameNativeBorder(WordParagraphBorderSide other) => Visible == other.Visible &&
        (!Visible || (NativeWidths?.Style ?? Stroke?.Style) == (other.NativeWidths?.Style ?? other.Stroke?.Style)
            && (NativeWidths?.Size ?? Stroke?.Size) == (other.NativeWidths?.Size ?? other.Stroke?.Size)
            && Stroke?.Color == other.Stroke?.Color && Space == other.Space);
}

internal sealed record WordParagraphBorders(bool InvertSpacing, WordParagraphBorderSide Top, WordParagraphBorderSide Left,
    WordParagraphBorderSide Bottom, WordParagraphBorderSide Right, bool? Join, OdfShadow? Shadow)
{
    private const int EmusPerTwip = 635;
    private const decimal EmusPerEighthPoint = 1587.5m;
    private int ShadowInset { get; } = NativeShadowInset(Shadow, Top, Left, Bottom, Right);
    public bool HasBox => Top != default || Left != default || Bottom != default || Right != default;

    public WordParagraphBorders Overlay(WordParagraphBorders child) => new(InvertSpacing,
        Top.Overlay(child.Top), Left.Overlay(child.Left), Bottom.Overlay(child.Bottom), Right.Overlay(child.Right), child.Join ?? Join, child.Shadow ?? Shadow);

    public bool InheritsPartOfBox(WordParagraphBorders parent) => HasBox &&
        (Top.InheritsFrom(parent.Top) || Left.InheritsFrom(parent.Left) || Bottom.InheritsFrom(parent.Bottom) || Right.InheritsFrom(parent.Right));

    public void Validate(ConversionContext context)
    {
        if (Top.HasUnmatchedWidths || Left.HasUnmatchedWidths || Bottom.HasUnmatchedWidths || Right.HasUnmatchedWidths)
        { context.Unsupported("The double-border components have no matching native Word preset. An equal double border keeps the combined width within native bounds."); }
        if (Top.HasPixelWidths || Left.HasPixelWidths || Bottom.HasPixelWidths || Right.HasPixelWidths)
        { context.Unsupported("Pixel-based double-border components require loss permission. The generic border width remains in use."); }
        if (Top.HasClampedImplicitWidth || Left.HasClampedImplicitWidth || Bottom.HasClampedImplicitWidth || Right.HasClampedImplicitWidth)
        { context.Unsupported("The double-border component width is rounded to the supported Word range of 0.25 to 12 points."); }
        if (Top.Visible && Top.Padding > 620 || Left.Visible && Left.Padding > 620 ||
            Bottom.Visible && Bottom.Padding > 620 || Right.Visible && Right.Padding > 620)
        { context.Unsupported("A paragraph border inset exceeds 31 points. Its native border distance is shortened."); }
        if (Join == false && (Top.Visible || Bottom.Visible))
        { context.Unsupported("Separate adjacent paragraph borders can share a single inner edge in Word. Editable borders are retained."); }
        if (!InvertSpacing && (Left.Padding > 0 && !Left.Visible || Right.Padding > 0 && !Right.Visible) && (Top.Visible || Bottom.Visible))
        { context.Unsupported("Side padding without a side border can change the width of native horizontal paragraph borders. Text insets are retained."); }
        if (Top.Padding > 0 && !Top.Visible || Bottom.Padding > 0 && !Bottom.Visible)
        { context.Unsupported("Vertical padding without a paragraph border is approximated by paragraph spacing."); }
        if (Shadow is { Active: true } && ShadowInset == 0)
        { context.Unsupported("A native paragraph shadow requires a black, unblurred shadow with equal positive offsets matching four single-line borders. The authored shadow is omitted."); }
        if (ShadowInset != 0 && Right.Stroke is { Size: not (2 or 4 or 6 or 8 or 12 or 18 or 24 or 36 or 48) })
        { context.Unsupported("Word's editing API rounds this paragraph shadow's stroke width. The authored width is retained in the DOCX."); }
    }

    public long LeftInset(ParagraphDirection? direction) => InvertSpacing ? 0 : direction == ParagraphDirection.RightToLeft ? Right.Inset + ShadowInset : Left.Inset;
    public long RightInset(ParagraphDirection? direction) => InvertSpacing ? 0 : direction == ParagraphDirection.RightToLeft ? Left.Inset : Right.Inset + ShadowInset;
    public int TopInset => Top.Visible ? 0 : Top.Padding.GetValueOrDefault();
    public int BottomInset => Bottom.Visible ? 0 : Bottom.Padding.GetValueOrDefault();

    public static int? AddInset(int? value, int fallback, long current, long inherited, ConversionContext context)
    {
        if (current == 0 && inherited == 0) { return value; }
        var result = (value ?? fallback) + current;
        if (result is < int.MinValue or > int.MaxValue)
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The paragraph border inset exceeds native Word units."); }
        return (int)result;
    }

    private WordParagraphBorderSide Between => Join == false ? Top.Visible ? Top : Bottom : default;

    private static int NativeShadowInset(OdfShadow? shadow, WordParagraphBorderSide top, WordParagraphBorderSide left,
        WordParagraphBorderSide bottom, WordParagraphBorderSide right)
    {
        if (shadow is not { Active: true, Color: "000000", Multiple: false, ProfileColor: false, Relative: false, Blur: 0 } value ||
            value.X <= 0 || value.X != value.Y ||
            !Matches(top, value.X) || !Matches(left, value.X) || !Matches(bottom, value.X) || !Matches(right, value.X))
        { return 0; }
        return (int)decimal.Round(value.X / EmusPerTwip, 0, MidpointRounding.AwayFromZero);

        static bool Matches(WordParagraphBorderSide side, decimal offset) =>
            side.Stroke is { Style: "single", SourceWidth: { Exact: true } source } stroke &&
            stroke.Size * EmusPerEighthPoint == offset && source.Emus == offset;
    }

    public static async Task WriteAsync(XmlWriter writer, WordParagraphBorders? current, WordParagraphBorders? inherited)
    {
        var started = false;
        await SideAsync("top", current?.Top ?? default, inherited?.Top ?? default).ConfigureAwait(false);
        await SideAsync("left", current?.Left ?? default, inherited?.Left ?? default).ConfigureAwait(false);
        await SideAsync("bottom", current?.Bottom ?? default, inherited?.Bottom ?? default).ConfigureAwait(false);
        await SideAsync("right", current?.Right ?? default, inherited?.Right ?? default).ConfigureAwait(false);
        await SideAsync("between", current?.Between ?? default, inherited?.Between ?? default).ConfigureAwait(false);
        if (started) { await writer.WriteEndElementAsync().ConfigureAwait(false); }

        async Task SideAsync(string name, WordParagraphBorderSide value, WordParagraphBorderSide previous)
        {
            var shadowSide = name is "bottom" or "right";
            var hasShadow = shadowSide && current is { ShadowInset: > 0 };
            var hadShadow = shadowSide && inherited is { ShadowInset: > 0 };
            if (value.SameNativeBorder(previous) && hasShadow == hadShadow) { return; }
            if (!started) { await Start(writer, "pBdr").ConfigureAwait(false); started = true; }
            if (value.NativeStroke is { Visible: true } stroke)
            {
                await stroke.WriteAsync(writer, name, name == "between" ? null : value.Space,
                    hasShadow || hadShadow ? hasShadow : null).ConfigureAwait(false);
            }
            else { await Value(writer, name, "nil").ConfigureAwait(false); }
        }
    }
}
