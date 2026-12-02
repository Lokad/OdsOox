using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string VariableBalanceBindingPrefix = "_xlpm.J";
    private const string VariableBalanceSingleLetters = "ABDEFGHIJKLMNOPQSTUVWXYZ";
    private const string VariableBalanceLeadingLetters = "JKLQSUW";
    // Both readers preserve these distinct, case-insensitive names across XLSX saves.
    private const string CompactVariableBalanceLetters = VariableBalanceSingleLetters + "_"
        + "ΑΒΓΔΕΖΗΘΙΚΛΜΝΞΟΠΡΣΤΥΦΧΨΩАБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ"
        + "ĀĂĄĆĈĊČĎĐĒĔĖĘĚĜĞĠĢĤĦĨĪĬĮĲĴĶĹĻĽĿŁŃŅŇŊŌŎŐŒŔŖŘŚŜ";
    private int variableBalanceBindings;

    private string NextVariableBalanceBinding()
        => VariableBalanceBinding(variableBalanceBindings++);

    private string NextCompactDistributionBinding()
        => CompactDistributionBinding(variableBalanceBindings++);

    private static string CompactDistributionBinding(int index)
        => index < CompactVariableBalanceLetters.Length
            ? LetParameterPrefix + CompactVariableBalanceLetters[index] : VariableBalanceBinding(index);

    private static string VariableBalanceBinding(int index)
    {
        // Short names leave Excel formula space for live arguments. C and R are reserved.
        if (index < VariableBalanceSingleLetters.Length) { return "_xlpm." + VariableBalanceSingleLetters[index]; }
        index -= VariableBalanceSingleLetters.Length;
        if (index < VariableBalanceLeadingLetters.Length * 26)
        {
            return "_xlpm." + VariableBalanceLeadingLetters[index / 26] + (char)('A' + index % 26);
        }
        return VariableBalanceBindingPrefix + "." + XlsxWriter.ColumnName(index + 1);
    }

    private LetProgram CompactVariableBalanceBindings(LetProgram program)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var binding in program.Declarations)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!names.TryAdd(binding.Name, LetParameterPrefix + CompactVariableBalanceLetters[names.Count])) { return program; }
        }
        return RenameLetBindings(program, names);
    }

    private string? CompileVariableBalance(MappedCall call)
    {
        if (call.Arguments.Count is < 5 or > 7) { Invalid(); }
        if (!ScalarArguments(call)) { return null; }

        var scope = new LetScope(VariableBalanceBindingPrefix, nested: true, NextVariableBalanceBinding);
        var values = new string[7];
        List<(int Slot, (int Start, int End) Argument, string Raw, bool Direct, string? SelectionFailure)> supplied = [];
        for (var slot = 0; slot < values.Length; slot++)
        {
            if (slot >= call.Arguments.Count || call.Arguments[slot].Start == call.Arguments[slot].End)
            {
                values[slot] = slot == 5 && slot >= call.Arguments.Count ? "2" : "0";
                continue;
            }
            var argument = call.Arguments[slot];
            var (first, last, signed, _) = UnwrapSignedOperand(argument);
            if (!signed && NumericLogicalLiteral(first, last) is { } logical)
            {
                values[slot] = logical;
                continue;
            }
            if (first + 1 == last && tokens[first] is { Numeric: true, FinanceSelectionFailure: null })
            {
                var literal = Argument(argument);
                values[slot] = signed || literal.Length > 7 ? scope.Bind("literal", literal) : literal;
                continue;
            }
            var (start, end) = Unwrap(argument);
            var direct = end == start + 1 && tokens[start].Area is { } area && IsSingleCell(area);
            string? selectionFailure = null;
            var raw = direct ? Argument(argument) : BindFinanceOperand(scope, "operand", argument, out selectionFailure);
            // Inline a short reference that is cheaper than declaring and using a name twice.
            if (direct && raw.Length > 24) { raw = scope.Bind("reference", raw); }
            supplied.Add((slot, argument, raw, direct, selectionFailure));
        }

        (string Condition, string Value)? coercionError = null;
        if (supplied.Count == 1)
        {
            var (slot, _, raw, direct, _) = supplied[0];
            var number = BindCalcNumberWithBlankCells(scope, "operand", raw, direct);
            values[slot] = number;
            coercionError = ($"ISERROR({number})", number);
        }
        else if (supplied.Count > 0)
        {
            // CHOOSE copies the operand values. Inspect the original references separately
            // so a blank cell supplies zero and a formula returning empty text gives #VALUE!.
            var positions = $"{{{string.Join(';', Enumerable.Range(1, supplied.Count))}}}";
            var flags = string.Join(',', supplied.Select(x => x.Direct ? $"_xlfn.ISFORMULA({x.Raw})"
                : $"IF(ISREF({x.Raw}),_xlfn.ISFORMULA({x.Raw}),TRUE())"));
            var numbers = BindPackedCalcNumbers(scope, positions, string.Join(',', supplied.Select(x => x.Raw)), flags);
            // Calc coerces arguments from right to left.
            var lastError = scope.Bind("lastError", $"MAX(IF(ISERROR({numbers}),{positions},0))");
            coercionError = ($"{lastError}>0", $"INDEX({numbers},{lastError})");
            for (var i = 0; i < supplied.Count; i++)
            {
                values[supplied[i].Slot] = scope.Bind("number", $"INDEX({numbers},{i + 1})");
            }
        }

        var compact = call.HasFinanceIndexProjection;
        var firstFloor = compact ? FixedPeriodFloor(call.Arguments[3]) : null;
        var lastFloor = compact ? FixedPeriodFloor(call.Arguments[4]) : null;
        var result = BindVariableBalance(scope, values[0], values[1], values[2], values[3], values[4], values[5], values[6],
            compact, firstFloor is not null && lastFloor is not null ? (firstFloor, lastFloor) : null);
        if (coercionError is { } error) { result = $"IF({error.Condition},{error.Value},{result})"; }
        for (var i = supplied.Count - 1; i >= 0; i--)
        {
            var (_, argument, raw, direct, selectionFailure) = supplied[i];
            if (!direct) { result = PreserveFinanceOperandError(argument, raw, result, selectionFailure); }
        }

        var expression = compact ? scope.Finish(call, result, CompactVariableBalanceBindings) : scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        // Array conditionals inside the search and interval calculation must evaluate elementwise.
        arrayFormula = true;
        return expression;

        string? FixedPeriodFloor((int Start, int End) argument)
        {
            if (argument.Start == argument.End) { return "0"; }
            // Calc skips decimal approximation for fractions with no more than eleven binary places.
            // Below 10^11 the target's 15-digit literal precision cannot cross the next whole period.
            if (!TrySignedNumericLiteral(argument, out var period) || period < 0 || period >= 1e11
                || period * 2048 != Math.Truncate(period * 2048)) { return null; }
            return ((long)period).ToString(CultureInfo.InvariantCulture);
        }
    }

    private static string BindPackedCalcNumbers(LetScope scope, string positions, string operands, string formulaFlags)
    {
        var raw = scope.Bind("operands", $"CHOOSE({positions},{operands})");
        var packed = scope.Bind("nonblank", $"IF({raw}=\"\",IF(CHOOSE({positions},{formulaFlags}),#VALUE!,0),{raw})");
        return scope.Bind("numbers", BindCalcScalarCoercion(scope, "operands", packed));
    }

    private static string BindVariableBalance(LetScope scope, string cost, string salvage, string requestedLife,
        string start, string end, string factor, string noSwitch, bool compact, (string Start, string End)? fixedFloors)
    {
        const int searchBits = 14;
        const int searchRounds = 4;
        string UseOnce(string name, string expression) => compact ? expression : scope.Bind(name, expression);
        // Short positive integer literals give an exact factor comparison and a normal rate.
        var fixedLife = compact ? ShortPositiveInteger(requestedLife) : null;
        var fixedFactor = compact ? ShortPositiveInteger(factor) : null;
        var fixedCurve = fixedLife is not null && fixedFactor is not null;
        var life = fixedCurve ? requestedLife : scope.Bind("life", $"IF(SIGN({requestedLife})>0,{requestedLife},1)");
        var effectiveFactor = fixedCurve
            ? (fixedFactor <= fixedLife ? factor : life)
            : scope.Bind("factor", $"MIN({factor},{life})");
        var rate = scope.Bind("rate", $"{effectiveFactor}/{life}");
        var fullRate = fixedCurve
            ? (fixedFactor >= fixedLife ? "1" : "0")
            : scope.Bind("fullrate", $"{CompareFinance(factor, life)}>=0");
        var normal = fixedCurve ? "" : scope.Bind("normal", $"{rate}>=POWER(2,-1022)");
        var retention = scope.Bind("retention", $"IF({fullRate},1,STANDARDIZE({life},{effectiveFactor},{life}))");
        var rounding = $"STANDARDIZE({rate},STANDARDIZE(1,{retention},1),1)";
        var logarithm = $"IF({rate}<0.5,STANDARDIZE(LN({retention}),{rounding}/{retention},1),LN({retention}))";
        var logRatio = scope.Bind("logratio", $"IF({fullRate},1,IF({rate}<1E-4,{LogOnePlusRatioSeries($"(-{rate})")},-({logarithm})/{rate}))");
        // Preserve a usable time-rate product even when the per-period rate underflows.
        var divisor = fixedCurve ? "" : "/" + scope.Bind("divisor", $"IF({normal},1,{life})");
        var slope = fixedCurve ? rate : scope.Bind("slope", $"IF({normal},{rate},{effectiveFactor})");
        string Weighted(string time) => $"{time}{divisor}*{slope}";
        string Decay(string time) => $"IFERROR(-{Weighted(time)}*{logRatio},-4096)";

        var needsSwitch = !compact || noSwitch != "1";
        var target = needsSwitch ? BindFinanceLogRatio(scope, cost, $"ABS({salvage})") : "";
        var positive = scope.Bind("positive", $"SIGN({salvage})>0");
        var negative = needsSwitch ? scope.Bind("negative", $"SIGN({salvage})<0") : "";
        var zero = needsSwitch ? scope.Bind("zero", $"SIGN({salvage})=0") : "";
        var (startFloor, endFloor) = fixedFloors ?? BindPeriodFloors();
        var upper = scope.Bind("upper", $"MAX(0,{endFloor}+({CompareFinance(end, endFloor)}>0))");
        var switchAt = needsSwitch ? BindSwitch() : upper;

        // Accumulate the leading fraction, whole periods and the trailing fraction directly.
        // A fourth element carries the opening balance for the straight-line segment.
        var cut = scope.Bind("cut", $"MAX({start},MIN({end},{switchAt}))");
        var last = scope.Bind("last", $"IF({switchAt}>={end},{endFloor},IF({switchAt}<={start},{startFloor},{switchAt}))");
        var head = $"MAX(0,MIN(STANDARDIZE({cut},{start},1),1-STANDARDIZE({start},{startFloor},1)))";
        var tail = $"IF({CompareFinance(last, startFloor)}>0,MAX(0,STANDARDIZE({cut},{last},1)),0)";
        var firstFull = scope.Bind("firstfull", $"IF({startFloor}>=POWER(2,53),{startFloor},{startFloor}+1)");
        var fullCount = $"MAX(0,STANDARDIZE({last},{firstFull},1))";
        const string segments = "{1;2;3;4}";
        var starts = scope.Bind("starts", $"CHOOSE({segments},{startFloor},{firstFull},{last},{switchAt})");
        var counts = scope.Bind("counts", $"CHOOSE({segments},1,{fullCount},1,0)");
        var widths = UseOnce("widths", $"CHOOSE({segments},{head},1,{tail},0)");
        var bookDecay = scope.Bind("bookdecay", Decay(starts));
        var books = scope.Bind("books", $"IF({cost}=0,0*{starts},IF({fullRate},IF({starts}=0,{cost},0),"
            + $"{DecliningBookValue(cost, bookDecay, $"EXP({bookDecay})")}))");
        var spanDecay = scope.Bind("spandecay", Decay(counts));
        var smallDecay = scope.Bind("smalldecay", $"ABS({spanDecay})<1E-4");
        var series = scope.Bind("series", $"IF({smallDecay},{ExpMinusOneRatioSeries(spanDecay)},1)");
        var decrease = UseOnce("decrease", $"IF({counts}=1,{rate},IF({fullRate},1,"
            + $"IF({smallDecay},-{spanDecay}*{series},STANDARDIZE(1,EXP({spanDecay}),1))))");
        var direct = scope.Bind("direct", $"{books}*{decrease}");
        var restored = $"EXP(LN({books})+LN({counts})+LN({effectiveFactor})-LN({life})+LN({logRatio}*{series}))";
        var amount = scope.Bind("amount", $"IF({counts}=0,0,IF((({books}=0)+({direct}>0))>0,{direct},IFERROR({restored},0)))");
        var surplus = scope.Bind("surplus", $"STANDARDIZE({books},MAX({salvage},0),1)");
        var geometric = scope.Bind("geometric", $"IF({CompareFinance(cut, start)}<=0,0,"
            + $"SUMPRODUCT({widths},IF({surplus}<{amount},IF({surplus}<0,0,{surplus}),{amount})))");

        var switchBook = scope.Bind("switchbook", $"INDEX({books},4)");
        var span = scope.Bind("span", $"MAX(0,STANDARDIZE({end},MAX({start},{switchAt}),1))");
        var remaining = scope.Bind("remaining", $"STANDARDIZE({life},{switchAt},1)");
        var weight = scope.Bind("weight", $"IF({switchAt}>={end},0,{span}/{remaining})");
        var balance = scope.Bind("balance", $"STANDARDIZE({switchBook},{salvage},1)");
        var linear = scope.Bind("linear", $"{balance}*{weight}");
        var split = $"IF({weight}=0,({switchBook}/{remaining})*{span}-({salvage}/{remaining})*{span},"
            + $"STANDARDIZE({switchBook}*{weight},{salvage}*{weight},1))";
        var line = $"IFERROR(IF(AND({linear}=0,{balance}>0,{span}>0),"
            + $"IFERROR(EXP(LN({balance})+LN({span})-LN({remaining})),0),{linear}),{split})";
        var result = $"IF({switchAt}>={end},{geometric},{geometric}+{line})";
        var negativeInput = $"OR(SIGN({cost})<0,SIGN({start})<0,SIGN({end})<0,SIGN({requestedLife})<0,SIGN({factor})<=0)";
        var invalidBounds = $"OR(IF({positive},{CompareFinance(salvage, cost)}>0,FALSE()),"
            + $"{CompareFinance(end, start)}<0,{CompareFinance(end, requestedLife)}>0)";
        return $"IF(IF({negativeInput},TRUE(),{invalidBounds}),#VALUE!,IF({CompareFinance(start, end)}=0,0,IFERROR({result},#NUM!)))";

        string BindSwitch()
        {
            var bits = scope.Bind("bits", $"INT(LOG(MAX(1,{upper}),2))+2");
            var switchCondition = compact && noSwitch == "0" ? "" : $"{noSwitch}<>0,";
            var skip = scope.Bind("skip", $"OR({switchCondition}{fullRate},{cost}=0,{upper}=0,{zero})");
            var grid = scope.Bind("grid", $"_xlfn.SEQUENCE(IF({skip},1,POWER(2,MIN({searchBits},{bits}))-1))");

            // The first event is a switch to straight-line depreciation or a salvage cap.
            // Until the cap, the normalized switching predicate is monotone.
            string RemainingBasis(string weighted, bool singleUse)
            {
                var exponent = scope.Bind("salvageratio", $"{target}+{weighted}*{logRatio}");
                var basis = $"IF({negative},1+EXP({exponent}),IF({exponent}<-1E-4,"
                    + $"1-EXP({exponent}),-{exponent}*(1+{exponent}*(0.5+{exponent}/6))))";
                return singleUse ? UseOnce("remainingbasis", basis) : scope.Bind("remainingbasis", basis);
            }
            string BeforeEvent(string weighted, string basis)
                => $"(({negative}+({basis}>={rate}))*({basis}<=STANDARDIZE({effectiveFactor},{weighted},1)))>0";

            var lower = "0";
            var previous = "";
            for (var round = 1; round <= searchRounds; round++)
            {
                var step = scope.Bind("step", $"POWER(2,MAX(0,{bits}-{searchBits * round}))");
                var finished = round == 1 ? skip : scope.Bind("finished", $"OR({skip},{previous}=1)");
                var trial = UseOnce("trial", $"IF({finished},0,{lower}+{step}*{grid})");
                var weighted = scope.Bind("weighted", Weighted(trial));
                var basis = RemainingBasis(weighted, singleUse: false);
                var count = $"IF({finished},0,SUMPRODUCT(IFERROR(--({BeforeEvent(weighted, basis)}),0)))";
                lower = scope.Bind("lower", $"{lower}+{step}*{count}");
                previous = step;
            }
            var openingBasis = scope.Bind("openingbasis", $"IF({negative},1-{salvage}/{cost},STANDARDIZE({cost},{salvage},{cost}))");
            var beforeOpeningEvent = $"IFERROR(AND(({negative})+({openingBasis}>={rate}),{openingBasis}<={effectiveFactor}),FALSE())";
            var increment = $"MAX({previous},{lower}*POWER(2,-52))";
            var firstEvent = scope.Bind("event", $"MIN({upper},{lower}+IF(OR({lower}>0,{beforeOpeningEvent}),{increment},0))");
            var eventBasis = scope.Bind("eventbasis", $"IFERROR({RemainingBasis(Weighted(firstEvent), singleUse: true)},-1)");
            var passesCap = $"IF({positive},IF({eventBasis}<{rate},AND(STANDARDIZE({life},{firstEvent},1)<1,{eventBasis}>0),TRUE()),TRUE())";
            var immediateFullRate = $"IF({positive},{CompareFinance(life, "1")}<0,"
                + $"IFERROR({CompareFinance($"-{salvage}", $"{cost}*STANDARDIZE({life},1,1)")}>0,FALSE()))";
            var fullRateSwitch = $"IF({immediateFullRate},0,IF({negative},MIN(1,{upper}),{upper}))";
            var zeroSalvageSwitch = $"IF({effectiveFactor}<1,0,1+QUOTIENT({life}*STANDARDIZE({effectiveFactor},1,{effectiveFactor}),1))";
            var straightLineSwitch = $"IF({fullRate},{fullRateSwitch},"
                + $"IF({cost}=0,IF({negative},0,{upper}),IF({zero},MIN({upper},{zeroSalvageSwitch}),IF({passesCap},{firstEvent},{upper}))))";
            return scope.Bind("switch", switchCondition.Length == 0 ? straightLineSwitch : $"IF({switchCondition}{upper},{straightLineSwitch})");
        }

        (string Start, string End) BindPeriodFloors()
        {
            var ends = scope.Bind("ends", $"CHOOSE({{1;2}},{start},{end})");
            var nonnegative = scope.Bind("nonnegative", $"IF({ends}>=0,{ends},0)");
            var floors = BindApproximateFloorOfMagnitude(scope, "floors", nonnegative, Binary64IntegralLimit, pointwise: true);
            return (scope.Bind("startfloor", $"INDEX({floors},1)"), scope.Bind("endfloor", $"INDEX({floors},2)"));
        }

        static double? ShortPositiveInteger(string operand)
            => TryFiniteNumber(operand, out var number) && number is > 0 and < 1e8 && number == Math.Truncate(number) ? number : null;
    }
}
