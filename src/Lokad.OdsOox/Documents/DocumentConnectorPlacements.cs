using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

// Plan only sibling attachments. The layout pass supplies the owning paragraph's page.
internal sealed class DocumentConnectorPlacements(DocumentGraphicStyles styles, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Draw = OdtGraphicStyleReader.Draw;
    private const string Svg = OdtGraphicStyleReader.Svg;
    private const string Text = OdfPackage.Text;
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly HashSet<XmlSourcePosition> paragraphs = [];
    private readonly Dictionary<XmlSourcePosition, ConnectorTargets> placements = [];

    public static bool HasAttachments(XmlReader reader) => reader.GetAttribute("start-shape", Draw) is { Length: > 0 }
        && reader.GetAttribute("end-shape", Draw) is { Length: > 0 };

    public ConnectorTargets? At(XmlSourcePosition position) => placements.TryGetValue(position, out var targets) ? targets : null;
    public void Schedule(XmlSourcePosition paragraph)
    {
        if (paragraphs.Contains(paragraph)) { return; }
        context.Grow(memory, checked((paragraphs.Count + 1L) * 192));
        paragraphs.Add(paragraph);
    }
    public bool NeedsParagraph(XmlSourcePosition position) => paragraphs.Contains(position);

    public async Task PlanParagraphAsync(XmlPart xml, PageGeometry page, DocumentColumns columns, WordParagraphFormat paragraph)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var reader = xml.Reader;
        var depth = reader.Depth;
        using var scratch = context.Reserve(budget, 0);
        long retained = 0;
        var rectangles = new Dictionary<string, ConnectorRectangle?>(StringComparer.Ordinal);
        var links = new List<PendingLink>();
        var canUsePageEdges = columns.Count == 1 && !page.Mirrored && page.Gutter == 0
            && paragraph.Direction != ParagraphDirection.RightToLeft;
        var edges = new ConnectorPageEdges(-(long)page.Left * 635, (page.Width - (long)page.Left) * 635);
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            if (reader.NamespaceURI == Draw)
            {
                if (reader.LocalName == "connector" && HasAttachments(reader) && CompatibleFormat(reader) is { } format
                    && ReadSite("start-shape", "start-glue-point") is { } start && ReadSite("end-shape", "end-glue-point") is { } end)
                {
                    Charge(start.Shape.Length + (long)end.Shape.Length);
                    var fittedEdges = canUsePageEdges && format.Wrap is null or "parallel" && format.WrapContour != true
                        && format.Shadow.Visible != true && (format.Left ?? 0) == 0 && (format.Right ?? 0) == 0;
                    links.Add(new(xml.Position, start, end, fittedEdges ? edges : null));
                }
                if ((reader.GetAttribute("id", OdfConnector.XmlNamespace) ?? reader.GetAttribute("id", Draw)) is { Length: > 0 } identity)
                {
                    Charge(identity.Length);
                    if (rectangles.ContainsKey(identity)) { rectangles[identity] = null; }
                    else { rectangles.Add(identity, Rectangle()); }
                }
            }
            await xml.SkipElementAsync().ConfigureAwait(false);
        }

        foreach (var link in links)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (rectangles.GetValueOrDefault(link.Start.Shape) is not { } start || rectangles.GetValueOrDefault(link.End.Shape) is not { } end)
            { continue; }
            if (link.Edges is { } e && (!Within(start, e) || !Within(end, e))) { continue; }
            context.Grow(memory, checked(paragraphs.Count * 192L + (placements.Count + 1L) * 384));
            placements.Add(link.Position, new(start.Site(link.Start.Index), end.Site(link.End.Index), link.Edges));
        }

        ConnectorRectangle? Rectangle()
        {
            if (reader.LocalName != "rect" || reader.GetAttribute("corner-radius", Draw) is not null || CompatibleFormat(reader) is null
                || Length("x", 0) is not { } x || Length("y", 0) is not { } y
                || Length("width", null) is not { } width || width <= 0 || Length("height", null) is not { } height || height <= 0)
            { return null; }
            return new(0, x, y, width, height);
        }

        int? Length(string attribute, int? missing)
        {
            var value = reader.GetAttribute(attribute, Svg);
            if (value is null) { return missing; }
            return OdfDrawingLength.TryReadValue(value, context, out var emus, "A connector rectangle length") && emus is >= int.MinValue and <= int.MaxValue
                ? (int)decimal.Round(emus, 0, MidpointRounding.AwayFromZero) : null;
        }

        Endpoint? ReadSite(string shape, string glue)
        {
            var identity = reader.GetAttribute(shape, Draw);
            return identity is { Length: > 0 } && uint.TryParse(reader.GetAttribute(glue, Draw), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                && index < 4 ? new(identity, index) : null;
        }

        void Charge(long characters)
        {
            retained = checked(retained + 512 + characters * 8);
            context.Grow(scratch, retained);
        }
    }

    private GraphicFormat? CompatibleFormat(XmlReader reader)
    {
        if (reader.GetAttribute("anchor-page-number", Text) is not null || reader.GetAttribute("transform", Draw) is not null) { return null; }
        var name = reader.GetAttribute("style-name", Draw);
        if (!styles.TryFindAnchor(name, false, out var inherited) || (reader.GetAttribute("anchor-type", Text) ?? inherited ?? "paragraph") != "paragraph")
        { return null; }
        var format = styles.Find(name);
        return format is { HorizontalRelative: "paragraph", Horizontal: null or "from-left", VerticalRelative: null or "paragraph",
            Vertical: null or "from-top", FlowWithText: false, FlipHorizontal: not true, FlipVertical: not true } ? format : null;
    }

    private static bool Within(ConnectorRectangle rectangle, ConnectorPageEdges edges)
        => rectangle.X >= edges.Left && rectangle.X + rectangle.Width <= edges.Right;

    private readonly record struct Endpoint(string Shape, uint Index);
    private readonly record struct PendingLink(XmlSourcePosition Position, Endpoint Start, Endpoint End, ConnectorPageEdges? Edges);
    public void Dispose() => memory.Dispose();
}
