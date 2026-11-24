namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal enum FenceRole { None, Open, Close, Either, Separator }
    internal enum FenceGrowth { Fixed, Growing, OpenOnly, CloseOnly }

    internal sealed record Fence(string Open, string Close, string? Separator, IReadOnlyList<Node> Arguments, FenceGrowth Growth)
    {
        public MathPaint? Paint { get; init; }
    }

    private static bool IsFence(string value)
        => value is "(" or ")" or "[" or "]" or "{" or "}" or "|" or "‖" or "⟨" or "⟩" or "⌈" or "⌉" or "⌊" or "⌋";

    private static bool IsSeparator(string value) => value is "," or ";" or "|" or "‖";

    private sealed partial class Parser
    {
        private Node ReadFencedGroup(string open, string close, string separators, List<Node> children)
        {
            Admit(checked(512 + (open.Length + (long)close.Length) * 8));
            open = open.Trim(' ', '\t', '\r', '\n');
            close = close.Trim(' ', '\t', '\r', '\n');
            var required = Math.Max(0, children.Count - 1);
            var values = new List<string>();
            var nativeSeparators = true;
            foreach (var rune in separators.EnumerateRunes())
            {
                if (values.Count == required) { break; }
                context.CancellationToken.ThrowIfCancellationRequested();
                if (rune.Value is ' ' or '\t' or '\r' or '\n') { continue; }
                Admit(128);
                var value = rune.ToString();
                nativeSeparators &= IsSeparator(value) && (values.Count == 0 || values[0] == value);
                values.Add(value);
            }
            var uniform = values.Count == 0 ? "" : values[0];
            var nativeEdges = (open.Length == 0 || IsFence(open)) && (close.Length == 0 || IsFence(close));
            if (nativeEdges && nativeSeparators)
            { return Delimited(open, close, required == 0 ? null : uniform, children.Count == 0 ? [Row([])] : children, FenceGrowth.Growing); }

            context.Unsupported("This MathML fenced group uses literal tokens for unsupported fences or mixed separators.");
            Admit(checked(1024 + children.Count * 512L));
            var literal = new List<Node>();
            if (!nativeEdges && open.Length != 0) { literal.Add(Token(open)); }
            for (var index = 0; index < children.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (index > 0 && values.Count != 0) { literal.Add(Token(values[Math.Min(index - 1, values.Count - 1)])); }
                literal.Add(children[index]);
            }
            if (!nativeEdges && close.Length != 0) { literal.Add(Token(close)); }
            return nativeEdges ? Delimited(open, close, null, [Row(literal)], FenceGrowth.Growing) : Row(literal);
        }

        private Node? ReadExpandedFence(List<Node> children, MathPaint? inherited)
        {
            if (children.Count == 0) { return null; }
            var first = children[0];
            var last = children[^1];
            var hasOpen = first.Role == FenceRole.Open
                || first.Role == FenceRole.Either && first.Text is "(" or "[" or "{" or "|" or "‖" or "⟨" or "⌈" or "⌊";
            var hasClose = (!hasOpen || children.Count > 1) && (last.Role == FenceRole.Close
                || last.Role == FenceRole.Either && last.Text is ")" or "]" or "}" or "|" or "‖" or "⟩" or "⌉" or "⌋");
            if (!hasOpen && !hasClose) { return null; }
            var start = hasOpen ? 1 : 0;
            var length = children.Count - start - (hasClose ? 1 : 0);
            var open = hasOpen ? first.Text ?? "" : "";
            var close = hasClose ? last.Text ?? "" : "";
            var growth = (hasOpen ? first.FixedFence : last.FixedFence, hasClose ? last.FixedFence : first.FixedFence) switch
            {
                (true, true) => FenceGrowth.Fixed,
                (true, false) => FenceGrowth.CloseOnly,
                (false, true) => FenceGrowth.OpenOnly,
                _ => FenceGrowth.Growing
            };
            unmatchedFenceTokens -= children.Count - length;
            if (hasOpen && first.Size is not null || hasClose && last.Size is not null)
            {
                context.Unsupported("An individually sized MathML delimiter mark uses a literal operator to preserve its size.");
                return Row(children);
            }
            var inner = Slice(children, start, length);
            var split = SplitArguments(inner, false);
            var paint = (hasOpen ? first.Paint : last.Paint) ?? inherited;
            if (split is { } separated) { unmatchedFenceTokens -= separated.Arguments.Count - 1; }
            if (hasOpen && hasClose && paint != (last.Paint ?? inherited)
                || split is { } controls && paint != (controls.Paint ?? inherited))
            {
                context.Unsupported("Independently colored MathML delimiter marks use literal operators to preserve their colors.");
                return Row(children);
            }
            if (split is { } uniform)
            {
                if (growth != FenceGrowth.Growing && uniform.Separator is "|" or "‖")
                { context.Unsupported("A bar separator in a MathML group with fixed fences uses Word's fixed delimiter height."); }
                return Delimited(open, close, uniform.Separator, uniform.Arguments, growth, paint);
            }
            return Delimited(open, close, null, [inner], growth, paint);
        }

        // Only a verified StarMath mline command promotes the producer's plain
        // bar to a separator. A literal bar in presentation-only MathML stays put.
        private (string Separator, List<Node> Arguments, MathPaint? Paint)? SplitArguments(Node expression, bool starMath)
        {
            var node = expression;
            MathPaint? scope = null;
            while (node.Name == "mrow" && node.Fence is null && node.Children.Count == 1)
            { scope = node.Paint ?? scope; node = node.Children[0]; }
            if (node.Name != "mrow" || node.Fence is not null) { return null; }
            scope = node.Paint ?? scope;
            var children = node.Children;
            List<Node>? arguments = null;
            var start = 0;
            var separator = "";
            MathPaint? paint = null;
            for (var index = 0; index < children.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var item = children[index];
                var splits = starMath ? item.Role == FenceRole.None && item.Name == "mo" && item.Style == "p" && item.Text == "|"
                    : item.Role == FenceRole.Separator;
                if (!splits || item.Text is not { } value) { continue; }
                var markerPaint = item.Paint ?? scope;
                if (index == start || index == children.Count - 1 || item.Size is not null || starMath && markerPaint is not null
                    || arguments is not null && (separator != value || paint != markerPaint)) { return null; }
                separator = value;
                paint = markerPaint;
                Admit(128);
                (arguments ??= []).Add(Argument(start, index - start));
                start = index + 1;
            }
            if (arguments is null) { return null; }
            Admit(128);
            arguments.Add(Argument(start, children.Count - start));
            return (separator, arguments, paint);

            Node Argument(int first, int count)
            {
                var argument = Slice(children, first, count);
                if (scope is null) { return argument; }
                Admit(512);
                return Row([argument]) with { Paint = scope };
            }
        }

        private Node Slice(IReadOnlyList<Node> children, int start, int count)
        {
            if (count == 1) { return children[start]; }
            Admit(checked(512 + count * 16L));
            var row = new Node[count];
            for (var index = 0; index < count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                row[index] = children[start + index];
            }
            return Row(row);
        }

        private static Node Delimited(string open, string close, string? separator, IReadOnlyList<Node> arguments, FenceGrowth growth)
            => Delimited(open, close, separator, arguments, growth, null);

        private static Node Delimited(string open, string close, string? separator, IReadOnlyList<Node> arguments, FenceGrowth growth, MathPaint? paint)
            => new("mfenced", null, "", []) { Fence = new(open, close, separator, arguments, growth) { Paint = paint } };

        private static Node Row(IReadOnlyList<Node> children) => new("mrow", null, "", children);
        private static Node Token(string value) => new("mo", value, "p", []);
    }
}
