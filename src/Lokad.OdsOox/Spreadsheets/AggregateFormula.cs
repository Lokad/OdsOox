namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileAuthoredAggregate(MappedCall call, ReadOnlySpan<char> remaining, string? quantileBlankChoice)
    {
        if (call.Arguments.Count < 3)
        { return UnsupportedReference("AGGREGATE requires a function code, an option and data."); }
        if (!TrySignedNumericLiteral(call.Arguments[0], out var function) || function is not (1 or 2 or 3 or 4 or 5 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 16 or 17 or 18 or 19))
        { return UnsupportedReference("AGGREGATE requires a literal AVERAGE (1), COUNT (2), COUNTA (3), MAX (4), MIN (5), STDEV (7), STDEVP (8), SUM (9), VAR (10), VARP (11), MEDIAN (12), MODE (13), LARGE (14), SMALL (15), PERCENTILE.INC (16), QUARTILE.INC (17), PERCENTILE.EXC (18), or QUARTILE.EXC (19) function code."); }
        if (!TrySignedNumericLiteral(call.Arguments[1], out var option) || option is < 0 or > 7 || option != Math.Truncate(option))
        { return UnsupportedReference("AGGREGATE requires a literal integer option from 0 to 7."); }
        if (namedDefinition || validationScalar || validationRange || InArrayCalculation())
        { return UnsupportedReference("AGGREGATE requires a scalar worksheet formula."); }
        var dispersion = function is 7 or 8 or 10 or 11;
        var rank = function is 14 or 15;
        var quantile = IsLiveAggregateQuantile(function);
        string? selectorAddZeroCell = null;
        int? quartile = null;
        string? inclusiveQuartileCell = null;
        if (rank)
        {
            if (option != 6 || call.Arguments.Count != 4)
            { return UnsupportedReference("AGGREGATE LARGE and SMALL require option 6 and one rank argument."); }
            if (call.Opening != 0 || !remaining.IsEmpty)
            { return UnsupportedReference("AGGREGATE LARGE and SMALL require a complete scalar worksheet formula."); }
        }
        else if (quantile)
        {
            var name = function switch { 16 => "PERCENTILE.INC", 18 => "PERCENTILE.EXC", _ => "QUARTILE.EXC" };
            var kind = function == 19 ? "quartile" : "percentile";
            if (option != 6 || call.Arguments.Count != 4)
            { return UnsupportedReference($"AGGREGATE {name} requires option 6 and one {kind} argument."); }
            if (call.Opening != 0 || !remaining.IsEmpty)
            { return UnsupportedReference($"AGGREGATE {name} requires a complete scalar worksheet formula."); }
            if (!TryAggregateQuantileSelector(call.Arguments[3], quantileBlankChoice, function == 19, out selectorAddZeroCell))
            { return UnsupportedReference($"AGGREGATE {name} requires a qualified scalar {kind} argument."); }
        }
        else if (function == 17)
        {
            if (option != 6 || call.Arguments.Count != 4)
            { return UnsupportedReference("AGGREGATE QUARTILE.INC requires option 6 and one quartile argument."); }
            if (call.Opening != 0 || !remaining.IsEmpty)
            { return UnsupportedReference("AGGREGATE QUARTILE.INC requires a complete scalar worksheet formula."); }
            if (TrySignedNumericLiteral(call.Arguments[3], out var selected) && selected is >= 0 and <= 4 && selected == Math.Truncate(selected))
            { quartile = (int)selected; }
            else
            {
                inclusiveQuartileCell = AggregateQuantileSelectorCell(call.Arguments[3], allowAddZero: true, out selectorAddZeroCell);
                if (inclusiveQuartileCell is null)
                { return UnsupportedReference("AGGREGATE QUARTILE.INC requires a literal integer quartile from 0 to 4 or a qualified quartile cell selector on the formula worksheet."); }
            }
        }
        else if (call.Arguments.Count != 3)
        { return UnsupportedReference("AGGREGATE requires exactly one explicit same-sheet data rectangle."); }

        var reductionName = function switch { 4 => "MAX", 5 => "MIN", 12 => "MEDIAN", _ => null };
        if (function is 1 or 13 || dispersion || reductionName is not null)
        {
            var requirement = function switch
            {
                1 => "AVERAGE requires",
                7 or 8 or 10 or 11 => "STDEV, STDEVP, VAR and VARP require",
                12 => "MEDIAN requires",
                13 => "MODE requires",
                _ => "MAX and MIN require"
            };
            if (option != 6)
            { return UnsupportedReference($"AGGREGATE {requirement} option 6."); }
            if (call.Opening != 0 || !remaining.IsEmpty)
            { return UnsupportedReference($"AGGREGATE {requirement} a complete scalar worksheet formula."); }
        }

        var (start, end) = Unwrap(call.Arguments[2]);
        if ((quantile || function == 17) && IsSavedReferenceError((start, end)) && tokens[start].AuthoredReference)
        {
            if (function == 17)
            {
                if (inclusiveQuartileCell is not { } savedSelectorCell) { return MissingAreaReferenceError; }
                var selector = selectorAddZeroCell is null ? savedSelectorCell : savedSelectorCell + "+0";
                return CompileAggregateLiveQuartile("17", exclusive: false, reference: null, selector, selectorAddZeroCell, selectorCell: null);
            }

            var argument = Unwrap(call.Arguments[3]);
            var selectorCell = AggregateQuantileSelectorCell(argument, allowAddZero: function == 19, out var savedAddZeroCell);
            if (selectorCell is null && !IsSavedAggregateQuantileConstant(argument))
            { return UnsupportedReference("AGGREGATE with a saved sample requires a direct same-sheet selector, a numeric literal or NA. QUARTILE.EXC also accepts a same-sheet cell plus zero."); }
            var savedSelector = Argument(argument);
            var savedCode = Dimension((int)function);
            return function == 19
                ? CompileAggregateLiveQuartile(savedCode, exclusive: true, reference: null, savedSelector, savedAddZeroCell, selectorCell)
                : CompileAggregatePercentile(savedCode, exclusive: function == 18, reference: null, savedSelector, selectorCell);
        }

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
        if (quantile)
        {
            var selector = Argument(call.Arguments[3]);
            return function == 19
                ? CompileAggregateLiveQuartile(code, exclusive: true, reference, selector, selectorAddZeroCell, selectorCell: null)
                : CompileAggregatePercentile(code, exclusive: function == 18, reference, selector, selectorCell: null);
        }
        if (function == 1)
        { return CompileAggregateAverage(reference); }
        if (dispersion)
        { return CompileAggregateDispersion(code, reference, population: function is 8 or 11, deviation: function is 7 or 8); }
        if (function == 13)
        { return CompileAggregateMode(code, reference); }
        if (reductionName is not null)
        { return CompileAggregateReduction(code, reductionName, reference, quartile: null); }
        if (inclusiveQuartileCell is { } cell)
        { return CompileAggregateLiveQuartile(code, exclusive: false, reference, selectorAddZeroCell is null ? cell : cell + "+0", selectorAddZeroCell, cell); }
        if (quartile is { } q)
        { return CompileAggregateReduction(code, "QUARTILE.INC", reference, q); }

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

    private string CompileAggregateReduction(string code, string reduction, string reference, int? quartile)
    {
        // A one-cell array can collapse to scalar text, which MAX/MIN reject.
        var orderStatistic = quartile.HasValue || reduction == "MEDIAN";
        var empty = orderStatistic ? "#VALUE!" : "0";
        var single = AggregateNumericValues(reference, empty);
        var prefix = quartile.HasValue ? "_xlpm.aqt" : "_xlpm.agx";
        var extent = new LetScope(prefix, nested: false);
        var size = extent.Bind("size", $"ROWS({reference})*COLUMNS({reference})");
        var result = orderStatistic
            ? AggregateQuartile(prefix, reference, quartile ?? 2)
            : $"{reduction}({AggregateNumericValues(reference, "\"\"")})";
        var excel = extent.Finish($"IF({size}>{Dimension(SheetGeometry.MaxRows)},#VALUE!,IF({size}=1,{single},{result}))",
            logical: false, out _);
        var selector = quartile is { } q ? $",{Dimension(q)}" : "";
        var calc = $"_xlfn.AGGREGATE({code},6,{AggregateCalcArea(reference)}{selector})";
        return RenderAggregateArray(calc, excel);
    }

    // An independent out-of-range INDEX keeps #REF! after Calc saves and
    // reopens a deleted area, where the stored reference can parse as a name.
    private const string MissingAreaReferenceError = "INDEX({0},2,1)";

    private string CompileAggregateMode(string code, string reference)
    {
        var calc = $"IF(ISREF({reference}),_xlfn.AGGREGATE({code},6,{AggregateCalcArea(reference)}),{MissingAreaReferenceError})";
        var data = AggregateNumericValues(reference, "\"\"");
        var mode = $"IFERROR(MIN(_xlfn.MODE.MULT({data})),#VALUE!)";
        var extent = $"ROWS({reference})*COLUMNS({reference})";
        var excel = $"IF(ISREF({reference}),IF({extent}>{Dimension(SheetGeometry.MaxRows)},#VALUE!,{mode}),{MissingAreaReferenceError})";
        return RenderAggregateArray(calc, excel);
    }

    private static string AggregateQuartile(string prefix, string reference, int quartile)
    {
        var sample = new LetScope(prefix, nested: false);
        var count = sample.Bind("count", $"SUMPRODUCT({AggregateNumericEligibility(reference)})");
        var center = new LetScope(prefix, nested: false);
        var rank = quartile == 2 ? null : center.Bind("rank", $"({count}-1)*{Dimension(quartile)}/4");
        var position = center.Bind("position", rank is null ? $"INT(({count}+1)/2)" : $"INT({rank})");
        var fraction = rank is null ? null : center.Bind("frac", $"{rank}-{position}");
        var values = center.Bind("values", AggregateNumericValues(reference, "#VALUE!"));
        var first = center.Bind("first", AggregateOrderStatistic("15", values, fraction is null ? position : position + "+1"));
        var next = AggregateOrderStatistic("15", values, fraction is null ? position + "+1" : position + "+2");
        // Calc adds the two central values for an even median. Other quartiles
        // interpolate by subtracting the neighbors before scaling the difference.
        var projected = fraction is null
            ? AggregateMedianExpression(count, first, next)
            : $"IF({fraction}=0,{first},{first}+{fraction}*STANDARDIZE({next},{first},1))";
        var result = center.Finish(projected, logical: false, out _);
        return sample.Finish($"IF({count}=0,#VALUE!,{result})", logical: false, out _);
    }

    private static string AggregateMedianExpression(string count, string first, string next)
        => $"IF(MOD({count},2),{first},({first}+{next})/2)";

    private static string AggregateOrderStatistic(string code, string data, string ordinal)
        => $"_xlfn.AGGREGATE({code},6,{data},{ordinal})";

    private static string AggregateNumericEligibility(string reference) => $"ISNUMBER({reference})+ISLOGICAL({reference})";

    private static string AggregateNumericValues(string reference, string excluded)
        => $"IF({AggregateNumericEligibility(reference)},{reference}*1,{excluded})";

    private string RenderAggregateArray(string calc, string excel)
        => RenderAggregateArray(calc, excel, savedSelectorCell: null);

    private string RenderAggregateArray(string calc, string excel, string? savedSelectorCell)
    {
        var expression = $"IF({NativeBaseSupportsWideValues},{calc},{excel})";
        if (savedSelectorCell is not null)
        { expression = $"IF(ISREF({savedSelectorCell}),{expression},{MissingAreaReferenceError})"; }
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
