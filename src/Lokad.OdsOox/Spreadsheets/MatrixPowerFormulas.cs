namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private bool IsMatrixPower(MappedCall call)
        // Calc's scalar and matrix paths apply different domains and error rules.
        => InArrayCalculation() && (!IsScalarTest(call.Arguments[0]) || !IsScalarTest(call.Arguments[1]));

    private string? CompileMatrixPower(MappedCall call)
    {
        var left = call.Arguments[0];
        var right = call.Arguments[1];
        if (PowerOperandIncludesUnion(left) || PowerOperandIncludesUnion(right)) { return null; }

        var scope = new LetScope(CalendarPrefix(call, PowerBindingPrefix, nested: true), nested: true);
        var basis = BindPowerOperand(scope, "b", left, out var baseError);
        var exponent = BindPowerOperand(scope, "e", right, out var exponentError);
        var number = basis.Number;
        var power = exponent.Number;
        var rawBase = basis.Raw ?? number;
        var rawExponent = exponent.Raw ?? power;
        var leftExtent = PowerExtent(left);
        var rightExtent = PowerExtent(right);
        var leftIsMatrix = IsMatrix(leftExtent);
        var rightIsMatrix = IsMatrix(rightExtent);
        var (rowsLeft, rowsRight) = Axis("h", "ROWS", leftExtent?.Rows, rightExtent?.Rows);
        var (columnsLeft, columnsRight) = Axis("w", "COLUMNS", leftExtent?.Columns, rightExtent?.Columns);
        var baseMatrix = MatrixTest("bm", leftIsMatrix, rowsLeft, columnsLeft);
        var exponentMatrix = MatrixTest("em", rightIsMatrix, rowsRight, columnsRight);
        var paired = leftIsMatrix == false || rightIsMatrix == false ? "0"
            : leftIsMatrix == true && rightIsMatrix == true ? "1"
            : Bind("pair", $"{baseMatrix}*{exponentMatrix}");

        var absoluteBase = Bind("a", $"ABS({number})");
        var absoluteExponent = Bind("x", $"ABS({power})");
        var allowOddRoots = paired switch { "0" => "1", "1" => null, _ => "1-" + paired };
        var sign = BindPowerSign(call, scope, number, absoluteExponent, allowOddRoots);
        var magnitude = Bind("m", $"POWER({absoluteBase},{power})");
        var signed = $"{sign}*{magnitude}";
        var normal = $"IF({ComparePowerNumbers(magnitude, "POWER(2,-1022)")}<0,#NUM!,{signed})";
        var arithmetic = paired switch { "0" => normal, "1" => signed, _ => $"IF({paired},{signed},{normal})" };
        var zeroBase = $"IF({power}<0,#NUM!,0)";
        var numericResult = Bind("value", $"IF({absoluteBase}=0,{zeroBase},IFERROR({arithmetic},#NUM!))");

        // Retain the other operand's broadcast shape even when one side is an identity.
        var unitBase = $"IFERROR({ComparePowerNumbers(number, "1")}=0,FALSE())*(1+ISERROR({power}))";
        var zeroExponent = $"IFERROR({power}=0,FALSE())*(1+ISERROR({number}))";
        var identity = $"{unitBase}+{zeroExponent}";
        var errors = Bind("err", $"ISERROR({number})+ISERROR({power})");
        var errorResult = "#NUM!";
        string? textError = null;
        if (paired != "0")
        {
            var firstError = $"IF(ISERROR({number}),{number},{power})";
            var ordered = $"IF(ISERROR({rawBase}),{rawBase},IF(ISERROR({rawExponent}),{rawExponent},{firstError}))";
            errorResult = Bind("order", paired == "1" ? ordered : $"IF({paired},{ordered},#NUM!)");
            // With a text operand, the matrix evaluator checks errors before applying identities.
            textError = $"(ISTEXT({rawBase})+ISTEXT({rawExponent}))*{errors}";
            if (paired != "1") { textError = $"({paired})*({textError})"; }
        }
        var result = $"IF({identity},1,IF({errors},{errorResult},{numericResult}))";
        if (textError is not null) { result = $"IF({textError},{errorResult},{result})"; }
        if (paired != "1" && ConsumesPowerArrayWithoutErrorHandling())
        {
            result = PreserveScalarError(right, exponent, rightIsMatrix, leftIsMatrix, exponentMatrix, baseMatrix, number, result);
            result = PreserveScalarError(left, basis, leftIsMatrix, rightIsMatrix, baseMatrix, exponentMatrix, power, result);
        }
        if (leftIsMatrix != true && rightIsMatrix != true)
        {
            // Computed operands can return two scalars in an array calculation.
            var scalar = SelectScalarPowerErrors(call, basis, exponent, $"IF({absoluteExponent}=0,1,{numericResult})");
            result = $"IF({baseMatrix}+{exponentMatrix},{result},{scalar})";
        }
        if (paired != "0" && !CompatibleExtents())
        {
            var rows = Overlap(rowsLeft, rowsRight, leftExtent?.Rows, rightExtent?.Rows);
            var columns = Overlap(columnsLeft, columnsRight, leftExtent?.Columns, rightExtent?.Columns);
            if (paired == "1") { result = $"_xlfn.TAKE({result},{rows},{columns})"; }
            else
            {
                var values = Bind("matrix", result);
                result = $"IF({paired},_xlfn.TAKE({values},{rows},{columns}),{values})";
            }
        }

        if (baseError is not null || exponentError is not null)
        {
            var candidates = new[] { baseError ?? ScalarError(rawBase, baseMatrix), exponentError ?? ScalarError(rawExponent, exponentMatrix) };
            var eager = scope.Bind("failure", FirstExpressionError(candidates));
            scope.ArrayEagerError = eager;
            var rows = $"MAX({rowsLeft},{rowsRight})";
            var columns = $"MAX({columnsLeft},{columnsRight})";
            result = $"IF(ISERROR({eager}),{eager}+0*_xlfn.SEQUENCE({rows},{columns}),{result})";
        }

        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        (string Left, string Right) Axis(string stem, string dimension, int? a, int? b)
            => a is { } first && b is { } second ? (Dimension(first), Dimension(second))
                : BindOperandExtents(scope, stem, dimension, number, power);

        string MatrixTest(string stem, bool? known, string rows, string columns)
            => known switch { true => "1", false => "0", null => Bind(stem, $"({rows}>1)+({columns}>1)>0") };

        bool CompatibleExtents() => leftExtent is { } a && rightExtent is { } b
            && BroadcastCompatible(a.Rows, b.Rows) && BroadcastCompatible(a.Columns, b.Columns);

        string Bind(string name, string value) => BindPowerValue(scope, name, value);

        static string ScalarError(string raw, string matrix) => $"IF({matrix},0,{raw})";

        static bool? IsMatrix((int Rows, int Columns)? extent) => extent is { } size ? size != (1, 1) : null;
        static string Dimension(int extent) => FormattableString.Invariant($"{extent}");
        static string Overlap(string leftSize, string rightSize, int? a, int? b)
            => a is { } x && b is { } y ? Dimension(x == 1 || y == 1 ? Math.Max(x, y) : Math.Min(x, y))
                : BroadcastOverlap(leftSize, rightSize);
    }

    private (int Rows, int Columns)? PowerExtent((int Start, int End) argument)
        => IsScalarTest(argument) ? (1, 1) : StaticOperandExtent(argument);

    private string PreserveScalarError((int Start, int End) argument, (string? Raw, string Number) operand,
        bool? isMatrix, bool? peerIsMatrix, string matrix, string peerMatrix, string peer, string result)
    {
        if (operand.Raw is not { } raw || isMatrix == true || peerIsMatrix == false || IsLiteralOperandError(argument)) { return result; }
        var error = PairedEagerOperandError(raw, peer);
        if (isMatrix is null) { error = $"IF({matrix},0,{error})"; }
        if (peerIsMatrix is null) { error = $"IF({peerMatrix},{error},0)"; }
        return $"IF({error},{raw},{result})";
    }

    private bool ConsumesPowerArrayWithoutErrorHandling()
    {
        // A direct reduction or its INDEX selector retains a computed scalar error.
        // Element-wise error handling consumes the calculated matrix before that reduction.
        for (var index = frames.Count - 1; index >= 0; index--)
        {
            var frame = frames[index];
            if (!frame.Function) { continue; }
            var function = tokens[frame.Opening].Text;
            if (function == "SUMPRODUCT(") { return true; }
            if (function is "ABS(" or "SIGN(" or "INT(" or "TRUNC(") { continue; }
            if (function != "INDEX(" || frame.Separators != 0) { return false; }
        }
        return false;
    }
}
