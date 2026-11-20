namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private bool InArrayCalculation() => arrayFormula || frames.Exists(static frame => frame.Mapped is { } parent
        && (parent.Name == "SUMPRODUCT" || IsPairedStatistic(parent.Name)));

    private (int Rows, int Columns)? StaticOperandExtent((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end != start + 1 || tokens[start].Area is not { First.Shape: 0, Last.Shape: 0 } area) { return null; }
        return (Math.Abs(area.Last.Row - area.First.Row) + 1, Math.Abs(area.Last.Column - area.First.Column) + 1);
    }

    private static (string Left, string Right) BindOperandExtents(LetScope scope, string stem, string dimension, string left, string right)
    {
        scope.Bind(stem + "1", $"IFERROR({dimension}({left}),1)");
        scope.Bind(stem + "2", $"IFERROR({dimension}({right}),1)");
        return (scope.Prefix + stem + "1", scope.Prefix + stem + "2");
    }

    private static bool BroadcastCompatible(int left, int right) => left == right || left == 1 || right == 1;

    private static string BroadcastOverlap(string left, string right)
        => $"IF({left}=1,{right},IF({right}=1,{left},MIN({left},{right})))";

    private string GuardMissingArrayOperands(LetScope scope, MappedCall call, string left, string right, string result)
    {
        if (IsScalarTest(call.Arguments[0]) || IsScalarTest(call.Arguments[1])) { return result; }
        if (StaticOperandExtent(call.Arguments[0]) is { } a && StaticOperandExtent(call.Arguments[1]) is { } b
            && BroadcastCompatible(a.Rows, b.Rows) && BroadcastCompatible(a.Columns, b.Columns)) { return result; }

        // Some array functions retain the outer rectangle and supply #VALUE!
        // where a non-singleton operand ends before the other one.
        var rowsPresent = Present("r", "ROWS");
        var columnsPresent = Present("c", "COLUMNS");
        return $"IF(({rowsPresent})*({columnsPresent}),{result},#VALUE!)";

        string Present(string stem, string dimension)
        {
            var (first, second) = BindOperandExtents(scope, stem, dimension, left, right);
            var longer = $"MAX({first},{second})";
            var shorter = BroadcastOverlap(first, second);
            var size = dimension == "ROWS" ? longer + ",1" : "1," + longer;
            return $"_xlfn.SEQUENCE({size},1,1)<={shorter}";
        }
    }
}
