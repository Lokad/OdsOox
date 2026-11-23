namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    private sealed partial class Parser
    {
        private const string LowercaseGreek = "αβγδϵζηθικλμνξοπρστυϕχψω";
        private const string UppercaseGreek = "ΑΒΓΔΕΖΗΘΙΚΛΜΝΞΟΠΡΣΤΥΦΧΨΩ";
        private static readonly string[] GreekNames =
        [
            "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta", "theta", "iota", "kappa", "lambda", "mu",
            "nu", "xi", "omicron", "pi", "rho", "sigma", "tau", "upsilon", "phi", "chi", "psi", "omega"
        ];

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
                    "msub" => GroupedOrAtomic(node.Children[0]) && Take("_") && GroupedOrAtomic(node.Children[1]),
                    "msup" => GroupedOrAtomic(node.Children[0]) && Take("^") && GroupedOrAtomic(node.Children[1]),
                    "msubsup" => GroupedOrAtomic(node.Children[0]) && Take("_") && GroupedOrAtomic(node.Children[1])
                        && Take("^") && GroupedOrAtomic(node.Children[2]),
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
                    if (!GroupedOrScriptedAtom(first.Expression)) { return false; }
                    lower = null;
                }
                if (upper is { } high && (!(high.Vertical ? Take("to") || Take("csup") : Take("rsup") || Take("^"))
                    || !GroupedOrScriptedAtom(high.Expression))) { return false; }
                if (lower is { } last && (!TakeLower(last.Vertical) || !GroupedOrScriptedAtom(last.Expression))) { return false; }
                if (operand is not null && !GroupedOrScriptedAtom(operand)) { return false; }
                if (vertical && !application.Centered) { node.Application = application with { Centered = true }; }
                return true;

                bool TakeLower(bool aboveOrBelow) => aboveOrBelow ? Take("from") || Take("csub") : Take("rsub") || Take("_");
            }

            bool Delimiter(Node node, Fence fence)
            {
                if (fence.Growth == FenceGrowth.Fixed)
                {
                    var pairedClose = fence.Open switch
                    {
                        "(" => ")", "[" => "]", "{" => "}", "|" => "|", "‖" => "‖",
                        "⟨" => "⟩", "⌈" => "⌉", "⌊" => "⌋", _ => null
                    };
                    var closing = FenceToken(fence.Close, false);
                    return fence.Close == pairedClose && fence.Arguments.Count == 1 && Take(FenceToken(fence.Open, true))
                        && MatchArgument(fence.Arguments[0], closing, null) && Take(closing);
                }
                if (fence.Growth != FenceGrowth.Growing) { return false; }
                if (fence.Open == "|" && fence.Close == "|" && fence.Arguments.Count == 1 && Take("abs"))
                { return Group(fence.Arguments[0]); }
                if (!Take("left") || !Take(FenceToken(fence.Open, true))) { return false; }
                var pending = fence.Separator is null && fence.Arguments.Count == 1
                    ? SplitArguments(fence.Arguments[0], true) : null;
                var arguments = pending?.Arguments ?? fence.Arguments;
                var separator = pending?.Separator ?? fence.Separator;
                for (var index = 0; index < arguments.Count; index++)
                {
                    if (index != 0 && (separator != "|" || !Take("mline"))) { return false; }
                    if (!MatchArgument(arguments[index], "right", "mline")) { return false; }
                }
                if (!Take("right") || !Take(FenceToken(fence.Close, false))) { return false; }
                if (pending is { } split) { node.Fence = fence with { Separator = split.Separator, Arguments = split.Arguments }; }
                return true;
            }
            static string FenceToken(string value, bool opening) => value switch
            {
                "" => "none", "{" => "lbrace", "}" => "rbrace", "|" => opening ? "lline" : "rline",
                "‖" => opening ? "ldline" : "rdline", "⟨" => "langle", "⟩" => "rangle",
                "⌈" => "lceil", "⌉" => "rceil", "⌊" => "lfloor", "⌋" => "rfloor", _ => value
            };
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
                        if (alignment != CellAlignment(node.Alignments, row, column) || !MatchArgument(row.Children[column], "}", "#"))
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
            bool MatchArgument(Node node, string close, string? separator)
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
                        var boundary = At(start, close) || separator is not null
                            && (separator == "#" ? start < notation.Length && notation[start] == '#' : At(start, separator));
                        return boundary ? Group(node) : Match(node, 0);
                    }
                }
                return false;
            }
            bool Base(Node node)
            {
                if (node.Text is not { } text) { return false; }
                if (node.Name == "mn")
                { return node.Style == "p" && text.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0 && Take(text); }
                if (node.Name != "mi" || text.Length != 1 || node.Style is not ("p" or "i")) { return false; }
                var italic = node.Style == "i";
                if (char.IsAsciiLetter(text[0])) { return italic && Take(text); }
                if (text == "∞") { return !italic && (Take("infinity") || Take("infty")); }
                var index = LowercaseGreek.IndexOf(text[0]);
                if (index >= 0) { return TakeGreek(GreekNames[index], false, italic); }
                index = UppercaseGreek.IndexOf(text[0]);
                if (index >= 0) { return TakeGreek(GreekNames[index], true, italic); }
                var variant = text[0] switch
                {
                    'ε' => "varepsilon", 'ϑ' => "vartheta", 'ϖ' => "varpi",
                    'ϱ' => "varrho", 'ς' => "varsigma", 'φ' => "varphi", _ => null
                };
                return variant is not null && TakeGreek(variant, false, italic);
            }
            bool TakeGreek(string name, bool uppercase, bool italic)
            {
                SkipSpace(ref offset);
                if (offset == notation.Length || notation[offset] != '%') { return false; }
                var start = offset + 1;
                // Writer's standard Greek catalog uses italic lowercase and upright
                // uppercase. The i-prefixed aliases explicitly request italic.
                if (italic && start < notation.Length && notation[start] == 'i' && HasName(start + 1)) { start++; }
                else if (italic == uppercase || !HasName(start)) { return false; }
                offset = start + name.Length;
                return true;

                bool HasName(int position)
                {
                    if (notation.Length - position < name.Length) { return false; }
                    for (var index = 0; index < name.Length; index++)
                    {
                        var expected = uppercase ? char.ToUpperInvariant(name[index]) : name[index];
                        if (notation[position + index] != expected) { return false; }
                    }
                    var end = position + name.Length;
                    return end == notation.Length || !char.IsLetterOrDigit(notation[end]);
                }
            }
            bool Group(Node node) => Take("{") && Match(node, 0) && Take("}");
            bool GroupedOrAtomic(Node node) => Take("{") ? Match(node, 0) && Take("}") : Base(node);
            bool GroupedOrScriptedAtom(Node node) => Take("{") ? Match(node, 0) && Take("}")
                : node.Name is "mi" or "mn" or "msub" or "msup" or "msubsup" && Match(node, 0);
            bool Sequence(IReadOnlyList<Node> nodes, int enclosingPrecedence)
            {
                if (nodes.Count == 2 && nodes[0] is { Name: "mo", Style: "p", Text: "+" or "-" or "−" })
                { return Match(nodes[0], 0) && GroupedOrScriptedAtom(nodes[1]); }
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
