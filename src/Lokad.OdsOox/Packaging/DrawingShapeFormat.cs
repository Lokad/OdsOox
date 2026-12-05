namespace Lokad.OdsOox;

internal readonly record struct DrawingLinearGradient(string StartColor, string EndColor, int Angle, int StartPosition);

internal sealed record DrawingShapeFormat
{
    public static DrawingShapeFormat Empty { get; } = new();
    public string? Fill { get; init; }
    public string? FillColor { get; init; }
    public int? FillOpacity { get; init; }
    public DrawingLinearGradient? LinearGradient { get; init; }
    public string? Stroke { get; init; }
    public string? StrokeColor { get; init; }
    public long? StrokeWidth { get; init; }
    public string? StrokeJoin { get; init; }
    public string? StrokeCap { get; init; }
    public OdfDrawingShadow Shadow { get; init; }
    public string? Vertical { get; init; }
    public bool? Wrap { get; init; }
    public bool? GrowHeight { get; init; }
    public bool? GrowWidth { get; init; }
    public long? Left { get; init; }
    public long? Right { get; init; }
    public long? Top { get; init; }
    public long? Bottom { get; init; }

    public DrawingShapeFormat Overlay(DrawingShapeFormat child)
    {
        if (child == Empty) { return this; }
        if (this == Empty) { return child; }
        return new()
        {
            Fill = child.Fill ?? Fill, FillColor = child.FillColor ?? FillColor,
            FillOpacity = child.FillOpacity ?? FillOpacity, Stroke = child.Stroke ?? Stroke,
            StrokeColor = child.StrokeColor ?? StrokeColor, StrokeWidth = child.StrokeWidth ?? StrokeWidth,
            StrokeJoin = child.StrokeJoin ?? StrokeJoin, StrokeCap = child.StrokeCap ?? StrokeCap,
            Shadow = Shadow.Overlay(child.Shadow),
            Vertical = child.Vertical ?? Vertical, Wrap = child.Wrap ?? Wrap,
            GrowHeight = child.GrowHeight ?? GrowHeight, GrowWidth = child.GrowWidth ?? GrowWidth,
            Left = child.Left ?? Left, Right = child.Right ?? Right,
            Top = child.Top ?? Top, Bottom = child.Bottom ?? Bottom
        };
    }
}
