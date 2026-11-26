using System.Buffers;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DeterminantBindingPrefix = "_xlpm.det.";
    private const string InverseBindingPrefix = "_xlpm.inv.";
    private static readonly SearchValues<string> MatrixOperandFunctionNames = SearchValues.Create(
        ["MDETERM", "MINVERSE", "MMULT", "TRANSPOSE", "FREQUENCY(", Filter + "(", Sequence + "(", Sort + "(", SortBy + "(", Unique + "(",
            Take + "(", Drop + "(", Expand + "(", ChooseRows + "(", ChooseColumns + "(", HStack + "(", VStack + "(",
            ToCol + "(", ToRow + "(", WrapCols + "(", WrapRows + "(", TextBefore + "(", TextAfter + "(", TextSplit + "("],
        StringComparison.OrdinalIgnoreCase);
    private bool composeMatrix;
    private string? arrayRequiringMatrixFunction;

    private static bool HasMatrixOperands(string? name)
        => name is "MDETERM" or "MINVERSE" or "MMULT" or "TRANSPOSE" or "FREQUENCY" or Filter or Sort or SortBy or Unique
            or Take or Drop or Expand or ChooseRows or ChooseColumns or HStack or VStack or ToCol or ToRow or WrapCols or WrapRows
            or TextBefore or TextAfter or TextSplit;

    private string? CompileSquareMatrix(MappedCall call)
    {
        RequireArguments(call, 1);
        var argument = call.Arguments[0];
        if (HasThreeDimensionalMatrixOperand(argument))
        { return UnsupportedReference(call.Name + " has no qualified mapping for three-dimensional worksheet ranges."); }

        var (start, end) = Unwrap(argument);
        var singleToken = end == start + 1;
        var token = tokens[start];
        var scalar = singleToken && token.ScalarCell || IsScalarTest(argument);
        var operand = Argument(argument);
        var inverse = call.Name == "MINVERSE";
        if (namedDefinition || validationScalar)
        {
            if (!scalar)
            { return UnsupportedReference("A matrix operand in " + call.Name + " has no qualified mapping in a defined expression or validation rule."); }
            // Both editors evaluate this single-cell case without a LET in the defined name.
            var number = $"N({operand})";
            var value = inverse ? $"IF({number}=0,#VALUE!,1/{number})" : number;
            var scalarExpression = $"IF(ISBLANK({operand})+ISTEXT({operand}),#VALUE!,{value})";
            CheckNesting(scalarExpression, call.Name);
            return scalarExpression;
        }

        // A range or literal retains its shape in the binding. Excel needs array
        // evaluation to retain the full result of a computed matrix in that binding.
        var direct = singleToken && (token.Area is not null || token.ConstantArray && token.Text.StartsWith('{')
            || token.MayReturnReference && IsReferenceAtom(token));
        if (!scalar && !direct)
        {
            arrayRequiringMatrixFunction ??= call.Name;
            requiresSingleCellArray = true;
        }
        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, inverse ? InverseBindingPrefix : DeterminantBindingPrefix, nested), nested);
        var matrix = scope.Bind("matrix", operand, GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
        var result = $"IF({CountBlankOrTextMatrixCells(matrix)}>0,#VALUE!,{call.Name}(1*{matrix}))";
        if (inverse)
        {
            var value = scope.Bind("value", result);
            // Excel uses #NUM! for a singular inverse. Probe the determinant only on
            // that error so ordinary inverses retain one factorization and other errors survive.
            result = $"IF(IFERROR(ERROR.TYPE({value})=6,FALSE()),IF(IFERROR(MDETERM(1*{matrix})=0,FALSE()),#VALUE!,{value}),{value})";
        }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private bool HasThreeDimensionalMatrixOperand((int Start, int End) argument)
    {
        for (var index = argument.Start; index < argument.End; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (tokens[index].Area is { } area && !SameWorksheet(area)) { return true; }
        }
        return false;
    }

    private static string CountBlankOrTextMatrixCells(string matrix) => $"SUMPRODUCT(ISBLANK({matrix})+ISTEXT({matrix}))";
}
