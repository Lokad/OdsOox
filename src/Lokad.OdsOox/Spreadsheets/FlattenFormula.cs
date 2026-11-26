namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string ToCol = "COM.MICROSOFT.TOCOL";
    private const string ToRow = "COM.MICROSOFT.TOROW";

    private string? CompileFlatten(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 3 || arguments[0].Start == arguments[0].End) { Invalid(); }
        var column = call.Name == ToCol;
        var name = column ? "TOCOL" : "TOROW";
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference(name + " requires rectangular worksheet operands outside defined expressions and validation rules."); }

        var source = arguments[0];
        var known = StaticOperandExtent(source) ?? ConstantArrayExtent(source);
        var limit = column ? SheetGeometry.MaxRows : SheetGeometry.MaxColumns;
        if (known is { } extent && (long)extent.Rows * extent.Columns > limit)
        { return UnsupportedReference(name + " cannot linearize this data into an intermediate vector within the XLSX grid."); }

        var arrayContext = InAuthoredArrayCalculation();
        if (arrayContext && (ReachesGridEdge(1) || ReachesGridEdge(2)))
        { return UnsupportedReference(name + " flags that reach the grid edge have no qualified used-area mapping."); }
        if (!arrayContext && (IsBareRange(1) && IsConstructedFlag(2) || IsBareRange(2) && IsConstructedFlag(1)))
        { return UnsupportedReference(name + " cannot combine an implicitly intersected range with a flag array."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var prefix = CalendarPrefix(call, "_xlpm.tl.", nested: true);
        var binding = 0;
        var scope = new LetScope(prefix, nested: true, () => prefix + Dimension(binding++));
        var eager = new List<string>(3);
        var data = BindArrayOperand(scope, "data", source);
        var scalar = BindArrayOperandScalarState(scope, "src", source, data, eager);
        var modeValue = ReadLiteralMode();
        var mode = ReadFlag(1, "m.", ignore: true);
        var scan = ReadFlag(2, "s.", ignore: false);
        var earlyFault = eager.Count == 0 ? "0" : scope.Bind("eager", FirstExpressionError(eager));
        // A bare cell is read as a scalar before Calc can filter the data.
        // The same cell written as an explicit area can carry a filterable error.
        var reference = ReferenceSelectionTest(source, includeAreas: true);
        var referenceFault = "0";
        var materialized = ArrayOperandProducesValues(source);
        if (AreaToken(0) is { ScalarCell: true, ExplicitRange: false }) { referenceFault = data; }
        else if (reference != "FALSE()" && AreaToken(0) is null && !materialized)
        {
            referenceFault = scope.Bind("ref", $"IF(AND(IFERROR({reference},FALSE()),IFERROR(ROWS({data})*COLUMNS({data}),1)=1),{data},0)");
        }
        var scalarFault = scalar == "FALSE()" ? "0" : scope.Bind("bad", $"IF({scalar},{InvalidSort},0)");
        var hasBlank = !materialized && scalar != "TRUE()";
        if (hasBlank && modeValue is null or 0 or 2)
        {
            context.Unsupported(name + " can copy physical blanks from its data. The live target returns empty text for those positions.");
        }
        var blank = hasBlank ? scope.Bind("blank", $"ISBLANK({data})") : "FALSE()";
        var values = scope.Bind("values", hasBlank ? $"IF({blank},\"\",{NumericLogicals(data)})" : NumericLogicals(data));
        var singletonPossible = known is null or (1, 1);
        var input = singletonPossible ? scope.Bind("input", PreserveSingletonMatrix(values)) : values;
        var blankInput = hasBlank && modeValue is not (0 or 2)
            ? singletonPossible ? scope.Bind("mask", PreserveSingletonMatrix(blank)) : blank : "FALSE()";
        var expression = scope.Finish(call, mode.Matrix || scan.Matrix ? FlattenByPosition() : FlattenOnce());
        CheckNesting(expression, name);
        return expression;

        string FlattenOnce()
        {
            var fault = BindFault("fault", mode.Value, scan.Value);
            var vector = Linearize("", scan.Value, fault);
            var keep = Mask(vector, mode.Value, modeValue);
            var (selected, count) = Compact("", vector, keep);
            return Guard(fault, $"IF({count}>0,{PreserveSingletonMatrix(selected)},NA())");
        }

        string FlattenByPosition()
        {
            // Scan order changes the ordering but leaves the count for each
            // ignore mode unchanged. Cache the vectors before projecting flags.
            var fixedMode = modeValue is >= 0 and <= 3;
            var noBlanks = blankInput == "FALSE()";
            int[] codes = fixedMode ? [modeValue.GetValueOrDefault()] : noBlanks ? [0, 2] : [0, 1, 2, 3];
            var fixedScan = scan.Value is "FALSE()" or "TRUE()";
            var firstOrder = PrepareVectors("r.", fixedScan ? scan.Value : "FALSE()");
            var secondOrder = fixedScan ? firstOrder : PrepareVectors("c.", "TRUE()");

            var height = Max("h", mode.Rows, scan.Rows);
            var width = Max("w", mode.Columns, scan.Columns);
            var fixedLength = column ? height : width;
            var length = fixedLength;
            if (fixedLength == "1" || fixedLength.StartsWith('_'))
            {
                var first = ReadPosition("b.", height, width);
                var size = SelectMode(first.Mode, code => firstOrder[code].Count);
                length = scope.Bind("size", $"IF({fixedLength}=1,MAX(1,IFERROR({Guard(first.Fault, size)},0)),{fixedLength})");
            }
            var rows = column ? length : height;
            var columns = column ? width : length;
            var output = ReadPosition("o.", rows, columns);
            var ordinal = column ? output.Rows : output.Columns;
            var result = scope.Bind("result", Guard(output.Fault, SelectMode(output.Mode, SelectPosition)));
            // Excel can extend singleton axes across the authored array range.
            // Supply #N/A outside Calc's actual rectangle.
            return $"IF(ISNUMBER({NativeSequence}({rows},{columns})),{result},NA())";

            (string Values, string Count)[] PrepareVectors(string stem, string direction)
            {
                var vector = Linearize(stem, direction, earlyFault);
                var compacted = new (string Values, string Count)[4];
                foreach (var code in codes)
                {
                    var key = Dimension(code);
                    compacted[code] = Compact(stem + key, vector, Mask(vector, key, code));
                }
                return compacted;
            }

            string SelectPosition(int code)
            {
                var key = Dimension(code);
                var row = ProjectVector("pr" + key, firstOrder[code], ordinal);
                if (fixedScan) { return row; }
                var col = ProjectVector("pc" + key, secondOrder[code], ordinal);
                return $"IF({output.Scan},{col},{row})";
            }

            string SelectMode(string setting, Func<int, string> value)
                => fixedMode ? value(codes[0])
                    : noBlanks ? $"IF({setting}<2,{value(0)},{value(2)})"
                    : $"IF({setting}=0,{value(0)},IF({setting}=1,{value(1)},IF({setting}=2,{value(2)},{value(3)})))";
        }

        (string Mode, string Scan, string Fault, string Rows, string Columns) ReadPosition(string stem, string height, string width)
        {
            var rows = scope.Bind(stem + "i", $"{NativeSequence}({height})");
            var columns = scope.Bind(stem + "j", $"{NativeSequence}(1,{width})");
            var setting = Project(stem + "m", mode);
            var direction = Project(stem + "s", scan);
            return (setting, direction, BindFault(stem + "f", setting, direction), rows, columns);

            string Project(string label, FlattenFlag flag)
                => flag.Matrix ? scope.Bind(label, BroadcastMatrixCell(flag.Value, rows, columns, flag.Rows, flag.Columns)) : flag.Value;
        }

        string ProjectVector(string stem, (string Values, string Count) vector, string ordinal)
        {
            var (value, count) = vector;
            var selector = column ? "_xlfn.CHOOSEROWS" : "_xlfn.CHOOSECOLS";
            var index = $"IF({ordinal}<={count},{ordinal},1)";
            return scope.Bind(stem, $"IF((({ordinal}<={count})+({count}=1))*({count}>0),{selector}({value},{index}),NA())");
        }

        (string Values, string Empty, string Count) Linearize(string stem, string axis, string fault)
        {
            var target = "_xlfn." + name;
            var accessible = fault == "0" ? string.Empty : $"IF(ISERROR({fault}),0,";
            var suffix = accessible.Length == 0 ? "" : ")";
            var values = scope.Bind(stem + "vec", $"{accessible}{target}({input},0,{axis}){suffix}");
            var empty = blankInput == "FALSE()" ? "FALSE()" : scope.Bind(stem + "empty",
                $"{accessible}{target}({blankInput},0,{axis}){suffix}");
            var count = scope.Bind(stem + "n", $"{(column ? "ROWS" : "COLUMNS")}({values})");
            return (values, empty, count);
        }

        string Mask((string Values, string Empty, string Count) vector, string setting, int? literal)
        {
            // Even a live flag that keeps every entry needs a mask with the
            // vector's shape so the count reflects all retained entries.
            var keepBlank = vector.Empty == "FALSE()" || literal is 0 or 2 ? "1" : literal is 1 or 3
                ? $"NOT({vector.Empty})" : $"(1-OR({setting}=1,{setting}=3)*{vector.Empty})";
            var keepError = literal is 0 or 1 ? "1" : literal is 2 or 3
                ? $"NOT(ISERROR({vector.Values}))" : $"(1-OR({setting}=2,{setting}=3)*ISERROR({vector.Values}))";
            if (keepBlank == "1") { return keepError == "1" ? "1" : "--" + keepError; }
            return keepError == "1" ? "--" + keepBlank : $"{keepBlank}*{keepError}";
        }

        (string Values, string Count) Compact(string stem, (string Values, string Empty, string Count) vector, string mask)
        {
            if (mask == "1") { return (vector.Values, vector.Count); }
            var kept = scope.Bind(stem + "keep", mask);
            var count = scope.Bind(stem + "k", $"SUM({kept})");
            // Calc rejects a scalar FILTER mask. A singleton needs no
            // filtering when it survives, and neither does a full vector.
            var result = scope.Bind(stem + "out",
                $"IF({count}={vector.Count},{vector.Values},IF({count}>0,{NativeFilter}({vector.Values},{kept}),NA()))");
            return (result, count);
        }

        string BindFault(string stem, string setting, string direction)
        {
            var guards = new List<string>(5);
            if (earlyFault != "0") { guards.Add(earlyFault); }
            if (direction is not ("TRUE()" or "FALSE()")) { guards.Add(direction); }
            if (modeValue is null or < 0 or > 3) { guards.Add(setting); }
            if (referenceFault != "0") { guards.Add(referenceFault); }
            if (scalarFault != "0") { guards.Add(scalarFault); }
            return guards.Count == 0 ? "0" : scope.Bind(stem, FirstExpressionError(guards));
        }

        FlattenFlag ReadFlag(int index, string stem, bool ignore)
        {
            var defaults = ignore ? "0" : "FALSE()";
            if (index >= arguments.Count || arguments[index].Start == arguments[index].End) { return new(defaults, "1", "1", false); }
            var argument = arguments[index];
            if (ignore && modeValue is { } integer)
            { return new(integer is >= 0 and <= 3 ? Dimension(integer) : InvalidSort, "1", "1", false); }
            if (!ignore && TrySortLiteral(argument, out var direction))
            { return new(direction != 0 ? "TRUE()" : "FALSE()", "1", "1", false); }

            if (!arrayContext && IsBareRange(index) && AreaToken(index) is { } token)
            {
                var intersection = BindWorksheetCellIntersection(scope, stem, token);
                return new(Coerce(stem, intersection.Value, false, ignore), "1", "1", false);
            }
            var literal = ConstantArrayExtent(argument);
            var extent = StaticOperandExtent(argument) ?? literal;
            var matrix = literal is not null || !IsScalarOrSingletonArray(argument);
            var raw = BindArrayOperand(scope, stem + "raw", argument);
            BindArrayOperandScalarState(scope, stem, argument, raw, eager);
            var rows = matrix ? BindOperandExtent(scope, stem + "h", "ROWS", raw, extent?.Rows) : "1";
            var columns = matrix ? BindOperandExtent(scope, stem + "w", "COLUMNS", raw, extent?.Columns) : "1";
            var value = Coerce(stem, raw, matrix, ignore);
            return new(matrix ? scope.Bind(stem + "arr", PreserveSingletonMatrix(value)) : value, rows, columns, matrix);
        }

        string Coerce(string stem, string raw, bool matrix, bool ignore)
        {
            var converted = BindCalcScalarCoercion(scope, stem, raw);
            var number = scope.Bind(stem + "num", $"IF(ISBLANK({raw}),0,{converted})");
            if (!ignore) { return scope.Bind(stem + "flag", $"SIGN({number})<>0"); }
            var magnitude = BindApproximateNonnegativeFloor(scope, stem, number, "2147483649", matrix);
            var integer = scope.Bind(stem + "int", $"SIGN({number})*{magnitude}");
            return scope.Bind(stem + "flag", $"IF(({integer}<-2147483648)+({integer}>2147483647),{InvalidExpansion},"
                + $"IF(({integer}<0)+({integer}>3),{InvalidSort},{integer}))");
        }

        int? ReadLiteralMode()
            => arguments.Count < 2 || arguments[1].Start == arguments[1].End ? 0
                : TrySortLiteral(arguments[1], out var number) && number == Math.Truncate(number) && number is >= int.MinValue and <= int.MaxValue
                    ? (int)number : null;

        string Max(string label, string left, string right)
            => left == right || right == "1" ? left : left == "1" ? right : scope.Bind(label, $"MAX({left},{right})");

        static string Guard(string fault, string valid) => fault == "0" ? valid : $"IF(ISERROR({fault}),{fault},{valid})";

        Token? AreaToken(int index)
        {
            if (index >= arguments.Count) { return null; }
            var (start, end) = Unwrap(arguments[index]);
            return end == start + 1 && tokens[start].Area is not null ? tokens[start] : null;
        }

        bool IsBareRange(int index) => AreaToken(index) is { ScalarCell: false };

        bool IsConstructedFlag(int index)
            => index < arguments.Count && arguments[index] is { } argument && argument.Start != argument.End
                && !IsBareRange(index) && (ConstantArrayExtent(argument) is not null || !IsScalarOrSingletonArray(argument));

        bool ReachesGridEdge(int index)
            => AreaToken(index) is { ScalarCell: false, Area: { } area }
                && (area.First.Shape != 0 || Math.Max(area.First.Row, area.Last.Row) == SheetGeometry.MaxRows
                    || Math.Max(area.First.Column, area.Last.Column) == SheetGeometry.MaxColumns);
    }

    private readonly record struct FlattenFlag(string Value, string Rows, string Columns, bool Matrix);
}
