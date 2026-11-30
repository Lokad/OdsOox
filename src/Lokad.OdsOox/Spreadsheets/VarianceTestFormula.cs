namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsVarianceTest(string name) => name is "FTEST" or "COM.MICROSOFT.F.TEST";

    private string? CompileVarianceTest(MappedCall call)
    {
        RequireArguments(call, 2);
        if (!CheckSingleWorksheetAreas(call, call.Name)) { return null; }

        var scope = new LetScope("", nested: true, NextVariableBalanceBinding);
        var left = BindTestSample(scope, call.Arguments[0], "left");
        var right = BindTestSample(scope, call.Arguments[1], "right");
        var scale = scope.Bind("halfUnit", "POWER(2,537)");
        var integral = scope.Bind("integral", Binary64IntegralLimit);
        var (leftCount, leftSecond, leftSumSquared, leftSmall, leftError) = Moments(left, "left");
        var (rightCount, rightSecond, rightSumSquared, rightSmall, rightError) = Moments(right, "right");

        // Once reduced to moments, the two samples can share one pointwise variance calculation.
        var counts = scope.Bind("counts", Pair(leftCount, rightCount));
        var smallSamples = scope.Bind("smallSamples", Pair(leftSmall, rightSmall));
        var normalizer = scope.Bind("normalizer", $"IF({smallSamples},POWER(2,160),1)");
        var second = scope.Bind("secondMoment", $"{Pair(leftSecond, rightSecond)}/{normalizer}");
        var correction = scope.Bind("correction", $"{Pair(leftSumSquared, rightSumSquared)}/{counts}");
        var center = scope.Bind("center", $"IF({smallSamples},{RoundVarianceUnits(correction)},{correction})/{normalizer}");
        var difference = BindCalcApproximateDifference(scope, second, center, null);
        var spread = scope.Bind("spread", $"{difference}*{normalizer}/({counts}-1)");
        var variances = scope.Bind("variances", $"IF({smallSamples},{RoundVarianceUnits(spread)},{spread})");
        var leftVariance = scope.Bind("leftVariance", $"INDEX({variances},1,1)");
        var rightVariance = scope.Bind("rightVariance", $"INDEX({variances},1,2)");

        var sameScale = scope.Bind("sameScale", $"{leftSmall}={rightSmall}");
        var leftLarger = scope.Bind("leftLarger", $"IF({sameScale},SIGN(STANDARDIZE({leftVariance},{rightVariance},1))>0,"
            + $"IF({leftSmall},({leftVariance}/{scale})/{scale}>{rightVariance},{leftVariance}>({rightVariance}/{scale})/{scale}))");
        var larger = scope.Bind("larger", $"IF({leftLarger},{leftVariance},{rightVariance})");
        var smaller = scope.Bind("smaller", $"IF({leftLarger},{rightVariance},{leftVariance})");
        var ratio = scope.Bind("ratio", $"IF({sameScale},{larger}/{smaller},IF(IF({leftLarger},{leftSmall},{rightSmall}),"
            + $"({larger}/{scale}/{smaller})/{scale},({larger}*{scale}/{smaller})*{scale}))");
        var tail = scope.Bind("tail", $"FDIST({ratio},IF({leftLarger},{leftCount},{rightCount})-1,IF({leftLarger},{rightCount},{leftCount})-1)");

        // Overflow of a ratio of two finite variances gives a zero tail. A failed variance calculation gives a numeric error.
        var result = $"IF(IFERROR(OR(SIGN({leftVariance})<0,SIGN({rightVariance})<0),TRUE()),#NUM!,"
            + $"IF(ISERROR({ratio}),0,2*MIN({tail},1-{tail})))";
        result = $"IF(ISERROR({rightError}),{rightError},IF(ISERROR({leftError}),{leftError},{result}))";
        result = $"IF(OR({leftCount}<2,{rightCount}<2,{Zero(leftVariance)},{Zero(rightVariance)}),#VALUE!,{result})";
        // Calc first evaluates expressions in argument order, then loads single-cell references from right to left.
        var (leftValueError, leftCellError) = ArgumentErrors(call.Arguments[0], left);
        var (rightValueError, rightCellError) = ArgumentErrors(call.Arguments[1], right);
        result = ReadError(leftCellError, result);
        result = ReadError(rightCellError, result);
        result = ReadError(rightValueError, result);
        result = ReadError(leftValueError, result);
        return FinishSampleTest(call, scope, result);

        (string Count, string Second, string SumSquared, string Small, string Error) Moments(TestSample sample, string stem)
        {
            var values = sample.Values;
            var error = BindTestSampleError(scope, sample, stem);
            var count = scope.Bind("count", $"COUNT({values})+SUMPRODUCT(--ISERROR({values}))");
            var sum = scope.Bind("sum", $"SUM({values})");
            var small = scope.Bind("needsUnits", $"MAX(ABS(IF(ISNUMBER({values}),{values},0)))<POWER(2,-480)");

            // Small squared samples can be subnormal even when each input is normal. Keep them in units of 2^-1074.
            var scaled = scope.Bind("scaled", $"IF({small},IF(ISTEXT({values}),0,{values})*{scale},0)");
            var squares = scope.Bind("squares", $"{scaled}*{scaled}");
            var scaledSum = scope.Bind("scaledSum", $"IF({small},{sum}*{scale},{sum})");
            var sumSquared = scope.Bind("sumSquared", $"{scaledSum}*{scaledSum}");
            var roundedSum = scope.Bind("roundedSum", $"IF({small},{RoundVarianceUnits(sumSquared)},{sumSquared})");
            var moment = scope.Bind("secondMoment", $"IF({small},SUM({RoundVarianceUnits(squares)}),SUMSQ({values}))");
            return (count, moment, roundedSum, small, error);
        }

        // Adding 2^52 moves fractional units into the binary64 integer range with ties-to-even rounding.
        string RoundVarianceUnits(string units)
            => $"IF(ABS({units})>={integral},{units},SIGN({units})*STANDARDIZE(ABS({units})+{integral},{integral},1))";

        (string? Value, string? Cell) ArgumentErrors((int Start, int End) argument, TestSample sample)
        {
            var (first, last) = Unwrap(argument);
            var token = tokens[first];
            if (last == first + 1)
            {
                if (token is { ScalarCell: true, ExplicitRange: false }
                    || token.DefinedName && lookupNames.Resolve(token.Text, context.Sheet) is (1, 1)) { return (null, sample.Raw); }
                if (token is { Area: not null } or { ConstantArray: true }) { return (null, null); }
            }
            if (IsFixedCellIndex(first, last)) { return (null, sample.Raw); }

            var reference = scope.Bind("isReference", $"ISREF({sample.Raw})");
            var error = scope.Bind("scalarError", $"IF({sample.Rows}*{sample.Columns}=1,{sample.Raw},0)");
            var value = scope.Bind("valueError", $"IF({reference},0,{error})");
            var cell = token.MayReturnReference ? scope.Bind("cellError", $"IF({reference},{error},0)") : null;
            return (value, cell);
        }

        bool IsFixedCellIndex(int first, int last)
        {
            // A known in-bounds INDEX still denotes a cell when Calc's LET loses reference identity on an error.
            if (!IsSingleCellIndexOperand((first, last))) { return false; }
            if (last == first + 1) { return true; }
            return StaticOperandExtent((first + 1, first + 2)) is { } dimensions
                && tokens[first + 3].TryNumericLiteral(out var row) && row <= dimensions.Rows
                && tokens[first + 5].TryNumericLiteral(out var column) && column <= dimensions.Columns;
        }

        static string Pair(string first, string second) => $"IF({{1,0}},{first},{second})";

        static string ReadError(string? value, string fallback) => value is null ? fallback : $"IF(ISERROR({value}),{value},{fallback})";

        static string Zero(string value) => $"IFERROR(SIGN({value})=0,FALSE())";
    }
}
