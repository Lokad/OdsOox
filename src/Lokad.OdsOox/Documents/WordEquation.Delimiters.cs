namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal enum FenceRole { None, Open, Close, Either, Separator }
    internal enum FenceGrowth { Fixed, Growing, OpenOnly, CloseOnly }

    internal sealed record Fence(string Open, string Close, string? Separator, IReadOnlyList<Node> Arguments, FenceGrowth Growth);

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

        private Node? ReadExpandedFence(List<Node> children)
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
            var inner = Slice(children, start, length);
            if (SplitArguments(inner, false) is { } split)
            {
                unmatchedFenceTokens -= split.Arguments.Count - 1;
                if (growth != FenceGrowth.Growing && split.Separator is "|" or "‖")
                { context.Unsupported("A bar separator in a MathML group with fixed fences uses Word's fixed delimiter height."); }
                return Delimited(open, close, split.Separator, split.Arguments, growth);
            }
            return Delimited(open, close, null, [inner], growth);
        }

        // Only a verified StarMath mline command promotes the producer's plain
        // bar to a separator. A literal bar in presentation-only MathML stays put.
        private (string Separator, List<Node> Arguments)? SplitArguments(Node expression, bool starMath)
        {
            var node = expression;
            while (node.Name == "mrow" && node.Fence is null && node.Children.Count == 1)
            { node = node.Children[0]; }
            if (node.Name != "mrow" || node.Fence is not null) { return null; }
            var children = node.Children;
            List<Node>? arguments = null;
            var start = 0;
            var separator = "";
            for (var index = 0; index < children.Count; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var item = children[index];
                var splits = starMath ? item.Role == FenceRole.None && item.Name == "mo" && item.Style == "p" && item.Text == "|"
                    : item.Role == FenceRole.Separator;
                if (!splits || item.Text is not { } value) { continue; }
                if (index == start || index == children.Count - 1 || arguments is not null && separator != value) { return null; }
                separator = value;
                Admit(128);
                (arguments ??= []).Add(Slice(children, start, index - start));
                start = index + 1;
            }
            if (arguments is null) { return null; }
            Admit(128);
            arguments.Add(Slice(children, start, children.Count - start));
            return (separator, arguments);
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
            => new("mfenced", null, "", []) { Fence = new(open, close, separator, arguments, growth) };

        private static Node Row(IReadOnlyList<Node> children) => new("mrow", null, "", children);
        private static Node Token(string value) => new("mo", value, "p", []);
    }
}
