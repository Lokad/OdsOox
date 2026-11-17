namespace Lokad.OdsOox;

internal sealed record SpreadsheetShapeFormat
{
    public static SpreadsheetShapeFormat Empty { get; } = new();
    public string? Fill { get; init; }
    public string? FillColor { get; init; }
    public int? FillOpacity { get; init; }
    public string? Stroke { get; init; }
    public string? StrokeColor { get; init; }
    public long? StrokeWidth { get; init; }
    public string? StrokeJoin { get; init; }
    public string? StrokeCap { get; init; }
    public bool? ShadowVisible { get; init; }
    public string? ShadowColor { get; init; }
    public int? ShadowOpacity { get; init; }
    public long? ShadowX { get; init; }
    public long? ShadowY { get; init; }
    public string? Vertical { get; init; }
    public bool? Wrap { get; init; }
    public long? Left { get; init; }
    public long? Right { get; init; }
    public long? Top { get; init; }
    public long? Bottom { get; init; }

    public SpreadsheetShadow? ReadShadow(ConversionContext context)
    {
        if (ShadowVisible != true) { return null; }
        if (ShadowColor is null || ShadowX is null || ShadowY is null)
        {
            context.Unsupported("A visible drawing shadow requires an explicit or inherited color and both offsets; the incomplete shadow is omitted.");
            return null;
        }
        return new(ShadowColor, ShadowOpacity ?? 100000, ShadowX.Value, ShadowY.Value);
    }

    public SpreadsheetShapeFormat Overlay(SpreadsheetShapeFormat child)
    {
        if (child == Empty) { return this; }
        if (this == Empty) { return child; }
        return new()
        {
            Fill = child.Fill ?? Fill, FillColor = child.FillColor ?? FillColor,
            FillOpacity = child.FillOpacity ?? FillOpacity, Stroke = child.Stroke ?? Stroke,
            StrokeColor = child.StrokeColor ?? StrokeColor, StrokeWidth = child.StrokeWidth ?? StrokeWidth,
            StrokeJoin = child.StrokeJoin ?? StrokeJoin, StrokeCap = child.StrokeCap ?? StrokeCap,
            ShadowVisible = child.ShadowVisible ?? ShadowVisible, ShadowColor = child.ShadowColor ?? ShadowColor,
            ShadowOpacity = child.ShadowOpacity ?? ShadowOpacity, ShadowX = child.ShadowX ?? ShadowX, ShadowY = child.ShadowY ?? ShadowY,
            Vertical = child.Vertical ?? Vertical, Wrap = child.Wrap ?? Wrap,
            Left = child.Left ?? Left, Right = child.Right ?? Right,
            Top = child.Top ?? Top, Bottom = child.Bottom ?? Bottom
        };
    }
}

internal sealed record SpreadsheetShapeContent(string Preset, long? CornerRadius, SpreadsheetShapeFormat Format, FontSet Font,
    IReadOnlyList<DrawingParagraph> Paragraphs) : SpreadsheetDrawingContent
{
    public SpreadsheetShapePath? Path { get; init; }
    public OdfWritingMode? Direction { get; init; }
    public bool? DefaultRightToLeft { get; init; }
    public string? DefaultAlignment { get; init; }
}
internal readonly record struct DrawingPathPoint(long X, long Y);
internal enum DrawingPathCommand { Move, Line, Quadratic, Cubic, Close }
internal readonly record struct DrawingPathSegment(DrawingPathCommand Command, int PointStart)
{
    public int PointCount => CountPoints(Command);
    public static int CountPoints(DrawingPathCommand command) => command switch
    {
        DrawingPathCommand.Close => 0, DrawingPathCommand.Quadratic => 2, DrawingPathCommand.Cubic => 3,
        DrawingPathCommand.Move or DrawingPathCommand.Line => 1, _ => throw new InvalidOperationException("Unexpected drawing path command.")
    };
}
internal sealed record SpreadsheetShapePath(long Width, long Height, bool Fill, bool MixedClosure, IReadOnlyList<DrawingPathSegment> Commands, IReadOnlyList<DrawingPathPoint> Points);
internal sealed record DrawingParagraph(string Text, string Alignment, FontSet Font, IReadOnlyList<TextRun> Runs)
{
    public OdfWritingMode? Direction { get; init; }
}
