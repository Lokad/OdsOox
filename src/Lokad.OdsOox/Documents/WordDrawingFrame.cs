namespace Lokad.OdsOox;

internal abstract class WordDrawingFrame(IMemoryReservation memory) : IDisposable
{
    public required uint Id { get; init; }
    public required string Name { get; init; }
    public required GraphicFormat Format { get; init; }
    public DrawingShadow? Shadow { get; init; }
    public required string Anchor { get; set; }
    public int? PhysicalPage { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required string HorizontalRelative { get; init; }
    public required string VerticalRelative { get; init; }
    public required int X { get; init; }
    public required int Y { get; init; }
    public required int Baseline { get; init; }
    public required uint ZOrder { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public bool PositionOutsideCell { get; set; }
    public bool LayoutInCell => Format.FlowWithText != false && !PositionOutsideCell;
    public bool Inline => Anchor == "as-char";
    public bool BehindText => !Inline && Format.Wrap == "run-through" && Format.Behind == true;
    public virtual void Dispose() => memory.Dispose();
}

internal sealed class ImageFrame(IMemoryReservation memory) : WordDrawingFrame(memory)
{
    private bool watermarkEmitted;
    public required ImageContent Image { get; init; }
    public ImageCrop? Crop { get; init; }
    public RasterWatermark? Watermark { get; init; }
    public int Rotation { get; init; }
    public IReadOnlyList<WordWrapPoint>? WrapPolygon { get; init; }
    public bool ClipToWrapPolygon { get; init; }
    public void RecordWatermarkEmission() => Watermark?.RecordEmission(ref watermarkEmitted);
}

internal readonly record struct WordWrapPoint(int X, int Y)
{
    public const int GridSize = 21600;
}
internal readonly record struct WordDrawingBox(int X, int Y, int Width, int Height);
internal sealed record WordDrawingMember(uint Id, string Name, string? Title, string? Description, WordDrawingBox Box, WordDrawingContent Content)
{
    public string? SourceId { get; init; }
}
internal abstract record WordDrawingContent;
internal sealed record WordPrimitive(string Preset, long? CornerRadius, GraphicFormat Format, DrawingShadow? Shadow,
    bool FlipHorizontal, bool FlipVertical, XmlSnapshotBuffer? Label) : WordDrawingContent
{
    public WordTextBoxSizing? TextBoxSizing { get; init; }
    public WordTextBoxLink? TextBoxLink { get; init; }
    public DrawingPathGeometry? Path { get; init; }
}
internal enum WordTextBoxSizing { Fixed, FitHeight, FitWidth, FitText }
internal sealed record WordPicture(ImageFrame Frame) : WordDrawingContent;
internal sealed record WordGroup(IReadOnlyList<WordDrawingMember> Members) : WordDrawingContent;
internal sealed record WordConnector(OdfConnector Source, GraphicFormat Format, DrawingShadow? Shadow) : WordDrawingContent
{
    public NativeConnectorSite? StartSite { get; init; }
    public NativeConnectorSite? EndSite { get; init; }
}

internal sealed class WordShapeFrame(IMemoryReservation memory, WordDrawingMember drawing, IReadOnlyList<WordDrawingFrame> embeddedFrames) : WordDrawingFrame(memory)
{
    public WordDrawingMember Drawing => drawing;
    public IReadOnlyList<WordDrawingFrame> EmbeddedFrames => embeddedFrames;
    public IReadOnlyList<ImageFrame> DetachedPictures { get; init; } = [];
    public override void Dispose()
    {
        foreach (var frame in embeddedFrames) { frame.Dispose(); }
        foreach (var picture in DetachedPictures) { picture.Dispose(); }
        base.Dispose();
    }
}
