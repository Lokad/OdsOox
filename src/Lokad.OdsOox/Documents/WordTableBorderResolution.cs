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
            nodes[a].Include(target, above.Count + b);
            nodes[above.Count + b].Include(target, a);
            var endA = top.Column + top.Span; var endB = bottom.Column + bottom.Span;
            if (endA <= endB) { a++; }
            if (endB <= endA) { b++; }
        }
        var visited = new bool[nodes.Length];
        var order = new List<int>(nodes.Length);
        var reportedLoss = false;
        for (var root = 0; root < nodes.Length; root++)
        {
            if (visited[root]) { continue; }
            var start = order.Count; visited[root] = true; order.Add(root);
            var upperCanOwn = true;
            var lowerCanOwn = true;
            // Each visible overlap needs one owner across the two rows. Along a connected set
            // of such overlaps that choice propagates, so all owners come from the same row.
            // Each owner must carry one uniform border over its entire cell edge.
            for (var position = start; position < order.Count; position++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var current = order[position];
                var node = nodes[current];
                if (node.Varied)
                {
                    if (current < above.Count) { upperCanOwn = false; }
                    else { lowerCanOwn = false; }
                }
                foreach (var other in node.VisibleNeighbors)
                {
                    if (visited[other]) { continue; }
                    visited[other] = true; order.Add(other);
                }
            }
            if (!upperCanOwn && !lowerCanOwn)
            {
                if (!reportedLoss)
                {
                    context.Unsupported("This merged table boundary needs competing partial cell borders, which Word can draw separately. Source border declarations are retained.");
                    reportedLoss = true;
                }
                continue;
            }
            for (var position = start; position < order.Count; position++)
            {
                var current = order[position];
                if (current < above.Count)
                {
                    var cell = above[current];
                    cell.Format = cell.Format with { Bottom = lowerCanOwn ? None : nodes[current].Target ?? None };
                }
                else
                {
                    var cell = below[current - above.Count];
                    cell.Format = cell.Format with { Top = lowerCanOwn ? nodes[current].Target ?? None : None };
                }
            }
        }
    }

    private sealed class Node
    {
        public List<int> VisibleNeighbors { get; } = [];
        public WordBorder? Target { get; private set; }
        public bool Varied { get; private set; }

        public void Include(WordBorder target, int other)
        {
            if (target != None) { VisibleNeighbors.Add(other); }
            Target ??= target;
            Varied |= Target != target;
        }
    }
}
