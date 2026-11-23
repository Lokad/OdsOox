namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal sealed record OperatorSymbol(string Glyph, string Command, bool? ExplicitMovableLimits, bool Named)
    {
        public bool MovableLimits => ExplicitMovableLimits ?? Glyph is "∑" or "∏" or "∐";
    }

    internal sealed record OperatorApplication(
        Node Head, OperatorSymbol Symbol, Node? Lower, Node? Upper, Node? Operand, bool Vertical, bool Centered);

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

        // A single operator in an over- or underscript can supply the default
        // accent property. These bounds need an ordinary expression.
        private static bool IsOperatorBound(Node? bound)
        {
            while (bound is not null && (bound.Name is "msub" or "msup" or "msubsup" or "munder" or "mover" or "munderover"
                || bound.Name == "mrow" && bound.Children.Count == 1))
            { bound = bound.Children[0]; }
            return bound?.Name == "mo";
        }

        private OperatorApplication BindOperator(
            Node head, OperatorSymbol symbol, IReadOnlyList<Node> children, string element)
        {
            var lower = element is "munder" or "munderover" or "msub" or "msubsup" ? children[1] : null;
            var upper = element is "mover" or "munderover" or "msup" or "msubsup" ? children[^1] : null;
            var vertical = element is "mover" or "munder" or "munderover";
            return new(head, symbol, lower, upper, null, vertical, vertical && (displayMath || !symbol.MovableLimits));
        }

        private OperatorApplication? ApplyOperator(Node head, Node operand)
        {
            if (head.Application is { Operand: null } limits) { return limits with { Operand = operand }; }
            if (head.Symbol is { Named: false } bare) { return new(head, bare, null, null, operand, false, false); }
            if (head.Name is "msub" or "msup" or "msubsup" && head.Children[0].Symbol is { Named: false } symbol)
            { return BindOperator(head.Children[0], symbol, head.Children, head.Name) with { Operand = operand }; }
            return null;
        }
    }
}
