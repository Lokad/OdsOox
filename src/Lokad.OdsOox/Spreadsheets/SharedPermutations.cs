using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record LivePermutation(LetScope Scope, int InputBindings, string Items, string Chosen,
        CombinatorialOperand First, CombinatorialOperand Second, bool ShortNames);
    private readonly record struct PermutationArgument(int Position, LivePermutation Value);
    private readonly record struct PermutationCapture(MappedCall Consumer, PermutationArgument? Earlier);
    private sealed class PermutationFactor(MappedCall call, LivePermutation value)
    {
        public MappedCall Call { get; } = call;
        public LivePermutation Value { get; } = value;
        public string? Standalone { get; set; }
    }
    private sealed record PermutationProduct(int Position, List<PermutationFactor> Factors);
    private readonly record struct AlignedPermutation(string Items, string Chosen, string Rows, string Columns, int? KnownRows);
    private readonly record struct BoundPermutation(string Value, string Rows, string Columns);

    private static int PairedDataOffset(string name) => name == "FORECAST" ? 1 : 0;

    private PermutationCapture? FindPermutationConsumer(MappedCall call, ReadOnlySpan<char> remaining)
    {
        var opening = call.Opening;
        for (var index = frames.Count - 1; index > 0; index--)
        {
            var frame = frames[index];
            if (frame.Union || frame.Start != opening) { return null; }
            remaining = remaining.TrimStart(" \t\r\n");
            if (remaining.IsEmpty) { return null; }
            var next = remaining[0];
            if (frame.Function)
            {
                if (frame.Mapped is not { } parent || parent.PermutationProduct is { Factors.Count: > 1 }) { return null; }
                if (parent.Name == "SUMPRODUCT")
                {
                    var earlier = parent.SharedPermutations?[0] ?? parent.FirstPermutation;
                    return next == ';' || next == ')' && earlier is not null ? new(parent, earlier) : null;
                }
                if (!IsPairedStatistic(parent.Name)) { return null; }
                var offset = PairedDataOffset(parent.Name);
                return (parent.Arguments.Count - offset, next) switch
                {
                    (0, ';') => new(parent, null),
                    (1, ')') when parent.FirstPermutation is { } left => new(parent, left),
                    _ => null
                };
            }
            if (next != ')') { return null; }
            remaining = remaining[1..];
            opening = frame.Start - 1;
        }
        return null;
    }

    private PermutationProduct? FindPermutationProduct(MappedCall call, ReadOnlySpan<char> remaining)
    {
        if (InnermostMappedCall() is not { Name: "SUMPRODUCT", SharedPermutations: null } parent) { return null; }
        var position = parent.Arguments.Count;
        if (parent.PermutationProduct is { } candidate)
        {
            if (candidate.Position == position) { return candidate; }
            if (candidate.Factors.Count > 1) { return null; }
        }

        var opening = call.Opening;
        var startsProduct = false;
        for (var index = frames.Count - 1; index > 0; index--)
        {
            var frame = frames[index];
            if (frame.Union || frame.Start != opening) { return null; }
            remaining = remaining.TrimStart(" \t\r\n");
            if (remaining.IsEmpty) { return null; }
            startsProduct |= remaining[0] == '*';
            if (frame.Function)
            {
                if (!startsProduct) { return null; }
                parent.FirstPermutation = null;
                return parent.PermutationProduct = new(position, []);
            }
            // After seeing *, the rest of this group has yet to be read.
            if (!startsProduct)
            {
                if (remaining[0] != ')') { return null; }
                remaining = remaining[1..];
            }
            opening = frame.Start - 1;
        }
        return null;
    }

    private bool IsCompletePermutationProduct(MappedCall call, PermutationProduct product)
    {
        if (product.Factors.Count < 2) { return false; }
        var (start, end) = call.Arguments[product.Position];
        var factor = 0;
        for (var index = start; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.Before || token.After) { return false; }
            if (token.ProductFactor is { } member)
            {
                if (factor == product.Factors.Count || !ReferenceEquals(member, product.Factors[factor++])) { return false; }
            }
            else if (token.Text is not ("*" or "(" or ")")) { return false; }
        }
        return factor == product.Factors.Count;
    }

    private BoundPermutation[] BindSharedPermutations(LetScope scope, IReadOnlyList<LivePermutation> permutations,
        bool keepMissingPositions)
    {
        var chain = keepMissingPositions && permutations.Count > 2;
        if (chain && permutations.All(operand => operand.First.AreaText is not null && operand.Second.AreaText is not null))
        { permutations = BindDistinctRanges(scope, permutations); }
        else
        { foreach (var argument in permutations) { scope.Append(argument.Scope, argument.InputBindings); } }
        var aligned = permutations.Select(Align).ToArray();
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
        var product = BindPermutationProduct(scope, n, k, permutations[0].ShortNames, compact: true);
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
            if (chain && KnownOperandExtent(operand.First, includeComputed: true) is { } a
                && KnownOperandExtent(operand.Second, includeComputed: true) is { } b)
            {
                var extent = (Rows: Math.Max(a.Rows, b.Rows), Columns: Math.Max(a.Columns, b.Columns));
                return new(Expand(operand.Items, a, extent), Expand(operand.Chosen, b, extent),
                    Dimension(extent.Rows), Dimension(extent.Columns), extent.Rows);
            }
            if ((keepMissingPositions || permutations.Count > 2)
                && operand.First.Extent is { } known && known == operand.Second.Extent)
            {
                return new(operand.Items, operand.Chosen, Dimension(known.Rows), Dimension(known.Columns), known.Rows);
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

        string Expand(string value, (int Rows, int Columns) source, (int Rows, int Columns) target)
        {
            if (source == target) { return value; }
            var rowMask = source.Rows == target.Rows ? null : SequenceMask(Dimension(target.Rows), source.Rows);
            var columnMask = source.Columns == target.Columns ? null : SequenceMask("1," + Dimension(target.Columns), source.Columns);
            var mask = rowMask is null ? columnMask : columnMask is null ? rowMask : $"({rowMask})*({columnMask})";
            return scope.Bind("expanded", $"IF({mask},{value},#VALUE!)");

            static string SequenceMask(string size, int present)
                => present == 1 ? $"_xlfn.SEQUENCE({size})" : $"_xlfn.SEQUENCE({size})<={Dimension(present)}";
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
            var operand = permutations[index];
            var resultWithErrors = KeepCombinatorialEagerError(operand.First, operand.Second, operand.Items, operand.Chosen, value);
            if (keepMissingPositions && !(chain && aligned[index].KnownRows is not null)
                && !operand.First.IsScalar && !operand.Second.IsScalar)
            {
                // Calc can shorten an intermediate array to its overlap. Restore
                // missing positions inside each product before multiplying them.
                resultWithErrors = KeepMissingArrayPositions(scope, operand.Items, operand.Chosen, resultWithErrors,
                    operand.First.Extent, operand.Second.Extent);
            }
            // The longer products bind a slice later if its shape is queried.
            var expression = permutations.Count > 2 ? resultWithErrors : scope.Bind("slice", resultWithErrors);
            return new(expression, aligned[index].Rows, aligned[index].Columns);
        }
    }

    private static LivePermutation[] BindDistinctRanges(LetScope scope, IReadOnlyList<LivePermutation> permutations)
    {
        var ranges = new Dictionary<string, (string Raw, string Number)>(StringComparer.Ordinal);
        return permutations.Select(permutation =>
        {
            var first = Bind(permutation.First);
            var second = Bind(permutation.Second);
            return permutation with
            {
                First = permutation.First with { Raw = first.Raw, Reference = first.Raw },
                Second = permutation.Second with { Raw = second.Raw, Reference = second.Raw },
                Items = first.Number,
                Chosen = second.Number
            };
        }).ToArray();

        (string Raw, string Number) Bind(CombinatorialOperand operand)
        {
            var reference = operand.AreaText ?? throw new InvalidOperationException("A shared range must have an explicit reference.");
            if (ranges.TryGetValue(reference, out var value)) { return value; }
            var raw = scope.Bind("raw", reference);
            value = (raw, BindCalcNumberWithBlankCells(scope, "range", raw));
            ranges.Add(reference, value);
            return value;
        }
    }

    private static string MultiplyPermutations(LetScope scope, LivePermutation first, LivePermutation second, string left, string right)
    {
        var a = PermutationExtent(first, includeComputed: false);
        var b = PermutationExtent(second, includeComputed: false);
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

    }

    private static (int Rows, int Columns)? KnownOperandExtent(CombinatorialOperand operand, bool includeComputed)
        => operand.IsScalar ? (1, 1) : operand.Extent ?? (includeComputed ? operand.ComputedExtent : null);

    private static (int Rows, int Columns)? PermutationExtent(LivePermutation permutation, bool includeComputed)
    {
        var firstInputs = KnownOperandExtent(permutation.First, includeComputed);
        var secondInputs = KnownOperandExtent(permutation.Second, includeComputed);
        return firstInputs is { } n && secondInputs is { } k
            ? (Math.Max(n.Item1, k.Item1), Math.Max(n.Item2, k.Item2)) : null;
    }

    private string MultiplyPermutationChain(LetScope scope, (int Start, int End) argument, LivePermutation[] permutations,
        BoundPermutation[] values)
    {
        // Across a multiplication chain each axis keeps the shortest non-singleton
        // extent. If all operands on that axis are singletons the extent is one.
        var sizes = permutations.Select(permutation => PermutationExtent(permutation, includeComputed: true)).ToArray();
        var bound = values.Select(value => scope.Bind("slice", value.Value)).ToArray();
        var columns = Crop("COLUMNS", sizes.Select(size => size?.Columns).ToArray(), 16384, includeUncroppedExtent: false);
        var rows = Crop("ROWS", sizes.Select(size => size?.Rows).ToArray(), 1048576, includeUncroppedExtent: columns.Needed);

        // The source parser already checked operator placement. Keep the authored
        // grouping because it controls rounding and when intermediate products overflow.
        var (start, end) = Unwrap(argument);
        var product = new StringBuilder();
        var errors = new StringBuilder();
        var factor = 0;
        for (var index = start; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.ProductFactor is null)
            {
                product.Append(token.Text);
                errors.Append(token.Text);
                continue;
            }
            var value = bound[factor++];
            product.Append(value);
            errors.Append('(').Append(value).Append("/IFERROR(").Append(value).Append(",1))");
        }

        // Calc exposes an input's typed error even if a preceding product
        // overflowed. Dividing finite positive factors by themselves leaves only input errors.
        var inputErrors = scope.Bind("errors", errors.ToString());
        var expression = $"IF(ISERROR({inputErrors}),{inputErrors},{product})";
        if (!rows.Needed && !columns.Needed) { return expression; }
        return columns.Needed ? $"_xlfn.TAKE({expression},{rows.Extent},{columns.Extent})" : $"_xlfn.TAKE({expression},{rows.Extent})";

        (bool Needed, string Extent) Crop(string axis, int?[] extents, int maximum, bool includeUncroppedExtent)
        {
            var fixedSizes = extents.OfType<int>().Where(size => size > 1).ToArray();
            if (extents.All(size => size.HasValue))
            {
                var overlap = fixedSizes.Length == 0 ? 1 : fixedSizes.Min();
                return (fixedSizes.Any(size => size != overlap), Dimension(overlap));
            }
            if (fixedSizes.Contains(2)) { return (true, "2"); }
            var needsCrop = fixedSizes.Length != 0 || extents.Count(size => !size.HasValue) > 1;
            if (!needsCrop && !includeUncroppedExtent) { return (false, ""); }

            List<string> unknown = [];
            for (var index = 0; index < extents.Length; index++)
            {
                if (extents[index] is not null) { continue; }
                unknown.Add(BindOperandExtent(scope, "extent", axis, bound[index], null));
            }
            if (!needsCrop) { return (false, unknown[0]); }
            var ceiling = Dimension(fixedSizes.Length == 0 ? maximum : fixedSizes.Min());
            var candidates = string.Join(',', unknown.Select(size => $"IF({size}=1,{ceiling},{size})"));
            var smallest = $"MIN({ceiling},{candidates})";
            return (true, fixedSizes.Length > 0 ? smallest : $"MIN(MAX({string.Join(',', unknown)}),{smallest})");
        }
    }

    private static string Dimension(int extent) => extent.ToString(CultureInfo.InvariantCulture);
}
