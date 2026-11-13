using System.Xml;

namespace Lokad.OdsOox;

internal sealed class SpreadsheetFilters(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Office = OdfPackage.Office;
    private const string Table = OdfPackage.Table;
    private readonly List<(FilterArea Area, string? Name)> ranges = [];
    private readonly Dictionary<string, SheetFilter> filters = new(StringComparer.Ordinal);
    private readonly HashSet<string> names = new(StringComparer.Ordinal);
    private readonly HashSet<string> targets = new(StringComparer.Ordinal);
    private readonly HashSet<string> matched = new(StringComparer.Ordinal);
    private IMemoryReservation? retained;
    private long characters;
    private long criteria;

    public async Task ReadAsync(OdfPackage package)
    {
        context.Part = "content.xml";
        await using var stream = await package.OpenPartAsync("content.xml").ConfigureAwait(false);
        await using var xml = new XmlPart(stream, budget, context);
        var collections = 0;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var r = xml.Reader;
            if (r.NodeType != XmlNodeType.Element) { continue; }
            if (r.Depth == 0)
            {
                if (!xml.Is(Office, "document-content")) { context.Invalid("The OpenDocument XML root is invalid."); }
                OdfPackage.CheckVersion(r.GetAttribute("version", Office), context);
            }
            else if (r.Depth == 1 && xml.Is(Office, "body") || r.Depth == 2 && xml.Is(Office, "spreadsheet")) { }
            else if (r.Depth == 3 && xml.Is(Table, "database-ranges"))
            {
                if (++collections != 1) { context.Invalid("The database-range collection is duplicated."); }
                await ReadRangesAsync(xml).ConfigureAwait(false);
            }
            else { await xml.SkipElementAsync().ConfigureAwait(false); }
        }
        context.Sheet = null;
    }

    private async Task ReadRangesAsync(XmlPart xml)
    {
        xml.CheckAttributes(); if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            if (xml.Reader.NodeType == XmlNodeType.EndElement && xml.Reader.Depth == depth) { return; }
            if (xml.Is(Table, "database-range") && xml.Reader.Depth == depth + 1) { await ReadRangeAsync(xml).ConfigureAwait(false); }
            else if (xml.Reader.NodeType == XmlNodeType.Element)
            { context.Unsupported("This database-range definition is omitted."); await xml.SkipElementAsync().ConfigureAwait(false); }
            else if (xml.Reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in database ranges."); }
        }
    }

    private async Task ReadRangeAsync(XmlPart xml)
    {
        var r = xml.Reader; var target = r.GetAttribute("target-range-address", Table);
        var name = r.GetAttribute("name", Table);
        if (target is null) { context.Invalid("A database range requires a target address."); }
        using var scratch = context.Reserve(budget, checked(65536 + (target.Length + (long)(name?.Length ?? 0)) * 16));
        var area = ParseArea(target);
        var buttons = Boolean(r.GetAttribute("display-filter-buttons", Table), false);
        var headers = Boolean(r.GetAttribute("contains-header", Table), true);
        var orientation = r.GetAttribute("orientation", Table)?.Trim() ?? "row";
        if (orientation is not ("row" or "column")) { context.Invalid("The database-range orientation is invalid."); }
        var eligible = area is not null && headers && orientation == "row";
        if (!headers || orientation != "row")
        { context.Unsupported("Headerless or column-oriented database filtering has no worksheet AutoFilter mapping; its range identity is retained."); }
        xml.CheckAttributes((Table, "name"), (Table, "target-range-address"), (Table, "display-filter-buttons"),
            (Table, "contains-header"), (Table, "orientation"));
        using var builder = new OdsFilterReader(budget, context);
        IReadOnlyList<FilterColumn> columns = []; var seen = false; var depth = r.Depth;
        if (!r.IsEmptyElement)
        {
            while (await xml.ReadAsync().ConfigureAwait(false))
            {
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) { break; }
                if (xml.Is(Table, "filter") && r.Depth == depth + 1)
                {
                    if (seen) { context.Invalid("A database range has more than one filter."); } seen = true;
                    columns = await builder.ReadAsync(xml, area is { } bounds ? bounds.Right - bounds.Left + 1 : 16384).ConfigureAwait(false);
                }
                else if (r.NodeType == XmlNodeType.Element)
                { context.Unsupported("Database connections, sorting and subtotal operations are omitted; stored data order and mapped filtering are retained."); await xml.SkipElementAsync().ConfigureAwait(false); }
                else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { context.Invalid("Unexpected text in a database range."); }
            }
        }
        if (area is not { } rectangle) { context.Sheet = null; return; }
        var native = eligible && (buttons || columns.Count != 0);
        if (native && filters.ContainsKey(rectangle.Sheet))
        { context.Unsupported("Only one worksheet AutoFilter is representable per sheet; subsequent range filtering is omitted."); native = false; }
        characters = checked(characters + rectangle.Sheet.Length + (name?.Length ?? 0));
        foreach (var column in native ? columns : [])
        {
            criteria++;
            foreach (var term in column.Terms) { criteria++; characters = checked(characters + term.Value.Length + term.SourceOperator.Length); }
            if (column.Values is { } values) { criteria += values.Count; foreach (var value in values) { characters = checked(characters + value.Length); } }
        }
        Admit();
        if (name is not null && !names.Add(name)) { context.Invalid("A database-range name is duplicated."); }
        ranges.Add((rectangle, name));
        targets.Add(rectangle.Sheet);
        if (native)
        {
            filters.Add(rectangle.Sheet, new(rectangle, buttons, columns, context));
        }
        context.Sheet = null;
    }

    public SheetFilter? Match(string sheet)
    {
        // Reserve before adding actual sheet identities to the retained match index.
        if (targets.Contains(sheet)) { Admit(); matched.Add(sheet); }
        return filters.TryGetValue(sheet, out var filter) ? filter : null;
    }

    public void Complete(SpreadsheetFormulas formulas)
    {
        foreach (var (area, name) in ranges)
        {
            context.CancellationToken.ThrowIfCancellationRequested(); context.Sheet = area.Sheet;
            if (!matched.Contains(area.Sheet)) { context.Invalid("A database range targets an undefined sheet."); }
            if (!string.IsNullOrEmpty(name)) { formulas.AddDatabaseRange(name, area.AbsoluteAddress); }
        }
        context.Sheet = null;
    }

    private FilterArea? ParseArea(string source)
    {
        var value = source.AsSpan().Trim(); var quoted = false; var colon = -1; var dot = -1;
        for (var i = 0; i < value.Length; i++)
        {
            if ((i & 4095) == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
            if (value[i] == '\'')
            {
                if (quoted && i + 1 < value.Length && value[i + 1] == '\'') { i++; } else { quoted = !quoted; }
            }
            else if (!quoted && value[i] == ':')
            { if (colon >= 0) { context.Invalid("A database range has multiple range separators."); } colon = i; }
            else if (!quoted && value[i] == '#')
            { context.Unsupported("External database ranges have no native mapping and are omitted."); return null; }
            else if (!quoted && value[i] == '.' && colon < 0) { dot = i; }
        }
        if (quoted || dot <= 0) { context.Invalid("A database range requires a qualified sheet address with balanced quotes."); }
        var token = value[..dot].TrimStart('$'); string sheet;
        if (token.Length > 64) { SheetLimit(); }
        if (token.Length >= 2 && token[0] == '\'' && token[^1] == '\'') { sheet = token[1..^1].ToString().Replace("''", "'", StringComparison.Ordinal); }
        else { sheet = token.ToString(); }
        if (sheet.Length == 0) { context.Invalid("A database-range sheet identity is empty."); }
        if (sheet.Length > 31) { SheetLimit(); }
        context.Sheet = sheet;
        var first = OdfCellAddress.Read(colon < 0 ? value : value[..colon], sheet, context);
        var last = colon < 0 ? first : OdfCellAddress.Read(value[(colon + 1)..], sheet, context);
        if (first is not { } a || last is not { } b) { return null; }
        return new(sheet, Math.Min(a.Column, b.Column), Math.Min(a.Row, b.Row), Math.Max(a.Column, b.Column), Math.Max(a.Row, b.Row));
        void SheetLimit() => context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A database-range sheet identity exceeds the XLSX 31-character bound.");
    }

    private bool Boolean(string? value, bool fallback)
    {
        if (value is null) { return fallback; }
        value = value.Trim();
        if (value is not ("true" or "false" or "1" or "0")) { context.Invalid("A database-range boolean is invalid."); }
        return value is "true" or "1";
    }

    private void Admit()
    {
        // Retained strings plus simultaneous wildcard/ST_Xstring builders and copies.
        var required = checked(65536 + characters * 64 + (ranges.Count + matched.Count + 2L + criteria) * 2048);
        var bytes = checked((required + 65535) / 65536 * 65536);
        if (retained is null) { retained = context.Reserve(budget, bytes); }
        else { context.Grow(retained, bytes); }
    }

    public void Dispose() => retained?.Dispose();
}
