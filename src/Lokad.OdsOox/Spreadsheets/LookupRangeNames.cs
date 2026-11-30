using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct LookupRangeBounds(int Rows, int Columns, int Top, int Left);
internal readonly record struct LookupRangeDefinition(LookupRangeBounds? Bounds, bool SpansWorksheets)
{
    public bool ScalarDatabaseResult { get; init; }
    public bool ComputedOffset { get; init; }
}
internal readonly record struct WorkbookRangeAlias(string Worksheet, string Name, string Target);

internal sealed class LookupRangeNames(IMemoryBudget budget, ConversionContext context) : IDisposable
{
    private const string Table = OdfPackage.Table;
    private sealed class NameScope(int index)
    {
        public int Index { get; } = index;
        public Dictionary<string, NameEntry>? Names { get; set; }
    }

    private readonly record struct NameEntry(int Order, LookupRangeDefinition Range, RangeAlias? Alias);

    private sealed class RangeAlias(string name, int order, NameScope? scope, string? basis, DefinedOffsetAnchor target)
    {
        public string Name { get; } = name;
        public int Order { get; } = order;
        public NameScope? Scope { get; } = scope;
        public string? Basis { get; } = basis;
        public DefinedOffsetAnchor Target { get; } = target;
        public bool Visited { get; set; }
        public bool Used { get; set; }
        public LookupRangeDefinition Range { get; set; }
    }

    private readonly Dictionary<string, NameEntry> global = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, NameScope> local = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RangeAlias> aliases = [];
    private readonly List<(int? Scope, string Name)> usedAliases = [];
    private readonly Dictionary<(string Worksheet, string Target), WorkbookRangeAlias> workbookRanges = [];
    private IMemoryReservation? reservation;
    private long bytes;
    private int nameOrder;

    public IEnumerable<WorkbookRangeAlias> WorkbookRanges => workbookRanges.Values;
    public IEnumerable<(int? Scope, string Name)> UsedAliases => usedAliases;

    public void RecordWorksheet(string sheet)
    {
        if (local.ContainsKey(sheet)) { return; }
        Retain(160 + 2L * sheet.Length);
        local.Add(sheet, new(local.Count));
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
            DefinedOffsetAnchor? target = null;
            string? basis = null;
            if (xml.Is(Table, "named-expression") && reader.GetAttribute("expression", Table) is { } expression)
            {
                var (uri, start) = OpenFormula.NamedFormulaHeader(expression, reader, context.CancellationToken);
                if (uri == OpenFormula.Namespace)
                {
                    (range, target) = OpenFormula.LookupNamedExpression(expression, start, context.CancellationToken);
                    if (target is { Sheet: null } && sheet is not null && reader.GetAttribute("base-cell-address", Table) is { } origin)
                    {
                        basis = OpenFormula.ReadNameAliasBasis(origin);
                        if (basis is null) { target = null; }
                    }
                }
            }
            Record(sheet, name, range, target, basis);
        }
    }

    public void RecordDatabaseRange(string name, FilterArea area)
    {
        if (!OpenFormula.IsName(name)) { return; }
        var bounds = new LookupRangeBounds(area.Bottom - area.Top + 1, area.Right - area.Left + 1, area.Top, area.Left);
        Record(null, name, new(bounds, false), null, null);
    }

    public void ResolveAliases()
    {
        // A name can point to at most one other definition. Walk each link once
        // and leave a cycle without fixed geometry.
        List<RangeAlias> path = [];
        foreach (var root in aliases)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (root.Visited) { continue; }
            var alias = root;
            while (!alias.Visited)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                alias.Visited = true;
                path.Add(alias);
                var target = AliasTarget(alias);
                if (target.Alias is not { } targetAlias)
                {
                    alias.Range = target.Range;
                    break;
                }
                alias = targetAlias;
            }
            foreach (var visited in path)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                visited.Range = alias.Range;
            }
            path.Clear();
        }
    }

    private NameEntry AliasTarget(RangeAlias alias)
    {
        var target = alias.Target;
        var hasGlobal = global.TryGetValue(target.Name, out var workbook);
        if (target.Sheet is { } sheet)
        {
            if (!local.TryGetValue(sheet, out var scope)) { return default; }
            return scope.Names?.TryGetValue(target.Name, out var qualified) == true ? qualified : workbook;
        }
        var basis = alias.Scope;
        if (alias.Basis is { } address && !local.TryGetValue(address, out basis)) { return default; }
        if (alias.Scope is { } owner && basis is not null && basis.Names?.TryGetValue(target.Name, out var scoped) == true
            && OpenFormula.PreferLocalName(owner.Index, basis.Index, alias.Order, scoped.Order, hasGlobal)) { return scoped; }
        return workbook;
    }

    public (int Rows, int Columns)? Resolve(string native, string? caller)
        => ResolveBounds(native, caller) is { } bounds ? (bounds.Rows, bounds.Columns) : null;

    public LookupRangeBounds? ResolveBounds(string native, string? caller)
        => ResolveRange(native, caller).Bounds;

    public bool SpansWorksheets(string native, string? caller)
        => ResolveRange(native, caller).SpansWorksheets;

    public bool IsScalarDatabaseResult(string native, string? caller)
        => ResolveRange(native, caller).ScalarDatabaseResult;

    public bool IsComputedOffset(string native, string? caller)
        => ResolveRange(native, caller).ComputedOffset;

    public (string Reference, LookupRangeBounds? Bounds)? BindMatchingRange(string native, string? caller,
        bool bindWorkbookScope, bool qualifyLocal, bool allowComputedOffset)
    {
        var direct = ResolveRange(native, caller);
        if (CanBind(direct))
        {
            // Inside a defined formula, Excel can rebind an unqualified local name on recalculation.
            if (qualifyLocal && caller is not null && !native.Contains('!')
                && local.TryGetValue(caller, out var owner) && owner.Names?.ContainsKey(native) == true)
            { native = OpenFormula.QuoteSheet(caller) + "!" + native; }
            return (native, direct.Bounds);
        }
        if (!bindWorkbookScope) { return null; }
        var split = native.LastIndexOf('!');
        if (split < 0) { return null; }
        var (sheet, target) = QualifiedName(native, split);
        if (!local.TryGetValue(sheet, out var names) || names.Names?.ContainsKey(target) == true
            || !global.TryGetValue(target, out var range)) { return null; }
        var definition = Use(range);
        if (!CanBind(definition)) { return null; }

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
        return (native[..(split + 1)] + alias.Name, definition.Bounds);

        bool CanBind(LookupRangeDefinition candidate)
            => candidate.Bounds.HasValue || allowComputedOffset && candidate.ComputedOffset;
    }

    private LookupRangeDefinition ResolveRange(string native, string? caller)
    {
        var split = native.LastIndexOf('!');
        if (split >= 0)
        {
            var (sheet, name) = QualifiedName(native, split);
            return local.TryGetValue(sheet, out var qualified) && qualified.Names is { } names ? Use(names.GetValueOrDefault(name)) : default;
        }
        if (caller is not null && local.TryGetValue(caller, out var scoped) && scoped.Names?.TryGetValue(native, out var range) == true)
        { return Use(range); }
        return Use(global.GetValueOrDefault(native));
    }

    private LookupRangeDefinition Use(NameEntry name)
    {
        if (name.Alias is not { } alias) { return name.Range; }
        if (alias.Range != default && !alias.Used)
        {
            Retain(64);
            usedAliases.Add((alias.Scope?.Index, alias.Name));
            alias.Used = true;
        }
        return alias.Range;
    }

    // The formula reader writes one quoted sheet qualifier. The name itself has no separator.
    private static (string Sheet, string Name) QualifiedName(string native, int split)
        => (native[1..(split - 1)].Replace("''", "'", StringComparison.Ordinal), native[(split + 1)..]);

    private void Record(string? sheet, string name, LookupRangeDefinition range, DefinedOffsetAnchor? target, string? basis)
    {
        var names = global;
        NameScope? scope = null;
        if (sheet is not null)
        {
            scope = local[sheet];
            if (scope.Names is null)
            {
                Retain(352);
                scope.Names = new(StringComparer.OrdinalIgnoreCase);
            }
            names = scope.Names;
        }
        if (names.ContainsKey(name)) { return; } // The main parser diagnoses duplicate declarations.
        Retain(160 + 2L * name.Length);
        RangeAlias? alias = null;
        if (target is { } reference)
        {
            Retain(320 + 2L * (reference.Name.Length + (reference.Sheet?.Length ?? 0) + (basis?.Length ?? 0)));
            alias = new(name, nameOrder, scope, basis, reference);
            aliases.Add(alias);
        }
        // Expressions without fixed bounds still take precedence over a name in an outer scope or a database range.
        names.Add(name, new(nameOrder++, range, alias));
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
