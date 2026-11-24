namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string ArabicBindingPrefix = "_xlpm.ar.";

    private string? CompileArabic(MappedCall call)
    {
        RequireArguments(call, 1);
        if (!ScalarOperandsStayWithinSheets(call)) { return null; }
        if (namedDefinition || validationScalar || validationRange)
        { return UnsupportedReference("ARABIC requires a worksheet formula to preserve array evaluation."); }

        var argument = call.Arguments[0];
        var pointwise = InArrayCalculation();
        var scope = new LetScope(CalendarPrefix(call, ArabicBindingPrefix, nested: true), nested: true);
        var (raw, _) = BindWorksheetScalarOperand(scope, "", argument, pointwise);
        var unpacked = $"IF(ISBLANK({raw}),\"\",{raw})";
        var input = scope.Bind("input", pointwise ? $"_xlfn.TOCOL({unpacked})" : unpacked);
        var text = scope.Bind("text", $"IF(ISTEXT({input}),{input},\"\")");
        var length = scope.Bind("len", $"LEN({text})");
        // The longest numeral fitting the Calc grammar is 18 symbols.
        var width = scope.Bind("w", $"MAX(1,MIN({(pointwise ? $"MAX({length})" : length)},18))");
        var positions = scope.Bind("p", $"_xlfn.SEQUENCE(1,{width},1,1)");
        var withPadding = scope.Bind("pos", $"_xlfn.SEQUENCE(1,{width}+2,0,1)");
        var letters = scope.Bind("letters", $"IF(({withPadding}>0)*({withPadding}<={length})," +
            $"IFERROR(FIND(MID({text},IF({withPadding}=0,1,{withPadding}),1),\"IVXLCDMivxlcdm\"),0),0)");
        var digits = scope.Bind("digits", $"CHOOSE(MOD({letters}-1,7)+1,1,5,10,50,100,500,1000)*--({letters}>0)");
        var before = scope.Bind("before", $"_xlfn.TAKE({digits},,{width})");
        var current = scope.Bind("digit", $"_xlfn.TAKE(_xlfn.DROP({digits},,1),,{width})");
        var after = scope.Bind("after", $"_xlfn.DROP({digits},,2)");
        var startsPair = scope.Bind("start", $"{current}<{after}");
        var endsPair = scope.Bind("end", $"({positions}>1)*({before}<{current})");
        var contribution = scope.Bind("term", $"IF({endsPair},0,IF({startsPair},{after}-{current},{current}))");
        // The remaining value after a pair is below its first symbol.
        // An additive symbol leaves room below the next larger denomination.
        var powerOfTen = $"({current}=1000)+({current}=100)+({current}=10)+({current}=1)";
        var limit = scope.Bind("limit", $"IF({endsPair},4000,IF({startsPair},{current},IF({powerOfTen},4*{current},{current})))");
        var remaining = scope.Bind("suffix", $"MMULT({contribution},--(TRANSPOSE({positions})>{positions}))");
        var ones = scope.Bind("ones", $"TRANSPOSE(--({positions}>0))");
        var total = scope.Bind("total", $"MMULT({contribution},{ones})");
        var invalid = scope.Bind("bad", $"MMULT(--({positions}<={length})*(({current}=0)+{startsPair}*{endsPair}+" +
            $"{startsPair}*({after}=2*{current})+({remaining}>={limit})),{ones})");
        var result = $"IF(ISERROR({input}),{input},IF(ISTEXT({input}),IF(({length}>18)+({total}>3999)+{invalid},#VALUE!,{total}),#VALUE!))";
        if (pointwise)
        {
            var values = scope.Bind("result", result);
            result = $"_xlfn.WRAPROWS({values},IFERROR(COLUMNS({raw}),1))";
        }
        // The matrix operations are internal to the calculation. The output
        // cell needs array evaluation even when the source operand is scalar.
        requiresSingleCellArray = true;
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }
}
