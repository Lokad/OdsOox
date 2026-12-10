using System.Text;

namespace Lokad.OdsOox;

internal enum StyleFamily { Cell, Text, Row, Column, Table, Paragraph, Graphic }
internal enum StyleScope { Named, ContentAutomatic, StylesAutomatic }
internal enum NoteStrokeOpacity { Transparent, Other, Opaque }
internal enum NoteStartReset { Clear, ClearWithZeroWidth }
internal readonly record struct StyleKey(StyleFamily Family, StyleScope Scope, string Name);
internal sealed record BorderSide(string Style, string? Color);
internal sealed record BorderSpec(BorderSide Left, BorderSide Right, BorderSide Top, BorderSide Bottom,
    BorderSide Diagonal, bool DiagonalUp, bool DiagonalDown);
internal sealed record DiagonalBorderSpec(BorderSide Paint, bool Up, bool Down);
internal sealed record AlignmentSpec(string Horizontal, string Vertical, bool Wrap, bool Shrink, int Rotation, int Indent);
internal sealed record CellFormat(int Font, int Fill, int Border, AlignmentSpec Alignment, CellProtection Protection, int BaseStyle, bool ExplicitNoWrap, NumberFormatSpec? NumberFormat)
{
    public FontSet? ScriptFonts { get; init; }
    public bool ValueTypeAlignment { get; init; }
    public bool InheritNormalFont { get; init; }
    public bool InheritNamedFont { get; init; }
    public bool InheritNamedFill { get; init; }
    public bool InheritNamedBorder { get; init; }
    public bool InheritNamedPicture { get; init; }
    public int? IndexedBottom { get; init; }
}
internal readonly record struct CellStyleReference(int Id);
internal readonly record struct NamedCellStyle(string Name, int Format);

internal sealed record StylePatch
{
    public FontPatch Font { get; init; } = new();
    public string? Fill { get; init; }
    public BorderSide? Left { get; init; }
    public BorderSide? Right { get; init; }
    public BorderSide? Top { get; init; }
    public BorderSide? Bottom { get; init; }
    public BorderSide? DiagonalUp { get; init; }
    public BorderSide? DiagonalDown { get; init; }
    public string? Horizontal { get; init; }
    public bool? ValueTypeAlignment { get; init; }
    public string? Vertical { get; init; }
    public bool? Wrap { get; init; }
    public bool? Shrink { get; init; }
    public int? Rotation { get; init; }
    public int? Indent { get; init; }
    public CellProtection? Protection { get; init; }
    public double? Height { get; init; }
    public double? Width { get; init; }
    public bool? Optimal { get; init; }
    public bool? BreakBefore { get; init; }
    public bool? BreakAfter { get; init; }
    public OdfWritingMode? Direction { get; init; }
    public bool? TableVisible { get; init; }
    public string? TabColor { get; init; }
    public bool? AutomaticDirection { get; init; }
    public bool? HangingPunctuation { get; init; }
    public IReadOnlyList<DrawingTabStop>? TabStops { get; init; }
    public int? LabelLeftMargin { get; init; }
    public int? LabelFirstLineIndent { get; init; }
    public DrawingLineSpacing? LabelLineSpacing { get; init; }
    public int? LabelSpaceBefore { get; init; }
    public int? LabelSpaceAfter { get; init; }
    public NumberStyleReference? DataStyle { get; init; }
    public string? MasterPage { get; init; }
    public PrintStart? PrintStart { get; init; }
    public bool? PictureFlipHorizontal { get; init; }
    public bool? PictureFlipVertical { get; init; }
    public int? PictureOpacity { get; init; }
    public OdfImageCrop? ImageCrop { get; init; }
    public string? GradientName { get; init; }
    public DrawingShapeFormat Shape { get; init; } = DrawingShapeFormat.Empty;
    public NoteStrokeOpacity? StrokeOpacity { get; init; }
    public string? NoteOutlineDash { get; init; }
    public NoteStartReset? NoteStartMarkerReset { get; init; }
    public bool HasNoteEndMarker { get; init; }
    public bool? TextOpaque { get; init; }
    public bool? Decorative { get; init; }
    public bool HasUnsupportedTextBoxSizing { get; init; }
    public double? FixedRowHeight => Optimal == true ? null : Height;

    public StylePatch Overlay(StylePatch child) => new()
    {
        Font = Font.Overlay(child.Font), Fill = child.Fill ?? Fill,
        Left = child.Left ?? Left, Right = child.Right ?? Right, Top = child.Top ?? Top, Bottom = child.Bottom ?? Bottom,
        DiagonalUp = child.DiagonalUp ?? DiagonalUp, DiagonalDown = child.DiagonalDown ?? DiagonalDown,
        Horizontal = child.Horizontal ?? Horizontal, Vertical = child.Vertical ?? Vertical,
        ValueTypeAlignment = child.ValueTypeAlignment ?? ValueTypeAlignment,
        Wrap = child.Wrap ?? Wrap, Shrink = child.Shrink ?? Shrink,
        Rotation = child.Rotation ?? Rotation, Indent = child.Indent ?? Indent,
        Protection = child.Protection ?? Protection,
        Height = child.Height ?? Height, Width = child.Width ?? Width, Optimal = child.Optimal ?? Optimal,
        BreakBefore = child.BreakBefore ?? BreakBefore, BreakAfter = child.BreakAfter ?? BreakAfter,
        Direction = child.Direction ?? Direction, AutomaticDirection = child.AutomaticDirection ?? AutomaticDirection,
        HangingPunctuation = child.HangingPunctuation ?? HangingPunctuation,
        TabStops = child.TabStops ?? TabStops,
        LabelLeftMargin = child.LabelLeftMargin ?? LabelLeftMargin,
        LabelFirstLineIndent = child.LabelFirstLineIndent ?? LabelFirstLineIndent,
        LabelLineSpacing = child.LabelLineSpacing ?? LabelLineSpacing,
        LabelSpaceBefore = child.LabelSpaceBefore ?? LabelSpaceBefore,
        LabelSpaceAfter = child.LabelSpaceAfter ?? LabelSpaceAfter,
        TableVisible = child.TableVisible ?? TableVisible, TabColor = child.TabColor ?? TabColor,
        DataStyle = child.DataStyle ?? DataStyle, MasterPage = child.MasterPage ?? MasterPage, PrintStart = child.PrintStart ?? PrintStart,
        PictureFlipHorizontal = child.PictureFlipHorizontal ?? PictureFlipHorizontal, PictureFlipVertical = child.PictureFlipVertical ?? PictureFlipVertical,
        PictureOpacity = child.PictureOpacity ?? PictureOpacity, ImageCrop = child.ImageCrop ?? ImageCrop, Shape = Shape.Overlay(child.Shape),
        GradientName = child.GradientName ?? GradientName,
        StrokeOpacity = child.StrokeOpacity ?? StrokeOpacity,
        NoteOutlineDash = child.NoteOutlineDash ?? NoteOutlineDash,
        NoteStartMarkerReset = child.NoteStartMarkerReset ?? NoteStartMarkerReset,
        HasNoteEndMarker = child.HasNoteEndMarker || HasNoteEndMarker,
        TextOpaque = child.TextOpaque ?? TextOpaque,
        Decorative = child.Decorative ?? Decorative,
        HasUnsupportedTextBoxSizing = HasUnsupportedTextBoxSizing || child.HasUnsupportedTextBoxSizing
    };
}

internal sealed class SpreadsheetStyles : IDisposable
{
    public static FontSpec InitialFont => new("Arial", 10, false, false, "none", "single", false, null);
    public static AlignmentSpec InitialAlignment => new("general", "bottom", false, false, 0, 0);
    public static BorderSpec InitialBorder { get; } = new(new("none", null), new("none", null), new("none", null), new("none", null), new("none", null), false, false);
    private readonly ConversionContext context;
    private readonly bool calcProducer;
    private Definition? calcDefaultFontOwner;
    private XlsxIndexedColors? indexedColors;
    private Dictionary<string, DrawingLinearGradient?>? linearGradients;
    private string? noteOutlineDash;
    private bool sawOutlineDashDeclaration;
    private bool reportedLinearGradient;
    private bool reportedLinearGradientBorder;
    private bool reportedLinearEllipseGradient;
    private bool reportedNamedCellWeightInheritance;
    private bool reportedNamedNumberPictureInheritance;
    private bool reportedNamedColumnPictureInheritance;
    private bool reportedNamedPaintPictureInheritance;
    private bool reportedNamedAudPictureInheritance;
    private bool reportedNamedFillInheritance;
    private bool reportedNamedLeftBorderBoundary;
    private bool reportedEqualBottomInheritance;
    private bool reportedEqualBottomSwatch;
    private bool reportedNamedNumberScriptFonts;
    private bool reportedPartialNamedNumberFont;
    private readonly IMemoryReservation reservation;
    private readonly Dictionary<StyleKey, Definition> definitions = [];
    private bool defaultHasActiveRasterColor;
    private bool hasPendingWatermarks;
    private readonly Dictionary<StyleFamily, StylePatch> defaults = [];
    private readonly HashSet<StyleFamily> headerFamilies = [];
    private readonly Dictionary<(bool Document, string Name), (string? Name, FontHints Hints)> fontNames = [];
    private readonly Dictionary<StyleKey, CellStyleReference> cellIds = [];
    private readonly Dictionary<(CellStyleReference? Cell, CellStyleReference? Row, CellStyleReference? Column), int> cascades = [];
    private readonly StyleTable<CellBinding> bindings;
    private readonly Dictionary<(FontSet Fonts, FontPatch Patch), FontSet> textIds = [];
    private readonly Dictionary<int, int> multilineIds = [];
    private readonly Dictionary<(int Style, CellKind Kind, string? Currency), int> valueIds = [];
    private readonly Dictionary<(int Style, CellKind Kind, bool Formula), int> scalarFontIds = [];
    private readonly Dictionary<(int Style, CellKind Kind, bool Formula), int> alignmentIds = [];
    private readonly StyleTable<FontSpec> fonts;
    private readonly StyleTable<string> fills;
    private readonly StyleTable<BorderSpec> borders;
    private readonly StyleTable<CellFormat> formats;
    private StyleTable<CellFormat>? nativeFormats;
    private readonly List<int> nativeFormatIds = [];
    private readonly List<NamedCellStyle> namedStyles = [];
    private long strings;
    private long tabStorage;
    private int entries;
    private int capacity;
    private bool frozen;
    public XlsxIndexedColors IndexedColors => indexedColors ?? throw new InvalidOperationException("Resolve styles before use.");
    public IReadOnlyList<FontSpec> Fonts => fonts.Values;
    public IReadOnlyList<string> Fills => fills.Values;
    public IReadOnlyList<BorderSpec> Borders => borders.Values;
    public IReadOnlyList<CellFormat> Formats => nativeFormats?.Values ?? formats.Values;
    public IReadOnlyList<NamedCellStyle> NamedStyles => namedStyles;
    public bool HasScriptFonts { get; private set; }
    public bool MayHideTables { get; private set; }
    public bool HasFixedRowHeights { get; private set; }
    public SpreadsheetNumberFormats Numbers { get; }
    public SpreadsheetPrintStyles Printing { get; }
    public SpreadsheetConditions Conditions { get; }
    public ShapeTabIntervals TabIntervals { get; }
    public ShapeUnderlinePlan ShapeUnderlines { get; }
    public ShapeDecorations Decorations { get; }
    public NoteStartMarkers NoteMarkers { get; }
    public DocumentTheme? Theme { get; private set; }
    private bool themeSeen;
    public async Task ReadThemeAsync(XmlPart xml)
    {
        if (themeSeen) { context.Invalid("A document theme is duplicated."); }
        themeSeen = true; Theme = await DocumentTheme.ReadAsync(xml, Retain, context).ConfigureAwait(false);
    }

    public SpreadsheetStyles(IMemoryBudget budget, ConversionContext context, bool calcProducer, string? documentTitle)
    {
        this.context = context;
        this.calcProducer = calcProducer;
        reservation = context.Reserve(budget, 8192);
        fonts = new(this); fills = new(this); borders = new(this); formats = new(this);
        bindings = new(this);
        Numbers = new(budget, context);
        Printing = new(budget, context, this, calcProducer, documentTitle);
        Conditions = new(this, budget, context);
        TabIntervals = new(budget, context);
        ShapeUnderlines = new(budget, context);
        Decorations = new(budget, context);
        NoteMarkers = new(budget, context);
    }

    // This group covers source definitions, resolution paths, lookup/cache growth and interned
    // target tables. Strings are charged before retention; capacity estimates include overlap.
    private void Retain(int characters)
    {
        entries = checked(entries + 1);
        strings = checked(strings + characters * 4L);
        if (entries > capacity) { capacity = Math.Max(8, checked(capacity * 2)); }
        GrowReservation();
    }

    public void AdmitTabStorage()
    {
        // Covers list and array headers, spare capacity and overlap during growth.
        tabStorage = checked(tabStorage + 128);
        GrowReservation();
    }

    private void GrowReservation() => context.Grow(reservation, checked(8192 + strings + capacity * 4096L + tabStorage));

    public bool HasUnboundFontFaces { get; private set; }

    public void AddFontName(bool document, string name, string? family, FontHints hints)
    {
        EnsureMutable();
        Retain(checked(name.Length + (family?.Length ?? 0)));
        if (!fontNames.TryAdd((document, name), (family, hints))) { context.Invalid("A font-face name is duplicated in its document scope."); }
        HasUnboundFontFaces |= family is null;
    }

    public void ReportUnboundFontFace()
        => context.Unsupported("A referenced font-face declaration has no font family. Lossy conversion retains the direct or inherited font.");

    public void Add(StyleKey key, string? parent, string? displayName, StylePatch patch, string? watermarkSource)
    {
        EnsureMutable();
        Retain(checked(key.Name.Length + (parent?.Length ?? 0) + (displayName?.Length ?? 0) + PatchCharacters(patch) + (watermarkSource?.Length ?? 0)));
        HasScriptFonts |= patch.Font.HasScriptProfiles;
        MayHideTables |= patch.TableVisible == false;
        var watermark = watermarkSource is null ? null : new RasterWatermark(context.Part, watermarkSource, OdsStyleReader.UnsupportedStyleProperty);
        hasPendingWatermarks |= watermark is not null;
        if (!definitions.TryAdd(key, new(parent, displayName, patch, watermark))) { context.Invalid("A style name is duplicated in its family and scope."); }
    }

    public void AddLinearGradient(string name, DrawingLinearGradient? gradient)
    {
        EnsureMutable();
        Retain(checked(name.Length + 12));
        var gradients = linearGradients ??= new(StringComparer.Ordinal);
        // Ambiguous names must not choose one of two different definitions.
        if (!gradients.TryAdd(name, gradient)) { gradients[name] = null; }
    }

    public void ObserveNoteOutlineDash(string? qualifiedName)
    {
        EnsureMutable();
        // Qualify only a workbook with one unambiguous dash definition.
        if (sawOutlineDashDeclaration) { noteOutlineDash = null; return; }
        sawOutlineDashDeclaration = true;
        if (qualifiedName is not { Length: > 0 }) { return; }
        Retain(qualifiedName.Length);
        noteOutlineDash = qualifiedName;
    }

    public bool UsesLongNoteOutline(string? graphicName, StylePatch graphic)
        => noteOutlineDash is not null && graphicName is not null
            && graphic is { StrokeOpacity: null, HasNoteEndMarker: false,
                PictureFlipHorizontal: not true, PictureFlipVertical: not true,
                Shape: { Stroke: "dash", StrokeWidth: > 0, StrokeColor: "FF000000", StrokeCap: null or "butt", StrokeJoin: null or "round" } }
            && definitions.TryGetValue(new(StyleFamily.Graphic, StyleScope.ContentAutomatic, graphicName), out var child)
            && child is { Parent: "Note", Patch: { NoteStartMarkerReset: NoteStartReset.ClearWithZeroWidth,
                Shape: { Stroke: null, StrokeWidth: null, StrokeColor: null } } }
            && definitions.TryGetValue(new(StyleFamily.Graphic, StyleScope.Named, "Note"), out var owner)
            && owner.Parent == "Default"
            && owner.Patch.NoteOutlineDash == noteOutlineDash;

    public (string? Join, bool Inherited, string? Color) CalcNoteOutline(string? graphicName, StylePatch graphic)
    {
        if (!calcProducer || graphicName is null
            || graphic is not { HasNoteEndMarker: false, PictureFlipHorizontal: not true, PictureFlipVertical: not true,
                Shape: { StrokeCap: null or "butt", Shadow.Visible: not true } }
            || !definitions.TryGetValue(new(StyleFamily.Graphic, StyleScope.ContentAutomatic, graphicName), out var child)
            || child is not { Parent: "Note", Patch: { NoteStartMarkerReset: not null, StrokeOpacity: NoteStrokeOpacity.Opaque,
                Shape: { Stroke: "solid", StrokeColor: var color, StrokeWidth: > 0, StrokeJoin: var localJoin } } }
            || !definitions.TryGetValue(new(StyleFamily.Graphic, StyleScope.Named, "Note"), out var owner)
            || owner.Parent != "Default")
        { return default; }
        if (color is null)
        {
            return localJoin is "round" or "miter"
                && owner.Patch.Shape is { Stroke: "solid", StrokeColor: { } inheritedColor }
                && inheritedColor != "FF000000" && graphic.Shape.StrokeColor == inheritedColor
                ? (localJoin, true, inheritedColor) : default;
        }
        if (color != "FF000000")
        { return localJoin is "round" or "miter" ? (localJoin, false, color) : default; }
        if (localJoin is "round" or "bevel" or "miter") { return (localJoin, false, null); }
        return localJoin is null && owner.Patch.Shape.StrokeJoin is ("bevel" or "miter") and var join
            ? (join, true, null) : default;
    }

    public FontPatch? CalcNoteContinuationFont(string? graphicName, FontPatch prefix, bool opaqueText)
    {
        if (!calcProducer || graphicName is null
            || !definitions.TryGetValue(new(StyleFamily.Graphic, StyleScope.ContentAutomatic, graphicName), out var child)
            || child is not { Parent: "Note", Patch.Font: var childFont } || childFont != FontPatch.Empty
            || !definitions.TryGetValue(new(StyleFamily.Graphic, StyleScope.Named, "Note"), out var owner)
            || owner is not { Parent: "Default", Patch.Font.Latin: { Name: { Length: > 0 } face, Alias: null, Size: > 10 } western })
        { return null; }

        var first = prefix.Latin;
        var ownerFont = owner.Patch.Font;
        var color = ownerFont.Color;
        if (first.Size != 10
            || !UsesRegularPrefix(first.Bold, western.Bold) || !UsesRegularPrefix(first.Italic, western.Italic)
            || color is not null && (!opaqueText || prefix.AutomaticColor != true)
            || prefix != (FontPatch.Empty with { Latin = first, AutomaticColor = color is null ? null : true })
            || ownerFont != (FontPatch.Empty with { Latin = western, Asian = ownerFont.Asian, Complex = ownerFont.Complex, Color = color }))
        { return null; }
        var firstFace = first.Name;
        if (first.Alias is { } alias && TryFontFace(first.StylesDocument, alias, out var hint)) { firstFace = hint.Name; }
        if (firstFace != "Liberation Sans") { return null; }

        return FontPatch.Empty with
        {
            Latin = FontProfile.Empty with { Name = face, Size = western.Size, Bold = western.Bold, Italic = western.Italic },
            Color = color
        };

        // Calc opens the first rich-text run at the caption defaults.
        static bool UsesRegularPrefix(bool? prefix, bool? owner) =>
            owner is null && prefix is null || owner == true && prefix == false;
    }

    public DrawingLinearGradient? MatchShapeGradient(string? graphic, string? paragraph)
    {
        if (linearGradients is null || graphic is null || paragraph is null
            || !definitions.TryGetValue(new(StyleFamily.Graphic, StyleScope.ContentAutomatic, graphic), out var drawing)
            || !definitions.TryGetValue(new(StyleFamily.Paragraph, StyleScope.ContentAutomatic, paragraph), out var insertion)
            || drawing.Parent is not (null or "Default") || insertion.Parent is not null
            || drawing.Patch.Shape is not { Fill: "gradient", FillOpacity: null or 100000 }
            || drawing.Patch.GradientName is not { } name || name != insertion.Patch.GradientName)
        { return null; }
        return linearGradients.GetValueOrDefault(name);
    }

    public void ReportLinearGradient(bool hasBorder, bool ellipse)
    {
        if (ellipse)
        {
            if (reportedLinearEllipseGradient) { return; }
            context.Unsupported("The editable worksheet ellipse retains its linear gradient stops and angle. The named gradient palette and reusable insertion paint are omitted.");
            reportedLinearEllipseGradient = true;
            return;
        }
        if (hasBorder)
        {
            if (reportedLinearGradientBorder) { return; }
            context.Unsupported("The editable worksheet rectangle uses its first linear gradient stop to retain the flat fill border. The independent border setting, named palette and reusable insertion paint are omitted.");
            reportedLinearGradientBorder = true;
            return;
        }
        if (reportedLinearGradient) { return; }
        context.Unsupported("The editable worksheet rectangle retains its linear gradient stops and angle. The named gradient palette and reusable insertion paint are omitted.");
        reportedLinearGradient = true;
    }

    public void SetDefault(StyleFamily family, StylePatch patch, bool activeRasterColor)
    {
        EnsureMutable();
        if (headerFamilies.Contains(family)) { context.Invalid("Default styles must precede master-page header/footer content."); }
        Retain(PatchCharacters(patch));
        HasScriptFonts |= patch.Font.HasScriptProfiles;
        MayHideTables |= patch.TableVisible == false;
        if (!defaults.TryAdd(family, patch)) { context.Invalid("A default style is duplicated for its family."); }
        if (family == StyleFamily.Graphic) { defaultHasActiveRasterColor = activeRasterColor; }
    }

    public void Freeze(IReadOnlyList<int> gridColors)
    {
        if (frozen) { return; }
        frozen = true;
        indexedColors = new(gridColors);
        Numbers.Freeze();
        Printing.Freeze();
        HasFixedRowHeights = Default(StyleFamily.Row).FixedRowHeight is not null;
        foreach (var (key, definition) in definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            Resolve(key, definition);
            if (key.Family == StyleFamily.Row && definition.Resolved?.FixedRowHeight is not null)
            { HasFixedRowHeights = true; }
            if (definition.Resolved?.DataStyle is { } reference) { Numbers.ValidateReference(reference); }
        }
        var normal = Default(StyleFamily.Cell);
        Conditions.ValidateTargets();
        fonts.Intern(Font(FontSet.Initial, normal.Font).Latin);
        fills.Intern("none");
        fills.Intern("gray125");
        borders.Intern(InitialBorder);
        _ = InternFormat(normal, 0, false);
        Retain(0);
        namedStyles.Add(new("Normal", 0));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, definition) in definitions)
        {
            if (key.Family != StyleFamily.Cell || key.Scope != StyleScope.Named) { continue; }
            var name = definition.DisplayName ?? key.Name;
            if (name.Length > 255 || name.Length == 0)
            {
                context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A named cell style exceeds the supported XLSX name bound.");
            }
            if (!names.Add(name)) { context.Invalid("Named cell styles have duplicate case-insensitive display names."); }
            Retain(0);
            if (string.Equals(name, "Normal", StringComparison.OrdinalIgnoreCase)) { definition.NamedId = 0; }
            else { definition.NamedId = namedStyles.Count; namedStyles.Add(new(name, 0)); }
        }
        if (calcProducer && !names.Contains("Normal")
            && definitions.TryGetValue(new(StyleFamily.Cell, StyleScope.Named, "Default"), out var calcDefault)
            && calcDefault is { Parent: null, DisplayName: null or "Default" } && calcDefault.Patch == Empty)
        {
            // Calc's empty named Default gets its font from the sheet's built-in default.
            calcDefaultFontOwner = calcDefault;
            IndexNamedPaintOwners();
        }
        foreach (var (key, definition) in definitions)
        {
            if (definition.NamedId is not { } id) { continue; }
            namedStyles[id] = new(definition.DisplayName ?? key.Name, OwnFormat(CellStyle(key, definition)));
        }
    }

    private void IndexNamedPaintOwners()
    {
        foreach (var (key, definition) in definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (key.Family != StyleFamily.Cell || definition.Parent is not { } ancestor
                || !definitions.TryGetValue(new(StyleFamily.Cell, StyleScope.Named, ancestor), out var parent)) { continue; }
            var ownerPaint = NamedOwnerPaint(parent, out var ownerPicture);
            if (ownerPaint == NamedPaint.None) { continue; }
            var local = definition.Patch;
            if (key.Scope != StyleScope.ContentAutomatic || HasAmbiguousLocalPaint(local, parent.Patch, ownerPaint)
                || local.DataStyle is { } picture
                    && (!Numbers.TryQualifiedNamedDecimal(picture, out var grouped) || grouped == ownerPicture))
            {
                // Both editors can merge some equal-looking or explicitly cleared local paint with the owner.
                // Keep the entire owner on the preceding path when a child requires that distinction.
                parent.HasAmbiguousPaintChild = true;
            }
            else if ((local.Fill is not null || HasLocalBorder(local) || local.DataStyle is not null)
                && IsNamedPaintChild(local, parent.Patch, ownerPaint))
            {
                parent.HasIndependentPaintChild = true;
                parent.HasEqualBottomChild |= ownerPaint == NamedPaint.OwnerBorder
                    && QualifiedNamedBottomBorder(parent.Patch) && local.Bottom == parent.Patch.Bottom;
            }
        }
        foreach (var (key, owner) in definitions)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!owner.HasEqualBottomChild || owner.HasAmbiguousPaintChild) { continue; }
            if (Conditions.HasMaps(key) || owner.Patch.Bottom?.Color is not { } color)
            { owner.HasAmbiguousPaintChild = true; continue; }
            owner.EqualBottomIndex = IndexedColors.ReserveEqualBottom(color);
            owner.HasAmbiguousPaintChild = owner.EqualBottomIndex is null;
        }
    }

    private NamedPaint NamedOwnerPaint(Definition owner, out bool grouped)
    {
        var patch = owner.Patch;
        grouped = false;
        if (owner is not { NamedId: > 0, Parent: "Default", HasAmbiguousPaintChild: false }
            || patch.DataStyle is not { } picture || patch.Font.HasScriptProfiles || !CompleteFont(patch.Font.Latin)
            || !Numbers.TryQualifiedNamedDecimal(picture, out grouped)) { return NamedPaint.None; }
        var allowed = Empty with { DataStyle = picture, Font = patch.Font };
        if (patch.Fill is { } fill && fill != "none" && patch == (allowed with { Fill = fill }))
        { return NamedPaint.OwnerFill; }
        return (QualifiedNamedHorizontalBorders(patch) || QualifiedNamedBottomBorder(patch))
            && patch == BorderPatch(allowed, patch) ? NamedPaint.OwnerBorder : NamedPaint.None;
    }

    private static bool HasAmbiguousLocalPaint(StylePatch child, StylePatch owner, NamedPaint ownerPaint)
        => ownerPaint == NamedPaint.OwnerFill
            ? child.Fill == "none" || child.Fill == owner.Fill
            : HasAmbiguousLocalBorder(child, owner);

    private static bool HasAmbiguousLocalBorder(StylePatch child, StylePatch owner)
    {
        if (!HasLocalBorder(child)) { return false; }
        if (QualifiedNamedBottomBorder(owner))
        {
            if (QualifiedNamedBottomBorder(child))
            {
                return child.Bottom == owner.Bottom && !IsNamedPaintChild(child, owner, NamedPaint.OwnerBorder);
            }
            return !QualifiedNamedHorizontalBorders(child) || child.Bottom == InitialBorder.Bottom
                || child.Bottom == owner.Bottom || !IsNamedPaintChild(child, owner, NamedPaint.OwnerBorder);
        }
        if (!QualifiedNamedHorizontalBorders(child))
        {
            // The left-only addition uses a distinct local horizontal pair.
            return owner.Bottom == InitialBorder.Bottom || !QualifiedNamedSideBorderChild(child)
                || child.Right == InitialBorder.Right && child.Top == owner.Top && child.Bottom == owner.Bottom;
        }
        // XLSX applies both edges as one format. A child can add a bottom edge with a distinct top.
        // Clearing an active owner edge or matching the whole owner border loses the distinction.
        var ownerHasBottom = owner.Bottom != InitialBorder.Bottom;
        var childHasBottom = child.Bottom != InitialBorder.Bottom;
        return ownerHasBottom != childHasBottom ? ownerHasBottom || child.Top == owner.Top
            : child.Top == owner.Top && child.Bottom == owner.Bottom;
    }

    private static bool IsNamedPaintChild(StylePatch child, StylePatch owner, NamedPaint ownerPaint)
    {
        var allowed = Empty with { DataStyle = child.DataStyle };
        if (ownerPaint == NamedPaint.OwnerFill)
        {
            return child == (allowed with { Fill = child.Fill })
                || child.Left is { Style: "thin", Color: not null } && child.Right is { Style: "thin", Color: not null }
                    && QualifiedNamedSideBorderChild(child);
        }
        return child == allowed
            || (QualifiedNamedHorizontalBorders(child)
                || QualifiedNamedBottomBorder(owner) && QualifiedNamedBottomBorder(child))
                && child == BorderPatch(allowed, child)
            || QualifiedNamedSideBorderChild(child)
            || child.Fill is not (null or "none")
                && child == (allowed with { Fill = child.Fill });
    }

    private static bool HasLocalBorder(StylePatch patch)
        => patch.Top is not null || patch.Left is not null || patch.Right is not null || patch.Bottom is not null
            || patch.DiagonalUp is not null || patch.DiagonalDown is not null;

    private static bool QualifiedNamedHorizontalBorders(StylePatch patch)
        => patch.Top is { Style: "thin", Color: not null }
            && patch.Left == InitialBorder.Left && patch.Right == InitialBorder.Right
            && (patch.Bottom == InitialBorder.Bottom || patch.Bottom is { Style: "thin", Color: not null });

    private static bool QualifiedNamedBottomBorder(StylePatch patch)
        => patch.Bottom is { Style: "thin", Color: not null } && patch.Top == InitialBorder.Top
            && patch.Left == InitialBorder.Left && patch.Right == InitialBorder.Right;

    private static bool QualifiedNamedSideBorderChild(StylePatch patch)
    {
        var thinLeft = patch.Left is { Style: "thin", Color: not null };
        var thinRight = patch.Right is { Style: "thin", Color: not null };
        return (thinLeft || thinRight) && (thinLeft || patch.Left == InitialBorder.Left)
            && (thinRight || patch.Right == InitialBorder.Right) && patch.Bottom is { Style: "thin", Color: not null }
            && QualifiedNamedHorizontalBorders(patch with { Left = InitialBorder.Left, Right = InitialBorder.Right })
            && patch == BorderPatch(Empty with { DataStyle = patch.DataStyle }, patch);
    }

    private static StylePatch BorderPatch(StylePatch basis, StylePatch local)
        => basis with { Top = local.Top, Left = local.Left, Right = local.Right, Bottom = local.Bottom };

    public StylePatch Layout(StyleFamily family, string? name) => Layout(family, name, out _);
    public StylePatch Layout(StyleFamily family, string? name, out RasterWatermark? watermark)
    {
        watermark = null;
        if (name is null) { return Default(family); }
        var definition = Find(family, name).Definition;
        if (!defaultHasActiveRasterColor) { watermark = definition.Watermark; }
        return definition.Resolved ?? throw new InvalidOperationException("Resolve styles before use.");
    }

    public void ReportWatermarks()
    {
        if (!hasPendingWatermarks) { return; }
        foreach (var value in definitions.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            value.Watermark?.Report(context);
        }
    }

    public (StylePatch Layout, double? DeclaredWidth) ColumnLayout(string? name)
    {
        if (name is null) { return (Default(StyleFamily.Column), null); }
        var definition = Find(StyleFamily.Column, name).Definition;
        var layout = definition.Resolved ?? throw new InvalidOperationException("Resolve styles before use.");
        return (layout, definition.Declared?.Width);
    }

    public StylePatch Declared(StyleFamily family, string? name) => name is null ? Empty
        : Find(family, name).Definition.Declared ?? throw new InvalidOperationException("Resolve styles before use.");

    public CellStyleReference CellStyle(string name)
    {
        var (key, definition) = Find(StyleFamily.Cell, name);
        var style = CellStyle(key, definition);
        if (!reportedNamedCellWeightInheritance
            && definition.WesternBoldOwner?.NamedId is > 0 and { } owner
            && bindings.Values[style.Id].NamedBase is > 0 and { } basis
            && basis != owner)
        {
            context.Unsupported("XLSX retains the current Western font weight of an applied named cell style, but later edits to its named ancestor no longer propagate to it.");
            reportedNamedCellWeightInheritance = true;
        }
        return style;
    }

    private CellStyleReference CellStyle(StyleKey key, Definition definition)
    {
        if (cellIds.TryGetValue(key, out var id)) { return id; }
        var parent = definition.Parent is { } parentName
            ? definitions[new(StyleFamily.Cell, StyleScope.Named, parentName)] : null;
        var basis = definition.NamedId ?? parent?.NamedId;
        var patch = definition.Resolved ?? throw new InvalidOperationException("Resolve styles before use.");
        var declared = definition.Declared ?? throw new InvalidOperationException("Resolve declared style properties before use.");
        declared = declared with { Font = declared.Font.ForBinding() };
        var format = InternFormat(patch, basis ?? 0, definition == calcDefaultFontOwner);
        var conditional = Conditions.HasMaps(key) ? key : (StyleKey?)null;
        var namedNumberFont = NamedNumberFont.None;
        if (calcDefaultFontOwner is not null && definition.NamedId is > 0
            && definition.Parent == "Default" && CompleteNamedNumberFont(definition.Patch.Font))
        { namedNumberFont = NamedNumberFont.Direct; }
        else if (calcDefaultFontOwner is not null && definition.NamedId is > 0 && definition.Parent == "Default"
            && conditional is null && HasPartialNamedNumberFont(definition.Patch))
        { namedNumberFont = NamedNumberFont.Partial; }
        else if (calcDefaultFontOwner is not null && key.Scope == StyleScope.ContentAutomatic && conditional is null
            && parent is { NamedId: > 0, Parent: "Default" })
        {
            var owner = parent.Patch;
            if (owner == (Empty with { Font = owner.Font, DataStyle = owner.DataStyle }) && CompleteNamedNumberFont(owner.Font)
                && !Conditions.HasMaps(new(StyleFamily.Cell, StyleScope.Named, definition.Parent!)))
            {
                var local = definition.Patch;
                if (owner.DataStyle is not null)
                {
                    if (!owner.Font.HasScriptProfiles && HasLocalNumberAppearance(local, Empty, combineBorderAndAppearance: true)
                        && IsQualifiedFixedDecimal(formats.Values[format].NumberFormat))
                    { namedNumberFont = NamedNumberFont.InheritedPicture; }
                    else if (!owner.Font.HasScriptProfiles && local.DataStyle is not null
                        && local == (Empty with { DataStyle = local.DataStyle, Fill = local.Fill })
                        && local.Fill != "none" && FixedDecimalCode(formats.Values[format].NumberFormat) == "#,##0.00")
                    { namedNumberFont = NamedNumberFont.ColumnLocalPicture; }
                }
                else if (!owner.Font.HasScriptProfiles && HasLocalBoxWithAppearance(local))
                { namedNumberFont = NamedNumberFont.LocalBox; }
                else if (HasLocalNumberAppearance(local, Empty, !owner.Font.HasScriptProfiles))
                { namedNumberFont = NamedNumberFont.LocalAppearance; }
                else if (local.DataStyle is { } picture)
                {
                    var pictureOnly = Empty with { DataStyle = picture };
                    if (local == pictureOnly && !owner.Font.HasScriptProfiles
                        && IsQualifiedLocalScalarPicture(formats.Values[format].NumberFormat))
                    { namedNumberFont = NamedNumberFont.LocalScalarPicture; }
                    else if (local == pictureOnly || HasLocalNumberAppearance(local, pictureOnly, combineBorderAndAppearance: true))
                    { namedNumberFont = NamedNumberFont.LocalPicture; }
                }
            }
        }
        var namedPaint = NamedPaint.None;
        int? equalBottomIndex = null;
        if (calcDefaultFontOwner is not null && conditional is null)
        {
            if (key.Scope == StyleScope.Named && definition.HasIndependentPaintChild
                && NamedOwnerPaint(definition, out _) is var directPaint && directPaint != NamedPaint.None)
            { namedPaint = NamedPaint.Qualified | directPaint | NamedPaint.OwnerPicture; }
            else if (key.Scope == StyleScope.ContentAutomatic && parent is { HasIndependentPaintChild: true }
                && NamedOwnerPaint(parent, out _) is var ownerPaint && ownerPaint != NamedPaint.None
                && !Conditions.HasMaps(new(StyleFamily.Cell, StyleScope.Named, definition.Parent!)))
            {
                var local = definition.Patch;
                if (IsNamedPaintChild(local, parent.Patch, ownerPaint))
                {
                    namedPaint = NamedPaint.Qualified;
                    if (ownerPaint == NamedPaint.OwnerFill ? local.Fill is null : !HasLocalBorder(local)) { namedPaint |= ownerPaint; }
                    if (local.DataStyle is null) { namedPaint |= NamedPaint.OwnerPicture; }
                    if (parent.EqualBottomIndex is { } index && QualifiedNamedBottomBorder(local)
                        && local.Bottom == parent.Patch.Bottom) { equalBottomIndex = index; }
                    if (ownerPaint == NamedPaint.OwnerBorder && local.Left is { Style: "thin", Color: not null }
                        && local.Right == InitialBorder.Right) { namedPaint |= NamedPaint.LocalLeftBorder; }
                }
            }
        }
        var ownsNamedAustralianDollarPicture = definition.NamedId is > 0 && definition.Patch.DataStyle is not null
            && conditional is null && formats.Values[format].NumberFormat is { Id: >= 164, Kind: NumberFormatKind.Currency } money
            && Numbers.Pictures[money.Id - 164] is { StandardCode: """[$$-C09]0;[RED]\([$$-C09]0\)""", ExtendedCode: null };
        id = new(bindings.Intern(new(declared, format, basis, conditional, namedNumberFont, namedPaint, equalBottomIndex, ownsNamedAustralianDollarPicture)));
        Retain(0);
        cellIds.Add(key, id);
        return id;
    }

    public int CellFont(int style) => formats.Values[style].Font;
    public NumberTextAffixes? TextAffixes(int style) => formats.Values[style].NumberFormat?.TextAffixes;

    public bool IsLegacyKoreanWonFormat(int style) => formats.Values[style].NumberFormat?.LegacyKoreanWon == true;
    public int NativeFormat(int style) => nativeFormats is null ? style : nativeFormatIds[style];
    public FontSet CellFonts(int style) => formats.Values[style].ScriptFonts ?? new(fonts.Values[CellFont(style)], FontProfile.Empty, FontProfile.Empty);
    public int OwnFormat(CellStyleReference? style) => style is { } value ? bindings.Values[value.Id].Format : 0;
    public int ColumnFormat(CellStyleReference? style)
    {
        if (style is not { } value) { return 0; }
        var binding = bindings.Values[value.Id];
        if (binding is not { NamedNumberFont: NamedNumberFont.Direct, NamedBase: { } basis, Conditional: null }
            || binding.Declared.Font.HasScriptProfiles) { return binding.Format; }
        if (binding.Declared == (Empty with { Font = binding.Declared.Font }))
        { return UseNamedFont(basis, binding.Format); }
        if (!OwnsColumnPicture(binding)) { return binding.Format; }
        var format = UseNamedFont(basis, binding.Format);
        if (format == binding.Format) { return format; }
        if (!reportedNamedColumnPictureInheritance)
        {
            context.Unsupported("The editable named column picture survives the first save in Calc, but Calc saves it as a direct cell picture and later named picture edits no longer update the saved cells.");
            reportedNamedColumnPictureInheritance = true;
        }
        return InternFormat(formats.Values[format] with { InheritNamedPicture = true });
    }

    private bool OwnsColumnPicture(CellBinding binding) =>
        binding is { NamedNumberFont: NamedNumberFont.Direct, NamedBase: > 0, Conditional: null }
        && !binding.Declared.Font.HasScriptProfiles && binding.Declared.DataStyle is not null
        && binding.Declared == (Empty with { Font = binding.Declared.Font, DataStyle = binding.Declared.DataStyle })
        && FixedDecimalCode(formats.Values[binding.Format].NumberFormat) == "0.00";

    public int? RowFormat(CellStyleReference? style)
    {
        if (style is not { } value) { return null; }
        var binding = bindings.Values[value.Id];
        return binding.NamedBase is null && binding.Declared == Empty ? null : UseNamedRowFont(value, binding.Format);
    }

    private int UseNamedRowFont(CellStyleReference row, int format)
    {
        var binding = bindings.Values[row.Id];
        if (!calcProducer || binding.NamedBase is not { } basis || basis == 0) { return format; }
        return CompleteFont(binding.Declared.Font.Latin) ? UseNamedFont(basis, format) : format;
    }

    public int InheritNamedAustralianDollarPicture(CellStyleReference style, int format)
    {
        var binding = bindings.Values[style.Id];
        var current = formats.Values[format];
        if (!binding.OwnsNamedAustralianDollarPicture || binding.NamedBase is not { } basis || current.BaseStyle != basis
            || current.NumberFormat != formats.Values[namedStyles[basis].Format].NumberFormat)
        { return format; }

        if (!reportedNamedAudPictureInheritance)
        {
            context.Unsupported("Calc saves this inherited Australian dollar picture as a direct cell picture in XLSX. Later edits to the named style's number picture do not update those saved cells.");
            reportedNamedAudPictureInheritance = true;
        }
        return InternFormat(current with { InheritNamedPicture = true });
    }

    public int ExplicitNamedNumberFont(CellStyleReference style, CellStyleReference? column, int format, CellKind kind, bool arithmeticFormula)
    {
        var binding = bindings.Values[style.Id];
        if (binding.NamedBase is not { } basis) { return format; }
        if (binding.NamedPaint != NamedPaint.None && format == binding.Format && kind == CellKind.Number && !arithmeticFormula)
        {
            var inheritPicture = (binding.NamedPaint & NamedPaint.OwnerPicture) != 0;
            var named = UseNamedFont(basis, format, inheritPicture ? null : binding.EqualBottomIndex);
            if (named != format)
            {
                var inheritFill = (binding.NamedPaint & NamedPaint.OwnerFill) != 0;
                if (inheritFill && !reportedNamedFillInheritance)
                {
                    context.Unsupported("The named cell fill follows the editable style in Excel, but Calc saves it as direct cell paint and later named fill edits do not update the cell.");
                    reportedNamedFillInheritance = true;
                }
                if (inheritPicture && !reportedNamedPaintPictureInheritance)
                {
                    context.Unsupported("The named cell number picture follows the editable style in Excel, but Calc saves it as a direct cell picture and later named picture edits do not update the cell.");
                    reportedNamedPaintPictureInheritance = true;
                }
                if ((binding.NamedPaint & NamedPaint.LocalLeftBorder) != 0 && !reportedNamedLeftBorderBoundary)
                {
                    context.Unsupported("The XLSX keeps the local right edge clear. Calc can display an added named right border after it saves and reopens the edited ODS.");
                    reportedNamedLeftBorderBoundary = true;
                }
                var namedFormat = formats.Values[named];
                if (binding.EqualBottomIndex is { } index)
                {
                    var colorAdded = IndexedColors.UseEqualBottom(index);
                    if (colorAdded && !reportedEqualBottomSwatch)
                    {
                        context.Unsupported("The equal local bottom border uses an otherwise unused legacy workbook color swatch. XLSX changes that swatch to the authored border color.");
                        reportedEqualBottomSwatch = true;
                    }
                    if (!reportedEqualBottomInheritance)
                    {
                        context.Unsupported("The equal local bottom border is editable independently when the XLSX first opens. Calc rewrites the indexed color on an unedited save, after which Excel can merge the local border into the named style.");
                        reportedEqualBottomInheritance = true;
                    }
                    namedFormat = namedFormat with { IndexedBottom = index };
                }
                return InternFormat(namedFormat with
                {
                    InheritNamedFill = inheritFill,
                    InheritNamedBorder = (binding.NamedPaint & NamedPaint.OwnerBorder) != 0,
                    InheritNamedPicture = inheritPicture
                });
            }
        }
        if (binding.NamedNumberFont == NamedNumberFont.ColumnLocalPicture)
        {
            if (kind != CellKind.Number || arithmeticFormula || format != binding.Format || column is not { } col)
            { return format; }
            var columnBinding = bindings.Values[col.Id];
            return columnBinding.NamedBase == basis && OwnsColumnPicture(columnBinding) ? UseNamedFont(basis, format) : format;
        }
        if (binding.NamedNumberFont == NamedNumberFont.None) { return format; }
        var number = formats.Values[format].NumberFormat;
        var declared = binding.Declared.Font;
        if (arithmeticFormula && declared.HasScriptProfiles) { return format; }
        if (binding.NamedNumberFont == NamedNumberFont.LocalBox)
        {
            return kind == CellKind.Number && !arithmeticFormula && format == binding.Format
                && (number is null || IsQualifiedFixedDecimal(number)) ? UseNamedFont(basis, format) : format;
        }
        if (binding.NamedNumberFont == NamedNumberFont.LocalScalarPicture)
        {
            var matches = (kind, number?.Kind) is (CellKind.Percentage, NumberFormatKind.Percentage)
                or (CellKind.Currency, NumberFormatKind.Currency);
            return matches && !arithmeticFormula && number == formats.Values[binding.Format].NumberFormat
                ? UseNamedFont(basis, format) : format;
        }
        if (binding.NamedNumberFont == NamedNumberFont.LocalPicture)
        {
            // The child owns the picture. Only the complete Western font follows the named style.
            if (number != formats.Values[binding.Format].NumberFormat) { return format; }
            return kind switch
            {
                CellKind.Number when IsQualifiedFixedDecimal(number) =>
                    UseNamedNumericFont(basis, format, declared.HasScriptProfiles, "fixed-decimal"),
                CellKind.Date when !declared.HasScriptProfiles && IsQualifiedLocalCivilDate(number) =>
                    UseNamedFont(basis, format),
                _ => format
            };
        }
        if (arithmeticFormula && (number is not null
            || binding.NamedNumberFont is not (NamedNumberFont.Direct or NamedNumberFont.LocalAppearance)))
        { return format; }
        if (kind != CellKind.Number) { return format; }
        if (number is null)
        {
            var generalFont = UseNamedNumericFont(basis, format, declared.HasScriptProfiles, "General");
            if (binding.NamedNumberFont == NamedNumberFont.Partial)
            {
                if (generalFont != format && !reportedPartialNamedNumberFont)
                {
                    context.Unsupported("The editable named cell font snapshots the Western size and posture inherited from the Calc default font.");
                    reportedPartialNamedNumberFont = true;
                }
            }
            return generalFont;
        }
        if (binding.NamedNumberFont is not (NamedNumberFont.Direct or NamedNumberFont.InheritedPicture)
            || declared.HasScriptProfiles) { return format; }
        var owner = formats.Values[namedStyles[basis].Format];
        if (binding.Declared.DataStyle is null || number != owner.NumberFormat || !IsQualifiedFixedDecimal(number))
        { return format; }

        var inherited = UseNamedFont(basis, format);
        if (inherited != format) { ReportNamedNumberPictureInheritance(); }
        return inherited;
    }

    private void ReportNamedNumberPictureInheritance()
    {
        if (reportedNamedNumberPictureInheritance) { return; }
        context.Unsupported("The fixed decimal display and live Western font are preserved, but later edits to the named cell style's number picture do not update this XLSX cell.");
        reportedNamedNumberPictureInheritance = true;
    }

    private int UseNamedNumericFont(int basis, int format, bool hasScriptProfiles, string displayKind)
    {
        var named = UseNamedFont(basis, format);
        if (named != format && hasScriptProfiles && !reportedNamedNumberScriptFonts)
        {
            context.Unsupported($"The {displayKind} number keeps its editable Western font, but the Asian and complex fonts of the named cell style cannot remain independently editable in XLSX.");
            reportedNamedNumberScriptFonts = true;
        }
        return named;
    }

    private bool IsQualifiedFixedDecimal(NumberFormatSpec? number) => FixedDecimalCode(number) is not null;

    private string? FixedDecimalCode(NumberFormatSpec? number)
    {
        if (number is not { Id: >= 164, Kind: NumberFormatKind.Number, TextAffixes: null } fixedDecimal) { return null; }
        const string us = "[$-" + OdsNumberStyleReader.UsEnglishLocale + "]";
        return Numbers.Pictures[fixedDecimal.Id - 164] switch
        {
            { StandardCode: us + "0.00", ExtendedCode: null } => "0.00",
            { StandardCode: us + "#,##0.00", ExtendedCode: null } => "#,##0.00",
            _ => null
        };
    }

    private bool IsQualifiedLocalScalarPicture(NumberFormatSpec? number)
    {
        if (number is not { Id: >= 164, TextAffixes: null } scalar) { return false; }
        const string us = "[$-" + OdsNumberStyleReader.UsEnglishLocale + "]";
        return (scalar.Kind, Numbers.Pictures[scalar.Id - 164]) is
            (NumberFormatKind.Percentage, { StandardCode: us + "0.00%", ExtendedCode: null })
            or (NumberFormatKind.Currency, { StandardCode: us + "\"$\"#,##0.00", ExtendedCode: null });
    }

    private bool IsQualifiedLocalCivilDate(NumberFormatSpec? number)
    {
        if (number is not { Id: >= 164, Kind: NumberFormatKind.Date, TextAffixes: null, UsesMinguoEra: false } date)
        { return false; }
        const string us = "[$-" + OdsNumberStyleReader.UsEnglishLocale + "]";
        return Numbers.Pictures[date.Id - 164] is { StandardCode: us + "yyyy\"-\"mm\"-\"dd", ExtendedCode: null };
    }

    private static bool HasLocalNumberAppearance(StylePatch local, StylePatch allowed, bool combineBorderAndAppearance)
    {
        var hasPaintOrAlignment = local.Fill is not null || local.Horizontal is not null;
        if (local.Top is { Style: "thin", Color: not null } && local.Left == InitialBorder.Left
            && local.Right == InitialBorder.Right && local.Bottom == InitialBorder.Bottom)
        {
            allowed = allowed with { Top = local.Top, Left = local.Left, Right = local.Right, Bottom = local.Bottom };
            if (!hasPaintOrAlignment || !combineBorderAndAppearance) { return local == allowed; }
        }
        return HasLocalFillAndAlignment(local, allowed);
    }

    private static bool HasLocalBoxWithAppearance(StylePatch local)
        => (local.Top == InitialBorder.Top || local.Top is { Style: "thin", Color: not null })
        && local is
        {
            Bottom: { Style: "thin", Color: not null },
            Left: { Style: "thin", Color: not null }, Right: { Style: "thin", Color: not null },
            Fill: not (null or "none"), Horizontal: "center", ValueTypeAlignment: false,
        }
        && HasLocalFillAndAlignment(local, BorderPatch(Empty with { DataStyle = local.DataStyle }, local));

    private static bool HasLocalFillAndAlignment(StylePatch local, StylePatch allowed) =>
        local.Fill != "none" && (local.Fill is not null || local.Horizontal is not null)
        && local is { Horizontal: null, ValueTypeAlignment: null } or { Horizontal: "center", ValueTypeAlignment: false }
        && local == (allowed with { Fill = local.Fill, Horizontal = local.Horizontal, ValueTypeAlignment = local.ValueTypeAlignment });

    private static bool HasPartialNamedNumberFont(StylePatch owner)
    {
        var latin = owner.Font.Latin;
        return latin is { Alias: not null, Bold: not null, Size: null, Italic: null }
            && owner == (Empty with { Font = FontPatch.Empty with { Latin = latin } });
    }

    private static bool CompleteNamedNumberFont(FontPatch font) => CompleteFont(font.Latin)
        && (!font.HasScriptProfiles || CompleteFont(font.Asian) && CompleteFont(font.Complex));

    private static bool CompleteFont(FontProfile font) => (font.Name is not null || font.Alias is not null)
        && font.Size is not null && font.Bold is not null && font.Italic is not null;

    private int UseNamedFont(int basis, int format) => UseNamedFont(basis, format, null);

    private int UseNamedFont(int basis, int format, int? indexedBottom)
    {
        var owner = formats.Values[namedStyles[basis].Format];
        var current = formats.Values[format];
        // A native style inherits its font as a unit, including color and decoration.
        return current.BaseStyle == basis && !owner.InheritNormalFont && current.Font == owner.Font
            && current.ScriptFonts == owner.ScriptFonts
            ? InternFormat(current with { InheritNamedFont = true, IndexedBottom = indexedBottom ?? current.IndexedBottom })
            : format;
    }

    public StyleKey? ConditionalStyle(CellStyleReference? style) => style is { } value ? bindings.Values[value.Id].Conditional : null;

    // Family defaults are the last fallback, after all three source style chains.
    public int CellFormat(CellStyleReference? cell, CellStyleReference? row, CellStyleReference? column)
    {
        cell = Contributor(cell); row = Contributor(row); column = Contributor(column);
        if (row is null && (cell is null || cell == column && OwnsColumnPicture(bindings.Values[cell.Value.Id])))
        { return ColumnFormat(column); }
        if (row is null && column is null) { return OwnFormat(cell); }
        if (cell is null && column is null && row is { } onlyRow) { return UseNamedRowFont(onlyRow, OwnFormat(onlyRow)); }
        var key = (cell, row, column);
        if (cascades.TryGetValue(key, out var existing)) { return existing; }
        Retain(0);
        var patch = Default(StyleFamily.Cell);
        var namedCell = NamedBase(cell) is not null;
        var namedCalcRow = calcProducer && NamedBase(row) is not null;
        // A named Calc row owns its Western font over the column. An explicit named cell can take that ownership.
        if (column is { } fromColumn)
        {
            var columnPatch = bindings.Values[fromColumn.Id].Declared;
            if (namedCalcRow || (calcProducer && row is null && namedCell))
            { columnPatch = WithoutWesternCellFont(columnPatch, namedCalcRow); }
            patch = patch.Overlay(columnPatch);
        }
        if (row is { } fromRow)
        {
            var rowPatch = bindings.Values[fromRow.Id].Declared;
            patch = patch.Overlay(namedCalcRow && namedCell ? WithoutWesternCellFont(rowPatch, true) : rowPatch);
        }
        if (cell is { } explicitCell) { patch = patch.Overlay(bindings.Values[explicitCell.Id].Declared); }
        // Calc's explicit named cell style supplies its own weight and posture over a column default.
        var latin = patch.Font.Latin;
        if (calcProducer && row is null && cell is { } own && namedCell
            && (latin.Bold == true || latin.Italic == true))
        {
            var owner = CellFonts(OwnFormat(own)).Latin;
            if ((latin.Bold == true && !owner.Bold) || (latin.Italic == true && !owner.Italic))
            {
                latin = latin with
                {
                    Bold = latin.Bold == true ? owner.Bold : latin.Bold,
                    Italic = latin.Italic == true ? owner.Italic : latin.Italic,
                };
                patch = patch with { Font = patch.Font with { Latin = latin } };
            }
        }
        var basis = NamedBase(cell) ?? NamedBase(row) ?? NamedBase(column) ?? 0;
        var result = InternFormat(patch, basis, false);
        if (cell is null && row is { } fromNamedRow) { result = UseNamedRowFont(fromNamedRow, result); }
        cascades.Add(key, result); return result;

        static StylePatch WithoutWesternCellFont(StylePatch style, bool clearEmphasis)
        {
            var western = style.Font.Latin;
            var hasFace = western.Name is not null || western.Alias is not null;
            if (!hasFace && western.Size is null && (!clearEmphasis || (western.Bold is null && western.Italic is null)))
            { return style; }
            var masked = western with
            {
                Name = null, Alias = null, StylesDocument = false, Family = hasFace ? null : western.Family, Size = null,
                Bold = clearEmphasis ? null : western.Bold, Italic = clearEmphasis ? null : western.Italic,
            };
            return style with { Font = style.Font with { Latin = masked } };
        }
        int? NamedBase(CellStyleReference? reference) => reference is { } value ? bindings.Values[value.Id].NamedBase : null;
        CellStyleReference? Contributor(CellStyleReference? reference)
        {
            if (reference is not { } value) { return null; }
            var binding = bindings.Values[value.Id];
            return binding.NamedBase is null && binding.Declared == Empty ? null : value;
        }
    }

    public int AlignmentStyle(int style, CellKind kind, bool formula)
    {
        var format = formats.Values[style];
        if (!format.ValueTypeAlignment || kind == CellKind.Blank && !formula) { return style; }
        var key = (style, formula ? CellKind.Blank : kind, formula);
        if (alignmentIds.TryGetValue(key, out var id)) { return id; }
        if (formula)
        {
            context.Unsupported("Value-type alignment of a recalculated formula has no qualified native mapping; native general alignment is retained.");
            id = style;
        }
        else
        {
            // ODF strings align left; every other value type, including booleans/errors,
            // aligns right. Native general alignment does not have the same rule.
            id = InternFormat(format with { Alignment = format.Alignment with { Horizontal = kind == CellKind.String ? "left" : "right" } });
        }
        Retain(0); alignmentIds.Add(key, id);
        return id;
    }

    public int ValueStyle(int style, CellKind kind, string? currency, string value, bool date1904)
    {
        const int FirstMinguoSerial = 4384; // 1912-01-01 in the XLSX 1900 date system.
        var format = formats.Values[style];
        if (format.NumberFormat is null && kind is CellKind.Blank or CellKind.String or CellKind.Number or CellKind.Boolean or CellKind.Error) { return style; }
        var numeric = kind is CellKind.Number or CellKind.Percentage or CellKind.Currency or CellKind.Time;
        var serial = 0.0;
        var needsRange = format.NumberFormat?.Kind is NumberFormatKind.Date or NumberFormatKind.Time or NumberFormatKind.ElapsedTime
            || kind is CellKind.Date or CellKind.DateTime && format.NumberFormat?.Kind is NumberFormatKind.Number or NumberFormatKind.Percentage or NumberFormatKind.Currency;
        var parsed = needsRange && (numeric || kind is CellKind.Date or CellKind.DateTime)
            && double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out serial);
        var dateOffset = date1904 ? OdsTemporalValues.Date1904Offset : 0;
        var firstDate = date1904 ? 1 : 61;
        if (numeric && format.NumberFormat?.Kind == NumberFormatKind.Date && parsed && (serial < firstDate || serial >= 2958466 - dateOffset))
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, date1904
                ? "An ODF numeric date outside 1904-01-02 through 9999 cannot retain both its scalar and calendar display in XLSX."
                : "An ODF numeric date outside 1900-03-01 through 9999 cannot retain both its scalar and calendar display in XLSX.");
        }
        if (parsed && format.NumberFormat is { UsesMinguoEra: true } && serial + dateOffset < FirstMinguoSerial)
        {
            context.Unsupported("Minguo year or era fields before 1912-01-01 display differently across editors. The serial and native format are retained in lossy mode.");
        }
        if (parsed && format.NumberFormat?.Kind is NumberFormatKind.Time or NumberFormatKind.ElapsedTime && (serial < 0 || serial >= 2958466))
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A formatted time exceeds the supported XLSX 1900-system range.");
        }
        if (!date1904 && kind is CellKind.Date or CellKind.DateTime && serial < 61 && format.NumberFormat?.Kind is NumberFormatKind.Number or NumberFormatKind.Percentage or NumberFormatKind.Currency or NumberFormatKind.ElapsedTime)
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "An early calendar date with a numeric/elapsed format cannot retain its ODF display in the XLSX 1900 system.");
        }
        if (format.NumberFormat is not null || kind is CellKind.Blank or CellKind.String or CellKind.Number or CellKind.Boolean or CellKind.Error) { return style; }
        if (valueIds.TryGetValue((style, kind, currency), out var id)) { return id; }
        var code = kind switch
        {
            CellKind.Date => "yyyy-mm-dd", CellKind.DateTime => "yyyy-mm-dd\"T\"hh:mm:ss.000",
            CellKind.Time => "[h]:mm:ss.000", CellKind.Percentage => "0.00%", _ => "0.00 \"" + currency + "\""
        };
        var family = kind switch
        {
            CellKind.Date or CellKind.DateTime => NumberFormatKind.Date, CellKind.Time => NumberFormatKind.ElapsedTime,
            CellKind.Percentage => NumberFormatKind.Percentage, _ => NumberFormatKind.Currency
        };
        id = InternFormat(format with { NumberFormat = Numbers.Intern(new(code, null), family, false) });
        Retain(0);
        valueIds.Add((style, kind, currency), id);
        return id;
    }

    public int MultilineStyle(int style)
    {
        var format = formats.Values[style];
        if (format.Alignment.Wrap) { return style; }
        if (multilineIds.TryGetValue(style, out var id)) { return id; }
        if (format.ExplicitNoWrap)
        {
            context.Unsupported("Multiline cells with an explicit no-wrap style require wrapping in XLSX; their hard line breaks are preserved.");
        }
        id = InternFormat(format with { Alignment = format.Alignment with { Wrap = true }, ExplicitNoWrap = false });
        Retain(0);
        multilineIds.Add(style, id);
        return id;
    }

    public int ScalarFontStyle(int style, CellKind kind, bool formula)
    {
        var set = CellFonts(style);
        if (!set.HasVariants || !formula && kind is CellKind.Blank or CellKind.Boolean or CellKind.Error) { return style; }
        if (scalarFontIds.TryGetValue((style, kind, formula), out var known)) { return known; }
        var id = style;
        if (formula)
        {
            // A saved type/value is not a proof of the formula's recalculated result.
            context.Unsupported("Script-specific fonts on formula results have no native selector after recalculation; Latin formatting is retained.");
        }
        else if (formats.Values[style].NumberFormat is { Id: >= 164 } picture)
        {
            var literal = new StringBuilder(); var quoted = false; var code = Numbers.Pictures[picture.Id - 164].StandardCode;
            for (var index = 0; index < code.Length; index++)
            {
                if (code[index] == '\\' && index + 1 < code.Length) { literal.Append(code[++index]); }
                else if (code[index] == '"') { quoted = !quoted; }
                else if (!quoted && code.AsSpan(index).StartsWith("[$", StringComparison.Ordinal))
                {
                    var currency = code.AsSpan(index + 2);
                    var end = currency.IndexOf(']');
                    if (end < 0) { continue; }
                    var separator = currency[..end].IndexOf('-');
                    if (separator > 0) { literal.Append(currency[..separator]); }
                    index += end + 2;
                }
                else if (quoted || picture.Kind == NumberFormatKind.Literal && code[index] != ';') { literal.Append(code[index]); }
            }
            var text = literal.ToString(); var previous = TextScript.Latin; var start = 0;
            // Nonliteral pictures also display native numeric/text fields. Only a
            // fixed literal picture can choose a different single font for the cell.
            FontSpec? selected = picture.Kind == NumberFormatKind.Literal && kind != CellKind.String ? null : set.Latin;
            const string thaiNumeralPrefix = "[$-" + OdsNumberStyleReader.ThaiNumeralLocale + "]";
            const string thaiWholeNumber = thaiNumeralPrefix + "0";
            const string thaiGroupedWholeNumber = thaiNumeralPrefix + "#,##0";
            var complex = set.Select(TextScript.Complex);
            var western = set.Latin;
            var mixed = kind == CellKind.Number && picture.Kind == NumberFormatKind.Number && code is thaiWholeNumber or thaiGroupedWholeNumber
                && (complex.Name, complex.Size, complex.Bold, complex.Italic) != (western.Name, western.Size, western.Bold, western.Italic);
            while (start < text.Length)
            {
                var segment = OdfTextScript.Next(text.AsSpan(start), previous, context); var font = set.Select(segment.Script);
                if (selected is null) { selected = font; }
                else { mixed |= selected != font; }
                previous = segment.Script; start += segment.Length;
            }
            if (mixed)
            { context.Unsupported("Different script fonts within a native number/text picture require one cell font; Latin formatting is retained."); }
            else if (selected is not null && selected != set.Latin)
            { id = InternFormat(formats.Values[style] with { Font = fonts.Intern(selected) }); }
        }
        Retain(0); scalarFontIds.Add((style, kind, formula), id); return id;
    }

    public FontPatch TextPatch(string name) => TextPatch(name, false);

    public FontPatch TextPatch(string name, bool shapeText)
    {
        var (key, definition) = Find(StyleFamily.Text, name);
        var patch = definition.Resolved ?? throw new InvalidOperationException("Resolve styles before use.");
        // Calc writes a local single solid underline with its color selector but omits the type.
        // Keep this source convention scoped to a directly authored automatic shape span.
        if (shapeText && key.Scope == StyleScope.ContentAutomatic && definition.Parent is null
            && definition.Patch.Font is { UnderlineStyle: "solid", UnderlineType: null, UnderlineColor: not null })
        { return patch.Font with { UnderlineType = "single", ImplicitShapeUnderlineType = false }; }
        return patch.Font;
    }

    public FontSet RunFonts(int style, FontPatch patch)
    {
        var original = CellFonts(style);
        if (textIds.TryGetValue((original, patch), out var known)) { return known; }
        var result = Font(original, patch);
        _ = fonts.Intern(result.Latin);
        Retain(0);
        textIds.Add((original, patch), result);
        return result;
    }

    public StylePatch HeaderStyle(StyleFamily family, string? name, bool document)
    {
        headerFamilies.Add(family);
        if (name is null) { return Default(family); }
        var key = new StyleKey(family, document ? StyleScope.StylesAutomatic : StyleScope.ContentAutomatic, name);
        if (!definitions.TryGetValue(key, out var definition))
        {
            key = key with { Scope = StyleScope.Named };
            if (!definitions.TryGetValue(key, out definition)) { context.Invalid("A header/footer style is missing from its declaring scope."); }
        }
        // Conforming ODF defines these style containers before master-page content.
        Resolve(key, definition);
        return definition.Resolved ?? throw new InvalidOperationException("Resolve header/footer styles before use.");
    }
    public FontSet HeaderFonts(FontSet original, FontPatch patch) => Font(original, patch);
    public FontSet ShapeFonts(FontSet original, FontPatch patch) => Font(original, patch, true);

    private int InternFormat(StylePatch patch, int basis, bool inheritNormalFont)
    {
        var resolved = Font(FontSet.Initial, patch.Font);
        var font = fonts.Intern(resolved.Latin);
        var fill = fills.Intern(patch.Fill ?? "none");
        var initial = InitialBorder;
        var diagonal = Diagonal(patch.DiagonalUp ?? initial.Diagonal, patch.DiagonalDown ?? initial.Diagonal);
        var border = borders.Intern(new(patch.Left ?? initial.Left, patch.Right ?? initial.Right,
            patch.Top ?? initial.Top, patch.Bottom ?? initial.Bottom,
            diagonal.Paint, diagonal.Up, diagonal.Down));
        var horizontal = patch.ValueTypeAlignment == true ? "general" : patch.Horizontal ?? (patch.ValueTypeAlignment == false ? "left" : "general");
        var alignment = new AlignmentSpec(horizontal, patch.Vertical ?? "bottom",
            patch.Wrap ?? false, patch.Shrink ?? false, patch.Rotation ?? 0, patch.Indent ?? 0);
        return InternFormat(new(font, fill, border, alignment, patch.Protection ?? CellProtection.Default, basis, patch.Wrap == false,
            patch.DataStyle is { } reference ? Numbers.Resolve(reference, differential: false) : null)
        { ScriptFonts = resolved.HasProfiles ? resolved : null, ValueTypeAlignment = patch.ValueTypeAlignment == true,
            InheritNormalFont = inheritNormalFont });
    }

    private int InternFormat(CellFormat format)
    {
        if (nativeFormats is null && (format.ScriptFonts is not null || format.ValueTypeAlignment))
        {
            // Previously emitted IDs stay unchanged when source-only metadata first appears.
            // Rendering identities can differ while sharing one native cell format.
            nativeFormats = new(this);
            foreach (var previous in formats.Values)
            { context.CancellationToken.ThrowIfCancellationRequested(); nativeFormatIds.Add(nativeFormats.Intern(previous)); }
        }
        var table = nativeFormats ?? formats;
        var native = format.ScriptFonts is null && !format.ValueTypeAlignment ? format : format with { ScriptFonts = null, ValueTypeAlignment = false };
        if (table.Values.Count >= 65490 && !table.Contains(native))
        {
            context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The workbook exceeds the supported XLSX cell-format count.");
        }
        if (nativeFormats is null) { return formats.Intern(format); }
        var target = nativeFormats.Intern(native); var source = formats.Intern(format);
        if (source == nativeFormatIds.Count) { nativeFormatIds.Add(target); }
        return source;
    }

    private FontSet Font(FontSet original, FontPatch patch) => Font(original, patch, false);

    private FontSet Font(FontSet original, FontPatch patch, bool shapeText)
    {
        var face = Face(original.Latin.Name, original.Latin.Family, patch.Latin);
        var underlineType = patch.UnderlineType ?? original.Latin.UnderlineType;
        if (shapeText && underlineType == "double" && patch.SingleShapeUnderline) { underlineType = "single"; }
        var latin = new FontSpec(face.Name ?? original.Latin.Name, patch.Latin.Size ?? original.Latin.Size,
            patch.Latin.Bold ?? original.Latin.Bold, patch.Latin.Italic ?? original.Latin.Italic,
            patch.UnderlineStyle ?? original.Latin.UnderlineStyle, underlineType,
            patch.Strike ?? original.Latin.Strike, patch.Color ?? original.Latin.Color)
        {
            Family = face.Family, AutomaticColor = patch.AutomaticColor ?? original.Latin.AutomaticColor,
            PrintPosition = patch.PrintPosition ?? original.Latin.PrintPosition,
            Kerning = patch.Kerning ?? original.Latin.Kerning,
            LetterSpacing = shapeText ? patch.LetterSpacing ?? original.Latin.LetterSpacing : null,
            UnderlineColor = patch.UnderlineColor ?? original.Latin.UnderlineColor,
            BoldShapeUnderline = shapeText && patch.ShapeUnderlineWeight(original.Latin.BoldShapeUnderline) == true,
            ImplicitShapeUnderlineType = shapeText && underlineType == "double"
                && patch.UsesImplicitShapeUnderlineType(original.Latin.ImplicitShapeUnderlineType)
        };
        return new(latin, Profile(original.Asian, patch.Asian), Profile(original.Complex, patch.Complex))
        { Languages = original.Languages?.Overlay(patch.Languages) ?? patch.Languages };

        FontProfile Profile(FontProfile basis, FontProfile value)
        {
            var face = Face(basis.Name, basis.Family, value);
            return new() { Name = face.Name, Family = face.Family, Size = value.Size ?? basis.Size,
                Bold = value.Bold ?? basis.Bold, Italic = value.Italic ?? basis.Italic };
        }
    }

    private (string? Name, FontFamilyKind? Family) Face(string? originalName, FontFamilyKind? originalFamily, FontProfile patch)
    {
        var name = patch.Name;
        var family = name is null ? originalFamily : patch.Family;
        if (patch.Alias is { } alias)
        {
            if (!TryFontFace(patch.StylesDocument, alias, out var face))
            { context.Invalid("A style refers to a missing font-face declaration."); }
            if (face.Name is null) { ReportUnboundFontFace(); }
            else { name = face.Name; family = face.Hints.Family ?? patch.Family; }
        }
        // An explicit new face without a hint clears a prior face's classification, including in rich runs.
        if (name is not null && family is null && originalFamily is not null) { family = FontFamilyKind.None; }
        return (name ?? originalName, family);
    }

    public bool TryFontFace(bool document, string alias, out (string? Name, FontHints Hints) face)
        => fontNames.TryGetValue((document, alias), out face) || !document && fontNames.TryGetValue((true, alias), out face);

    private (StyleKey Key, Definition Definition) Find(StyleFamily family, string name)
    {
        var key = new StyleKey(family, StyleScope.ContentAutomatic, name);
        if (definitions.TryGetValue(key, out var definition)) { return (key, definition); }
        key = key with { Scope = StyleScope.Named };
        if (!definitions.TryGetValue(key, out definition)) { context.Invalid("A referenced style is missing from its family and scope."); }
        return (key, definition);
    }

    private void Resolve(StyleKey key, Definition definition)
    {
        if (definition.Resolved is not null) { return; }
        var path = new List<Definition>();
        var next = definition;
        while (next.Resolved is null)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (next.Visiting) { context.Invalid("Style inheritance contains a cycle."); }
            next.Visiting = true;
            path.Add(next);
            if (next.Parent is not { } parent) { break; }
            if (!definitions.TryGetValue(new(key.Family, StyleScope.Named, parent), out var ancestor))
            {
                context.Invalid("A parent style is missing from its family's named styles.");
            }
            next = ancestor;
        }
        var inherited = next.Resolved ?? Default(key.Family);
        var declared = next.Declared ?? Empty;
        var westernBoldOwner = next.WesternBoldOwner;
        for (var index = path.Count - 1; index >= 0; index--)
        {
            if (key.Family == StyleFamily.Cell)
            {
                // A local explicit weight masks the ancestor, even when both currently match.
                if (path[index].Patch.Font.Latin.Bold is not null) { westernBoldOwner = path[index]; }
                path[index].WesternBoldOwner = westernBoldOwner;
            }
            var shared = ReferenceEquals(inherited, declared);
            inherited = inherited.Overlay(path[index].Patch);
            path[index].Resolved = inherited;
            declared = shared ? inherited : declared.Overlay(path[index].Patch);
            path[index].Declared = declared;
            path[index].Visiting = false;
        }
    }

    private static StylePatch Empty { get; } = new();
    private StylePatch Default(StyleFamily family) => defaults.GetValueOrDefault(family) ?? Empty;
    public StylePatch ConditionalPatch(string name)
    {
        if (!definitions.TryGetValue(new(StyleFamily.Cell, StyleScope.Named, name), out var definition))
        { context.Invalid("A conditional style target must be a defined common table-cell style."); }
        return definition.Declared ?? throw new InvalidOperationException("Resolve styles before conditional mappings.");
    }

    public DifferentialFormat ConditionalFormat(int basis, StylePatch patch)
    {
        var original = formats.Values[basis]; var alignment = original.Alignment; var border = borders.Values[original.Border];
        var sourceFonts = CellFonts(basis); var targetFonts = Font(sourceFonts, patch.Font);
        var sourceFont = sourceFonts.Latin; var targetFont = targetFonts.Latin;
        var font = patch.Font;
        var asian = sourceFonts.Select(TextScript.Asian); var targetAsian = targetFonts.Select(TextScript.Asian);
        var complex = sourceFonts.Select(TextScript.Complex); var targetComplex = targetFonts.Select(TextScript.Complex);
        if (FaceChanged(sourceFont, targetFont) || FaceChanged(asian, targetAsian) || FaceChanged(complex, targetComplex))
        { context.Unsupported("Conditional font face or size changes have no qualified Excel mapping and are omitted."); }
        if (targetAsian.Bold != (font.Latin.Bold ?? asian.Bold) || targetComplex.Bold != (font.Latin.Bold ?? complex.Bold)
            || targetAsian.Italic != (font.Latin.Italic ?? asian.Italic) || targetComplex.Italic != (font.Latin.Italic ?? complex.Italic))
        { context.Unsupported("Different conditional script font effects cannot be represented by one native font override; Latin effects are retained."); }
        var valueTypeAlignment = patch.ValueTypeAlignment ?? original.ValueTypeAlignment;
        var horizontal = valueTypeAlignment ? "general" : patch.Horizontal ?? (patch.ValueTypeAlignment == false ? "left" : alignment.Horizontal);
        if (horizontal != alignment.Horizontal
            || valueTypeAlignment != original.ValueTypeAlignment
            || patch.Vertical is { } vertical && vertical != alignment.Vertical
            || patch.Wrap is { } wrap && wrap != alignment.Wrap
            || patch.Shrink is { } shrink && shrink != alignment.Shrink
            || patch.Rotation is { } rotation && rotation != alignment.Rotation
            || patch.Indent is { } indent && indent != alignment.Indent)
        { context.Unsupported("Conditional alignment changes have no qualified Excel mapping and are omitted."); }
        font = font with { Latin = font.Latin with { Name = null, Alias = null, Size = null, StylesDocument = false }, Asian = FontProfile.Empty, Complex = FontProfile.Empty };
        if (font.Color is not null || font.AutomaticColor is not null)
        { font = font with { Color = targetFont.Color, AutomaticColor = targetFont.AutomaticColor }; }
        if (font.UnderlineStyle is not null || font.UnderlineType is not null)
        { font = font with { UnderlineStyle = targetFont.Underline == "none" ? "none" : "solid", UnderlineType = targetFont.Underline }; }
        NumberFormatSpec? number = patch.DataStyle is { } reference ? Numbers.Resolve(reference, differential: true) : null;
        if (number is { Kind: NumberFormatKind.Date or NumberFormatKind.Time or NumberFormatKind.ElapsedTime })
        {
            if (number != original.NumberFormat)
            { context.Unsupported("Conditional date, time or elapsed-time number-format changes have no qualified scalar-domain mapping and are omitted."); }
            // An unchanged temporal picture stays in the fixed format, where scalar-domain
            // checks still run. A DXF must not bypass those checks or rewrite source values.
            number = null;
        }
        // Explicit protection remains an override even if a later edit changes the base format.
        var diagonal = patch.DiagonalUp is not null || patch.DiagonalDown is not null
            ? Diagonal(patch.DiagonalUp ?? (border.DiagonalUp ? border.Diagonal : InitialBorder.Diagonal),
                patch.DiagonalDown ?? (border.DiagonalDown ? border.Diagonal : InitialBorder.Diagonal)) : null;
        return new(font, patch.Fill, Side(patch.Left, border.Left), Side(patch.Right, border.Right),
            Side(patch.Top, border.Top), Side(patch.Bottom, border.Bottom), number, patch.Protection, diagonal);

        static bool FaceChanged(FontSpec first, FontSpec second) => first.Name != second.Name || first.Size != second.Size || first.Family != second.Family;

        BorderSide? Side(BorderSide? target, BorderSide? original)
        {
            if (target?.Style is not ("medium" or "thick" or "double" or "mediumDashed" or "mediumDashDot" or "mediumDashDotDot")) { return target; }
            if (target != original) { context.Unsupported("A conditional thick or double border has no qualified Excel mapping and is omitted."); }
            return null;
        }
    }
    private DiagonalBorderSpec Diagonal(BorderSide up, BorderSide down)
    {
        if (up.Style != "none" && down.Style != "none" && up != down)
        {
            context.Unsupported("Different diagonal border styles or colors have no single XLSX border mapping; the top-left-to-bottom-right diagonal is retained and the other diagonal is omitted.");
            up = InitialBorder.Diagonal;
        }
        return new(down.Style != "none" ? down : up, up.Style != "none", down.Style != "none");
    }
    private void EnsureMutable() { if (frozen) { context.Invalid("Style definitions must precede the spreadsheet body."); } }
    private static int PatchCharacters(StylePatch patch) => checked(patch.Font.Characters + (patch.GradientName?.Length ?? 0) + (patch.DataStyle?.Name.Length ?? 0)
        + (patch.MasterPage?.Length ?? 0) + (patch.TabColor?.Length ?? 0) + (patch.NoteOutlineDash?.Length ?? 0));
    public void Dispose() { NoteMarkers.Dispose(); Decorations.Dispose(); ShapeUnderlines.Dispose(); TabIntervals.Dispose(); Conditions.Dispose(); Printing.Dispose(); Numbers.Dispose(); reservation.Dispose(); }

    private sealed class Definition(string? parent, string? displayName, StylePatch patch, RasterWatermark? watermark)
    {
        public string? Parent { get; } = parent;
        public string? DisplayName { get; } = displayName;
        public int? NamedId { get; set; }
        public Definition? WesternBoldOwner { get; set; }
        public StylePatch Patch { get; } = patch;
        public RasterWatermark? Watermark { get; } = watermark;
        public StylePatch? Resolved { get; set; }
        public StylePatch? Declared { get; set; }
        public bool Visiting { get; set; }
        public bool HasAmbiguousPaintChild { get; set; }
        public bool HasIndependentPaintChild { get; set; }
        public bool HasEqualBottomChild { get; set; }
        public int? EqualBottomIndex { get; set; }
    }

    private enum NamedNumberFont { None, Direct, Partial, LocalAppearance, LocalPicture, LocalScalarPicture, LocalBox, InheritedPicture, ColumnLocalPicture }

    [Flags]
    private enum NamedPaint { None = 0, Qualified = 1, OwnerFill = 2, OwnerPicture = 4, OwnerBorder = 8, LocalLeftBorder = 16 }

    private sealed record CellBinding(StylePatch Declared, int Format, int? NamedBase, StyleKey? Conditional,
        NamedNumberFont NamedNumberFont, NamedPaint NamedPaint, int? EqualBottomIndex, bool OwnsNamedAustralianDollarPicture);

    private sealed class StyleTable<T>(SpreadsheetStyles owner) where T : notnull
    {
        private readonly List<T> values = [];
        private readonly Dictionary<T, int> ids = [];
        public IReadOnlyList<T> Values => values;
        public bool Contains(T value) => ids.ContainsKey(value);
        public int Intern(T value)
        {
            if (ids.TryGetValue(value, out var id)) { return id; }
            owner.Retain(0);
            if (values.Count == values.Capacity)
            {
                var capacity = values.Capacity == 0 ? 4 : checked(values.Capacity * 2);
                values.Capacity = capacity;
                ids.EnsureCapacity(capacity);
            }
            id = values.Count;
            values.Add(value);
            ids.Add(value, id);
            return id;
        }
    }
}
