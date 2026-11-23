namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string DecimalBindingPrefix = "_xlpm.dc.";

    private string? CompileDecimal(MappedCall call)
    {
        RequireArguments(call, 2);
        if (!NumeralOperandsStayWithinSheets(call)) { return null; }
        if (namedDefinition || validationScalar || validationRange)
        { return UnsupportedReference("DECIMAL requires a worksheet formula to preserve array evaluation."); }

        var pointwise = InArrayCalculation();
        var scope = new LetScope(CalendarPrefix(call, DecimalBindingPrefix, nested: true), nested: true);
        var (value, _) = BindNumeralOperand(scope, "v.", call.Arguments[0], pointwise);
        var (radix, reference) = BindNumeralOperand(scope, "r.", call.Arguments[1], pointwise);
        string? columns = null, present = null;
        if (pointwise)
        {
            var (valueRows, radixRows) = BindOperandExtents(scope, "rows", "ROWS", value, radix);
            var (valueColumns, radixColumns) = BindOperandExtents(scope, "cols", "COLUMNS", value, radix);
            var rows = scope.Bind("rows", $"MAX({valueRows},{radixRows})");
            columns = scope.Bind("cols", $"MAX({valueColumns},{radixColumns})");
            var rowNumbers = scope.Bind("y", $"_xlfn.SEQUENCE({rows},1,1,1)");
            var columnNumbers = scope.Bind("x", $"_xlfn.SEQUENCE(1,{columns},1,1)");
            present = $"(({valueRows}=1)+({rowNumbers}<={valueRows}))*(({radixRows}=1)+({rowNumbers}<={radixRows}))*"
                + $"(({valueColumns}=1)+({columnNumbers}<={valueColumns}))*(({radixColumns}=1)+({columnNumbers}<={radixColumns}))";
            value = Expand("values", value, valueRows, valueColumns);
            radix = Expand("radices", radix, radixRows, radixColumns);
            reference = null;

            string Expand(string name, string input, string inputRows, string inputColumns)
            {
                // Broadcast singleton axes before padding unequal non-singleton axes.
                var positions = $"_xlfn.SEQUENCE(IF({inputRows}=1,{rows},{inputRows}),IF({inputColumns}=1,{columns},{inputColumns}),1,1)";
                return scope.Bind(name, $"_xlfn.EXPAND(IF({positions}>0,{input},{input}),{rows},{columns},0)");
            }
        }

        var number = DateCalendarSupported
            ? BindBlankCellNumber(scope, "r.", radix, reference, BindCalcCalendarSerial(scope, "r.date.", radix, pointwise))
            : BindCalcNumberWithBlankCells(scope, "r.", radix, reference);
        var nonnegative = scope.Bind("number", $"IFERROR(IF({number}>=0,{number},0),0)");
        var whole = BindApproximateNonnegativeFloor(scope, "rad.", nonnegative, "37", pointwise);
        // Calc's general representation of large numeric cells uses an exponent with a sign.
        var asText = $"IFERROR(IF(ISTEXT({value}),{value},IF(ISBLANK({value}),\"\","
            + $"IF(ISLOGICAL({value}),IF({value},\"1\",\"0\"),IF(ABS({value})>=1E16,\"!\",{value}&\"\")))),\"\")";
        var text = scope.Bind("text", pointwise ? $"_xlfn.TOCOL({asText})" : asText);
        var basis = pointwise ? scope.Bind("base", $"_xlfn.TOCOL({whole})") : whole;
        var wide = scope.Bind("spaces", $"SUBSTITUTE({text},CHAR(9),\" \")");
        var trimmed = scope.Bind("trim", $"TRIM({wide})");
        var front = scope.Bind("front", $"IF(LEN({trimmed})=0,\"\",MID({text},FIND(LEFT({trimmed},1),{wide}),LEN({text})))");
        var prefix = scope.Bind("skip", $"IF({basis}=16,2*(EXACT(LEFT({front},2),\"0x\")+EXACT(LEFT({front},2),\"0X\"))"
            + $"+EXACT(LEFT({front},1),\"x\")+EXACT(LEFT({front},1),\"X\"),0)");
        var last = scope.Bind("last", $"RIGHT({front},1)");
        var suffix = scope.Bind("suffix", $"({basis}=2)*(EXACT({last},\"b\")+EXACT({last},\"B\"))"
            + $"+({basis}=16)*(EXACT({last},\"h\")+EXACT({last},\"H\"))");
        var count = scope.Bind("count", $"LEN({front})-{prefix}-{suffix}");
        var body = scope.Bind("body", $"MID({front},{prefix}+1,IF({count}>=0,{count},0))");
        // Find the first nonzero without treating whitespace inside the digit body as leading zeros.
        var zeroes = scope.Bind("zeroes", $"SUBSTITUTE(SUBSTITUTE({body},\" \",\"?\"),\"0\",\" \")");
        var symbols = scope.Bind("symbols", $"TRIM({zeroes})");
        var digits = scope.Bind("digits", $"IF(LEN({symbols})=0,\"\",MID({body},FIND(LEFT({symbols},1),{zeroes}),LEN({body})))");
        var length = scope.Bind("len", $"LEN({digits})");

        // Force plain digits by surrounding validation blocks with digits. A 192-digit
        // block including both sentinels remains finite even in base 36.
        var validBase = $"({basis}>=2)*({basis}<=36)";
        var workingBase = scope.Bind("safe", $"IF({validBase},{basis},2)");
        var positions = scope.Bind("positions", $"_xlfn.SEQUENCE(1,MAX(1,ROUNDUP(MAX({length})/190,0)),1,190)");
        var blocks = scope.Bind("blocks", $"MID({digits},{positions},190)");
        var invalid = scope.Bind("bad", $"MMULT(--ISERROR(_xlfn.DECIMAL(\"1\"&{blocks}&\"0\",{workingBase})),TRANSPOSE(--({positions}>0)))");
        // Native DECIMAL accepts at most 255 characters in Excel. Five pieces cover
        // any significant digit stream that could still fit a binary64 result.
        var headLength = scope.Bind("head", $"MOD({length}-1,255)+1");
        var result = scope.Bind("part", $"IF({length}=0,0,_xlfn.DECIMAL(LEFT({digits},{headLength}),{workingBase}))");
        var scale = scope.Bind("scale", $"{workingBase}^255");
        for (var part = 0; part < 4; part++)
        {
            var offset = Dimension(part * 255);
            result = scope.Bind("part" + Dimension(part), $"IF({length}>{headLength}+{offset},{result}*{scale}"
                + $"+_xlfn.DECIMAL(MID({digits},{headLength}+{offset}+1,255),{workingBase}),{result})");
        }
        result = $"IF({validBase},IF({invalid},#VALUE!,IF({length}>1024,#NUM!,{result})),#VALUE!)";
        if (columns is not null) { result = $"_xlfn.WRAPROWS({result},{columns})"; }
        result = $"IF(ISERROR({value}),{value},IF(ISERROR({radix}),{radix},{result}))";
        if (present is not null) { result = $"IF({present},{result},#VALUE!)"; }

        requiresSingleCellArray = true;
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }
}
