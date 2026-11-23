namespace Lokad.OdsOox;

internal sealed class DocumentInlineDrawings(DocumentGraphicStyles styles, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Draw = OdtGraphicStyleReader.Draw;
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly HashSet<StyleAnchor> inherited = [];
    private bool hasDirectInlineDrawing;

    public void Observe(XmlPart xml, bool stylesDocument, bool groupMember)
    {
        if (hasDirectInlineDrawing || groupMember) { return; }
        var reader = xml.Reader;
        var drawing = OdtShapeReader.IsDrawing(reader) || xml.Is("urn:oasis:names:tc:opendocument:xmlns:dr3d:1.0", "scene")
            || reader.NamespaceURI == Draw && reader.LocalName is
                "caption" or "connector" or "control" or "measure" or "page-thumbnail" or "path" or "polygon" or "polyline" or "regular-polygon";
        if (!drawing && !xml.Is(OdfPackage.Office, "annotation")) { return; }
        var anchor = reader.GetAttribute("anchor-type", OdfPackage.Text);
        if (anchor == "as-char") { hasDirectInlineDrawing = true; }
        if (anchor is not null || !drawing) { return; }

        // The scan includes drawings omitted by conversion. Defer inherited anchors
        // until both source style scopes and their parent chains have been prepared.
        var name = reader.GetAttribute("style-name", Draw);
        // Writer can import an unstyled frame without an anchor as an inline object.
        var reference = new StyleAnchor(name, stylesDocument, name is null && xml.Is(Draw, "frame"));
        if (inherited.Contains(reference)) { return; }
        context.Grow(memory, checked(memory.Bytes + 256 + (reference.Name?.Length ?? 0) * 4L));
        inherited.Add(reference);
    }

    public bool HasInlineDrawing()
    {
        if (hasDirectInlineDrawing) { return true; }
        foreach (var reference in inherited)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!styles.TryFindAnchor(reference.Name, reference.StylesDocument, out var anchor) || anchor == "as-char"
                || anchor is null && reference.UnstyledFrame) { return true; }
        }
        return false;
    }

    public void Dispose() => memory.Dispose();
    private readonly record struct StyleAnchor(string? Name, bool StylesDocument, bool UnstyledFrame);
}
