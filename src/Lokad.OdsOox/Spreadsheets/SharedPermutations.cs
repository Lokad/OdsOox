using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record LivePermutation(LetScope Scope, int InputBindings, string Items, string Chosen,
        CombinatorialOperand First, CombinatorialOperand Second, bool ShortNames);
    private readonly record struct PermutationArgument(int Position, LivePermutation Value, int? ProductStart);
    private readonly record struct PermutationCapture(MappedCall Consumer, PermutationArgument? Earlier, int? ProductStart);
    private readonly record struct AlignedPermutation(string Items, string Chosen, string Rows, string Columns, int? KnownRows);
    private readonly record struct BoundPermutation(string Value, string Rows, string Columns);

    private static int PairedDataOffset(string name) => name == "FORECAST" ? 1 : 0;

    private PermutationCapture? FindPermutationConsumer(MappedCall call, ReadOnlySpan<char> remaining)
    {
        var opening = call.Opening;
        var startsProduct = false;
        int? productStart = null;
        for (var index = frames.Count - 1; index > 0; index--)
        {
            var frame = frames[index];
            if (frame.Union) { return null; }
            remaining = remaining.TrimStart(" \t\r\n");
            if (remaining.IsEmpty) { return null; }
            var next = remaining[0];
            if (frame.Start != opening)
            {
                if (productStart is not null || startsProduct || opening <= frame.Start + 1 || tokens[opening - 1].Text != "*")
                { return null; }
                var (first, end) = Unwrap((frame.Start, opening - 1));
                if (end != first + 1) { return null; }
                productStart = first;
            }
            startsProduct |= productStart is null && next == '*';
            if (frame.Function)
            {
                if (frame.Mapped is not { } parent) { return null; }
                if (parent.SharedPermutations is { } shared)
                {
                    return parent.Name == "SUMPRODUCT" && shared[0].ProductStart is null
                        && !startsProduct && productStart is null && next is ';' or ')'
                        ? new(parent, shared[0], null) : null;
                }
                if (parent.Name == "SUMPRODUCT")
                {
                    if (startsProduct) { return new(parent, null, call.Opening); }
                    var earlier = parent.FirstPermutation;
                    if (productStart is { } product)
                    {
                        return next is ';' or ')' && earlier is { } left && left.ProductStart == product
                            && left.Position == parent.Arguments.Count ? new(parent, left, null) : null;
                    }
                    var direct = earlier is { ProductStart: null } ? earlier : null;
                    return next == ';' || next == ')' && direct is not null ? new(parent, direct, null) : null;
                }
                if (startsProduct || productStart is not null || !IsPairedStatistic(parent.Name)) { return null; }
                var offset = PairedDataOffset(parent.Name);
                return (parent.Arguments.Count - offset, next) switch
                {
                    (0, ';') => new(parent, null, null),
                    (1, ')') when parent.FirstPermutation is { } left => new(parent, left, null),
                    _ => null
                };
            }
            // For a left factor, the rest of the product is still unread. Its
            // right factor verifies the complete argument before either is shared.
            if (!startsProduct)
            {
                if (next != ')') { return null; }
                remaining = remaining[1..];
            }
            opening = frame.Start - 1;
        }
        return null;
    }

    private BoundPermutation[] BindSharedPermutations(LetScope scope, IReadOnlyList<PermutationArgument> permutations,
        bool keepMissingPositions)
    {
        foreach (var argument in permutations) { scope.Append(argument.Value.Scope, argument.Value.InputBindings); }
        var aligned = permutations.Select(argument => Align(argument.Value)).ToArray();
        // Stack on the other axis when the joined height would exceed the worksheet row bound.
        bool? vertical = aligned.Length > 2 && aligned.All(operand => operand.KnownRows.HasValue)
            ? aligned.Sum(operand => operand.KnownRows.GetValueOrDefault()) <= 1048576
            : null;
        var orientation = vertical is null
            ? scope.Bind("vertical", $"{string.Join('+', aligned.Select(operand => operand.Rows))}<=1048576")
            : "";
        var items = Stack(aligned.Select(operand => operand.Items));
        var chosen = Stack(aligned.Select(operand => operand.Chosen));
        var n = BindApproximateNonnegativeFloor(scope, "n", items, Binary64IntegralLimit, pointwise: true);
        var k = BindApproximateNonnegativeFloor(scope, "k", chosen, Binary64IntegralLimit, pointwise: true);
        var product = BindPermutationProduct(scope, n, k, permutations[0].Value.ShortNames, compact: true);
        var domain = GuardPermutationDomain(items, chosen, n, k, product);
        var result = scope.Bind("result", KeepCombinatorialCoercionError(items, chosen, domain));

        var restored = new BoundPermutation[aligned.Length];
        var first = aligned[0];
        restored[0] = Slice(0, $"_xlfn.TAKE({result},{first.Rows},{first.Columns})");
        var previousRows = first.Rows;
        var previousColumns = first.Columns;
        for (var index = 1; index < aligned.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var operand = aligned[index];
            var packed = result;
            if (index < aligned.Length - 1)
            {
                // Take the prefix ending at this factor, then slice its trailing rows or columns.
                previousRows = End("rows", previousRows, operand.Rows);
                previousColumns = End("columns", previousColumns, operand.Columns);
                packed = $"_xlfn.TAKE({result},{OnAxis(previousRows, operand.Rows)},{OnAxis(operand.Columns, previousColumns)})";
            }
            restored[index] = Slice(index, $"_xlfn.TAKE({packed},{OnAxis("-" + operand.Rows, operand.Rows)},{OnAxis(operand.Columns, "-" + operand.Columns)})");
        }
        return restored;

        AlignedPermutation Align(LivePermutation operand)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if ((keepMissingPositions || permutations.Count > 2) && operand.First.Extent is { } extent && extent == operand.Second.Extent)
            {
                return new(operand.Items, operand.Chosen, Dimension(extent.Rows), Dimension(extent.Columns), extent.Rows);
            }
            // Combining the two ISERROR arrays leaves an error only at a missing position.
            // Use the resulting rectangle to broadcast both operands before stacking.
            var present = scope.Bind("present", $"IFERROR(1+ISERROR({operand.Items})+ISERROR({operand.Chosen}),0)");
            var rows = scope.Bind("rows", $"IFERROR(ROWS({present}),1)");
            var columns = scope.Bind("columns", $"IFERROR(COLUMNS({present}),1)");
            var items = scope.Bind("items", $"IF({present},{operand.Items},#VALUE!)");
            var chosen = scope.Bind("chosen", $"IF({present},{operand.Chosen},#VALUE!)");
            return new(items, chosen, rows, columns, null);
        }

        string Stack(IEnumerable<string> operands)
        {
            var arguments = string.Join(',', operands);
            return scope.Bind("stack", OnAxis($"_xlfn.VSTACK({arguments})", $"_xlfn.HSTACK({arguments})"));
        }

        string OnAxis(string rows, string columns)
            => vertical switch { true => rows, false => columns, null => $"IF({orientation},{rows},{columns})" };

        string End(string stem, string prefixLength, string extent)
        {
            if (int.TryParse(prefixLength, NumberStyles.None, CultureInfo.InvariantCulture, out var firstLength)
                && int.TryParse(extent, NumberStyles.None, CultureInfo.InvariantCulture, out var length))
            { return Dimension(firstLength + length); }
            return scope.Bind(stem, $"{prefixLength}+{extent}");
        }

        BoundPermutation Slice(int index, string value)
        {
            var operand = permutations[index].Value;
            var resultWithErrors = KeepCombinatorialEagerError(operand.First, operand.Second, operand.Items, operand.Chosen, value);
            if (keepMissingPositions && !operand.First.IsScalar && !operand.Second.IsScalar)
            {
                // Calc can shorten an intermediate array to its overlap. Restore
                // missing positions inside each product before multiplying them.
                resultWithErrors = KeepMissingArrayPositions(scope, operand.Items, operand.Chosen, resultWithErrors,
                    operand.First.Extent, operand.Second.Extent);
            }
            // Direct SUMPRODUCT arguments consume each slice once.
            var expression = permutations.Count > 2 ? resultWithErrors : scope.Bind("slice", resultWithErrors);
            return new(expression, aligned[index].Rows, aligned[index].Columns);
        }
    }

    private static string MultiplyPermutations(LetScope scope, LivePermutation first, LivePermutation second, string left, string right)
    {
        var a = PermutationExtent(first);
        var b = PermutationExtent(second);
        var product = left + "*" + right;
        if (a is { } x && b is { } y && BroadcastCompatible(x.Rows, y.Rows) && BroadcastCompatible(x.Columns, y.Columns))
        { return product; }

        // Calc multiplies over the shared positions on unequal non-singleton
        // axes. Excel pads them with errors, so retain only the shared rectangle.
        var rows = Overlap("r", "ROWS", a?.Rows, b?.Rows);
        if (a?.Columns == 1 || b?.Columns == 1 || a?.Columns is { } width && width == b?.Columns)
        { return $"_xlfn.TAKE({product},{rows})"; }
        var columns = Overlap("c", "COLUMNS", a?.Columns, b?.Columns);
        return $"_xlfn.TAKE({product},{rows},{columns})";

        string Overlap(string stem, string axis, int? leftSize, int? rightSize)
        {
            if (leftSize is { } l && rightSize is { } r)
            { return Dimension(BroadcastCompatible(l, r) ? Math.Max(l, r) : Math.Min(l, r)); }
            var x = BindOperandExtent(scope, stem + "1", axis, left, leftSize);
            var y = BindOperandExtent(scope, stem + "2", axis, right, rightSize);
            if (leftSize == 1) { return y; }
            if (rightSize == 1) { return x; }
            return BroadcastOverlap(x, y, leftSize, rightSize);
        }

        static (int Rows, int Columns)? PermutationExtent(LivePermutation permutation)
        {
            var firstInputs = permutation.First.IsScalar ? (1, 1) : permutation.First.Extent;
            var secondInputs = permutation.Second.IsScalar ? (1, 1) : permutation.Second.Extent;
            return firstInputs is { } n && secondInputs is { } k
                ? (Math.Max(n.Item1, k.Item1), Math.Max(n.Item2, k.Item2)) : null;
        }
    }

    private static string Dimension(int extent) => extent.ToString(CultureInfo.InvariantCulture);
}
