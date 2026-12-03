namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string AggregateAveragePrefix = "_xlpm.agf";

    private string CompileAggregateAverage(string reference)
    {
        // AVERAGE can treat the failed INDEX area as an empty sample on complete deletion.
        var calc = $"IF(ISREF({reference}),_xlfn.AGGREGATE(1,6,{AggregateCalcArea(reference)}),ROWS({reference}))";
        return RenderAggregateArray(calc, AggregateAverageExcel(reference));
    }

    private static string AggregateAverageExcel(string reference)
    {
        var extent = new LetScope(AggregateAveragePrefix, nested: false);
        var rows = extent.Bind("rows", $"ROWS({reference})");
        var size = extent.Bind("size", $"{rows}*COLUMNS({reference})");
        const string accumulator = AggregateAveragePrefix + "state";
        const string position = AggregateAveragePrefix + "i";

        var step = new LetScope(AggregateAveragePrefix, nested: false);
        var (total, error, last, count) = BindState(step, accumulator);
        var source = $"INDEX({reference},MOD({position},{rows})+1,INT({position}/{rows})+1)";
        var numeric = new LetScope(AggregateAveragePrefix, nested: false);
        var item = numeric.Bind("item", source);
        var next = item + "*1";
        var incremented = count + "+1";
        var (advance, merged, compensation) = AggregateAverageAddition("step", total, error, last);
        var advanceState = Finish(advance, State(merged, compensation, next, incremented));
        // A numeric zero contributes to the denominator but leaves the pending term in place.
        var typed = Finish(numeric, $"IF(ISNUMBER({item})+ISLOGICAL({item}),"
            + $"IF({next}=0,{State(total, error, last, incremented)},"
            + $"IF({last}=0,{State(total, error, next, incremented)},{advanceState})),{accumulator})");
        // Read blankness on the live INDEX reference before binding it as a scalar.
        var update = Finish(step, $"IF(ISERROR({total}),{accumulator},IF(ISBLANK({source}),{accumulator},{typed}))");
        var fold = new LetScope(AggregateAveragePrefix, nested: false);
        var state = fold.Bind("state", FutureCall("REDUCE",
            [State("0", "0", "0", "0"), $"_xlfn.SEQUENCE({size},1,0)", FutureCall("LAMBDA", [accumulator, position, update])]));

        var result = new LetScope(AggregateAveragePrefix, nested: false);
        (total, error, last, count) = BindState(result, state);
        var snap = new LetScope(AggregateAveragePrefix, nested: false);
        var corrected = snap.Bind("corrected", AverageAdd(total, error));
        var close = $"IF(SIGN({corrected})*SIGN({last})<0,{AggregateAverageCloseOpposites(corrected, last)},FALSE())";
        var (final, sum, residual) = AggregateAverageAddition("final", total, error, last);
        var complete = Finish(snap, $"IF({close},0,{Finish(final, $"{AverageAdd(sum, residual)}/{count}")})");
        var mean = Finish(result, $"IF({count}=0,#DIV/0!,IF({last}=0,0,{complete}))");
        return Finish(extent, $"IF({size}>{Dimension(SheetGeometry.MaxRows)},#VALUE!,{Finish(fold, mean)})");

        static string Finish(LetScope scope, string value) => scope.Finish(value, logical: false, out _);
        static string State(string total, string error, string last, string count) => FutureCall("HSTACK", [total, error, last, count]);
        static (string Total, string Error, string Last, string Count) BindState(LetScope scope, string state)
            => (scope.Bind("total", $"INDEX({state},1,1)"), scope.Bind("error", $"INDEX({state},1,2)"),
                scope.Bind("last", $"INDEX({state},1,3)"), scope.Bind("n", $"INDEX({state},1,4)"));
    }

    private static (LetScope Scope, string Sum, string Error) AggregateAverageAddition(
        string stem, string total, string error, string last)
    {
        var scope = new LetScope(AggregateAveragePrefix, nested: false);
        var merged = scope.Bind(stem + "sum", AverageAdd(total, last));
        var first = AverageAdd($"STANDARDIZE({total},{merged},1)", last);
        var second = AverageAdd($"STANDARDIZE({last},{merged},1)", total);
        var correction = scope.Bind(stem + "corr", $"IF({Compare($"ABS({total})", $"ABS({last})")}>=0,{first},{second})");
        return (scope, merged, AverageAdd(error, correction));
    }

    private static string AggregateAverageCloseOpposites(string total, string last)
    {
        var scope = new LetScope(AggregateAveragePrefix, nested: false);
        var left = scope.Bind("a", $"ABS({total})");
        var right = scope.Bind("b", $"ABS({last})");
        // The shared comparison scales only when both inputs are tiny. Scaling
        // a huge opposite term would otherwise overflow before adding it.
        var difference = BindCalcApproximateDifference(scope, left, right, approximate: null, comparison: true);
        return scope.Finish($"SIGN({difference})=0", logical: false, out _);
    }

    // STANDARDIZE with a unit spread gives binary64 arithmetic without Excel's approximate subtraction.
    private static string AverageAdd(string left, string right) => $"STANDARDIZE({left},-{right},1)";
}
