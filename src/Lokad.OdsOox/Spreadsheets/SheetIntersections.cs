namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct ReferenceBounds(string First, string Last);
    private readonly record struct ReferenceGrid(ReferenceBounds Rows, ReferenceBounds Columns);
    private readonly record struct ReferenceBox(ReferenceBounds Sheets, ReferenceGrid? Grid, string? Worksheet)
    {
        public string? Present { get; init; }
    }
    private sealed record ReferenceAreas(List<ReferenceBox> Areas, string? Status)
    {
        public string Validity => Status ?? Areas[0].Sheets.First;
        public string? SurvivingCount { get; init; }
    }

    private enum ReferenceQuery { SheetIndex, SheetCount, AreaCount }

    private string? CompileReferenceOperators(LetScope scope, (int Start, int End) argument, ReferenceQuery query,
        bool measureGrid, bool preserveAreas, ref int sequence)
    {
        var areaCount = query == ReferenceQuery.AreaCount;
        var next = sequence;
        Stack<ReferenceAreas> operands = new();
        Stack<string> operators = new();
        var expectOperand = true;
        for (var i = argument.Start; i < argument.End; i++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[i];
            if (expectOperand && token.Text == "(") { operators.Push("("); }
            else if (!expectOperand && token.Text == ")")
            {
                if (!ReducePending(0) || !operators.TryPop(out _)) { return null; }
            }
            else if (!expectOperand && token.Text is ":" or " " or "~")
            {
                if (!ReducePending(Precedence(token.Text))) { return null; }
                operators.Push(token.Text);
                expectOperand = true;
            }
            else if (expectOperand)
            {
                if (token.Text == "NA(" && i + 1 < argument.End && tokens[i + 1].Text == ")")
                {
                    operands.Push(Single(StatusBox("#N/A"), null));
                    i++;
                }
                else
                {
                    var end = measureGrid && !areaCount ? i + 1 : FindAtomEnd(i);
                    if (ReadOperand(i, end) is not { } operand) { return null; }
                    operands.Push(Single(operand, null));
                    i = end - 1;
                }
                expectOperand = false;
            }
            else { return null; }
        }
        if (expectOperand || !ReducePending(0) || operators.Count != 0 || operands.Count != 1)
        { return null; }
        var regions = operands.Pop();
        var result = areaCount ? $"IF({regions.Validity}>0,{regions.SurvivingCount ?? CountAreas(regions.Areas)},#VALUE!)"
            : preserveAreas ? Project(regions) : MeasureSheets(regions.Areas[0].Sheets);
        sequence = next;
        return result;

        static int Precedence(string operation) => operation switch { ":" => 2, " " => 1, "~" => 0, _ => -1 };

        bool ReducePending(int precedence)
        {
            while (operators.TryPeek(out var pending) && Precedence(pending) >= precedence)
            {
                if (!Reduce()) { return false; }
            }
            return true;
        }

        int FindAtomEnd(int start)
        {
            if (!tokens[start].Text.EndsWith('(')) { return start + 1; }
            var depth = 0;
            for (var index = start; index < argument.End; index++)
            {
                var token = tokens[index];
                if (token.GroupEnd > index) { index = token.GroupEnd; }
                else if (token.Text.EndsWith('(')) { depth++; }
                else if (token.Text == ")" && --depth == 0) { return index + 1; }
            }
            return start + 1;
        }

        ReferenceBox? ReadOperand(int index, int end)
        {
            var token = tokens[index];
            if (IsError(token.Text)) { return StatusBox(token.Text); }
            var invalid = preserveAreas ? "0" : "#VALUE!";
            if (token.NumericLiteral || token.Text.StartsWith('"')
                || areaCount && (token.ConstantArray || NumericLogicalLiteral(index, end) is not null))
            { return StatusBox(invalid); }
            if (measureGrid && !(token.ScalarCell || token.Area is not null || token.SingleSheetSelector)
                || HasUnqualifiedSheetSelection(index, end)) { return null; }
            var operand = ReadSheetReference(scope, index, end);
            var reference = operand.Formula;
            var stem = Dimension(++next);
            if (areaCount && !measureGrid)
            {
                var sizeOnly = $"_xlfn.SHEETS({reference})";
                if (!operand.Direct) { sizeOnly = $"IFERROR({sizeOnly},{ReferenceError(reference, invalid)})"; }
                return StatusBox(scope.Bind("n" + stem, sizeOnly));
            }
            var position = $"_xlfn.SHEET({reference})";
            var singleSheet = operand.SingleSheet || measureGrid && !operand.Direct;
            var size = singleSheet && operand.Direct ? "1" : $"_xlfn.SHEETS({reference})";
            string? valid = null;
            if (!operand.Direct)
            {
                size = scope.Bind("n" + stem, $"IFERROR({size},{ReferenceError(reference, "0")})");
                var test = measureGrid ? $"{size}=1" : $"{size}>0";
                if (measureGrid) { valid = scope.Bind("ok" + stem, $"IFERROR({test},FALSE())"); }
                position = $"IF({test},{position},{invalid})";
            }
            var sheet = scope.Bind("p" + stem, position);
            if (!singleSheet)
            {
                var last = scope.Bind("pend" + stem, $"{sheet}+{size}-1");
                return new(new(sheet, last), null, null);
            }
            if (!measureGrid) { return new(new(sheet, sheet), null, null); }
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
            var operation = operators.Pop();
            var right = operands.Pop();
            var left = operands.Pop();
            if (preserveAreas)
            {
                if (ReduceList(operation, left, right) is not { } result) { return false; }
                operands.Push(result);
                return true;
            }
            if (Combine(left.Areas[0], right.Areas[0], operation == " ", keepCandidate: false) is not { } box)
            { return false; }
            operands.Push(Single(box, null));
            return true;
        }

        ReferenceBox? Combine(ReferenceBox left, ReferenceBox right, bool intersection, bool keepCandidate)
        {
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
                if (grid is not { } g) { return null; }
                var overlap = $"AND({sheets.First}<={sheets.Last},{g.Rows.First}<={g.Rows.Last},{g.Columns.First}<={g.Columns.Last})";
                if (keepCandidate)
                {
                    // A list intersection discards an empty pair. Recheck
                    // membership when either input came from a prior intersection.
                    if (left.Present is not null || right.Present is not null)
                    { overlap = $"AND({left.Present ?? "1"}>0,{right.Present ?? "1"}>0,{overlap})"; }
                    var present = scope.Bind("present" + stem, $"IF({overlap},1,0)");
                    return new ReferenceBox(sheets, grid, sameSheet ? left.Worksheet : null) { Present = present };
                }
                // Preserve the empty intersection as an error when a later
                // operator consumes it rather than expanding its bounds.
                var first = scope.Bind("overlap" + stem,
                    $"IF({overlap},{sheets.First},#NULL!)");
                sheets = new(first, sheets.Last);
            }
            return new(sheets, grid, sameSheet ? left.Worksheet : null);

            ReferenceBounds Combine(string axis, ReferenceBounds a, ReferenceBounds b)
                => new(scope.Bind(axis + "lo" + stem, $"{low}({a.First},{b.First})"),
                    scope.Bind(axis + "hi" + stem, $"{high}({a.Last},{b.Last})"));
        }

        ReferenceAreas? ReduceList(string operation, ReferenceAreas left, ReferenceAreas right)
        {
            var stem = Dimension(++next);
            // Evaluate both operands' errors before treating a zero as an
            // invalid type. Zero also keeps working for variadic SHEETS.
            var valid = $"MIN({left.Validity},{right.Validity})>0";
            if (operation == " ")
            {
                if (left.Areas.Any(static a => a.Grid is null) || right.Areas.Any(static a => a.Grid is null))
                { return null; }
                var pairs = (long)left.Areas.Count * right.Areas.Count;
                // Every pair needs six bound coordinates and a presence test.
                if (pairs * 7 * (scope.Prefix.Length + 3) > MaxFormulaLength)
                { Limit("Reference list intersections exceed the XLSX 8192-character bound."); }
                List<ReferenceBox> candidates = [];
                foreach (var a in left.Areas)
                {
                    foreach (var b in right.Areas)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        if (Combine(a, b, intersection: true, keepCandidate: true) is not { } pair) { return null; }
                        candidates.Add(pair);
                    }
                }
                var total = CountAreas(candidates);
                var test = scope.Bind("list" + stem, $"IF({valid},IF({total}>0,{total},#NULL!),#VALUE!)");
                return new(candidates, test) { SurvivingCount = total };
            }

            var areas = left.Areas;
            areas.AddRange(right.Areas);
            var status = scope.Bind("list" + stem, $"IF({valid},1,#VALUE!)");
            if (operation == "~") { return new(areas, status); }
            if (areaCount && !measureGrid) { return Single(StatusBox("1"), status); }

            var sheets = Envelope("s" + stem, areas, static a => a.Sheets);
            var oneSheet = areas.All(a => string.Equals(a.Worksheet, areas[0].Worksheet, StringComparison.OrdinalIgnoreCase));
            ReferenceGrid? grid = null;
            if (measureGrid && areas.All(static a => a.Grid is not null)
                && (oneSheet || areas.Any(static a => a.Worksheet is null)))
            {
                grid = new(Envelope("r" + stem, areas, static a => a.Grid.GetValueOrDefault().Rows),
                    Envelope("c" + stem, areas, static a => a.Grid.GetValueOrDefault().Columns));
            }
            return Single(new(sheets, grid, oneSheet ? areas[0].Worksheet : null), status);
        }

        string CountAreas(List<ReferenceBox> areas)
            => areas.TrueForAll(static a => a.Present is null) ? Dimension(areas.Count)
                : scope.Bind("matches" + Dimension(++next), Extreme("SUM", areas.Select(a => a.Present ?? "1").ToList()));

        ReferenceBounds Envelope(string stem, List<ReferenceBox> areas, Func<ReferenceBox, ReferenceBounds> axis)
        {
            var first = scope.Bind(stem + "first", Extreme("MIN",
                areas.Select(a => a.Present is { } has ? $"IF({has}>0,{axis(a).First},1E99)" : axis(a).First).ToList()));
            var last = scope.Bind(stem + "last", Extreme("MAX",
                areas.Select(a => a.Present is { } has ? $"IF({has}>0,{axis(a).Last},0)" : axis(a).Last).ToList()));
            return new(first, last);
        }

        string Project(ReferenceAreas regions)
        {
            var invalid = query == ReferenceQuery.SheetCount ? "0" : "#VALUE!";
            var single = regions.Areas.Count == 1;
            var value = invalid;
            if (single || regions.Areas.Any(static a => a.Present is not null))
            {
                var bounds = single ? regions.Areas[0].Sheets : Envelope("selected" + Dimension(++next), regions.Areas, static a => a.Sheets);
                value = MeasureSheets(bounds);
                if (!single)
                {
                    var surviving = regions.SurvivingCount ?? CountAreas(regions.Areas);
                    value = $"IF({surviving}=1,{value},{invalid})";
                }
            }
            return $"IF({regions.Validity}>0,{value},#VALUE!)";
        }

        string MeasureSheets(ReferenceBounds bounds)
        {
            if (query == ReferenceQuery.SheetIndex) { return AuthoredIndex(bounds.First); }
            var size = scope.Bind("length" + Dimension(++next), $"{bounds.Last}-{bounds.First}+1");
            return AuthoredSpan(bounds.First, size);
        }

        static ReferenceAreas Single(ReferenceBox box, string? status) => new([box], status);

        static ReferenceBox StatusBox(string state) => new(new(state, state), new(new("1", "1"), new("1", "1")), null);
    }
}
