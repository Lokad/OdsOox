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
    public string? Vertical { get; init; }
    public long? Left { get; init; }
    public long? Right { get; init; }
    public long? Top { get; init; }
    public long? Bottom { get; init; }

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
            Vertical = child.Vertical ?? Vertical, Left = child.Left ?? Left, Right = child.Right ?? Right,
            Top = child.Top ?? Top, Bottom = child.Bottom ?? Bottom
        };
    }
}

internal sealed record SpreadsheetShapeContent(string Preset, long? CornerRadius, SpreadsheetShapeFormat Format, FontSet Font,
    IReadOnlyList<DrawingParagraph> Paragraphs) : SpreadsheetDrawingContent
{
    public SpreadsheetShapePath? Path { get; init; }
}
internal readonly record struct DrawingPathPoint(long X, long Y);
internal sealed record SpreadsheetShapePath(long Width, long Height, bool Closed, IReadOnlyList<DrawingPathPoint> Points);
internal sealed record DrawingParagraph(string Text, string Alignment, FontSet Font, IReadOnlyList<TextRun> Runs);
