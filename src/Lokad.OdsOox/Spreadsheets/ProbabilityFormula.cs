namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileProbability(MappedCall call, ReadOnlySpan<char> remaining)
    {
        if (call.Arguments.Count is not (3 or 4) || call.Arguments.Any(argument => argument.Start == argument.End))
        { Invalid(); }
        if (call.Opening != 0 || !remaining.IsEmpty || !IsCalcWorksheetFormula())
        { return UnsupportedReference("PROB requires a complete scalar worksheet formula authored by Calc."); }
        if (SingleSheetFormulaColumn(call.Arguments[0]) is not { First.Sheet: null, Last.Sheet: null } values
            || SingleSheetFormulaColumn(call.Arguments[1]) is not { First.Sheet: null, Last.Sheet: null } weights
            || values.Last.Row - values.First.Row != weights.Last.Row - weights.First.Row)
        { return UnsupportedReference("PROB requires two explicit local columns of equal height."); }
        if (!IsLimit(call.Arguments[2]) || call.Arguments.Count == 4 && !IsLimit(call.Arguments[3]))
        { return UnsupportedReference("PROB requires a local cell or numeric literal for each bound."); }

        var sample = Argument(call.Arguments[0]);
        var probabilities = Argument(call.Arguments[1]);
        var start = Argument(call.Arguments[2]);
        var end = call.Arguments.Count == 4 ? Argument(call.Arguments[3]) : null;
        var scope = new LetScope("_xlpm.prob.", nested: false);
        var upper = scope.Bind("upper", (end ?? start) + "*1");
        var lower = scope.Bind("lower", end is null ? upper : start + "*1");
        var data = scope.Bind("data", sample);
        var mass = scope.Bind("mass", probabilities);
        var valid = scope.Bind("valid", $"({AggregateNumericEligibility(data)})*({AggregateNumericEligibility(mass)})");
        var bad = scope.Bind("bad", $"IFERROR(({valid}=0)+(--{mass}<0)+(--{mass}>1)>0,TRUE)");
        var first = scope.Bind("first", $"_xlfn.IFNA(MATCH(TRUE,{bad},0),0)");
        var total = scope.Bind("total", $"SUMPRODUCT(IFERROR(--{mass},0))");

        // Calc examines the upper bound before the lower bound. Within the first
        // invalid pair it rejects nonvalues before fetching the weight, then the value.
        var firstWeight = $"INDEX({mass},{first},1)";
        var firstValue = $"INDEX({data},{first},1)";
        var error = $"IF(OR({Missing(firstWeight)},{Missing(firstValue)}),#VALUE!,IF(ISERROR({firstWeight}),{firstWeight},IF(ISERROR({firstValue}),{firstValue},#VALUE!)))";
        var wrongShape = $"OR(ROWS({data})<>ROWS({mass}),COLUMNS({data})<>1,COLUMNS({mass})<>1)";
        var from = Within($"MIN({lower},{upper})", ">");
        var to = Within($"MAX({lower},{upper})", "<");
        var reduction = $"SUMPRODUCT(--{mass},{from},{to})";
        var result = $"IF({wrongShape},NA(),IF({first}>0,{error},IF(ABS({total}-1)>0.0000001,#VALUE!,{reduction})))";
        if (end is not null) { result = $"IF(ISERROR({lower}),{lower},{result})"; }
        var excel = scope.Finish($"IF(ISERROR({upper}),{upper},{result})", logical: false, out _);
        var calc = end is null ? $"PROB({sample},{probabilities},{start})" : $"PROB({sample},{probabilities},{start},{end})";
        var expression = $"IF({NativeBaseSupportsWideValues},{calc},{excel})";
        CheckNesting(expression, call.Name);
        context.Unsupported("PROB retains editable probability ranges. Excel uses #VALUE! for Calc's invalid range-entry error (Err:502), and probability sums use the editor's arithmetic near the acceptance limit.");
        requiresSingleCellArray = true;
        return expression;

        bool IsLimit((int Start, int End) argument) => IsDirectLocalFormulaCell(argument) || TrySignedNumericLiteral(argument, out _);

        static string Missing(string cell) => $"NOT(OR(ISNUMBER({cell}),ISLOGICAL({cell}),ISERROR({cell})))";

        // Excel's ordinary comparison treats nearby floats as equal. Compare
        // the signed difference only there, so opposite large values never overflow.
        string Within(string bound, string comparison)
            => $"--IF(--{data}={bound},SIGN(STANDARDIZE(--{data},{bound},1)){comparison}=0,--{data}{comparison}{bound})";
    }
}
