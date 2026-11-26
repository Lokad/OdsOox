namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string Sequence = "COM.MICROSOFT.SEQUENCE";
    private const string NativeSequence = "_xlfn.SEQUENCE";

    private string? CompileSequence(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 4 || arguments.Count == 1 && arguments[0].Start == arguments[0].End) { Invalid(); }
        if (namedDefinition || validationRange)
        { return UnsupportedReference("SEQUENCE has no qualified mapping in defined expressions or validation rules."); }
        if (arguments.Any(argument => !IsSequenceScalar(argument) || HasThreeDimensionalMatrixOperand(argument)))
        { return UnsupportedReference("SEQUENCE requires arguments with a qualified scalar shape."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.sq.", nested: true), nested: true);
        const string invalidDimension = NativeSequence + "(-1,1)";
        var errors = new List<string>(8);
        var height = BindNumber(0, "height");
        var width = BindNumber(1, "width");
        var start = BindNumber(2, "start");
        var step = BindNumber(3, "step");
        var rows = BindDimension("rows", height);
        var columns = BindDimension("columns", width);

        // Calc evaluates scalar expressions before reading reference cells and
        // coercing the arguments from right to left. It checks columns before
        // reading the row argument.
        errors.AddRange([step, start, columns, rows]);
        var fault = scope.Bind("fault", FirstExpressionError(errors));
        var valid = scope.Bind("valid", $"IFERROR(AND(NOT(ISERROR({fault})),{rows}<={Dimension(SheetGeometry.MaxRows)},{columns}<={Dimension(SheetGeometry.MaxColumns)}),FALSE())");
        var r = scope.Bind("r", $"IF({valid},{rows},1)");
        var c = scope.Bind("c", $"IF({valid},{columns},1)");
        var first = scope.Bind("first", $"IF({valid},{start},0)");
        var delta = scope.Bind("delta", $"IF({valid},{step},0)");
        var raw = scope.Bind("raw", $"{NativeSequence}({r},{c},{first},{delta})");

        // The native sequence adds one step per entry in row order. Excel can
        // round the first near-zero sum to zero and continue from that zero.
        // Recover the sum from its predecessor and restart the suffix.
        var count = scope.Bind("count", $"{r}*{c}");
        var crosses = scope.Bind("crosses", $"AND({count}>1,SIGN({first})*SIGN({delta})<0)");
        var ordinal = scope.Bind("ordinal", $"IF({crosses},{NativeSequence}({r},{c}),1)");
        var zero = scope.Bind("zero", $"IF({crosses},MIN(IF(IFERROR(SIGN({raw})=0,FALSE()),{ordinal},{count}+1)),{count}+1)");
        var previous = scope.Bind("previous", $"MIN({count}-1,MAX(0,{zero}-2))");
        var recovered = scope.Bind("recovered", $"IF({zero}<={count},STANDARDIZE({At(raw, previous)},-{delta},1),0)");
        var repair = scope.Bind("repair", $"SIGN({recovered})<>0");
        var tail = scope.Bind("tail", $"IF({repair},{NativeSequence}(INT(({count}-{zero})/{c})+1,{c},{recovered},{delta}),0)");
        var offset = scope.Bind("offset", $"IF({ordinal}<{zero},0,{ordinal}-{zero})");
        var result = scope.Bind("result", $"IF({repair},IF({ordinal}<{zero},{raw},{At(tail, offset)}),{raw})");
        var expression = scope.Finish(call, $"IF(ISERROR({fault}),{fault},IF({valid},{PreserveSingletonMatrix(result)},{invalidDimension}))");
        CheckNesting(expression, "SEQUENCE");
        return expression;

        string BindNumber(int index, string stem)
        {
            if (index >= arguments.Count || arguments[index].Start == arguments[index].End) { return "1"; }
            var argument = arguments[index];
            var rawValue = BindCalcScalarOperand(scope, stem, argument);
            var reference = ReferenceSelectionTest(argument, includeAreas: true);
            if (reference != "TRUE()")
            {
                var eager = reference == "FALSE()" ? rawValue
                    : scope.Bind(stem + "eager", $"IF(ISERROR({rawValue}),IF(IFERROR({reference},FALSE()),0,{rawValue}),0)");
                errors.Add(eager);
            }
            return scope.Bind(stem + "value", BindCalcScalarCoercion(scope, stem, rawValue));
        }

        string BindDimension(string stem, string value)
        {
            if (value == "1") { return value; }
            const string int32Limit = "2147483648";
            var floor = BindApproximateNonnegativeFloor(scope, stem, value, int32Limit);
            return scope.Bind(stem + "checked", $"IF(OR({value}<0,{floor}<1,{floor}>={int32Limit}),{invalidDimension},{floor})");
        }

        string At(string matrix, string index) => $"INDEX({matrix},INT({index}/{c})+1,MOD({index},{c})+1)";
    }

    private bool IsSequenceScalar((int Start, int End) argument)
    {
        if (IsScalarTest(argument) || IsSingleCellSequenceIndex(argument)) { return true; }
        var (first, last) = Unwrap(argument);
        if (last != first + 1) { return false; }
        var token = tokens[first];
        return token.Numeric && !token.ConstantArray && !token.MayReturnReference && !token.MayReturnArray
            && token.MatrixValue == MatrixValueKind.None && token.ComputedExtent is null or (1, 1);
    }

    private bool IsSingleCellSequenceIndex((int Start, int End) argument)
    {
        if (IsSingleCellIndexOperand(argument)) { return true; }
        var (first, last) = Unwrap(argument);
        // INDEX can omit the column for a one-column worksheet operand.
        return last == first + 5 && tokens[first].Text == "INDEX(" && tokens[first + 2].Text == ","
            && StaticOperandExtent((first + 1, first + 2)) is { Columns: 1 }
            && tokens[first + 3].TryNumericLiteral(out var row) && row > 0 && row == Math.Truncate(row);
    }

    private bool HasSequenceArrayArgument((int Start, int End) argument)
        => !IsSingleCellSequenceIndex(argument) && tokens.FindIndex(argument.Start, argument.End - argument.Start,
            static token => token.ConstantArray || token.MatrixValue != MatrixValueKind.None || token.MayReturnArray
                || token.Area is { } area && !IsSingleCell(area)) >= 0;
}
