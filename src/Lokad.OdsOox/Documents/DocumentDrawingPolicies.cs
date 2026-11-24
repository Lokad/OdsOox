namespace Lokad.OdsOox;

[Flags]
internal enum DrawingPolicies
{
    None = 0,
    MinimumHeight = 1,
    ClipFrames = 2,
    FramePaint = 4
}

internal sealed class DocumentDrawingPolicies(DrawingPolicies policies, DocumentGraphicStyles styles, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Draw = OdtGraphicStyleReader.Draw;
    private const DrawingPolicies Inline = DrawingPolicies.MinimumHeight | DrawingPolicies.ClipFrames;
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly HashSet<StyleAnchor> inherited = [];
    private DrawingPolicies direct;

    public void Observe(XmlPart xml, bool stylesDocument, bool bodyParagraph, bool groupMember)
    {
        if (direct == policies) { return; }
        var reader = xml.Reader;
        var frame = xml.Is(Draw, "frame");
        var pending = policies & ~direct;
        var inline = groupMember ? DrawingPolicies.None : pending & (frame ? Inline : DrawingPolicies.MinimumHeight);
        var paint = frame ? pending & DrawingPolicies.FramePaint : DrawingPolicies.None;
        if (paint == DrawingPolicies.None && (inline == DrawingPolicies.None || !frame && !IsOtherDrawing(xml))) { return; }
        var anchor = reader.GetAttribute("anchor-type", OdfPackage.Text);
        var deferred = DrawingPolicies.None;
        // Ordinary inline objects are outside the page painter's clipping list.
        // Inspect the automatic style before admitting an authored inline anchor.
        if (bodyParagraph && !groupMember && anchor == "as-char") { deferred = paint; }
        else { direct |= paint; }

        if (anchor == "as-char") { direct |= inline; }
        else
        {
            // Writer can import a frame with no element anchor inline, even with a named style.
            if (anchor is null) { direct |= inline & DrawingPolicies.ClipFrames; }
            deferred |= inline & (anchor is null ? DrawingPolicies.MinimumHeight : DrawingPolicies.ClipFrames);
        }
        if (deferred == DrawingPolicies.None || xml.Is(OdfPackage.Office, "annotation")) { return; }

        // The scan includes drawings omitted by conversion. Defer inherited anchors
        // until both source style scopes and their parent chains have been prepared.
        var name = reader.GetAttribute("style-name", Draw);
        // Writer can apply the automatic style's inline anchor over a floating element anchor.
        if (anchor is not null && name is null && (deferred & DrawingPolicies.FramePaint) == 0) { return; }
        var reference = new StyleAnchor(name, stylesDocument, deferred, frame);
        if (inherited.Contains(reference)) { return; }
        context.Grow(memory, checked(memory.Bytes + 256 + (reference.Name?.Length ?? 0) * 4L));
        inherited.Add(reference);
    }

    public DrawingPolicies ApplicablePolicies()
    {
        var result = direct;
        foreach (var reference in inherited)
        {
            if (result == policies) { break; }
            context.CancellationToken.ThrowIfCancellationRequested();
            if ((reference.Policies & ~result) == DrawingPolicies.None) { continue; }
            if (!styles.TryFindAnchor(reference.Name, reference.StylesDocument, out var anchor))
            { result |= reference.Policies; continue; }
            // Writer can import an unstyled frame without an anchor as an inline object.
            if (anchor == "as-char" || anchor is null && reference.Name is null && reference.Frame)
            { result |= reference.Policies & Inline; }
            if (anchor is not (null or "as-char")) { result |= reference.Policies & DrawingPolicies.FramePaint; }
        }
        return result;
    }

    private static bool IsOtherDrawing(XmlPart xml)
        => OdtShapeReader.IsDrawing(xml.Reader) || xml.Is(OdfPackage.Office, "annotation")
            || xml.Is("urn:oasis:names:tc:opendocument:xmlns:dr3d:1.0", "scene")
            || xml.Reader.NamespaceURI == Draw && xml.Reader.LocalName is
                "caption" or "connector" or "control" or "measure" or "page-thumbnail" or "path" or "polygon" or "polyline" or "regular-polygon";

    public void Dispose() => memory.Dispose();
    private readonly record struct StyleAnchor(string? Name, bool StylesDocument, DrawingPolicies Policies, bool Frame);
}
