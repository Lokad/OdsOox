using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

// Native priorities express explicit-cell > row-default > column-default binding. A final
// true/no-format rule masks a lower default even when no condition on the explicit style matches.
internal sealed class SheetConditions(SpreadsheetStyles styles, SheetGeometry geometry, IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private readonly List<Binding> ranges = [];
    private readonly Dictionary<(int First, int Last, int Group, bool Mask, int Layer), int> lastRanges = [];
    private readonly List<IndexRange> columns = [];
    private readonly Dictionary<CellStyleReference, IReadOnlyList<Band>> rowPlans = [];
    private IMemoryReservation? reservation;
    private long planBytes;

    public void AddColumn(int column, int count, CellStyleReference? style)
    {
        var group = Group(style, styles.OwnFormat(style)); if (group == 0) { return; }
        Admit(); columns.Add(new(column, column + count - 1));
        Add(new(column, column + count - 1, 1, 1048576, group, false, 2));
    }

    public void AddRow(RowBuffer row, int first, int count, CellStyleReference? style)
    {
        var dependent = NeedsBasis(style);
        var plan = dependent && style is { } reference ? RowPlan(reference) : null;
        var group = dependent ? 0 : Group(style, 0);
        if (style is not null)
        {
            if (plan is not null)
            {
                foreach (var band in plan)
                { if (band.Group != 0 || columns.Count != 0) { Add(new(band.First, band.Last, first, first + count - 1, band.Group, columns.Count != 0, 1)); } }
            }
            else if (group != 0 || columns.Count != 0)
            { Add(new(1, 16384, first, first + count - 1, group, columns.Count != 0, 1)); }
        }
        Binding? pending = null;
        foreach (var cell in row.Cells)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (cell.Style is null) { continue; }
            if (NeedsBasis(cell.Style) || plan is not null)
            {
                foreach (var span in geometry.StyleSpans(cell.Column, cell.Column + cell.Repeat - 1))
                { Emit(span.First, span.Last, Group(cell.Style, styles.CellFormat(cell.Style, style, span.Style)), RowGroup(span.First)); }
            }
            else { Emit(cell.Column, cell.Column + cell.Repeat - 1, Group(cell.Style, 0), group); }
        }
        if (pending is { } final) { Add(final); }

        int RowGroup(int column)
        {
            if (plan is null) { return group; }
            var low = 0; var high = plan.Count - 1;
            while (low < high)
            { var middle = low + (high - low) / 2; if (plan[middle].Last < column) { low = middle + 1; } else { high = middle; } }
            return plan[low].Group;
        }
        void Emit(int column, int last, int own, int rowGroup)
        {
            if (style is not null && own == rowGroup) { return; }
            var lower = style is not null ? rowGroup != 0 : Intersects(column, last);
            if (own == 0 && !lower) { return; }
            var next = new Binding(column, last, first, first + count - 1, own, lower, 0);
            if (pending is { } prior && prior.LastColumn + 1 == next.FirstColumn && prior.Group == next.Group && prior.Mask == next.Mask)
            { pending = prior with { LastColumn = next.LastColumn }; }
            else { if (pending is { } complete) { Add(complete); } pending = next; }
        }
    }

    private int Group(CellStyleReference? style, int basis) => styles.ConditionalStyle(style) is { } key ? styles.Conditions.Resolve(key, basis) : 0;
    private bool NeedsBasis(CellStyleReference? style) => styles.ConditionalStyle(style) is { } key && styles.Conditions.NeedsBasis(key);
    private IReadOnlyList<Band> RowPlan(CellStyleReference style)
    {
        if (rowPlans.TryGetValue(style, out var found)) { return found; }
        using var scratch = context.Reserve(budget, checked(65536 + (geometry.StyledColumns.Count + 1L) * 256));
        var plan = new List<Band>();
        foreach (var span in geometry.StyleSpans(1, 16384))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var group = Group(style, styles.CellFormat(null, style, span.Style));
            if (plan.Count != 0 && plan[^1].Last + 1 == span.First && plan[^1].Group == group)
            { plan[^1] = plan[^1] with { Last = span.Last }; }
            else { plan.Add(new(span.First, span.Last, group)); }
        }
        planBytes = checked(planBytes + 128 + plan.Capacity * 64L); Admit(); rowPlans.Add(style, plan); return plan;
    }
    private bool Intersects(int first, int last)
    {
        var low = 0; var high = columns.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (columns[middle].Last < first) { low = middle + 1; } else { high = middle; }
        }
        return low < columns.Count && columns[low].First <= last;
    }
    private void Add(Binding range)
    {
        var key = (range.FirstColumn, range.LastColumn, range.Group, range.Mask, range.Layer);
        if (lastRanges.TryGetValue(key, out var index) && ranges[index].LastRow + 1 == range.FirstRow)
        { ranges[index] = ranges[index] with { LastRow = range.LastRow }; return; }
        Admit(); lastRanges[key] = ranges.Count; ranges.Add(range);
    }
    private void Admit()
    {
        var bytes = checked(65536 + planBytes + (ranges.Count + columns.Count + 2L) * 2048);
        if (reservation is null) { reservation = context.Reserve(budget, bytes); }
        else { context.Grow(reservation, bytes); }
    }

    public async Task WriteAsync(XmlWriter writer)
    {
        var priority = 0;
        for (var layer = 0; layer < 3; layer++)
        {
            foreach (var range in ranges)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (range.Layer != layer) { continue; }
                await writer.WriteStartElementAsync(null, "conditionalFormatting", Main).ConfigureAwait(false);
                var address = XlsxWriter.Address(range.FirstColumn, range.FirstRow);
                if (range.FirstColumn != range.LastColumn || range.FirstRow != range.LastRow)
                { address += ":" + XlsxWriter.Address(range.LastColumn, range.LastRow); }
                await Attribute("sqref", address).ConfigureAwait(false);
                if (range.Group != 0)
                {
                    foreach (var rule in styles.Conditions.Rules(range.Group))
                    {
                        await BeginRule("cellIs").ConfigureAwait(false);
                        await Attribute("operator", rule.Condition.Operator).ConfigureAwait(false);
                        await Attribute("dxfId", rule.Format.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                        await writer.WriteElementStringAsync(null, "formula", Main, rule.Condition.First).ConfigureAwait(false);
                        if (rule.Condition.Second is { } second)
                        { await writer.WriteElementStringAsync(null, "formula", Main, second).ConfigureAwait(false); }
                        await writer.WriteEndElementAsync().ConfigureAwait(false);
                    }
                }
                if (range.Mask)
                {
                    await BeginRule("expression").ConfigureAwait(false);
                    await writer.WriteElementStringAsync(null, "formula", Main, "TRUE").ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
        }
        async Task BeginRule(string type)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (priority == int.MaxValue)
            { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "The worksheet exceeds the native conditional-rule priority bound."); }
            await writer.WriteStartElementAsync(null, "cfRule", Main).ConfigureAwait(false);
            await Attribute("type", type).ConfigureAwait(false);
            await Attribute("priority", (++priority).ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            await Attribute("stopIfTrue", "1").ConfigureAwait(false);
        }
        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
    }
    public void Dispose() => reservation?.Dispose();
    private readonly record struct Binding(int FirstColumn, int LastColumn, int FirstRow, int LastRow, int Group, bool Mask, int Layer);
    private readonly record struct Band(int First, int Last, int Group);
}
