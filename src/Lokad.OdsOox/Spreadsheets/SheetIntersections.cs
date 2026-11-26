namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct ReferenceBounds(string First, string Last);
    private readonly record struct ReferenceGrid(ReferenceBounds Rows, ReferenceBounds Columns);
    private readonly record struct ReferenceBox(ReferenceBounds Sheets, ReferenceGrid? Grid, string? Worksheet);

    private string? CompileSheetIntersection(LetScope scope, (int Start, int End) argument, bool count, ref int sequence)
    {
        var next = sequence;
        Stack<ReferenceBox> operands = new();
        Stack<string> operators = new();
        var expectOperand = true;
        for (var i = argument.Start; i < argument.End; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[i];
            if (expectOperand && token.Text == "(") { operators.Push("("); }
            else if (!expectOperand && token.Text == ")")
            {
                if (!ReducePending(includeIntersections: true) || !operators.TryPop(out _)) { return null; }
            }
            else if (!expectOperand && token.Text is ":" or " ")
            {
                // OpenFormula gives range construction higher precedence than
                // intersection. Both operators associate from the left.
                if (!ReducePending(includeIntersections: token.SheetIntersectionOperator)) { return null; }
                operators.Push(token.Text);
                expectOperand = true;
            }
            else if (expectOperand)
            {
                if (token.Text == "NA(" && i + 1 < argument.End && tokens[i + 1].Text == ")")
                {
                    operands.Push(ErrorBox("#N/A"));
                    i++;
                }
                else if (ReadOperand(i) is { } operand) { operands.Push(operand); }
                else { return null; }
                expectOperand = false;
            }
            else { return null; }
        }
        if (expectOperand || !ReducePending(includeIntersections: true) || operators.Count != 0 || operands.Count != 1)
        { return null; }
        sequence = next;
        var result = operands.Pop().Sheets;
        if (!count) { return AuthoredIndex(result.First); }
        var size = scope.Bind("length" + Dimension(++sequence), $"{result.Last}-{result.First}+1");
        return AuthoredSpan(result.First, size);

        bool ReducePending(bool includeIntersections)
        {
            while (operators.TryPeek(out var pending) && pending != "(" && (includeIntersections || pending == ":"))
            {
                if (!Reduce()) { return false; }
            }
            return true;
        }

        ReferenceBox? ReadOperand(int index)
        {
            var token = tokens[index];
            if (IsError(token.Text)) { return ErrorBox(token.Text); }
            if (token.NumericLiteral || token.Text.StartsWith('"')) { return ErrorBox("#VALUE!"); }
            if (!(token.ScalarCell || token.Area is not null || token.SingleSheetSelector)
                || HasUnqualifiedSheetSelection(index, index + 1)) { return null; }
            var operand = ReadSheetReference(scope, index, index + 1);
            var reference = operand.Formula;
            var stem = Dimension(++next);
            var position = $"_xlfn.SHEET({reference})";
            string? valid = null;
            if (!operand.Direct)
            {
                var size = scope.Bind("n" + stem, $"IFERROR(_xlfn.SHEETS({reference}),{ReferenceError(reference, "0")})");
                valid = scope.Bind("ok" + stem, $"IFERROR({size}=1,FALSE())");
                position = $"IF({size}=1,{position},#VALUE!)";
            }
            var sheet = scope.Bind("p" + stem, position);
            if (operand.Direct && !operand.SingleSheet)
            {
                var end = scope.Bind("pend" + stem, $"{sheet}+_xlfn.SHEETS({reference})-1");
                return new(new(sheet, end), null, null);
            }
            var cell = operand.Direct && (token.ScalarCell || token.Area is { } shape && IsSingleCell(shape));
            var corner = cell ? reference : $"INDEX({reference},1,1)";
            var rows = Measure("r", $"ROW({corner})", $"ROWS({reference})");
            var columns = Measure("c", $"COLUMN({corner})", $"COLUMNS({reference})");
            var worksheet = operand.Direct ? token.Area?.First.Sheet ?? context.Sheet ?? "" : null;
            if (namedDefinition && token.Area is { First.FixedSheet: false }) { worksheet = ""; }
            return new(new(sheet, sheet), new(rows, columns), worksheet);

            ReferenceBounds Measure(string axis, string start, string size)
            {
                var first = scope.Bind(axis + stem, Guard(start));
                var last = cell ? first : scope.Bind(axis + "end" + stem, Guard($"{first}+{size}-1"));
                return new(first, last);
            }

            string Guard(string expression) => valid is null ? expression : $"IF({valid},{expression},1)";
        }

        bool Reduce()
        {
            var intersection = operators.Pop() == " ";
            var right = operands.Pop();
            var left = operands.Pop();
            var stem = Dimension(++next);
            var low = intersection ? "MAX" : "MIN";
            var high = intersection ? "MIN" : "MAX";
            var sheets = Combine("s", left.Sheets, right.Sheets);
            var sameSheet = string.Equals(left.Worksheet, right.Worksheet, StringComparison.OrdinalIgnoreCase);
            ReferenceGrid? grid = null;
            if (left.Grid is { } l && right.Grid is { } r
                && (intersection || sameSheet || left.Worksheet is null || right.Worksheet is null))
            {
                grid = new(Combine("r", l.Rows, r.Rows), Combine("c", l.Columns, r.Columns));
            }
            if (intersection)
            {
                // A constant range spanning multiple sheets can be folded into
                // a native 3-D reference by Calc. Its grid cannot be tracked by
                // separate references to the endpoint cells after row edits.
                if (grid is not { } g) { return false; }
                // Preserve the empty intersection as an error when a later
                // operator consumes it rather than expanding its bounds.
                var first = scope.Bind("overlap" + stem,
                    $"IF(AND({sheets.First}<={sheets.Last},{g.Rows.First}<={g.Rows.Last},{g.Columns.First}<={g.Columns.Last}),{sheets.First},#NULL!)");
                sheets = new(first, sheets.Last);
            }
            operands.Push(new(sheets, grid, sameSheet ? left.Worksheet : null));
            return true;

            ReferenceBounds Combine(string axis, ReferenceBounds a, ReferenceBounds b)
                => new(scope.Bind(axis + "lo" + stem, $"{low}({a.First},{b.First})"),
                    scope.Bind(axis + "hi" + stem, $"{high}({a.Last},{b.Last})"));
        }

        static ReferenceBox ErrorBox(string error) => new(new(error, error), new(new("1", "1"), new("1", "1")), null);
    }
}

