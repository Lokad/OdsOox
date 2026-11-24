namespace Lokad.OdsOox;

internal sealed partial class WordEquation
{
    internal enum ColumnAlignment { Unspecified, Center, Left, Right, Conflict }

    internal sealed record MatrixLayout(IReadOnlyList<ColumnAlignment> Columns, bool HasColumnAlignment, bool Stack)
    {
        public bool TrailingEmptyLine { get; init; }
    }

    private static ColumnAlignment CellAlignment(IReadOnlyList<ColumnAlignment> table, Node row, int column)
    {
        var cell = row.Children[column];
        if (cell.Alignments.Count != 0) { return cell.Alignments[0]; }
        return AlignmentAt(row.Alignments.Count == 0 ? table : row.Alignments, column);
    }

    private static ColumnAlignment AlignmentAt(IReadOnlyList<ColumnAlignment> values, int column)
        => values.Count == 0 ? ColumnAlignment.Center : values[Math.Min(column, values.Count - 1)];

    private sealed partial class Parser
    {
        private IReadOnlyList<ColumnAlignment> ReadColumnAlignments(string? value, bool cell)
        {
            if (value is null) { return []; }
            var alignments = new List<ColumnAlignment>();
            var remaining = value.AsSpan().Trim(" \t\r\n");
            while (!remaining.IsEmpty)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var split = remaining.IndexOfAny(" \t\r\n");
                var token = split < 0 ? remaining : remaining[..split];
                var alignment = token switch
                {
                    "left" => ColumnAlignment.Left, "center" => ColumnAlignment.Center, "right" => ColumnAlignment.Right,
                    _ => ColumnAlignment.Unspecified
                };
                if (alignment == ColumnAlignment.Unspecified || cell && alignments.Count != 0)
                { context.Invalid("The MathML matrix column alignment is invalid."); }
                Admit(32);
                alignments.Add(alignment);
                remaining = split < 0 ? [] : remaining[split..].TrimStart(" \t\r\n");
            }
            if (alignments.Count == 0) { context.Invalid("The MathML matrix column alignment is empty."); }
            return alignments;
        }

        private bool IsSingleCellSpan(string? value)
        {
            if (value is null) { return true; }
            var digits = value.AsSpan().Trim(" \t\r\n");
            if (!digits.IsEmpty && digits[0] == '+') { digits = digits[1..]; }
            digits = digits.TrimStart('0');
            if (digits.IsEmpty || digits.IndexOfAnyExceptInRange('0', '9') >= 0)
            { context.Invalid("The MathML matrix cell span must be a positive integer."); }
            return digits is "1";
        }

        private Node? ReadMatrix(List<Node> rows, IReadOnlyList<ColumnAlignment> alignments)
        {
            var width = 0;
            foreach (var row in rows)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                width = Math.Max(width, row.Children.Count);
            }
            if (width == 0)
            {
                context.Unsupported("A MathML matrix without cells has no editable Word form; the equation is omitted.");
                return null;
            }
            Admit(checked(512 + width * 4L));
            var columns = new ColumnAlignment[width];
            foreach (var row in rows)
            {
                for (var column = 0; column < row.Children.Count; column++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var value = CellAlignment(alignments, row, column);
                    if (columns[column] == ColumnAlignment.Unspecified) { columns[column] = value; }
                    else if (columns[column] != value) { columns[column] = ColumnAlignment.Conflict; }
                }
            }
            var conflict = false;
            var hasAlignment = false;
            for (var column = 0; column < columns.Length; column++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (columns[column] == ColumnAlignment.Conflict)
                {
                    conflict = true;
                    columns[column] = AlignmentAt(alignments, column);
                }
                hasAlignment |= columns[column] is ColumnAlignment.Left or ColumnAlignment.Right;
            }
            if (conflict)
            { context.Unsupported("Inconsistent MathML cell alignment uses the declared table column alignment or the Word centered default."); }
            return new Node("mtable", null, "", rows) { Alignments = alignments, Matrix = new(columns, hasAlignment, false) };
        }
    }
}
