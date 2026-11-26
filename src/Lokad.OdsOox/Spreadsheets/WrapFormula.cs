namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string WrapCols = "COM.MICROSOFT.WRAPCOLS";
    private const string WrapRows = "COM.MICROSOFT.WRAPROWS";

    private string? CompileWrap(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 3 || arguments[0].Start == arguments[0].End) { Invalid(); }
        var wrapColumns = call.Name == WrapCols;
        var name = wrapColumns ? "WRAPCOLS" : "WRAPROWS";
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference(name + " requires worksheet operands outside defined expressions and validation rules."); }

        var arrayContext = InAuthoredArrayCalculation();
        if (arrayContext && (ArrayControlReachesGridEdge(call, 1) || ArrayControlReachesGridEdge(call, 2)))
        { return UnsupportedReference(name + " flags that reach the grid edge have no qualified used-area mapping."); }
        if (!arrayContext && (ArrayControlHasBareRange(call, 1) && ArrayControlIsConstructed(call, 2)
            || ArrayControlHasBareRange(call, 2) && ArrayControlIsConstructed(call, 1)))
        { return UnsupportedReference(name + " cannot combine an implicitly intersected range with a flag array."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var native = "_xlfn." + name;
        var sizeFault = native + "({1,2},-1)";
        var alongLimit = Dimension(wrapColumns ? SheetGeometry.MaxRows : SheetGeometry.MaxColumns);
        var acrossLimit = Dimension(wrapColumns ? SheetGeometry.MaxColumns : SheetGeometry.MaxRows);
        var prefix = CalendarPrefix(call, "_xlpm.wr.", nested: true);
        var binding = 0;
        var scope = new LetScope(prefix, nested: true, () => prefix + Dimension(binding++));
        var eager = new List<string>(3);
        var source = arguments[0];
        var data = BindArrayOperand(scope, "data", source);
        var scalar = BindArrayOperandScalarState(scope, "data", source, data, eager);
        var constant = ConstantArrayExtent(source);
        var height = BindOperandExtent(scope, "height", "ROWS", data, constant?.Rows);
        var width = BindOperandExtent(scope, "width", "COLUMNS", data, constant?.Columns);
        var length = scope.Bind("length", $"IF({height}>1,{height},{width})");

        var count = ReadCount();
        var hasPadding = arguments.Count == 3;
        var pad = hasPadding && arguments[2].Start != arguments[2].End
            ? BindArrayControl(scope, call, 2, "p.", arrayContext, eager, ReadPadding) : new ArrayControl("0", "1", "1", false);
        var eagerFault = eager.Count == 0 ? "0" : scope.Bind("eager", FirstExpressionError(eager));
        var materialized = ArrayOperandProducesValues(source);
        var referenceFault = BindSingletonReferenceFault(scope, call, "ref", data, materialized);
        var scalarFault = scalar == "FALSE()" ? "0" : scope.Bind("scalar", $"IF({scalar},{InvalidSort},0)");
        var shapeFault = scope.Bind("shape", $"IF(({height}>1)*({width}>1),{InvalidExpansion},0)");
        var values = NumericLogicals(data);
        if (!materialized && scalar != "TRUE()")
        {
            context.Unsupported(name + " can copy physical blanks from its data. The live target returns empty text for those positions.");
            values = $"IF(ISBLANK({data}),\"\",{values})";
        }
        var input = scope.Bind("values", values);
        var vector = scope.Bind("vector", $"IF(ISERROR({shapeFault}),0,_xlfn.TOCOL({PreserveSingletonMatrix(input)},0,TRUE()))");

        var expression = scope.Finish(call, count.Matrix || pad.Matrix ? WrapByPosition() : WrapOnce());
        CheckNesting(expression, name);
        return expression;

        string WrapOnce()
        {
            var fault = BindFault("fault", count.Value, pad.Value);
            var (rows, columns) = Dimensions("shape.", count.Value, fault);
            var along = wrapColumns ? rows : columns;
            var padding = hasPadding ? "," + pad.Value : "";
            var wrapped = scope.Bind("wrapped", $"IF(ISERROR({fault}),0,{native}({vector},{along}{padding}))");
            // Excel can stop at the source length. Calc pads to the authored count.
            var result = scope.Bind("result",
                $"IF({along}>{length},{NativeExpand}({PreserveSingletonMatrix(wrapped)},{rows},{columns}{padding}),{wrapped})");
            return $"IF(ISERROR({fault}),{fault},{PreserveSingletonMatrix(result)})";
        }

        string WrapByPosition()
        {
            var flagRows = Maximum("flagrows", count.Rows, pad.Rows);
            var flagColumns = Maximum("flagcols", count.Columns, pad.Columns);
            var rows = flagRows;
            var columns = flagColumns;
            if (MayBeSingleton(flagRows) || MayBeSingleton(flagColumns))
            {
                var baseline = ReadPosition("base.", flagRows, flagColumns);
                rows = ExpandSingleton("rows", flagRows, baseline.Height, baseline.Fault);
                columns = ExpandSingleton("cols", flagColumns, baseline.Width, baseline.Fault);
            }

            var cell = ReadPosition("out.", rows, columns);
            var row = scope.Bind("row", $"IF({cell.Height}=1,1,{cell.RowPositions})");
            var column = scope.Bind("col", $"IF({cell.Width}=1,1,{cell.ColumnPositions})");
            var ordinal = scope.Bind("ordinal", wrapColumns ? $"({column}-1)*{cell.Height}+{row}" : $"({row}-1)*{cell.Width}+{column}");
            var fromInput = scope.Bind("inside", $"{ordinal}<={length}");
            var value = scope.Bind("value", $"INDEX({vector},IF({fromInput},{ordinal},1),1)");
            var padding = hasPadding ? cell.Padding : "NA()";
            var result = scope.Bind("result", $"IF(ISERROR({cell.Fault}),{cell.Fault},"
                + $"IF(({row}<={cell.Height})*({column}<={cell.Width}),IF({fromInput},{value},{padding}),NA()))");

            // A local result can broadcast its singleton axes within the
            // calculated rectangle. The authored block may extend farther.
            return $"IF(ISNUMBER({NativeSequence}({rows},{columns})),{result},NA())";
        }

        (string Height, string Width, string Padding, string Fault, string RowPositions, string ColumnPositions)
            ReadPosition(string stem, string rows, string columns)
        {
            var ri = scope.Bind(stem + "ri", $"{NativeSequence}({rows})");
            var ci = scope.Bind(stem + "ci", $"{NativeSequence}(1,{columns})");
            var amount = Project(stem + "count", count, ri, ci);
            var padding = Project(stem + "pad", pad, ri, ci);
            var fault = BindFault(stem + "fault", amount, padding);
            var (height, width) = Dimensions(stem, amount, fault);
            return (height, width, padding, fault, ri, ci);
        }

        string Project(string stem, ArrayControl control, string rows, string columns)
            => control.Matrix ? scope.Bind(stem, BroadcastMatrixCell(control.Value, rows, columns, control.Rows, control.Columns)) : control.Value;

        (string Height, string Width) Dimensions(string stem, string amount, string fault)
        {
            var along = scope.Bind(stem + "along", $"IF(ISERROR({fault}),1,{amount})");
            var groups = scope.Bind(stem + "across", $"ROUNDUP({length}/{along},0)");
            return wrapColumns ? (along, groups) : (groups, along);
        }

        string BindFault(string stem, string amount, string padding)
        {
            // Scalar expressions run in authored order. The wrap reads padding
            // and count before loading the source vector and checking its shape.
            var zero = scope.Bind(stem + "zero", $"IF({amount}=0,{InvalidSort},0)");
            var bounds = scope.Bind(stem + "limit",
                $"IF(({amount}<0)+({amount}>{alongLimit})+({length}>{amount}*{acrossLimit}),{sizeFault},0)");
            return scope.Bind(stem, FirstExpressionError([eagerFault, padding, amount, zero, referenceFault, scalarFault, shapeFault, bounds]));
        }

        ArrayControl ReadCount()
        {
            var argument = arguments[1];
            if (argument.Start == argument.End) { return new("0", "1", "1", false); }
            if (TrySortLiteral(argument, out var literal) && literal == Math.Truncate(literal) && literal is >= int.MinValue and <= int.MaxValue)
            { return new(Dimension((int)literal), "1", "1", false); }
            return BindArrayControl(scope, call, 1, "n.", arrayContext, eager, CoerceCount);
        }

        string CoerceCount(string raw, bool pointwise)
        {
            var coerced = BindCalcScalarCoercion(scope, "n.", raw);
            var number = scope.Bind("number", $"IF(ISBLANK({raw}),0,{coerced})");
            var magnitude = BindApproximateNonnegativeFloor(scope, "n.", number, "2147483649", pointwise);
            var integer = scope.Bind("count", $"SIGN({number})*{magnitude}");
            return scope.Bind("int", $"IF(({integer}<-2147483648)+({integer}>2147483647),{InvalidExpansion},{integer})");
        }

        string ReadPadding(string raw, bool _)
            => scope.Bind("padding", $"IF(ISBLANK({raw}),\"\",{NumericLogicals(raw)})");

        string ExpandSingleton(string stem, string initial, string proposed, string fault)
            => MayBeSingleton(initial) ? scope.Bind(stem, $"IF({initial}=1,MAX(1,IF(ISERROR({fault}),0,{proposed})),{initial})") : initial;

        string Maximum(string stem, string left, string right)
            => left == right || right == "1" ? left : left == "1" ? right : scope.Bind(stem, $"MAX({left},{right})");

        static bool MayBeSingleton(string dimension) => dimension == "1" || dimension.StartsWith('_');
    }
}
