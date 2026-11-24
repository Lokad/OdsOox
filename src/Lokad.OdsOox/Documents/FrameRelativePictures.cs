namespace Lokad.OdsOox;

internal sealed class FrameRelativePictures(int width, int height, Action<long> admit) : IDisposable
{
    private readonly List<ImageFrame> pictures = [];
    public IReadOnlyList<ImageFrame> Items => pictures;
    public long Bytes => pictures.Count * 1024L;

    public bool Contains(int x, int y, int? pictureWidth, int? pictureHeight)
        => x >= 0 && y >= 0 && pictureWidth is > 0 && pictureHeight is > 0
            && x + (long)pictureWidth.Value <= width && y + (long)pictureHeight.Value <= height;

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
