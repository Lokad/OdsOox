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
        var cashFlows = BindDatedCashFlows(scope, call.Arguments[1], call.Arguments[2], iterative: false);
        // The first payment is undiscounted even at a rate of minus one.
        var years = cashFlows.Years;
        var sum = $"SUMPRODUCT({DatedCashFlowNumbers(cashFlows.Values)}/IF({years}=0,1,POWER(1+{rate},{years})))";
        var result = $"IF(ISERROR({rate}),{rate},IFERROR(IF({cashFlows.InvalidShape},#VALUE!,{sum}),#VALUE!))";
        return FinishDatedCashFlowFormula(call, scope, result);
    }

    private sealed record DatedCashFlows(string Values, string Positions, string Days, string Years, string InvalidShape);

    private DatedCashFlows BindDatedCashFlows(LetScope scope, (int Start, int End) paymentsArgument,
        (int Start, int End) datesArgument, bool iterative)
    {
        var values = scope.Bind("v", Argument(paymentsArgument), GeneratedLetOperand(paymentsArgument));
        var dates = scope.Bind("d", Argument(datesArgument), GeneratedLetOperand(datesArgument));
        var rows = scope.Bind("vr", $"ROWS({values})");
        var columns = scope.Bind("vc", $"COLUMNS({values})");
        var dateRows = scope.Bind("dr", $"ROWS({dates})");
        var dateColumns = scope.Bind("dc", $"COLUMNS({dates})");
        var sameShape = scope.Bind("same", $"AND({rows}={dateRows},{columns}={dateColumns})");
        var wholeDays = scope.Bind("days", $"TRUNC({DatedCashFlowNumbers(dates)})");
        if (iterative)
        {
            // The Calc add-in accepts signed 32-bit date serials; its Windows adapter
            // supplies zero when truncation produces a value outside that range.
            wholeDays = scope.Bind("serial", $"IF(({wholeDays}<-2147483648)+({wholeDays}>2147483647),0,{wholeDays})");
        }

        // Align equal-length sequences in row order without building a widened
        // row or taller column. INDEX needs numeric arrays for both coordinates.
        var sequence = $"_xlfn.SEQUENCE({rows},{columns},0)";
        var position = scope.Bind("pos", iterative ? sequence : $"IF({sameShape},0,{sequence})");
        var coordinate = CashFlowCoordinates(position, dateRows, dateColumns, columnOrder: false, vector: true);
        var paired = scope.Bind("paired", $"IF({sameShape},{wholeDays},INDEX({wholeDays},{coordinate}))");
        var years = scope.Bind("years", $"({paired}-INDEX({wholeDays},1,1))/365");

        var count = $"{rows}*{columns}";
        var outside = $"OR({count}<2,{count}<>{dateRows}*{dateColumns})";
        return new(values, position, paired, years, outside);
    }

    private string FinishDatedCashFlowFormula(MappedCall call, LetScope scope, string result)
    {
        var expression = $"SUMPRODUCT({scope.Finish(call, result)})";
        CheckNesting(expression, call.Name);
        // Excel otherwise applies implicit intersection to arrays bound inside LET.
        arrayFormula = true;
        return expression;
    }

    private static string DatedCashFlowNumbers(string data) => $"IF(ISTEXT({data}),0,{data}*1)";

    private enum CashFlowKind { Scalar, Reference, Matrix, Named }
    private sealed record PeriodicSelection(string Area, IReadOnlyList<string> Selectors, bool SingleWorksheet);

    private string? CompileNpv(MappedCall call)
    {
        if (call.Arguments.Count < 2 || call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        if (!ScalarArgument(call, call.Arguments[0]) || !CheckSingleWorksheetAreas(call, "NPV")) { return null; }

        var scope = new LetScope(CalendarPrefix(call, "_xlpm.n.", InLetComposition()), nested: false);
        var rate = BindCalcScalarNumber(scope, "r", call.Arguments[0], emptyTextIsZero: false);
        var basis = scope.Bind("b", "1+" + rate);
        var magnitude = scope.Bind("ab", "ABS(" + basis + ")");
        List<string> terms = [], errors = [], scalars = [];
        var periods = "0";
        var index = 0;
        foreach (var argument in call.Arguments.Skip(1))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var (start, end) = Unwrap(argument);
            var kind = CashFlowKind.Scalar;
            FormulaArea? area = null;
            PeriodicSelection? selection = null;
            if (end == start + 1)
            {
                var token = tokens[start];
                area = token.Area;
                selection = token.CashFlowSelection;
                kind = area is not null || selection is not null ? CashFlowKind.Reference
                    : token.ConstantArray ? CashFlowKind.Matrix : token.PeriodicCashFlow;
            }
            if (kind == CashFlowKind.Scalar)
            {
                for (var tokenIndex = start; tokenIndex < end; tokenIndex++)
                {
                    var token = tokens[tokenIndex];
                    if (token.Text is ":" or " " || token.Area is { } unreduced && !IsSingleCell(unreduced))
                    { return UnsupportedReference("NPV cannot preserve implicit intersection of a computed cash flow with an unreduced area."); }
                }
                scalars.Add(start == end ? "0" : TokenText((start, end)));
                continue;
            }
            FlushScalars();
            if (selection is { SingleWorksheet: false })
            { return UnsupportedReference("NPV has no qualified mapping for an INDEX selection spanning multiple worksheets."); }
            if (area is not null && CashFlowAreaSize(area) > 1_048_576)
            { return UnsupportedReference("NPV cannot compact an explicit cash-flow area with more than 1048576 cells."); }
            BindCashFlows(Argument(argument), kind, selection);
        }
        FlushScalars();

        var values = NativeCall("SUM", terms);
        var error = scope.Bind("err", NativeCall("SUM", errors));
        var result = $"IF(ISERROR({rate}),{rate},IF(ISERROR({error}),{error},"
            + $"IF(AND({basis}=0,{periods}>0),#NUM!,{values})))";
        var formula = $"SUMPRODUCT({scope.Finish(call, result)})";
        CheckNesting(formula, "NPV");
        arrayFormula = true;
        return formula;

        void FlushScalars()
        {
            if (scalars.Count == 0) { return; }
            BindCashFlows(scalars.Count == 1 ? scalars[0] : FutureCall("HSTACK", scalars), CashFlowKind.Scalar, null);
            scalars.Clear();
        }

        void BindCashFlows(string expression, CashFlowKind kind, PeriodicSelection? selection)
        {
            var suffix = Dimension(++index);
            string Bind(string stem, string value) => scope.Bind(stem + suffix, value);
            var (raw, mask) = BindCashFlowInput(expression, selection, Bind);
            var rows = Bind("r", $"IFERROR(ROWS({raw}),1)");
            var columns = Bind("c", $"IFERROR(COLUMNS({raw}),1)");
            var size = Bind("n", $"{rows}*{columns}");
            var reference = kind == CashFlowKind.Named ? Bind("ref", $"ISREF({raw})") : kind == CashFlowKind.Reference ? "TRUE()" : "FALSE()";
            var columnOrder = kind == CashFlowKind.Matrix;
            var position = Bind("p", columnOrder
                ? $"_xlfn.SEQUENCE({rows},1,0)+{rows}*_xlfn.SEQUENCE(1,{columns},0)"
                : $"_xlfn.SEQUENCE({rows},{columns},0)");
            var count = Bind("k", $"SUMPRODUCT({mask})");
            var firstInvalid = Bind("i", $"MIN(IF(ISERROR({raw})+IF({reference},0,1-{mask}),{position},{size}))");
            var invalid = Bind("e", $"IF({firstInvalid}={size},0,INDEX({raw},{CashFlowCoordinates(firstInvalid, rows, columns, columnOrder, vector: false)}))");
            errors.Add(Bind("x", $"IF(ISERROR({invalid}),{invalid},IF({firstInvalid}={size},0,#VALUE!))"));

            if (kind is CashFlowKind.Scalar or CashFlowKind.Matrix)
            {
                var exponent = $"({periods}+({position}+1))";
                terms.Add($"SUMPRODUCT(IF({mask},{Discount(raw, exponent)},0))");
            }
            else
            {
                // FILTER compacts the accepted entries on one axis. Avoid converting a
                // singleton reference into a filtered array, which Calc imports differently.
                var coordinate = CashFlowCoordinates($"_xlfn.SEQUENCE({size},1,0)", rows, columns, columnOrder: false, vector: true);
                var linear = Bind("l", $"IF(OR({rows}=1,{columns}=1),{raw},INDEX({raw},{coordinate}))");
                var keep = Bind("f", $"IF(OR({rows}=1,{columns}=1),{mask},INDEX({mask},{coordinate}))>0");
                var compact = Bind("d", $"_xlfn._xlws.FILTER(IF({keep},{linear}*1,0),{keep},0)");
                var exponent = $"({periods}+_xlfn.SEQUENCE(ROWS({compact}),COLUMNS({compact})))";
                var singleton = Discount(raw, $"({periods}+1)");
                terms.Add($"IF({count}=0,0,IF({size}=1,{singleton},SUMPRODUCT({Discount(compact, exponent)})))");
            }
            periods = Bind("s", periods + "+" + count);
        }

        string Discount(string amounts, string exponent)
        {
            var sign = $"IF({basis}<0,1-2*MOD({exponent},2),1)";
            var value = $"({amounts}*{sign})";
            return $"IF({magnitude}>1,{value}*POWER({magnitude},-{exponent}),IFERROR({value}/POWER({magnitude},{exponent}),#NUM!))";
        }

    }

    private PeriodicSelection? ReadCashFlowSelection(MappedCall call, bool periodicReturn)
    {
        if (call.Arguments.Count is not (2 or 3)) { return null; }
        var (start, end) = Unwrap(call.Arguments[0]);
        if (end != start + 1) { return null; }
        var token = tokens[start];
        if (token.Area is null && !(periodicReturn && (token.ConstantArray || token.PeriodicCashFlow == CashFlowKind.Named)))
        { return null; }
        IReadOnlyList<string> selectors = periodicReturn ? [IndexAxis(1), IndexAxis(2)] : call.Arguments.Skip(1).Select(Argument).ToArray();
        return new(Argument(call.Arguments[0]), selectors, token.Area is not { } area || SameWorksheet(area));

        string IndexAxis(int index) => index >= call.Arguments.Count || call.Arguments[index].Start == call.Arguments[index].End
            ? "0" : Argument(call.Arguments[index]);
    }

    private static (string Raw, string Mask) BindCashFlowInput(string expression, PeriodicSelection? selection,
        Func<string, string, string> bind)
    {
        if (selection is null)
        {
            var raw = bind("v", expression);
            return (raw, bind("m", CashFlowPresence(raw)));
        }

        // Select the presence flag separately so a skipped cell cannot become a paid zero.
        var area = bind("a", selection.Area);
        var present = bind("m0", CashFlowPresence(area));
        var selectors = string.Join(',', selection.Selectors);
        var selected = bind("v", $"INDEX(IF({present},{area}*1,IF(ISERROR({area}),{area},0)),{selectors})");
        var mask = bind("m", $"IFERROR(INDEX({present},{selectors}),0)");
        return (selected, mask);
    }

    private static string CashFlowPresence(string data) => $"--((ISNUMBER({data})+ISLOGICAL({data}))>0)";

    private static long CashFlowAreaSize(FormulaArea area)
    {
        var rows = area.First.Shape == 1 ? 1_048_576 : Math.Abs(area.Last.Row - area.First.Row) + 1;
        var columns = area.First.Shape == 2 ? 16_384 : Math.Abs(area.Last.Column - area.First.Column) + 1;
        return (long)rows * columns;
    }

    private static string CashFlowCoordinates(string ordinal, string rows, string columns, bool columnOrder, bool vector)
    {
        var stride = columnOrder ? rows : columns;
        var major = $"QUOTIENT({ordinal},{stride})+1";
        var minor = $"MOD({ordinal},{stride})+1";
        if (vector) { major = $"N(IF(1,{major}))"; minor = $"N(IF(1,{minor}))"; }
        return columnOrder ? minor + "," + major : major + "," + minor;
    }
}
