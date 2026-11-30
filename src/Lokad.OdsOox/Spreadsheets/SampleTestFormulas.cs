namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsSampleTest(string name) => IsStudentTest(name) || IsVarianceTest(name);

    private readonly record struct TestSample(string Raw, string Values, string Rows, string Columns);

    private TestSample BindTestSample(LetScope scope, (int Start, int End) argument, string stem)
    {
        var raw = scope.Bind(stem, Argument(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        var values = scope.Bind(stem + "Values", $"IF(ISBLANK({raw}),\"\",{NumericLogicals(raw)})");
        var extent = StaticOperandExtent(argument);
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
        var expression = scope.FinishCompact(call, result, CompactVariableBalanceBindings);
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
}
