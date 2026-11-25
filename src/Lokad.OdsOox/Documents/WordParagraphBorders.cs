using System.Xml;
using static Lokad.OdsOox.DocxWriter;

namespace Lokad.OdsOox;

internal readonly record struct WordParagraphBorderSide(WordBorder? Stroke, int? Padding)
{
    public bool Visible => Stroke?.Visible == true;
    public int Space => Math.Min(31, (int)((Padding.GetValueOrDefault() + 10L) / 20));
    public long Inset => Padding.GetValueOrDefault() +
        (Stroke is { Visible: true, SourceWidth: { } width } ? width.Twips : 0);
    public WordParagraphBorderSide Overlay(WordParagraphBorderSide child) => new(child.Stroke ?? Stroke, child.Padding ?? Padding);
    public bool InheritsFrom(WordParagraphBorderSide parent) =>
        Stroke is null && parent.Visible || Padding is null && parent.Padding > 0;
    public bool SameNativeBorder(WordParagraphBorderSide other) => Visible == other.Visible &&
        (!Visible || Stroke?.Style == other.Stroke?.Style && Stroke?.Size == other.Stroke?.Size && Stroke?.Color == other.Stroke?.Color && Space == other.Space);
}

internal sealed record WordParagraphBorders(bool InvertSpacing, WordParagraphBorderSide Top, WordParagraphBorderSide Left,
    WordParagraphBorderSide Bottom, WordParagraphBorderSide Right, bool? Join)
{
    public bool HasBox => Top != default || Left != default || Bottom != default || Right != default;

    public WordParagraphBorders Overlay(WordParagraphBorders child) => new(InvertSpacing,
        Top.Overlay(child.Top), Left.Overlay(child.Left), Bottom.Overlay(child.Bottom), Right.Overlay(child.Right), child.Join ?? Join);

    public bool InheritsPartOfBox(WordParagraphBorders parent) => HasBox &&
        (Top.InheritsFrom(parent.Top) || Left.InheritsFrom(parent.Left) || Bottom.InheritsFrom(parent.Bottom) || Right.InheritsFrom(parent.Right));

    public void Validate(ConversionContext context)
    {
        if (Top.Visible && Top.Padding > 620 || Left.Visible && Left.Padding > 620 ||
            Bottom.Visible && Bottom.Padding > 620 || Right.Visible && Right.Padding > 620)
        { context.Unsupported("A paragraph border inset exceeds 31 points. Its native border distance is shortened."); }
        if (Join == false && (Top.Visible || Bottom.Visible))
        { context.Unsupported("Separate adjacent paragraph borders can share a single inner edge in Word. Editable borders are retained."); }
        if (!InvertSpacing && (Left.Padding > 0 && !Left.Visible || Right.Padding > 0 && !Right.Visible) && (Top.Visible || Bottom.Visible))
        { context.Unsupported("Side padding without a side border can change the width of native horizontal paragraph borders. Text insets are retained."); }
        if (Top.Padding > 0 && !Top.Visible || Bottom.Padding > 0 && !Bottom.Visible)
        { context.Unsupported("Vertical padding without a paragraph border is approximated by paragraph spacing."); }
    }

    public long LeftInset(ParagraphDirection? direction) => InvertSpacing ? 0 : (direction == ParagraphDirection.RightToLeft ? Right : Left).Inset;
    public long RightInset(ParagraphDirection? direction) => InvertSpacing ? 0 : (direction == ParagraphDirection.RightToLeft ? Left : Right).Inset;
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
            if (value.SameNativeBorder(previous)) { return; }
            if (!started) { await Start(writer, "pBdr").ConfigureAwait(false); started = true; }
            if (value.Stroke is { Visible: true } stroke)
            { await stroke.WriteAsync(writer, name, name == "between" ? null : value.Space).ConfigureAwait(false); }
            else { await Value(writer, name, "nil").ConfigureAwait(false); }
        }
    }
}
