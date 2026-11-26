namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileFrequency(MappedCall call)
    {
        RequireArguments(call, 2);
        var data = call.Arguments[0];
        var bins = call.Arguments[1];
        if (call.HasNestedReferenceOperator)
        { return UnsupportedReference("FREQUENCY requires reference lists to occupy a complete argument."); }
        if (HasThreeDimensionalMatrixOperand(data) || HasThreeDimensionalMatrixOperand(bins))
        { return UnsupportedReference("FREQUENCY has no qualified mapping for three-dimensional worksheet ranges."); }
        if (namedDefinition || validationRange)
        { return UnsupportedReference("FREQUENCY has no qualified mapping in defined expressions or validation rules."); }
        if (HasWideBins(bins))
        { return UnsupportedReference("FREQUENCY requires a column of bin boundaries."); }

        arrayRequiringMatrixFunction ??= call.Name;
        requiresSingleCellArray = true;
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.fr.", nested: true), nested: true);
        var limits = BindSequence(bins, "b");
        if (limits is null) { return null; }
        var values = BindSequence(data, "d");
        if (values is null) { return null; }
        var binErrors = scope.Bind("be", $"ISERROR({limits})");
        var hasBinError = scope.Bind("beany", $"SUMPRODUCT(--{binErrors})>0");
        var columns = scope.Bind("cols", $"IFERROR(COLUMNS({limits}),1)");
        var invalid = scope.Bind("bad", $"{columns}<>1");
        var binCount = scope.Bind("bc", $"COUNT({limits})");
        var invalidBins = scope.Bind("badbins", $"OR({invalid},{hasBinError})");
        var count = scope.Bind("dn", $"COUNT({values})");
        var dataError = scope.Bind("de", $"SUMPRODUCT(--ISERROR({values}))>0");
        var emptyData = scope.Bind("deempty", $"AND({count}=0,NOT({dataError}))");
        var firstBinError = $"IF(IFERROR(ROWS({limits}),1)=1,{limits},INDEX({limits},MATCH(TRUE,{binErrors},0),1))";
        var dataRows = BindOperandExtent(scope, "dr", "ROWS", values, null);
        var dataColumns = BindOperandExtent(scope, "dc", "COLUMNS", values, null);
        var firstDataError = BindFirstColumnError(scope, values, dataRows, dataColumns,
            $"AND(NOT({invalid}),NOT({hasBinError}),{dataError})", "#VALUE!", "data");
        var dataInput = $"IF({invalid},#VALUE!,IF({hasBinError},{firstBinError},IF({dataError},{firstDataError},IF({emptyData},0,{values}))))";

        // Sort numeric boundaries with a secondary key for their authored order.
        // Count each distinct boundary once, then restore its first position.
        var numericBins = scope.Bind("bn", $"IF(OR({invalidBins},{binCount}=0),0,IF({binCount}=1,SUM({limits}),_xlfn._xlws.FILTER({limits},ISNUMBER({limits}),0)))");
        var severalBins = scope.Bind("many", $"AND(NOT({invalidBins}),NOT({dataError}),{binCount}>1)");
        var sortable = scope.Bind("sort", $"IF({severalBins},{numericBins},{{0;1}})");
        var size = scope.Bind("bins", $"ROWS({sortable})");
        var positions = scope.Bind("pos", $"_xlfn.SEQUENCE({size})");
        var order = scope.Bind("order", $"_xlfn.SORTBY({positions},{sortable},1,{positions},1)");
        var orderedBins = scope.Bind("bs", $"_xlfn.SORTBY({sortable},{sortable},1)");
        var preceding = $"_xlfn.VSTACK(INDEX({orderedBins},1,1),_xlfn.TAKE({orderedBins},{size}-1))";
        var first = scope.Bind("first", $"(({positions}=1)+IFERROR(STANDARDIZE({orderedBins},{preceding},1)<>0,TRUE()))>0");
        var distinct = scope.Bind("bu", $"_xlfn._xlws.FILTER({orderedBins},{first},0)");
        var frequency = scope.Bind("freq", $"FREQUENCY({dataInput},IF({severalBins},{distinct},{numericBins}))");
        var position = $"MATCH({positions},_xlfn._xlws.FILTER({positions},{first},0),1)";
        var counts = $"IF({first},_xlfn.CHOOSEROWS({frequency},{position}),0)";
        var ordered = scope.Bind("result", $"IF({severalBins},_xlfn.VSTACK(_xlfn.SORTBY({counts},{order},1),INDEX({frequency},ROWS({distinct})+1,1)),{frequency})");
        // Empty bin sequences produce one frequency. Use a numeric placeholder
        // for empty data so the native call still supplies the full bin shape.
        var result = scope.Finish(call, $"IF(OR({invalidBins},{dataError}),{frequency},IF({binCount}=0,_xlfn.SEQUENCE(1,1,{count},0),IF({emptyData},0*{ordered},{ordered})))");
        CheckNesting(result, call.Name);
        return result;

        string? BindSequence((int Start, int End) argument, string stem)
        {
            if (tokens.FindIndex(argument.Start, argument.End - argument.Start, static token => token.UnionOperator) < 0)
            { return BindNumbers(argument, stem); }

            List<string> columns = [];
            List<string> errors = [];
            long cells = 0;
            foreach (var (begin, end, nestedUnion) in SampleMembers(argument))
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (nestedUnion || end != begin + 1 || tokens[begin].Area is not { } area)
                { return UnsupportedReference("FREQUENCY requires separate bracketed worksheet references in a reference list."); }
                var height = area.First.Row == 0 ? SheetGeometry.MaxRows : Math.Abs(area.Last.Row - area.First.Row) + 1;
                var width = area.First.Column == 0 ? SheetGeometry.MaxColumns : Math.Abs(area.Last.Column - area.First.Column) + 1;
                cells += (long)height * width;
                if (cells > SheetGeometry.MaxRows)
                { return UnsupportedReference("A stacked FREQUENCY reference list exceeds the XLSX array row bound."); }

                var member = stem + Dimension(columns.Count + 1);
                var numbers = BindNumbers((begin, end), member);
                var clean = $"IFERROR({numbers},\"\")";
                if (IsSingleCell(area))
                {
                    errors.Add(numbers);
                    columns.Add(clean);
                    continue;
                }
                var rows = BindOperandExtent(scope, member + "r", "ROWS", numbers, null);
                var cols = BindOperandExtent(scope, member + "c", "COLUMNS", numbers, null);
                var error = BindFirstColumnError(scope, numbers, rows, cols, $"SUMPRODUCT(--ISERROR({numbers}))>0", "0", member);
                errors.Add(scope.Bind(member + "e", error));
                columns.Add($"_xlfn.TOCOL({clean},0,TRUE())");
            }

            // Inspect each member in source order before stacking its values.
            // A scalar error passed through VSTACK can obscure the original error in Calc.
            var firstError = scope.Bind(stem + "error", FirstExpressionError(errors));
            var stacked = "_xlfn.VSTACK(" + string.Join(',', columns) + ")";
            return scope.Bind(stem, $"IF(ISERROR({firstError}),{firstError},{stacked})");
        }

        string BindNumbers((int Start, int End) argument, string stem)
        {
            var (begin, end) = Unwrap(argument);
            var token = tokens[begin];
            var atomic = end == begin + 1;
            var direct = atomic && (token.Area is not null || token.ScalarCell || token.MayReturnReference && IsReferenceAtom(token));
            var collection = atomic && (token.Area is not null || token.ScalarCell || token.ConstantArray || token.MatrixValue != MatrixValueKind.None);
            var scalar = !collection && (IsScalarTest(argument) || atomic && (token.ReturnsText || token.Numeric));
            var operand = Argument(argument);
            // Inspect direct references before binding anything that could
            // materialize blank cells as zeros.
            var value = direct
                ? operand : scope.Bind(stem + "raw", operand, GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
            var other = collection ? "\"\"" : scalar ? "#VALUE!" : $"IF(AND(NOT(ISREF({value})),TYPE({value})=2),#VALUE!,\"\")";
            return scope.Bind(stem, $"IF(ISLOGICAL({value}),--{value},IF(ISNUMBER({value})+ISERROR({value}),{value},{other}))");
        }
    }

    private bool HasWideBins((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        if (last != first + 1) { return false; }
        var token = tokens[first];
        if (token.Area is { } area) { return area.First.Shape == 2 || area.First.Column != area.Last.Column; }
        if (!token.ConstantArray || !token.Text.StartsWith('{')) { return false; }
        var quoted = false;
        foreach (var character in token.Text)
        {
            if (character == '"') { quoted = !quoted; }
            else if (!quoted && character is ',' or ';') { return character == ','; }
        }
        return false;
    }
}
