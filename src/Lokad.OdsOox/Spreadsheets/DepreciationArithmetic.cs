namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct ArithmeticStep(char Operator, int Token, int Left, int Right, bool Matrix);
    private readonly record struct ArithmeticValue(string Raw, string Number, string? Failure, string? Infinity);
    private readonly record struct ArithmeticReference(string Raw, string Address, (string Rows, string Columns)? Shape,
        string? Failure, string? Matrix);

    private int ExplicitArithmeticAreaCount((int Start, int End) argument, bool pointwise)
    {
        var (start, end) = Unwrap(argument);
        if (end - start < 2) { return 0; }
        var count = 0;
        for (var index = start; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.Before || token.After) { return 0; }
            if (pointwise && token.FinanceSlice is not null) { count++; continue; }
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

    private string BindDepreciationArithmetic(LetScope scope, int first, int last, bool pointwise, out string? failure, out bool indexed)
    {
        var steps = ReadArithmeticSteps(first, last, pointwise, out var hasIndexOrdinals);
        var keepInfinity = pointwise ? ArithmeticInfinityDependencies(steps) : null;
        var packed = hasIndexOrdinals && BindPackedFinanceIndexPositions(scope, ReadIndexOrdinals());
        var references = new Dictionary<string, ArithmeticReference>(StringComparer.Ordinal);
        Dictionary<FinanceSliceKey, ArithmeticReference>? selections = null;
        foreach (var step in steps)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (step.Operator != '\0') { continue; }
            var token = tokens[step.Token];
            if (references.ContainsKey(token.Text)) { continue; }
            if (pointwise && token is { FinanceSlice: { } slice, FinanceSelectionFailure: { } failureExpression, GeneratedLet: { } program })
            {
                selections ??= [];
                if (selections.TryGetValue(slice.Key, out var cached))
                {
                    references.Add(token.Text, cached);
                    continue;
                }
                var (raw, reference) = BindFinanceSlice(scope, slice, program, packed);
                var selectionFailure = scope.Bind("selectionError", $"IF({failureExpression},INDEX({raw},1,1),0)");
                var height = BindOperandExtent(scope, "rows", "ROWS", raw, null);
                var width = BindOperandExtent(scope, "columns", "COLUMNS", raw, null);
                var matrix = scope.Bind("matrix", $"({height}*{width}>1)*NOT(ISERROR({selectionFailure}))");
                var input = new ArithmeticReference(raw, reference, (height, width), selectionFailure, matrix);
                references.Add(token.Text, input);
                selections.Add(slice.Key, input);
                continue;
            }
            if (token.Area is not { } area) { continue; }
            var (value, address) = !pointwise && !IsSingleCell(area) ? BindWorksheetCellIntersection(scope, "", token)
                : (scope.Bind("reference", token.Text), token.Text);
            references.Add(token.Text, new(value, address, step.Matrix
                ? (BindOperandExtent(scope, "rows", "ROWS", value, null), BindOperandExtent(scope, "columns", "COLUMNS", value, null))
                : null, null, null));
        }
        var hasSelectors = selections is not null;
        indexed = hasSelectors;
        var matrices = references.Values.Where(reference => reference.Shape.HasValue);
        if (hasSelectors) { matrices = matrices.DistinctBy(reference => reference.Raw); }
        var arrays = matrices.Select(reference => reference.Shape.GetValueOrDefault()).ToArray();
        var rows = Overlap(arrays.Select(shape => shape.Rows));
        var columns = Overlap(arrays.Select(shape => shape.Columns));
        var bound = new Dictionary<string, ArithmeticValue>(StringComparer.Ordinal);
        var shapes = hasSelectors ? new string?[steps.Count] : null;
        var values = new ArithmeticValue[steps.Count];
        List<string> potentialFailures = [];
        for (var slot = 0; slot < steps.Count; slot++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var step = steps[slot];
            if (step.Operator == '\0')
            {
                var token = tokens[step.Token];
                if (references.TryGetValue(token.Text, out var input))
                {
                    values[slot] = Reference(input);
                    if (shapes is not null && input.Failure is { } selection)
                    {
                        potentialFailures.Add(selection);
                        shapes[slot] = input.Matrix;
                    }
                }
                else { values[slot] = new(token.Text, token.Text, null, null); }
                continue;
            }
            var right = values[step.Right];
            if (step.Left < 0)
            {
                var expression = step.Operator switch { 'n' => $"-({right.Number})", 'p' => right.Number, _ => $"({right.Number})%" };
                var infinity = right.Infinity;
                if (infinity is not null && step.Operator == 'n') { infinity = scope.Bind("infinity", $"-{infinity}"); }
                values[slot] = BindResult(expression, right.Failure, infinity);
                if (shapes is not null) { shapes[slot] = shapes[step.Right]; }
            }
            else
            {
                var leftShape = MatrixTest(step.Left);
                var rightShape = MatrixTest(step.Right);
                if (shapes is not null && (shapes[step.Left] is not null || shapes[step.Right] is not null))
                {
                    shapes[slot] = (leftShape, rightShape) switch
                    {
                        ("1", _) or (_, "1") => null,
                        ("0", _) => rightShape,
                        (_, "0") => leftShape,
                        _ when leftShape == rightShape => leftShape,
                        _ => scope.Bind("matrix", $"--(({leftShape}+{rightShape})>0)")
                    };
                }
                values[slot] = Binary(step, values[step.Left], right, leftShape, rightShape, shapes?[slot],
                    keepInfinity is not null && keepInfinity[slot]);
            }
            if (shapes is not null)
            {
                if (shapes[slot] is { } matrix)
                { potentialFailures.Add(scope.Bind("scalarError", $"IF({matrix},0,INDEX({values[slot].Number},1,1))")); }
                else if (!step.Matrix) { potentialFailures.Add(values[slot].Number); }
            }
        }
        var result = values[^1];
        failure = result.Failure;
        if (hasSelectors)
        {
            var eager = scope.Bind("selectionError", FirstExpressionError(potentialFailures.Distinct(StringComparer.Ordinal).ToArray()));
            failure = result.Failure is null ? eager : scope.Bind("failure", $"IF(ISERROR({eager}),{eager},{failure})");
        }
        return result.Number;

        string MatrixTest(int index) => shapes?[index] ?? (steps[index].Matrix ? "1" : "0");

        List<(FinanceIndexOrdinals Ordinals, LetProgram Program)> ReadIndexOrdinals()
        {
            var seen = new HashSet<FinanceSliceKey>();
            var inputs = new List<(FinanceIndexOrdinals, LetProgram)>();
            foreach (var step in steps)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (step.Operator == '\0' && tokens[step.Token] is { FinanceSlice: { Ordinals: { } ordinals } slice, GeneratedLet: { } program }
                    && seen.Add(slice.Key)) { inputs.Add((ordinals, program)); }
            }
            return inputs;
        }

        string Overlap(IEnumerable<string> sizes) => sizes.Aggregate("1", (a, b)
            => a == "1" ? b : scope.Bind("overlap", BroadcastOverlap(a, b)));

        ArithmeticValue Reference(ArithmeticReference input)
        {
            var (raw, reference, shape, _, _) = input;
            var key = raw;
            if (bound.TryGetValue(key, out var cached)) { return cached; }
            var number = BindCalcNumberWithBlankCells(scope, "number", raw, reference);
            if (shape is { } extent && arrays.Length > 1)
            {
                var keptRows = Crop("cropRows", extent.Rows, rows);
                var keptColumns = Crop("cropColumns", extent.Columns, columns);
                raw = scope.Bind("croppedRaw", $"_xlfn.TAKE({raw},{keptRows},{keptColumns})");
                number = scope.Bind("croppedNumber", $"_xlfn.TAKE({number},{keptRows},{keptColumns})");
            }
            var value = new ArithmeticValue(raw, number, null, null);
            bound.Add(key, value);
            return value;
        }

        string Crop(string stem, string available, string requested)
        {
            if (available == requested) { return requested; }
            var minimum = $"MIN({available},{requested})";
            return hasSelectors ? minimum : scope.Bind(stem, minimum);
        }

        ArithmeticValue BindResult(string expression, string? error, string? infinity)
        {
            var number = scope.Bind("arithmetic", expression);
            return new(number, number, error, infinity);
        }

        ArithmeticValue Binary(ArithmeticStep step, ArithmeticValue left, ArithmeticValue right, string leftMatrix,
            string rightMatrix, string? resultMatrix, bool keep)
        {
            var op = step.Operator;
            var dynamic = leftMatrix is not ("0" or "1") || rightMatrix is not ("0" or "1");
            var arithmetic = $"({left.Number}){op}({right.Number})";
            if (op is '+' or '-')
            {
                var subtrahend = op == '-' ? right.Number : scope.Bind("negative", $"-({right.Number})");
                // Mixed scalar/matrix operations use ordinary binary64 subtraction.
                arithmetic = dynamic || leftMatrix == rightMatrix
                    ? BindCalcApproximateDifference(scope, left.Number, subtrahend,
                        dynamic && leftMatrix != rightMatrix ? $"{leftMatrix}={rightMatrix}" : null)
                    : $"STANDARDIZE({left.Number},{subtrahend},1)";
            }
            if (dynamic && op == '/') { arithmetic = scope.Bind("quotient", arithmetic); }
            var operation = (leftMatrix, rightMatrix) switch
            {
                ("0", "0") => Scalar(),
                ("1", "1") => Paired(),
                ("1", "0") => Mixed(left, right),
                ("0", "1") => Mixed(right, left),
                ("1", _) => $"IF({rightMatrix},{Paired()},{Mixed(left, right)})",
                (_, "1") => $"IF({leftMatrix},{Paired()},{Mixed(right, left)})",
                ("0", _) => $"IF({rightMatrix},{Mixed(right, left)},{Scalar()})",
                (_, "0") => $"IF({leftMatrix},{Mixed(left, right)},{Scalar()})",
                _ => $"IF({leftMatrix}*{rightMatrix},{Paired()},IF({leftMatrix},{Mixed(left, right)},"
                    + $"IF({rightMatrix},{Mixed(right, left)},{Scalar()})))"
            };
            var error = (leftMatrix, rightMatrix) switch
            {
                ("1", "0") when steps[step.Right].Operator != '\0' => right.Number,
                ("0", "1") when steps[step.Left].Operator != '\0' => left.Number,
                _ => null
            };

            // Keep infinities separate from authored errors. A later division can
            // return zero, as can Calc's approximate cancellation of opposing infinities.
            var noText = "";
            if (leftMatrix != "0" && rightMatrix != "0" && (left.Infinity is not null || right.Infinity is not null))
            {
                noText = dynamic ? $"*NOT({leftMatrix}*{rightMatrix}*(ISTEXT({left.Raw})+ISTEXT({right.Raw})))"
                    : $"*NOT(ISTEXT({left.Raw}))*NOT(ISTEXT({right.Raw}))";
            }
            if (op == '/' && right.Infinity is { } denominator)
            { operation = $"IF(ISNUMBER({left.Number})*({denominator}<>0){noText},0,{operation})"; }
            else if (op is '+' or '-' && left.Infinity is { } a && right.Infinity is { } b)
            { operation = $"IF({a}*{b}={(op == '+' ? "-1" : "1")},0,{operation})"; }

            var result = BindResult(operation, error, null);
            if (!keep) { return result; }
            var leftInf = left.Infinity ?? "0";
            var rightInf = right.Infinity ?? "0";
            var available = $"(ISNUMBER({left.Number})+({leftInf}<>0))*(ISNUMBER({right.Number})+({rightInf}<>0))";
            if (resultMatrix is not null) { available += $"*{resultMatrix}"; }
            if (op == '/' && right.Infinity is not null) { available += $"*({rightInf}=0)"; }
            var sign = op switch
            {
                '+' or '-' => $"IF({leftInf},{leftInf},IF({rightInf},{(op == '-' ? "-" : "")}{rightInf},SIGN({left.Number})))",
                _ => $"{Sign(left)}*{Sign(right)}"
            };
            var infinity = scope.Bind("infinity", $"IF(ISERROR({result.Number})*{available}{noText},{sign},0)");
            return result with { Infinity = infinity };

            string Scalar() => PreserveScalarArithmeticErrors(arithmetic, left.Number, right.Number, dynamic);

            string Paired()
            {
                var result = $"IF(ISERROR({left.Raw}),{left.Raw},IF(ISERROR({right.Raw}),{right.Raw},{arithmetic}))";
                if (op != '/') { return result; }
                var zero = $"IFERROR(IF(ISTEXT({left.Raw})+ISTEXT({right.Raw}),FALSE(),{right.Number}=0),FALSE())";
                return $"IF({zero},#DIV/0!,{result})";
            }

            string Mixed(ArithmeticValue matrix, ArithmeticValue scalar)
            {
                var result = dynamic && TryFiniteNumber(scalar.Number, out _) ? arithmetic
                    : $"IF(ISERROR({scalar.Number}),IF(ISTEXT({matrix.Raw})*ISERROR({matrix.Number}),{matrix.Number},{scalar.Number}),{arithmetic})";
                if (op != '/' || dynamic && TryFiniteNumber(right.Number, out var divisor) && divisor != 0) { return result; }
                var zero = $"IFERROR({right.Number}=0,FALSE())";
                return $"IF({zero},#DIV/0!+0*_xlfn.SEQUENCE(ROWS({matrix.Raw}),COLUMNS({matrix.Raw})),{result})";
            }

            static string Sign(ArithmeticValue value)
                => value.Infinity is { } inf ? $"IF({inf},{inf},SIGN({value.Number}))" : $"SIGN({value.Number})";
        }
    }

    private static string PreserveScalarArithmeticErrors(string arithmetic, string left, string right, bool skipLiteralErrors)
    {
        var result = skipLiteralErrors && TryFiniteNumber(left, out _) ? arithmetic : $"IF(ISERROR({left}),{left},{arithmetic})";
        return skipLiteralErrors && TryFiniteNumber(right, out _) ? result : $"IF(ISERROR({right}),{right},{result})";
    }

    private List<ArithmeticStep> ReadArithmeticSteps(int first, int last, bool pointwise, out bool hasIndexOrdinals)
        => ReadArithmeticSteps(first, last, pointwise, includeSelections: false, out hasIndexOrdinals);

    private List<ArithmeticStep> ReadArithmeticSteps(int first, int last, bool pointwise, bool includeSelections, out bool hasIndexOrdinals)
    {
        List<ArithmeticStep> steps = [];
        hasIndexOrdinals = false;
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
                case "+" or "-" or "*" or "/" or "&":
                    var symbol = token.Text[0];
                    while (operators.TryPeek(out var previous) && Precedence(previous) >= Precedence(symbol))
                    { Apply(operators.Pop()); }
                    operators.Push(symbol);
                    atOperand = true;
                    break;
                default:
                    hasIndexOrdinals |= pointwise && token.FinanceSlice?.Ordinals is not null;
                    operands.Push(steps.Count);
                    steps.Add(new('\0', index, -1, -1, pointwise && (token.FinanceSlice is not null
                        || token.Area is { } area && !IsSingleCell(area))));
                    if (includeSelections && token.ComparisonSelectionEnd is > 0 and var selectionEnd) { index = selectionEnd - 1; }
                    else if (IsArithmeticLiteralCall(token.Text)) { index++; }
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

        static int Precedence(char op) => op switch
        { '(' => 0, '&' => 1, '+' or '-' => 2, '*' or '/' => 3, _ => 4 };
    }

    private static bool IsArithmeticLiteralCall(string text) => text is "TRUE(" or "FALSE(" or "NA(";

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
