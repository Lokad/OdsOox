namespace Lokad.OdsOox;

internal static class WordTableBorderResolution
{
    public static readonly WordBorder None = new("none", 0, null);
    public static WordBorder Normalize(WordBorder? value) => value is null || value.Style is "nil" or "none" ? None :
        value is { SourceWidth: null, SourceComponents: null, DeferredWidthWarning: false } ? value : new(value.Style, value.Size, value.Color);

    public static WordBorder Wider(WordBorder? first, WordBorder? second, ConversionContext context)
    {
        var a = Normalize(first); var b = Normalize(second);
        // ODF specifies width priority; an equal-width tie has no prescribed winner.
        if (a == None) { return b; }
        if (b == None) { return a; }
        var widthA = first?.SourceWidth ?? new OdtBorderWidth(a.Size * (a.Style == "double" ? 3m : 1m) / 8, OdfLengthUnit.Point, true);
        var widthB = second?.SourceWidth ?? new OdtBorderWidth(b.Size * (b.Style == "double" ? 3m : 1m) / 8, OdfLengthUnit.Point, true);
        var componentsA = first?.SourceComponents is { Absolute: true } widthsA ? widthsA : null;
        var componentsB = second?.SourceComponents is { Absolute: true } widthsB ? widthsB : null;
        if (!(componentsA?.Exact ?? widthA.Exact) || !(componentsB?.Exact ?? widthB.Exact))
        { context.Fail(ConversionFailure.UnsupportedInput, ConversionDiagnosticCode.FormatLimit, "A collapsed-border priority comparison exceeds exact decimal precision."); }
        var comparison = componentsA is null && componentsB is null ? widthA.CompareTo(widthB) :
            (componentsA?.ScaledEmus ?? widthA.ScaledEmus).CompareTo(componentsB?.ScaledEmus ?? widthB.ScaledEmus);
        return comparison >= 0 ? a : b;
    }

    public static void Resolve(IReadOnlyList<WordTableBorderCell> above, IReadOnlyList<WordTableBorderCell> below, IMemoryBudget budget, ConversionContext context)
    {
        using var memory = context.Reserve(budget, 128 * 1024);
        var nodes = new Node[above.Count + below.Count];
        for (var index = 0; index < nodes.Length; index++) { nodes[index] = new(); }
        var a = 0; var b = 0;
        while (a < above.Count && b < below.Count)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var top = above[a]; var bottom = below[b]; var target = Wider(top.Format.Bottom, bottom.Format.Top, context);
            var usesComponents = top.Format.Bottom?.SourceComponents is not null || bottom.Format.Top?.SourceComponents is not null;
            nodes[a].Links.Add(new(above.Count + b, target, usesComponents));
            nodes[above.Count + b].Links.Add(new(a, target, usesComponents));
            var endA = top.Column + top.Span; var endB = bottom.Column + bottom.Span;
            if (endA <= endB) { a++; }
            if (endB <= endA) { b++; }
        }
        var parent = new int[nodes.Length]; Array.Fill(parent, -2); var order = new List<int>(nodes.Length);
        var chosen = new WordBorder[nodes.Length];
        for (var root = 0; root < nodes.Length; root++)
        {
            if (parent[root] != -2) { continue; }
            var start = order.Count; parent[root] = -1; order.Add(root);
            var usesComponents = false;
            for (var position = start; position < order.Count; position++)
            {
                var current = order[position];
                foreach (var link in nodes[current].Links)
                {
                    usesComponents |= link.UsesComponents;
                    if (link.Other == parent[current]) { continue; }
                    if (parent[link.Other] != -2) { throw new InvalidOperationException("Overlapping row partitions must form a forest."); }
                    parent[link.Other] = current; order.Add(link.Other);
                }
            }
            for (var position = order.Count - 1; position >= start; position--)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var current = order[position]; var node = nodes[current]; node.Values.Add(None);
                foreach (var link in node.Links) { if (!node.Values.Contains(link.Target)) { node.Values.Add(link.Target); } }
                node.Feasible = new bool[node.Values.Count];
                for (var candidate = 0; candidate < node.Values.Count; candidate++)
                {
                    var fits = true;
                    foreach (var link in node.Links)
                    {
                        if (link.Other == parent[current]) { continue; }
                        if (Find(nodes[link.Other], node.Values[candidate], link.Target, usesComponents) < 0)
                        { fits = false; break; }
                    }
                    node.Feasible[candidate] = fits;
                }
            }
            var rootChoice = Array.FindIndex(nodes[root].Feasible, value => value);
            if (rootChoice < 0)
            {
                context.Unsupported(usesComponents
                    ? "This merged table boundary needs competing partial cell borders, which Word can draw separately. Source border declarations are retained."
                    : "This merged table boundary has no qualified uniform native border representation; source border declarations are retained with native conflict rules.");
                return;
            }
            chosen[root] = nodes[root].Values[rootChoice];
            for (var position = start; position < order.Count; position++)
            {
                var current = order[position];
                foreach (var link in nodes[current].Links)
                {
                    if (parent[link.Other] != current) { continue; }
                    var choice = Find(nodes[link.Other], chosen[current], link.Target, usesComponents);
                    if (choice < 0) { throw new InvalidOperationException("A feasible border assignment is missing."); }
                    chosen[link.Other] = nodes[link.Other].Values[choice];
                }
            }
        }
        for (var index = 0; index < above.Count; index++) { var cell = above[index]; cell.Format = cell.Format with { Bottom = chosen[index] }; }
        for (var index = 0; index < below.Count; index++) { var cell = below[index]; cell.Format = cell.Format with { Top = chosen[above.Count + index] }; }
    }

    private static int Find(Node node, WordBorder other, WordBorder target, bool usesComponents)
    {
        for (var index = 0; index < node.Values.Count; index++)
        { if (node.Feasible[index] && Displays(node.Values[index], other, target, usesComponents)) { return index; } }
        return -1;
    }

    private static bool Displays(WordBorder a, WordBorder b, WordBorder target, bool usesComponents)
    {
        if (a == None) { return b == target; }
        if (b == None) { return a == target; }
        // Identical spans need just one declaration. On partial overlaps Word can draw both.
        if (usesComponents) { return false; }
        var weightA = Weight(a); var weightB = Weight(b);
        // Equal-weight conflicts must agree, avoiding reader-specific style/color tie breakers.
        return weightA == weightB ? a == target && b == target : (weightA > weightB ? a : b) == target;
    }

    private static int Weight(WordBorder border) => border.Style switch { "dotted" or "dashed" => 1, "double" => border.Size * 3, _ => border.Size };

    private sealed record Link(int Other, WordBorder Target, bool UsesComponents);
    private sealed class Node
    {
        public List<Link> Links { get; } = [];
        public List<WordBorder> Values { get; } = [];
        public bool[] Feasible { get; set; } = [];
    }
}
