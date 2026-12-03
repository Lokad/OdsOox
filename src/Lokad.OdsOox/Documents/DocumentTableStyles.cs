using System.Globalization;

namespace Lokad.OdsOox;

internal enum DocumentTableFamily { Table, Row, Column, Cell }
internal readonly record struct DocumentTableStyleKey(DocumentTableFamily Family, TextStyleScope Scope, string Name);
internal sealed record OdtCellBorderWidths(OdtDoubleBorderWidths? Left, OdtDoubleBorderWidths? Right, OdtDoubleBorderWidths? Top,
    OdtDoubleBorderWidths? Bottom)
{
    public OdtCellBorderWidths Overlay(OdtCellBorderWidths child) =>
        new(child.Left ?? Left, child.Right ?? Right, child.Top ?? Top, child.Bottom ?? Bottom);
}

internal readonly record struct WordRowHeight(int? DeclaredSize, bool DeclaredExact, int? MinimumSize, bool? UseOptimalSize)
{
    public WordRowHeight Overlay(WordRowHeight child) => new(
        child.DeclaredSize ?? DeclaredSize, child.DeclaredSize is null ? DeclaredExact : child.DeclaredExact,
        child.MinimumSize ?? MinimumSize, child.UseOptimalSize ?? UseOptimalSize);

    public (int Twips, bool Exact)? Effective
    {
        get
        {
            var size = UseOptimalSize == true ? MinimumSize : DeclaredSize;
            return size is { } twips ? (twips, UseOptimalSize != true && DeclaredExact) : null;
        }
    }
}

internal sealed record WordTablePatch
{
    public WordStyleFormat Text { get; init; } = WordStyleFormat.Empty;
    public int? Width { get; init; }
    public int? PercentWidth { get; init; }
    public decimal? RelativeColumn { get; init; }
    public string? Alignment { get; init; }
    public bool? CollapsingBorders { get; init; }
    public int? LeftMargin { get; init; }
    public WordRowHeight RowHeight { get; init; }
    public bool? CannotSplit { get; init; }
    public bool? TextChangesOnly { get; init; }
    public string? Fill { get; init; }
    public WordBorder? Left { get; init; }
    public WordBorder? Right { get; init; }
    public WordBorder? Top { get; init; }
    public WordBorder? Bottom { get; init; }
    public OdtCellBorderWidths? CellBorderWidths { get; init; }
    public int? PaddingLeft { get; init; }
    public int? PaddingRight { get; init; }
    public int? PaddingTop { get; init; }
    public int? PaddingBottom { get; init; }
    public string? Vertical { get; init; }
    public bool DirectVerticalWriting { get; init; }
    public WordTablePatch Overlay(WordTablePatch child) => new()
    {
        Text = Text.Overlay(child.Text), Width = child.Width ?? Width, PercentWidth = child.PercentWidth ?? PercentWidth,
        RelativeColumn = child.RelativeColumn ?? RelativeColumn, Alignment = child.Alignment ?? Alignment,
        CollapsingBorders = child.CollapsingBorders ?? CollapsingBorders,
        LeftMargin = child.LeftMargin ?? LeftMargin, RowHeight = RowHeight.Overlay(child.RowHeight),
        CannotSplit = child.CannotSplit ?? CannotSplit, TextChangesOnly = child.TextChangesOnly ?? TextChangesOnly,
        Fill = child.Fill ?? Fill, Vertical = child.Vertical ?? Vertical,
        // A lossy native direction is qualified only for the cell's own declaration.
        DirectVerticalWriting = child.DirectVerticalWriting,
        Left = child.Left ?? Left, Right = child.Right ?? Right, Top = child.Top ?? Top, Bottom = child.Bottom ?? Bottom,
        CellBorderWidths = child.CellBorderWidths is { } widths ? CellBorderWidths?.Overlay(widths) ?? widths : CellBorderWidths,
        PaddingLeft = child.PaddingLeft ?? PaddingLeft, PaddingRight = child.PaddingRight ?? PaddingRight,
        PaddingTop = child.PaddingTop ?? PaddingTop, PaddingBottom = child.PaddingBottom ?? PaddingBottom
    };

    public WordTablePatch ResolveCellBorders(ConversionContext context)
    {
        var unmatched = false; var pixels = false; var clamped = false;
        // Word orders a cell's strokes by page coordinates, regardless of which side owns the edge.
        var left = Apply(Left, CellBorderWidths?.Left, false);
        var right = Apply(Right, CellBorderWidths?.Right, true);
        var top = Apply(Top, CellBorderWidths?.Top, false);
        var bottom = Apply(Bottom, CellBorderWidths?.Bottom, true);
        if (unmatched) { context.Unsupported(OdtDoubleBorderWidths.UnmatchedDiagnostic); }
        if (pixels) { context.Unsupported(OdtDoubleBorderWidths.PixelDiagnostic); }
        if (clamped) { context.Unsupported(OdtDoubleBorderWidths.GenericWidthDiagnostic); }
        return CellBorderWidths is null ? this : this with { Left = left, Right = right, Top = top, Bottom = bottom, CellBorderWidths = null };

        WordBorder? Apply(WordBorder? border, OdtDoubleBorderWidths? widths, bool reverse)
        {
            if (border is not { Style: "double" }) { return border; }
            if (widths is not { Absolute: true })
            {
                pixels |= widths is not null;
                clamped |= border.DeferredWidthWarning;
                return widths is null ? border : border with { SourceComponents = widths };
            }
            var (style, size, exact) = widths.Native(reverse);
            unmatched |= !exact;
            return new(style, size, border.Color) { SourceComponents = widths };
        }
    }
}

internal sealed record WordTableInstanceStyle(string Id, string Name);

internal sealed class DocumentTableStyles : IDisposable
{
    private static readonly WordTablePatch Empty = new();
    private readonly ConversionContext context;
    private readonly TextStyles textStyles;
    private readonly IMemoryReservation memory;
    private readonly Dictionary<DocumentTableStyleKey, Definition> definitions = [];
    private readonly Dictionary<DocumentTableFamily, Definition> defaults = [];
    private readonly List<WordTableInstanceStyle> instances = [];
    private readonly Dictionary<(WordTablePatch Cell, WordTablePatch Row, WordTablePatch Column), WordTablePatch> cellFormats = [];
    private long retained;
    public IReadOnlyList<WordTableInstanceStyle> Instances => instances;
    public bool HasLayoutControls { get; private set; }
    public bool HasVisibleBorders { get; private set; }
    public bool HasTrackedRows { get; private set; }

    public DocumentTableStyles(TextStyles textStyles, IMemoryBudget budget, ConversionContext context)
    {
        this.textStyles = textStyles;
        this.context = context;
        memory = context.Reserve(budget, 0);
    }

    public void Add(DocumentTableStyleKey key, string? parent, WordTablePatch patch, TextFontAliases aliases, bool document, bool isDefault)
    {
        Admit(8192 + (key.Name.Length + (long)(parent?.Length ?? 0) + aliases.Characters + patch.Text.Run.Characters + (patch.Text.MasterPage?.Length ?? 0)) * 8);
        HasVisibleBorders |= patch.Top?.Visible == true || patch.Left?.Visible == true || patch.Bottom?.Visible == true || patch.Right?.Visible == true;
        HasTrackedRows |= patch.TextChangesOnly == false;
        HasLayoutControls |= key.Family == DocumentTableFamily.Table && patch.Text.ControlsLayout;
        var definition = new Definition(key, parent, patch, aliases, document, context.Part);
        if (isDefault)
        {
            if (!defaults.TryAdd(key.Family, definition)) { context.Invalid("A default document table style is duplicated."); }
        }
        else if (!definitions.TryAdd(key, definition)) { context.Invalid("A document table style identity is duplicated."); }
    }

    public void Prepare()
    {
        foreach (var definition in defaults.Values) { Resolve(definition); }
        foreach (var definition in definitions.Values) { Resolve(definition); }
    }

    public WordTablePatch Find(DocumentTableFamily family, string? name)
        => Find(family, name, false);
    public WordTablePatch Find(DocumentTableFamily family, string? name, bool stylesDocument)
    {
        var fallback = Default(family);
        return name is null ? fallback : fallback.Overlay(Explicit(family, name, stylesDocument));
    }

    // ODF 16.2 determines each property after the explicit style and its named parents,
    // continuing through row and column declarations before the family default.
    public WordTablePatch CellFormat(WordTablePatch cell, WordTablePatch row, WordTablePatch column)
    {
        var key = (Cell: cell, Row: row, Column: column);
        if (cellFormats.TryGetValue(key, out var found)) { return found; }
        // Definition patches already own their strings. This owner admits actual combinations,
        // immutable result copies and dictionary growth/overlap, never processed cell history.
        Admit(4096);
        var result = Default(DocumentTableFamily.Cell).Overlay(key.Column).Overlay(key.Row).Overlay(key.Cell).ResolveCellBorders(context);
        cellFormats.Add(key, result); return result;
    }

    private WordTablePatch Default(DocumentTableFamily family) => defaults.TryGetValue(family, out var standard) ? Resolve(standard) : Empty;

    public WordTablePatch Explicit(DocumentTableFamily family, string? name)
        => Explicit(family, name, false);
    public WordTablePatch Explicit(DocumentTableFamily family, string? name, bool stylesDocument)
    {
        if (name is null) { return Empty; }
        if (!definitions.TryGetValue(new(family, stylesDocument ? TextStyleScope.StylesAutomatic : TextStyleScope.ContentAutomatic, name), out var value)
            && !definitions.TryGetValue(new(family, TextStyleScope.Named, name), out value))
        {
            context.Invalid("A referenced document table style is missing or has the wrong family.");
        }
        return Resolve(value);
    }

    public WordTableInstanceStyle Instance(string? name)
    {
        Admit(512 + (name?.Length ?? 0) * 4L);
        var value = new WordTableInstanceStyle("T" + instances.Count.ToString(CultureInfo.InvariantCulture), name ?? "Table");
        instances.Add(value);
        return value;
    }

    public void PrepareWordNames(IMemoryBudget budget)
    {
        // The source table name has its own caption. These labels are for generated styles.
        if (!instances.Any(value => !WordStyleNames.Fits(value.Name))) { return; }
        using var scratch = context.Reserve(budget, 65536);
        var names = new WordStyleNames(scratch, context);
        foreach (var value in instances)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (WordStyleNames.Fits(value.Name)) { names.Add(value.Name); }
        }
        for (var i = 0; i < instances.Count; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var value = instances[i];
            if (WordStyleNames.Fits(value.Name)) { continue; }
            var name = names.Replacement(value.Name, value.Id, "", "Table");
            Admit(512 + name.Length * 4L);
            instances[i] = value with { Name = name };
        }
    }

    private WordTablePatch Resolve(Definition definition)
    {
        if (definition.Resolved is { } known) { return known; }
        // Coarse style storage includes inheritance scratch and resolved copies.
        var path = new List<Definition>();
        var seen = new HashSet<DocumentTableStyleKey>();
        var current = definition;
        WordTablePatch result;
        while (true)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (current.Resolved is { } cached) { result = cached; break; }
            if (!seen.Add(current.Key)) { context.Part = current.Part; context.Invalid("Document table style inheritance contains a cycle."); }
            path.Add(current);
            if (current.Parent is null) { result = new(); break; }
            if (!definitions.TryGetValue(new(current.Key.Family, TextStyleScope.Named, current.Parent), out var parent))
            {
                context.Part = current.Part;
                context.Invalid("A named document table parent style is missing.");
            }
            current = parent;
        }
        for (var index = path.Count - 1; index >= 0; index--)
        {
            var item = path[index];
            var patch = item.Patch;
            var part = context.Part;
            context.Part = item.Part;
            if (item.Aliases.Any)
            {
                patch = patch with { Text = patch.Text with { Run = textStyles.ResolveFonts(patch.Text.Run, item.Aliases, item.Document) } };
            }
            if (patch.Text.Run.HasRelativeSizes)
            {
                var fallback = defaults.TryGetValue(item.Key.Family, out var standard) && !ReferenceEquals(standard, item)
                    ? Resolve(standard).Text.Run : WordStyleFormat.Empty.Run;
                patch = patch with { Text = patch.Text with { Run = textStyles.ResolveSizes(patch.Text.Run, result.Text.Run, fallback) } };
            }
            context.Part = part;
            result = result.Overlay(patch);
            item.Resolved = result;
        }
        return result;
    }

    private void Admit(long bytes)
    {
        retained = checked(retained + bytes);
        context.Grow(memory, checked((retained + 65535) / 65536 * 65536));
    }

    public void Dispose() => memory.Dispose();

    private sealed class Definition(DocumentTableStyleKey key, string? parent, WordTablePatch patch, TextFontAliases aliases, bool document, string part)
    {
        public DocumentTableStyleKey Key { get; } = key;
        public string? Parent { get; } = parent;
        public WordTablePatch Patch { get; } = patch;
        public TextFontAliases Aliases { get; } = aliases;
        public bool Document { get; } = document;
        public string Part { get; } = part;
        public WordTablePatch? Resolved { get; set; }
    }
}
