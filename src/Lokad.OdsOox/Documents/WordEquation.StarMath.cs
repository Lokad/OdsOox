namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    private sealed partial class Parser
    {
        // Writer prefers the saved StarMath annotation when it differs from the
        // presentation tree. Verify the intersection whose token and grouping
        // semantics are identical before using that tree.
        private bool MatchesStarMath(Node expression, string notation)
        {
            var cancellationToken = context.CancellationToken;
            var offset = 0;
            return Match(expression, 0) && Complete();

            bool Match(Node node, int enclosingPrecedence)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (node.Fence is { } fence) { return Delimiter(node, fence); }
                return node.Name switch
                {
                    "mrow" => Sequence(node.Children, enclosingPrecedence),
                    "mfrac" => FractionOperand(node.Children[0]) && Take("over") && FractionOperand(node.Children[1]),
                    "msqrt" => Take("sqrt") && Take("{") && Sequence(node.Children, 0) && Take("}"),
                    "msub" => Base(node.Children[0]) && Take("_") && Script(node.Children[1]),
                    "msup" => Base(node.Children[0]) && Take("^") && Script(node.Children[1]),
                    "msubsup" => Base(node.Children[0]) && Take("_") && Script(node.Children[1])
                        && Take("^") && Script(node.Children[2]),
                    "mi" or "mn" => Base(node),
                    "mo" when node.Style == "p" && node.Text is "+" or "=" or "−" or "-" => Take(node.Text == "−" ? "-" : node.Text),
                    _ => false
                };
            }

            bool Delimiter(Node node, Fence fence)
            {
                if (fence.Open == "|" && fence.Close == "|" && fence.Arguments.Count == 1 && Take("abs"))
                { return Group(fence.Arguments[0]); }
                if (!Take("left") || !TakeFence(fence.Open, true)) { return false; }
                var pending = fence.Separator is null && fence.Arguments.Count == 1
                    ? SplitArguments(fence.Arguments[0], true) : null;
                var arguments = pending?.Arguments ?? fence.Arguments;
                var separator = pending?.Separator ?? fence.Separator;
                for (var index = 0; index < arguments.Count; index++)
                {
                    if (index != 0 && (separator != "|" || !Take("mline"))) { return false; }
                    if (!MatchFenceArgument(arguments[index])) { return false; }
                }
                if (!Take("right") || !TakeFence(fence.Close, false)) { return false; }
                if (pending is { } split) { node.Fence = fence with { Separator = split.Separator, Arguments = split.Arguments }; }
                return true;
            }
            bool TakeFence(string value, bool opening) => Take(value switch
            {
                "" => "none", "{" => "lbrace", "}" => "rbrace", "|" => opening ? "lline" : "rline",
                "‖" => opening ? "ldline" : "rdline", "⟨" => "langle", "⟩" => "rangle",
                "⌈" => "lceil", "⌉" => "rceil", "⌊" => "lfloor", "⌋" => "rfloor", _ => value
            });
            bool MatchFenceArgument(Node node)
            {
                var start = offset;
                SkipSpace(ref start);
                // Braces followed by "over" belong to the fraction numerator.
                // Braces followed by the delimiter command enclose its argument.
                if (start == notation.Length || notation[start] != '{') { return Match(node, 0); }
                var braces = 1;
                while (++start < notation.Length)
                {
                    if (start % 4096 == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                    if (notation[start] == '{') { braces++; }
                    else if (notation[start] == '}' && --braces == 0)
                    {
                        start++;
                        SkipSpace(ref start);
                        return At(start, "right") || At(start, "mline") ? Group(node) : Match(node, 0);
                    }
                }
                return false;
            }
            bool Base(Node node) => node.Text is { } text && (node.Name == "mi" && node.Style == "i"
                && text.Length == 1 && char.IsAsciiLetter(text[0])
                || node.Name == "mn" && node.Style == "p" && text.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0)
                && Take(text);
            bool Script(Node node) => node.Name is "mi" or "mn" ? Base(node) : Group(node);
            bool Group(Node node) => Take("{") && Match(node, 0) && Take("}");
            bool FractionOperand(Node node) => Take("{") ? Match(node, 0) && Take("}") : Base(node);
            bool Sequence(IReadOnlyList<Node> nodes, int enclosingPrecedence)
            {
                if (nodes.Count % 2 == 0) { return false; }
                for (var index = 1; index < nodes.Count; index += 2)
                {
                    if (OperatorPrecedence(nodes[index]) <= enclosingPrecedence) { return false; }
                }
                for (var index = 0; index < nodes.Count; index += 2)
                {
                    if (nodes[index].Name == "mo") { return false; }
                    var left = index == 0 ? enclosingPrecedence : OperatorPrecedence(nodes[index - 1]);
                    var right = index + 1 == nodes.Count ? enclosingPrecedence : OperatorPrecedence(nodes[index + 1]);
                    if (!Match(nodes[index], Math.Max(left, right))) { return false; }
                    if (index + 1 < nodes.Count && !Match(nodes[index + 1], 0)) { return false; }
                }
                return true;
            }
            static int OperatorPrecedence(Node node) => node.Name != "mo" ? 0
                : node.Text switch { "=" => 1, "+" or "-" or "−" => 2, _ => 0 };
            bool Complete()
            {
                SkipSpace(ref offset);
                return offset == notation.Length;
            }
            bool Take(string token)
            {
                SkipSpace(ref offset);
                if (!At(offset, token)) { return false; }
                offset += token.Length;
                return true;
            }
            bool At(int position, string token)
            {
                if (!notation.AsSpan(position).StartsWith(token, StringComparison.Ordinal)) { return false; }
                var next = position + token.Length;
                return !char.IsAsciiLetterOrDigit(token[^1]) || next == notation.Length || !char.IsAsciiLetterOrDigit(notation[next]);
            }
            void SkipSpace(ref int position)
            {
                while (position < notation.Length && notation[position] is ' ' or '\t' or '\r' or '\n')
                {
                    if (position % 4096 == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                    position++;
                }
            }
        }
    }
}
