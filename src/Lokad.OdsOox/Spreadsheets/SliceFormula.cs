namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string Take = "COM.MICROSOFT.TAKE";
    private const string Drop = "COM.MICROSOFT.DROP";

    private string? CompileSlice(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 3 || arguments[0].Start == arguments[0].End) { Invalid(); }
        var take = call.Name == Take;
        var name = take ? "TAKE" : "DROP";
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference(name + " requires rectangular worksheet operands outside defined expressions and validation rules."); }

        var rowArgument = CountArgument(1);
        var columnArgument = CountArgument(2);
        if (rowArgument is { } row && !IsSliceCount(row) || columnArgument is { } column && !IsSliceCount(column))
        { return UnsupportedReference(name + " requires scalar row and column counts."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.cut.", nested: true), nested: true);
        var faults = new List<string>(6);
        var source = arguments[0];
        var data = BindArrayOperand(scope, "data", source);
        var scalar = BindArrayOperandScalarState(scope, "source", source, data, faults);
        const string invalidCount = NativeSequence + "(-1,1)";

        // Calc rejects an omitted pair before it reads the input reference.
        // Scalar expressions have already been evaluated at this point.
        if (rowArgument is null && columnArgument is null) { return Finish(invalidCount); }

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
        var operation = take ? $"_xlfn.TAKE({input},{Clamp(rows, height)},{Clamp(columns, width)})"
            : $"_xlfn.DROP({input},{rows},{columns})";
        var selected = scope.Bind("selected", $"IF({empty},0,{operation})");
        // Only a successful slice produces a matrix. Keep an invalid slice's
        // scalar error visible to TYPE and to enclosing array functions.
        var sliced = $"IF({empty},{(take ? "NA()" : invalidCount)},{PreserveSingletonMatrix(selected)})";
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
            var number = scope.Bind(stem + "num", BindCalcScalarCoercion(scope, stem, raw));
            var magnitude = BindApproximateNonnegativeFloor(scope, stem, number, "2147483649");
            var integer = scope.Bind(stem + "int", $"SIGN({number})*{magnitude}");
            return scope.Bind(stem + "count", $"IF(OR({integer}<-2147483648,{integer}>2147483647),{invalidCount},{integer})");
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

        static string Clamp(string count, string extent) => count == extent ? count : $"SIGN({count})*MIN(ABS({count}),{extent})";
    }

    private bool IsSliceCount((int Start, int End) argument)
    {
        if (IsCalcScalarArgument(argument)) { return true; }
        var (first, last) = Unwrap(argument);
        if (last != first + 1) { return false; }
        if (tokens[first].ComputedExtent is (1, 1)) { return true; }
        return SortConstant(argument) is { } literal && ReadSortConstant(literal).Last() is { Row: 1, Column: 1 };
    }
}
