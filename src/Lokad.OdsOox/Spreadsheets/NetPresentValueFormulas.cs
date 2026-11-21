namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileXnpv(MappedCall call)
    {
        RequireArguments(call, 3);
        if (!ScalarArgument(call, call.Arguments[0]) || !CheckSingleWorksheetAreas(call, "XNPV")) { return null; }

        // The outer SUMPRODUCT keeps the bindings in array evaluation. Keep
        // this scope intact when another translated function consumes it.
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.xnpv.", InLetComposition()), nested: false);
        var rate = BindCalcScalarNumber(scope, "r", call.Arguments[0], emptyTextIsZero: false);
        var values = scope.Bind("v", Argument(call.Arguments[1]), GeneratedLetOperand(call.Arguments[1]));
        var dates = scope.Bind("d", Argument(call.Arguments[2]), GeneratedLetOperand(call.Arguments[2]));
        var rows = scope.Bind("vr", $"ROWS({values})");
        var columns = scope.Bind("vc", $"COLUMNS({values})");
        var dateRows = scope.Bind("dr", $"ROWS({dates})");
        var dateColumns = scope.Bind("dc", $"COLUMNS({dates})");
        var sameShape = scope.Bind("same", $"AND({rows}={dateRows},{columns}={dateColumns})");
        var wholeDays = scope.Bind("days", $"TRUNC({NumericSequence(dates)})");

        // Align equal-length sequences in row order without building a widened
        // row or taller column. INDEX needs numeric arrays for both coordinates.
        var position = scope.Bind("pos", $"IF({sameShape},0,_xlfn.SEQUENCE({rows},{columns},0))");
        var dateRow = $"N(IF(1,QUOTIENT({position},{dateColumns})+1))";
        var dateColumn = $"N(IF(1,MOD({position},{dateColumns})+1))";
        var paired = scope.Bind("paired", $"IF({sameShape},{wholeDays},INDEX({wholeDays},{dateRow},{dateColumn}))");
        var years = scope.Bind("years", $"({paired}-INDEX({wholeDays},1,1))/365");

        var count = $"{rows}*{columns}";
        var outside = $"OR({count}<2,{count}<>{dateRows}*{dateColumns})";
        // The first payment is undiscounted even at a rate of minus one.
        var sum = $"SUMPRODUCT({NumericSequence(values)}/IF({years}=0,1,POWER(1+{rate},{years})))";
        var result = $"IF(ISERROR({rate}),{rate},IFERROR(IF({outside},#VALUE!,{sum}),#VALUE!))";
        var expression = $"SUMPRODUCT({scope.Finish(call, result)})";
        CheckNesting(expression, "XNPV");
        // Excel otherwise applies implicit intersection to arrays bound inside LET.
        arrayFormula = true;
        return expression;

        static string NumericSequence(string data) => $"IF(ISTEXT({data}),0,{data}*1)";
    }
}
