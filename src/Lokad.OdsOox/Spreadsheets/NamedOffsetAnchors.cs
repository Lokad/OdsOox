using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class SpreadsheetFormulas
{
    public const string OffsetAnchorSheetPrefix = "_OdsOoxNameScope";
    public const string NamedSelectorSheetPrefix = "_OdsOoxOrdinals";
    private const string OmittedDependency = "An OFFSET anchor depends on an omitted defined expression.";
    private readonly record struct AuthoredName(int Order, int? Definition);
    private readonly record struct PendingNameAlias(DefinedOffsetAnchor Target, string? BaseAddress, int Order);
    private readonly record struct PendingOffsetDefinition(int Index, int Order, int? Owner, string? Basis,
        IReadOnlyList<DefinedOffsetAnchor> Anchors, IReadOnlyList<DefinedOffsetRange> Ranges, IReadOnlyList<DefinedFormula> ScalarBindings, bool ReferenceSelector);
    private readonly record struct OffsetNameBinding(int? Definition, string? Unresolved);
    private List<PendingOffsetDefinition>? pendingOffsetDefinitions;
    private readonly List<DefinedFormula> offsetAnchorAliases = [];
    private readonly List<DefinedFormula> namedSelectorBindings = [];
    public IReadOnlyList<DefinedFormula> OffsetAnchorAliases => offsetAnchorAliases;
    public IReadOnlyList<DefinedFormula> NamedSelectorBindings => namedSelectorBindings;

    private bool RetainOffsetReferences(IReadOnlyList<DefinedOffsetAnchor> anchors, IReadOnlyList<DefinedOffsetRange> ranges,
        IReadOnlyList<DefinedFormula> scalarBindings, string? basis, int? owner, int order, bool referenceSelector)
    {
        if (anchors.Count == 0 && ranges.Count == 0 && scalarBindings.Count == 0) { return true; }
        string? basisSheet = null;
        if ((owner is not null || referenceSelector) && anchors.Any(static anchor => anchor.Sheet is null) && !TryValidationBase(basis, out basisSheet))
        { return false; }
        foreach (var anchor in anchors)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            // Anchor storage, resolution maps, reverse dependency edges and work-list overlap.
            strings = checked(strings + 384L + (anchor.Name.Length + (long)(anchor.Sheet?.Length ?? 0)) * 8);
        }
        foreach (var reference in ranges)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            strings = checked(strings + 128L + (reference.Expression.Length + (long)(reference.Range.Sheet?.Length ?? 0)) * 4);
        }
        foreach (var binding in scalarBindings)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            strings = checked(strings + 128L + (binding.Name.Length + (long)binding.Expression.Length) * 4);
        }
        Admit();
        (pendingOffsetDefinitions ??= []).Add(new(definitions.Count, order, owner, basisSheet, anchors, ranges, scalarBindings, referenceSelector));
        return true;
    }

    public int? BindNameReferences(int authoredSheets, IEnumerable<(int Scope, string Name)> listNames,
        IEnumerable<ValidationNameUse> directNames)
    {
        using var roots = listNames.Select(name => ((int?)name.Scope, name.Name)).Concat(lookupNames.UsedAliases).GetEnumerator();
        var haveRoots = (relativeNameRanges is not null || nameAliases is not null || pendingOffsetDefinitions is not null) && roots.MoveNext();
        IReadOnlyList<PendingOffsetDefinition> pending = pendingOffsetDefinitions ?? [];
        if (pending.Count == 0 && !haveRoots)
        {
            BindWorkbookListNames(null, null, null);
            return null;
        }

        Dictionary<string, HashSet<int>> localScopes = [];
        foreach (var definition in pending)
        {
            foreach (var anchor in definition.Anchors)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                TrackShadows(anchor.Name);
            }
        }
        if (haveRoots && nameAliases is not null)
        {
            foreach (var alias in nameAliases.Values)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                TrackShadows(alias.Target.Name);
            }
        }
        foreach (var key in names.Keys)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (key.Sheet is int sheet && localScopes.TryGetValue(key.Name, out var scopes)) { scopes.Add(sheet); }
        }

        Dictionary<int, string> omitted = [];
        Dictionary<int, List<int>> dependents = [];
        Dictionary<int, OffsetNameBinding[]> bindings = [];
        foreach (var definition in pending)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var basis = definition.Basis is { } sheet ? sheets.IndexOfSheet(sheet) : definition.Owner;
            var resolved = new OffsetNameBinding[definition.Anchors.Count];
            bindings.Add(definition.Index, resolved);
            for (var operand = 0; operand < definition.Anchors.Count; operand++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (BindAnchor(definition, definition.Anchors[operand], basis) is not { } binding) { break; }
                resolved[operand] = binding;
                if (binding.Definition is not int target) { continue; }
                if (!dependents.TryGetValue(target, out var callers)) { dependents.Add(target, callers = []); }
                callers.Add(definition.Index);
            }
        }

        // Each invalid dependency is visited once. Cycles with all operands present
        // retain their native circular-reference behavior.
        var queue = new Queue<int>(omitted.Keys);
        while (queue.TryDequeue(out var missing))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!dependents.TryGetValue(missing, out var callers)) { continue; }
            foreach (var caller in callers)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (omitted.TryAdd(caller, OmittedDependency))
                { queue.Enqueue(caller); }
            }
        }

        int? auxiliarySheet = null;
        Dictionary<string, string> aliases = [];
        var referencedNames = haveRoots ? RebaseReferencedNames() : null;
        BindWorkbookListNames(referencedNames, bindings.Values, omitted);
        foreach (var definition in pending)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var formula = definitions[definition.Index];
            if (omitted.TryGetValue(definition.Index, out var message))
            {
                var part = context.Part; var sheet = context.Sheet; var cell = context.Cell;
                try
                {
                    context.Part = "content.xml";
                    context.Sheet = formula.Sheet is int owner ? sheets.Names[owner] : null;
                    context.Cell = null;
                    context.Unsupported($"Defined name '{formula.Name}' is omitted. {message}");
                }
                finally { context.Part = part; context.Sheet = sheet; context.Cell = cell; }
                continue;
            }

            var operands = bindings[definition.Index];
            var rebaseRanges = referencedNames?.Contains(definition.Index) == true;
            var canCompact = !rebaseRanges && definition.Ranges.Any(static range => range.CallerIndirect);
            var expression = ResolveReferences(formula.Expression, "A bound named reference exceeds the XLSX formula-length bound.");
            if (definition.Ranges.Count != 0) { compiler.CheckNesting(expression, "Named OFFSET", 0); }
            strings = checked(strings + expression.Length * 4L);
            Admit();
            definitions[definition.Index] = formula with { Expression = expression };
            foreach (var binding in definition.ScalarBindings)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var value = ResolveReferences(binding.Expression, "A bound named selector position exceeds the XLSX formula-length bound.");
                compiler.CheckNesting(value, "Named selector position", 0);
                strings = checked(strings + value.Length * 4L);
                Admit();
                namedSelectorBindings.Add(binding with { Expression = value });
            }

            string ResolveReferences(string value, string limit)
                => OpenFormula.ReplaceOffsetReferences(value, context, limit, operand => Resolve(operand, compact: false),
                    canCompact ? operand => Resolve(operand, compact: true) : null)
                    ?? throw new InvalidOperationException("A named reference was not bound.");

            string Resolve(int operand, bool compact)
            {
                if (operand >= 0) { return Reference(operands[operand]); }
                var range = definition.Ranges[~operand];
                if (rebaseRanges) { return RenderRange(formula, range.Range); }
                return OpenFormula.BindNamedOffsetRange(range, definition.ReferenceSelector, compact, UsesR1C1StringReferences);
            }
        }
        if (omitted.Count != 0)
        {
            var write = 0;
            for (var read = 0; read < definitions.Count; read++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (!omitted.ContainsKey(read)) { definitions[write++] = definitions[read]; }
            }
            definitions.RemoveRange(write, definitions.Count - write);
        }
        return auxiliarySheet;

        void BindWorkbookListNames(HashSet<int>? rebasedNames, IEnumerable<OffsetNameBinding[]>? computedBindings,
            Dictionary<int, string>? omittedNames)
        {
            if (relativeNameRanges is null) { return; }
            Dictionary<int, (int SourceSheet, int Recipient, int SecondRecipient)>? horizontalUses = null;
            IMemoryReservation? useMemory = null;
            try
            {
                foreach (var use in directNames)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var key = use.Name.ToUpperInvariant();
                    if (use.Scope < 0 || use.Scope >= authoredSheets
                        || !names.TryGetValue((null, key), out var binding) || binding.Definition is not int index
                        || rebasedNames?.Contains(index) == true || !relativeNameRanges.TryGetValue(index, out var range)
                        || range.Sheet is not { } fixedSheet || !range.UsesRangeSyntax)
                    { continue; }

                    var hasLocal = names.TryGetValue((use.Scope, key), out var local);
                    if (hasLocal && local.Definition is int localDefinition && omittedNames?.ContainsKey(localDefinition) != true) { continue; }
                    var sourceSheet = sheets.IndexOfSheet(fixedSheet);
                    if (sourceSheet < 0 || sourceSheet >= authoredSheets) { continue; }
                    var sheet = sheets.Names[sourceSheet];
                    // Calc imports the caller coordinate when ROW or COLUMN names the source sheet.
                    if (!hasLocal && use.IsList && !range.First.FixedRow && !range.Last.FixedRow && !range.HasRelativeColumns
                        && range.First.Column != 0 && range.First.Column == range.Last.Column)
                    {
                        Place(index, OpenFormula.ListRangeWithQualifiedRowCaller(range, sheet));
                    }
                    else if (range.First.FixedRow && range.Last.FixedRow && range.First.Row != 0
                        && range.First.Row == range.Last.Row && !range.First.FixedColumn && !range.Last.FixedColumn)
                    {
                        if (authoredSheets == 1)
                        {
                            if (!hasLocal && use.IsList) { Place(index, OpenFormula.ListRangeWithQualifiedColumnCaller(range, sheet)); }
                            continue;
                        }

                        if (lookupNames.OrdinaryNameBlocksHorizontalList(use.Name, shared: true)) { continue; }
                        // Each recipient must supply its own authored lookup scope.
                        // A dropped local shadow can leave an otherwise hidden global use.
                        var recipient = !hasLocal && use.IsList && use.Recipient == use.Scope && use.Recipient != sourceSheet ? use.Recipient : -1;
                        if (horizontalUses?.TryGetValue(index, out var earlier) == true)
                        {
                            if (earlier.Recipient < 0 || earlier.Recipient == recipient) { continue; }
                            if (recipient < 0 || earlier.SecondRecipient >= 0 && earlier.SecondRecipient != recipient)
                            { horizontalUses[index] = (sourceSheet, -1, -1); }
                            else { horizontalUses[index] = (sourceSheet, earlier.Recipient, recipient); }
                            continue;
                        }
                        var bytes = checked(4096 + ((horizontalUses?.Count ?? 0) + 1L) * 128);
                        useMemory ??= context.Reserve(budget, bytes);
                        if (useMemory.Bytes < bytes) { context.Grow(useMemory, bytes); }
                        (horizontalUses ??= []).Add(index, (sourceSheet, recipient, -1));
                    }
                }
                if (horizontalUses is null) { return; }
                ExcludeDependentNames(horizontalUses, computedBindings, omittedNames);
                foreach (var (index, use) in horizontalUses)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var range = relativeNameRanges[index];
                    var shared = use.SecondRecipient >= 0;
                    var callerIsEndpoint = range.First.Column == 0 && range.Last.Column > 0
                        || range.First.Column < 0 && range.Last.Column == 0;
                    if (use.Recipient < 0 || shared && !callerIsEndpoint
                        || lookupNames.OrdinaryNameBlocksHorizontalList(definitions[index].Name, shared))
                    { continue; }
                    Place(index, OpenFormula.ListRangeWithQualifiedColumnCaller(range, sheets.Names[use.SourceSheet]));
                }
            }
            finally { useMemory?.Dispose(); }
        }

        void ExcludeDependentNames(Dictionary<int, (int SourceSheet, int Recipient, int SecondRecipient)> horizontalUses,
            IEnumerable<OffsetNameBinding[]>? computedBindings, Dictionary<int, string>? omittedNames)
        {
            // An unsupported local shadow can be absent from an AllowLossy workbook.
            foreach (var (scope, name) in lookupNames.ObservedLocalNameReferences())
            {
                var key = name.ToUpperInvariant();
                if (names.TryGetValue((scope, key), out var local) && local.Definition is int definition
                    && omittedNames?.ContainsKey(definition) != true) { continue; }
                if (names.TryGetValue((null, key), out var global) && global.Definition is int index)
                { horizontalUses.Remove(index); }
            }
            if (nameAliases is not null)
            {
                foreach (var alias in nameAliases.Values)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var key = alias.Target.Name.ToUpperInvariant();
                    if (!names.TryGetValue((null, key), out var global) || global.Definition is not int index
                        || !horizontalUses.ContainsKey(index)) { continue; }
                    // A qualified local dependency cannot use this workbook name.
                    if (alias.Target.Sheet is { } qualified)
                    {
                        var scope = sheets.IndexOfSheet(qualified);
                        if (scope < 0 || names.ContainsKey((scope, key))) { continue; }
                    }
                    horizontalUses.Remove(index);
                }
            }
            if (computedBindings is null) { return; }
            foreach (var operands in computedBindings)
            {
                foreach (var operand in operands)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (operand.Definition is int index) { horizontalUses.Remove(index); }
                }
            }
        }

        void Place(int index, string expression)
        {
            var original = definitions[index];
            if (original.Expression == expression) { return; }
            strings = checked(strings + expression.Length * 4L);
            Admit();
            definitions[index] = original with { Expression = expression };
        }

        void TrackShadows(string name)
        {
            var key = name.ToUpperInvariant();
            if (!localScopes.ContainsKey(key)) { localScopes.Add(key, []); }
        }

        HashSet<int> RebaseReferencedNames()
        {
            // Traverse the original definition indexes before omitted OFFSET
            // expressions are removed. Shared chains and cycles are visited once.
            HashSet<int> seen = [];
            List<int> work = [];
            do
            {
                var (scope, name) = roots.Current;
                var key = name.ToUpperInvariant();
                if ((names.TryGetValue((scope, key), out var root) || names.TryGetValue((null, key), out root))
                    && root.Definition is int index) { Visit(index); }
            }
            while (roots.MoveNext());
            for (var position = 0; position < work.Count; position++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var index = work[position];
                var definition = definitions[index];
                if (relativeNameRanges is not null && relativeNameRanges.TryGetValue(index, out var range))
                { Place(index, RenderRange(definition, range)); }
                else if (nameAliases is not null && nameAliases.TryGetValue(index, out var alias)
                    && ResolveAlias(definition.Sheet, alias) is int target && !omitted.ContainsKey(target))
                {
                    Place(index, Reference(new(target, null)));
                    Visit(target);
                }
                else if (bindings.TryGetValue(index, out var operands))
                {
                    foreach (var operand in operands)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        if (operand.Definition is int dependency) { Visit(dependency); }
                    }
                }
            }
            return seen;

            void Visit(int index)
            {
                if (seen.Contains(index) || omitted.ContainsKey(index)) { return; }
                strings = checked(strings + 64L);
                Admit();
                seen.Add(index);
                work.Add(index);
            }
        }

        string RenderRange(DefinedFormula definition, ValidationListRange range)
            => OpenFormula.RangeWithExplicitCaller(range, range.Sheet ?? (definition.Sheet is int sheet ? sheets.Names[sheet] : null));

        int? ResolveAlias(int? owner, PendingNameAlias alias)
        {
            var key = alias.Target.Name.ToUpperInvariant();
            var hasGlobal = names.TryGetValue((null, key), out var global);
            if (alias.Target.Sheet is { } qualified)
            {
                var scope = sheets.IndexOfSheet(qualified);
                if (scope < 0) { return null; }
                if (names.TryGetValue((scope, key), out var local)) { return local.Definition; }
                return hasGlobal ? global.Definition : null;
            }
            var basis = owner;
            if (owner is not null && alias.BaseAddress is { } address)
            {
                if (!TryValidationBase(address, out var sheet)) { return null; }
                if (sheet is not null)
                {
                    basis = sheets.IndexOfSheet(sheet);
                    if (basis < 0) { context.Invalid("A defined name uses a base worksheet that does not exist: " + sheet + "."); }
                }
            }
            return ResolveUnqualified(owner, basis, alias.Order, key, hasGlobal, global, referenceSelector: false)?.Definition;
        }

        AuthoredName? ResolveUnqualified(int? owner, int? basis, int order, string key, bool hasGlobal, AuthoredName global, bool referenceSelector)
        {
            if (basis is int based && names.TryGetValue((based, key), out var nearby)
                && OpenFormula.PreferLocalName(owner, based, order, nearby.Order, hasGlobal, referenceSelector))
            { return nearby; }
            return hasGlobal ? global : null;
        }

        OffsetNameBinding? BindAnchor(PendingOffsetDefinition definition, DefinedOffsetAnchor anchor, int? basis)
        {
            var key = anchor.Name.ToUpperInvariant();
            var hasGlobal = names.TryGetValue((null, key), out var global);
            if (anchor.Sheet is { } qualified)
            {
                var scope = sheets.IndexOfSheet(qualified);
                if (scope < 0) { return Omit("The OFFSET anchor refers to an absent worksheet."); }
                if (names.TryGetValue((scope, key), out var local)) { return Bound(local); }
                if (hasGlobal)
                { return Omit("The OFFSET anchor has incompatible workbook-name fallback on a worksheet without a local name."); }
                return new(null, Scoped(scope, anchor.Name));
            }

            if (ResolveUnqualified(definition.Owner, basis, definition.Order, key, hasGlobal, global, definition.ReferenceSelector) is { } target)
            { return Bound(target); }
            if (localScopes[key].Count != 0)
            { return Omit("The unresolved OFFSET anchor collides with a name in another worksheet."); }
            return new(null, anchor.Name);

            OffsetNameBinding? Bound(AuthoredName name) => name.Definition is int index ? new(index, null)
                : Omit(OmittedDependency);

            OffsetNameBinding? Omit(string message) { omitted.Add(definition.Index, message); return null; }
        }

        string Scoped(int sheet, string name) => OpenFormula.QuoteSheet(sheets.Names[sheet]) + "!" + name;

        string Reference(OffsetNameBinding binding)
        {
            if (binding.Definition is not int target)
            { return binding.Unresolved ?? throw new InvalidOperationException("A named OFFSET anchor has no identity."); }
            var definition = definitions[target];
            if (definition.Sheet is int owner) { return Scoped(owner, definition.Name); }
            var key = definition.Name.ToUpperInvariant();
            if (aliases.TryGetValue(key, out var existing)) { return existing; }
            var scopes = localScopes[key];
            if (scopes.Count == 0) { return definition.Name; }

            // Calc resolves an unqualified name from the alias's worksheet. Pick
            // a worksheet with no local shadow, including an existing auxiliary.
            var sheet = 0;
            while (sheet < authoredSheets && scopes.Contains(sheet))
            { context.CancellationToken.ThrowIfCancellationRequested(); sheet++; }
            if (sheet == sheets.Names.Count)
            {
                var candidate = 1;
                auxiliarySheet = sheets.AddAuxiliary(OffsetAnchorSheetPrefix, ref candidate);
                context.Sheet = null;
            }
            var helper = "_OdsOox.OffsetAnchor" + (offsetAnchorAliases.Count + 1).ToString(CultureInfo.InvariantCulture);
            var result = Scoped(sheet, helper);
            strings = checked(strings + 384L + (result.Length + (long)helper.Length) * 8);
            Admit();
            offsetAnchorAliases.Add(new(helper, sheet, definition.Name));
            aliases.Add(key, result);
            return result;
        }
    }
}
