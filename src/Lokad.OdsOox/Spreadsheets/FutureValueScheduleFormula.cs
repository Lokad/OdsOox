namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileFutureValueSchedule(MappedCall call)
    {
        if (call.Arguments.Count != 2) { Invalid(); }
        var principal = call.Arguments[0];
        var schedule = call.Arguments[1];
        if (!ScalarArgument(call, principal) || !CheckSingleWorksheetAreas(call, call.Name)) { return null; }

        var (start, end) = Unwrap(schedule);
        var token = end == start + 1 ? tokens[start] : default;
        var selection = token.CashFlowSelection;
        var sequence = token.ExplicitRange || token.ConstantArray;
        var intersection = end == start + 3 && tokens[start + 1].Text == " "
            && tokens[start].Area is { } first && tokens[start + 2].Area is { } second
            && SameWorksheet(first) && SameWorksheet(second);
        var projection = selection is not null || intersection;
        if (selection is { SingleWorksheet: false })
        { return UnsupportedReference("FVSCHEDULE has no qualified mapping for an INDEX selection spanning multiple worksheets."); }
        if (token.PeriodicCashFlow == CashFlowKind.Named)
        { return UnsupportedReference("FVSCHEDULE cannot distinguish a named scalar from a named one-cell schedule area."); }
        if (token.Area is { } area && CashFlowAreaSize(area) > 1_048_576)
        { return UnsupportedReference("FVSCHEDULE has no qualified mapping for an explicit schedule with more than 1048576 cells."); }
        if (!sequence && !projection)
        {
            for (var index = start; index < end; index++)
            {
                var part = tokens[index];
                if (part.Text is ":" or " " || part.ExplicitRange || part.ConstantArray || part.Area is { } range && !IsSingleCell(range)
                    || part.Text.StartsWith("INDEX(", StringComparison.Ordinal))
                { return UnsupportedReference("FVSCHEDULE cannot preserve implicit intersection of a computed schedule with an unreduced area."); }
            }
        }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.fs_", nested), nested);
        var rawPrincipal = BindOperand("p", principal);
        var amount = BindCalcNumberWithBlankCells(scope, "p", rawPrincipal);
        var (raw, isSequence, selectionError) = selection is not null ? BindScheduleSelection(scope, selection)
            : intersection ? BindIntersection()
            : (BindOperand("s", schedule), sequence ? "TRUE()" : "FALSE()", null);
        var scalar = sequence ? "0" : BindCalcNumberWithBlankCells(scope, "s", raw);
        var rates = scalar;
        var scheduleError = scalar;
        if (sequence || projection)
        {
            var numbers = DatedCashFlowNumbers(raw);
            var invalidArea = $"IF(SUMPRODUCT(--ISERROR({raw}))>0,#VALUE!,0)";
            rates = scope.Bind("rates", projection ? $"IF({isSequence},{numbers},{scalar})" : numbers);
            scheduleError = scope.Bind("error", projection ? $"IF({isSequence},{invalidArea},{scalar})" : invalidArea);
        }

        var growth = BindCompoundedGrowth(scope, amount, rates);
        var result = $"IF(ISERROR({scheduleError}),{scheduleError},IF(ISERROR({amount}),{amount},IFERROR({growth},#VALUE!)))";
        if (selectionError is not null) { result = $"IF(ISERROR({selectionError}),{selectionError},{result})"; }
        else if (intersection)
        { result = $"IF(IF({isSequence},FALSE(),ISERROR({raw})),{raw},{result})"; }
        else if (!sequence && start < end) { result = PreserveEagerOperandError(schedule, raw, result, null); }
        if (principal.Start < principal.End) { result = PreserveEagerOperandError(principal, rawPrincipal, result, null); }
        return FinishCashFlowFormula(call, scope, result);

        string BindOperand(string name, (int Start, int End) argument) => argument.Start == argument.End
            ? scope.Bind(name + "raw", "#VALUE!") : BindCalcScalarOperand(scope, name, argument);

        (string Raw, string Sequence, string? Error) BindIntersection()
        {
            var reference = scope.Bind("inter", $"({Argument(schedule)})");
            var multiple = scope.Bind("seq", $"IFERROR(ROWS({reference})*COLUMNS({reference})>1,FALSE())");
            return (reference, multiple, null);
        }
    }

    private static (string Raw, string Sequence, string Error) BindScheduleSelection(LetScope scope, PeriodicSelection selection)
    {
        var table = scope.Bind("table", selection.Area);
        var rows = scope.Bind("rows", $"IFERROR(ROWS({table}),1)");
        var columns = scope.Bind("cols", $"IFERROR(COLUMNS({table}),1)");
        var row = scope.Bind("row", $"TRUNC({selection.Selectors[0]})");
        var column = scope.Bind("col", $"TRUNC({selection.Selectors[1]})");
        // Calc treats the omitted second selector on a one-row area as a vector index.
        var selectedRow = selection.ColumnOmitted ? scope.Bind("vrow", $"IF({rows}=1,IF({row}<0,{row},1),{row})") : row;
        var selectedColumn = selection.ColumnOmitted ? scope.Bind("vcol", $"IF({rows}=1,{row},{column})") : column;
        var rowArgument = $"IF({rows}=1,1,{selectedRow})";
        var columnArgument = $"IF({columns}=1,1,{selectedColumn})";
        var raw = scope.Bind("sraw", $"INDEX({table},{rowArgument},{columnArgument})");
        var size = $"IF({selectedRow}=0,{rows},1)*IF({selectedColumn}=0,{columns},1)";
        var multiple = scope.Bind("seq", $"IFERROR({size}>1,FALSE())");
        var outside = $"OR({selectedRow}>{rows},{selectedColumn}>{columns})";
        // A native out-of-range INDEX carries #REF! through Calc's XLSX import.
        var error = scope.Bind("selerr", $"IF(ISERROR({column}),{column},IF(ISERROR({row}),{row},"
            + $"IF(OR({selectedRow}<0,{selectedColumn}<0),#VALUE!,IF({outside},INDEX({{0}},2,1),0))))");
        return (raw, multiple, error);
    }

    private static string BindCompoundedGrowth(LetScope scope, string principal, string rates)
    {
        var factors = scope.Bind("factors", $"STANDARDIZE(1,-{rates},1)");
        // Sum logarithms to retain aggregate growth when intermediate products
        // exceed binary64 or individual rates round away when added to one.
        var logarithms = $"IF(ABS({rates})<1E-4,{rates}*({LogOnePlusRatioSeries(rates)}),LN(IF({factors}=0,1,ABS({factors}))))";
        var exponent = scope.Bind("log", $"SUMPRODUCT({logarithms})");
        var sign = scope.Bind("sign", $"1-2*MOD(SUMPRODUCT(--(SIGN({factors})<0)),2)");
        var change = $"{principal}*({exponent}*({ExpMinusOneRatioSeries(exponent)}))";
        var scaled = BindScaledAnnuityGrowth(scope, "growth", principal, "1", "1", exponent);
        var value = $"IF(ABS({exponent})<1E-4,STANDARDIZE({principal},-({change}),1),{scaled})";
        return $"IF(OR({principal}=0,SUMPRODUCT(--(SIGN({factors})=0))>0),0,{sign}*({value}))";
    }
}
