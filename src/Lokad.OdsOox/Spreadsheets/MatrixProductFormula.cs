namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string MatrixProductErrorBlockSize = "512";

    private string? CompileMatrixProduct(MappedCall call)
    {
        RequireArguments(call, 2);
        var leftArgument = call.Arguments[0];
        var rightArgument = call.Arguments[1];
        if (HasThreeDimensionalMatrixOperand(leftArgument) || HasThreeDimensionalMatrixOperand(rightArgument))
        { return UnsupportedReference("MMULT has no qualified mapping for three-dimensional worksheet ranges."); }

        var leftExpression = Argument(leftArgument);
        var rightExpression = Argument(rightArgument);
        if (namedDefinition || validationScalar)
        {
            if (!ScalarOperand(leftArgument) || !ScalarOperand(rightArgument))
            { return UnsupportedReference("A matrix operand in MMULT has no qualified mapping in a defined expression or validation rule."); }
            var scalar = $"IF(OR(ISBLANK({leftExpression}),ISTEXT({leftExpression}),ISBLANK({rightExpression}),ISTEXT({rightExpression})),#VALUE!,"
                + $"IF(ISERROR({rightExpression}),{rightExpression},N({leftExpression})*N({rightExpression})))";
            if (!IsCellOperand(rightArgument)) { scalar = $"IF(ISERROR({rightExpression}),{rightExpression},{scalar})"; }
            if (!IsCellOperand(leftArgument)) { scalar = $"IF(ISERROR({leftExpression}),{leftExpression},{scalar})"; }
            CheckNesting(scalar, call.Name);
            return scalar;
        }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope("", nested: true, NextVariableBalanceBinding);
        var left = scope.Bind("a", leftExpression, GeneratedLetOperand(leftArgument) ?? GeneratedLetArithmetic(leftArgument));
        var right = scope.Bind("b", rightExpression, GeneratedLetOperand(rightArgument) ?? GeneratedLetArithmetic(rightArgument));
        var leftExtent = StaticOperandExtent(leftArgument);
        var rightExtent = StaticOperandExtent(rightArgument);
        var leftColumns = BindOperandExtent(scope, "ac", "COLUMNS", left, leftExtent?.Columns);
        var rightRows = BindOperandExtent(scope, "br", "ROWS", right, rightExtent?.Rows);
        var invalid = scope.Bind("bad", $"(({leftColumns}<>{rightRows})+{CountBlankOrTextMatrixCells(left)}+{CountBlankOrTextMatrixCells(right)})>0");
        var leftError = BindScalarError("aerr", left, leftArgument);
        var rightError = BindScalarError("berr", right, rightArgument);
        var eagerError = leftError is not null && rightError is not null
            ? scope.Bind("eager", $"IF(ISERROR({leftError}),{leftError},{rightError})") : leftError ?? rightError;
        var skipMasks = eagerError is null ? invalid : scope.Bind("skip", $"OR({invalid},ISERROR({eagerError}))");
        var leftMask = scope.Bind("ae", $"IF({skipMasks},FALSE(),ISERROR({left}))");
        var rightMask = scope.Bind("be", $"IF({skipMasks},FALSE(),ISERROR({right}))");
        var hasErrors = scope.Bind("err", $"(SUMPRODUCT(1*{leftMask})+SUMPRODUCT(1*{rightMask}))>0");
        var withErrors = SelectMatrixProductErrors(scope, left, right, leftMask, rightMask, leftColumns, hasErrors);
        var value = $"IF({invalid},#VALUE!,IF({hasErrors},{withErrors},MMULT(1*{left},1*{right})))";
        if (eagerError is not null)
        {
            // Expression-level errors have priority over matrix cell errors.
            // For compatible shapes, return a matrix even if every cell is an error.
            var errorArray = $"IF(_xlfn.SEQUENCE(IFERROR(ROWS({left}),1),IFERROR(COLUMNS({right}),1))>0,{eagerError},0)";
            value = $"IF(ISERROR({eagerError}),IF({invalid},{eagerError},{errorArray}),{value})";
        }
        var formula = scope.Finish(call, value);
        CheckNesting(formula, call.Name);
        return formula;

        bool ScalarOperand((int Start, int End) argument) => IsCellOperand(argument) || IsScalarTest(argument);

        string? BindScalarError(string name, string operand, (int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            if (end == start + 1 && (tokens[start].Area is not null || tokens[start].ConstantArray)) { return null; }
            return scope.Bind(name, $"IF(ISREF({operand}),0,IF(TYPE({operand})=16,{operand},0))");
        }
    }

    private static string SelectMatrixProductErrors(LetScope scope, string left, string right, string leftMask, string rightMask,
        string shared, string hasErrors)
    {
        // Each block encodes occupied positions in base four. The highest digit
        // gives the last error, and the sum of all lower digits stays below a
        // third of its value. Blocks keep the largest power within binary64.
        const string blockSize = MatrixProductErrorBlockSize;
        var width = scope.Bind("width", $"IF({hasErrors},{shared},1)");
        var axis = scope.Bind("axis", $"_xlfn.SEQUENCE({width},1,0)");
        var blocks = scope.Bind("blocks", $"_xlfn.SEQUENCE(1,ROUNDUP({width}/{blockSize},0),0)");
        var weights = scope.Bind("weights", $"IF(INT({axis}/{blockSize})={blocks},4^MOD({axis},{blockSize}),0)");
        var blockWeights = scope.Bind("blockweights", $"4^{blocks}");
        var rows = scope.Bind("rows", $"_xlfn.SEQUENCE(IF({hasErrors},IFERROR(ROWS({left}),1),1))");
        var columns = scope.Bind("cols", $"_xlfn.SEQUENCE(1,IF({hasErrors},IFERROR(COLUMNS({right}),1),1))");
        var leftCodes = scope.Bind("acodes", $"IF({hasErrors},MMULT(1*{leftMask},{weights}),0)");
        var rightCodes = scope.Bind("bcodes", $"IF({hasErrors},MMULT(TRANSPOSE({weights}),1*{rightMask}),0)");
        var leftBlock = BlockPosition("a", $"MMULT(1*({leftCodes}>0),TRANSPOSE({blockWeights}))");
        var rightBlock = BlockPosition("b", $"MMULT({blockWeights},1*({rightCodes}>0))");
        var leftPosition = ErrorPosition("a", leftBlock, $"INDEX({leftCodes},{rows},IF({leftBlock}>0,{leftBlock},1))");
        var rightPosition = ErrorPosition("b", rightBlock, $"INDEX({rightCodes},IF({rightBlock}>0,{rightBlock},1),{columns})");
        var leftError = $"INDEX({left},{rows},IF({leftPosition}>0,{leftPosition},1))";
        var rightError = $"INDEX({right},IF({rightPosition}>0,{rightPosition},1),{columns})";
        var numbers = $"MMULT(IFERROR(1*{left},0),IFERROR(1*{right},0))";
        // Distinct rows and columns can keep different source errors. The right
        // operand supplies the error when both occur at the last shared index.
        return $"IF({leftPosition}+{rightPosition}>0,IF({leftPosition}>{rightPosition},{leftError},{rightError}),{numbers})";

        string BlockPosition(string stem, string product)
            => scope.Bind(stem + "block", LastDigit(scope.Bind(stem + "total", $"IF({hasErrors},{product},0)")));

        string ErrorPosition(string stem, string block, string selection)
            => scope.Bind(stem + "pos", $"IF({block}>0,({block}-1)*{blockSize}+{LastDigit(scope.Bind(stem + "code", selection))},0)");

        // Allow for LOG's rounding at exact powers of four. The sum of the
        // lower digits leaves a gap far larger than this correction.
        static string LastDigit(string code) => $"IF({code}>0,1+INT(LOG(IF({code}>0,{code},1),4)+1E-8),0)";
    }
}
