namespace Lokad.OdsOox;

internal sealed class FrameRelativePictures(int width, int height, long? contentLeft, long? contentTop, Action<long> admit) : IDisposable
{
    private readonly List<ImageFrame> pictures = [];
    public IReadOnlyList<ImageFrame> Items => pictures;
    public long Bytes => pictures.Count * 1024L;

    public (int X, int Y)? Locate(GraphicFormat picture, int x, int y, int? pictureWidth, int? pictureHeight)
    {
        var left = Position(picture.HorizontalRelative, x, contentLeft);
        var top = Position(picture.VerticalRelative, y, contentTop);
        if (left is >= 0 && top is >= 0 && pictureWidth is > 0 && pictureHeight is > 0
            && left.Value + pictureWidth.Value <= width && top.Value + pictureHeight.Value <= height)
        { return ((int)left.Value, (int)top.Value); }
        return null;

        static long? Position(string? relation, int offset, long? inset) => relation switch
        {
            "frame" => offset,
            "frame-content" => offset + inset,
            _ => null
        };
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
