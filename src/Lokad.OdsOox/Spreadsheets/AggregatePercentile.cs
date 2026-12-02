namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private bool InAggregatePercentileArgument()
        => InnermostMappedCall() is { Name: AuthoredAggregate, Arguments.Count: 3 } parent
            && TrySignedNumericLiteral(parent.Arguments[0], out var code) && code is 16 or 18;

    private bool IsAggregatePercentileSelector((int Start, int End) argument, string? blankChoice)
    {
        var (start, end) = Unwrap(argument);
        if (start == end) { return false; }
        if (end == start + 1 && ReferenceEquals(tokens[start].Text, blankChoice)) { return true; }
        // Qualified arithmetic has no implicit intersection or array expansion.
        return IsScalarTest((start, end)) && tokens.FindIndex(start, end - start,
            static token => token.ExplicitRange || token.ContainsAbsentWorksheet) < 0;
    }

    private bool IsAggregatePercentileBlankChoice(MappedCall call)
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

    private string CompileAggregatePercentile(string code, bool exclusive, string reference, string selector)
    {
        const string prefix = "_xlpm.ap";
        var numeric = AggregateNumericEligibility(reference);
        var sample = AggregateNumericValues(reference, "#VALUE!");
        var operand = new LetScope(prefix, nested: false);
        var raw = operand.Bind("arg", selector);
        var percentile = operand.Bind("k", $"IF(ISTEXT({raw}),{CoerceCalcScalarText($"TRIM({raw})", raw)},{raw}*1)");
        var boundary = exclusive ? "=" : "";
        var invalid = $"OR({percentile}<{boundary}0,SIGN(STANDARDIZE({percentile},1,1))>{boundary}0)";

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
        var result = Finish(interpolation, Finish(firstScope,
            $"IF({fraction}{(exclusive ? "=" : "<=")}0,{first},{first}+{fraction}*STANDARDIZE({next},{first},1))"));
        if (exclusive)
        {
            result = $"IF(OR(SIGN(STANDARDIZE({rank},1,1))<0,SIGN(STANDARDIZE({rank},{count},1))>0),#VALUE!,{result})";
        }
        result = Finish(countScope, $"IF({count}=0,#VALUE!,{Finish(rankScope, result)})");
        var single = exclusive ? $"IF(SIGN(STANDARDIZE({percentile},0.5,1))=0,{sample},#VALUE!)" : sample;
        result = Finish(extent, $"IF({size}>{Dimension(SheetGeometry.MaxRows)},#VALUE!,IF({size}=1,{single},{result}))");
        var excel = Finish(operand, $"IF(ISERROR({percentile}),{percentile},IF({invalid},#VALUE!,IF(NOT(ISREF({reference})),#REF!,{result})))");

        // Preserve the selector's precedence after structural deletion. An
        // INDEX normalization on an already failed area can mask that error.
        var calc = $"IF(ISREF({reference}),_xlfn.AGGREGATE({code},6,{AggregateCalcArea(reference)},{selector}),"
            + $"_xlfn.AGGREGATE({code},6,{reference},{selector}))";
        return RenderAggregateArray(calc, excel);

        static string Finish(LetScope scope, string expression) => scope.Finish(expression, logical: false, out _);
    }
}
