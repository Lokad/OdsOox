namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DeterminantBindingPrefix = "_xlpm.det.";
    private bool composeDeterminant;
    private bool requiresDeterminantArray;

    private string? CompileDeterminant(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        for (var index = argument.Start; index < argument.End; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (tokens[index].Area is { } area && !SameWorksheet(area))
            { return UnsupportedReference("MDETERM has no qualified mapping for three-dimensional worksheet ranges."); }
        }

        var (start, end) = Unwrap(argument);
        var singleToken = end == start + 1;
        var token = tokens[start];
        var scalar = singleToken && token.ScalarCell || IsScalarTest(argument);
        var operand = Argument(argument);
        if (namedDefinition || validationScalar)
        {
            if (!scalar)
            { return UnsupportedReference("A matrix operand in MDETERM has no qualified mapping in a defined expression or validation rule."); }
            // Both editors evaluate this single-cell case without a LET in the defined name.
            var scalarExpression = $"IF(ISBLANK({operand})+ISTEXT({operand}),#VALUE!,N({operand}))";
            CheckNesting(scalarExpression, call.Name);
            return scalarExpression;
        }

        // A range or literal retains its shape in the binding. Excel needs array
        // evaluation to retain the full result of a computed matrix in that binding.
        var direct = singleToken && (token.Area is not null || token.ConstantArray && token.Text.StartsWith('{')
            || token.MayReturnReference && IsReferenceAtom(token));
        requiresDeterminantArray |= !scalar && !direct;
        requiresSingleCellArray |= requiresDeterminantArray;
        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, DeterminantBindingPrefix, nested), nested);
        var matrix = scope.Bind("matrix", operand, GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        var expression = scope.Finish(call,
            $"IF(SUMPRODUCT(ISBLANK({matrix})+ISTEXT({matrix}))>0,#VALUE!,MDETERM(1*{matrix}))");
        CheckNesting(expression, call.Name);
        return expression;
    }
}
