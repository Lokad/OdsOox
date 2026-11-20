namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record LivePermutation(LetScope Scope, int InputBindings, string Items, string Chosen,
        CombinatorialOperand First, CombinatorialOperand Second, bool ShortNames);
    private readonly record struct PermutationArgument(int Position, LivePermutation Value);

    private static int PairedDataOffset(string name) => name == "FORECAST" ? 1 : 0;

    private MappedCall? DirectPermutationConsumer(MappedCall call, ReadOnlySpan<char> remaining)
    {
        var opening = call.Opening;
        for (var index = frames.Count - 1; index > 0; index--)
        {
            var frame = frames[index];
            if (frame.Start != opening || frame.Union) { return null; }
            remaining = remaining.TrimStart(" \t\r\n");
            if (remaining.IsEmpty) { return null; }
            if (frame.Function)
            {
                if (frame.Mapped is not { SharedPermutations: null } parent) { return null; }
                if (parent.Name == "SUMPRODUCT")
                {
                    return remaining[0] == ';' || remaining[0] == ')' && parent.FirstPermutation is not null ? parent : null;
                }
                if (!IsPairedStatistic(parent.Name)) { return null; }
                var offset = PairedDataOffset(parent.Name);
                return (parent.Arguments.Count - offset, remaining[0]) switch
                {
                    (0, ';') => parent,
                    (1, ')') when parent.FirstPermutation is not null => parent,
                    _ => null
                };
            }
            // Unwrap an argument enclosed in parentheses without admitting arithmetic.
            if (remaining[0] != ')') { return null; }
            remaining = remaining[1..];
            opening = frame.Start - 1;
        }
        return null;
    }

    private (string Left, string Right, string SameShape) BindSharedPermutations(LetScope scope, LivePermutation left, LivePermutation right)
    {
        scope.Append(left.Scope, left.InputBindings);
        scope.Append(right.Scope, right.InputBindings);
        var a = Align(left);
        var b = Align(right);
        // Stack on the other axis when the joined height would exceed the worksheet row bound.
        var vertical = scope.Bind("vertical", $"{a.Rows}+{b.Rows}<=1048576");
        var items = Stack(a.Items, b.Items);
        var chosen = Stack(a.Chosen, b.Chosen);
        var n = BindApproximateNonnegativeFloor(scope, "n", items, Binary64IntegralLimit, pointwise: true);
        var k = BindApproximateNonnegativeFloor(scope, "k", chosen, Binary64IntegralLimit, pointwise: true);
        var product = BindPermutationProduct(scope, n, k, left.ShortNames, compact: true);
        var domain = GuardPermutationDomain(items, chosen, n, k, product);
        var result = scope.Bind("result", KeepCombinatorialCoercionError(items, chosen, domain));

        var head = $"_xlfn.TAKE({result},{a.Rows},{a.Columns})";
        var tail = $"_xlfn.TAKE({result},IF({vertical},-{b.Rows},{b.Rows}),IF({vertical},{b.Columns},-{b.Columns}))";
        return (Slice("left", left, head), Slice("right", right, tail), $"AND({a.Rows}={b.Rows},{a.Columns}={b.Columns})");

        (string Items, string Chosen, string Rows, string Columns) Align(LivePermutation operand)
        {
            // Combining the two ISERROR arrays leaves an error only at a missing position.
            // Use the resulting rectangle to broadcast both operands before stacking.
            var present = scope.Bind("present", $"IFERROR(1+ISERROR({operand.Items})+ISERROR({operand.Chosen}),0)");
            var rows = scope.Bind("rows", $"IFERROR(ROWS({present}),1)");
            var columns = scope.Bind("columns", $"IFERROR(COLUMNS({present}),1)");
            var items = scope.Bind("items", $"IF({present},{operand.Items},#VALUE!)");
            var chosen = scope.Bind("chosen", $"IF({present},{operand.Chosen},#VALUE!)");
            return (items, chosen, rows, columns);
        }

        string Stack(string first, string second)
            => scope.Bind("stack", $"IF({vertical},_xlfn.VSTACK({first},{second}),_xlfn.HSTACK({first},{second}))");

        string Slice(string stem, LivePermutation operand, string value)
            => scope.Bind(stem, KeepCombinatorialEagerError(operand.First, operand.Second, operand.Items, operand.Chosen, value));
    }
}
