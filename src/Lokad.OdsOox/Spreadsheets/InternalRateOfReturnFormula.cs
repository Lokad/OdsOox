namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string FutureValueAreaDiagnostic = "FV requires scalar arguments. Explicit areas have no qualified mapping.";

    private bool RegisterFutureValueIrrRange(MappedCall? call, ReferenceEnd first, ReferenceEnd last)
    {
        if (call is not { Name: "IRR", Opening: 1, Arguments.Count: 0 }
            || frames.Count != 3 || frames[2].Start != tokens.Count
            || frames[1].Mapped is not { Name: "FV", Opening: 0, Arguments.Count: 0 } futureValue
            || first is not { Sheet: null, Shape: 0 } || last is not { Sheet: null, Shape: 0 }
            || first.Column != last.Column || first.Row >= last.Row
            || !IsCalcWorksheetFormula())
        { return false; }
        call.HasFutureValueIrr = futureValue.HasFutureValueIrr = true;
        return true;
    }

    private bool IsDirectLocalFinanceCell((int Start, int End) argument)
        => argument.End == argument.Start + 1 && tokens[argument.Start] is
            { AuthoredReference: true, ScalarCell: true, ContainsAbsentWorksheet: false, Area.First.Sheet: null, Area.Last.Sheet: null }
            && !tokens[argument.Start].Text.Contains('!');

    private static string PreserveFinanceReference(string reference, string value)
        => $"IF(IFERROR(ISREF({reference}),FALSE()),{value},{ReferenceErrorFormula})";

    private string? CompileIrr(MappedCall call)
    {
        if (call.Arguments.Count is not (1 or 2)) { Invalid(); }
        if (call.HasFutureValueIrr
            && (call.Arguments is not [var cashFlows, var authoredGuess]
                || cashFlows.End != cashFlows.Start + 1
                || tokens[cashFlows.Start] is not { AuthoredReference: true, ExplicitRange: true, Area: not null }
                || !IsDirectLocalFinanceCell(authoredGuess)))
        { return UnsupportedReference(FutureValueAreaDiagnostic); }
        if (call.Arguments.Count == 2 && !ScalarArgument(call, call.Arguments[1]) || !CheckSingleWorksheetAreas(call, "IRR"))
        { return null; }
        if (ReadPeriodicReturnInput(call) is not { } input) { return null; }

        var scope = call.HasFutureValueIrr ? new LetScope("", nested: true, NextVariableBalanceBinding)
            : new LetScope(CalendarPrefix(call, "_xlpm.i_", InLetComposition()), nested: false);
        var guess = call.Arguments.Count == 1 ? "0.1" : call.Arguments[1].Start == call.Arguments[1].End ? "0"
            : BindCalcScalarNumber(scope, "g", call.Arguments[1], emptyTextIsZero: false);
        if (!input.IsSequence)
        {
            var scalar = scope.Bind("v", input.Expression, GeneratedLetOperand(call.Arguments[0]));
            var wrongType = $"IF(ISERROR({guess}),{guess},#VALUE!)";
            var result = input.IsSingleCell ? wrongType : $"IF(ISERROR({scalar}),{scalar},{wrongType})";
            return FinishCashFlowFormula(call, scope, result);
        }

        var flows = BindPeriodicReturnCashFlows(scope, input);
        var amounts = flows.Amounts;
        var ordinal = flows.Ordinals;
        var derivative = scope.Bind("d", $"-{ordinal}*{amounts}");
        var offset = scope.Bind("o", $"{ordinal}+1");
        var epsilon = scope.Bind("tol", "1E-7");
        var current = scope.Bind("y0_", $"IF({guess}=-1,0.1,{guess})");
        var delta = "1";

        // Expand Calc's twenty Newton steps through LET so consumers can recalculate
        // without higher-order functions or workbook-wide circular iteration.
        for (var step = 1; step <= 20; step++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var suffix = Dimension(step) + "_";
            var basis = scope.Bind("b" + suffix, $"1+{current}");
            var update = $"{current}-SUM({amounts}/POWER({basis},{ordinal}))/SUM({derivative}/POWER({basis},{offset}))";
            var next = scope.Bind("y" + suffix, $"IF({delta}>{epsilon},{update},IF({delta}<{epsilon},{current},#NUM!))");
            delta = scope.Bind("q" + suffix, $"ABS({next}-{current})");
            current = next;
        }

        var solution = $"IF({delta}<{epsilon},IF(AND({guess}=0,ABS({current})<{epsilon}),0,{current}),#NUM!)";
        var solve = $"IF({flows.Count}<2,#NUM!,IFERROR({solution},#NUM!))";
        if (input.IsNamed && flows.SelectionSize is null) { solve = $"IF({flows.InputSize}=1,#VALUE!,{solve})"; }
        var evaluated = $"IF(ISERROR({flows.DataError}),{flows.DataError},{solve})";
        if (flows.SelectionSize is { } selected) { evaluated = $"IF({selected}=1,#VALUE!,{evaluated})"; }
        evaluated = $"IF(ISERROR({guess}),{guess},{evaluated})";
        if (flows.SelectionError is { } selectionError) { evaluated = $"IF(ISERROR({selectionError}),{selectionError},{evaluated})"; }
        if (call.HasFutureValueIrr)
        {
            // Calc retains its native non-convergence and broken-range errors.
            var guessReference = Argument(call.Arguments[1]);
            var native = PreserveFinanceReference(guessReference, NativeCall("IRR", [input.Expression, guessReference]));
            evaluated = $"IF({CalcRegexAvailable},{native},{evaluated})";
        }
        return FinishCashFlowFormula(call, scope, evaluated);
    }

    private sealed record PeriodicReturnInput(string Expression, PeriodicSelection? Selection, bool IsNamed, bool IsSequence, bool IsSingleCell);
    private sealed record PeriodicReturnCashFlows(string Amounts, string Ordinals, string Count, string InputSize, string DataError,
        string? SelectionError, string? SelectionSize);

    private PeriodicReturnInput? ReadPeriodicReturnInput(MappedCall call)
    {
        var (start, end) = Unwrap(call.Arguments[0]);
        var token = end == start + 1 ? tokens[start] : default;
        var named = token.PeriodicCashFlow == CashFlowKind.Named;
        var selection = token.CashFlowSelection;
        var sequence = token.ExplicitRange || token.ConstantArray || named || selection is not null;
        if (selection is { SingleWorksheet: false })
        { return Reject($"{call.Name} has no qualified mapping for an INDEX selection spanning multiple worksheets."); }
        if (token.Area is { } area && CashFlowAreaSize(area) > 1_048_576)
        { return Reject($"{call.Name} cannot compact an explicit cash-flow area with more than 1048576 cells."); }
        if (!sequence)
        {
            for (var i = start; i < end; i++)
            {
                if (tokens[i].Text is ":" or " " || tokens[i].Area is { } unreduced && !IsSingleCell(unreduced))
                { return Reject($"{call.Name} cannot preserve implicit intersection of a computed cash flow with an unreduced area."); }
                if (call.Name == "MIRR" && tokens[i].ConstantArray) { sequence = true; }
            }
        }

        return new(start == end ? "0" : Argument(call.Arguments[0]), selection, named, sequence, token.Area is not null);

        PeriodicReturnInput? Reject(string message)
        {
            context.Unsupported(message);
            return null;
        }
    }

    private static PeriodicReturnCashFlows BindPeriodicReturnCashFlows(LetScope scope, PeriodicReturnInput input)
    {
        var selection = input.Selection;
        string? selectionError = null, selectionSize = null;
        if (selection is not null)
        {
            var table = scope.Bind("tbl", selection.Area);
            var tableRows = scope.Bind("tr", $"IFERROR(ROWS({table}),1)");
            var tableColumns = scope.Bind("tc", $"IFERROR(COLUMNS({table}),1)");
            var row = scope.Bind("sr", $"TRUNC({selection.Selectors[0]})");
            var column = scope.Bind("sc", $"TRUNC({selection.Selectors[1]})");
            selectionError = scope.Bind("se", $"IF(OR({row}<0,{column}<0),#VALUE!,IF(OR({row}>{tableRows},{column}>{tableColumns}),INDEX({table},{row},{column}),0))");
            selectionSize = scope.Bind("sn", $"IF({row}=0,{tableRows},1)*IF({column}=0,{tableColumns},1)");
            // After projection Calc can reject zero on a singleton axis.
            selection = new(table, [$"IF({tableRows}=1,1,{row})", $"IF({tableColumns}=1,1,{column})"], true, selection.ColumnOmitted);
        }

        var (raw, mask) = BindCashFlowInput(input.Expression, selection, scope.Bind);
        var rows = scope.Bind("nr", $"IFERROR(ROWS({raw}),1)");
        var columns = scope.Bind("nc", $"IFERROR(COLUMNS({raw}),1)");
        var size = scope.Bind("n", $"{rows}*{columns}");
        var vector = scope.Bind("line", $"OR({rows}=1,{columns}=1)");
        // Calc traverses both ranges and matrices by column for IRR and MIRR.
        var rank = scope.Bind("p", $"_xlfn.SEQUENCE({size},1,0)");
        var coordinates = CashFlowCoordinates(rank, rows, columns, columnOrder: true, vector: true);
        var linear = scope.Bind("z", $"IF({vector},{raw},INDEX({raw},{coordinates}))");
        var kept = scope.Bind("k", $"IF({vector},{mask},INDEX({mask},{coordinates}))>0");
        var error = scope.Bind("e", $"SUMPRODUCT(IF(ISERROR({linear}),{linear},0))");
        var count = scope.Bind("l", $"SUMPRODUCT({mask})");
        var amounts = scope.Bind("f", $"_xlfn._xlws.FILTER(IF({kept},{linear}*1,0),{kept},0)");
        var ordinal = scope.Bind("i", $"_xlfn.SEQUENCE(ROWS({amounts}),COLUMNS({amounts}),0)");
        return new(amounts, ordinal, count, size, error, selectionError, selectionSize);
    }

    private static bool IsCashFlowProjection(MappedCall? call)
        => call is { Name: "IRR" or "MIRR", Arguments.Count: 0 } or { Name: "FVSCHEDULE", Arguments.Count: 1 };

    private bool InCashFlowIndexSource(MappedCall call)
    {
        if (call is not { Name: "INDEX", Arguments.Count: 0 }) { return false; }
        for (var i = frames.Count - 2; i > 0; i--)
        {
            if (frames[i].Function) { return IsCashFlowProjection(frames[i].Mapped); }
        }
        return false;
    }
}
