namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal sealed record OperatorSymbol(string Glyph, string Command, bool? ExplicitMovableLimits, bool Named)
    {
        public bool MovableLimits => ExplicitMovableLimits ?? Glyph is "∑" or "∏" or "∐";
    }

    internal sealed record OperatorApplication(
        Node Head, OperatorSymbol Symbol, OperatorBound? Lower, OperatorBound? Upper, Node? Operand, bool Centered)
    {
        public bool HasVerticalBounds => Lower is { Vertical: true } || Upper is { Vertical: true };
        public bool Mixed => Lower is { } lower && Upper is { } upper && lower.Vertical != upper.Vertical;
    }

    internal readonly record struct OperatorBound(Node Expression, bool Vertical);

    private sealed partial class Parser
    {
        private const string UnsupportedOverOrUnder =
            "This MathML over- or underscript has no qualified accent or limit mapping; the equation is omitted.";

        private static OperatorSymbol? ReadOperatorSymbol(string glyph, string? movableLimits)
        {
            var command = glyph switch
            {
                "∑" => "sum", "∏" => "prod", "∐" => "coprod",
                "∫" => "int", "∬" => "iint", "∭" => "iiint",
                "∮" => "lint", "∯" => "llint", "∰" => "lllint",
                _ => null
            };
            return command is null ? null : new(glyph, command,
                movableLimits is null ? null : movableLimits == "true", false);
        }

        private static OperatorSymbol? GetLimitSymbol(Node node, string element)
            => node.Symbol is { } symbol && (!symbol.Named || element == "munder") ? symbol : null;

        private static OperatorSymbol? ReadNamedLimit(string text)
        {
            var command = text switch { "lim" => "lim", "lim inf" => "liminf", "lim sup" => "limsup", _ => null };
            return command is null ? null : new(text, command, null, true);
        }

        // A single operator in an over- or underscript can supply the default
        // accent property. These bounds need an ordinary expression.
        private static bool IsOperatorBound(Node? bound)
        {
            while (bound is not null && (bound.Name is "msub" or "msup" or "msubsup" or "munder" or "mover" or "munderover" or "mmultiscripts"
                || bound.Name == "mrow" && bound.Children.Count == 1))
            { bound = bound.Children[0]; }
            return bound?.Name == "mo";
        }

        private OperatorApplication BindOperator(
            Node head, OperatorSymbol symbol, IReadOnlyList<Node> children, string element)
        {
            var vertical = element is "mover" or "munder" or "munderover";
            OperatorBound? lower = element is "munder" or "munderover" or "msub" or "msubsup" ? new(children[1], vertical) : null;
            OperatorBound? upper = element is "mover" or "munderover" or "msup" or "msubsup" ? new(children[^1], vertical) : null;
            return new(head, symbol, lower, upper, null, vertical && (displayMath || !symbol.MovableLimits));
        }

        private OperatorApplication? BindMixedBounds(string element, Node basis, Node script)
        {
            if (basis.Application is not { Symbol.Named: false, Operand: null } vertical) { return null; }
            vertical = PreserveOperatorPaint(vertical, basis.Paint);
            return element switch
            {
                "msup" when vertical is { Lower.Vertical: true, Upper: null } => vertical with { Upper = new(script, false) },
                "msub" when vertical is { Lower: null, Upper.Vertical: true } => vertical with { Lower = new(script, false) },
                _ => null
            };
        }

        private OperatorApplication? ApplyOperator(Node head, Node operand)
        {
            if (head.Application is { Operand: null } limits)
            { return PreserveOperatorPaint(limits, head.Paint) with { Operand = operand }; }
            if (head.Symbol is { Named: false } bare) { return new(head, bare, null, null, operand, false); }
            if (head.Name is "msub" or "msup" or "msubsup" && head.Children[0].Symbol is { Named: false } symbol)
            { return PreserveOperatorPaint(BindOperator(head.Children[0], symbol, head.Children, head.Name), head.Paint) with { Operand = operand }; }
            return null;
        }

        private OperatorApplication PreserveOperatorPaint(OperatorApplication application, MathPaint? inherited)
        {
            if (inherited is null) { return application; }
            return application with
            {
                Head = Paint(application.Head),
                Lower = Bound(application.Lower),
                Upper = Bound(application.Upper)
            };

            Node Paint(Node node)
            {
                if (node.Paint is not null) { return node; }
                Admit(512);
                return node with { Paint = inherited };
            }

            OperatorBound? Bound(OperatorBound? bound)
                => bound is { } value ? value with { Expression = Paint(value.Expression) } : null;
        }
    }
}
