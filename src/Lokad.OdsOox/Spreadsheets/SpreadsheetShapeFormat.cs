namespace Lokad.OdsOox;

internal sealed record SpreadsheetShapeContent(string Preset, long? CornerRadius, DrawingShapeFormat Format, FontSet Font,
    IReadOnlyList<DrawingParagraph> Paragraphs) : SpreadsheetDrawingContent
{
    public DrawingPathGeometry? Path { get; init; }
    public DrawingArc? Arc { get; init; }
    public int Rotation { get; init; }
    public bool TextBox { get; init; }
    public bool AutoGrowHeight { get; init; }
    public bool Decorative { get; init; }
    public OdfWritingMode? Direction { get; init; }
    public bool? DefaultRightToLeft { get; init; }
    public string? DefaultAlignment { get; init; }
    public bool? DefaultHangingPunctuation { get; init; }
    public IReadOnlyList<DrawingTabStop>? InsertionTabStops { get; init; }
}
internal sealed record DrawingParagraph(string Text, string Alignment, FontSet Font, IReadOnlyList<TextRun> Runs)
{
    public OdfWritingMode? Direction { get; init; }
    public bool? HangingPunctuation { get; init; }
    public IReadOnlyList<DrawingTabStop>? TabStops { get; init; }
    public int? LabelLeftMargin { get; init; }
    public int? LabelFirstLineIndent { get; init; }
    public DrawingLineSpacing? LabelLineSpacing { get; init; }
    public int? LabelSpaceBefore { get; init; }
    public int? LabelSpaceAfter { get; init; }
    public int? DefaultTabInterval { get; init; }
}

internal readonly record struct DrawingLineSpacing(int Value, bool IsProportional);

internal enum DrawingTabAlignment { Left, Center, Right, Decimal }
internal readonly record struct DrawingTabStop(int Position, DrawingTabAlignment Alignment);
