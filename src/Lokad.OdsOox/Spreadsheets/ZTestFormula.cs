using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string ZTestBindingPrefix = "_xlpm.test.z.";

    private static bool IsZTest(string name) => name is "ZTEST" or "COM.MICROSOFT.Z.TEST";

    private string? CompileZTest(MappedCall call)
    {
        if (call.Arguments.Count is < 2 or > 3 || call.Arguments[0].Start == call.Arguments[0].End
            || call.Arguments[1].Start == call.Arguments[1].End) { Invalid(); }
        if (!CheckSingleWorksheetAreas(call, call.Name)) { return null; }
        var sampleArgument = call.Arguments[0];
        var members = SampleMembers(sampleArgument).ToArray();
        foreach (var (start, end, nestedUnion) in members)
        {
            if (nestedUnion)
            { context.Unsupported(call.Name + " requires separate sample areas. A union embedded in another sample expression is omitted."); return null; }
            for (var index = start; index < end; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (tokens[index].Area is { } area && !SameWorksheet(area))
                { context.Unsupported(call.Name + " has no qualified mapping for a sample spanning multiple worksheets."); return null; }
            }
        }

        var scope = new LetScope("", nested: true, NextCompactDistributionBinding);
        var samples = new TestSample[members.Length];
        for (var index = 0; index < samples.Length; index++)
        {
            var (start, end, _) = members[index];
            var union = members.Length > 1 ? sampleArgument : ((int Start, int End)?)null;
            var expression = BindZTestSampleExpression(scope, (start, end), union);
            samples[index] = BindTestSample(scope, (start, end), "sample", expression);
        }
        var (rawMean, meanReference) = BindWorksheetScalarOperand(scope, "mean", call.Arguments[1], pointwise: false);
        var mean = BindCalcNumberWithBlankCells(scope, "mean", rawMean, meanReference);
        string? rawSigma = null;
        string? sigma = null;
        if (call.Arguments.Count == 3)
        {
            var argument = call.Arguments[2];
            if (argument.Start == argument.End) { sigma = "0"; }
            else
            {
                var (value, reference) = BindWorksheetScalarOperand(scope, "sigma", argument, pointwise: false);
                rawSigma = value;
                sigma = BindCalcNumberWithBlankCells(scope, "sigma", value, reference);
            }
        }

        var count = scope.BindName(ZTestBindingPrefix + Dimension(call.Opening), Reduce("SUM", sample => $"COUNT({sample.Values})"));
        var maximum = scope.Bind("maximum", Reduce("MAX", sample => $"MAX(IF(ISNUMBER({sample.Values}),{sample.Values},0))"));
        var minimum = scope.Bind("minimum", Reduce("MIN", sample => $"MIN(IF(ISNUMBER({sample.Values}),{sample.Values},0))"));
        var anchor = scope.Bind("anchor", $"IF(ABS({minimum})>{maximum},{minimum},{maximum})");
        var sampleScale = BindScale("sampleScale", $"ABS({anchor})");
        var centeredAnchor = scope.Bind("centeredAnchor", $"{anchor}/{sampleScale}");
        var shifted = new string[samples.Length];
        for (var index = 0; index < samples.Length; index++)
        {
            var data = samples[index].Values;
            shifted[index] = scope.Bind("shifted", $"IF(ISNUMBER({data}),STANDARDIZE({data}/{sampleScale},{centeredAnchor},1),0)");
        }
        var shift = scope.Bind("shift", NativeCall("SUM", shifted.Select(values => $"SUMPRODUCT({values})")) + "/" + count);

        // Keep the dispersion independent of the hypothesized mean and scale before squaring.
        var commonScale = BindScale("commonScale", sigma is null ? $"MAX(ABS({anchor}),ABS({mean}))" : $"MAX(ABS({anchor}),ABS({mean}),{sigma})");
        var scaleRatio = scope.Bind("scaleRatio", $"{sampleScale}/{commonScale}");
        var delta = scope.Bind("delta", $"STANDARDIZE(STANDARDIZE({anchor}/{commonScale},{mean}/{commonScale},1),-{shift}*{scaleRatio},1)");
        string? deviation = null;
        if (sigma is null)
        {
            var squares = NativeCall("SUM", shifted.Select((values, index) =>
                $"SUMSQ(IF(ISNUMBER({samples[index].Values}),STANDARDIZE({values},{shift},1),0))"));
            deviation = scope.Bind("deviation", $"SQRT({squares}/({count}-1))");
        }
        var scaledDeviation = sigma is null ? $"{deviation}*{scaleRatio}" : $"{sigma}/{commonScale}";

        // Use the lower tail at minus z. Subtracting a CDF from one loses small positive probabilities.
        var statistic = scope.Bind("statistic", $"IF(SIGN({delta})=0,0,IFERROR(({delta}*SQRT({count}))/({scaledDeviation}),SIGN({delta})*40))");
        var result = $"_xlfn.NORM.S.DIST(-{statistic},TRUE())";
        if (deviation is not null) { result = $"IF(SIGN({deviation})=0,#DIV/0!,{result})"; }
        result = $"IF({count}<2,#DIV/0!,{result})";
        for (var index = samples.Length - 1; index >= 0; index--)
        {
            var error = BindTestSampleError(scope, samples[index], "sample");
            result = PreserveError(error, result);
        }
        result = PreserveError(mean, result);
        if (sigma is not null) { result = PreserveError(sigma, $"IF(SIGN({sigma})<=0,#VALUE!,{result})"); }
        if (rawSigma is not null) { result = PreserveError(rawSigma, result); }
        result = PreserveError(rawMean, result);
        if (samples.Length == 1) { result = PreserveTestArgumentError(scope, sampleArgument, samples[0].Raw, result); }
        return FinishSampleTest(call, scope, result);

        string Reduce(string function, Func<TestSample, string> select) => NativeCall(function, samples.Select(select));

        string BindScale(string stem, string magnitude)
            => scope.Bind(stem, $"POWER(2,IF(SIGN({magnitude})=0,0,MAX(-1022,MIN(1023,INT(LOG({magnitude},2))))))");

        static string PreserveError(string value, string expression) => $"IF(ISERROR({value}),{value},{expression})";
    }

    private string? BindZTestSampleExpression(LetScope scope, (int Start, int End) member, (int Start, int End)? union)
    {
        var (start, end) = member;
        var intersect = end > start + 1 && !InAuthoredArrayCalculation();
        if (!intersect && union is null) { return null; }

        // Ordinary Calc formulas intersect range operands of scalar arithmetic with the formula cell.
        // A range passed directly as the sample or passed to another function keeps its own semantics.
        var text = new StringBuilder();
        var callDepth = 0;
        var depth = 0;
        for (var index = start; index < end; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.Text == ")")
            {
                if (depth == callDepth) { callDepth = 0; }
                depth--;
            }
            else if (token.Text.EndsWith('('))
            {
                depth++;
                if (callDepth == 0 && token.Text != "(") { callDepth = depth; }
            }
            else if (intersect && callDepth == 0 && token.Area is { } area && !IsSingleCell(area))
            {
                var (value, _) = BindWorksheetCellIntersection(scope, "sample", token);
                token = token with { Text = value };
            }
            // The parser wraps bare unions for native functions. Each member gets its own LET binding.
            if (index == union?.Start) { token = token with { Before = false }; }
            if (index == union?.End - 1) { token = token with { After = false }; }
            AppendToken(text, token);
        }
        return text.ToString();
    }
}
