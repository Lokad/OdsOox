namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private bool ConditionalMirrHasArea(MappedCall conditional)
    {
        if (InnermostMappedCall() is not { Name: "MIRR", Arguments.Count: 0 }) { return false; }
        var firstBranch = conditional.Name == "IF" ? 1 : 0;
        foreach (var (start, end) in conditional.Arguments.Skip(firstBranch))
        {
            for (var i = start; i < end; i++)
            {
                if (tokens[i].Area is { } area && !IsSingleCell(area)) { return true; }
            }
        }
        return false;
    }

    private string? CompileMirr(MappedCall call)
    {
        if (call.Arguments.Count != 3) { Invalid(); }
        if (!ScalarArgument(call, call.Arguments[1]) || !ScalarArgument(call, call.Arguments[2]) || !CheckSingleWorksheetAreas(call, "MIRR"))
        { return null; }
        if (ReadPeriodicReturnInput(call) is not { } input) { return null; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.mi_", nested), nested);
        var finance = Basis(1, "fi");
        var reinvest = Basis(2, "re");
        if (!input.IsSequence)
        {
            var raw = scope.Bind("v", input.Expression, GeneratedLetOperand(call.Arguments[0]));
            var wrongType = WithRateErrors("#VALUE!");
            var scalar = input.IsSingleCell ? wrongType : $"IF(ISERROR({raw}),{raw},{wrongType})";
            return FinishCashFlowFormula(call, scope, scalar);
        }

        var flows = BindPeriodicReturnCashFlows(scope, input);
        var amounts = flows.Amounts;
        var period = flows.Ordinals;
        var last = scope.Bind("last", $"{flows.Count}-1");
        var negative = scope.Bind("neg", $"{amounts}<0");
        var positive = scope.Bind("pos", $"{amounts}>0");
        var present = scope.Bind("pv", $"SUM(IF({negative},{amounts}*IF({period}=0,1,POWER({finance},-{period})),0))");
        var term = scope.Bind("term", $"{last}-{period}");
        var future = scope.Bind("fv", $"SUM(IF({positive},{amounts}*IF({term}=0,1,POWER({reinvest},{term})),0))");
        var ratio = scope.Bind("ratio", $"-{future}/{present}");
        // Calc discounts receipts before compounding them. A receipt after period
        // zero at a -100% reinvestment rate has an undefined discounted value.
        var singular = $"AND({reinvest}=0,SUMPRODUCT(--{positive},--({period}>0))>0)";
        // Calc's MIRR rejects negative ratios with fractional exponents, even
        // where the consumer's POWER accepts a signed root.
        var root = $"IF(OR({singular},AND({ratio}<0,{last}>1)),#NUM!,POWER({ratio},1/{last})-1)";
        var solve = $"IF(OR(MIN({amounts})>=0,MAX({amounts})<=0),#VALUE!,IFERROR({root},#NUM!))";
        // A formula error in a payment stays an error. In Calc a range iterator can
        // repeat the previous amount when it encounters an error cell.
        var evaluated = $"IF(ISERROR({flows.DataError}),{flows.DataError},{solve})";
        if (flows.SelectionSize is { } selected) { evaluated = $"IF({selected}=1,#VALUE!,{evaluated})"; }
        evaluated = WithRateErrors(evaluated);
        if (flows.SelectionError is { } selectionError) { evaluated = $"IF(ISERROR({selectionError}),{selectionError},{evaluated})"; }
        return FinishCashFlowFormula(call, scope, evaluated);

        string Basis(int index, string stem)
        {
            var argument = call.Arguments[index];
            if (argument.Start == argument.End) { return "1"; }
            var rate = BindCalcScalarNumber(scope, stem, argument, emptyTextIsZero: false);
            return scope.Bind(stem + "base", "1+" + rate);
        }

        string WithRateErrors(string value)
            => $"IF(ISERROR({finance}),{finance},IF(ISERROR({reinvest}),{reinvest},{value}))";
    }
}
