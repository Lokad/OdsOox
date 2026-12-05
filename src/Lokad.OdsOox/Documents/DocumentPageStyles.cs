namespace Lokad.OdsOox;

internal readonly record struct ColumnWeight(decimal Weight, int Left, int Right);
internal sealed record DocumentColumns(int Count, int Gap, ColumnWeight[] Weights)
{
    public static DocumentColumns Single { get; } = new(1, 0, []);
    public bool Separator { get; init; }
    public bool Same(DocumentColumns other) => Separator == other.Separator && SameGeometry(other);
    public bool SameGeometry(DocumentColumns other) => Count == other.Count && Gap == other.Gap && Weights.AsSpan().SequenceEqual(other.Weights);
}

internal sealed record PagePatch
{
    public string? SourcePart { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public int? Left { get; init; }
    public int? Right { get; init; }
    public int? Top { get; init; }
    public int? Bottom { get; init; }
    public int? Gutter { get; init; }
    public int? LinePitch { get; init; }
    public bool? RightGutter { get; init; }
    public bool? Landscape { get; init; }
    public bool? Mirrored { get; init; }
    public string? NumberFormat { get; init; }
    public string? Vertical { get; init; }
    public DocumentColumns? Columns { get; init; }
    public HeaderFooterPatch? Header { get; init; }
    public HeaderFooterPatch? Footer { get; init; }
    public DocumentFootnoteSeparator? FootnoteSeparator { get; init; }
    public OdtPageBorders? Borders { get; init; }
    public PageBackground? Background { get; init; }
    public bool? BackgroundImage { get; init; }
    public PagePatch Overlay(PagePatch child) => new()
    {
        Width = child.Width ?? Width, Height = child.Height ?? Height, Left = child.Left ?? Left, Right = child.Right ?? Right,
        Top = child.Top ?? Top, Bottom = child.Bottom ?? Bottom, Gutter = child.Gutter ?? Gutter,
        LinePitch = child.LinePitch ?? LinePitch,
        RightGutter = child.RightGutter ?? RightGutter, Landscape = child.Landscape ?? Landscape, Mirrored = child.Mirrored ?? Mirrored,
        NumberFormat = child.NumberFormat ?? NumberFormat, Vertical = child.Vertical ?? Vertical, Columns = child.Columns ?? Columns,
        Header = child.Header is null ? Header : Header?.Overlay(child.Header) ?? child.Header,
        Footer = child.Footer is null ? Footer : Footer?.Overlay(child.Footer) ?? child.Footer,
        FootnoteSeparator = child.FootnoteSeparator ?? FootnoteSeparator,
        Borders = child.Borders is null ? Borders : Borders?.Overlay(child.Borders) ?? child.Borders,
        Background = child.Background ?? Background, BackgroundImage = child.BackgroundImage ?? BackgroundImage
    };
}

internal sealed record PageGeometry(int Width, int Height, int Left, int Right, int Top, int Bottom, bool Landscape, string? NumberFormat, string? Vertical, DocumentColumns Columns)
{
    public int Gutter { get; init; }
    public int? LinePitch { get; init; }
    public bool GutterAtTop { get; init; }
    public bool RightGutter { get; init; }
    public bool Mirrored { get; init; }
    public HeaderFooterLayout? HeaderLayout { get; init; }
    public HeaderFooterLayout? FooterLayout { get; init; }
    public HeaderFooterBindings? HeaderFooter { get; init; }
    public DocumentFootnoteSeparator? FootnoteSeparator { get; init; }
    public WordPageBorders? Borders { get; init; }
    public PageBackground Background { get; init; }
    public string? BackgroundColor => Background.Color;

    public bool Same(PageGeometry other) => BackgroundColor == other.BackgroundColor
        && (this with { Columns = other.Columns, Background = other.Background }) == other && Columns.Same(other.Columns);
}
internal sealed record NativeSection(PageGeometry Page, DocumentColumns Columns, string Start, int? NumberStart)
{
    public bool FirstPage { get; init; }
    public XmlSourcePosition? ProtectionRegion { get; init; }
    public bool Protected => ProtectionRegion is not null;
}
internal sealed record DocumentMaster(string Name, string Layout, string? Next, string? DrawingPage, string Part)
{
    public PageGeometry? Page { get; set; }
    public bool PrintChainChecked { get; set; }
}

internal sealed class DocumentPageStyles : IDisposable
{
    private readonly IMemoryReservation memory;
    private readonly IMemoryReservation scratch;
    private readonly ConversionContext context;
    private readonly bool gutterAtTop;
    private readonly bool checkBackgroundPrinting;
    private readonly Dictionary<(TextStyleScope Scope, string Name), Layout> layouts = [];
    private readonly Dictionary<string, DocumentMaster> masters = new(StringComparer.Ordinal);
    private readonly Dictionary<(TextStyleScope Scope, string Name), OdtPageDrawingFill> drawingPages = [];
    private readonly Dictionary<(TextStyleScope Scope, string Name), SectionStyle> sections = [];
    private PagePatch? standard;
    private string? paragraphBackground;
    private PageGeometry? defaultPage;
    private SectionStyle? standardSection;
    private long retained;
    private bool? selectedMirroring;
    private bool mixedMirroring;
    private bool mixedSeparators;
    private bool mixedBackgrounds;
    public DocumentFootnoteSeparator? FootnoteSeparator { get; private set; }
    public string? BackgroundColor { get; private set; }
    public bool HasSelectedPagePaint { get; private set; }
    public bool HasNumberedPageRestarts { get; private set; }
    public bool HasLeftOrRightPageLayouts { get; private set; }
    public bool HasUnmappedPageWritingMode { get; private set; }
    public bool HasUnqualifiedLineGrid { get; private set; }
    public bool EvenAndOddHeaders => Stories.Even || HasNumberedPageRestarts;
    public bool MirrorMargins => selectedMirroring == true;
    public bool UsesWordGridMetrics { get; }
    public int? MinimumBodyWidth { get; private set; }
    public bool HasPageSettings => standard is not null || InitialMaster is not null || Stories.Any || LineNumbering?.Enabled == true || paragraphBackground is not null;
    public string? InitialMaster { get; private set; }
    public DocumentStories Stories { get; }
    public DocumentLineNumbering? LineNumbering { get; private set; }

    public DocumentPageStyles(DocumentSettings settings, IMemoryBudget budget, ConversionContext context)
    {
        gutterAtTop = settings.GutterAtTop;
        checkBackgroundPrinting = settings.HasPageBackgroundPrintPolicy;
        UsesWordGridMetrics = settings.UsesWordGridMetrics;
        this.context = context;
        Stories = new(budget, context);
        memory = context.Reserve(budget, 0);
        scratch = context.Reserve(budget, 0);
    }

    public void AdmitScratch(long bytes) => context.Grow(scratch, bytes);
    public void ResetScratch() => scratch.TryResize(0);
    public void RequireNumberedPageRestart() => HasNumberedPageRestarts = true;
    public void DeclareLeftOrRightPageLayout() => HasLeftOrRightPageLayouts = true;
    public void DeclareUnmappedPageWritingMode() => HasUnmappedPageWritingMode = true;
    public void DeclareUnqualifiedLineGrid() => HasUnqualifiedLineGrid = true;

    public void SetLineNumbering(DocumentLineNumbering value)
    {
        if (LineNumbering is not null) { context.Invalid("Document line-number configuration is duplicated."); }
        Admit(8192 + (value.StyleName?.Length ?? 0) * 8L);
        LineNumbering = value;
    }

    public void AddLayout(TextStyleScope scope, string? name, PagePatch patch)
    {
        Admit(8192 + (name?.Length ?? 0) * 8L + (patch.Columns?.Weights.Length ?? 0) * 96L);
        if (name is null)
        {
            if (standard is not null) { context.Invalid("The default page layout is duplicated."); }
            standard = patch;
        }
        else if (!layouts.TryAdd((scope, name), new(patch))) { context.Invalid("A page layout identity is duplicated."); }
        ResetScratch();
    }

    public void AddDrawingPage(TextStyleScope scope, string name, OdtPageDrawingFill fill)
    {
        Admit(4096 + name.Length * 8L);
        if (!drawingPages.TryAdd((scope, name), fill)) { context.Invalid("A drawing-page style identity is duplicated."); }
    }

    public void AddMaster(string name, string? displayName, string layout, string? next, string? drawingPage)
    {
        Admit(4096 + (name.Length + (long)layout.Length + (next?.Length ?? 0) + (drawingPage?.Length ?? 0)) * 8);
        if (!masters.TryAdd(name, new(name, layout, next, drawingPage, context.Part))) { context.Invalid("A master page identity is duplicated."); }
        // Writer loads this built-in page style by its effective name. A later definition
        // of the same effective name replaces the implicit layout.
        if ((string.IsNullOrEmpty(displayName) ? name : displayName) == "Standard") { InitialMaster = name; }
    }

    public void AddSection(TextStyleScope scope, string? name, string? parent, DocumentColumns? columns)
    {
        Admit(4096 + ((name?.Length ?? 0) + (long)(parent?.Length ?? 0)) * 8 + (columns?.Weights.Length ?? 0) * 96L);
        var value = new SectionStyle(scope, name ?? "", parent, columns, context.Part);
        if (name is null)
        {
            if (standardSection is not null) { context.Invalid("The default section style is duplicated."); }
            standardSection = value;
        }
        else if (!sections.TryAdd((scope, name), value)) { context.Invalid("A section style identity is duplicated."); }
        ResetScratch();
    }

    public PageGeometry DefaultPage => (defaultPage ??= ResolvePage(new())) with { HeaderFooter = Stories.Any ? HeaderFooterBindings.Empty : null };

    public void SelectPage(PageGeometry page, string? flowingMaster)
    {
        if (checkBackgroundPrinting && !HasSelectedPagePaint)
        {
            HasSelectedPagePaint = page.Background.Prints;
            // Writer can switch to a following master when the flow reaches another page.
            while (!HasSelectedPagePaint && flowingMaster is not null)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var master = masters[flowingMaster];
                if (master.PrintChainChecked) { break; }
                master.PrintChainChecked = true;
                flowingMaster = master.Next;
                if (flowingMaster is not null) { HasSelectedPagePaint = Master(flowingMaster).Background.Prints; }
            }
        }
        var width = page.Width - page.Left - page.Right;
        MinimumBodyWidth = Math.Min(MinimumBodyWidth ?? width, width);
        if (selectedMirroring is null)
        {
            selectedMirroring = page.Mirrored;
            FootnoteSeparator = page.FootnoteSeparator;
            BackgroundColor = page.BackgroundColor;
            if (page.Mirrored && gutterAtTop)
            {
                context.Unsupported("Native mirrored margins cannot retain a top-gutter policy; lossy conversion folds declared top gutters into physical top margins and omits the native gutter width and top-gutter setting.");
            }
        }
        if (FootnoteSeparator != page.FootnoteSeparator && !mixedSeparators)
        {
            context.Unsupported("Different footnote separators are selected, but the native separator stories are document-wide; lossy conversion retains the first selected policy.");
            mixedSeparators = true;
        }
        if (selectedMirroring != page.Mirrored && !mixedMirroring)
        {
            context.Unsupported("Mirrored and ordinary page layouts are both selected, but native margin mirroring is document-wide; lossy conversion retains the first selected policy.");
            mixedMirroring = true;
        }
        if (BackgroundColor != page.BackgroundColor && !mixedBackgrounds)
        {
            context.Unsupported("The selected page layouts have different background colors, and the native page color applies to the whole document. Lossy conversion omits the page colors.");
            mixedBackgrounds = true;
            BackgroundColor = null;
        }
    }
    public PageGeometry Master(string name)
    {
        if (!masters.TryGetValue(name, out var master)) { context.Invalid("A referenced master page is missing."); }
        if (master.Page is { } resolved) { return resolved; }
        if (!layouts.TryGetValue((TextStyleScope.StylesAutomatic, master.Layout), out var layout)) { context.Part = master.Part; context.Invalid("A master page layout reference is missing or outside its styles.xml scope."); }
        var page = layout.Page ??= ResolvePage(layout.Patch);
        if (master.DrawingPage is { } drawing)
        {
            var part = context.Part;
            context.Part = master.Part;
            try
            {
                if (drawingPages.TryGetValue((TextStyleScope.StylesAutomatic, drawing), out var fill))
                {
                    var local = layout.Patch.Background;
                    var conflict = local is null ? null
                        : "Conflicting layout and master-page drawing backgrounds use the bound fill in lossy conversion.";
                    var background = fill.Apply(local ?? standard?.Background, conflict, context);
                    var image = !fill.ClearsImage && (layout.Patch.BackgroundImage ?? standard?.BackgroundImage) == true;
                    page = page with { Background = ResolveBackground(background, image) };
                }
                else if (drawingPages.ContainsKey((TextStyleScope.Named, drawing)))
                {
                    context.Unsupported("A master page drawing style outside the automatic style scope has no qualified mapping. Lossy conversion retains the layout background.");
                    page = page with { Background = page.Background with { Paint = PagePaint.Unmapped } };
                }
                else { context.Invalid("A master page drawing style reference is missing or outside its styles.xml scope."); }
            }
            finally { context.Part = part; }
        }
        return master.Page = page with { HeaderFooter = Stories.Any ? Stories.Bind(name) : null };
    }

    public DocumentColumns Section(string? name)
        => Section(name, false);
    public DocumentColumns Section(string? name, bool stylesDocument)
    {
        var fallback = standardSection is null ? DocumentColumns.Single : ResolveSection(standardSection) ?? DocumentColumns.Single;
        if (name is null) { return fallback; }
        if (!sections.TryGetValue((stylesDocument ? TextStyleScope.StylesAutomatic : TextStyleScope.ContentAutomatic, name), out var value) && !sections.TryGetValue((TextStyleScope.Named, name), out value))
        { context.Invalid("A referenced section style is missing or belongs to another family."); }
        return ResolveSection(value) ?? fallback;
    }

    public void Prepare(bool explicitPages, string? writerParagraphBackground)
    {
        paragraphBackground = writerParagraphBackground;
        _ = DefaultPage;
        foreach (var layout in layouts.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            _ = layout.Page ??= ResolvePage(layout.Patch);
        }
        foreach (var master in masters.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var page = Master(master.Name);
            if (master.Next is { } next)
            {
                var following = Master(next);
                if (!explicitPages && !page.Same(following))
                { context.Part = master.Part; context.Unsupported("Automatic master-page changes with different page/header/footer properties require pagination and are omitted; explicit master assignments remain mapped."); }
            }
        }
        if (standardSection is not null) { _ = ResolveSection(standardSection); }
        foreach (var value in sections.Values) { _ = ResolveSection(value); }
    }

    private PageGeometry ResolvePage(PagePatch patch)
    {
        var effective = (standard ?? new()).Overlay(patch);
        var page = new PageGeometry(effective.Width ?? 12240, effective.Height ?? 15840, effective.Left ?? 1440, effective.Right ?? 1440,
            effective.Top ?? 1440, effective.Bottom ?? 1440, effective.Landscape ?? false, effective.NumberFormat ?? "decimal", effective.Vertical, effective.Columns ?? DocumentColumns.Single)
        { HeaderLayout = effective.Header?.Resolve(), FooterLayout = effective.Footer?.Resolve(),
            LinePitch = effective.LinePitch is > 0 ? effective.LinePitch : null,
            Gutter = effective.Gutter ?? 0, GutterAtTop = gutterAtTop, RightGutter = effective.RightGutter == true, Mirrored = effective.Mirrored == true,
            FootnoteSeparator = effective.FootnoteSeparator, Background = ResolveBackground(effective.Background, effective.BackgroundImage) };
        if (page.Width is < 1 or > 31680 || page.Height is < 1 or > 31680)
        { context.Part = patch.SourcePart ?? standard?.SourcePart ?? context.Part; context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "Page dimensions exceed Word's positive 22-inch range."); }
        if ((long)page.Left + page.Right >= page.Width || (long)page.Top + page.Bottom >= page.Height)
        { context.Part = patch.SourcePart ?? standard?.SourcePart ?? context.Part; context.Invalid("Page margins leave no positive body area."); }
        var bindingMargin = page.GutterAtTop ? page.Top : page.RightGutter ? page.Right : page.Left;
        if (page.Gutter > bindingMargin)
        { context.Part = patch.SourcePart ?? standard?.SourcePart ?? context.Part; context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A page gutter exceeds its physical binding margin and cannot retain both gutter width and native geometry."); }
        if (effective.Borders is { } borders)
        {
            var previous = context.Part;
            context.Part = patch.SourcePart ?? standard?.SourcePart ?? previous;
            try
            {
                page = borders.Apply(page, context);
                if ((long)page.Left + page.Right >= page.Width || (long)page.Top + page.Bottom >= page.Height)
                { context.Invalid("Page margins, borders and padding leave no positive body area."); }
            }
            finally { context.Part = previous; }
        }
        return page;
    }

    private PageBackground ResolveBackground(PageBackground? background, bool? image)
    {
        var fill = background.GetValueOrDefault();
        if (image == true) { return fill with { Paint = PagePaint.Unmapped }; }
        // Writer uses the default paragraph brush when there is no page fill.
        return fill is { Color: null, Paint: PagePaint.None } ? new(paragraphBackground, PagePaint.None) : fill;
    }

    private sealed class Layout(PagePatch patch)
    {
        public PagePatch Patch { get; } = patch;
        public PageGeometry? Page { get; set; }
    }

    private DocumentColumns? ResolveSection(SectionStyle value)
    {
        var path = new List<SectionStyle>();
        var seen = new HashSet<(TextStyleScope, string)>();
        var current = value;
        DocumentColumns? result;
        while (true)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (current.Prepared) { result = current.Resolved; break; }
            if (!seen.Add((current.Scope, current.Name))) { context.Part = current.Part; context.Invalid("Section style inheritance contains a cycle."); }
            path.Add(current);
            if (current.Parent is null) { result = null; break; }
            if (!sections.TryGetValue((TextStyleScope.Named, current.Parent), out var parent)) { context.Part = current.Part; context.Invalid("A named section parent style is missing."); }
            current = parent;
        }
        for (var index = path.Count - 1; index >= 0; index--)
        { result = path[index].Columns ?? result; path[index].Resolved = result; path[index].Prepared = true; }
        return result;
    }

    private void Admit(long bytes)
    {
        retained = checked(retained + bytes);
        context.Grow(memory, checked((retained + 65535) / 65536 * 65536));
    }
    public void Dispose() { Stories.Dispose(); scratch.Dispose(); memory.Dispose(); }
    private sealed class SectionStyle(TextStyleScope scope, string name, string? parent, DocumentColumns? columns, string part)
    {
        public TextStyleScope Scope { get; } = scope;
        public string Name { get; } = name;
        public string? Parent { get; } = parent;
        public DocumentColumns? Columns { get; } = columns;
        public string Part { get; } = part;
        public bool Prepared { get; set; }
        public DocumentColumns? Resolved { get; set; }
    }
}
