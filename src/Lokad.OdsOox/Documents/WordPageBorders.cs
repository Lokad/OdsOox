using System.Xml;
using static Lokad.OdsOox.DocxWriter;

namespace Lokad.OdsOox;

internal readonly record struct OdtPageBorderSide(WordBorder? Stroke, decimal? Padding, OdtDoubleBorderWidths? Widths)
{
    public OdtPageBorderSide Overlay(OdtPageBorderSide child) =>
        new(child.Stroke ?? Stroke, child.Padding ?? Padding, child.Widths ?? Widths);

    public decimal Inset
    {
        get
        {
            var stroke = Stroke switch
            {
                { Style: "double" } when Widths is { Absolute: true } widths => widths.UnroundedTwips,
                { Visible: true, SourceWidth: { } width } => width.Emus / 635,
                _ => 0
            };
            return stroke + Padding.GetValueOrDefault();
        }
    }
}

internal sealed record OdtPageBorders(OdtPageBorderSide Top, OdtPageBorderSide Left, OdtPageBorderSide Bottom, OdtPageBorderSide Right)
{
    private static readonly WordBorder Invisible = new("none", 0, null);

    public OdtPageBorders Overlay(OdtPageBorders child) =>
        new(Top.Overlay(child.Top), Left.Overlay(child.Left), Bottom.Overlay(child.Bottom), Right.Overlay(child.Right));

    public PageGeometry Apply(PageGeometry page, ConversionContext context)
    {
        var unmatched = false;
        var pixels = false;
        var clamped = false;
        var top = Stroke(Top, false);
        var left = Stroke(Left, false);
        var bottom = Stroke(Bottom, true);
        var right = Stroke(Right, true);
        if (unmatched) { context.Unsupported(OdtDoubleBorderWidths.UnmatchedDiagnostic); }
        if (pixels) { context.Unsupported(OdtDoubleBorderWidths.PixelDiagnostic); }
        if (clamped) { context.Unsupported(OdtDoubleBorderWidths.GenericWidthDiagnostic); }

        var horizontal = top is not null || bottom is not null;
        var vertical = left is not null || right is not null;
        var leftInset = RoundTwips(Left.Inset);
        var rightInset = RoundTwips(Right.Inset);
        if (page.Mirrored && leftInset != rightInset)
        { context.Unsupported("Unequal physical page border or padding insets mirror with the margins in Word. The first-page insets are retained."); }
        WordPageBorders? borders = null;
        if (horizontal || vertical)
        {
            var topOffset = new BorderOffset(top, vertical, Top.Padding.GetValueOrDefault(), page.Top);
            var leftOffset = new BorderOffset(left, horizontal, Left.Padding.GetValueOrDefault(), page.Left);
            var bottomOffset = new BorderOffset(bottom, vertical, Bottom.Padding.GetValueOrDefault(), page.Bottom);
            var rightOffset = new BorderOffset(right, horizontal, Right.Padding.GetValueOrDefault(), page.Right);
            var textError = Math.Max(Math.Max(topOffset.Error(false), leftOffset.Error(false)), Math.Max(bottomOffset.Error(false), rightOffset.Error(false)));
            var pageError = Math.Max(Math.Max(topOffset.Error(true), leftOffset.Error(true)), Math.Max(bottomOffset.Error(true), rightOffset.Error(true)));
            var fromPage = (!page.Mirrored || page.Left == page.Right) && pageError < textError;
            if ((fromPage ? pageError : textError) != 0)
            { context.Unsupported("The page border distances cannot share one exact native offset in the range of 0 to 31 points. The closest distances and authored body insets are retained."); }
            borders = new(fromPage, topOffset.Edge(fromPage), leftOffset.Edge(fromPage), bottomOffset.Edge(fromPage), rightOffset.Edge(fromPage));
        }
        return page with
        {
            Top = Add(page.Top, RoundTwips(Top.Inset)), Left = Add(page.Left, leftInset),
            Bottom = Add(page.Bottom, RoundTwips(Bottom.Inset)), Right = Add(page.Right, rightInset), Borders = borders
        };

        int Add(int margin, long inset)
        {
            if (inset > 31680 - margin)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Page borders and padding exceed Word's margin range."); }
            return margin + (int)inset;
        }

        WordBorder? Stroke(OdtPageBorderSide side, bool reverse)
        {
            if (side.Stroke is not { Visible: true } stroke) { return null; }
            if (stroke.Style != "double") { return new(stroke.Style, stroke.Size, stroke.Color); }
            if (side.Widths is { Absolute: true } components)
            {
                var (style, size, exact) = components.Native(reverse);
                unmatched |= !exact;
                return new(style, size, stroke.Color);
            }
            pixels |= side.Widths is not null;
            clamped |= stroke.DeferredWidthWarning;
            return new(stroke.Style, stroke.Size, stroke.Color);
        }
    }

    private static long RoundTwips(decimal value) => (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);

    private readonly record struct BorderOffset(WordBorder? Stroke, bool Perpendicular, decimal Padding, int Margin)
    {
        private bool Needed => Stroke is not null || Perpendicular;
        private decimal Distance(bool fromPage) => fromPage ? Margin : Padding;
        private int Space(bool fromPage) => (int)Math.Clamp(decimal.Round(Distance(fromPage) / 20, 0, MidpointRounding.AwayFromZero), 0, 31);
        public decimal Error(bool fromPage) => Needed ? Math.Abs(20 * Space(fromPage) - Distance(fromPage)) : 0;
        // A none edge with a distance carries the endpoint for adjacent painted edges.
        public WordPageBorderEdge? Edge(bool fromPage) => Needed ? new(Stroke ?? Invisible, Space(fromPage)) : null;
    }
}

internal readonly record struct WordPageBorderEdge(WordBorder Stroke, int Space);

internal sealed record WordPageBorders(bool FromPage,
    WordPageBorderEdge? Top, WordPageBorderEdge? Left, WordPageBorderEdge? Bottom, WordPageBorderEdge? Right)
{
    public async Task WriteAsync(XmlWriter writer)
    {
        await Start(writer, "pgBorders").ConfigureAwait(false);
        await Attribute(writer, "offsetFrom", FromPage ? "page" : "text").ConfigureAwait(false);
        await Attribute(writer, "zOrder", "back").ConfigureAwait(false);
        await SideAsync("top", Top).ConfigureAwait(false);
        await SideAsync("left", Left).ConfigureAwait(false);
        await SideAsync("bottom", Bottom).ConfigureAwait(false);
        await SideAsync("right", Right).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);

        Task SideAsync(string name, WordPageBorderEdge? edge) =>
            edge is { } value ? value.Stroke.WriteAsync(writer, name, value.Space, null) : Task.CompletedTask;
    }
}
