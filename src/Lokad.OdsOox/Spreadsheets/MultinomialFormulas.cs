using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileMultinomial(MappedCall call)
    {
        if (call.Arguments.Count == 0 || call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }

        // LAMBDA parameter names allow underscores but not the dots used by other LET translations.
        var prefix = "_xlpm.mn" + call.Sequence.ToString(CultureInfo.InvariantCulture) + "_";
        var scope = new LetScope(prefix, InLetComposition());
        var coerce = prefix + "coerce";
        var round = prefix + "round";
        var step = prefix + "step";
        var apply = prefix + "apply";
        var first = prefix + "first";
        var rect = prefix + "rect";
        var input = prefix + "input";
        var state = prefix + "state";
        var operand = prefix + "operand";
        var text = prefix + "text";
        scope.Bind("coerce", Lambda(input,
            $"_xlfn.LET({text},IF(ISTEXT({input}),TRIM({input}),{input}),{CoerceCalcScalarText(text)})"));

        var rounding = new LetScope(prefix, false);
        rounding.Bind("boundary", "POWER(2,52)");
        var whole = BindApproximateNonnegativeFloor(rounding, "n", input, prefix + "boundary");
        // Calc passes the first operand through its signed 32-bit array parameter.
        var invalid = $"IF({first},OR(AND(SIGN({input})<0,{whole}>0),{whole}>2147483647),SIGN({input})<0)";
        scope.Bind("round", Lambda($"{input},{first}", rounding.Finish(call, $"IF({invalid},#VALUE!,{whole})")));

        var reduction = new LetScope(prefix, false);
        var next = prefix + "next";
        var total = prefix + "total";
        var result = prefix + "result";
        var sum = prefix + "sum";
        var count = prefix + "count";
        // The first range supplies numbers and logicals. Later ranges also coerce nonempty text.
        var rangeValue = $"IF(ISERROR({input}),#VALUE!,IF({first},IF(ISTEXT({input}),0,{input}*1),IF({input}=\"\",0,{coerce}({input}))))";
        reduction.Bind("next", $"{round}(IF({rect},{rangeValue},{coerce}({input})),{first})");
        reduction.Bind("total", $"INDEX({state},1,1)");
        reduction.Bind("result", $"INDEX({state},1,2)");
        reduction.Bind("sum", $"{total}+{next}");
        // Use the previous total directly. Subtracting the new count from a much larger sum can lose it.
        reduction.Bind("count", $"MIN({total},{next})");
        var factors = BindBinomialFactors(reduction, sum, count);
        var product = $"IFERROR({result}*{factors},#VALUE!)";
        var pair = $"_xlfn.HSTACK({sum},IF(ISERROR({result}),{result},IF(ISERROR({next}),{next},{product})))";
        scope.Bind("step", Lambda($"{state},{input},{first},{rect}", reduction.Finish(call, pair)));

        var grid = prefix + "grid";
        var accumulated = prefix + "accum";
        var item = prefix + "item";
        var fold = Lambda($"{accumulated},{item}", $"{step}({accumulated},{item},{first},{grid})");
        scope.Bind("apply", Lambda($"{state},{operand},{first},{rect}",
            $"_xlfn.LET({grid},OR({rect},ROWS({operand})>1,COLUMNS({operand})>1),_xlfn.REDUCE({state},{operand},{fold}))"));

        var previous = prefix + "seed";
        scope.Bind("seed", "_xlfn.HSTACK(0,1)");
        for (var index = 0; index < call.Arguments.Count; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = call.Arguments[index];
            if (argument.Start == argument.End) { continue; }
            var (start, end) = Unwrap(argument);
            var singleToken = end == start + 1;
            var expression = Argument(argument);
            if (singleToken && tokens[start].Area is { } area && !SameWorksheet(area))
            { return UnsupportedReference("MULTINOMIAL requires ranges on individual worksheets. A three-dimensional range is omitted."); }

            var name = "s" + index.ToString(CultureInfo.InvariantCulture);
            var isRange = singleToken && (tokens[start].ExplicitRange || expression.StartsWith('{'));
            scope.Bind(name, $"{apply}({previous},{expression},{(index == 0 ? "TRUE()" : "FALSE()")},{(isRange ? "TRUE()" : "FALSE()")})");
            previous = prefix + name;
        }
        var native = scope.Finish(call, $"INDEX({previous},1,2)");
        CheckNesting(native, call.Name);
        return native;

        static string Lambda(string parameters, string body) => $"_xlfn.LAMBDA({parameters},{body})";
    }
}
