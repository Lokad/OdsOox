namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsLiveAggregateQuantile(double code) => code is 16 or 18 or 19;

    private bool InAggregateQuantileArgument()
        => InnermostMappedCall() is { Name: AuthoredAggregate, Arguments.Count: 3 } parent
            && TrySignedNumericLiteral(parent.Arguments[0], out var code) && IsLiveAggregateQuantile(code);

    private bool TryAggregateQuantileSelector((int Start, int End) argument, string? blankChoice, bool exclusiveQuartile, out string? addZeroCell)
    {
        addZeroCell = null;
        var (start, end) = Unwrap(argument);
        if (start == end) { return false; }
        if (end == start + 1 && ReferenceEquals(tokens[start].Text, blankChoice)) { return true; }
        // Qualified arithmetic has no implicit intersection or array expansion.
        if (!IsScalarTest((start, end)) || tokens.FindIndex(start, end - start,
                static token => token.ExplicitRange || token.ContainsAbsentWorksheet) >= 0) { return false; }
        if (!exclusiveQuartile || IsQualifiedClassifierScalar((start, end))) { return true; }

        // The qualified arithmetic form reads a single cell plus zero. Coerce
        // that cell before the addition so Excel can accept logical text.
        if (!TryAggregateQuantileAddZeroCell(start, end, out var cell)) { return false; }
        addZeroCell = cell.Text;
        return true;
    }

    private bool TryAggregateQuantileAddZeroCell(int start, int end, out Token cell)
    {
        cell = default;
        if (end != start + 3 || tokens[start + 1].Text != "+" || tokens[start + 2].Text != "0"
            || !IsLiveAuthoredCell((start, start + 1))) { return false; }
        cell = tokens[start];
        return true;
    }

    private string? AggregateQuantileSelectorCell((int Start, int End) argument, bool allowAddZero, out string? addZeroCell)
    {
        addZeroCell = null;
        var (start, end) = Unwrap(argument);
        Token cell;
        if (IsLiveAuthoredCell((start, end))) { cell = tokens[start]; }
        else if (allowAddZero && TryAggregateQuantileAddZeroCell(start, end, out cell)) { addZeroCell = cell.Text; }
        else { return null; }

        return cell is { ExplicitRange: false, Area: { } area }
            && string.Equals(area.First.Sheet ?? context.Sheet, context.Sheet, StringComparison.OrdinalIgnoreCase) ? cell.Text : null;
    }

    private bool IsSavedAggregateQuantileConstant((int Start, int End) argument)
        => TrySignedNumericLiteral(argument, out _)
            || argument.End == argument.Start + 2 && tokens[argument.Start].Text == "NA(" && tokens[argument.Start + 1].Text == ")";

    private bool IsAggregateQuantileBlankChoice(MappedCall call)
    {
        if (call.Arguments is not [var predicate, var fallback, var populated] || !TrySignedNumericLiteral(fallback, out _)
            || !IsLiveAuthoredCell(populated)) { return false; }
        var (condition, end) = Unwrap(predicate);
        var (cell, _) = Unwrap(populated);
        var reference = tokens[cell];
        if (reference.ExplicitRange) { return false; }
        if (end == condition + 1)
        {
            // ISBLANK may already be rendered as one token. Match its complete
            // emitted predicate against the same authored cell used by the IF.
            var rendered = tokens[condition].Text.AsSpan();
            const string open = "ISBLANK(";
            return rendered.Length > open.Length && rendered[^1] == ')'
                && rendered.StartsWith(open, StringComparison.Ordinal)
                && rendered[open.Length..^1].Equals(reference.Text, StringComparison.OrdinalIgnoreCase);
        }
        return end == condition + 3 && tokens[condition].Text == "ISBLANK(" && tokens[condition + 2].Text == ")"
            && IsLiveAuthoredCell((condition + 1, condition + 2)) && !tokens[condition + 1].ExplicitRange
            && string.Equals(tokens[condition + 1].Text, reference.Text, StringComparison.OrdinalIgnoreCase);
    }

    private string CompileAggregatePercentile(string code, bool exclusive, string? reference, string selector, string? selectorCell)
    {
        const string prefix = "_xlpm.ap";
        var operand = new LetScope(prefix, nested: false);
        var percentile = BindAggregateQuantileSelector(operand, selector, addZeroCell: null);
        var boundary = exclusive ? "=" : "";
        var invalid = $"OR({percentile}<{boundary}0,SIGN(STANDARDIZE({percentile},1,1))>{boundary}0)";
        if (reference is null)
        {
            var checkedOrdinal = $"IF({invalid},#VALUE!,{MissingAreaReferenceError})";
            return RenderSavedAggregateQuantile(code, selector, selectorCell, operand, percentile, checkedOrdinal, exclusive);
        }

        var numeric = AggregateNumericEligibility(reference);
        var sample = AggregateNumericValues(reference, "#VALUE!");
        var extent = new LetScope(prefix, nested: false);
        var size = extent.Bind("size", $"ROWS({reference})*COLUMNS({reference})");
        var countScope = new LetScope(prefix, nested: false);
        var count = countScope.Bind("count", $"SUMPRODUCT({numeric})");
        var rankScope = new LetScope(prefix, nested: false);
        var rank = rankScope.Bind("rank", $"({count}{(exclusive ? '+' : '-')}1)*{percentile}");
        var interpolation = new LetScope(prefix, nested: false);
        var index = interpolation.Bind("index", exclusive ? $"STANDARDIZE({rank},1,1)" : rank);
        var position = BindApproximateFloorOfBoundedMagnitude(interpolation, "ordinal", index);
        var fraction = interpolation.Bind("frac", $"STANDARDIZE({index},{position},1)");
        var values = interpolation.Bind("vals", sample);
        var firstScope = new LetScope(prefix, nested: false);
        var first = firstScope.Bind("first", AggregateOrderStatistic("15", values, position + "+1"));
        var next = AggregateOrderStatistic("15", values, position + "+2");
        // INC returns the selected value when the approximate floor rounded
        // the index up. EXC interpolates with any nonzero signed fraction.
        var result = FinishAggregateScope(interpolation, FinishAggregateScope(firstScope,
            $"IF({fraction}{(exclusive ? "=" : "<=")}0,{first},{first}+{fraction}*STANDARDIZE({next},{first},1))"));
        if (exclusive)
        {
            result = $"IF({AggregateExclusiveRankOutside(rank, count)},#VALUE!,{result})";
        }
        result = FinishAggregateScope(countScope, $"IF({count}=0,#VALUE!,{FinishAggregateScope(rankScope, result)})");
        var single = exclusive ? $"IF(SIGN(STANDARDIZE({percentile},0.5,1))=0,{sample},#VALUE!)" : sample;
        result = FinishAggregateScope(extent, $"IF({size}>{Dimension(SheetGeometry.MaxRows)},#VALUE!,IF({size}=1,{single},{result}))");
        var excel = FinishAggregateScope(operand, $"IF(ISERROR({percentile}),{percentile},IF({invalid},#VALUE!,IF(NOT(ISREF({reference})),#REF!,{result})))");

        return RenderLiveAggregateQuantile(code, reference, selector, excel, selectorCell: null);
    }

    private string CompileAggregateLiveQuartile(string code, bool exclusive, string? reference, string selector, string? addZeroCell, string? selectorCell)
    {
        var prefix = exclusive ? "_xlpm.aqe" : "_xlpm.aqi";
        var operand = new LetScope(prefix, nested: false);
        var value = BindAggregateQuantileSelector(operand, selector, addZeroCell);
        var rounded = new LetScope(prefix, nested: false);
        // Round within a safe magnitude. For INC, negative values still
        // reject and a selector close enough to five can round to five.
        var ceiling = exclusive ? "4" : "5";
        var safe = rounded.Bind("safe", $"MIN({ceiling},MAX(0,{value}))");
        var quartile = BindApproximateFloorOfBoundedMagnitude(rounded, "ordinal", safe);
        var invalid = exclusive ? $"OR({quartile}<1,{quartile}>3)" : $"OR(SIGN({value})<0,{quartile}>4)";
        if (reference is null)
        {
            var checkedOrdinal = FinishAggregateScope(rounded, $"IF({invalid},#VALUE!,{MissingAreaReferenceError})");
            return RenderSavedAggregateQuantile(code, selector, selectorCell, operand, value, checkedOrdinal, exclusive);
        }

        var sample = AggregateNumericValues(reference, "#VALUE!");
        var extent = new LetScope(prefix, nested: false);
        var size = extent.Bind("size", $"ROWS({reference})*COLUMNS({reference})");
        var countScope = new LetScope(prefix, nested: false);
        var count = countScope.Bind("count", $"SUMPRODUCT({AggregateNumericEligibility(reference)})");
        var sampleScope = new LetScope(prefix, nested: false);
        var values = sampleScope.Bind("values", sample);
        var center = new LetScope(prefix, nested: false);
        var midpoint = center.Bind("center", $"INT(({count}+1)/2)");
        var lower = center.Bind("lower", AggregateOrderStatistic("15", values, midpoint));
        var median = FinishAggregateScope(center, AggregateMedianExpression(count, lower, AggregateOrderStatistic("15", values, midpoint + "+1")));

        var rankScope = new LetScope(prefix, nested: false);
        var rank = rankScope.Bind("rank", $"({count}{(exclusive ? '+' : '-')}1)*{quartile}/4");
        var interpolation = new LetScope(prefix, nested: false);
        var index = exclusive ? interpolation.Bind("index", $"STANDARDIZE({rank},1,1)") : rank;
        // Quarter steps are exactly representable in a bounded worksheet sample.
        var position = interpolation.Bind("position", $"INT({index})");
        var fraction = interpolation.Bind("frac", exclusive ? $"STANDARDIZE({index},{position},1)" : $"{index}-{position}");
        var first = interpolation.Bind("first", AggregateOrderStatistic("15", values, position + "+1"));
        var next = AggregateOrderStatistic("15", values, position + "+2");
        var interpolated = FinishAggregateScope(interpolation,
            $"IF({fraction}=0,{first},{first}+{fraction}*STANDARDIZE({next},{first},1))");
        var ranked = FinishAggregateScope(rankScope,
            exclusive ? $"IF({AggregateExclusiveRankOutside(rank, count)},#VALUE!,{interpolated})" : interpolated);
        var ordered = FinishAggregateScope(sampleScope, $"IF({quartile}=2,{median},{ranked})");
        var counted = FinishAggregateScope(countScope, $"IF({count}=0,#VALUE!,{ordered})");
        var singleton = exclusive ? $"IF({quartile}=2,{sample},#VALUE!)" : sample;
        var result = FinishAggregateScope(extent,
            $"IF({size}>{Dimension(SheetGeometry.MaxRows)},#VALUE!,IF({size}=1,{singleton},{counted}))");
        // This reference error survives Calc's XLSX serialization of a deleted area.
        var missing = exclusive ? "#REF!" : MissingAreaReferenceError;
        var selection = FinishAggregateScope(rounded, $"IF({invalid},#VALUE!,IF(NOT(ISREF({reference})),{missing},{result}))");
        var excel = FinishAggregateScope(operand, $"IF(ISERROR({value}),{value},{selection})");
        return RenderLiveAggregateQuantile(code, reference, selector, excel, selectorCell);
    }

    private static string BindAggregateQuantileSelector(LetScope scope, string selector, string? addZeroCell)
    {
        var raw = scope.Bind("arg", addZeroCell ?? selector);
        var addition = addZeroCell is null ? "" : "+0";
        return scope.Bind("k", $"IF(ISTEXT({raw}),{CoerceCalcScalarText($"TRIM({raw})", raw)},{raw}*1){addition}");
    }

    private static string AggregateExclusiveRankOutside(string rank, string count)
        => $"OR(SIGN(STANDARDIZE({rank},1,1))<0,SIGN(STANDARDIZE({rank},{count},1))>0)";

    private string RenderSavedAggregateQuantile(string code, string selector, string? selectorCell, LetScope operand,
        string value, string checkedOrdinal, bool exclusive)
    {
        // A numeric ordinal can still be invalid. An exclusive function also
        // propagates selector errors before the permanently broken sample.
        var calc = $"_xlfn.AGGREGATE({code},6,{MissingAreaReferenceError},{selector})";
        var selectorError = exclusive ? value : MissingAreaReferenceError;
        var excel = FinishAggregateScope(operand, $"IF(ISERROR({value}),{selectorError},{checkedOrdinal})");
        return RenderAggregateArray(calc, excel, selectorCell);
    }

    private string RenderLiveAggregateQuantile(string code, string reference, string selector, string excel, string? selectorCell)
    {
        // Keep the selector's precedence when the sample has been deleted.
        // The stable error carrier for a qualified cell selector needs an explicit
        // selector-error check before entering the native reduction.
        var failed = selectorCell is not null
            ? $"IF(ISERROR({selector}),{selector},_xlfn.AGGREGATE({code},6,{MissingAreaReferenceError},{selector}))"
            : $"_xlfn.AGGREGATE({code},6,{reference},{selector})";
        var calc = $"IF(ISREF({reference}),_xlfn.AGGREGATE({code},6,{AggregateCalcArea(reference)},{selector}),{failed})";
        if (selectorCell is not null)
        {
            calc = $"IF(ISREF({selectorCell}),{calc},{MissingAreaReferenceError})";
            excel = $"IF(ISREF({selectorCell}),{excel},{MissingAreaReferenceError})";
        }
        return RenderAggregateArray(calc, excel);
    }

    private static string FinishAggregateScope(LetScope scope, string expression) => scope.Finish(expression, logical: false, out _);
}
