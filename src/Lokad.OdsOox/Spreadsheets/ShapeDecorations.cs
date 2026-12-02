using System.Xml;

namespace Lokad.OdsOox;

internal sealed class ShapeDecorations(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    public const string Attribute = "decorative";
    private const string Office = OdfPackage.Office;
    private const string Style = OdsStyleReader.Style;
    private const string Draw = OdsDrawingReader.Draw;
    private const string Table = OdfPackage.Table;
    private const string Svg = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    private const int FrameDepth = 5;
    private Dictionary<string, Use>? uses;
    private IMemoryReservation? memory;
    private bool automaticStyles;
    private bool body;
    private string? graphicStyle;
    private int shapePath;
    private Use? frame;
    private bool textBox;
    private bool unsupported;

    public bool Observe(XmlReader reader)
    {
        var depth = reader.Depth;
        var ns = reader.NamespaceURI;
        var name = reader.LocalName;
        if (!body)
        {
            if (depth == 1)
            {
                automaticStyles = (ns, name) == (Office, "automatic-styles");
                body = (ns, name) == (Office, "body");
            }
            else if (automaticStyles && depth == 2)
            {
                graphicStyle = (ns, name) == (Style, "style") && reader.GetAttribute("family", Style) == "graphic"
                    ? reader.GetAttribute("name", Style) : null;
            }
            else if (automaticStyles && depth == 3 && graphicStyle is { } candidate && (ns, name) == (Style, "graphic-properties")
                && reader.MoveToAttribute(Attribute, OdfPackage.LibreOfficeExtension))
            {
                var valid = OdfLexical.TryBoolean(reader.Value, out var value);
                reader.MoveToElement();
                if (valid && uses?.ContainsKey(candidate) != true) { Track(candidate, value); }
            }
        }
        if (!body) { return false; }
        if (uses is null) { return true; }

        shapePath = Math.Min(shapePath, depth - 1);
        if (shapePath == depth - 1 && ((depth, ns, name) is
            (1, Office, "body") or (2, Office, "spreadsheet") or (3, Table, "table") or (4, Table, "shapes")))
        { shapePath = depth; }
        if (depth <= FrameDepth) { CompleteFrame(); }

        if (depth == FrameDepth + 1 && frame is not null)
        {
            if ((ns, name) == (Draw, "text-box") && !textBox && !reader.IsEmptyElement) { textBox = true; }
            else if (!frame.Decorative && ns == Svg && name is "title" or "desc") { }
            else { unsupported = true; }
        }
        if (ns != Draw && (ns, name) != (Office, "annotation") || reader.GetAttribute("style-name", Draw) is not { } style
            || !uses.TryGetValue(style, out var use)) { return false; }
        if (shapePath != FrameDepth - 1 || depth != FrameDepth || (ns, name) != (Draw, "frame")
            || reader.GetAttribute("transform", Draw) is not null || reader.GetAttribute("end-cell-address", Table) is not null
            || !PositiveSize("width") || !PositiveSize("height"))
        { use.Unsupported = true; }
        else { frame = use; }
        return false;

        bool PositiveSize(string attribute)
        {
            var value = reader.GetAttribute(attribute, Svg).AsSpan().Trim();
            return value.Length > 2 && value[0] != '-' && value[..^2].IndexOfAnyInRange('1', '9') >= 0
                && OdfLexical.LengthUnit(value) != OdfLengthUnit.Unknown && OdfLexical.IsLength(value, context.CancellationToken);
        }
    }

    public void CompleteFrame()
    {
        if (frame is null) { return; }
        frame.Used = true;
        frame.Unsupported |= unsupported || !textBox;
        frame = null;
        textBox = unsupported = false;
    }

    public bool Admits(string style, bool decorative) => uses is not null && uses.TryGetValue(style, out var use)
        && use is { Used: true, Unsupported: false } && use.Decorative == decorative;

    private void Track(string name, bool value)
    {
        var bytes = checked((memory?.Bytes ?? 0) + 512 + name.Length * 4L);
        if (memory is null) { memory = context.Reserve(budget, bytes); }
        else { context.Grow(memory, bytes); }
        (uses ??= new(StringComparer.Ordinal)).Add(name, new(value));
    }

    public void Dispose()
    {
        uses = null;
        frame = null;
        graphicStyle = null;
        memory?.Dispose();
        memory = null;
    }

    private sealed class Use(bool decorative)
    {
        public bool Decorative { get; } = decorative;
        public bool Used { get; set; }
        public bool Unsupported { get; set; }
    }
}
