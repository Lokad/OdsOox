namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string CompileDepreciationSumProduct(MappedCall call)
    {
        var scope = new LetScope(DepreciationBindingPrefix, InLetComposition(), NextVariableBalanceBinding);
        string result;
        if (call.Arguments.Count == 1)
        {
            var argument = call.Arguments[0];
            var raw = scope.Bind("raw", TokenText(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
            result = BindColumnOrderedSum(scope, raw, null);
        }
        else
        {
            result = BindDepreciationProducts(call, scope);
        }
        var expression = scope.Finish(call, result, CompactVariableBalanceBindings);
        CheckNesting(expression, call.Name);
        arrayFormula = true;
        return expression;
    }

    private string BindDepreciationProducts(MappedCall call, LetScope scope)
    {
        var inputs = new (string Raw, string Rows, string Columns, string? Cell)[call.Arguments.Count];
        List<string> failures = [];
        for (var index = 0; index < inputs.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = call.Arguments[index];
            var generated = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
            var cell = IsCellOperand(argument);
            var selection = IsSingleCellIndexOperand(argument);
            var raw = BindReductionOperand(scope, "raw", argument, generated);
            var rows = BindOperandExtent(scope, "rows", "ROWS", raw, cell || selection ? 1 : null);
            var columns = BindOperandExtent(scope, "columns", "COLUMNS", raw, cell || selection ? 1 : null);
            var reference = cell ? "1" : selection ? scope.Bind("reference", $"ISREF({Argument(argument)})") : null;
            inputs[index] = (raw, rows, columns, reference);
            if (cell) { continue; }
            var scalar = reference is null ? $"IF({rows}*{columns}=1,{raw},0)" : $"IF({reference},0,{raw})";
            if (generated?.Program.ArrayEagerError is { } prior)
            {
                var error = scope.Bind("error", prior);
                scalar = $"IF(ISERROR({error}),{error},{scalar})";
            }
            failures.Add(scope.Bind("failure", scalar));
        }

        // Expression failures precede matrix coercion. The reducer then fetches its
        // operands from the right, checking each extent against the last operand.
        var last = inputs[^1];
        var shape = "0";
        for (var index = 0; index < inputs.Length; index++)
        {
            var input = inputs[index];
            if (index != inputs.Length - 1)
            { shape = $"IF(({input.Rows}={last.Rows})*({input.Columns}={last.Columns}),{shape},#VALUE!)"; }
            if (input.Cell is { } reference)
            {
                var error = reference == "1" ? $"ISERROR({input.Raw})" : $"IF({reference},ISERROR({input.Raw}),FALSE())";
                shape = $"IF({error},{input.Raw},{shape})";
            }
        }
        var invalid = scope.Bind("shape", shape);
        var valid = scope.Bind("valid", $"NOT(ISERROR({invalid}))");
        var eager = scope.Bind("error", FirstExpressionError(failures));

        var product = last.Raw;
        for (var index = inputs.Length - 2; index >= 0; index--)
        {
            var next = inputs[index].Raw;
            // Text suppresses a position even if another operand has an error.
            product = scope.Bind("product", $"IF({valid},IF(ISTEXT({product})+ISTEXT({next}),\"\","
                + $"IF(ISERROR({product}),{product},{product}*{next})),0)");
        }
        var sum = BindColumnOrderedSum(scope, product, (last.Rows, last.Columns));
        return $"IF(ISERROR({eager}),{eager},IF({valid},{sum},{invalid}))";
    }

    private static string BindColumnOrderedSum(LetScope scope, string raw, (string Rows, string Columns)? extent)
    {
        var values = scope.Bind("values", CoerceSumProductOperand(raw));
        var sum = scope.Bind("sum", $"SUMPRODUCT({values})");
        var rows = extent?.Rows ?? BindOperandExtent(scope, "rows", "ROWS", values, null);
        var columns = extent?.Columns ?? BindOperandExtent(scope, "columns", "COLUMNS", values, null);
        // Calc visits array errors by column and Excel visits them by row.
        return BindFirstColumnError(scope, values, rows, columns, $"ISERROR({sum})", sum);
    }
}
