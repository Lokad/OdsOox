namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct ArithmeticStep(char Operator, int Token, int Left, int Right, bool Matrix);
    private readonly record struct ArithmeticValue(string Raw, string Number, string? Failure, string? Infinity);

    private int DepreciationArithmeticAreaCount((int Start, int End) argument, bool pointwise)
    {
        var (start, end) = Unwrap(argument);
        if (end - start < 2) { return 0; }
        var count = 0;
        for (var index = start; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.Before || token.After) { return 0; }
            if (token.Area is { } area)
            {
                if (IsSingleCell(area)) { continue; }
                if (!IsDepreciationArea(area, pointwise)) { return 0; }
                count++;
            }
            else if (!token.NumericLiteral && !IsError(token.Text)
                && token.Text is not ("+" or "-" or "*" or "/" or "%" or "(" or ")")) { return 0; }
        }
        return count;
    }

    private string BindDepreciationArithmetic(LetScope scope, int first, int last, bool pointwise, out string? failure)
    {
        var steps = DepreciationArithmeticSteps(first, last, pointwise);
        var keepInfinity = pointwise ? ArithmeticInfinityDependencies(steps) : null;
        var references = new Dictionary<string, (string Raw, string Reference, (string Rows, string Columns)? Shape)>(StringComparer.Ordinal);
        foreach (var step in steps)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (step.Operator != '\0') { continue; }
            var token = tokens[step.Token];
            if (token.Area is not { } area || references.ContainsKey(token.Text)) { continue; }
            var (raw, reference) = !pointwise && !IsSingleCell(area) ? BindDepreciationIntersection(scope, token)
                : (scope.Bind("reference", token.Text), token.Text);
            references.Add(token.Text, (raw, reference, step.Matrix
                ? (BindOperandExtent(scope, "rows", "ROWS", raw, null), BindOperandExtent(scope, "columns", "COLUMNS", raw, null))
                : null));
        }
        var arrays = references.Values.Where(reference => reference.Shape.HasValue)
            .Select(reference => reference.Shape.GetValueOrDefault()).ToArray();
        var rows = Overlap(arrays.Select(shape => shape.Rows));
        var columns = Overlap(arrays.Select(shape => shape.Columns));
        var bound = new Dictionary<string, ArithmeticValue>(StringComparer.Ordinal);
        var values = new ArithmeticValue[steps.Count];
        for (var slot = 0; slot < steps.Count; slot++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var step = steps[slot];
            if (step.Operator == '\0')
            {
                var token = tokens[step.Token];
                values[slot] = token.Area is null ? new(token.Text, token.Text, null, null) : Reference(token.Text);
                continue;
            }
            var right = values[step.Right];
            if (step.Left < 0)
            {
                var expression = step.Operator switch { 'n' => $"-({right.Number})", 'p' => right.Number, _ => $"({right.Number})%" };
                var infinity = right.Infinity;
                if (infinity is not null && step.Operator == 'n') { infinity = scope.Bind("infinity", $"-{infinity}"); }
                values[slot] = BindResult(expression, right.Failure, infinity);
            }
            else { values[slot] = Binary(step, values[step.Left], right, keepInfinity is not null && keepInfinity[slot]); }
        }
        var result = values[^1];
        failure = result.Failure;
        return result.Number;

        string Overlap(IEnumerable<string> sizes) => sizes.Aggregate("1", (a, b)
            => a == "1" ? b : scope.Bind("overlap", BroadcastOverlap(a, b)));

        ArithmeticValue Reference(string text)
        {
            if (bound.TryGetValue(text, out var cached)) { return cached; }
            var (raw, reference, shape) = references[text];
            var number = BindCalcNumberWithBlankCells(scope, "number", raw, reference);
            if (shape is { } extent && arrays.Length > 1)
            {
                var keptRows = extent.Rows == rows ? rows : scope.Bind("cropRows", $"MIN({extent.Rows},{rows})");
                var keptColumns = extent.Columns == columns ? columns : scope.Bind("cropColumns", $"MIN({extent.Columns},{columns})");
                raw = scope.Bind("croppedRaw", $"_xlfn.TAKE({raw},{keptRows},{keptColumns})");
                number = scope.Bind("croppedNumber", $"_xlfn.TAKE({number},{keptRows},{keptColumns})");
            }
            var value = new ArithmeticValue(raw, number, null, null);
            bound.Add(text, value);
            return value;
        }

        ArithmeticValue BindResult(string expression, string? error, string? infinity)
        {
            var number = scope.Bind("arithmetic", expression);
            return new(number, number, error, infinity);
        }

        ArithmeticValue Binary(ArithmeticStep step, ArithmeticValue left, ArithmeticValue right, bool keep)
        {
            var op = step.Operator;
            var leftMatrix = steps[step.Left].Matrix;
            var rightMatrix = steps[step.Right].Matrix;
            var arithmetic = $"({left.Number}){op}({right.Number})";
            if (op is '+' or '-')
            {
                var subtrahend = op == '-' ? right.Number : scope.Bind("negative", $"-({right.Number})");
                // Mixed scalar/matrix operations use ordinary binary64 subtraction.
                arithmetic = leftMatrix == rightMatrix
                    ? BindCalcApproximateDifference(scope, left.Number, subtrahend)
                    : $"STANDARDIZE({left.Number},{subtrahend},1)";
            }
            string? error = null;
            if (leftMatrix && rightMatrix)
            {
                arithmetic = $"IF(ISERROR({left.Raw}),{left.Raw},IF(ISERROR({right.Raw}),{right.Raw},{arithmetic}))";
                if (op == '/')
                {
                    var zero = $"IFERROR(IF(ISTEXT({left.Raw})+ISTEXT({right.Raw}),FALSE(),{right.Number}=0),FALSE())";
                    arithmetic = $"IF({zero},#DIV/0!,{arithmetic})";
                }
            }
            else if (step.Matrix)
            {
                var matrix = leftMatrix ? left : right;
                var scalar = leftMatrix ? right : left;
                arithmetic = $"IF(ISERROR({scalar.Number}),IF(ISTEXT({matrix.Raw})*ISERROR({matrix.Number}),"
                    + $"{matrix.Number},{scalar.Number}),{arithmetic})";
                if (op == '/')
                {
                    var zero = $"IFERROR({right.Number}=0,FALSE())";
                    arithmetic = $"IF({zero},#DIV/0!+0*_xlfn.SEQUENCE(ROWS({matrix.Raw}),COLUMNS({matrix.Raw})),{arithmetic})";
                }
                var scalarStep = steps[leftMatrix ? step.Right : step.Left];
                if (scalarStep.Operator != '\0') { error = scalar.Number; }
            }
            else { arithmetic = $"IF(ISERROR({right.Number}),{right.Number},IF(ISERROR({left.Number}),{left.Number},{arithmetic}))"; }

            // Keep infinities separate from authored errors. A later division can
            // return zero, as can Calc's approximate cancellation of opposing infinities.
            var noText = leftMatrix && rightMatrix && (left.Infinity is not null || right.Infinity is not null)
                ? $"*NOT(ISTEXT({left.Raw}))*NOT(ISTEXT({right.Raw}))" : "";
            if (op == '/' && right.Infinity is { } denominator)
            { arithmetic = $"IF(ISNUMBER({left.Number})*({denominator}<>0){noText},0,{arithmetic})"; }
            else if (op is '+' or '-' && left.Infinity is { } a && right.Infinity is { } b)
            { arithmetic = $"IF({a}*{b}={(op == '+' ? "-1" : "1")},0,{arithmetic})"; }

            var result = BindResult(arithmetic, error, null);
            if (!keep) { return result; }
            var leftInf = left.Infinity ?? "0";
            var rightInf = right.Infinity ?? "0";
            var available = $"(ISNUMBER({left.Number})+({leftInf}<>0))*(ISNUMBER({right.Number})+({rightInf}<>0))";
            if (op == '/' && right.Infinity is not null) { available += $"*({rightInf}=0)"; }
            var sign = op switch
            {
                '+' or '-' => $"IF({leftInf},{leftInf},IF({rightInf},{(op == '-' ? "-" : "")}{rightInf},SIGN({left.Number})))",
                _ => $"{Sign(left)}*{Sign(right)}"
            };
            var infinity = scope.Bind("infinity", $"IF(ISERROR({result.Number})*{available}{noText},{sign},0)");
            return result with { Infinity = infinity };

            static string Sign(ArithmeticValue value)
                => value.Infinity is { } inf ? $"IF({inf},{inf},SIGN({value.Number}))" : $"SIGN({value.Number})";
        }
    }

    private List<ArithmeticStep> DepreciationArithmeticSteps(int first, int last, bool pointwise)
    {
        List<ArithmeticStep> steps = [];
        var operands = new Stack<int>();
        var operators = new Stack<char>();
        var atOperand = true;
        for (var index = first; index < last; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            switch (token.Text)
            {
                case "(": operators.Push('('); break;
                case ")":
                    while (operators.Peek() != '(') { Apply(operators.Pop()); }
                    operators.Pop();
                    break;
                case "%": Apply('%'); break;
                case "+" or "-" when atOperand:
                    operators.Push(token.Text[0] == '+' ? 'p' : 'n');
                    break;
                case "+" or "-" or "*" or "/":
                    var symbol = token.Text[0];
                    while (operators.TryPeek(out var previous) && Precedence(previous) >= Precedence(symbol))
                    { Apply(operators.Pop()); }
                    operators.Push(symbol);
                    atOperand = true;
                    break;
                default:
                    operands.Push(steps.Count);
                    steps.Add(new('\0', index, -1, -1, pointwise && token.Area is { } area && !IsSingleCell(area)));
                    atOperand = false;
                    break;
            }
        }
        while (operators.Count > 0) { Apply(operators.Pop()); }
        return steps;

        void Apply(char op)
        {
            var right = operands.Pop();
            var left = op is 'p' or 'n' or '%' ? -1 : operands.Pop();
            operands.Push(steps.Count);
            steps.Add(new(op, -1, left, right, steps[right].Matrix || left >= 0 && steps[left].Matrix));
        }

        static int Precedence(char op) => op is 'p' or 'n' ? 3 : op is '*' or '/' ? 2 : op == '(' ? 0 : 1;
    }

    private bool[] ArithmeticInfinityDependencies(IReadOnlyList<ArithmeticStep> steps)
    {
        var needed = new bool[steps.Count];
        for (var index = steps.Count - 1; index >= 0; index--)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var step = steps[index];
            if (!step.Matrix || step.Operator == '\0') { continue; }
            if (step.Operator == '/' || needed[index]) { Keep(step.Right); }
            if (step.Left < 0) { continue; }
            if (needed[index]) { Keep(step.Left); }
            if (step.Operator is '+' or '-' && ComputedMatrix(step.Left) && ComputedMatrix(step.Right))
            { Keep(step.Left); Keep(step.Right); }
        }
        return needed;

        bool ComputedMatrix(int index) => steps[index] is { Matrix: true, Operator: not '\0' };
        void Keep(int index) => needed[index] |= ComputedMatrix(index);
    }
}
