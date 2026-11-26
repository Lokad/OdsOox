namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string Expand = "COM.MICROSOFT.EXPAND";
    private const string NativeExpand = "_xlfn.EXPAND";
    private const string InvalidExpansion = NativeSequence + "(-1,1)";

    private string? CompileExpand(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 4 || arguments[0].Start == arguments[0].End) { Invalid(); }
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference("EXPAND requires rectangular worksheet operands outside defined expressions and validation rules."); }

        var arrayContext = InAuthoredArrayCalculation();
        if (arrayContext && (ReachesGridEdge(1) || ReachesGridEdge(2)))
        { return UnsupportedReference("EXPAND dimensions that reach the grid edge have no qualified used-area mapping."); }
        if (!arrayContext && (IsBareRange(1) || IsBareRange(2) || IsBareRange(3))
            && (IsConstructedDimension(1) || IsConstructedDimension(2)))
        { return UnsupportedReference("EXPAND cannot combine an implicitly intersected range with dimension arrays."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.ex.", nested: true), nested: true);
        var eager = new List<string>(4);
        var source = arguments[0];
        var data = BindArrayOperand(scope, "data", source);
        var scalar = BindArrayOperandScalarState(scope, "data", source, data, eager);
        var known = StaticOperandExtent(source) ?? ConstantArrayExtent(source);
        var height = BindOperandExtent(scope, "height", "ROWS", data, known?.Rows);
        var width = BindOperandExtent(scope, "width", "COLUMNS", data, known?.Columns);
        var rows = ReadControl(1, "r.", height, dimension: true);
        var columns = ReadControl(2, "c.", width, dimension: true);
        var pad = ReadControl(3, "p.", "0", dimension: false);

        // Calc evaluates scalar expressions first, then reads padding, columns,
        // rows and the singleton data reference. Matrix cells can carry errors.
        var refFault = "0";
        var reference = ReferenceSelectionTest(source, includeAreas: true);
        var materialized = ProducesValues(source);
        if (IsCellOperand(source)) { refFault = data; }
        else if (reference != "FALSE()" && !materialized)
        { refFault = scope.Bind("datafault", $"IF(AND(IFERROR({reference},FALSE()),{height}=1,{width}=1),{data},0)"); }
        var eagerFault = eager.Count == 0 ? "0" : scope.Bind("eager", FirstExpressionError(eager));
        var invalidData = scalar == "FALSE()" ? "0" : scope.Bind("invaliddata", $"IF({scalar},{InvalidSort},0)");

        var values = NumericLogicals(data);
        if (!materialized && scalar != "TRUE()")
        {
            context.Unsupported("EXPAND can copy physical blanks from its data. The live target returns empty text for those positions.");
            values = $"IF(ISBLANK({data}),\"\",{values})";
        }
        var input = scope.Bind("values", values);
        var expanded = rows.Matrix || columns.Matrix ? ExpandByPosition() : ExpandOnce();
        var expression = scope.Finish(call, expanded);
        CheckNesting(expression, "EXPAND");
        return expression;

        string ExpandOnce()
        {
            var padValue = pad.Matrix ? scope.Bind("firstpad", $"INDEX({pad.Value},1,1)") : pad.Value;
            var fault = BindFault("fault", rows.Value, columns.Value, padValue);
            var valid = scope.Bind("fits", $"IFERROR({Fit(rows.Value, columns.Value, fault)},FALSE())");
            var dataArray = scope.Bind("input", PreserveSingletonMatrix(input));
            var padding = arguments.Count == 4 ? "," + padValue : "";
            var selected = scope.Bind("selected", $"IF({valid},{NativeExpand}({dataArray},{rows.Value},{columns.Value}{padding}),0)");
            return $"IF(ISERROR({fault}),{fault},IF({valid},{PreserveSingletonMatrix(selected)},{InvalidExpansion}))";
        }

        string ExpandByPosition()
        {
            // Calc begins with the largest dimensions of the count arrays.
            // A singleton axis can grow when a valid expansion needs more cells.
            var axisRows = Maximum("axisrows", rows.Rows, columns.Rows);
            var axisColumns = Maximum("axiscols", rows.Columns, columns.Columns);
            var counts = ProjectControls("base.", axisRows, axisColumns);
            var outputRows = scope.Bind("outrows", $"IF({axisRows}=1,MAX(1,IF({counts.Valid},{counts.Rows},0)),{axisRows})");
            var outputColumns = scope.Bind("outcols", $"IF({axisColumns}=1,MAX(1,IF({counts.Valid},{counts.Columns},0)),{axisColumns})");
            var output = ProjectControls("out.", outputRows, outputColumns);
            var readRow = scope.Bind("readrow", $"IF({output.Rows}=1,1,{output.RowPositions})");
            var readColumn = scope.Bind("readcol", $"IF({output.Columns}=1,1,{output.ColumnPositions})");
            var hasData = scope.Bind("inside", $"({readRow}<={height})*({readColumn}<={width})");
            var padding = arguments.Count == 4 ? output.Padding : "NA()";
            var dataArray = scope.Bind("griddata", PreserveSingletonMatrix(input));
            var projected = ProjectMatrix(dataArray, output.RowPositions, output.ColumnPositions, height, width);
            var cell = scope.Bind("cell", $"IF({hasData},{projected},{padding})");
            var value = scope.Bind("result", $"IF(ISERROR({output.Fault}),{output.Fault},IF({output.Valid},"
                + $"IF(({readRow}<={output.Rows})*({readColumn}<={output.Columns}),{cell},NA()),{InvalidExpansion}))");
            // An authored Excel array can extend a column of errors past its
            // calculated width. Mask the result with its actual rectangle.
            return $"IF(ISNUMBER({NativeSequence}({outputRows},{outputColumns})),{value},NA())";
        }

        (string Rows, string Columns, string Padding, string Fault, string Valid, string RowPositions, string ColumnPositions)
            ProjectControls(string stem, string height, string width)
        {
            var rowPositions = scope.Bind(stem + "ri", $"{NativeSequence}({height})");
            var columnPositions = scope.Bind(stem + "ci", $"{NativeSequence}(1,{width})");
            var row = Project(rows, "rows");
            var column = Project(columns, "cols");
            var padding = Project(pad, "pad");
            var fault = BindFault(stem + "fault", row, column, padding);
            var valid = scope.Bind(stem + "valid", $"IFERROR({Fit(row, column, fault)},FALSE())");
            return (row, column, padding, fault, valid, rowPositions, columnPositions);

            string Project(ExpansionControl operand, string label)
            {
                if (!operand.Matrix) { return operand.Value; }
                var rowPresent = $"({rowPositions}<={operand.Rows})";
                var columnPresent = $"({columnPositions}<={operand.Columns})";
                var selected = ProjectMatrix(operand.Value, rowPositions, columnPositions, operand.Rows, operand.Columns);
                return scope.Bind(stem + label, $"IF((({operand.Rows}=1)+{rowPresent})*(({operand.Columns}=1)+{columnPresent}),{selected},#VALUE!)");
            }
        }

        string Maximum(string name, string left, string right) => left == "1" ? right : right == "1" ? left
            : scope.Bind(name, $"MAX({left},{right})");

        string BindFault(string stem, string r, string c, string p)
            => scope.Bind(stem, FirstExpressionError([eagerFault, p, c, r, refFault, invalidData]));

        string Fit(string r, string c, string fault)
            => $"NOT(ISERROR({fault}))*({r}>={height})*({c}>={width})*"
                + $"({r}<={Dimension(SheetGeometry.MaxRows)})*({c}<={Dimension(SheetGeometry.MaxColumns)})";

        ExpansionControl ReadControl(int index, string stem, string fallback, bool dimension)
        {
            if (index >= arguments.Count || arguments[index].Start == arguments[index].End)
            { return new(fallback, "1", "1", false); }

            var argument = arguments[index];
            if (dimension && TrySignedNumericLiteral(argument, out var literal) && literal == Math.Truncate(literal)
                && literal is >= int.MinValue and <= int.MaxValue)
            { return new(Dimension((int)literal), "1", "1", false); }

            // Outside an array formula Calc intersects a bare control range
            // with the formula cell before reading its value.
            if (!arrayContext && AreaToken(index) is { } token && !IsCellOperand(argument))
            {
                var intersection = BindWorksheetCellIntersection(scope, stem, token);
                var scalarValue = dimension ? ReadDimension(stem, intersection.Value, pointwise: false)
                    : ReadPadding(stem, intersection.Value, intersection.Reference);
                return new(scalarValue, "1", "1", false);
            }

            var constant = ConstantArrayExtent(argument);
            var extent = StaticOperandExtent(argument) ?? constant;
            var matrix = constant is not null || !IsScalarOrSingletonArray(argument);
            var raw = BindArrayOperand(scope, stem + "raw", argument);
            BindArrayOperandScalarState(scope, stem, argument, raw, eager);
            var operandRows = matrix ? BindOperandExtent(scope, stem + "height", "ROWS", raw, extent?.Rows) : "1";
            var operandColumns = matrix ? BindOperandExtent(scope, stem + "width", "COLUMNS", raw, extent?.Columns) : "1";
            var value = dimension ? ReadDimension(stem, raw, matrix) : ReadPadding(stem, raw, raw);
            if (matrix) { value = scope.Bind(stem + "matrix", PreserveSingletonMatrix(value)); }
            return new(value, operandRows, operandColumns, matrix);
        }

        static string ProjectMatrix(string matrix, string rows, string columns, string height, string width)
            => $"_xlfn.CHOOSECOLS(_xlfn.CHOOSEROWS({matrix},IF({rows}<={height},{rows},1)),IF({columns}<={width},{columns},1))";

        Token? AreaToken(int index)
        {
            if (index >= arguments.Count) { return null; }
            var (start, end) = Unwrap(arguments[index]);
            return end == start + 1 && tokens[start].Area is not null ? tokens[start] : null;
        }

        bool IsBareRange(int index) => AreaToken(index)?.Area is { } area && !IsSingleCell(area);

        bool IsConstructedDimension(int index)
            => index < arguments.Count && arguments[index] is { } argument && argument.Start != argument.End
                && !IsBareRange(index) && (ConstantArrayExtent(argument) is not null || !IsScalarOrSingletonArray(argument));

        string ReadPadding(string stem, string value, string reference)
            => scope.Bind(stem + "value", $"IF(ISBLANK({reference}),\"\",{NumericLogicals(value)})");

        bool ReachesGridEdge(int index)
            => AreaToken(index)?.Area is { } area && !IsSingleCell(area)
                && (area.First.Shape != 0 || area.Last.Shape != 0 || Math.Max(area.First.Row, area.Last.Row) == SheetGeometry.MaxRows
                    || Math.Max(area.First.Column, area.Last.Column) == SheetGeometry.MaxColumns);

        string ReadDimension(string stem, string raw, bool pointwise)
        {
            var number = scope.Bind(stem + "num", BindCalcScalarCoercion(scope, stem, raw));
            var magnitude = BindApproximateNonnegativeFloor(scope, stem, number, "2147483649", pointwise);
            var integer = scope.Bind(stem + "int", $"SIGN({number})*{magnitude}");
            return scope.Bind(stem + "count", $"IF(({integer}<-2147483648)+({integer}>2147483647),{InvalidExpansion},{integer})");
        }
    }

    private readonly record struct ExpansionControl(string Value, string Rows, string Columns, bool Matrix);
}
