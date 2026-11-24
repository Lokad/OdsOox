namespace Lokad.OdsOox;

internal sealed class FrameRelativePictures(int width, int height, FrameSides<long> insets, Action<long> admit) : IDisposable
{
    private readonly List<ImageFrame> pictures = [];
    public IReadOnlyList<ImageFrame> Items => pictures;
    public long Bytes => pictures.Count * 1024L;

    public (int X, int Y)? Locate(GraphicFormat picture, int? x, int? y, int? pictureWidth, int? pictureHeight)
    {
        if (pictureWidth is not > 0 || pictureHeight is not > 0) { return null; }
        var known = picture.MarginKnown;
        var left = Position(picture.HorizontalRelative, picture.Horizontal, x, width, pictureWidth.Value,
            (insets.Left, insets.Right), (Margin(picture.Left, known.Left), Margin(picture.Right, known.Right)));
        var top = Position(picture.VerticalRelative, picture.Vertical, y, height, pictureHeight.Value,
            (insets.Top, insets.Bottom), (Margin(picture.Top, known.Top), Margin(picture.Bottom, known.Bottom)));
        if (left is >= 0 && top is >= 0 && left.Value + pictureWidth.Value <= width && top.Value + pictureHeight.Value <= height)
        { return ((int)left.Value, (int)top.Value); }
        return null;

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
            pictures.Add(picture);
        }
        catch { picture.Dispose(); throw; }
    }

    public WordGroup BuildGroup(WordDrawingMember frame, ConversionContext context)
    {
        pictures.Sort(static (left, right) =>
        {
            var order = left.ZOrder.CompareTo(right.ZOrder);
            return order != 0 ? order : left.Id.CompareTo(right.Id);
        });
        var members = new WordDrawingMember[checked(pictures.Count + 1)];
        members[0] = frame;
        for (var i = 0; i < pictures.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var picture = pictures[i];
            members[i + 1] = new(picture.Id, picture.Name, picture.Title, picture.Description,
                new(picture.X, picture.Y, picture.Width, picture.Height), new WordPicture(picture));
        }
        return new(members);
    }

    public void Dispose()
    {
        foreach (var picture in pictures) { picture.Dispose(); }
    }
}
