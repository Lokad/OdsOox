namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string ChiSquareTestBindingPrefix = "_xlpm.chi.";

    private static bool IsChiSquareTest(string name) => name is "LEGACY.CHITEST" or "COM.MICROSOFT.CHISQ.TEST";

    private string? CompileChiSquareTest(MappedCall call)
    {
        RequireArguments(call, 2);
        if (!CheckSingleWorksheetAreas(call, call.Name)) { return null; }

        var scope = new LetScope("", nested: true, NextCompactDistributionBinding);
        var actual = BindTestSample(scope, call.Arguments[0], "actual");
        var expected = BindTestSample(scope, call.Arguments[1], "expected");
        var shapeBinding = ChiSquareTestBindingPrefix + Dimension(call.Opening);
        var sameShape = scope.BindName(shapeBinding, $"AND({actual.Rows}={expected.Rows},{actual.Columns}={expected.Columns})");
        var missing = scope.Bind("missing", $"IF({sameShape},ISBLANK({actual.Raw})+ISBLANK({expected.Raw}),1)");
        var x = actual.Values;
        var y = expected.Values;
        var scale = scope.Bind("scale", $"POWER(2,{Dimension(HalfSubnormalUnitExponent)})");
        var integral = scope.Bind("integral", Binary64IntegralLimit);

        var smallExpected = ReadSubnormalSample(call.Arguments[1]);
        var expectedUnits = smallExpected is null ? null : scope.Bind("expectedUnits", smallExpected);
        var usesUnits = expectedUnits is null ? null : scope.Bind("usesUnits", $"SIGN({expectedUnits})<>0");
        var yForDifference = usesUnits is null ? y : scope.Bind("ordinaryExpected", $"IF({usesUnits},0,{y})");
        var delta = scope.Bind("delta", $"IF({missing},0,STANDARDIZE({x},{yForDifference},1))");
        var tiny = scope.Bind("tiny", $"IFERROR(ABS({delta})<POWER(2,-511),FALSE())");
        var deltaUnits = scope.Bind("deltaUnits", usesUnits is null ? $"IF({tiny},{delta}*{scale},0)"
            : $"IF({tiny},IF({usesUnits},STANDARDIZE({x}*{scale},{expectedUnits},1),{delta}*{scale}),0)");
        var squaredUnits = scope.Bind("squaredUnits", $"{deltaUnits}*{deltaUnits}");
        var roundedUnits = RoundBinary64Units(squaredUnits, integral);
        var scaledExpected = expectedUnits is null ? $"{y}*{scale}" : $"IF({usesUnits},{expectedUnits},{y}*{scale})";
        var tinyTerm = $"IF(ABS({y})<=1,({roundedUnits}/{scale})/({scaledExpected}),0)";
        var ordinaryTerm = $"IFERROR(({delta}*{delta})/{y},({delta}/{y})*{delta})";
        if (expectedUnits is not null)
        { ordinaryTerm = $"IF({usesUnits},(({delta}*{delta})*{scale})/{expectedUnits},{ordinaryTerm})"; }
        var term = $"IFERROR(IF({tiny},{tinyTerm},{ordinaryTerm}),#NUM!)";

        var zero = $"IFERROR(SIGN({y})=0,FALSE())";
        if (usesUnits is not null) { zero = $"IF({usesUnits},FALSE(),{zero})"; }
        // In each pair, zero expected frequencies are checked before the two cell errors.
        var terms = scope.Bind("terms", $"IF({missing},0,IF(ISTEXT({actual.Raw})+ISTEXT({expected.Raw}),#VALUE!,"
            + $"IF({zero},#DIV/0!,IF(ISERROR({x}),{x},IF(ISERROR({y}),{y},{term})))))");
        var statistic = scope.Bind("statistic", $"SUMPRODUCT({terms})");
        var degrees = scope.Bind("degrees", $"IF(OR({actual.Rows}=1,{actual.Columns}=1),{actual.Rows}*{actual.Columns}-1,"
            + $"({actual.Rows}-1)*({actual.Columns}-1))");

        // A chi-square variable has E[exp(X/4)] = 2^(df/2). At this bound the right tail rounds to zero in binary64.
        var probability = $"IF(SIGN({statistic})<=0,1,IF({statistic}>=2*{degrees}+4096,0,CHIDIST({statistic},{degrees})))";
        var validPairs = $"SUMPRODUCT(--({missing}=0))";
        var result = $"IF(OR({validPairs}=0,{degrees}=0),#VALUE!,{probability})";
        result = BindFirstColumnError(scope, terms, actual.Rows, actual.Columns, $"OR(ISERROR({terms}))", result);
        result = $"IF({sameShape},{result},#VALUE!)";
        result = PreserveLoadedTestArgumentErrors(scope, call, actual, expected, result);
        return FinishSampleTest(call, scope, result);
    }

    private string? ReadSubnormalSample((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        if (last == first + 1 && tokens[first].ScaledSubnormalArray is { } array) { return array; }
        return TryNumericLiteral(argument, out var value) && double.IsSubnormal(value)
            ? ExpandNumber(Math.ScaleB(value, HalfSubnormalUnitExponent)) : null;
    }
}
