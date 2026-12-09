using System.Globalization;
using System.Xml;

namespace Lokad.OdsOox;

internal readonly record struct LookupRangeBounds(int Rows, int Columns, int Top, int Left);
internal readonly record struct LookupRangeDefinition(LookupRangeBounds? Bounds, bool SpansWorksheets)
{
    public bool ScalarDatabaseResult { get; init; }
    public bool ComputedReference { get; init; }
}
internal readonly record struct NamedValidationRange(string Name, long Cells, bool LocalProjectionBox, string? Scope,
    string? FixedSourceSheet, bool WorksheetAlias)
{
    public bool ChainedWorkbookAlias { get; init; }
    public bool Vector { get; init; }
}
internal readonly record struct WorkbookRangeAlias(string Worksheet, string Name, string Target);

internal sealed class LookupRangeNames(IMemoryBudget budget, ConversionContext context, bool calcProducer) : IDisposable
{
    private const string Table = OdfPackage.Table;
    public const int MaximumHiddenValidationAliasHops = 64;
    private const int MaximumScopedValidationAliasHops = 3;
    private sealed class NameScope(int index, string name)
    {
        public int Index { get; } = index;
        public string Name { get; } = name;
        public Dictionary<string, NameEntry>? Names { get; set; }
    }

    private enum OrdinaryNameUse : byte { None, DirectListConsumer, Other }

    private readonly record struct NameEntry(int Order, string Name, LookupRangeDefinition Range, RangeDependency? Dependency, string? FixedRangeSheet)
    {
        public OrdinaryNameUse OrdinaryUse { get; init; }
    }

    private sealed class RangeDependency(string name, int order, NameScope? scope, string? basis,
        IReadOnlyList<DefinedOffsetAnchor> targets, bool selector)
    {
        public string Name { get; } = name;
        public int Order { get; } = order;
        public NameScope? Scope { get; } = scope;
        public string? Basis { get; } = basis;
        public IReadOnlyList<DefinedOffsetAnchor> Targets { get; } = targets;
        public bool Selector { get; } = selector;
        public bool Visiting { get; set; }
        public bool Resolved { get; set; }
        public bool Used { get; set; }
        public LookupRangeDefinition Range { get; set; }
    }

    private readonly Dictionary<string, NameEntry> global = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, NameScope> local = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RangeDependency> dependencies = [];
    private readonly List<(int? Scope, string Name)> usedAliases = [];
    private readonly Dictionary<(string Worksheet, string Target), WorkbookRangeAlias> workbookRanges = [];
    private Dictionary<string, bool>? localNameShadows;
    private bool hasLocalNames;
    private IMemoryReservation? reservation;
    private long bytes;
    private int nameOrder;

    public IEnumerable<WorkbookRangeAlias> WorkbookRanges => workbookRanges.Values;
    public IEnumerable<(int? Scope, string Name)> UsedAliases => usedAliases;
    public string? FirstWorksheet { get; private set; }

    public bool ContainsWorksheet(string name) => local.ContainsKey(name);

    public bool AcceptsDeclaredName(string name) => OpenFormula.IsName(name, calcProducer);

    public bool HasCalcName(string name, string? sheet)
        => calcProducer && (global.ContainsKey(name)
            || sheet is not null && local.TryGetValue(sheet, out var owner) && owner.Names?.ContainsKey(name) == true);

    public void ObserveOrdinaryName(string name, string? scope, bool directListConsumer, bool rebaseLocalAlias)
    {
        if (local.Count < 2) { return; }
        var hasWorkbookName = global.TryGetValue(name, out var workbook);
        if (!rebaseLocalAlias && (!hasWorkbookName || workbook.OrdinaryUse == OrdinaryNameUse.Other)) { return; }
        if (scope is not null && local.TryGetValue(scope, out var owner) && owner.Names is { } entries
            && entries.TryGetValue(name, out var shadow))
        {
            // Excel can resolve an unqualified local alias body against the workbook shadow.
            if (rebaseLocalAlias && shadow.Dependency is { Selector: false, Used: false, Targets: [{ Sheet: null } anchor] } dependency
                && global.ContainsKey(anchor.Name) && entries.TryGetValue(anchor.Name, out var target)
                && target.Order < shadow.Order && target.Range.Bounds is { Rows: > 1, Columns: > 1 }
                && target.FixedRangeSheet is { } sourceSheet
                && !StringComparer.OrdinalIgnoreCase.Equals(sourceSheet, owner.Name)
                && DependencyTarget(dependency, anchor).Order == target.Order)
            { Use(shadow); }
            if (hasWorkbookName && workbook.OrdinaryUse != OrdinaryNameUse.Other && shadow.OrdinaryUse == OrdinaryNameUse.None)
            { entries[name] = shadow with { OrdinaryUse = OrdinaryNameUse.Other }; }
            return;
        }
        if (!hasWorkbookName || workbook.OrdinaryUse == OrdinaryNameUse.Other) { return; }
        var use = directListConsumer ? OrdinaryNameUse.DirectListConsumer : OrdinaryNameUse.Other;
        if (workbook.OrdinaryUse != use) { global[name] = workbook with { OrdinaryUse = use }; }
    }

    public bool OrdinaryNameBlocksHorizontalList(string name, bool shared)
        => global.TryGetValue(name, out var workbook)
            && (workbook.OrdinaryUse == OrdinaryNameUse.Other || !shared && workbook.OrdinaryUse == OrdinaryNameUse.DirectListConsumer);

    public IEnumerable<(int Scope, string Name)> ObservedLocalNameReferences()
    {
        foreach (var scope in local.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (scope.Names is not { } entries) { continue; }
            foreach (var entry in entries.Values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (entry.OrdinaryUse != OrdinaryNameUse.None) { yield return (scope.Index, entry.Name); }
            }
        }
    }

    public string? CanonicalWorksheetName(string name) => local.TryGetValue(name, out var scope) ? scope.Name : null;

    public void RecordWorksheet(string sheet)
    {
        if (local.ContainsKey(sheet)) { return; }
        Retain(160 + 2L * sheet.Length);
        FirstWorksheet ??= sheet;
        local.Add(sheet, new(local.Count, sheet));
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
            if (name is null || !AcceptsDeclaredName(name)) { continue; }
            string? fixedRangeSheet = null;
            var range = xml.Is(Table, "named-range") && reader.GetAttribute("cell-range-address", Table) is { } address
                ? OpenFormula.FixedLookupRange(address, out fixedRangeSheet) : default;
            DefinedOffsetAnchor? target = null;
            (string Source, int Start)? candidate = null;
            if (xml.Is(Table, "named-expression") && reader.GetAttribute("expression", Table) is { } expression)
            {
                var (uri, start) = OpenFormula.NamedFormulaHeader(expression, reader, context.CancellationToken);
                if (uri == OpenFormula.Namespace)
                {
                    bool selector;
                    (range, target, selector) = OpenFormula.LookupNamedExpression(expression, start, calcProducer, context.CancellationToken);
                    if (selector) { candidate = (expression, start); }
                }
            }
            using var scratch = candidate is { } source ? context.Reserve(budget, 4096 + 32L * source.Source.Length) : null;
            var branches = candidate is { } selection
                ? OpenFormula.NamedReferenceSelector(selection.Source, selection.Start, calcProducer, context.CancellationToken) : null;
            string? basis = null;
            if ((sheet is not null && target is { Sheet: null } || branches?.Any(static branch => branch.Sheet is null) == true)
                && reader.GetAttribute("base-cell-address", Table) is { } origin)
            {
                basis = OpenFormula.ReadNameAliasBasis(origin);
                if (basis is null) { target = null; branches = null; }
            }
            if (range.Bounds is not { Rows: > 0, Columns: > 0 })
            { fixedRangeSheet = null; }
            Record(sheet, name, range, target, basis, branches, fixedRangeSheet);
        }
    }

    public void RecordDatabaseRange(string name, FilterArea area)
    {
        if (!OpenFormula.IsName(name)) { return; }
        var bounds = new LookupRangeBounds(area.Bottom - area.Top + 1, area.Right - area.Left + 1, area.Top, area.Left);
        Record(null, name, new(bounds, false), null, null, null, null);
    }

    public void ResolveDependencies()
    {
        // Check all branches of a selector and leave cycles without range geometry.
        List<(RangeDependency Definition, int Position)> path = [];
        foreach (var root in dependencies)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (root.Resolved) { continue; }
            Push(root);
            while (path.Count != 0)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var (definition, position) = path[^1];
                if (position == definition.Targets.Count)
                {
                    Complete(definition, new() { ComputedReference = true });
                    continue;
                }
                var target = DependencyTarget(definition, definition.Targets[position]);
                if (target.Dependency is { Resolved: false } child)
                {
                    if (child.Visiting) { Complete(definition, default); }
                    else { Push(child); }
                    continue;
                }
                var range = target.Dependency?.Range ?? target.Range;
                if (!definition.Selector || !CanBind(range, allowComputedReference: true))
                { Complete(definition, definition.Selector ? default : range); }
                else { path[^1] = (definition, position + 1); }
            }
        }

        void Push(RangeDependency dependency)
        {
            dependency.Visiting = true;
            path.Add((dependency, 0));
        }

        void Complete(RangeDependency dependency, LookupRangeDefinition range)
        {
            dependency.Range = range;
            dependency.Visiting = false;
            dependency.Resolved = true;
            path.RemoveAt(path.Count - 1);
        }
    }

    private NameEntry DependencyTarget(RangeDependency definition, DefinedOffsetAnchor target)
    {
        var hasGlobal = global.TryGetValue(target.Name, out var workbook);
        if (target.Sheet is { } sheet)
        {
            if (!local.TryGetValue(sheet, out var scope)) { return default; }
            return scope.Names?.TryGetValue(target.Name, out var qualified) == true ? qualified : workbook;
        }
        var basis = definition.Scope;
        if (definition.Basis is { } address && !local.TryGetValue(address, out basis)) { return default; }
        if (definition.Selector && basis is null && FirstWorksheet is { } first) { basis = local[first]; }
        if (basis is not null && basis.Names?.TryGetValue(target.Name, out var scoped) == true
            && OpenFormula.PreferLocalName(definition.Scope?.Index, basis.Index, definition.Order, scoped.Order, hasGlobal, definition.Selector))
        { return scoped; }
        return workbook;
    }

    public bool IsReferenceSelector(string name, string? sheet)
        => SelectorDependency(name, sheet) is { Selector: true, Range.ComputedReference: true };

    public bool SelectorReadsFixedCell(string selector, string? sheet, DefinedOffsetAnchor anchor)
    {
        if (SelectorDependency(selector, sheet) is not { } definition) { return false; }
        var target = DependencyTarget(definition, anchor);
        return (target.Dependency?.Range ?? target.Range).Bounds is { Rows: 1, Columns: 1 };
    }

    private RangeDependency? SelectorDependency(string name, string? sheet)
    {
        var entries = sheet is null ? global : local.GetValueOrDefault(sheet)?.Names;
        return entries?.GetValueOrDefault(name).Dependency;
    }

    public bool BindSortedValidationCell(string name, string? caller, out bool worksheetLocal)
    {
        worksheetLocal = false;
        if (caller is not null && local.TryGetValue(caller, out var scope)
            && scope.Names is { } names && names.TryGetValue(name, out var scoped))
        {
            worksheetLocal = true;
            if (ResolveScopedValidationAliases(scoped, names, MaximumScopedValidationAliasHops, null) is not { } entry
                || !IsFixedCell(entry.Source)) { return false; }
            Use(scoped);
            return true;
        }

        return global.TryGetValue(name, out var binding) && !HasLocalName(name)
            && ResolveWorkbookValidationAliases(binding, MaximumHiddenValidationAliasHops) is { } alias
            && IsFixedCell(alias.Source)
            && !HasShadowedWorkbookValidationAlias(binding, alias.Hops, firstHop: 1);

        bool IsFixedCell(NameEntry entry) => entry.FixedRangeSheet is { } sheet
            && entry.Range.Bounds is { Rows: 1, Columns: 1 } && ContainsWorksheet(sheet);
    }

    public bool IsUnshadowedFixedValidationVector(string name, string? caller)
    {
        if (!global.TryGetValue(name, out var binding) || HasLocalName(name)) { return false; }
        if (binding.FixedRangeSheet is { } sheet)
        {
            return binding.Range.Bounds is ({ Rows: 1 } or { Columns: 1 }) && ContainsWorksheet(sheet);
        }
        return caller is not null
            && ResolveWorkbookValidationAliases(binding, maximumHops: 1) is { Hops: 1 } alias
            && ForeignFixedValidationVector(alias.Source, caller).HasValue
            && !HasShadowedWorkbookValidationAlias(binding, alias.Hops, firstHop: 1);
    }

    private (string Sheet, LookupRangeBounds Bounds)? ForeignFixedValidationVector(NameEntry source, string caller)
    {
        if (source.FixedRangeSheet is not { } sheet
            || string.Equals(sheet, caller, StringComparison.OrdinalIgnoreCase)
            || source.Range.Bounds is not { } bounds
            || bounds is not ({ Rows: 1, Columns: > 1 } or { Rows: > 1, Columns: 1 })
            || !ContainsWorksheet(sheet)) { return null; }
        return (sheet, bounds);
    }

    public NamedValidationRange? FixedValidationRange(string name, string? caller, int workbookAliasDepth,
        bool allowForeignVector)
    {
        var vectorCaller = allowForeignVector ? caller : null;
        caller ??= FirstWorksheet;
        if (caller is null) { return null; }
        local.TryGetValue(caller, out var scope);
        if (scope?.Names is { } scopedNames && scopedNames.TryGetValue(name, out var scoped))
        {
            var maximumHops = vectorCaller is null ? 1 : MaximumScopedValidationAliasHops;
            if (ResolveScopedValidationAliases(scoped, scopedNames, maximumHops, vectorCaller) is not { } entry) { return null; }
            var (resolved, scopedHops) = entry;
            if (vectorCaller is not null && ForeignFixedValidationVector(resolved, vectorCaller) is { } scopedVector)
            { return ValidationVector(scoped.Name, scopedVector, scope.Name); }
            return scopedHops <= 1 ? ValidationRectangle(scoped, resolved, scope.Name) : null;
        }
        if (scope is null && vectorCaller is null || !global.TryGetValue(name, out var binding)
            || ResolveWorkbookValidationAliases(binding, workbookAliasDepth) is not { } aliases) { return null; }

        var (source, hops) = aliases;
        if (vectorCaller is not null && ForeignFixedValidationVector(source, vectorCaller) is { } vector)
        {
            return HasLocalName(binding.Name) || HasShadowedWorkbookValidationAlias(binding, hops, firstHop: 1)
                ? null : ValidationVector(binding.Name, vector, null);
        }

        if (scope is null) { return null; }
        if (hops > 0)
        {
            if (source.FixedRangeSheet is not { } sheet || source.Range.Bounds is not { Rows: > 1, Columns: > 1 })
            { return null; }
            if (hops > 1 && (string.Equals(sheet, scope.Name, StringComparison.OrdinalIgnoreCase)
                || HasLocalName(binding.Name)
                || HasShadowedWorkbookValidationAlias(binding, hops, firstHop: 2))) { return null; }
            if (HasLocalName(UnqualifiedAliasTarget(binding)!)) { return null; }
        }
        return ValidationRectangle(binding, source, null) is { } rectangle
            ? rectangle with { ChainedWorkbookAlias = hops > 1 }
            : null;

        static NamedValidationRange ValidationVector(string name, (string Sheet, LookupRangeBounds Bounds) vector, string? scope)
            => new(name, (long)vector.Bounds.Rows * vector.Bounds.Columns, LocalProjectionBox: false, Scope: scope,
                FixedSourceSheet: vector.Sheet, WorksheetAlias: false) { Vector = true };
    }

    private (NameEntry Source, int Hops)? ResolveScopedValidationAliases(NameEntry binding,
        Dictionary<string, NameEntry> names, int maximumHops, string? vectorCaller)
    {
        var source = binding;
        var hops = 0;
        while (source.Dependency is { Selector: false, Targets: [var anchor] } dependency)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (hops == maximumHops) { return null; }
            // Follow the authored lookup rather than assuming an identically
            // named workbook or peer-sheet definition has the same owner.
            source = DependencyTarget(dependency, anchor);
            hops++;
            if (names.TryGetValue(anchor.Name, out var localTarget) && source.Order == localTarget.Order) { continue; }
            if (vectorCaller is not null && anchor.Sheet is null
                && global.TryGetValue(anchor.Name, out var workbookTarget) && source.Order == workbookTarget.Order
                && !HasLocalName(anchor.Name) && ForeignFixedValidationVector(workbookTarget, vectorCaller) is not null)
            { return (workbookTarget, hops); }
            return null;
        }
        return (source, hops);
    }

    private (NameEntry Source, int Hops)? ResolveWorkbookValidationAliases(NameEntry binding, int maximumHops)
    {
        var source = binding;
        var hops = 0;
        while ((hops == 0 || source.FixedRangeSheet is null) && UnqualifiedAliasTarget(source) is { } target)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (hops == maximumHops || !global.TryGetValue(target, out source)) { return null; }
            hops++;
        }
        return (source, hops);
    }

    private bool HasShadowedWorkbookValidationAlias(NameEntry entry, int hops, int firstHop)
    {
        if (!hasLocalNames) { return false; }
        for (var hop = 1; hop <= hops; hop++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var target = UnqualifiedAliasTarget(entry)!;
            if (hop >= firstHop && HasLocalName(target)) { return true; }
            entry = global[target];
        }
        return false;
    }

    private static string? UnqualifiedAliasTarget(NameEntry entry)
        => entry.Dependency is { Selector: false, Targets: [{ Sheet: null } alias] } ? alias.Name : null;

    public void UseFixedValidationAlias(NamedValidationRange rectangle)
    {
        if (rectangle.Scope is { } scope && local[scope].Names?.TryGetValue(rectangle.Name, out var binding) == true)
        {
            // Qualify the alias body through the existing defined-name rebasing
            // pass. An unqualified body can bind elsewhere from the helper sheet.
            Use(binding);
        }
    }

    private NamedValidationRange? ValidationRectangle(NameEntry binding, NameEntry source, string? scope)
    {
        // Keep the authored binding so edits to independent names remain independent.
        if (source.FixedRangeSheet is not { } sheet || !ContainsWorksheet(sheet)
            || source.Range.Bounds is not { Rows: > 1, Columns: > 1 } bounds) { return null; }
        var localProjectionBox = scope is null && HasLocalName(binding.Name);
        var fixedSourceSheet = localProjectionBox ? null : sheet;
        return new(binding.Name, (long)bounds.Rows * bounds.Columns, localProjectionBox, scope, fixedSourceSheet,
            WorksheetAlias: scope is not null && binding.Order != source.Order);
    }

    private bool HasLocalName(string target)
    {
        if (!hasLocalNames) { return false; }
        var shadowed = false;
        if (localNameShadows?.TryGetValue(target, out shadowed) == true) { return shadowed; }
        foreach (var sheet in local.Values)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (sheet.Names?.ContainsKey(target) == true) { shadowed = true; break; }
        }
        Retain(96 + 2L * target.Length);
        (localNameShadows ??= new(StringComparer.OrdinalIgnoreCase)).Add(target, shadowed);
        return shadowed;
    }

    public bool IsVisibleFixedWorkbookColumn(string name, string? caller)
    {
        if (!global.TryGetValue(name, out var entry) || entry.FixedRangeSheet is not { } sheet
            || entry.Range is not { Bounds: { Rows: > 1, Columns: 1 }, SpansWorksheets: false } || !ContainsWorksheet(sheet))
        { return false; }
        return caller is null || !local.TryGetValue(caller, out var scope) || scope.Names?.ContainsKey(name) != true;
    }

    public (int Rows, int Columns)? Resolve(string native, string? caller)
        => ResolveBounds(native, caller) is { } bounds ? (bounds.Rows, bounds.Columns) : null;

    public LookupRangeBounds? ResolveBounds(string native, string? caller)
        => ResolveRange(native, caller).Bounds;

    public bool SpansWorksheets(string native, string? caller)
        => ResolveRange(native, caller).SpansWorksheets;

    public bool IsScalarDatabaseResult(string native, string? caller)
        => ResolveRange(native, caller).ScalarDatabaseResult;

    public bool IsComputedReference(string native, string? caller)
        => ResolveRange(native, caller).ComputedReference;

    public (string Reference, LookupRangeBounds? Bounds)? BindMatchingRange(string native, string? caller,
        bool bindWorkbookScope, bool qualifyLocal, bool allowComputedReference)
    {
        var direct = ResolveRange(native, caller);
        if (CanBind(direct, allowComputedReference))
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
        if (!CanBind(definition, allowComputedReference)) { return null; }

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
    }

    private static bool CanBind(LookupRangeDefinition candidate, bool allowComputedReference)
        => candidate.Bounds.HasValue || allowComputedReference && candidate.ComputedReference;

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
        if (name.Dependency is not { } dependency) { return name.Range; }
        if (!dependency.Selector && dependency.Range != default && !dependency.Used)
        {
            Retain(64);
            usedAliases.Add((dependency.Scope?.Index, dependency.Name));
            dependency.Used = true;
        }
        return dependency.Range;
    }

    // The formula reader writes one quoted sheet qualifier. The name itself has no separator.
    private static (string Sheet, string Name) QualifiedName(string native, int split)
        => (native[1..(split - 1)].Replace("''", "'", StringComparison.Ordinal), native[(split + 1)..]);

    private void Record(string? sheet, string name, LookupRangeDefinition range, DefinedOffsetAnchor? target, string? basis,
        IReadOnlyList<DefinedOffsetAnchor>? selector, string? fixedRangeSheet)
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
                hasLocalNames = true;
            }
            names = scope.Names;
        }
        if (names.ContainsKey(name)) { return; } // The main parser diagnoses duplicate declarations.
        var fixedSheetLength = fixedRangeSheet?.Length ?? 0;
        if (range.Bounds is { Rows: 1 } or { Columns: 1 } && fixedRangeSheet is { } sourceSheet
            && local.TryGetValue(sourceSheet, out var owner))
        {
            // Fixed workbook vectors can refer to an already admitted worksheet name.
            fixedRangeSheet = owner.Name;
            fixedSheetLength = 0;
        }
        Retain(160 + 2L * (name.Length + (long)fixedSheetLength));
        RangeDependency? dependency = null;
        if (target is not null || selector is not null)
        {
            Retain(320 + 2L * (basis?.Length ?? 0));
            if (selector is not null)
            {
                foreach (var branch in selector)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    Retain(32 + 2L * (branch.Name.Length + (branch.Sheet?.Length ?? 0)));
                }
            }
            else if (target is { } anchor) { Retain(2L * (anchor.Name.Length + (anchor.Sheet?.Length ?? 0))); }
            dependency = new(name, nameOrder, scope, basis, selector ?? [target.GetValueOrDefault()], selector is not null);
            dependencies.Add(dependency);
        }
        // Expressions without fixed bounds still take precedence over a name in an outer scope or a database range.
        names.Add(name, new(nameOrder++, name, range, dependency, fixedRangeSheet));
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
