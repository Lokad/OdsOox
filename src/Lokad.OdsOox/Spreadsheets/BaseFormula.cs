namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string BaseBindingPrefix = "_xlpm.bs";
    private const string NativeBaseSupportsWideValues = "IFERROR(ISTEXT(_xlfn.BASE(2^53,2)),FALSE())";
    private const string BaseDigits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private string? CompileBase(MappedCall call)
    {
        if (call.Arguments.Count is < 2 or > 3 || call.Arguments[0].Start == call.Arguments[0].End
            || call.Arguments[1].Start == call.Arguments[1].End) { Invalid(); }
        if (!ScalarOperandsStayWithinSheets(call)) { return null; }
        if (namedDefinition || validationScalar || validationRange)
        { return UnsupportedReference("BASE requires a worksheet formula to preserve array evaluation."); }
        if (call.Arguments.Count == 3 && TrySignedNumericLiteral(call.Arguments[2], out var authoredWidth)
            && authoredWidth is >= 32768 and < 65535)
        { return UnsupportedReference("BASE minimum length exceeds the XLSX cell text limit of 32767 characters."); }

        var pointwise = InArrayCalculation();
        var parameters = BaseBindingPrefix + Dimension(call.Sequence) + "_";
        var binding = 0;
        var scope = new LetScope(parameters, nested: true, AllocateName);
        var input = ReadValue(0, "n");
        var basis = ReadValue(1, "r");
        var width = call.Arguments.Count == 3 && call.Arguments[2].Start != call.Arguments[2].End ? ReadValue(2, "w") : "0";
        string? present = null;
        string? columns = null;
        if (pointwise)
        {
            var inputRows = BindOperandExtent(scope, "nr", "ROWS", input, null);
            var inputCols = BindOperandExtent(scope, "nc", "COLUMNS", input, null);
            var basisRows = BindOperandExtent(scope, "rr", "ROWS", basis, null);
            var basisCols = BindOperandExtent(scope, "rc", "COLUMNS", basis, null);
            var widthRows = BindOperandExtent(scope, "wr", "ROWS", width, null);
            var widthCols = BindOperandExtent(scope, "wc", "COLUMNS", width, null);
            var rows = scope.Bind("rows", $"MAX({inputRows},{basisRows},{widthRows})");
            columns = scope.Bind("cols", $"MAX({inputCols},{basisCols},{widthCols})");
            var y = scope.Bind("y", $"_xlfn.SEQUENCE({rows},1,1,1)");
            var x = scope.Bind("x", $"_xlfn.SEQUENCE(1,{columns},1,1)");
            present = $"{Contains(inputRows, inputCols)}*{Contains(basisRows, basisCols)}*{Contains(widthRows, widthCols)}";
            input = ExpandNumeralOperand(scope, "input", input, inputRows, inputCols, rows, columns);
            basis = ExpandNumeralOperand(scope, "radix", basis, basisRows, basisCols, rows, columns);
            width = ExpandNumeralOperand(scope, "width", width, widthRows, widthCols, rows, columns);

            string Contains(string height, string span) => $"(({height}=1)+({y}<={height}))*(({span}=1)+({x}<={span}))";
        }

        // Share coercion and rounding across the three arguments. Each has its own
        // column, including when it supplies a rectangle of worksheet values.
        var operands = scope.Bind("args", FutureCall("HSTACK", [AsColumn(input), AsColumn(basis), AsColumn(width)]));
        var numeric = DateCalendarSupported
            ? BindCalcCalendarSerial(scope, "d.", operands, pointwise: true)
            : BindCalcScalarCoercion(scope, "d.", operands);
        var safe = scope.Bind("safe", $"IFERROR(IF({numeric}>=0,{numeric},0),0)");
        var whole = BindApproximateNonnegativeFloor(scope, "q.", safe, Binary64IntegralLimit, pointwise: true);
        input = Column("n", numeric, 1);
        basis = Column("r", numeric, 2);
        width = Column("w", numeric, 3);
        var number = Column("v", whole, 1);
        var radix = Column("b", whole, 2);
        var padding = Column("l", whole, 3);
        var validBasis = $"({radix}>=2)*({radix}<=36)";
        var safeRadix = scope.Bind("base", $"IF({validBasis},{radix},2)");
        var outside = $"({input}<0)+({basis}<0)+({width}<0)+({padding}>32767)+(1-({validBasis}))";
        var status = scope.Bind("status", $"IF(ISERROR({input}),{input},IF(ISERROR({basis}),{basis},"
            + $"IF(ISERROR({width}),{width},IF({outside},#VALUE!,0))))");
        var native = $"_xlfn.BASE({number},{safeRadix},{padding})";
        var isWide = scope.Bind("wide", $"SIGN(STANDARDIZE({number},2^64,1))>=0");
        var unsignedInput = scope.Bind("unsigned", $"IF({isWide},0,{number})");
        var unsigned = FormatUnsignedBase(scope, unsignedInput, safeRadix);
        var ordinary = scope.Bind("plain", $"IF({number}<2^53,_xlfn.BASE({number},{safeRadix}),{unsigned})");
        var padded = scope.Bind("padded", PadBaseDigits(ordinary, padding));
        string excel;
        if (pointwise)
        {
            var amount = parameters + "amount";
            var operandRadix = parameters + "radix";
            var operandWidth = parameters + "width";
            var useWide = parameters + "wide";
            var formatted = parameters + "plain";
            var wide = FormatWideBase(parameters, AllocateName, amount, operandRadix, operandWidth);
            var formatter = FutureCall("LAMBDA",
                [amount, operandRadix, operandWidth, useWide, formatted, $"IF({useWide},{wide},{formatted})"]);
            var mapped = FutureCall("MAP", [number, safeRadix, padding, isWide, padded, formatter]);
            excel = $"IF(MAX(--({isWide}))=0,{WithStatus(padded)},{WithStatus(mapped)})";
        }
        else
        {
            var wide = FormatWideBase(parameters, AllocateName, number, safeRadix, padding);
            excel = $"IF(NOT({isWide}),{WithStatus(padded)},{WithStatus(wide)})";
        }
        var result = $"IF({NativeBaseSupportsWideValues},{WithStatus(native)},{excel})";
        if (present is not null) { result = $"IF({present},{result},#VALUE!)"; }

        usesGeneratedText = true;
        requiresSingleCellArray = true;
        var expression = scope.Finish(call, result);
        // Keep the Excel-only scan within the formatter. Calc's XLSX lexer can
        // lose the outer bindings if the caller inserts declarations after it.
        call.GeneratedLet = null;
        CheckNesting(expression, call.Name);
        return expression;

        string ReadValue(int index, string stem)
        {
            var argument = call.Arguments[index];
            if (TrySignedNumericLiteral(argument, out var literal) && literal is >= 0 and <= 65535 && literal == Math.Truncate(literal))
            { return Dimension((int)literal); }
            var (raw, reference) = BindWorksheetScalarOperand(scope, stem, argument, pointwise);
            var empty = reference is not null ? $"NOT(_xlfn.ISFORMULA({reference}))"
                : $"IF(ISREF({raw}),NOT(_xlfn.ISFORMULA({raw})),FALSE())";
            return scope.Bind(stem + "v", $"IF({raw}=\"\",IF({empty},0,{raw}),{raw})");
        }

        string AsColumn(string operand) => pointwise ? $"_xlfn.TOCOL({operand})" : operand;
        string Column(string name, string operand, int index) => scope.Bind(name, pointwise
            ? $"_xlfn.CHOOSECOLS({operand},{Dimension(index)})" : $"INDEX({operand},1,{Dimension(index)})");
        string AllocateName() => parameters + Dimension(binding++);
        string WithStatus(string formatted)
        {
            var guarded = $"IF(ISERROR({status}),{status},{formatted})";
            return columns is null ? guarded : $"_xlfn.WRAPROWS({guarded},{columns})";
        }
    }

    private static string PadBaseDigits(string digits, string width)
        => $"REPT(\"0\",IF({width}>LEN({digits}),{width}-LEN({digits}),0))&{digits}";

    private static string FormatUnsignedBase(LetScope scope, string number, string radix)
    {
        // For each radix, use the largest power at most 2^20. This keeps the
        // mixed remainder below 2^52 and the quotient within native BASE.
        const string blockLengths = "KCA87766655555544444444444444443333";
        var length = scope.Bind("k", $"FIND(MID(\"{blockLengths}\",{radix}-1,1),\"{BaseDigits}\")-1");
        var divisor = scope.Bind("p", $"ROUND({radix}^{length},0)");
        var unit = scope.Bind("u", "2^32");
        var high = Quotient("h", number, unit);
        var low = scope.Bind("l", $"STANDARDIZE({number},{high}*{unit},1)");
        var upper = Quotient("a", high, divisor);
        var mixed = scope.Bind("m", $"({high}-{upper}*{divisor})*{unit}+{low}");
        var lower = Quotient("b", mixed, divisor);
        var before = $"_xlfn.BASE({upper}*{unit}+{lower},{radix})";
        var suffix = $"_xlfn.BASE(STANDARDIZE({mixed},{lower}*{divisor},1),{radix},{length})";
        return $"{before}&{suffix}";

        string Quotient(string stem, string value, string by)
        {
            var trial = scope.Bind(stem + "q", $"QUOTIENT({value},{by})");
            var difference = scope.Bind(stem + "d", $"STANDARDIZE({value},{trial}*{by},1)");
            return scope.Bind(stem, $"{trial}-({difference}<0)+({difference}>={by})");
        }
    }

    private static string FormatWideBase(string parameters, Func<string> allocateName, string number, string radix, string width)
    {
        var scope = new LetScope(parameters, nested: false, allocateName);
        var count = scope.Bind("n", $"MAX(2,MIN(1024,ROUNDUP(LOG({number},{radix}),0)+2))");
        var positions = scope.Bind("p", $"_xlfn.SEQUENCE({count},1,1,1)");
        var previous = parameters + "acc";
        var iteration = parameters + "step";
        var advance = new LetScope(parameters, nested: false, allocateName);
        var ratio = advance.Bind("ratio", $"{previous}/{radix}");
        var trial = advance.Bind("trial", $"IF({ratio}<2^52,QUOTIENT({ratio},1),{ratio})");
        var floor = advance.Bind("floor", $"{trial}-(SIGN(STANDARDIZE({ratio},{trial},1))<0)");
        var fraction = advance.Bind("f", $"STANDARDIZE({ratio},{floor},1)*2048");
        var scale = advance.Bind("s", $"10^(14-INT(LOG10(MAX(1E-3,MIN({ratio},2^41)))))");
        var rounding = $"IF(SIGN(STANDARDIZE({fraction},QUOTIENT({fraction},1),1))=0,{floor},"
            + $"{floor}+(SIGN(STANDARDIZE({ratio}*{scale},({floor}+1)*{scale}-0.5,1))>=0))";
        var step = advance.Finish($"IF({ratio}<=0,0,IF({ratio}>2^41,{floor},{rounding}))", logical: false, out _);
        var next = scope.Bind("q", FutureCall("SCAN", [number, positions, FutureCall("LAMBDA", [previous, iteration, step])]));
        var original = scope.Bind("v", $"_xlfn.VSTACK({number},_xlfn.TAKE({next},{count}-1))");
        var multiple = scope.Bind("m", $"IFERROR({next}*{radix},\"\")");
        // A product rounded beyond binary64's ceiling is also an overshoot.
        var difference = scope.Bind("d", $"IF(ISNUMBER({multiple}),STANDARDIZE({original},{multiple},1),-1)");
        // The preceding multiplication only affects the next digit when it overshoots.
        var carry = scope.Bind("c", $"_xlfn.VSTACK(0,_xlfn.TAKE(--(SIGN({difference})<0),{count}-1))");
        var smaller = scope.Bind("a", $"IF(SIGN({difference})<0,{original},{multiple})");
        var decade = scope.Bind("e", $"10^INT(LOG10(IF({smaller}>0,{smaller},1)))");
        var tolerance = scope.Bind("t", $"IF({smaller}*2^-48>{decade}*5E-15,{smaller}*2^-48,{decade}*5E-15)");
        var remainder = scope.Bind("r", $"IF(({original}>=2^53)*(ABS({difference})<{tolerance}),0,{difference})-{carry}");
        var digit = scope.Bind("i", $"IF((SIGN({difference})<0)+({remainder}<0),0,IF({remainder}>={radix},{radix}-1,{remainder}))");
        var characters = scope.Bind("s", $"IF({original}>0,MID(\"{BaseDigits}\",{digit}+1,1),\"\")");
        var digits = scope.Bind("digits", $"_xlfn.TEXTJOIN(\"\",TRUE,_xlfn.SORTBY({characters},{positions},-1))");
        return scope.Finish(PadBaseDigits(digits, width), logical: false, out _);
    }
}
