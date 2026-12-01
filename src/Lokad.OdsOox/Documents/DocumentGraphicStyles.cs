namespace Lokad.OdsOox;

internal sealed record GraphicFormat
{
    public string? Anchor { get; init; }
    public string? Horizontal { get; init; }
    public string? HorizontalRelative { get; init; }
    public string? Vertical { get; init; }
    public string? VerticalRelative { get; init; }
    public string? Wrap { get; init; }
    public bool? WrapContour { get; init; }
    public bool? WrapContourOutside { get; init; }
    public bool? Behind { get; init; }
    public bool? FlowWithText { get; init; }
    public bool? FlipHorizontal { get; init; }
    public bool? FlipVertical { get; init; }
    public int? ImageOpacity { get; init; }
    public OdfImageCrop? ImageCrop { get; init; }
    public bool HasConnectorRoutingDistances { get; init; }
    public OdfDrawingShadow Shadow { get; init; }
    public int? Left { get; init; }
    public int? Right { get; init; }
    public int? Top { get; init; }
    public int? Bottom { get; init; }
    public bool? CenterLabel { get; init; }
    public DrawingShapeFormat Shape { get; init; } = DrawingShapeFormat.Empty;
    public WordStyleFormat LabelStyle { get; init; } = WordStyleFormat.Empty;
    public string? Background { get; init; }
    public FrameSides<FrameBorder> Borders { get; init; }
    public bool HasVisibleBorder => Borders.Left?.Color is not null || Borders.Right?.Color is not null
        || Borders.Top?.Color is not null || Borders.Bottom?.Color is not null;
    // An absent declaration leaves the inherited geometry in place.
    public FrameSides<bool> PaddingKnown { get; init; }
    public FrameSides<bool> MarginKnown { get; init; }

    public GraphicFormat PreserveWordTextWidth(XmlPart xml, string message)
    {
        if (Shape.Wrap != false) { return this; }
        // Word uses the size of nonwrapping text to resize its containing shape.
        xml.Unsupported(message);
        return this with { Shape = Shape with { Wrap = true } };
    }

    public GraphicFormat Overlay(GraphicFormat child) => new()
    {
        Anchor = child.Anchor ?? Anchor, Horizontal = child.Horizontal ?? Horizontal, HorizontalRelative = child.HorizontalRelative ?? HorizontalRelative,
        Vertical = child.Vertical ?? Vertical, VerticalRelative = child.VerticalRelative ?? VerticalRelative, Wrap = child.Wrap ?? Wrap,
        WrapContour = child.WrapContour ?? WrapContour, WrapContourOutside = child.WrapContourOutside ?? WrapContourOutside,
        Behind = child.Behind ?? Behind, FlowWithText = child.FlowWithText ?? FlowWithText,
        FlipHorizontal = child.FlipHorizontal ?? FlipHorizontal, FlipVertical = child.FlipVertical ?? FlipVertical,
        ImageOpacity = child.ImageOpacity ?? ImageOpacity, ImageCrop = child.ImageCrop ?? ImageCrop,
        HasConnectorRoutingDistances = HasConnectorRoutingDistances || child.HasConnectorRoutingDistances,
        Shadow = Shadow.Overlay(child.Shadow),
        Left = child.Left ?? Left, Right = child.Right ?? Right, Top = child.Top ?? Top, Bottom = child.Bottom ?? Bottom,
        CenterLabel = child.CenterLabel ?? CenterLabel, Shape = Shape.Overlay(child.Shape), LabelStyle = LabelStyle.Overlay(child.LabelStyle),
        Background = child.Background ?? Background, Borders = Borders.Overlay(child.Borders),
        PaddingKnown = PaddingKnown.Overlay(child.PaddingKnown), MarginKnown = MarginKnown.Overlay(child.MarginKnown)
    };
}

internal readonly record struct FrameSides<T>(T? Left, T? Right, T? Top, T? Bottom) where T : struct
{
    public FrameSides<T> Overlay(FrameSides<T> child) => new(child.Left ?? Left, child.Right ?? Right, child.Top ?? Top, child.Bottom ?? Bottom);
}

// A declared border can have an unsupported width. An explicit "none" has zero width.
internal readonly record struct FrameBorder(long? Width, string? Color);

internal sealed class DocumentGraphicStyles : IDisposable
{
    private readonly ConversionContext context;
    private readonly IMemoryReservation memory;
    private readonly Dictionary<(TextStyleScope Scope, string Name), Definition> styles = [];
    private Definition? standard;
    private bool defaultHasActiveRasterColor;
    private bool hasPendingWatermarks;
    private long bytes;
    public DocumentGraphicStyles(IMemoryBudget budget, ConversionContext context)
    {
        this.context = context;
        memory = context.Reserve(budget, 0);
    }

    public void Add(TextStyleScope scope, string name, string? parent, GraphicFormat format, bool isDefault,
        string? watermarkSource, bool activeRasterColor)
    {
        bytes = checked(bytes + 4096 + (name.Length + (long)(parent?.Length ?? 0) + (watermarkSource?.Length ?? 0)) * 8);
        context.Grow(memory, checked((bytes + 65535) / 65536 * 65536));
        var watermark = watermarkSource is null ? null : new RasterWatermark(context.Part, watermarkSource, OdtGraphicStyleReader.UnsupportedGraphicProperty);
        var value = new Definition(scope, name, parent, format, context.Part, watermark);
        hasPendingWatermarks |= watermark is not null;
        if (isDefault)
        {
            if (standard is not null) { context.Invalid("A default graphic style is duplicated."); }
            standard = value;
            defaultHasActiveRasterColor = activeRasterColor;
        }
        else if (!styles.TryAdd((scope, name), value)) { context.Invalid("A graphic style identity is duplicated."); }
    }

    public void Prepare()
    {
        if (standard is not null) { Resolve(standard); }
        foreach (var value in styles.Values) { Resolve(value); }
    }

    public GraphicFormat Find(string? name)
        => Find(name, false);
    public GraphicFormat Find(string? name, bool stylesDocument)
        => Find(name, stylesDocument, out _);
    public GraphicFormat Find(string? name, bool stylesDocument, out RasterWatermark? watermark)
    {
        watermark = null;
        var fallback = standard is null ? new GraphicFormat() : Resolve(standard);
        if (name is null) { return fallback; }
        var definition = FindDefinition(name, stylesDocument);
        if (definition is null) { context.Invalid("A referenced graphic style is missing or has the wrong family."); }
        if (!defaultHasActiveRasterColor) { watermark = definition.Watermark; }
        return fallback.Overlay(Resolve(definition));
    }

    public void ReportWatermarks()
    {
        if (!hasPendingWatermarks) { return; }
        foreach (var value in styles.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            value.Watermark?.Report(context);
        }
    }

    public bool TryFindAnchor(string? name, bool stylesDocument, out string? anchor)
    {
        // The planning pass calls this after Prepare has resolved both scopes.
        var definition = name is null ? null : FindDefinition(name, stylesDocument);
        anchor = definition?.Resolved?.Anchor ?? standard?.Resolved?.Anchor;
        return name is null || definition is not null;
    }

    private Definition? FindDefinition(string name, bool stylesDocument)
        => styles.GetValueOrDefault((stylesDocument ? TextStyleScope.StylesAutomatic : TextStyleScope.ContentAutomatic, name))
            ?? styles.GetValueOrDefault((TextStyleScope.Named, name));

    private GraphicFormat Resolve(Definition value)
    {
        var path = new List<Definition>();
        var seen = new HashSet<(TextStyleScope, string)>();
        var current = value;
        GraphicFormat result;
        while (true)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (current.Resolved is { } known) { result = known; break; }
            if (!seen.Add((current.Scope, current.Name))) { context.Part = current.Part; context.Invalid("Graphic style inheritance contains a cycle."); }
            path.Add(current);
            if (current.Parent is null) { result = new(); break; }
            if (!styles.TryGetValue((TextStyleScope.Named, current.Parent), out var parent)) { context.Part = current.Part; context.Invalid("A named graphic parent style is missing."); }
            current = parent;
        }
        for (var index = path.Count - 1; index >= 0; index--) { result = result.Overlay(path[index].Format); path[index].Resolved = result; }
        return result;
    }

    public void Dispose() => memory.Dispose();
    private sealed class Definition(TextStyleScope scope, string name, string? parent, GraphicFormat format, string part, RasterWatermark? watermark)
    {
        public TextStyleScope Scope { get; } = scope;
        public string Name { get; } = name;
        public string? Parent { get; } = parent;
        public GraphicFormat Format { get; } = format;
        public string Part { get; } = part;
        public RasterWatermark? Watermark { get; } = watermark;
        public GraphicFormat? Resolved { get; set; }
    }
}
