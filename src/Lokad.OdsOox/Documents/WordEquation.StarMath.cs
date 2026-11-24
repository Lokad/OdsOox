using System.Globalization;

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
        private static readonly string[] FunctionNames =
        [
            "arccos", "arccot", "arcosh", "arcoth", "arcsin", "arctan", "arsinh", "artanh",
            "cos", "cosh", "cot", "coth", "exp", "ln", "log", "sin", "sinh", "tan", "tanh"
        ];
        private static readonly (string Token, string Glyph)[] ProductOperators =
        [
            ("/", "/"), ("slash", "/"), ("times", "×"), ("cdot", "⋅"), ("*", "∗"), ("div", "÷"),
            ("bslash", "∖"), ("setminus", "∖"), ("widebslash", "∖")
        ];

        // Writer prefers the saved StarMath annotation when it differs from the
        // presentation tree. Verify the intersection whose token and grouping
        // semantics are identical before using that tree.
        private Node? VerifyStarMath(Node expression, string notation)
        {
            var cancellationToken = context.CancellationToken;
            var offset = 0;
            var unqualifiedStackAlignment = false;
            var fixedReverseSlash = false;
            var hasProduct = false;
            var productNesting = 0;
            MathStyleChange scopedStyle = default;
            var sizedNotation = false;
            var halfPoints = SourceSizes.Base;
            var mayHaveLines = expression.Matrix is not null
                ? notation.AsSpan().Contains("newline", StringComparison.OrdinalIgnoreCase)
                : notation.AsSpan().TrimEnd(" \t\r\n").EndsWith("newline", StringComparison.OrdinalIgnoreCase);
            var lineSyntax = mayHaveLines ? ReadLineSyntax() : default;
            var matched = lineSyntax switch
            {
                (0, _) => Match(expression, 0) ? expression : null,
                (1, true) when expression.Matrix is null || StartsTableTerm() => MatchSingleLine(expression),
                _ => expression.Matrix is { Columns.Count: 1 } lines && MatchLines(expression, lines) ? expression : null
            };
            if (matched is null || !Complete() || hasProduct && !FitsMathDepth(matched, MaximumMathDepth)) { return null; }
            if (unqualifiedStackAlignment)
            { context.Unsupported("A StarMath stack uses native Word array alignment instead of its authored column alignment."); }
            if (fixedReverseSlash)
            { context.Unsupported("A StarMath wide reverse slash uses a fixed reverse slash; both operands remain editable."); }
            WriterSizing |= sizedNotation;
            return matched;

            bool Match(Node node, int enclosingPrecedence)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (node.TokenFamily != MathFamily.Roman || (node.Paint is not null || node.Size is not null) && node.Name != "mstyle")
                { return false; }
                if (node.Fence is { } fence) { return fence.Paint is null && Delimiter(node, fence); }
                if (node.Matrix is { } matrix) { return Matrix(node, matrix); }
                if (node.Accent is { } accent)
                { return accent.Paint is null && accent.Kind != AccentKind.GroupingBrace && Take(accent.Command) && GroupedOrAtomic(node.Children[0]); }
                if (node.Application is { } application) { return Operator(node, application); }
                if (BraceAnnotation(node) is { } brace)
                {
                    var label = node.Children[1];
                    return ProductLeft(node.Children[0].Children[0]) && TakeIdentifier(brace.Command, StringComparison.OrdinalIgnoreCase)
                        && (label is { Name: "mrow", Children.Count: 0 } ? Take("{") && Take("}") : AtScriptSize(label, MathArgumentRole.Brace, Power));
                }
                if (node.Scripts is { } placement) { return MatchScripts(placement.Basis, placement.Slots); }
                return node.Name switch
                {
                    "mrow" or "mtd" => Sequence(node.Children, enclosingPrecedence, node),
                    "mfrac" => Fraction(node),
                    "mphantom" => Phantom(node.Children[0]),
                    "mstyle" => Styled(node),
                    "msqrt" => SquareRoot(node.Children),
                    "mroot" => TakeIdentifier("nroot", StringComparison.OrdinalIgnoreCase)
                        && AtScriptSize(node.Children[1], MathArgumentRole.Degree, Power) && Power(node.Children[0]),
                    "msub" or "msup" or "msubsup" => RightScripts(node),
                    "mi" or "mn" or "mtext" => Base(node),
                    "mo" when node.Style == "p" && node.Text is "+" or "=" or "−" or "-" => Take(node.Text == "−" ? "-" : node.Text),
                    "mo" when node.Style == "p" && node.Text == "→" => Take("toward"),
                    _ => false
                };
            }

            static Accent? BraceAnnotation(Node node)
                => node is { Name: "mover" or "munder", Scripts: not null } && node.Children[0].Name == node.Name
                    && node.Children[0].Accent is { Kind: AccentKind.GroupingBrace, Paint: null } brace ? brace : null;

            bool Fraction(Node node)
            {
                if (node.Fraction == FractionLayout.NoBar) { return false; }
                var (numerator, denominator) = (node.Children[0], node.Children[1]);
                if (node.Fraction == FractionLayout.Bar && TakeIdentifier("frac", StringComparison.OrdinalIgnoreCase))
                { return AtScriptSize(numerator, MathArgumentRole.Fraction, SumArgument) && AtScriptSize(denominator, MathArgumentRole.Fraction, SumArgument); }
                if (node.Fraction == FractionLayout.Bar)
                { return AtScriptSize(numerator, MathArgumentRole.Fraction, ProductLeft) && Take("over") && AtScriptSize(denominator, MathArgumentRole.Fraction, Power); }
                return ProductLeft(numerator) && TakeIdentifier("wideslash", StringComparison.OrdinalIgnoreCase) && Power(denominator);
            }

            bool SumArgument(Node node)
            {
                SkipSpace(ref offset);
                var afterGroup = offset < notation.Length && notation[offset] == '{' ? AfterGroup(offset) : -1;
                var wholeGroup = afterGroup >= 0 && !ContinuesSum(afterGroup);
                // A prefix fraction or binomial consumes a sum for each operand.
                // An ungrouped relation or juxtaposition would extend past that operand.
                if (!(wholeGroup ? Group(node) : Match(node, 1))) { return false; }
                SkipSpace(ref offset);
                return !ContinuesSum(offset);
            }

            bool ContinuesSum(int position)
                => position < notation.Length && (notation[position] is '+' or '-' or '&' || AtProductOperator(position)
                    || ScriptToken(position, out _) is not null || At(position, "over")
                    || AtIdentifier(position, "wideslash", StringComparison.OrdinalIgnoreCase)
                    || AtIdentifier(position, "overbrace", StringComparison.OrdinalIgnoreCase)
                    || AtIdentifier(position, "underbrace", StringComparison.OrdinalIgnoreCase));

            bool ProductLeft(Node node)
            {
                // Writer folds these product operators from the left. The
                // right operand is still one power or an explicit group.
                SkipSpace(ref offset);
                if (HasProductHead(node)) { return Match(node, 0); }
                return (node.Name == "mfrac" || BraceAnnotation(node) is not null)
                    && offset < notation.Length && notation[offset] != '{' ? Match(node, 0) : Power(node);
            }

            bool RightScripts(Node node)
            {
                var lower = node.Name == "msup" ? null : node.Children[1];
                var upper = node.Name == "msub" ? null : node.Children[^1];
                return MatchScripts(node.Children[0], new(lower, upper, null, null, null, null));
            }

            bool MatchScripts(Node basis, ScriptSlots slots)
            {
                if (slots is not { CenterLower: null, CenterUpper: null }
                    || BraceAnnotation(basis) is not null
                    || basis.Scripts is not { Slots: { RightLower: null, RightUpper: null, LeftLower: null, LeftUpper: null } } centered)
                { return GroupedOrAtomic(basis) && MatchScriptSlots(slots); }

                // Writer wraps the centered scripts before it adds left or right scripts in MathML.
                // In StarMath those slots can share one base or be separated by a braced base.
                var combined = slots with { CenterLower = centered.Slots.CenterLower, CenterUpper = centered.Slots.CenterUpper };
                if (!Take("{")) { return GroupedOrAtomic(centered.Basis) && MatchScriptSlots(combined); }
                var groupedBasis = Take("{");
                if (!Match(centered.Basis, 0) || groupedBasis && !Take("}")) { return false; }
                if (Take("}")) { return MatchScriptSlots(combined); }
                return (groupedBasis || centered.Basis.Fence is not null || centered.Basis.Name is "mi" or "mn" or "mtext")
                    && MatchScriptSlots(centered.Slots) && Take("}") && MatchScriptSlots(slots);
            }

            bool MatchScriptSlots(ScriptSlots slots)
            {
                var (rightLower, rightUpper, leftLower, leftUpper, centerLower, centerUpper) = slots;
                SkipSpace(ref offset);
                while (ScriptToken(offset, out var slot) is { } token)
                {
                    offset += token.Length;
                    if (!(slot switch
                    {
                        ScriptSlot.RightLower => Consume(ref rightLower, MathArgumentRole.Index),
                        ScriptSlot.RightUpper => Consume(ref rightUpper, MathArgumentRole.Index),
                        ScriptSlot.LeftLower => Consume(ref leftLower, MathArgumentRole.Index),
                        ScriptSlot.LeftUpper => Consume(ref leftUpper, MathArgumentRole.Index),
                        ScriptSlot.CenterLower => Consume(ref centerLower, MathArgumentRole.Limit),
                        ScriptSlot.CenterUpper => Consume(ref centerUpper, MathArgumentRole.Limit),
                        _ => false
                    })) { return false; }
                    SkipSpace(ref offset);
                }
                return rightLower is null && rightUpper is null && leftLower is null && leftUpper is null
                    && centerLower is null && centerUpper is null;

                bool Consume(ref Node? argument, MathArgumentRole role)
                {
                    if (argument is null || !AtScriptSize(argument, role, ScriptArgument)) { return false; }
                    argument = null;
                    return true;
                }
            }

            bool TakeScript(ScriptSlot slot)
            {
                SkipSpace(ref offset);
                var token = ScriptToken(offset, out var actual);
                if (token is null || slot != actual) { return false; }
                offset += token.Length;
                return true;
            }

            string? ScriptToken(int position, out ScriptSlot slot)
            {
                slot = ScriptSlot.RightLower;
                if (position == notation.Length) { return null; }
                switch (char.ToLowerInvariant(notation[position]))
                {
                    case '_': return "_";
                    case '^': slot = ScriptSlot.RightUpper; return "^";
                    case 'r':
                        if (IsMarker("rsub")) { return "rsub"; }
                        slot = ScriptSlot.RightUpper;
                        return IsMarker("rsup") ? "rsup" : null;
                    case 's':
                        if (IsMarker("sub")) { return "sub"; }
                        slot = ScriptSlot.RightUpper;
                        return IsMarker("sup") ? "sup" : null;
                    case 'l':
                        slot = ScriptSlot.LeftLower;
                        if (IsMarker("lsub")) { return "lsub"; }
                        slot = ScriptSlot.LeftUpper;
                        return IsMarker("lsup") ? "lsup" : null;
                    case 'c':
                        slot = ScriptSlot.CenterLower;
                        if (IsMarker("csub")) { return "csub"; }
                        slot = ScriptSlot.CenterUpper;
                        return IsMarker("csup") ? "csup" : null;
                    default: return null;
                }

                bool IsMarker(string token) => AtIdentifier(position, token, StringComparison.OrdinalIgnoreCase);
            }

            bool SquareRoot(IReadOnlyList<Node> children)
            {
                if (!TakeIdentifier("sqrt", StringComparison.OrdinalIgnoreCase)) { return false; }
                return children.Count == 1 ? Power(children[0])
                    : Take("{") && Sequence(children, 0, null) && Take("}");
            }

            bool Phantom(Node argument)
                => TakeIdentifier("phantom", StringComparison.OrdinalIgnoreCase)
                    && PrefixArgument(argument);

            bool Styled(Node node)
            {
                if (node.Size is { } size)
                {
                    if (node.Paint is not null || node.ScopedVariant is not null || !ReadStarMathSize(size, out var resolved)) { return false; }
                    var outerSize = halfPoints;
                    halfPoints = resolved;
                    try
                    {
                        if (!PrefixArgument(node.Children[0])) { return false; }
                        node.Size = new(resolved, FontSizeKind.Absolute);
                        node.WriterSize = true;
                        sizedNotation = true;
                        return true;
                    }
                    finally { halfPoints = outerSize; }
                }
                if (node.Paint is { } color)
                {
                    if (node.ScopedVariant is not null || !TakeIdentifier("color", StringComparison.OrdinalIgnoreCase)
                        || ReadStarMathColor() is not { } authored || authored.Rgb != color.Rgb
                        || color.Transparency != 0 && color.Transparency != authored.Transparency) { return false; }
                    if (!PrefixArgument(node.Children[0])) { return false; }
                    node.Paint = authored;
                    hasTransparency |= authored.Transparency != 0;
                    return true;
                }

                MathStyleChange change = default;
                var comparison = StringComparison.OrdinalIgnoreCase;
                // Writer collapses adjacent font commands into one mathvariant.
                // A command inside another group starts a distinct scope.
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (TakeIdentifier("bold", comparison)) { change = change.Then(new(MathTextStyle.Bold, MathTextStyle.Bold)); }
                    else if (TakeIdentifier("nbold", comparison)) { change = change.Then(new(MathTextStyle.Bold, MathTextStyle.Plain)); }
                    else if (TakeIdentifier("italic", comparison) || TakeIdentifier("ital", comparison))
                    { change = change.Then(new(MathTextStyle.Italic, MathTextStyle.Italic)); }
                    else if (TakeIdentifier("nitalic", comparison)) { change = change.Then(new(MathTextStyle.Italic, MathTextStyle.Plain)); }
                    else
                    {
                        var family = TakeWriterFont(notation, ref offset);
                        if (family == MathFamily.Roman) { break; }
                        change = change with { Family = family };
                    }
                }
                if (change == default || node.ScopedVariant != change.WriterVariant) { return false; }

                var outerStyle = scopedStyle;
                scopedStyle = outerStyle.Then(change);
                try
                {
                    if (!PrefixArgument(node.Children[0])) { return false; }
                    node.AuthoredStyle = change;
                    return true;
                }
                finally { scopedStyle = outerStyle; }
            }

            bool ReadStarMathSize(OdtFontSize presentation, out decimal resolved)
            {
                resolved = 0;
                if (!TakeIdentifier("size", StringComparison.OrdinalIgnoreCase)) { return false; }
                SkipSpace(ref offset);
                var operation = offset < notation.Length && notation[offset] is '+' or '-' or '*' or '/' ? notation[offset++] : '\0';
                SkipSpace(ref offset);
                var start = offset;
                while (offset < notation.Length && (char.IsAsciiDigit(notation[offset]) || notation[offset] == '.'))
                {
                    if (offset % 4096 == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                    offset++;
                }
                if (!TryPositiveDecimal(notation.AsSpan(start, offset - start), out var amount)) { return false; }
                if (operation is '*' or '/')
                {
                    if (presentation.Kind != FontSizeKind.Percentage || halfPoints <= 0
                        || (operation == '*' ? amount > 3276m / halfPoints : amount < halfPoints / 3276m)) { return false; }
                    // Writer exports both operations as factor * 100. Also accept the reciprocal spelling for division.
                    if (presentation.Value / 100 != amount
                        && (operation != '/' || presentation.Value != 100m / amount)) { return false; }
                    resolved = operation == '*' ? halfPoints * amount : halfPoints / amount;
                }
                else
                {
                    if (presentation.Kind != FontSizeKind.Absolute || amount > 1638) { return false; }
                    resolved = operation switch { '+' => halfPoints + amount * 2, '-' => halfPoints - amount * 2, _ => amount * 2 };
                    var exported = operation == '\0' ? resolved : decimal.Round(resolved / 2, 1, MidpointRounding.AwayFromZero) * 2;
                    if (exported != presentation.Value) { return false; }
                }
                return resolved is >= 2 and <= 3276;
            }

            bool AtScriptSize(Node node, MathArgumentRole role, Func<Node, bool> match)
            {
                var outer = halfPoints;
                halfPoints = SourceSizes.Apply(halfPoints, role);
                try { return match(node); }
                finally { halfPoints = outer; }
            }

            MathPaint? ReadStarMathColor()
            {
                var form = ReadColorToken();
                if (form.Equals("hex", StringComparison.OrdinalIgnoreCase))
                {
                    var text = ReadColorToken();
                    return text.Length <= 8 && TryHex(text, out var word)
                        ? new((int)(word & 0xFFFFFF), (byte)(word >> 24)) : null;
                }
                var rgba = form.Equals("rgba", StringComparison.OrdinalIgnoreCase);
                if (rgba || form.Equals("rgb", StringComparison.OrdinalIgnoreCase))
                {
                    byte transparency = 0;
                    if (!ColorByte(out var red) || !ColorByte(out var green) || !ColorByte(out var blue)
                        || rgba && !ColorByte(out transparency)) { return null; }
                    return new(red << 16 | green << 8 | blue, transparency);
                }
                return NamedMathColor(form) is { } named ? new(named, 0) : null;

                bool ColorByte(out byte value)
                    => byte.TryParse(ReadColorToken(), NumberStyles.None, CultureInfo.InvariantCulture, out value);

                ReadOnlySpan<char> ReadColorToken()
                {
                    SkipSpace(ref offset);
                    var start = offset;
                    while (offset < notation.Length && char.IsAsciiLetterOrDigit(notation[offset]))
                    {
                        if (offset % 4096 == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                        offset++;
                    }
                    return notation.AsSpan(start, offset - start);
                }
            }

            bool PrefixArgument(Node node)
                => node is { Name: "mrow", Children.Count: 0 } ? Take("{") && Take("}") : Power(node);

            bool Power(Node node)
            {
                SkipSpace(ref offset);
                if (offset < notation.Length && notation[offset] == '{')
                {
                    var following = AfterGroup(offset);
                    if (following < 0) { return false; }
                    // A script immediately after the group applies to its contents.
                    if (ScriptToken(following, out _) is null) { return Group(node); }
                }
                if (BraceAnnotation(node) is not null
                    || !(node.Fence is not null || node.Accent is not null || node.Matrix is not null || node.Application is not null || node.Scripts is not null
                    || node.Name == "mfrac" && node.Fraction == FractionLayout.Bar && AtIdentifier(offset, "frac", StringComparison.OrdinalIgnoreCase)
                    || node.Name is "mi" or "mn" or "mtext" or "msub" or "msup" or "msubsup" or "msqrt" or "mroot"
                    || IsScopedTerm(node) || IsSignedRow(node))
                    || !Match(node, 0)) { return false; }
                var end = offset;
                SkipSpace(ref end);
                return ScriptToken(end, out _) is null;
            }

            bool Operator(Node node, OperatorApplication application)
            {
                if (application.Head.Paint is not null || application.Head.Size is not null || application.Head.TokenFamily != MathFamily.Roman)
                { return false; }
                var (_, symbol, lower, upper, operand, _) = application;
                var vertical = application.HasVerticalBounds;
                if (vertical && !application.Centered && symbol.ExplicitMovableLimits == true) { return false; }
                if (!Take(symbol.Command)) { return false; }
                if (lower is { } first && TakeBound(first.Vertical, false, out var firstRelation))
                {
                    if (!MatchBound(first.Expression, firstRelation, first.Vertical)) { return false; }
                    lower = null;
                }
                if (upper is { } high && (!TakeBound(high.Vertical, true, out var upperRelation)
                    || !MatchBound(high.Expression, upperRelation, high.Vertical))) { return false; }
                if (lower is { } last && (!TakeBound(last.Vertical, false, out var lastRelation)
                    || !MatchBound(last.Expression, lastRelation, last.Vertical))) { return false; }
                if (operand is not null && !GroupedOrScriptedAtom(operand)) { return false; }
                if (vertical && !application.Centered) { node.Application = application with { Centered = true }; }
                return true;

                bool TakeBound(bool aboveOrBelow, bool upperBound, out bool relation)
                {
                    relation = aboveOrBelow && Take(upperBound ? "to" : "from");
                    return relation || TakeScript(aboveOrBelow ? (upperBound ? ScriptSlot.CenterUpper : ScriptSlot.CenterLower)
                        : (upperBound ? ScriptSlot.RightUpper : ScriptSlot.RightLower));
                }
                bool MatchBound(Node argument, bool relation, bool isVertical)
                    => AtScriptSize(argument, isVertical ? MathArgumentRole.Limit : MathArgumentRole.Index, relation ? GroupedOrScriptedAtom : ScriptArgument);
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
                        && MatchArgument(fence.Arguments[0], closing, null, 0) && Take(closing);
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
                    if (!MatchArgument(arguments[index], "right", "mline", 0)) { return false; }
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
                if (TakeIdentifier("binom", StringComparison.OrdinalIgnoreCase))
                {
                    if (matrix.Columns.Count != 1 || node.Children is not [ { Children: [var upper] } first, { Children: [var lower] } second ]
                        || CellAlignment(node.Alignments, first, 0) != ColumnAlignment.Center
                        || CellAlignment(node.Alignments, second, 0) != ColumnAlignment.Center
                        || !SumArgument(upper) || !SumArgument(lower)) { return false; }
                    node.Matrix = matrix with { Stack = true };
                    return true;
                }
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
                        if (ReadAlignment() != CellAlignment(node.Alignments, row, column) || !MatchArgument(row.Children[column], "}", "#", 0))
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

            (int Breaks, bool Trailing) ReadLineSyntax()
            {
                var breaks = 0;
                var functionName = false;
                for (var position = 0; position < notation.Length; position++)
                {
                    if (position % 4096 == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                    var character = notation[position];
                    if (character == '"')
                    {
                        var following = AfterQuoted(notation, position, null);
                        if (following < 0) { return default; }
                        position = following - 1;
                        functionName = false;
                        continue;
                    }
                    if (character == '{')
                    {
                        var following = AfterGroup(position);
                        if (following < 0) { return default; }
                        position = following - 1;
                        functionName = false;
                        continue;
                    }
                    if (!char.IsLetter(character) || position != 0 && (char.IsLetter(notation[position - 1]) || notation[position - 1] == '%'))
                    { continue; }
                    if (!functionName && AtIdentifier(position, "newline", StringComparison.OrdinalIgnoreCase))
                    {
                        breaks++;
                        var end = position + "newline".Length;
                        SkipSpace(ref end);
                        if (end == notation.Length) { return (breaks, true); }
                    }
                    functionName = !functionName && AtIdentifier(position, "func", StringComparison.OrdinalIgnoreCase);
                }
                return (breaks, false);
            }

            bool StartsTableTerm()
            {
                _ = ReadAlignment();
                SkipSpace(ref offset);
                var table = AtIdentifier(offset, "matrix", StringComparison.OrdinalIgnoreCase)
                    || AtIdentifier(offset, "stack", StringComparison.OrdinalIgnoreCase)
                    || AtIdentifier(offset, "binom", StringComparison.OrdinalIgnoreCase);
                offset = 0;
                return table;
            }

            Node? MatchSingleLine(Node node)
            {
                var alignment = ReadAlignment();
                if (node is not { Name: "mrow", Children.Count: 0 } && !MatchArgument(node, null, "newline", 0)) { return null; }
                if (!TakeIdentifier("newline", StringComparison.OrdinalIgnoreCase) || !Complete()) { return null; }
                Admit(1536);
                var centered = alignment == ColumnAlignment.Center;
                return new Node("mtable", null, "", [new Node("mtr", null, "", [node])])
                { Matrix = new([alignment], !centered, centered) { TrailingEmptyLine = true } };
            }

            bool MatchLines(Node node, MatrixLayout matrix)
            {
                // Writer omits the pending last blank line from MathML.
                var append = lineSyntax.Trailing && node.Children.Count == lineSyntax.Breaks;
                if (!append && node.Children.Count != lineSyntax.Breaks + 1) { return false; }
                for (var index = 0; index < node.Children.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (index != 0 && !TakeIdentifier("newline", StringComparison.OrdinalIgnoreCase)) { return false; }
                    var row = node.Children[index];
                    if (row.Children is not [var cell] || ReadAlignment() != CellAlignment(node.Alignments, row, 0)) { return false; }
                    if (cell.Children is [] or [{ Name: "mrow", Children.Count: 0 }]) { continue; }
                    var expression = cell.Children is [var child] ? child : cell;
                    if (!MatchArgument(expression, null, "newline", 0)) { return false; }
                }
                if (append && !TakeIdentifier("newline", StringComparison.OrdinalIgnoreCase)) { return false; }
                // A centered list of lines uses an equation array. A uniform side
                // alignment uses the native column alignment of a single-column matrix.
                node.Matrix = matrix with { Stack = !matrix.HasColumnAlignment, TrailingEmptyLine = append };
                return true;
            }

            ColumnAlignment ReadAlignment()
            {
                if (Take("alignl")) { return ColumnAlignment.Left; }
                if (Take("alignr")) { return ColumnAlignment.Right; }
                _ = Take("alignc");
                return ColumnAlignment.Center;
            }

            bool MatchArgument(Node node, string? close, string? separator, int enclosingPrecedence)
            {
                var start = offset;
                SkipSpace(ref start);
                // The token after the braces distinguishes a fraction numerator
                // from an entire cell or delimited argument.
                if (start == notation.Length || notation[start] != '{') { return Match(node, enclosingPrecedence); }
                var following = AfterGroup(start);
                if (following < 0) { return false; }
                var boundary = close is null ? following == notation.Length : At(following, close);
                boundary |= separator switch
                {
                    null => false,
                    "#" => following < notation.Length && notation[following] == '#',
                    "newline" => AtIdentifier(following, "newline", StringComparison.OrdinalIgnoreCase),
                    _ => At(following, separator)
                };
                // Juxtaposition handles and retains its own braces in an infix operand.
                var groupedProduct = enclosingPrecedence > 0 && node.Name is ("mrow" or "mtd")
                    && !IsSignedRow(node) && IsJuxtaposition(node.Children);
                return boundary && !groupedProduct ? Group(node) : Match(node, enclosingPrecedence);
            }

            int AfterGroup(int start)
            {
                var braces = 1;
                while (++start < notation.Length)
                {
                    if (start % 4096 == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                    if (notation[start] == '"')
                    {
                        var following = AfterQuoted(notation, start, null);
                        if (following < 0) { return -1; }
                        start = following - 1;
                        continue;
                    }
                    if (notation[start] == '{') { braces++; }
                    else if (notation[start] == '}' && --braces == 0)
                    {
                        start++;
                        SkipSpace(ref start);
                        return start;
                    }
                }
                return -1;
            }
            bool Base(Node node)
            {
                if (node.Paint is not null || node.Size is not null || node.TokenFamily != MathFamily.Roman) { return false; }
                if (node.Text is not { } text) { return false; }
                if (node.Name == "mn") { return node.Style == "p" && TakeNumber(text); }
                if (node.Name == "mtext")
                {
                    var literal = node.LiteralText ?? text;
                    if (!TakeQuoted(literal)) { return false; }
                    node.Text = literal;
                    return true;
                }
                if (node.Name != "mi" || node.Style is not ("p" or "i")) { return false; }
                var italic = node.Style == "i";
                if (text == "∞") { return !italic && (Take("infinity") || Take("infty")); }
                var slantSpecified = (scopedStyle.Axes & MathTextStyle.Italic) != 0;
                if (slantSpecified && italic != ((scopedStyle.Value & MathTextStyle.Italic) != 0)) { return false; }
                if (char.IsAsciiLetter(text[0]))
                {
                    if (!slantSpecified && !italic) { return Function(text); }
                    if (slantSpecified)
                    {
                        var start = offset;
                        if (Function(text)) { return true; }
                        offset = start;
                    }
                }
                if (text.Length == 2 && text[0] == 'd' && char.IsAsciiLetter(text[1]))
                { return TakeIdentifier(text, StringComparison.Ordinal); }
                if (text.Length != 1) { return false; }
                if (char.IsAsciiLetter(text[0])) { return TakeIdentifier(text, StringComparison.Ordinal); }
                var index = LowercaseGreek.IndexOf(text[0]);
                if (index >= 0) { return Greek(GreekNames[index], false); }
                index = UppercaseGreek.IndexOf(text[0]);
                if (index >= 0) { return Greek(GreekNames[index], true); }
                var variant = text[0] switch
                {
                    'ε' => "varepsilon", 'ϑ' => "vartheta", 'ϖ' => "varpi",
                    'ϱ' => "varrho", 'ς' => "varsigma", 'φ' => "varphi", _ => null
                };
                return variant is not null && Greek(variant, false);

                bool Greek(string name, bool uppercase) => TakeGreek(name, uppercase, italic)
                    || slantSpecified && TakeGreek(name, uppercase, !italic);
            }

            bool Function(string name)
            {
                var builtin = FunctionNames.AsSpan().Contains(name);
                if (builtin && TakeIdentifier(name, StringComparison.OrdinalIgnoreCase)) { return true; }
                if (!TakeIdentifier("func", StringComparison.OrdinalIgnoreCase)) { return false; }
                SkipSpace(ref offset);
                if (offset < notation.Length && notation[offset] == '"')
                { return TakeQuoted(name); }
                // Writer folds reserved keywords even after an explicit func.
                // A lowercase word or a single ASCII letter has unambiguous spelling.
                if (builtin) { return TakeIdentifier(name, StringComparison.OrdinalIgnoreCase); }
                return (name.AsSpan().IndexOfAnyExceptInRange('a', 'z') < 0 || name.Length == 1)
                    && TakeIdentifier(name, StringComparison.Ordinal);
            }

            bool TakeQuoted(string text)
            {
                SkipSpace(ref offset);
                if (offset == notation.Length || notation[offset] != '"') { return false; }
                var following = AfterQuoted(notation, offset, text);
                if (following < 0) { return false; }
                offset = following;
                return true;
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
            bool GroupedOrAtomic(Node node) => Take("{") ? Match(node, 0) && Take("}")
                : node.Fence is not null || IsScopedTerm(node) ? Match(node, 0) : Base(node);
            bool GroupedOrScriptedAtom(Node node) => Take("{") ? Match(node, 0) && Take("}")
                : (node.Fence is not null || node.Name is "mi" or "mn" or "mtext" or "msub" or "msup" or "msubsup" || IsScopedTerm(node)) && Match(node, 0);
            static bool IsScopedTerm(Node node) => node.Name is "mphantom" or "mstyle";
            bool ScriptArgument(Node node)
            {
                if (Take("{")) { return Match(node, 0) && Take("}"); }
                if (node.Fence is not null || node.Name is "msqrt" or "mroot" || IsScopedTerm(node) || IsSignedRow(node)) { return Match(node, 0); }
                if (node.Name != "mrow" || node.Children.Count < 2)
                { return Base(node) && (!CompactAtom(node) || !ContinuesCompactScript()); }

                // Writer puts contiguous plain names and numbers in the same
                // script. A space ends the script, as in x^2 y versus x^2y.
                for (var index = 0; index < node.Children.Count; index++)
                {
                    var item = node.Children[index];
                    if (index != 0 && !ContinuesCompactScript() || !CompactAtom(item) || !Base(item)) { return false; }
                }
                return !ContinuesCompactScript();
            }
            bool ContinuesCompactScript()
            {
                if (offset == notation.Length) { return false; }
                var next = notation[offset];
                if (!char.IsLetter(next))
                { return char.IsDigit(next) || next == '.' && IsDigitAt(notation.AsSpan(), offset + 1); }
                if (ScriptToken(offset, out _) is not null || AtIdentifier(offset, "func", StringComparison.OrdinalIgnoreCase)
                    || AtIdentifier(offset, "sqrt", StringComparison.OrdinalIgnoreCase)
                    || AtIdentifier(offset, "nroot", StringComparison.OrdinalIgnoreCase)) { return false; }
                foreach (var name in FunctionNames)
                {
                    if (AtIdentifier(offset, name, StringComparison.OrdinalIgnoreCase)) { return false; }
                }
                return true;
            }
            static bool CompactAtom(Node node) => node.Name == "mn"
                || node is { Name: "mi", Style: "i", Text: { } text } && char.IsAsciiLetter(text[0]);
            bool Sequence(IReadOnlyList<Node> nodes, int enclosingPrecedence, Node? owner)
            {
                if (nodes.Count == 2 && IsSign(nodes[0]))
                {
                    var operand = nodes[1];
                    if (!Match(nodes[0], 0) || !Power(operand)) { return false; }
                    if (operand.Name == "mrow" && IsJuxtaposition(operand.Children)) { operand.PreserveGrouping = true; }
                    return true;
                }
                if (IsJuxtaposition(nodes)) { return Juxtaposition(nodes, enclosingPrecedence, owner); }
                if (nodes.Count % 2 == 0) { return false; }
                if (owner is not null && HasProductHead(owner))
                {
                    var index = 0;
                    if (enclosingPrecedence >= 3 || ReadProduct(nodes, ref index, false) is not { } product || index != nodes.Count) { return false; }
                    owner.Product = product;
                    hasProduct = true;
                    return true;
                }
                for (var index = 1; index < nodes.Count; index += 2)
                {
                    if (OperatorPrecedence(nodes[index]) <= enclosingPrecedence) { return false; }
                }
                for (var index = 0; index < nodes.Count; index += 2)
                {
                    if (nodes[index].Name == "mo") { return false; }
                    var left = index == 0 ? enclosingPrecedence : OperatorPrecedence(nodes[index - 1]);
                    var right = index + 1 == nodes.Count ? enclosingPrecedence : OperatorPrecedence(nodes[index + 1]);
                    var precedence = Math.Max(left, right);
                    if (index + 1 < nodes.Count && nodes[index + 1].Text is { } token)
                    {
                        var following = token switch { "−" => "-", "→" => "toward", _ => token };
                        if (!MatchArgument(nodes[index], following, null, precedence)) { return false; }
                    }
                    else if (!Match(nodes[index], precedence)) { return false; }
                    if (index + 1 < nodes.Count && !Match(nodes[index + 1], 0)) { return false; }
                }
                return true;
            }

            Node? ReadProduct(IReadOnlyList<Node> nodes, ref int index, bool grouped)
            {
                if (productNesting == MaximumMathDepth) { return null; }
                productNesting++;
                try
                {
                    if (ReadProductOperand(nodes, ref index, true, grouped) is not { } left) { return null; }
                    List<Node>? row = null;
                    while (index < nodes.Count)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        SkipSpace(ref offset);
                        if (offset == notation.Length || notation[offset] == '}') { break; }
                        var op = nodes[index++];
                        if (!TakeProductOperator(op) || ReadProductOperand(nodes, ref index, false, false) is not { } right) { return null; }
                        if (op.Text == "/")
                        {
                            Admit(512);
                            var numerator = row is null ? left : new Node("mrow", null, "", row);
                            left = new Node("mfrac", null, "", [numerator, right]) { Fraction = FractionLayout.Linear };
                            row = null;
                        }
                        else
                        {
                            if (row is null)
                            {
                                Admit(512);
                                row = [left];
                            }
                            Admit(64);
                            row.Add(op);
                            row.Add(right);
                        }
                    }
                    return row is null ? left : new Node("mrow", null, "", row);
                }
                finally { productNesting--; }
            }

            Node? ReadProductOperand(IReadOnlyList<Node> nodes, ref int index, bool first, bool grouped)
            {
                if (index == nodes.Count || nodes[index].Name == "mo") { return null; }
                var node = nodes[index];
                SkipSpace(ref offset);
                if (first && HasProductHead(node)) { return Match(node, 0) ? nodes[index++] : null; }
                if (offset < notation.Length && notation[offset] == '{')
                {
                    var following = AfterGroup(offset);
                    if (following < 0) { return null; }
                    // The opening braces may instead cover the numerator of a
                    // stored fraction or the base of an explicitly scripted atom.
                    if (first && BeginsStoredProductTail(node, following)) { return Match(node, 0) ? nodes[index++] : null; }
                    if (ScriptToken(following, out _) is null)
                    {
                        offset++;
                        if (ReadProduct(nodes, ref index, true) is not { } group || !Take("}")) { return null; }
                        if (group is { Name: "mrow", Children.Count: > 1 }) { group.PreserveGrouping = true; }
                        return group;
                    }
                }
                if (grouped && node.Name is ("mrow" or "mtd") && !IsSignedRow(node))
                {
                    // A sum can be a single power only when these braces
                    // cover it completely before the next product operator.
                    if (!Match(node, 0)) { return null; }
                    SkipSpace(ref offset);
                    return At(offset, "}") ? nodes[index++] : null;
                }
                var matched = first && (node.Name == "mfrac" || BraceAnnotation(node) is not null) ? Match(node, 0) : Power(node);
                return matched ? nodes[index++] : null;
            }

            bool BeginsStoredProductTail(Node node, int position)
                => node.Name == "mfrac" && (node.Fraction == FractionLayout.Bar ? At(position, "over")
                    : node.Fraction == FractionLayout.Skewed && AtIdentifier(position, "wideslash", StringComparison.OrdinalIgnoreCase))
                    || BraceAnnotation(node) is { } brace && AtIdentifier(position, brace.Command, StringComparison.OrdinalIgnoreCase);

            static bool HasProductHead(Node node)
                => node.Name is ("mrow" or "mtd") && node.Children.Count >= 3 && IsProductOperator(node.Children[1]);

            static bool IsProductOperator(Node node)
                => node is { Name: "mo", Style: "p", Role: FenceRole.None, Paint: null, Size: null, Text: "/" or "×" or "⋅" or "∗" or "÷" or "∖" };

            bool TakeProductOperator(Node node)
            {
                if (!IsProductOperator(node)) { return false; }
                foreach (var (token, glyph) in ProductOperators)
                {
                    if (node.Text != glyph || !AtProductToken(offset, token)) { continue; }
                    offset += token.Length;
                    fixedReverseSlash |= token == "widebslash";
                    return true;
                }
                return false;
            }

            bool AtProductOperator(int position)
            {
                foreach (var (token, _) in ProductOperators)
                { if (AtProductToken(position, token)) { return true; } }
                return false;
            }

            bool AtProductToken(int position, string token)
                => char.IsAsciiLetter(token[0]) ? AtIdentifier(position, token, StringComparison.OrdinalIgnoreCase) : At(position, token);

            bool FitsMathDepth(Node node, int remaining)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (remaining == 0) { return false; }
                if (node.Product is { } product) { return FitsMathDepth(product, remaining - 1); }
                foreach (var child in node.Fence?.Arguments ?? node.Children)
                { if (!FitsMathDepth(child, remaining - 1)) { return false; } }
                return true;
            }

            bool Juxtaposition(IReadOnlyList<Node> terms, int enclosingPrecedence, Node? owner)
            {
                // StarMath places adjacent complete relations in a row. Braces
                // are required when that row is a term of a tighter operator.
                var grouped = enclosingPrecedence > 0;
                if (grouped && !Take("{")) { return false; }
                for (var index = 0; index < terms.Count; index++)
                {
                    var term = terms[index];
                    if (term.Name == "mo") { return false; }
                    SkipSpace(ref offset);
                    if (index != 0 && offset < notation.Length && notation[offset] is '+' or '-') { return false; }
                    var signed = IsSignedRow(term);
                    var relation = term.Name is "mrow" or "mtd" && term.Children.Count >= 3
                        && OperatorPrecedence(term.Children[1]) > 0;
                    var groupedTerm = offset < notation.Length && notation[offset] == '{'
                        && (signed || relation && EnclosesAdjacentRelation());
                    if (!(groupedTerm ? Group(term) : Match(term, 0))) { return false; }
                    if (signed || relation) { term.PreserveGrouping = true; }
                }
                if (grouped && !Take("}")) { return false; }
                if (grouped && owner is not null) { owner.PreserveGrouping = true; }
                return true;
            }
            bool EnclosesAdjacentRelation()
            {
                var following = AfterGroup(offset);
                // An operator after the closing brace belongs to the relation
                // or its leading operand, so that brace does not wrap the row.
                return following >= 0 && (following == notation.Length
                    || notation[following] != '=' && !ContinuesSum(following) && !At(following, "toward"));
            }
            static bool IsJuxtaposition(IReadOnlyList<Node> terms) => terms.Count > 1 && terms[1].Name != "mo";
            static bool IsSignedRow(Node node) => node.Name == "mrow" && node.Children.Count == 2 && IsSign(node.Children[0]);
            static bool IsSign(Node node) => node is { Name: "mo", Style: "p", Text: "+" or "-" or "−" };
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
            bool TakeIdentifier(string atom, StringComparison comparison)
            {
                SkipSpace(ref offset);
                if (!AtIdentifier(offset, atom, comparison)) { return false; }
                offset += atom.Length;
                return true;
            }
            bool AtIdentifier(int position, string atom, StringComparison comparison)
                => IsWriterIdentifier(notation, position, atom, comparison);
            bool TakeNumber(string number)
            {
                SkipSpace(ref offset);
                var token = notation.AsSpan(offset);
                var end = 0;
                var digits = false;
                var decimalPoint = false;
                // Writer uses a dot as its decimal point and also accepts
                // legacy comma groups. Preserve the spelling of the entire token.
                for (; end < token.Length; end++)
                {
                    if (end % 4096 == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                    var current = token[end];
                    if (char.IsAsciiDigit(current)) { digits = true; }
                    else if (current == '.' && !decimalPoint) { decimalPoint = true; }
                    else if (digits && current is 'e' or 'E')
                    {
                        var exponent = end + 1;
                        var signed = exponent < token.Length && token[exponent] is '+' or '-';
                        if (signed) { exponent++; }
                        if (!IsDigitAt(token, exponent))
                        {
                            if (signed) { return false; }
                            break;
                        }
                        end = exponent - 1;
                    }
                    else if (current != ',' || !digits || !IsDigitAt(token, end + 1)) { break; }
                    if (end >= number.Length) { return false; }
                }
                if (!digits || end != number.Length || !token[..end].SequenceEqual(number)) { return false; }
                offset += end;
                return true;
            }
            static bool IsDigitAt(ReadOnlySpan<char> text, int position)
                => position < text.Length && char.IsAsciiDigit(text[position]);
            bool At(int position, string token)
            {
                if (!notation.AsSpan(position).StartsWith(token, StringComparison.Ordinal)) { return false; }
                var next = position + token.Length;
                return next == notation.Length || (token[^1] == '#' ? notation[next] != '#'
                    : !char.IsAsciiLetterOrDigit(token[^1]) || !char.IsAsciiLetterOrDigit(notation[next]));
            }
            void SkipSpace(ref int position) => SkipWriterSpace(notation, ref position);
        }

        private MathSettings WriterFontSettings(string notation)
        {
            if (!notation.AsSpan().Contains("font", StringComparison.OrdinalIgnoreCase)) { return MathSettings.None; }
            var settings = MathSettings.None;
            for (var position = 0; position < notation.Length; position++)
            {
                if (position % 4096 == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
                if (notation[position] == '"')
                {
                    var after = AfterQuoted(notation, position, null);
                    if (after < 0) { break; }
                    position = after - 1;
                    continue;
                }
                if (notation[position] is not ('f' or 'F') || position != 0 && (char.IsLetter(notation[position - 1]) || notation[position - 1] == '%'))
                { continue; }
                var end = position;
                var family = TakeWriterFont(notation, ref end);
                settings |= family switch
                {
                    MathFamily.Serif => MathSettings.Serif,
                    MathFamily.SansSerif => MathSettings.SansSerif,
                    MathFamily.Monospace => MathSettings.Monospace,
                    _ => MathSettings.None
                };
                if (end != position) { position = end - 1; }
            }
            return settings;
        }

        private MathFamily TakeWriterFont(string notation, ref int offset)
        {
            const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
            if (!IsWriterIdentifier(notation, offset, "font", comparison)) { return MathFamily.Roman; }
            var start = offset + "font".Length;
            SkipWriterSpace(notation, ref start);
            if (IsWriterIdentifier(notation, start, "sans", comparison)) { offset = start + "sans".Length; return MathFamily.SansSerif; }
            if (IsWriterIdentifier(notation, start, "serif", comparison)) { offset = start + "serif".Length; return MathFamily.Serif; }
            if (IsWriterIdentifier(notation, start, "fixed", comparison)) { offset = start + "fixed".Length; return MathFamily.Monospace; }
            return MathFamily.Roman;
        }

        private static bool IsWriterIdentifier(string notation, int position, string atom, StringComparison comparison)
        {
            var trailing = notation.AsSpan(position);
            return trailing.StartsWith(atom, comparison) && (trailing.Length == atom.Length || !char.IsLetter(trailing[atom.Length]));
        }

        private void SkipWriterSpace(string notation, ref int position)
        {
            while (position < notation.Length && notation[position] is ' ' or '\t' or '\r' or '\n')
            {
                if (position % 4096 == 0) { context.CancellationToken.ThrowIfCancellationRequested(); }
                position++;
            }
        }

        private int AfterQuoted(string notation, int start, string? expected)
        {
            var matched = 0;
            var checkAt = start + 1;
            for (var position = start + 1; position < notation.Length; position++)
            {
                if (position >= checkAt)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    checkAt = position + 4096;
                }
                var character = notation[position];
                if (character == '"') { return expected is null || matched == expected.Length ? position + 1 : -1; }
                if (character == '\\' && position + 1 < notation.Length && notation[position + 1] == '"')
                {
                    position++;
                    character = '"';
                }
                if (expected is not null && (matched == expected.Length || expected[matched++] != character)) { return -1; }
            }
            return -1;
        }
    }
}
