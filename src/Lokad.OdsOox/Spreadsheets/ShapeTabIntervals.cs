using System.Xml;

namespace Lokad.OdsOox;

internal sealed class ShapeTabIntervals(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    public const string Attribute = "tab-stop-distance";
    private const string Style = OdsStyleReader.Style;
    private const string Extension = OdfPackage.LibreOfficeExtension;
    private Dictionary<string, Interval>? intervals;
    private IMemoryReservation? memory;
    private bool automaticStyles;
    private string? paragraphStyle;
    private bool body;

    // The existing planning read counts one source use per paragraph or drawing insertion style.
    // A style shared with a cell, note or unsupported shape still needs its source diagnostic.
    public bool Observe(XmlReader reader)
    {
        if (!body)
        {
            if (reader.Depth == 1)
            {
                automaticStyles = reader.NamespaceURI == OdfPackage.Office && reader.LocalName == "automatic-styles";
                body = reader.NamespaceURI == OdfPackage.Office && reader.LocalName == "body";
            }
            else if (automaticStyles && reader.Depth == 2)
            {
                paragraphStyle = reader.NamespaceURI == Style && reader.LocalName == "style"
                    && reader.GetAttribute("family", Style) == "paragraph" ? reader.GetAttribute("name", Style) : null;
            }
            else if (automaticStyles && reader.Depth == 3 && paragraphStyle is { } name
                && reader.NamespaceURI == Style && reader.LocalName == "paragraph-properties"
                && reader.MoveToAttribute(Attribute, Extension))
            {
                reader.MoveToElement();
                if (intervals?.ContainsKey(name) != true)
                {
                    var bytes = checked((memory?.Bytes ?? 0) + 768 + name.Length * 4L);
                    if (memory is null) { memory = context.Reserve(budget, bytes); }
                    else { context.Grow(memory, bytes); }
                    (intervals ??= new(StringComparer.Ordinal)).Add(name, new());
                }
            }
        }
        if (intervals is not null)
        {
            if (reader.NamespaceURI == OdfPackage.Text && reader.LocalName is "p" or "h")
            { Count(reader.GetAttribute("style-name", OdfPackage.Text)); }
            else if (reader.NamespaceURI == OdsDrawingReader.Draw
                || reader.NamespaceURI == OdfPackage.Office && reader.LocalName == "annotation")
            { Count(reader.GetAttribute("text-style-name", OdsDrawingReader.Draw)); }
        }
        return body && intervals is null;

        void Count(string? name)
        {
            if (name is not null && intervals.TryGetValue(name, out var interval)) { interval.RemainingUses++; }
        }
    }

    public bool Retain(string style, string value, XmlPart xml)
    {
        if (intervals is null || !intervals.TryGetValue(style, out var interval) || interval.RemainingUses == 0)
        { return false; }
        if (!OdfDrawingLength.TryReadValue(value, context, out var length, "A worksheet shape default tab interval")
            || length is < 0.5m or > int.MaxValue) { return false; }
        interval.Distance = (int)decimal.Round(length, 0, MidpointRounding.AwayFromZero);
        interval.Diagnostic = xml.DescribeUnsupported(OdsStyleReader.UnsupportedStyleProperty);
        return true;
    }

    public int? Consume(string style)
    {
        if (Available(style) is not { Distance: { } distance } interval) { return null; }
        interval.RemainingUses--;
        return distance;
    }

    public (int First, int Second)? ConsumePair(string firstStyle, string secondStyle)
    {
        if (Available(firstStyle) is not { Distance: { } firstDistance } first
            || Available(secondStyle) is not { Distance: { } secondDistance } second
            || ReferenceEquals(first, second) && first.RemainingUses < 2)
        { return null; }
        first.RemainingUses--;
        second.RemainingUses--;
        return (firstDistance, secondDistance);
    }

    private Interval? Available(string style) =>
        intervals is not null && intervals.TryGetValue(style, out var interval) && interval.RemainingUses > 0
            ? interval : null;

    public void Report()
    {
        if (intervals is null) { return; }
        var saved = (context.Part, context.Sheet, context.Cell);
        (context.Part, context.Sheet, context.Cell) = ("content.xml", null, null);
        try
        {
            foreach (var interval in intervals.Values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (interval.RemainingUses != 0 && interval.Diagnostic is { } message) { context.Unsupported(message); }
            }
        }
        finally { (context.Part, context.Sheet, context.Cell) = saved; }
    }

    public void Dispose() => memory?.Dispose();

    private sealed class Interval
    {
        public long RemainingUses { get; set; }
        public int? Distance { get; set; }
        public string? Diagnostic { get; set; }
    }
}
