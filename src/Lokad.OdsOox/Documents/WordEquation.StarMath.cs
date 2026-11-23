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
            var unqualifiedStackAlignment = false;
            if (!Match(expression, 0) || !Complete()) { return false; }
            if (unqualifiedStackAlignment)
            { context.Unsupported("A StarMath stack uses native Word array alignment instead of its authored column alignment."); }
            return true;

            bool Match(Node node, int enclosingPrecedence)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (node.Fence is { } fence) { return Delimiter(node, fence); }
                if (node.Matrix is { } matrix) { return Matrix(node, matrix); }
                if (node.Accent is { } accent) { return Take(accent.Command) && GroupedOrAtomic(node.Children[0]); }
                if (node.Application is { } application) { return Operator(node, application); }
                return node.Name switch
                {
                    "mrow" or "mtd" => Sequence(node.Children, enclosingPrecedence),
                    "mfrac" => GroupedOrAtomic(node.Children[0]) && Take("over") && GroupedOrAtomic(node.Children[1]),
                    "msqrt" => Take("sqrt") && Take("{") && Sequence(node.Children, 0) && Take("}"),
                    "msub" => Base(node.Children[0]) && Take("_") && Script(node.Children[1]),
                    "msup" => Base(node.Children[0]) && Take("^") && Script(node.Children[1]),
                    "msubsup" => Base(node.Children[0]) && Take("_") && Script(node.Children[1])
                        && Take("^") && Script(node.Children[2]),
                    "mi" or "mn" => Base(node),
                    "mo" when node.Style == "p" && node.Text is "+" or "=" or "−" or "-" => Take(node.Text == "−" ? "-" : node.Text),
                    "mo" when node.Style == "p" && node.Text == "→" => Take("toward"),
                    _ => false
                };
            }

            bool Operator(Node node, OperatorApplication application)
            {
                var (_, symbol, lower, upper, operand, _) = application;
                var vertical = application.HasVerticalBounds;
                if (vertical && !application.Centered && symbol.ExplicitMovableLimits == true) { return false; }
                if (!Take(symbol.Command)) { return false; }
                if (lower is { } first && TakeLower(first.Vertical))
                {
                    if (!BoundOrOperand(first.Expression)) { return false; }
                    lower = null;
                }
                if (upper is { } high && (!(high.Vertical ? Take("to") || Take("csup") : Take("rsup") || Take("^"))
                    || !BoundOrOperand(high.Expression))) { return false; }
                if (lower is { } last && (!TakeLower(last.Vertical) || !BoundOrOperand(last.Expression))) { return false; }
                if (operand is not null && !BoundOrOperand(operand)) { return false; }
                if (vertical && !application.Centered) { node.Application = application with { Centered = true }; }
                return true;

                bool TakeLower(bool aboveOrBelow) => aboveOrBelow ? Take("from") || Take("csub") : Take("rsub") || Take("_");
                bool BoundOrOperand(Node argument) => Take("{") ? Match(argument, 0) && Take("}")
                    : argument.Name is "mi" or "mn" or "msub" or "msup" or "msubsup" && Match(argument, 0);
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
                    if (!MatchArgument(arguments[index], false)) { return false; }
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
            bool Matrix(Node node, MatrixLayout matrix)
            {
                var stack = Take("stack");
                if (stack ? matrix.Columns.Count != 1 : !Take("matrix")) { return false; }
                if (!Take("{")) { return false; }
                for (var index = 0; index < node.Children.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (index != 0 && !Take(stack ? "#" : "##")) { return false; }
                    var row = node.Children[index];
                    if (row.Children.Count != matrix.Columns.Count) { return false; }
                    for (var column = 0; column < row.Children.Count; column++)
                    {
                        if (column != 0 && !Take("#")) { return false; }
                        var alignment = Take("alignl") ? ColumnAlignment.Left
                            : Take("alignr") ? ColumnAlignment.Right : ColumnAlignment.Center;
                        if (alignment == ColumnAlignment.Center) { _ = Take("alignc"); }
                        if (alignment != CellAlignment(node.Alignments, row, column) || !MatchArgument(row.Children[column], true))
                        { return false; }
                    }
                }
                if (!Take("}")) { return false; }
                if (stack)
                {
                    unqualifiedStackAlignment |= matrix.HasColumnAlignment;
                    node.Matrix = matrix with { Stack = true };
                }
                return true;
            }
            bool MatchArgument(Node node, bool matrixCell)
            {
                var start = offset;
                SkipSpace(ref start);
                // The token after the braces distinguishes a fraction numerator
                // from an entire cell or delimited argument.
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
                        var boundary = matrixCell
                            ? start < notation.Length && notation[start] is '#' or '}'
                            : At(start, "right") || At(start, "mline");
                        return boundary ? Group(node) : Match(node, 0);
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
            bool GroupedOrAtomic(Node node) => Take("{") ? Match(node, 0) && Take("}") : Base(node);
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
                : node.Text switch { "=" or "→" => 1, "+" or "-" or "−" => 2, _ => 0 };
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
                return next == notation.Length || (token[^1] == '#' ? notation[next] != '#'
                    : !char.IsAsciiLetterOrDigit(token[^1]) || !char.IsAsciiLetterOrDigit(notation[next]));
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
