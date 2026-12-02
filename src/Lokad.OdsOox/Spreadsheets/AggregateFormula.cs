namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileAuthoredAggregate(MappedCall call, ReadOnlySpan<char> remaining)
    {
        if (call.Arguments.Count < 3)
        { return UnsupportedReference("AGGREGATE requires a function code, an option and data."); }
        if (!TrySignedNumericLiteral(call.Arguments[0], out var function) || function is not (2 or 3 or 4 or 5 or 9 or 12 or 14 or 15))
        { return UnsupportedReference("AGGREGATE requires a literal COUNT (2), COUNTA (3), MAX (4), MIN (5), SUM (9), MEDIAN (12), LARGE (14), or SMALL (15) function code."); }
        if (!TrySignedNumericLiteral(call.Arguments[1], out var option) || option is < 0 or > 7 || option != Math.Truncate(option))
        { return UnsupportedReference("AGGREGATE requires a literal integer option from 0 to 7."); }
        if (namedDefinition || validationScalar || validationRange || InArrayCalculation())
        { return UnsupportedReference("AGGREGATE requires a scalar worksheet formula."); }
        var rank = function is 14 or 15;
        if (rank)
        {
            if (option != 6 || call.Arguments.Count != 4)
            { return UnsupportedReference("AGGREGATE LARGE and SMALL require option 6 and one rank argument."); }
            if (call.Opening != 0 || !remaining.IsEmpty)
            { return UnsupportedReference("AGGREGATE LARGE and SMALL require a complete scalar worksheet formula."); }
        }
        else if (call.Arguments.Count != 3)
        { return UnsupportedReference("AGGREGATE requires exactly one explicit same-sheet data rectangle."); }

        var reductionName = function switch { 4 => "MAX", 5 => "MIN", 12 => "MEDIAN", _ => null };
        if (reductionName is not null)
        {
            var requirement = function == 12 ? "MEDIAN requires" : "MAX and MIN require";
            if (option != 6)
            { return UnsupportedReference($"AGGREGATE {requirement} option 6."); }
            if (call.Opening != 0 || !remaining.IsEmpty)
            { return UnsupportedReference($"AGGREGATE {requirement} a complete scalar worksheet formula."); }
        }

        var (start, end) = Unwrap(call.Arguments[2]);
        if (end != start + 1 || tokens[start] is not { ExplicitRange: true, Area: { } area }
            || !SameWorksheet(area)
            || !string.Equals(area.First.Sheet ?? context.Sheet, context.Sheet, StringComparison.OrdinalIgnoreCase)
            || area.First.Shape != 0 || area.First.Row > area.Last.Row || area.First.Column > area.Last.Column)
        { return UnsupportedReference("AGGREGATE requires one explicit ordered rectangle on the formula worksheet."); }
        var height = area.Last.Row - area.First.Row + 1;
        var width = area.Last.Column - area.First.Column + 1;
        if ((long)height * width > SheetGeometry.MaxRows)
        { return UnsupportedReference("AGGREGATE cannot project this data rectangle within the XLSX vector height."); }

        var reference = tokens[start].Text;
        var code = Dimension((int)function);
        if (rank)
        {
            var (rankStart, rankEnd) = Unwrap(call.Arguments[3]);
            if (rankEnd != rankStart + 1 || tokens[rankStart] is not
                { AuthoredReference: true, ExplicitRange: false, ScalarCell: true, Area: { } rankArea }
                || !string.Equals(rankArea.First.Sheet ?? context.Sheet, context.Sheet, StringComparison.OrdinalIgnoreCase))
            { return UnsupportedReference("AGGREGATE LARGE and SMALL require a direct rank cell on the formula worksheet."); }
            return CompileAggregateRank(code, small: function == 15, reference, tokens[rankStart].Text);
        }
        if (reductionName is not null)
        { return CompileAggregateReduction(code, reductionName, reference); }

        var mode = Dimension((int)option);
        const string prefix = "_xlpm.agg";
        var extent = new LetScope(prefix, nested: false);
        var rows = extent.Bind("rows", $"ROWS({reference})");
        var size = extent.Bind("size", $"{rows}*COLUMNS({reference})");
        var position = prefix + "position";
        var coordinate = new LetScope(prefix, nested: false);
        var row = coordinate.Bind("row", $"MOD({position},{rows})+1");
        var column = coordinate.Bind("column", $"INT({position}/{rows})+1");

        // A 1 by 1 area keeps row visibility and nested-aggregate eligibility.
        // Passing the cell value or a single reference can lose that metadata.
        var value = $"INDEX({reference},{row},{column})";
        var eligible = $"_xlfn.AGGREGATE(3,{mode},{value}:{value})";
        var keepErrors = function == 9 && ((int)option & 2) == 0;
        var item = function == 3 ? eligible :
            $"IF({eligible}>0,IF(ISNUMBER({value})+ISLOGICAL({value}),{(function == 9 ? value + "*1" : "1")},"
            + (keepErrors ? $"IF(ISERROR({value}),{value},0)" : "0") + "),0)";
        var project = FutureCall("LAMBDA", [position, coordinate.Finish(item, logical: false, out _)]);
        var reduction = new LetScope(prefix, nested: false);
        var data = reduction.Bind("data", FutureCall("MAP", [$"_xlfn.SEQUENCE({size},1,0)", project]));
        var result = $"SUM({data})";
        if (keepErrors)
        {
            var errors = new LetScope(prefix, nested: false);
            var first = errors.Bind("first", $"MATCH(1,--ISERROR({data}),0)");
            result = errors.Finish($"IF(ISNA({first}),{result},INDEX({data},{first}))", logical: false, out _);
        }

        // Keep the MAP branch lazy in Calc. Editing the referenced area can
        // change its dimensions, so check the vector bound again in Excel.
        var projected = reduction.Finish(result, logical: false, out _);
        var guarded = extent.Finish($"IF({size}>{Dimension(SheetGeometry.MaxRows)},#VALUE!,{projected})",
            logical: false, out _);
        var native = $"_xlfn.AGGREGATE({code},{mode},{AggregateCalcArea(reference)})";
        var expression = $"IF({NativeBaseSupportsWideValues},{native},{guarded})";
        CheckNesting(expression, "AGGREGATE");
        return expression;
    }

    private string CompileAggregateRank(string code, bool small, string reference, string rankCell)
    {
        const string prefix = "_xlpm.agr";
        var limit = Dimension(SheetGeometry.MaxRows);
        var scope = new LetScope(prefix, nested: false);
        var rank = scope.Bind("k", rankCell);
        var valid = scope.Bind("valid", $"ISNUMBER({rank})+ISLOGICAL({rank})");
        var size = scope.Bind("size", $"IFERROR(ROWS({reference})*COLUMNS({reference}),0)");
        // Allow rounding to the last usable ordinal from just above the grid limit.
        var roundingLimit = Dimension(SheetGeometry.MaxRows + 1);
        var safe = scope.Bind("safe", $"IF({valid},IF({rank}*1<={roundingLimit},MAX(0,{rank}*1),0),0)");
        var ordinal = small
            ? BindApproximateFloorOfBoundedMagnitude(scope, "", safe)
            : BindApproximateCeilingOfBoundedMagnitude(scope, "", safe);
        // Option 6 includes hidden and nested numeric cells. Mark other cell
        // types as excluded and let the aggregate skip the resulting errors.
        var data = AggregateNumericValues(reference, "#VALUE!");
        var reduction = AggregateOrderStatistic(code, data, ordinal);
        var result = scope.Bind("result", $"IF(OR({size}>{limit},{ordinal}<1,{ordinal}>{size}),#VALUE!,{reduction})");
        var value = $"IF(IFERROR(ERROR.TYPE({result}),0)=6,#VALUE!,{result})";
        var excel = scope.Finish($"IF(ISERROR({rank}),{rank},IF(NOT(ISREF({reference})),#REF!,IF({valid},{value},#VALUE!)))",
            logical: false, out _);
        var calc = $"_xlfn.AGGREGATE({code},6,{AggregateCalcArea(reference)},{rankCell})";
        return RenderAggregateArray(calc, excel);
    }

    private string CompileAggregateReduction(string code, string reduction, string reference)
    {
        // A one-cell array can collapse to scalar text, which MAX/MIN reject.
        var empty = reduction == "MEDIAN" ? "#VALUE!" : "0";
        var single = AggregateNumericValues(reference, empty);
        const string prefix = "_xlpm.agx";
        var extent = new LetScope(prefix, nested: false);
        var size = extent.Bind("size", $"ROWS({reference})*COLUMNS({reference})");
        var result = reduction == "MEDIAN"
            ? AggregateMedian(prefix, reference)
            : $"{reduction}({AggregateNumericValues(reference, "\"\"")})";
        var excel = extent.Finish($"IF({size}>{Dimension(SheetGeometry.MaxRows)},#VALUE!,IF({size}=1,{single},{result}))",
            logical: false, out _);
        var calc = $"_xlfn.AGGREGATE({code},6,{AggregateCalcArea(reference)})";
        return RenderAggregateArray(calc, excel);
    }

    private static string AggregateMedian(string prefix, string reference)
    {
        var sample = new LetScope(prefix, nested: false);
        var count = sample.Bind("count", $"SUMPRODUCT(ISNUMBER({reference})+ISLOGICAL({reference}))");
        var center = new LetScope(prefix, nested: false);
        var position = center.Bind("position", $"INT(({count}+1)/2)");
        var values = center.Bind("values", AggregateNumericValues(reference, "#VALUE!"));
        var first = center.Bind("first", AggregateOrderStatistic("15", values, position));
        var next = AggregateOrderStatistic("15", values, position + "+1");
        // For an even count Calc adds the two centers before division, so
        // the sum can overflow even though the mathematical midpoint fits.
        var result = center.Finish($"IF(MOD({count},2),{first},({first}+{next})/2)", logical: false, out _);
        return sample.Finish($"IF({count}=0,#VALUE!,{result})", logical: false, out _);
    }

    private static string AggregateOrderStatistic(string code, string data, string ordinal)
        => $"_xlfn.AGGREGATE({code},6,{data},{ordinal})";

    private static string AggregateNumericValues(string reference, string excluded)
        => $"IF(ISNUMBER({reference})+ISLOGICAL({reference}),{reference}*1,{excluded})";

    private string RenderAggregateArray(string calc, string excel)
    {
        var expression = $"IF({NativeBaseSupportsWideValues},{calc},{excel})";
        // Excel otherwise implicitly intersects the projected data argument.
        requiresSingleCellArray = true;
        CheckNesting(expression, "AGGREGATE");
        return expression;
    }

    // Calc can save equal literal endpoints as a scalar reference. Construct
    // the area explicitly so a one-cell range stays an area on reopen.
    private static string AggregateCalcArea(string reference)
        => $"INDEX({reference},1,1):INDEX({reference},ROWS({reference}),COLUMNS({reference}))";
}
