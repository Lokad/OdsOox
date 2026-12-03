namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string Take = "COM.MICROSOFT.TAKE";
    private const string Drop = "COM.MICROSOFT.DROP";

    private const string InvalidSliceCount = NativeSequence + "(-1,1)";

    private string? CompileSlice(MappedCall call, bool wholeCell)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 3 || arguments[0].Start == arguments[0].End) { Invalid(); }
        var take = call.Name == Take;
        var name = take ? "TAKE" : "DROP";
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference(name + " requires rectangular worksheet operands outside defined expressions and validation rules."); }

        var rowArgument = CountArgument(1);
        var columnArgument = CountArgument(2);
        if (rowArgument is { } row && !IsScalarOrSingletonArray(row) || columnArgument is { } column && !IsScalarOrSingletonArray(column))
        {
            if (wholeCell && calcProducer && authoredMatrix is { Rows: 4, Columns: 3 }
                && rowArgument is { } vector && columnArgument is { } singleColumn
                && TokenText(singleColumn) == "1"
                && SliceReference(vector, 2, 1) is { } counts
                && IsSliceReferenceValues(arguments[0]))
            {
                context.Unsupported(name + " keeps the two original row-count cells editable. Cells inserted between them are excluded from the target counts.");
                return CompileTwoRowCountSlice(call, name, take, counts);
            }
            return UnsupportedReference(name + " requires scalar row and column counts.");
        }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.cut.", nested: true), nested: true);
        var faults = new List<string>(6);
        var source = arguments[0];
        var data = BindArrayOperand(scope, "data", source);
        var scalar = BindArrayOperandScalarState(scope, "source", source, data, faults);

        // Calc rejects an omitted pair before it reads the input reference.
        // Scalar expressions have already been evaluated at this point.
        if (rowArgument is null && columnArgument is null) { return Finish(InvalidSliceCount); }

        var height = BindOperandExtent(scope, "height", "ROWS", data, null);
        var width = BindOperandExtent(scope, "width", "COLUMNS", data, null);
        var rows = BindCount("row", rowArgument, height);
        var columns = BindCount("col", columnArgument, width);

        // After evaluating scalar expressions, Calc reads columns, rows and
        // then the data reference. Errors in a multi-cell matrix can be cropped.
        if (columnArgument is not null) { faults.Add(columns); }
        if (rowArgument is not null) { faults.Add(rows); }
        var reference = ReferenceSelectionTest(source, includeAreas: true);
        if (IsCellOperand(source)) { faults.Add(data); }
        else if (reference != "FALSE()" && !ProducesValues(source))
        { faults.Add(scope.Bind("datafault", $"IF(AND(IFERROR({reference},FALSE()),{height}=1,{width}=1),{data},0)")); }

        var values = NumericLogicals(data);
        if (!ProducesValues(source))
        {
            context.Unsupported(name + " can return physical blanks from this operand. The live target returns empty text for those positions.");
            values = $"IF(ISBLANK({data}),\"\",{values})";
        }
        var materialized = scope.Bind("values", values);
        var input = scope.Bind("input", PreserveSingletonMatrix(materialized));
        var empty = scope.Bind("empty", take ? $"OR({rows}=0,{columns}=0)"
            : $"OR(ABS({rows})>={height},ABS({columns})>={width})");
        var operation = take ? $"_xlfn.TAKE({input},{ClampSliceCount(rows, height)},{ClampSliceCount(columns, width)})"
            : $"_xlfn.DROP({input},{rows},{columns})";
        var selected = scope.Bind("selected", $"IF({empty},0,{operation})");
        // Only a successful slice produces a matrix. Keep an invalid slice's
        // scalar error visible to TYPE and to enclosing array functions.
        var sliced = $"IF({empty},{(take ? "NA()" : InvalidSliceCount)},{PreserveSingletonMatrix(selected)})";
        return Finish($"IF({scalar},{InvalidSort},{sliced})");

        (int Start, int End)? CountArgument(int index)
            => index < arguments.Count && arguments[index].Start != arguments[index].End ? arguments[index] : null;

        string BindCount(string stem, (int Start, int End)? argument, string extent)
        {
            if (argument is not { } operand) { return take ? extent : "0"; }
            if (TrySignedNumericLiteral(operand, out var literal) && literal == Math.Truncate(literal) && literal is >= int.MinValue and <= int.MaxValue)
            { return Dimension((int)literal); }
            var raw = BindCalcScalarOperand(scope, stem, operand);
            BindArrayOperandScalarState(scope, stem, operand, raw, faults);
            return BindSliceCount(scope, stem, raw);
        }

        string Finish(string result)
        {
            if (faults.Count != 0)
            {
                var fault = scope.Bind("fault", FirstExpressionError(faults));
                result = $"IF(ISERROR({fault}),{fault},{result})";
            }
            var expression = scope.Finish(call, result);
            CheckNesting(expression, name);
            return expression;
        }
    }

    private FormulaArea? SliceReference((int Start, int End) argument, int rows, int columns)
    {
        var (start, end) = argument;
        return end == start + 1 && tokens[start].Area is { } area
            && area.First is { Shape: 0, Sheet: null, FixedAxes: true }
            && area.Last is { Shape: 0, Sheet: null, FixedAxes: true }
            && area.Last.Row - area.First.Row == rows - 1 && area.Last.Column - area.First.Column == columns - 1
            ? area : null;
    }

    private bool IsSliceReferenceValues((int Start, int End) argument)
    {
        var (start, end) = argument;
        return end == start + 3 && SliceReference((start, start + 1), 4, 3) is not null
            && tokens[start + 1].Text == "+" && tokens[start + 2].Text == "0";
    }

    private string CompileTwoRowCountSlice(MappedCall call, string name, bool take, FormulaArea counts)
    {
        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        worksheetFeatures |= WorksheetFormulaFeatures.DynamicArrays;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.slice.", nested: true), nested: true);
        var data = BindArrayOperand(scope, "data", call.Arguments[0]);
        var height = BindOperandExtent(scope, "height", "ROWS", data, null);
        var (first, left) = BindRow("first", counts.First.Address);
        var (second, right) = BindRow("second", counts.Last.Address);
        var secondRow = scope.Bind("secondrow", $"MIN(IFERROR(ROWS({right}),1),2)");

        // Calc indexes the scalar slice at the result row selected by the
        // count range. A singleton row or column broadcasts. Explicit padding
        // keeps the authored 4-by-3 extent in both CSE and dynamic-array editors.
        string projected;
        if (take)
        {
            projected = $"CHOOSE({{1,1,1;2,2,2;3,3,3;3,3,3}},INDEX({left},1,1),INDEX({right},{secondRow},1),NA())";
        }
        else
        {
            var wide = scope.Bind("wide", $"OR({first},{second})");
            projected = $"CHOOSE({{1,2,3;4,5,6;7,7,7;7,7,7}},INDEX({left},1,1),"
                + $"INDEX({left},1,IF({first},2,1)),IF({wide},NA(),INDEX({left},1,1)),"
                + $"INDEX({right},{secondRow},1),INDEX({right},{secondRow},IF({second},2,1)),"
                + $"IF({wide},NA(),INDEX({right},{secondRow},1)),NA())";
        }

        var expression = scope.Finish(call, projected);
        CheckNesting(expression, name);
        return expression;

        (string Valid, string Result) BindRow(string stem, string reference)
        {
            var count = BindSliceCount(scope, stem, scope.Bind(stem + "raw", reference));
            var empty = take ? $"{count}=0" : $"ABS({count})>={height}";
            var valid = take ? "" : scope.Bind(stem + "valid", $"IFERROR(NOT({empty}),FALSE())");
            var operation = take ? $"_xlfn.TAKE({data},{ClampSliceCount(count, height)},1)"
                : $"IF({count}=0,_xlfn.DROP({data},,1),_xlfn.DROP({data},{count},1))";
            var invalid = take ? "NA()" : InvalidSliceCount;
            var result = scope.Bind(stem + "result", $"IF(ISERROR({count}),{count},IF({empty},{invalid},{operation}))");
            return (valid, result);
        }
    }

    private static string BindSliceCount(LetScope scope, string stem, string raw)
    {
        var number = scope.Bind(stem + "num", BindCalcScalarCoercion(scope, stem, raw));
        var magnitude = BindApproximateNonnegativeFloor(scope, stem, number, "2147483649");
        var integer = scope.Bind(stem + "int", $"SIGN({number})*{magnitude}");
        return scope.Bind(stem + "count", $"IF(OR({integer}<-2147483648,{integer}>2147483647),{InvalidSliceCount},{integer})");
    }

    private static string ClampSliceCount(string count, string extent)
        => count == extent ? count : $"SIGN({count})*MIN(ABS({count}),{extent})";
}
