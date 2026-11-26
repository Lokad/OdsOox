using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class SpreadsheetFormulas
{
    public const string OffsetAnchorSheetPrefix = "_OdsOoxNameScope";
    private const string OmittedDependency = "An OFFSET anchor depends on an omitted defined expression.";
    private readonly record struct AuthoredName(int Order, int? Definition);
    private readonly record struct PendingOffsetDefinition(int Index, int Order, int? Owner, string? Basis,
        IReadOnlyList<DefinedOffsetAnchor> Anchors);
    private readonly record struct OffsetNameBinding(int? Definition, string? Unresolved);
    private List<PendingOffsetDefinition>? pendingOffsetDefinitions;
    private readonly List<DefinedFormula> offsetAnchorAliases = [];
    public IReadOnlyList<DefinedFormula> OffsetAnchorAliases => offsetAnchorAliases;

    private bool RetainOffsetAnchors(IReadOnlyList<DefinedOffsetAnchor> anchors, string? basis, int? owner, int order)
    {
        string? basisSheet = null;
        if (owner is not null && anchors.Any(static anchor => anchor.Sheet is null) && !TryValidationBase(basis, out basisSheet))
        { return false; }
        foreach (var anchor in anchors)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            // Anchor storage, resolution maps, reverse dependency edges and work-list overlap.
            strings = checked(strings + 384L + (anchor.Name.Length + (long)(anchor.Sheet?.Length ?? 0)) * 8);
        }
        Admit();
        (pendingOffsetDefinitions ??= []).Add(new(definitions.Count, order, owner, basisSheet, anchors));
        return true;
    }

    public int? BindOffsetAnchors(int authoredSheets)
    {
        if (pendingOffsetDefinitions is not { } pending) { return null; }

        Dictionary<string, HashSet<int>> localScopes = [];
        foreach (var definition in pending)
        {
            foreach (var anchor in definition.Anchors)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var key = anchor.Name.ToUpperInvariant();
                if (!localScopes.ContainsKey(key)) { localScopes.Add(key, []); }
            }
        }
        foreach (var key in names.Keys)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (key.Sheet is int sheet && localScopes.TryGetValue(key.Name, out var scopes)) { scopes.Add(sheet); }
        }

        Dictionary<int, string> omitted = [];
        Dictionary<int, List<int>> dependents = [];
        var bindings = new OffsetNameBinding[pending.Count][];
        for (var index = 0; index < pending.Count; index++)
        {
            var definition = pending[index];
            var basis = definition.Basis is { } sheet ? sheets.IndexOfSheet(sheet) : definition.Owner;
            var resolved = new OffsetNameBinding[definition.Anchors.Count];
            bindings[index] = resolved;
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
        for (var index = 0; index < pending.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var definition = pending[index];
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

            var operands = bindings[index];
            var expression = OpenFormula.ReplaceOffsetReferences(formula.Expression, context,
                "A bound named OFFSET exceeds the XLSX formula-length bound.", operand => Reference(operands[operand]));
            if (expression is null) { throw new InvalidOperationException("A named OFFSET anchor was not bound."); }
            strings = checked(strings + expression.Length * 4L);
            Admit();
            definitions[definition.Index] = formula with { Expression = expression };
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

            if (definition.Owner is int owner && basis is int based && names.TryGetValue((based, key), out var nearby)
                && (based < owner || based == owner && nearby.Order < definition.Order || !hasGlobal))
            { return Bound(nearby); }
            if (hasGlobal) { return Bound(global); }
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
