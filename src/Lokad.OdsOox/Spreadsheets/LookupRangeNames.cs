using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct LookupRangeBounds(int Rows, int Columns, int Top, int Left);
internal readonly record struct LookupRangeDefinition(LookupRangeBounds? Bounds, bool SpansWorksheets)
{
    public bool ScalarDatabaseResult { get; init; }
}
internal readonly record struct WorkbookRangeAlias(string Worksheet, string Name, string Target);

internal sealed class LookupRangeNames(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Table = OdfPackage.Table;
    private readonly Dictionary<string, LookupRangeDefinition> global = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, LookupRangeDefinition>?> local = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Worksheet, string Target), WorkbookRangeAlias> workbookRanges = [];
    private IMemoryReservation? reservation;
    private long bytes;

    public IEnumerable<WorkbookRangeAlias> WorkbookRanges => workbookRanges.Values;

    public void RecordWorksheet(string sheet)
    {
        if (local.ContainsKey(sheet)) { return; }
        Retain(160 + 2L * sheet.Length);
        local.Add(sheet, null);
    }

    public async Task ReadAsync(XmlPart xml, string? sheet)
    {
        if (xml.Reader.IsEmptyElement) { return; }
        var depth = xml.Reader.Depth;
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            var reader = xml.Reader;
            if (reader.Depth == depth && reader.NodeType == XmlNodeType.EndElement) { return; }
            if (reader.Depth != depth + 1 || !xml.Is(Table, "named-range") && !xml.Is(Table, "named-expression")) { continue; }
            var name = reader.GetAttribute("name", Table);
            if (name is null || !OpenFormula.IsName(name)) { continue; }
            var range = xml.Is(Table, "named-range") && reader.GetAttribute("cell-range-address", Table) is { } address
                ? OpenFormula.FixedLookupRange(address) : default;
            if (xml.Is(Table, "named-expression") && reader.GetAttribute("expression", Table) is { } expression)
            {
                var (uri, start) = OpenFormula.NamedFormulaHeader(expression, reader, context.CancellationToken);
                if (uri == OpenFormula.Namespace)
                {
                    range = OpenFormula.FixedLookupExpression(expression, start, context.CancellationToken);
                    if (range == default && expression.AsSpan(start).ContainsAny('D', 'd')
                        && OpenFormula.IsScalarDatabaseDefinition(expression, start, context.CancellationToken))
                    { range = range with { ScalarDatabaseResult = true }; }
                }
            }
            Record(sheet, name, range);
        }
    }

    public void RecordDatabaseRange(string name, FilterArea area)
    {
        if (!OpenFormula.IsName(name)) { return; }
        var bounds = new LookupRangeBounds(area.Bottom - area.Top + 1, area.Right - area.Left + 1, area.Top, area.Left);
        Record(null, name, new(bounds, false));
    }

    public (int Rows, int Columns)? Resolve(string native, string? caller)
        => ResolveBounds(native, caller) is { } bounds ? (bounds.Rows, bounds.Columns) : null;

    public LookupRangeBounds? ResolveBounds(string native, string? caller)
        => ResolveRange(native, caller).Bounds;

    public bool SpansWorksheets(string native, string? caller)
        => ResolveRange(native, caller).SpansWorksheets;

    public bool IsScalarDatabaseResult(string native, string? caller)
        => ResolveRange(native, caller).ScalarDatabaseResult;

    public (string Reference, LookupRangeBounds Bounds)? BindMatchingRange(string native, string? caller,
        bool bindWorkbookScope, bool qualifyLocal)
    {
        if (ResolveBounds(native, caller) is { } direct)
        {
            // Inside a defined formula, Excel can rebind an unqualified local name on recalculation.
            if (qualifyLocal && caller is not null && !native.Contains('!')
                && local.TryGetValue(caller, out var owner) && owner?.ContainsKey(native) == true)
            { native = OpenFormula.QuoteSheet(caller) + "!" + native; }
            return (native, direct);
        }
        if (!bindWorkbookScope) { return null; }
        var split = native.LastIndexOf('!');
        if (split < 0) { return null; }
        var (sheet, target) = QualifiedName(native, split);
        if (!local.TryGetValue(sheet, out var names) || names?.ContainsKey(target) == true
            || !global.TryGetValue(target, out var range) || range.Bounds is not { } bounds) { return null; }

        // Calc imports a qualified workbook name as a worksheet-local name.
        // A local alias on the unshadowed worksheet binds the live global name.
        var key = (sheet.ToUpperInvariant(), target.ToUpperInvariant());
        if (!workbookRanges.TryGetValue(key, out var alias))
        {
            Retain(384 + 4L * (sheet.Length + target.Length));
            var name = "_OdsOox.DatabaseRange" + (workbookRanges.Count + 1).ToString(CultureInfo.InvariantCulture);
            alias = new(sheet, name, target);
            workbookRanges.Add(key, alias);
        }
        return (native[..(split + 1)] + alias.Name, bounds);
    }

    private LookupRangeDefinition ResolveRange(string native, string? caller)
    {
        var split = native.LastIndexOf('!');
        if (split >= 0)
        {
            var (sheet, name) = QualifiedName(native, split);
            return local.TryGetValue(sheet, out var qualified) && qualified is not null ? qualified.GetValueOrDefault(name) : default;
        }
        if (caller is not null && local.TryGetValue(caller, out var scoped) && scoped is not null && scoped.TryGetValue(native, out var range))
        { return range; }
        return global.GetValueOrDefault(native);
    }

    // The formula reader writes one quoted sheet qualifier. The name itself has no separator.
    private static (string Sheet, string Name) QualifiedName(string native, int split)
        => (native[1..(split - 1)].Replace("''", "'", StringComparison.Ordinal), native[(split + 1)..]);

    private void Record(string? sheet, string name, LookupRangeDefinition range)
    {
        var names = global;
        if (sheet is not null && (!local.TryGetValue(sheet, out names) || names is null))
        {
            RecordWorksheet(sheet);
            Retain(352);
            names = new(StringComparer.OrdinalIgnoreCase);
            local[sheet] = names;
        }
        if (names.ContainsKey(name)) { return; } // The main parser diagnoses duplicate declarations.
        Retain(160 + 2L * name.Length);
        // Expressions without fixed bounds still take precedence over a name in an outer scope or a database range.
        names.Add(name, range);
    }

    private void Retain(long amount)
    {
        bytes = checked(bytes + amount);
        var required = checked((bytes + 8191) / 8192 * 8192);
        if (reservation is null) { reservation = context.Reserve(budget, required); }
        else if (required > reservation.Bytes) { context.Grow(reservation, required); }
    }

    public void Dispose() => reservation?.Dispose();
}
