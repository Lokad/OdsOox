namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string Unique = "COM.MICROSOFT.UNIQUE";

    private string? CompileUnique(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 1 or > 3 || arguments[0].Start == arguments[0].End) { Invalid(); }
        if (namedDefinition || validationRange || arguments.Any(HasThreeDimensionalMatrixOperand))
        { return UnsupportedReference("UNIQUE requires a rectangular operand outside defined expressions and validation rules."); }
        var direction = Optional(1);
        var exactlyOnce = Optional(2);
        if (direction is { } byColumn && !IsCalcScalarArgument(byColumn) || exactlyOnce is { } once && !IsCalcScalarArgument(once))
        { return UnsupportedReference("UNIQUE requires scalar direction and exactly-once flags."); }

        var source = arguments[0];
        var materialized = ProducesValues(source);
        var simpleKeys = IsQualifiedSortKey(source) || HasSimpleUniqueLiteral(source);
        if (!simpleKeys && !IsScalarTest(source))
        { context.Unsupported("UNIQUE can receive locale-sensitive text, numeric text or errors. The live target uses the editor's text conversion and case mapping and compares matrix fields separately."); }
        if (!materialized)
        { context.Unsupported("UNIQUE can return physical blanks from this operand. The live target returns empty text for those positions."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.u.", nested: true), nested: true);
        var faults = new List<string>(5);
        var data = BindArrayOperand(scope, "data", source);
        var scalar = BindArrayOperandScalarState(scope, "source", source, data, faults);
        var axis = BindFlag("axis", direction);
        var exact = BindFlag("once", exactlyOnce);
        // After eager scalar expressions, Calc reads references from right to left.
        faults.AddRange([exact, axis]);
        var fault = scope.Bind("fault", FirstExpressionError(faults));
        var columns = axis is "FALSE()" or "TRUE()" ? axis : scope.Bind("bycol", $"IFERROR({axis},FALSE())");
        var rows = BindOperandExtent(scope, "rows", "ROWS", data, null);
        var cols = BindOperandExtent(scope, "cols", "COLUMNS", data, null);
        var count = scope.Bind("count", OnAxis(rows, cols));
        var width = scope.Bind("width", OnAxis(cols, rows));
        var values = scope.Bind("values", materialized ? NumericLogicals(data) : $"IF(ISBLANK({data}),\"\",{NumericLogicals(data)})");
        var numberText = BindCalcNumberText(scope, values, pointwise: true);
        var keyText = $"LOWER(IF(ISNUMBER({values}),{numberText},{values}&\"\"))";
        // Calc includes the displayed error in its grouping key. Retain the
        // original error in the data returned for the first matching position.
        var keys = scope.Bind("keys", simpleKeys ? keyText
            : $"IF(ISERROR({data}),IFERROR(CHOOSE(ERROR.TYPE({data}),\"#NULL!\",\"#DIV/0!\",\"#VALUE!\",\"#REF!\",\"#NAME?\",\"#NUM!\",\"#N/A\"),\"#N/A\"),{keyText})");
        var ordinal = scope.Bind("ordinal", OnAxis($"{NativeSequence}({count})", $"{NativeSequence}(1,{count})"));
        var augmented = scope.Bind("aug", OnAxis($"_xlfn.HSTACK({keys},{ordinal})", $"_xlfn.VSTACK({keys},{ordinal})"));
        var fields = scope.Bind("fields", $"{NativeSequence}({width}+1)");
        // Group identical keys together. The ordinal breaks ties and lets the
        // selected first occurrence return to its authored row or column.
        var ordered = scope.Bind("sorted", $"IF({count}>1,{NativeSort}({augmented},{fields},1,{columns}),{augmented})");
        var sortedKeys = scope.Bind("sortedkeys", OnAxis($"_xlfn.TAKE({ordered},{count},{width})", $"_xlfn.TAKE({ordered},{width},{count})"));
        var positions = scope.Bind("positions", OnAxis($"_xlfn.CHOOSECOLS({ordered},{width}+1)", $"_xlfn.CHOOSEROWS({ordered},{width}+1)"));
        var prefix = OnAxis($"_xlfn.TAKE({sortedKeys},{count}-1)", $"_xlfn.TAKE({sortedKeys},,{count}-1)");
        var suffix = OnAxis($"_xlfn.DROP({sortedKeys},1)", $"_xlfn.DROP({sortedKeys},,1)");
        var comparison = $"--EXACT({prefix},{suffix})";
        var equalFields = OnAxis($"MMULT({comparison},{NativeSequence}({width},1,1,0))",
            $"MMULT({NativeSequence}(1,{width},1,0),{comparison})");
        var neighbors = scope.Bind("neighbors", $"IF({count}>1,{equalFields}={width},FALSE())");
        var preceded = scope.Bind("preceded", OnAxis($"_xlfn.VSTACK(FALSE(),{neighbors})", $"_xlfn.HSTACK(FALSE(),{neighbors})"));
        var following = OnAxis($"_xlfn.VSTACK({neighbors},FALSE())", $"_xlfn.HSTACK({neighbors},FALSE())");
        var isolated = exact == "FALSE()" ? "1" : $"IF({exact},1-({following}),1)";
        var keep = scope.Bind("keep", $"IF({count}>1,(1-{preceded})*{isolated},1)");
        var mask = scope.Bind("mask", $"IF({count}>1,{NativeSortBy}({keep},{positions},1),1)");
        // A fallback error passed to FILTER is evaluated eagerly in Calc.
        var selected = scope.Bind("selected", $"IF({count}=1,{values},IF(SUMPRODUCT({mask})>0,{NativeFilter}({values},{mask}),NA()))");
        var result = $"IF(ISERROR({fault}),{fault},IF({scalar},{InvalidSort},{PreserveSingletonMatrix(selected)}))";
        var expression = scope.Finish(call, result);
        CheckNesting(expression, "UNIQUE");
        return expression;

        (int Start, int End)? Optional(int index)
            => index < arguments.Count && arguments[index].Start != arguments[index].End ? arguments[index] : null;

        string BindFlag(string name, (int Start, int End)? argument)
        {
            if (argument is not { } value) { return "FALSE()"; }
            if (TrySortLiteral(value, out var literal)) { return literal == 0 ? "FALSE()" : "TRUE()"; }
            var raw = BindCalcScalarOperand(scope, name, value);
            BindArrayOperandScalarState(scope, name, value, raw, faults);
            return scope.Bind(name + "flag", $"{BindCalcScalarCoercion(scope, name, raw)}<>0");
        }

        string OnAxis(string byRow, string byColumn) => columns switch
        {
            "FALSE()" => byRow,
            "TRUE()" => byColumn,
            _ => $"IF({columns},{byColumn},{byRow})"
        };
    }

    private string CompileUniqueNumericPredicate(MappedCall call)
    {
        RequireArguments(call, 1);
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.un.", nested: true), nested: true);
        var operand = BindArrayOperand(scope, "value", call.Arguments[0]);
        // Calc's numeric predicate includes logical cells. This result feeds
        // UNIQUE, which carries logical values in its result as numbers.
        call.SortReturnsNumeric = true;
        return scope.Finish(call, $"(ISNUMBER({operand})+ISLOGICAL({operand})>0)");
    }

    private bool HasSimpleUniqueLiteral((int Start, int End) argument)
    {
        if (SortConstant(argument) is not { } literal)
        {
            var (first, last) = Unwrap(argument);
            // Exact numeric literals can expand to arithmetic that builds the
            // original constant array. Its elements still have numeric keys.
            return last == first + 1 && tokens[first] is { ConstantArray: true } token
                && token.Text.AsSpan().IndexOfAny('"', '#') < 0;
        }
        foreach (var entry in ReadSortConstant(literal))
        {
            var value = literal.AsSpan(entry.Start, entry.Length);
            if (value[0] == '#') { return false; }
            if (value[0] != '"') { continue; }
            foreach (var character in value[1..^1])
            {
                // Common labels and integer text have a portable ordering.
                // Locale-specific spellings and Unicode collation require permission.
                if (!char.IsAsciiLetterOrDigit(character) && character != ' ') { return false; }
            }
        }
        return true;
    }
}
