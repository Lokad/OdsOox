namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal enum ScriptSlot { RightLower, RightUpper, LeftLower, LeftUpper, CenterLower, CenterUpper }

    internal readonly record struct ScriptSlots(
        Node? RightLower, Node? RightUpper, Node? LeftLower, Node? LeftUpper, Node? CenterLower, Node? CenterUpper);

    internal sealed record PlacedScripts(Node Basis, ScriptSlots Slots);

    private sealed partial class Parser
    {
        private Node? ReadMultiscripts(List<Node> children)
        {
            if (children.Count == 0 || children[0].Name is "mprescripts" or "none")
            { context.Invalid("MathML multiscripts require a base expression."); }
            var marker = children.FindIndex(static child => child.Name == "mprescripts");
            var right = (marker < 0 ? children.Count : marker) - 1;
            var left = marker < 0 ? 0 : children.Count - marker - 1;
            if (right % 2 != 0 || left % 2 != 0
                || marker >= 0 && children.FindIndex(marker + 1, static child => child.Name == "mprescripts") >= 0)
            { context.Invalid("MathML multiscript slots must be paired, with at most one prescript marker."); }
            if (right > 2 || left > 2)
            {
                context.Unsupported("More than one MathML script pair on either side has no native mapping; the equation is omitted.");
                return null;
            }
            var basis = children[0];
            var slots = new ScriptSlots(right == 2 ? Slot(1) : null, right == 2 ? Slot(2) : null,
                left == 2 ? Slot(marker + 1) : null, left == 2 ? Slot(marker + 2) : null, null, null);
            return slots == default ? basis : new Node("mmultiscripts", null, "", children) { Scripts = new(basis, slots) };

            Node? Slot(int index) => children[index].Name == "none" ? null : children[index];
        }
    }
}
