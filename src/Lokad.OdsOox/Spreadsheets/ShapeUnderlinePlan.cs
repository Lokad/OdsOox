using System.Xml;

namespace Lokad.OdsOox;

internal sealed class ShapeUnderlinePlan(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Office = OdfPackage.Office;
    private const string Style = OdsStyleReader.Style;
    private const string Text = OdfPackage.Text;
    private const string Table = OdfPackage.Table;
    private const string Draw = OdsDrawingReader.Draw;
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private Dictionary<string, SpanStyle>? styles;
    private IMemoryReservation? memory;
    private bool automaticStyles;
    private bool body;
    private string? spanStyle;
    private int shapePath;
    private SpanStyle? enclosingSpan;

    public bool Observe(XmlReader reader)
    {
        var (ns, local, depth) = (reader.NamespaceURI, reader.LocalName, reader.Depth);
        if (!body)
        {
            if (depth == 1)
            {
                automaticStyles = (ns, local) == (Office, "automatic-styles");
                body = (ns, local) == (Office, "body");
                if (body && styles is null) { return true; }
            }
            else if (automaticStyles && depth == 2)
            {
                spanStyle = (ns, local) == (Style, "style") && reader.GetAttribute("family", Style) == "text"
                    && reader.GetAttribute("parent-style-name", Style) is null ? reader.GetAttribute("name", Style) : null;
            }
            else if (automaticStyles && depth == 3 && spanStyle is { } name && (ns, local) == (Style, "text-properties")
                && reader.GetAttribute("text-underline-width", Style) == "bold"
                && reader.GetAttribute("text-underline-style", Style) == "solid"
                && reader.GetAttribute("text-underline-type", Style) is null or "single"
                && reader.GetAttribute("text-underline-color", Style) is not null)
            {
                Track(name);
            }
        }

        if (styles is null) { return false; }
        // Qualify the span during content planning so unsupported widths still report while reading styles.
        shapePath = Math.Min(shapePath, depth - 1);
        if (shapePath == depth - 1 && ((depth, ns, local) switch
            {
                (1, Office, "body") or (2, Office, "spreadsheet") or (3, Table, "table") or (4, Table, "shapes")
                    or (6, Draw, "text-box") or (7, Text, "p") => true,
                (5, Draw, "frame") => reader.GetAttribute("width", Svg) is not null && reader.GetAttribute("height", Svg) is not null
                    && reader.GetAttribute("transform", Draw) is null && reader.GetAttribute("end-cell-address", Table) is null,
                _ => false,
            }))
        { shapePath = depth; }

        if (depth <= 8) { enclosingSpan = null; }
        if (ns != Text) { return false; }
        if (depth > 8 && local is ("span" or "a") && enclosingSpan is { } outer) { outer.Shared = true; }
        if (reader.GetAttribute("style-name", Text) is not { } style || !styles.TryGetValue(style, out var entry)) { return false; }
        if (local == "span" && depth == 8 && shapePath == 7 && !reader.IsEmptyElement)
        {
            entry.Used = true;
            enclosingSpan = entry;
        }
        else { entry.Shared = true; }
        return false;
    }

    public bool IsDirectShapeSpan(string name) =>
        styles is not null && styles.TryGetValue(name, out var style) && style is { Used: true, Shared: false };

    private void Track(string name)
    {
        if (styles?.ContainsKey(name) == true) { return; }
        var bytes = checked((memory?.Bytes ?? 0) + 512 + name.Length * 4L);
        if (memory is null) { memory = context.Reserve(budget, bytes); }
        else { context.Grow(memory, bytes); }
        (styles ??= new(StringComparer.Ordinal)).Add(name, new());
    }

    public void Dispose() => memory?.Dispose();

    private sealed class SpanStyle
    {
        public bool Used { get; set; }
        public bool Shared { get; set; }
    }
}
