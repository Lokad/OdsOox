namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const int HalfSubnormalUnitExponent = 537;

    private static bool IsSampleTest(string name) => IsStudentTest(name) || IsVarianceTest(name) || IsChiSquareTest(name);

    private readonly record struct TestSample(string Raw, string Values, string Rows, string Columns);

    private TestSample BindTestSample(LetScope scope, (int Start, int End) argument, string stem)
        => BindTestSample(scope, argument, stem, expression: null);

    private TestSample BindTestSample(LetScope scope, (int Start, int End) argument, string stem, string? expression)
    {
        var raw = scope.Bind(stem, expression ?? Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        return BindTestSampleValues(scope, stem, raw, StaticOperandExtent(argument));
    }

    private static TestSample BindTestSampleValues(LetScope scope, string stem, string raw, (int Rows, int Columns)? extent)
    {
        var values = scope.Bind(stem + "Values", $"IF(ISBLANK({raw}),\"\",{NumericLogicals(raw)})");
        return new(raw, values, BindOperandExtent(scope, stem + "Rows", "ROWS", values, extent?.Rows),
            BindOperandExtent(scope, stem + "Columns", "COLUMNS", values, extent?.Columns));
    }

    private static string BindTestSampleError(LetScope scope, TestSample sample, string stem)
    {
        var values = sample.Values;
        var error = BindFirstColumnError(scope, values, sample.Rows, sample.Columns, $"OR(ISERROR({values}))", "0", stem);
        return scope.Bind(stem + "Error", error);
    }

    private string PreserveTestArgumentError(LetScope scope, (int Start, int End) argument, string value, string fallback)
    {
        var (first, last) = Unwrap(argument);
        if (last == first + 1 && tokens[first] is { Area: not null } or { ConstantArray: true }) { return fallback; }
        var error = scope.Bind("argumentError", $"IF(ISREF({value}),0,{ScalarResultError(value)})");
        return $"IF(ISERROR({error}),{error},{fallback})";
    }

    private string FinishSampleTest(MappedCall call, LetScope scope, string result)
    {
        // These bindings are already compact and unique within their enclosing formula.
        var expression = IsChiSquareTest(call.Name) || IsZTest(call.Name) ? scope.Finish(call, result)
            : scope.FinishCompact(call, result, CompactVariableBalanceBindings);
        if (namedDefinition)
        {
            // Defined names have no array-formula attribute to apply to the sample calculations.
            expression = $"SUMPRODUCT({expression})";
            call.GeneratedLet = null;
        }
        CheckNesting(expression, call.Name);
        arrayFormula = true;
        return expression;
    }

    private string PreserveLoadedTestArgumentErrors(LetScope scope, MappedCall call, TestSample left, TestSample right, string result)
    {
        // Calc first evaluates expressions in argument order, then loads single-cell references from right to left.
        var (leftValueError, leftCellError) = ArgumentErrors(call.Arguments[0], left);
        var (rightValueError, rightCellError) = ArgumentErrors(call.Arguments[1], right);
        result = ReadError(leftCellError, result);
        result = ReadError(rightCellError, result);
        result = ReadError(rightValueError, result);
        return ReadError(leftValueError, result);

        (string? Value, string? Cell) ArgumentErrors((int Start, int End) argument, TestSample sample)
        {
            var (first, last) = Unwrap(argument);
            var token = tokens[first];
            if (last == first + 1)
            {
                if (token is { ScalarCell: true, ExplicitRange: false }
                    || token.DefinedName && lookupNames.Resolve(token.Text, context.Sheet) is (1, 1)) { return (null, sample.Raw); }
                if (token is { Area: not null } or { ConstantArray: true }) { return (null, null); }
            }
            if (IsFixedCellIndex(first, last)) { return (null, sample.Raw); }

            var reference = scope.Bind("isReference", $"ISREF({sample.Raw})");
            var error = scope.Bind("scalarError", $"IF({sample.Rows}*{sample.Columns}=1,{sample.Raw},0)");
            var value = scope.Bind("valueError", $"IF({reference},0,{error})");
            var cell = token.MayReturnReference ? scope.Bind("cellError", $"IF({reference},{error},0)") : null;
            return (value, cell);
        }

        bool IsFixedCellIndex(int first, int last)
        {
            // A known in-bounds INDEX still denotes a cell when Calc's LET loses reference identity on an error.
            if (!IsSingleCellIndexOperand((first, last))) { return false; }
            if (last == first + 1) { return true; }
            return StaticOperandExtent((first + 1, first + 2)) is { } dimensions
                && tokens[first + 3].TryNumericLiteral(out var row) && row <= dimensions.Rows
                && tokens[first + 5].TryNumericLiteral(out var column) && column <= dimensions.Columns;
        }

        static string ReadError(string? value, string fallback)
            => value is null ? fallback : $"IF(ISERROR({value}),{value},{fallback})";
    }

    // Adding 2^52 moves fractional units into the binary64 integer range with ties-to-even rounding.
    private static string RoundBinary64Units(string units, string integral)
        => $"IF(ABS({units})>={integral},{units},SIGN({units})*STANDARDIZE(ABS({units})+{integral},{integral},1))";
}
