namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static string MissingPair(string left, string right)
        => $"ISTEXT({left})+ISBLANK({left})+ISTEXT({right})+ISBLANK({right})";

    private string BindDepreciationPair(LetScope scope, MappedCall call, (string Raw, LetOperand? Generated) left,
        (string Raw, LetOperand? Generated) right, string? point)
    {
        var a = left.Raw;
        var b = right.Raw;
        var rows = BindOperandExtent(scope, "rows", "ROWS", a, null);
        var columns = BindOperandExtent(scope, "columns", "COLUMNS", a, null);
        var same = scope.Bind("shape", $"AND({rows}=IFERROR(ROWS({b}),1),{columns}=IFERROR(COLUMNS({b}),1))");
        var squaredDifference = call.Name == "SUMXMY2";
        var pairedSquares = IsPairedSquare(call.Name);
        // SUMXMY2 uses array subtraction. The other reductions exclude a pair
        // before looking at either value when either member is text or blank.
        var skip = squaredDifference ? null : scope.Bind("skip", $"IF({same},{MissingPair(a, b)},1)");
        string values;
        string statistic;
        string? prediction = null;
        if (pairedSquares)
        {
            if (squaredDifference)
            {
                values = scope.Bind("differences", $"IF({same},IF(ISERROR({b}),{b},IF(ISERROR({a}),{a},{a}-{b})),0)");
                statistic = $"SUMSQ({values})";
            }
            else
            {
                var sign = call.Name == "SUMX2MY2" ? '-' : '+';
                values = scope.Bind("squares", $"IF({skip},0,IF(ISERROR({a}),{a},IF(ISERROR({b}),{b},{a}*{a}{sign}{b}*{b})))");
                statistic = $"SUM({values})";
            }
        }
        else
        {
            values = scope.Bind("errors", $"IF({skip},0,IF(ISERROR({b}),{b},{a}))");
            var x = scope.Bind("numericLeft", $"IF({skip},\"\",{a}*1)");
            var y = scope.Bind("numericRight", $"IF({skip},\"\",{b}*1)");
            var count = scope.Bind("count", $"SUMPRODUCT(--({skip}=0))");
            prediction = point is null ? null : BindCalcNumberWithBlankCells(scope, "point", point, IsCellOperand(call.Arguments[0]));
            statistic = call.Name == "STEYX" ? StandardError(x, y, count)
                : prediction is null ? $"{call.Name}({x},{y})" : $"FORECAST({prediction},{x},{y})";
            statistic = $"IF({count}<{(call.Name == "STEYX" ? 3 : 1)},#VALUE!,{statistic})";
        }

        // Matrix contents are visited by column after matching the two dimensions.
        var result = BindFirstColumnError(scope, values, rows, columns, $"OR(ISERROR({values}))", statistic);
        List<string> eager = [];
        if (point is not null && prediction is not null)
        {
            var pointArgument = call.Arguments[0];
            if (!IsCellOperand(pointArgument) && EagerOperandCondition(pointArgument, point, null) is { } condition)
            { eager.Add(scope.Bind("pointFailure", $"IF({condition},{point},0)")); }
            var scalar = $"AND(IFERROR(ROWS({point}),1)=1,IFERROR(COLUMNS({point}),1)=1)";
            result = $"IF({scalar},IF(ISERROR({prediction}),{prediction},{result}),#VALUE!)";
        }

        result = $"IF({same},{result},#VALUE!)";
        var offset = PairedDataOffset(call.Name);
        var leftCell = BindFailure(left, call.Arguments[offset]);
        var rightCell = BindFailure(right, call.Arguments[offset + 1]);
        // A single-cell reference is read when the reducer fetches its arrays.
        if (leftCell is not null) { result = $"IF(ISERROR({leftCell}),{leftCell},{result})"; }
        if (rightCell is not null) { result = $"IF(ISERROR({rightCell}),{rightCell},{result})"; }
        var failure = scope.Bind("failure", FirstExpressionError(eager));
        return $"IF(ISERROR({failure}),{failure},{result})";

        string StandardError(string knownY, string knownX, string count)
        {
            var dx = scope.Bind("centeredX", $"IF({skip},0,{knownX}-AVERAGE({knownX}))");
            var dy = scope.Bind("centeredY", $"IF({skip},0,{knownY}-AVERAGE({knownY}))");
            var variance = scope.Bind("variance", $"SUMSQ({dx})");
            var slope = scope.Bind("slope", $"SUMPRODUCT({dx},{dy})/{variance}");
            // Squaring the fitted residuals avoids cancellation on exact and nearly exact lines.
            return $"IF({variance}<POWER(2,-1022),#DIV/0!,SQRT(SUMSQ({dy}-{slope}*{dx})/({count}-2)))";
        }

        string? BindFailure((string Raw, LetOperand? Generated) operand, (int Start, int End) argument)
        {
            if (IsCellOperand(argument)) { return operand.Raw; }
            var error = operand.Generated?.Program.ArrayEagerError ?? ScalarResultError(operand.Raw);
            if (IsSingleCellIndexOperand(argument))
            {
                var reference = scope.Bind("isCell", $"ISREF({Argument(argument)})");
                eager.Add(scope.Bind("indexError", $"IF({reference},0,{error})"));
                return scope.Bind("cellError", $"IF({reference},{operand.Raw},0)");
            }
            eager.Add(scope.Bind("operandError", error));
            return null;
        }
    }
}
