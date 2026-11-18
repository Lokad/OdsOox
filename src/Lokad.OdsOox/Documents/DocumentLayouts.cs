using System.Xml;

namespace Lokad.OdsOox;

internal sealed class DocumentLayouts(DocumentPageStyles pages, TextStyles styles, DocumentTableStyles tables, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private readonly IMemoryReservation memory = context.Reserve(budget, 0);
    private readonly Dictionary<XmlSourcePosition, (NativeSection Section, bool Table)> ends = [];
    private readonly HashSet<XmlSourcePosition> columnBreaks = [];
    private readonly HashSet<XmlSourcePosition> pageBreaks = [];
    public bool ColumnBreakAt(XmlSourcePosition position) => columnBreaks.Contains(position);
    public bool PageBreakAt(XmlSourcePosition position) => pageBreaks.Contains(position);
    public NativeSection? Final { get; private set; }
    public bool MultipleColumns { get; private set; }
    public bool HasProtectedSections { get; private set; }
    public NativeSection? EndAt(XmlSourcePosition position, bool table)
        => ends.TryGetValue(position, out var end) && end.Table == table ? end.Section : null;

    public async Task PlanAsync(XmlPart xml)
    {
        using var scratch = context.Reserve(budget, 65536);
        var frames = new List<(int Depth, Kind Kind, DocumentColumns? Columns, XmlSourcePosition? Protection, bool RequiresRange, XmlSourcePosition Before)>();
        var activeMaster = pages.InitialMaster;
        var page = activeMaster is null ? pages.DefaultPage : pages.Master(activeMaster);
        var current = new NativeSection(page, page.Columns, "nextPage", null) { FirstPage = activeMaster is not null };
        var previous = default(XmlSourcePosition);
        var previousTable = false;
        var hasBlock = false;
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
            if (parent.Kind is Kind.Block or Kind.Item && (xml.Is(OdfPackage.Text, "p") || xml.Is(OdfPackage.Text, "h")))
            {
                var definition = styles.Find(true, r.GetAttribute("style-name", OdfPackage.Text));
                Block(styles.ParagraphFormat(definition, WordStyleFormat.Empty), false, parent.Columns, parent.Protection);
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (parent.Kind is Kind.Block or Kind.Item && xml.Is(OdfPackage.Table, "table"))
            {
                var format = tables.Find(DocumentTableFamily.Table, r.GetAttribute("style-name", OdfPackage.Table));
                Block(format.Text, true, parent.Columns, parent.Protection);
                await xml.SkipElementAsync().ConfigureAwait(false);
            }
            else if (parent.Kind == Kind.Block && r.NamespaceURI == OdfPackage.Text && r.LocalName is "section" or "table-of-content" or "index-title")
            {
                var protect = ReadProtection(r, context);
                XmlSourcePosition? protection = protect ? xml.Position : null;
                Push(Kind.Block, pages.Section(r.GetAttribute("style-name", OdfPackage.Text)), protection, protect || parent.Protection is not null);
            }
            else if (parent.Kind == Kind.Block && xml.Is(OdfPackage.Text, "index-body")) { Push(Kind.Block, parent.Columns, parent.Protection, false); }
            else if (parent.Kind is Kind.Block or Kind.Item && xml.Is(OdfPackage.Text, "list")) { Push(Kind.List, parent.Columns, parent.Protection, false); }
            else if (parent.Kind == Kind.List && r.NamespaceURI == OdfPackage.Text && r.LocalName is "list-item" or "list-header") { Push(Kind.Item, parent.Columns, parent.Protection, false); }
            else { await xml.SkipElementAsync().ConfigureAwait(false); }
        }
        // Restore terminal columns without inventing an editable region after a locked end.
        if (hasBlock && !current.Columns.Same(page.Columns))
        { End(); current = new(page, page.Columns, "continuous", null) { ProtectionRegion = current.ProtectionRegion }; enabled = true; }
        Final = enabled ? current : null;
        if (!hasBlock) { pages.SelectPage(page); }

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
        void Block(WordStyleFormat format, bool table, DocumentColumns? region, XmlSourcePosition? protection)
        {
            HasProtectedSections |= protection is not null; enabled |= protection is not null;
            var master = format.MasterPage;
            var firstPage = master is { Length: > 0 } ? !hasBlock || master != activeMaster : !hasBlock && activeMaster is not null;
            var nextPage = master is { Length: > 0 } ? pages.Master(master) : page;
            pages.SelectPage(nextPage);
            var columns = region ?? nextPage.Columns;
            MultipleColumns |= columns.Count > 1;
            var jump = Merge(pending, Break(format.Paragraph.BreakBefore));
            if (master is { Length: > 0 }) { jump = "nextPage"; enabled = true; }
            var differentGeometry = !SamePage(page, nextPage) || !current.Columns.Same(columns);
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
                else { AdmitBoundary(); columnBreaks.Add(xml.Position); }
                jump = null;
            }
            var number = jump == "nextPage" && format.Paragraph.PageNumber is >= 0 ? format.Paragraph.PageNumber : null;
            enabled |= number is not null;
            if (hasBlock && jump == "nextPage" && !different && master is not { Length: > 0 } && number is null && !table)
            {
                // A page break does not end a section. Keeping the existing section
                // also leaves an authored empty preceding paragraph as a counted line.
                AdmitBoundary(); pageBreaks.Add(xml.Position); jump = null; enabled = true;
            }
            if (!hasBlock) { current = new(nextPage, columns, "nextPage", number) { FirstPage = firstPage, ProtectionRegion = protection }; }
            else if (different || jump is not null)
            { End(); current = new(nextPage, columns, jump ?? "continuous", number) { FirstPage = firstPage, ProtectionRegion = protection }; enabled = true; }
            if (!columns.Same(nextPage.Columns)) { enabled = true; }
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

    public static bool ReadProtection(XmlReader reader, ConversionContext context)
    {
        if (reader.GetAttribute("protected", OdfPackage.Text) is not { } value) { return false; }
        if (!OdfLexical.TryBoolean(value.AsSpan().Trim(" \t\r\n"), out var result)) { context.Invalid("A section protection Boolean is invalid."); }
        return result;
    }

    private static bool SamePage(PageGeometry first, PageGeometry second) => (first with { Columns = second.Columns }) == second && first.Columns.Same(second.Columns);
    public void Dispose() => memory.Dispose();
    private enum Kind { Block, List, Item }
}
