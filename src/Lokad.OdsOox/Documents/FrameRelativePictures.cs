namespace Lokad.OdsOox;

internal sealed class FrameRelativePictures(int width, int height, FrameSides<long> insets, FramePictureAnchor? backgroundAnchor, Action<long> admit) : IDisposable
{
    private readonly List<ImageFrame> foreground = [];
    private readonly List<ImageFrame> background = [];
    public IReadOnlyList<ImageFrame> Foreground => foreground;
    public IReadOnlyList<ImageFrame> Background => background;
    public FramePictureAnchor? BackgroundAnchor => backgroundAnchor;
    public long Bytes => (foreground.Count + (long)background.Count) * 1024L;

    public (int X, int Y)? Locate(GraphicFormat picture, int? x, int? y, int? pictureWidth, int? pictureHeight)
    {
        if (pictureWidth is not > 0 || pictureHeight is not > 0) { return null; }
        var known = picture.MarginKnown;
        var left = Position(picture.HorizontalRelative, picture.Horizontal, x, width, pictureWidth.Value,
            (insets.Left, insets.Right), (Margin(picture.Left, known.Left), Margin(picture.Right, known.Right)));
        var top = Position(picture.VerticalRelative, picture.Vertical, y, height, pictureHeight.Value,
            (insets.Top, insets.Bottom), (Margin(picture.Top, known.Top), Margin(picture.Bottom, known.Bottom)));
        if (left is not >= 0 || top is not >= 0 || left.Value + pictureWidth.Value > width || top.Value + pictureHeight.Value > height)
        { return null; }
        if (picture.Behind != true) { return ((int)left.Value, (int)top.Value); }
        if (backgroundAnchor is not { } anchor) { return null; }
        var anchoredX = left.Value + anchor.X;
        var anchoredY = top.Value + anchor.Y;
        return (anchoredX, anchoredY) is (>= int.MinValue and <= int.MaxValue, >= int.MinValue and <= int.MaxValue)
            ? ((int)anchoredX, (int)anchoredY) : null;

        static int? Margin(int? value, bool? known) => known == false ? null : value ?? 0;

        static long? Position(string? relation, string? alignment, int? offset, int frameSize, int pictureSize,
            (long? Start, long? End) insets, (int? Start, int? End) margins)
        {
            (long? start, long? end) = relation switch
            {
                "frame" => (0, frameSize),
                "frame-content" => (insets.Start, frameSize - insets.End),
                _ => (null, null)
            };
            return alignment switch
            {
                "from-left" or "from-top" => start + offset,
                "left" or "top" => start + margins.Start,
                "right" or "bottom" => end - pictureSize - margins.End,
                "center" or "middle" when start <= end => (start + end - pictureSize) / 2,
                _ => null
            };
        }
    }

    public void Add(ImageFrame picture)
    {
        try
        {
            admit(checked(Bytes + 1024));
            (picture.BehindText ? background : foreground).Add(picture);
        }
        catch { picture.Dispose(); throw; }
    }

    public WordGroup BuildGroup(WordDrawingMember frame, ConversionContext context)
    {
        foreground.Sort(static (left, right) =>
        {
            var order = left.ZOrder.CompareTo(right.ZOrder);
            return order != 0 ? order : left.Id.CompareTo(right.Id);
        });
        var members = new WordDrawingMember[checked(foreground.Count + 1)];
        members[0] = frame;
        for (var i = 0; i < foreground.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var picture = foreground[i];
            members[i + 1] = new(picture.Id, picture.Name, picture.Title, picture.Description,
                new(picture.X, picture.Y, picture.Width, picture.Height), new WordPicture(picture));
        }
        return new(members);
    }

    public void Dispose()
    {
        foreach (var picture in foreground) { picture.Dispose(); }
        foreach (var picture in background) { picture.Dispose(); }
    }
}
