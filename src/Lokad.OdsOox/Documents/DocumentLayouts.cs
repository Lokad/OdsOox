using System.Xml;

namespace Lokad.OdsOox;

internal sealed class DocumentLayouts(DocumentPageStyles pages, TextStyles styles, DocumentTableStyles tables, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<XmlSourcePosition, (NativeSection Section, bool Table)> ends = [];
    private readonly HashSet<XmlSourcePosition> columnBreaks = [];
    private readonly HashSet<XmlSourcePosition> pageBreaks = [];
    private readonly List<NativeSection> explicitPages = [];
    public bool ColumnBreakAt(XmlSourcePosition position) => columnBreaks.Contains(position);
    public bool PageBreakAt(XmlSourcePosition position) => pageBreaks.Contains(position);
    public NativeSection? Final { get; private set; }
    public IReadOnlyList<NativeSection> ExplicitPages => explicitPages;
    public bool PlainParagraphPageFlow { get; private set; }
    public bool SingleSection => ends.Count == 0 && explicitPages.Count <= 1;
    public bool MultipleColumns { get; private set; }
    public bool HasLocalColumns { get; private set; }
    public bool HasMultiColumnPages { get; private set; }
    public bool HasProtectedSections { get; private set; }
    public bool HasSnappedLineSpacing { get; private set; }
    public NativeSection? EndAt(XmlSourcePosition position, bool table)
        => ends.TryGetValue(position, out var end) && end.Table == table ? end.Section : null;

    public async Task PlanAsync(XmlPart xml, bool hasPageSequence, bool? singleColumnBreakAsPageBreak, DocumentConnectorPlacements? connectors)
    {
        using var scratch = context.Reserve(budget, 65536);
        var frames = new List<(int Depth, Kind Kind, DocumentColumns? Columns, XmlSourcePosition? Protection, bool RequiresRange, XmlSourcePosition Before)>();
        var activeMaster = pages.InitialMaster;
        var page = activeMaster is null ? pages.DefaultPage : pages.Master(activeMaster);
        var current = new NativeSection(page, page.Columns, "nextPage", null) { FirstPage = activeMaster is not null };
        var previous = default(XmlSourcePosition);
        var previousTable = false;
        var hasBlock = false;
        var bodyContent = false;
        var plainParagraphPageFlow = !hasPageSequence;
        var nestedChainCount = 0;
        var nestedInCurrentRoot = false;
        var hasThreeLevelChain = false;
        var nestedOwnersConsistent = true;
        var laterNestedChainsActive = true;
        var firstOwnerHasLaterNestedBreak = false;
        var nestedChain = default((TextStyleDefinition? Owner, bool Active, bool Dormant));
        var firstNestedChain = nestedChain;
        var transparentSections = true;
        var enabled = pages.HasPageSettings;
        string? pending = null;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var r = xml.Reader;
            if (frames.Count == 0)
            {
                if (xml.Is(OdfPackage.Office, "text") && r.Depth == 2) { Push(Kind.Block, null, null, false); }
                else if (r.NodeType == XmlNodeType.Element && r.Depth == 1 && !xml.Is(OdfPackage.Office, "body")) { await xml.SkipElementAsync().ConfigureAwait(false); }
                continue;
            }
            var parent = frames[^1];
            if (r.NodeType == XmlNodeType.EndElement && r.Depth == parent.Depth)
            {
                if (parent.RequiresRange && previous == parent.Before) { EmptyProtection(); }
                frames.RemoveAt(frames.Count - 1); if (frames.Count == 0) { break; } continue;
            }
            if (r.NodeType != XmlNodeType.Element) { continue; }
            if (hasPageSequence && parent.Depth == 2)
            {
                if (xml.Is(OdfPackage.Text, "page-sequence"))
                {
                    if (bodyContent) { context.Invalid("An explicit page sequence must precede standalone drawings and cannot be mixed with flowing body blocks."); }
                    await ReadPageSequenceAsync(xml).ConfigureAwait(false);
                    Final = explicitPages[^1];
                    return;
                }
                bodyContent |= DocumentLinks.Child(DocumentLinks.Grammar.Block, r.NamespaceURI, r.LocalName) != DocumentLinks.Grammar.Omitted
                    || r.NamespaceURI == OdtGraphicStyleReader.Draw;
            }
            if (parent.Kind is Kind.Block or Kind.Item && (xml.Is(OdfPackage.Text, "p") || xml.Is(OdfPackage.Text, "h")))
            {
                var definition = styles.Find(true, r.GetAttribute("style-name", OdfPackage.Text));
                var format = styles.ParagraphFormat(definition, WordStyleFormat.Empty);
                if (definition?.NamedPageBreakOwner is { } breakOwner)
                {
                    // A first-block break can stay dormant while a later use of its own owner establishes the graph.
                    if (parent.Depth != 2 && parent.Before == previous)
                    { plainParagraphPageFlow &= format.Paragraph.BreakBefore == "page"; }
                    if (plainParagraphPageFlow && parent.Depth == 4 && nestedInCurrentRoot)
                    {
                        nestedChain.Owner ??= breakOwner;
                        nestedOwnersConsistent &= ReferenceEquals(nestedChain.Owner, breakOwner);
                        // The document's first block has no planned break until content precedes it.
                        nestedChain.Dormant |= nestedChainCount == 1 && !hasBlock && format.Paragraph.BreakBefore == "page";
                    }
                }
                Block(format, false, parent.Columns, parent.Protection, definition);
                if (parent.Depth == 2 && connectors?.NeedsParagraph(xml.Position) == true)
                { await connectors.PlanParagraphAsync(xml, page, current.Columns, format.Paragraph).ConfigureAwait(false); }
                else { await xml.SkipElementAsync().ConfigureAwait(false); }
            }
            else if (parent.Kind is Kind.Block or Kind.Item && xml.Is(OdfPackage.Table, "table"))
            {
                var format = tables.Find(DocumentTableFamily.Table, r.GetAttribute("style-name", OdfPackage.Table));
                Block(format.Text, true, parent.Columns, parent.Protection, null);
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (parent.Kind == Kind.Block && r.NamespaceURI == OdfPackage.Text && r.LocalName is "section" or "table-of-content" or "index-title")
            {
                plainParagraphPageFlow &= xml.Is(OdfPackage.Text, "section") && r.GetAttribute("display", OdfPackage.Text) is null or "true";
                if (parent.Depth == 2) { nestedInCurrentRoot = false; }
                else if (plainParagraphPageFlow)
                {
                    if (parent.Depth == 3 && !nestedInCurrentRoot && !hasThreeLevelChain)
                    {
                        FinishNestedChain();
                        // The final check only distinguishes zero, one, two, and multiple chains.
                        if (nestedChainCount < 3) { nestedChainCount++; }
                        nestedChain = default;
                        nestedInCurrentRoot = true;
                    }
                    else if (parent.Depth == 4 && nestedInCurrentRoot && nestedChainCount == 1 && !hasThreeLevelChain)
                    { hasThreeLevelChain = true; }
                    else { plainParagraphPageFlow = false; }
                }
                var protect = ReadProtection(r, context);
                var columns = pages.Section(r.GetAttribute("style-name", OdfPackage.Text));
                transparentSections &= !protect && columns.Same(DocumentColumns.Single);
                XmlSourcePosition? protection = protect ? xml.Position : null;
                Push(Kind.Block, columns, protection, protect || parent.Protection is not null);
            }
            else if (parent.Kind == Kind.Block && xml.Is(OdfPackage.Text, "index-body"))
            { plainParagraphPageFlow = false; Push(Kind.Block, parent.Columns, parent.Protection, false); }
            else if (parent.Kind is Kind.Block or Kind.Item && xml.Is(OdfPackage.Text, "list")) { Push(Kind.List, parent.Columns, parent.Protection, false); }
            else if (parent.Kind == Kind.List && r.NamespaceURI == OdfPackage.Text && r.LocalName is "list-item" or "list-header") { Push(Kind.Item, parent.Columns, parent.Protection, false); }
            else { await xml.SkipElementAsync().ConfigureAwait(false); }
        }
        // Restore terminal columns without inventing an editable region after a locked end.
        if (hasBlock && !current.Columns.Same(page.Columns))
        { End(); current = new(page, page.Columns, "continuous", null) { ProtectionRegion = current.ProtectionRegion }; enabled = true; }
        Final = enabled ? current : null;
        FinishNestedChain();
        var qualifiedNestedChains = nestedChainCount switch
        {
            <= 1 => true,
            2 => nestedOwnersConsistent && (!ReferenceEquals(firstNestedChain.Owner, nestedChain.Owner)
                || nestedChain.Active && (firstNestedChain.Active || firstNestedChain.Dormant)),
            _ => nestedOwnersConsistent && laterNestedChainsActive
                && (firstNestedChain.Active || firstNestedChain.Dormant && firstOwnerHasLaterNestedBreak)
        };
        PlainParagraphPageFlow = plainParagraphPageFlow && (nestedChainCount == 0 || transparentSections)
            && qualifiedNestedChains && SingleSection && !MultipleColumns && !HasProtectedSections
            && Final is { NumberStart: null, Page.LinePitch: null };
        if (!hasBlock) { pages.SelectPage(page, activeMaster); }

        void FinishNestedChain()
        {
            if (nestedChainCount == 0) { return; }
            nestedOwnersConsistent &= nestedChain.Owner is not null;
            if (nestedChainCount == 1) { firstNestedChain = nestedChain; }
            else
            {
                laterNestedChainsActive &= nestedChain.Active;
                firstOwnerHasLaterNestedBreak |= nestedChain.Active
                    && ReferenceEquals(firstNestedChain.Owner, nestedChain.Owner);
            }
        }

        void Push(Kind kind, DocumentColumns? columns, XmlSourcePosition? protection, bool requiresRange)
        {
            if (xml.Reader.IsEmptyElement) { if (requiresRange) { EmptyProtection(); } return; }
            if (frames.Count == frames.Capacity)
            {
                var capacity = frames.Capacity == 0 ? 8 : checked(frames.Capacity * 2);
                context.Grow(scratch, checked(65536 + capacity * 1024L)); frames.Capacity = capacity;
            }
            frames.Add((xml.Reader.Depth, kind, columns, protection, requiresRange, previous));
        }
        void Block(WordStyleFormat format, bool table, DocumentColumns? region, XmlSourcePosition? protection,
            TextStyleDefinition? definition)
        {
            plainParagraphPageFlow &= !table && xml.Is(OdfPackage.Text, "p") && format.MasterPage is null
                && format.Paragraph is { PageNumber: null, BreakBefore: null or "auto" or "page",
                    BreakAfter: null or "auto", ContextualSpacing: not true };
            HasProtectedSections |= protection is not null; enabled |= protection is not null;
            var master = format.MasterPage;
            var firstPage = master is { Length: > 0 } ? !hasBlock || master != activeMaster : !hasBlock && activeMaster is not null;
            var nextPage = master is { Length: > 0 } ? pages.Master(master) : page;
            pages.SelectPage(nextPage, master is { Length: > 0 } ? master : activeMaster);
            if (!table && nextPage.LinePitch is { } pitch && format.Paragraph.SnapToGrid != false
                && format.Paragraph.LineSpacing is { } spacing
                && (spacing.Rule == WordLineSpacingRule.Exact || spacing is { Rule: WordLineSpacingRule.Auto, Value: not 240 }
                    || spacing.Rule == WordLineSpacingRule.AtLeast && spacing.Value > pitch))
            {
                HasSnappedLineSpacing = true;
                context.Unsupported("The authored paragraph line spacing uses different metrics with a snapped line grid in Word. Lossy conversion retains the spacing and grid pitch.");
            }
            var columns = region ?? nextPage.Columns;
            MultipleColumns |= columns.Count > 1;
            HasMultiColumnPages |= nextPage.Columns.Count > 1;
            var localColumns = !columns.Same(nextPage.Columns);
            HasLocalColumns |= localColumns;
            var singleColumnPolicy = columns.Count == 1 ? singleColumnBreakAsPageBreak : null;
            var before = Break(format.Paragraph.BreakBefore);
            if (columns.Count == 1)
            {
                if (singleColumnPolicy is null && (before == "nextColumn" || pending == "nextColumn"))
                {
                    context.Unsupported("With TreatSingleColumnBreakAsPageBreak omitted, Writer leaves this single-column break dormant. Lossy conversion keeps the current flow without the editable column break.");
                }
                // Word promotes a native column break in one-column flow. Keep
                // the break-before live when the author changes the column count.
                if (singleColumnPolicy != true && before == "nextColumn") { before = null; }
                // Writer leaves a break-after dormant in one-column flow.
                if (pending == "nextColumn")
                {
                    if (singleColumnPolicy == true) { context.Unsupported("A single-column break-after remains dormant in Writer. Lossy conversion keeps the current flow without the editable column break."); }
                    pending = null;
                }
            }
            var jump = Merge(pending, before);
            if (master is { Length: > 0 }) { jump = "nextPage"; enabled = true; }
            if (!hasBlock && jump == "nextColumn" && singleColumnPolicy == true)
            {
                context.Unsupported("Writer ignores this initial single-column break. Lossy conversion keeps the first block on the first page without the editable break.");
                jump = null;
            }
            var samePage = page.Same(nextPage);
            if (jump == "nextColumn" && samePage && current.ProtectionRegion == protection
                && current.Columns.Separator != columns.Separator && current.Columns.SameGeometry(columns))
            {
                context.Unsupported("A column separator changes at a column break. Lossy conversion retains the break and uses the preceding separator policy for this block.");
                columns = current.Columns;
            }
            var differentGeometry = !samePage || !current.Columns.Same(columns);
            var different = differentGeometry || current.ProtectionRegion != protection;
            if (jump == "nextColumn" && different)
            {
                context.Unsupported(differentGeometry ? "A column break combined with changed column/page geometry has no qualified mapping; only the new geometry is retained."
                    : "A column break combined with a protection boundary has no qualified mapping; the editing policy is retained without the column break.");
                jump = null;
            }
            if (jump == "nextColumn")
            {
                if (table) { context.Unsupported("A column break immediately before a table has no qualified mapping and is omitted."); }
                else
                {
                    AdmitBoundary(); columnBreaks.Add(xml.Position);
                    if (definition is not null) { definition.HasContextualNextDirectBodyUse = true; }
                }
                jump = null;
            }
            var number = jump == "nextPage" && format.Paragraph.PageNumber is >= 0 ? format.Paragraph.PageNumber : null;
            if (hasBlock && master is { Length: > 0 } && number is { } restart)
            {
                // Word needs odd/even page handling enabled to retain the intervening blank page.
                pages.RequireNumberedPageRestart();
                jump = (restart & 1) == 0 ? "evenPage" : "oddPage";
            }
            enabled |= number is not null;
            if (hasBlock && jump == "nextPage" && !different && master is not { Length: > 0 } && number is null && !table)
            {
                // A page break does not end a section. Keeping the existing section
                // also leaves an authored empty preceding paragraph as a counted line.
                AdmitBoundary(); pageBreaks.Add(xml.Position); jump = null; enabled = true;
                if (definition is not null) { definition.HasContextualNextDirectBodyUse = true; }
                if (plainParagraphPageFlow && before == "nextPage" && definition?.NamedPageBreakOwner is { } owner)
                {
                    owner.HasPlannedNamedPageBreak = true;
                    if (frames[^1].Depth == 4 && nestedInCurrentRoot) { nestedChain.Active = true; }
                }
            }
            if (!hasBlock) { current = new(nextPage, columns, "nextPage", number) { FirstPage = firstPage, ProtectionRegion = protection }; }
            else if (different || jump is not null)
            { End(); current = new(nextPage, columns, jump ?? "continuous", number) { FirstPage = firstPage, ProtectionRegion = protection }; enabled = true; }
            if (localColumns) { enabled = true; }
            previous = xml.Position; previousTable = table; hasBlock = true; page = nextPage;
            if (master is { Length: > 0 }) { activeMaster = master; }
            pending = Break(format.Paragraph.BreakAfter);
        }
        void End()
        {
            AdmitBoundary();
            if (!ends.TryAdd(previous, (current, previousTable))) { context.Invalid("A native layout boundary was planned twice."); }
        }
        void AdmitBoundary() => context.Grow(memory, checked(((ends.Count + columnBreaks.Count + pageBreaks.Count + 1L) * 4096 + 65535) / 65536 * 65536));
        void EmptyProtection() => context.Unsupported("An empty section with an independent editing policy has no native range; its empty policy boundary is omitted.");
        static string? Break(string? value) => value switch { "page" => "nextPage", "column" => "nextColumn", _ => null };
        static string? Merge(string? first, string? second) => first == "nextPage" || second == "nextPage" ? "nextPage" : first ?? second;
    }

    private async Task ReadPageSequenceAsync(XmlPart xml)
    {
        var reader = xml.Reader;
        var depth = reader.Depth;
        xml.CheckAttributes();
        if (reader.IsEmptyElement) { context.Invalid("An explicit page sequence must declare at least one page."); }
        string? previous = null;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth) { break; }
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            { context.Invalid("Unexpected character data in an explicit page sequence."); }
            if (reader.NodeType != XmlNodeType.Element) { continue; }
            if (reader.Depth != depth + 1 || !xml.Is(OdfPackage.Text, "page"))
            { context.Invalid("An explicit page sequence may contain only empty page declarations."); }
            if (reader.GetAttribute("master-page-name", OdfPackage.Text) is not { Length: > 0 } master)
            { context.Invalid("An explicit page must name its master page."); return; }
            xml.CheckAttributes((OdfPackage.Text, "master-page-name"));
            context.Grow(memory, checked((explicitPages.Count + 1L) * 4096));
            var page = pages.Master(master);
            pages.SelectPage(page, null);
            MultipleColumns |= page.Columns.Count > 1;
            explicitPages.Add(new(page, page.Columns, "nextPage", null) { FirstPage = master != previous });
            previous = master;
        }
        if (explicitPages.Count == 0) { context.Invalid("An explicit page sequence must declare at least one page."); }
    }

    public static bool ReadProtection(XmlReader reader, ConversionContext context)
    {
        if (reader.GetAttribute("protected", OdfPackage.Text) is not { } value) { return false; }
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var result)) { context.Invalid("A section protection Boolean is invalid."); }
        return result;
    }

    public void Dispose() => memory.Dispose();
    private enum Kind { Block, List, Item }
}
