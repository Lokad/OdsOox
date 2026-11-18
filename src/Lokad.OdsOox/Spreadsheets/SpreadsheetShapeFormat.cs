namespace Lokad.OdsOox;

internal sealed record SpreadsheetShapeContent(string Preset, long? CornerRadius, DrawingShapeFormat Format, FontSet Font,
    IReadOnlyList<DrawingParagraph> Paragraphs) : SpreadsheetDrawingContent
{
    public SpreadsheetShapePath? Path { get; init; }
    public DrawingArc? Arc { get; init; }
    public bool TextBox { get; init; }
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
