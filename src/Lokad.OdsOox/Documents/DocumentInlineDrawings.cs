namespace Lokad.OdsOox;

[Flags]
internal enum InlineDrawingPolicies
{
    None = 0,
    MinimumHeight = 1,
    ClipFrames = 2
}

internal sealed class DocumentInlineDrawings(InlineDrawingPolicies policies, DocumentGraphicStyles styles, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Draw = OdtGraphicStyleReader.Draw;
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly HashSet<StyleAnchor> inherited = [];
    private InlineDrawingPolicies direct;

    public void Observe(XmlPart xml, bool stylesDocument, bool groupMember)
    {
        if (groupMember || direct == policies) { return; }
        var reader = xml.Reader;
        var frame = xml.Is(Draw, "frame");
        var pending = policies & ~direct;
        if (!frame && ((pending & InlineDrawingPolicies.MinimumHeight) == 0 || !IsOtherDrawing(xml))) { return; }
        var applicable = pending & ForKind(frame);
        var anchor = reader.GetAttribute("anchor-type", OdfPackage.Text);
        if (anchor == "as-char") { direct |= applicable; return; }

        // Writer can import a frame with no element anchor inline, even with a named style.
        if (anchor is null) { direct |= applicable & InlineDrawingPolicies.ClipFrames; }
        var deferred = applicable & (anchor is null ? InlineDrawingPolicies.MinimumHeight : InlineDrawingPolicies.ClipFrames);
        if (deferred == InlineDrawingPolicies.None || xml.Is(OdfPackage.Office, "annotation")) { return; }

        // The scan includes drawings omitted by conversion. Defer inherited anchors
        // until both source style scopes and their parent chains have been prepared.
        var name = reader.GetAttribute("style-name", Draw);
        // Writer can apply the automatic style's inline anchor over a floating element anchor.
        if (anchor is not null && name is null) { return; }
        var reference = new StyleAnchor(name, stylesDocument, deferred, frame);
        if (inherited.Contains(reference)) { return; }
        context.Grow(memory, checked(memory.Bytes + 256 + (reference.Name?.Length ?? 0) * 4L));
        inherited.Add(reference);
    }

    public InlineDrawingPolicies ApplicablePolicies()
    {
        var result = direct;
        foreach (var reference in inherited)
        {
            if (result == policies) { break; }
            context.CancellationToken.ThrowIfCancellationRequested();
            if ((reference.Policies & ~result) == InlineDrawingPolicies.None) { continue; }
            // Writer can import an unstyled frame without an anchor as an inline object.
            if (!styles.TryFindAnchor(reference.Name, reference.StylesDocument, out var anchor) || anchor == "as-char"
                || anchor is null && reference.Name is null && reference.Frame)
            { result |= reference.Policies; }
        }
        return result;
    }

    private static bool IsOtherDrawing(XmlPart xml)
        => OdtShapeReader.IsDrawing(xml.Reader) || xml.Is(OdfPackage.Office, "annotation")
            || xml.Is("urn:oasis:names:tc:opendocument:xmlns:dr3d:1.0", "scene")
            || xml.Reader.NamespaceURI == Draw && xml.Reader.LocalName is
                "caption" or "connector" or "control" or "measure" or "page-thumbnail" or "path" or "polygon" or "polyline" or "regular-polygon";

    private static InlineDrawingPolicies ForKind(bool frame)
        => frame ? InlineDrawingPolicies.MinimumHeight | InlineDrawingPolicies.ClipFrames : InlineDrawingPolicies.MinimumHeight;

    public void Dispose() => memory.Dispose();
    private readonly record struct StyleAnchor(string? Name, bool StylesDocument, InlineDrawingPolicies Policies, bool Frame);
}
