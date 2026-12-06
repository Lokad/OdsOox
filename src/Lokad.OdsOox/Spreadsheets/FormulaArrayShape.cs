namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private bool InArrayCalculation() => arrayFormula || InAuthoredArrayCalculation();

    private bool InAuthoredArrayCalculation() => authoredArray || frames.Exists(static frame => frame.Mapped is { } parent
        && (parent.Name is "SUMPRODUCT" or "MODE" || HasMatrixOperands(parent.Name) || IsPairedStatistic(parent.Name)
            || parent is { Name: "XNPV", Arguments.Count: > 0 } or { Name: "XIRR", Arguments.Count: < 2 }));

    private (int Rows, int Columns)? StaticOperandExtent((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end != start + 1 || tokens[start].Area is not { First.Shape: 0, Last.Shape: 0 } area) { return null; }
        return (Math.Abs(area.Last.Row - area.First.Row) + 1, Math.Abs(area.Last.Column - area.First.Column) + 1);
    }

    private bool IsScalarOrSingletonArray((int Start, int End) argument)
    {
        if (IsCalcScalarArgument(argument)) { return true; }
        var (first, last) = Unwrap(argument);
        return last == first + 1
            && (tokens[first].ComputedExtent is (1, 1) || ConstantArrayExtent(argument) is (1, 1));
    }

    private (int Rows, int Columns)? ConstantArrayExtent((int Start, int End) argument)
    {
        if (SortConstant(argument) is not { } constant) { return null; }
        var last = ReadSortConstant(constant).Last();
        return (last.Row, last.Column);
    }

    private (int Rows, int Columns)? StaticIndexExtent(MappedCall call)
    {
        if (call.Arguments.Count != 3 || StaticOperandExtent(call.Arguments[0]) is not { } extent
            || !InRange(call.Arguments[1], extent.Rows, out var row)
            || !InRange(call.Arguments[2], extent.Columns, out var column)) { return null; }

        // Keep the native reference expression intact. Only its extent is known.
        return (row == 0 ? extent.Rows : 1, column == 0 ? extent.Columns : 1);

        bool InRange((int Start, int End) argument, int limit, out double index)
            => TrySignedNumericLiteral(argument, out index) && index >= 0 && index <= limit && Math.Truncate(index) == index;
    }

    private static (string Left, string Right) BindOperandExtents(LetScope scope, string stem, string dimension, string left, string right)
        => (BindOperandExtent(scope, stem + "1", dimension, left, null),
            BindOperandExtent(scope, stem + "2", dimension, right, null));

    private static string BindOperandExtent(LetScope scope, string stem, string dimension, string operand, int? size)
        => size is { } known ? Dimension(known) : scope.Bind(stem, $"IFERROR({dimension}({operand}),1)");

    private static bool BroadcastCompatible(int left, int right) => left == right || left == 1 || right == 1;

    private static string ColumnMajorPositions(string rows, string columns)
        => $"_xlfn.SEQUENCE({rows},1,0)+{rows}*_xlfn.SEQUENCE(1,{columns},0)";

    private static string ScalarResultError(string value) => $"IF(IFERROR(ROWS({value})*COLUMNS({value}),1)=1,{value},0)";

    private static string PreserveSingletonMatrix(string matrix)
        => $"IF(IFERROR(ROWS({matrix})*COLUMNS({matrix}),1)=1,IF(_xlfn.SEQUENCE(1)>0,{matrix},0),{matrix})";

    private static string NumericLogicals(string operand) => NumericLogicals(operand, operand);

    private static string NumericLogicals(string operand, string otherwise)
        => $"IF(ISLOGICAL({operand}),--{operand},{otherwise})";

    private string PreserveReferenceArrayResult(string expression)
    {
        var (first, last) = Unwrap((0, tokens.Count));
        if (last != first + 1) { return expression; }
        var token = tokens[first];
        var kind = token.LookupArrayResult ? "XLOOKUP" : "OFFSET";
        // Calc stores selected logicals as numbers in an authored matrix.
        // Keep the reference available to functions inside the formula.
        if (token.OffsetArrayPredicate) { expression = $"1*({expression})"; }
        else if (token.LookupArrayMaterialization is { } projection) { expression = projection; }
        else if (token.OffsetReference || token.LookupArrayResult)
        {
            var scope = new LetScope(token.LookupArrayResult ? "_xlpm.lookup." : "_xlpm.oa.", false);
            var values = scope.Bind("values", expression);
            var result = token.LookupArrayResult ? NumericLogicals(values) : $"IF(ISLOGICAL({values}),{values}*1,{values})";
            expression = scope.Finish(result, logical: false, out _);
        }
        else { return expression; }
        if (expression.Length > MaxFormulaLength) { Limit($"An {kind} array result exceeds the XLSX 8192-character bound."); }
        CheckNesting(expression, kind + " array result");
        return expression;
    }

    private bool ArrayOperandProducesValues((int Start, int End) argument)
    {
        if (ProducesValues(argument)) { return true; }
        var (start, end) = Unwrap(argument);
        if (start == end) { return false; }
        if (end == start + 1) { return tokens[start].MaterializedValues; }

        // A predicate can read a range and still produce only logical values.
        if (tokens[start].Text is not ("ISBLANK(" or "ISERROR(" or "ISERR(" or "ISNA(" or "ISNUMBER("
            or "ISTEXT(" or "ISNONTEXT(" or "ISLOGICAL(")) { return false; }
        return IsCompleteNativeCall(start, end);
    }

    private bool IsCompleteNativeCall(int start, int end)
    {
        var depth = 1;
        for (var index = start + 1; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index].Text;
            if (token.EndsWith('(')) { depth++; }
            else if (token == ")" && --depth == 0) { return index == end - 1; }
        }
        return false;
    }

    private static string ProjectMatrix(string matrix, string rows, string columns, string height, string width)
        => $"_xlfn.CHOOSECOLS(_xlfn.CHOOSEROWS({matrix},IF({rows}<={height},{rows},1)),IF({columns}<={width},{columns},1))";

    private static string BroadcastMatrixCell(string matrix, string rows, string columns, string height, string width)
        => $"IF((({height}=1)+({rows}<={height}))*(({width}=1)+({columns}<={width})),{ProjectMatrix(matrix, rows, columns, height, width)},#VALUE!)";

    private Token? ArrayAreaToken(MappedCall call, int index)
    {
        if (index >= call.Arguments.Count) { return null; }
        var (start, end) = Unwrap(call.Arguments[index]);
        return end == start + 1 && tokens[start].Area is not null ? tokens[start] : null;
    }

    private bool ArrayControlHasBareRange(MappedCall call, int index)
        => ArrayAreaToken(call, index) is { ScalarCell: false };

    private bool ArrayControlIsConstructed(MappedCall call, int index)
        => index < call.Arguments.Count && call.Arguments[index] is { } argument && argument.Start != argument.End
            && !ArrayControlHasBareRange(call, index) && (ConstantArrayExtent(argument) is not null || !IsScalarOrSingletonArray(argument));

    private bool ArrayControlReachesGridEdge(MappedCall call, int index)
        => ArrayAreaToken(call, index) is { ScalarCell: false, Area: { } area }
            && (area.First.Shape != 0 || Math.Max(area.First.Row, area.Last.Row) == SheetGeometry.MaxRows
                || Math.Max(area.First.Column, area.Last.Column) == SheetGeometry.MaxColumns);

    private string? ArrayReshapeControlError(MappedCall call, string name, bool arrayContext)
    {
        if (arrayContext && (ArrayControlReachesGridEdge(call, 1) || ArrayControlReachesGridEdge(call, 2)))
        { return name + " flags that reach the grid edge have no qualified used-area mapping."; }
        if (!arrayContext && (ArrayControlHasBareRange(call, 1) && ArrayControlIsConstructed(call, 2)
            || ArrayControlHasBareRange(call, 2) && ArrayControlIsConstructed(call, 1)))
        { return name + " cannot combine an implicitly intersected range with a flag array."; }
        return null;
    }

    private ArrayControl BindArrayControl(LetScope scope, MappedCall call, int index, string stem, bool arrayContext,
        List<string> eager, Func<string, bool, string> convert)
    {
        if (!arrayContext && ArrayAreaToken(call, index) is { ScalarCell: false } token)
        {
            var intersection = BindWorksheetCellIntersection(scope, stem, token);
            return new(convert(intersection.Value, false), "1", "1", false);
        }

        var argument = call.Arguments[index];
        var constant = ConstantArrayExtent(argument);
        var extent = StaticOperandExtent(argument) ?? constant;
        var matrix = constant is not null || !IsScalarOrSingletonArray(argument);
        var raw = BindArrayOperand(scope, stem + "raw", argument);
        BindArrayOperandScalarState(scope, stem, argument, raw, eager);
        var rows = matrix ? BindOperandExtent(scope, stem + "h", "ROWS", raw, extent?.Rows) : "1";
        var columns = matrix ? BindOperandExtent(scope, stem + "w", "COLUMNS", raw, extent?.Columns) : "1";
        var value = convert(raw, matrix);
        return new(matrix ? scope.Bind(stem + "arr", PreserveSingletonMatrix(value)) : value, rows, columns, matrix);
    }

    private string BindSingletonReferenceFault(LetScope scope, MappedCall call, string stem, string data, bool materialized)
    {
        var source = ArrayAreaToken(call, 0);
        if (source is { ScalarCell: true, ExplicitRange: false }) { return data; }
        if (source is not null || materialized) { return "0"; }
        var reference = ReferenceSelectionTest(call.Arguments[0], includeAreas: true);
        return reference == "FALSE()" ? "0"
            : scope.Bind(stem, $"IF(AND(IFERROR({reference},FALSE()),IFERROR(ROWS({data})*COLUMNS({data}),1)=1),{data},0)");
    }

    private readonly record struct ArrayControl(string Value, string Rows, string Columns, bool Matrix);

    private string BindIsScalarArrayOperand(LetScope scope, string name, (int Start, int End) argument, string value, string reference)
    {
        var (first, last) = Unwrap(argument);
        if (reference == "TRUE()" || last == first + 1 && tokens[first].ConstantArray) { return "FALSE()"; }
        if (IsScalarTest(argument)) { return "TRUE()"; }

        // A scalar error is evaluated with the arguments. References and
        // arrays can carry errors that the operation never reads.
        var isArray = $"OR(IFERROR(ROWS({value})*COLUMNS({value})>1,FALSE()),IFERROR(TYPE({value})=64,FALSE()))";
        var test = reference == "FALSE()" ? $"NOT({isArray})" : $"IF({isArray},FALSE(),NOT(IFERROR({reference},FALSE())))";
        return scope.Bind(name, test);
    }

    private string BindArrayOperand(LetScope scope, string stem, (int Start, int End) argument)
        => scope.Bind(stem, Argument(argument), GeneratedLetOperand(argument)
            ?? GeneratedLetArithmetic(argument, includeConstructedMatrices: true));

    private string BindArrayOperandScalarState(LetScope scope, string stem, (int Start, int End) argument, string value, List<string> eagerErrors)
    {
        var scalar = BindIsScalarArrayOperand(scope, stem + "scalar", argument, value, ReferenceSelectionTest(argument, includeAreas: true));
        if (scalar != "FALSE()") { eagerErrors.Add(scope.Bind(stem + "err", $"IF({scalar},{value},0)")); }
        return scalar;
    }

    private string BindReductionOperand(LetScope scope, string stem, (int Start, int End) argument, LetOperand? generated)
    {
        if (generated is not { } operand) { return scope.Bind(stem, TokenText(argument)); }
        // The reducer also uses the operand's scalar error expression, which shares these names.
        foreach (var binding in operand.Program.Declarations) { scope.BindName(binding.Name, binding.Value); }
        return scope.Bind(stem, operand.Result);
    }

    private static string BindFirstColumnError(LetScope scope, string value, string rows, string columns, string scan, string fallback, string stem = "")
    {
        var size = scope.Bind(stem + "size", $"{rows}*{columns}");
        var ordinal = scope.Bind(stem + "err", $"IF({scan},MIN(IF(ISERROR({value}),{ColumnMajorPositions(rows, columns)},{size})),{size})");
        var coordinates = CashFlowCoordinates(ordinal, rows, columns, columnOrder: true, vector: false);
        return $"IF({ordinal}<{size},INDEX({value},{coordinates}),{fallback})";
    }

    private bool IsCellOperand((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start].Area is { } area && IsSingleCell(area);
    }

    private bool IsSingleCellIndexOperand((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end == start + 1)
        {
            return tokens[start] is { ComputedExtent: (1, 1) } token
                && token.Text.StartsWith("INDEX(", StringComparison.Ordinal);
        }
        return end == start + 7 && tokens[start].Text == "INDEX(" && tokens[start + 1].Area is not null
            && tokens[start + 2].Text == "," && tokens[start + 4].Text == ","
            && PositivePosition(start + 3) && PositivePosition(start + 5) && tokens[start + 6].Text == ")";

        bool PositivePosition(int index)
            => tokens[index].TryNumericLiteral(out var position) && position > 0 && position == Math.Truncate(position);
    }

    private static string FirstExpressionError(IReadOnlyList<string> operands)
    {
        var result = "0";
        for (var index = operands.Count - 1; index >= 0; index--)
        {
            var value = operands[index];
            result = $"IF(ISERROR({value}),{value},{result})";
        }
        return result;
    }

    private static string BroadcastOverlap(string left, string right)
        => $"IF({left}=1,{right},IF({right}=1,{left},MIN({left},{right})))";

    private string GuardMissingArrayOperands(LetScope scope, MappedCall call, string left, string right, string result)
    {
        if (IsScalarTest(call.Arguments[0]) || IsScalarTest(call.Arguments[1])) { return result; }
        if (StaticOperandExtent(call.Arguments[0]) is { } a && StaticOperandExtent(call.Arguments[1]) is { } b
            && BroadcastCompatible(a.Rows, b.Rows) && BroadcastCompatible(a.Columns, b.Columns)) { return result; }

        return KeepMissingArrayPositions(scope, left, right, result, null, null);
    }

    private static string KeepMissingArrayPositions(LetScope scope, string left, string right, string result,
        (int Rows, int Columns)? leftExtent, (int Rows, int Columns)? rightExtent)
        => KeepMissingArrayPositions(scope, "", left, right, result, leftExtent, rightExtent);

    private static string KeepMissingArrayPositions(LetScope scope, string prefix, string left, string right, string result,
        (int Rows, int Columns)? leftExtent, (int Rows, int Columns)? rightExtent)
    {
        // Some array functions retain the outer rectangle and supply #VALUE!
        // where a non-singleton operand ends before the other one.
        var rowsPresent = Present("r", "ROWS", leftExtent?.Rows, rightExtent?.Rows);
        var columnsPresent = Present("c", "COLUMNS", leftExtent?.Columns, rightExtent?.Columns);
        var present = rowsPresent is null ? columnsPresent : columnsPresent is null ? rowsPresent : $"({rowsPresent})*({columnsPresent})";
        return present is null ? result : $"IF({present},{result},#VALUE!)";

        string? Present(string stem, string dimension, int? a, int? b)
        {
            if (a == 1 || b == 1) { return null; }
            if (a is { } first && b is { } second)
            {
                if (first == second) { return null; }
                var longer = Dimension(Math.Max(first, second));
                var shorter = Dimension(Math.Min(first, second));
                var size = dimension == "ROWS" ? longer : "1," + longer;
                return $"_xlfn.SEQUENCE({size})<={shorter}";
            }

            var leftSize = BindOperandExtent(scope, prefix + stem + "1", dimension, left, a);
            var rightSize = BindOperandExtent(scope, prefix + stem + "2", dimension, right, b);
            var maximum = $"MAX({leftSize},{rightSize})";
            var extent = dimension == "ROWS" ? maximum + ",1" : "1," + maximum;
            return $"_xlfn.SEQUENCE({extent},1,1)<={BroadcastOverlap(leftSize, rightSize, a, b)}";
        }
    }

    private static string BroadcastOverlap(string left, string right, int? a, int? b)
        // Extent two survives both singleton broadcasting and overlap with any longer axis.
        => a == 2 || b == 2 ? "2"
            : a is not null ? $"IF({right}=1,{left},MIN({left},{right}))"
            : b is not null ? $"IF({left}=1,{right},MIN({left},{right}))"
            : BroadcastOverlap(left, right);
}
