using System.Globalization;

namespace Lokad.OdsOox;

internal sealed record HeaderFooterLayout(int Height, bool Exact, int Gap, int Left, int Right, bool Dynamic);
internal sealed record HeaderFooterPatch
{
    public int? Height { get; init; }
    public bool? Exact { get; init; }
    public int? Gap { get; init; }
    public int? Left { get; init; }
    public int? Right { get; init; }
    public bool? Dynamic { get; init; }
    public HeaderFooterPatch Overlay(HeaderFooterPatch child) => new()
    {
        Height = child.Height ?? Height, Exact = child.Exact ?? Exact, Gap = child.Gap ?? Gap,
        Left = child.Left ?? Left, Right = child.Right ?? Right, Dynamic = child.Dynamic ?? Dynamic
    };
    public HeaderFooterLayout Resolve() => new(Height ?? 0, Exact ?? false, Gap ?? 0, Left ?? 0, Right ?? 0, Dynamic ?? false);
}
internal sealed record DocumentStory(string Master, string Kind, bool Display, XmlSourcePosition Position, string Part, string Relationship)
{
    public bool Referenced { get; set; } // Set when a section activates the story.
    public XmlSourcePosition? FinalParagraph { get; set; }
    public DocumentRevisions? Revisions { get; set; }
    public bool Footer => Kind.StartsWith("footer", StringComparison.Ordinal);
    public string Type => Kind.EndsWith("-first", StringComparison.Ordinal) ? "first" : Kind.EndsWith("-left", StringComparison.Ordinal) ? "even" : "default";
}
internal sealed record HeaderFooterBindings(DocumentStory? Header, DocumentStory? HeaderEven, DocumentStory? HeaderFirst,
    DocumentStory? Footer, DocumentStory? FooterEven, DocumentStory? FooterFirst, bool First)
{
    public static HeaderFooterBindings Empty { get; } = new(null, null, null, null, null, null, false);
}

internal sealed class DocumentStories(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<(string Master, string Kind), DocumentStory> definitions = [];
    private readonly Dictionary<XmlSourcePosition, DocumentStory> positions = [];
    private long retained;
    public IEnumerable<DocumentStory> Parts => definitions.Values;
    public bool Any => definitions.Count != 0;
    public bool Even { get; private set; }
    public DocumentStory? At(XmlSourcePosition position) => positions.GetValueOrDefault(position);

    public DocumentStory Add(string master, string kind, bool display, XmlSourcePosition position)
    {
        retained = checked(retained + 8192 + master.Length * 8L);
        context.Grow(memory, checked((retained + 65535) / 65536 * 65536));
        var ordinal = (definitions.Count + 1).ToString(CultureInfo.InvariantCulture);
        var story = new DocumentStory(master, kind, display, position, (kind.StartsWith("footer", StringComparison.Ordinal) ? "footer" : "header") + ordinal + ".xml", "s" + ordinal);
        if (!definitions.TryAdd((master, kind), story)) { context.Invalid("A header/footer variant is duplicated on its master page."); }
        positions.Add(position, story);
        Even |= kind.EndsWith("-left", StringComparison.Ordinal);
        return story;
    }

    public HeaderFooterBindings Bind(string master)
    {
        var header = Get("header"); var footer = Get("footer");
        return new(header, Get("header-left") ?? header, Get("header-first") ?? header,
            footer, Get("footer-left") ?? footer, Get("footer-first") ?? footer,
            definitions.ContainsKey((master, "header-first")) || definitions.ContainsKey((master, "footer-first")));
        DocumentStory? Get(string kind) => definitions.GetValueOrDefault((master, kind));
    }
    public void Dispose()
    {
        foreach (var story in definitions.Values) { story.Revisions?.Dispose(); }
        memory.Dispose();
    }
}
