using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct FilterArea(string Sheet, int Left, int Top, int Right, int Bottom)
{
    public string Address => XlsxWriter.Address(Left, Top) + ":" + XlsxWriter.Address(Right, Bottom);
    public string AbsoluteAddress => "'" + Sheet.Replace("'", "''", StringComparison.Ordinal) + "'!$"
        + XlsxWriter.ColumnName(Left) + "$" + Top.ToString(CultureInfo.InvariantCulture) + ":$"
        + XlsxWriter.ColumnName(Right) + "$" + Bottom.ToString(CultureInfo.InvariantCulture);
}

internal enum FilterValueKind { Text, Number, Empty }
internal sealed record FilterTerm(int Field, string Operator, string Value, FilterValueKind Kind, IReadOnlyList<string> Set, string SourceOperator);
internal sealed class FilterColumn(int field)
{
    public int Field { get; } = field;
    public List<FilterTerm> Terms { get; } = [];
    public bool And { get; set; }
    public HashSet<string>? Values { get; set; }
    public bool Blank { get; set; }
    public FilterValueKind Kind => Values is not null ? FilterValueKind.Text : Terms[0].Kind;
    public bool HasEmpty => Blank || Terms.Any(t => t.Kind == FilterValueKind.Empty);
}

internal sealed class SheetFilter(FilterArea area, bool buttons, IReadOnlyList<FilterColumn> columns, ConversionContext context)
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public FilterArea Area => area;
    public bool Active => columns.Count != 0;
    public bool CoversRows(int first, int repeat) => Active && first > area.Top && first + repeat - 1 <= area.Bottom;

    public void Validate(RowBuffer row, int firstRow, int repeat)
    {
        if (!Active || firstRow > area.Bottom) { return; }
        foreach (var placement in row.Placements)
        {
            if ((placement.Columns > 1 || placement.Rows > 1) && placement.Column <= area.Right
                && placement.Column + placement.Repeat + placement.Columns - 2 >= area.Left
                && firstRow + repeat + placement.Rows - 2 > area.Top)
            { context.Unsupported("Merged cells in a filtered data region have no qualified AutoFilter mapping; stored merges and filter criteria are retained."); }
        }
        if (firstRow + repeat - 1 <= area.Top) { return; }
        var index = 0;
        foreach (var cell in row.Cells)
        {
            while (index < columns.Count && area.Left + columns[index].Field < cell.Column) { index++; }
            var at = index;
            while (at < columns.Count && area.Left + columns[at].Field < cell.Column + cell.Repeat)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var column = columns[at++];
                if (cell.Kind == CellKind.Blank) { continue; }
                var matches = column.Kind switch
                {
                    FilterValueKind.Text => cell.Kind == CellKind.String,
                    FilterValueKind.Number => cell.Kind is CellKind.Number or CellKind.Percentage or CellKind.Currency,
                    _ => true
                };
                context.Cell = XlsxWriter.Address(Math.Max(cell.Column, area.Left + column.Field), Math.Max(firstRow, area.Top + 1));
                if (!matches)
                { context.Unsupported("The filter's comparison type differs from a stored cell type; native filter coercion is unqualified and the original criteria/value/visibility are retained."); }
                if (column.HasEmpty && cell.Kind == CellKind.String && cell.Value.Length == 0)
                { context.Unsupported("Filtering typed empty strings separately from empty cells has no qualified native mapping; criteria and stored values/visibility are retained."); }
            }
        }
        context.Cell = null;
    }

    public async Task WriteAsync(XmlWriter writer)
    {
        await writer.WriteStartElementAsync(null, "autoFilter", Main).ConfigureAwait(false);
        await Attribute("ref", area.Address).ConfigureAwait(false);
        var cursor = 0;
        // A hidden button is explicit for every field, including fields without criteria.
        var fields = buttons ? columns.Select(column => column.Field) : Enumerable.Range(0, area.Right - area.Left + 1);
        foreach (var field in fields)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var column = cursor < columns.Count && columns[cursor].Field == field ? columns[cursor++] : null;
            if (buttons && column is null) { continue; }
            await writer.WriteStartElementAsync(null, "filterColumn", Main).ConfigureAwait(false);
            await Attribute("colId", field.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
            if (!buttons) { await Attribute("hiddenButton", "1").ConfigureAwait(false); }
            if (column is { Values: { } values })
            {
                await writer.WriteStartElementAsync(null, "filters", Main).ConfigureAwait(false);
                if (column.Blank) { await Attribute("blank", "1").ConfigureAwait(false); }
                foreach (var value in values.Order(StringComparer.Ordinal))
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    await writer.WriteStartElementAsync(null, "filter", Main).ConfigureAwait(false);
                    await Attribute("val", XlsxWriter.EscapeName(value)).ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            else if (column is not null)
            {
                await writer.WriteStartElementAsync(null, "customFilters", Main).ConfigureAwait(false);
                if (column.Terms.Count == 2) { await Attribute("and", column.And ? "1" : "0").ConfigureAwait(false); }
                foreach (var term in column.Terms)
                {
                    await writer.WriteStartElementAsync(null, "customFilter", Main).ConfigureAwait(false);
                    var op = term.Operator switch
                    {
                        "=" or "empty" or "begins" or "contains" or "ends" => "equal",
                        "!=" or "!empty" or "!begins" or "!contains" or "!ends" => "notEqual",
                        ">" => "greaterThan", "<" => "lessThan", ">=" => "greaterThanOrEqual", _ => "lessThanOrEqual"
                    };
                    var value = term.Kind == FilterValueKind.Empty ? "" : term.Value;
                    if (term.Kind == FilterValueKind.Text)
                    {
                        value = value.Replace("~", "~~", StringComparison.Ordinal).Replace("*", "~*", StringComparison.Ordinal).Replace("?", "~?", StringComparison.Ordinal);
                        if (term.Operator is "ends" or "!ends" or "contains" or "!contains") { value = "*" + value; }
                        if (term.Operator is "begins" or "!begins" or "contains" or "!contains") { value += "*"; }
                    }
                    await Attribute("operator", op).ConfigureAwait(false);
                    await Attribute("val", XlsxWriter.EscapeName(value)).ConfigureAwait(false);
                    await writer.WriteEndElementAsync().ConfigureAwait(false);
                }
                await writer.WriteEndElementAsync().ConfigureAwait(false);
            }
            await writer.WriteEndElementAsync().ConfigureAwait(false);
        }
        await writer.WriteEndElementAsync().ConfigureAwait(false);
        Task Attribute(string name, string value) => writer.WriteAttributeStringAsync(null, name, null, value);
    }
}
