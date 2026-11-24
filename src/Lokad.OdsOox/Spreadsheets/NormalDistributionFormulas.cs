using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsNormalDistributionFunction(string name) => name is "STANDARDIZE" or "NORMDIST" or "NORMINV"
        or "LEGACY.NORMSDIST" or "LEGACY.NORMSINV" or "COM.MICROSOFT.NORM.DIST" or "COM.MICROSOFT.NORM.INV"
        or "COM.MICROSOFT.NORM.S.DIST" or "COM.MICROSOFT.NORM.S.INV";

    private string? CompileNormalDistribution(MappedCall call)
    {
        var standard = call.Name.StartsWith("LEGACY.", StringComparison.Ordinal)
            || call.Name.StartsWith("COM.MICROSOFT.NORM.S.", StringComparison.Ordinal);
        var inverse = call.Name.EndsWith("INV", StringComparison.Ordinal);
        var standardize = call.Name == "STANDARDIZE";
        var count = call.Arguments.Count;
        var required = call.Name switch
        {
            "LEGACY.NORMSDIST" or "LEGACY.NORMSINV" or "COM.MICROSOFT.NORM.S.INV" => 1,
            "COM.MICROSOFT.NORM.S.DIST" => 2,
            "COM.MICROSOFT.NORM.DIST" => 4,
            _ => 3
        };
        if (count != required && !(call.Name == "NORMDIST" && count == 4)
            || count == 1 && call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        if (!ScalarOperandsStayWithinSheets(call)) { return null; }

        var nested = InLetComposition();
        var pointwise = InAuthoredArrayCalculation();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.nd.", nested), nested);
        List<string> eagerErrors = [];
        List<string> coercionErrors = [];
        List<(string Value, (int Rows, int Columns)? Extent)> arrays = [];
        string? literalError = null;
        var value = Read(0, "x");
        var mean = standard ? "0" : Read(1, "m");
        var deviation = standard ? "1" : Read(2, "s");
        var cumulative = call.Name == "COM.MICROSOFT.NORM.S.DIST" ? Read(1, "c") : count == 4 ? Read(3, "c") : "1";

        string result;
        if (inverse)
        {
            // Excel's ordinary comparisons can equate an adjacent binary64 value to one.
            var upper = scope.Bind("upper", $"SIGN(STANDARDIZE({value},1,1))");
            var z = scope.Bind("q", $"_xlfn.NORM.S.INV({value})");
            var quantile = standard ? z : $"IFERROR({mean}+{deviation}*{z},({mean}/{deviation}+{z})*{deviation})";
            result = $"IF((SIGN({deviation})<=0)+(SIGN({value})<0)+({upper}>0),#NUM!,IF((SIGN({value})=0)+({upper}=0),#VALUE!,{quantile}))";
        }
        else
        {
            // Compute the difference before scaling unless that subtraction overflows.
            var difference = standard ? value : scope.Bind("d", $"STANDARDIZE({value},{mean},1)");
            var z = standard ? value : scope.Bind("z", $"IFERROR({difference}/{deviation},{value}/{deviation}-{mean}/{deviation})");
            if (standardize)
            {
                result = $"IF(SIGN({deviation})<0,#NUM!,IF(SIGN({deviation})=0,#DIV/0!,{z}))";
            }
            else
            {
                var cdf = $"IF({z}<-40,0,IF({z}>40,1,_xlfn.NORM.S.DIST({z},TRUE())))";
                var density = $"_xlfn.NORM.S.DIST({z},FALSE())/{deviation}";
                if (!standard)
                {
                    // In the far tail the standard density can underflow before division by a small deviation.
                    var tail = $"EXP(-({z}/2)*{z}-LN({deviation})-LN(2*PI())/2)";
                    density = $"IF((ABS({z})>37)*({deviation}<1),{tail},{density})";
                }
                density = $"IF(ABS({z})>64,0,{density})";
                var distribution = $"IF({cumulative}<>0,{cdf},{density})";
                // A standardized value beyond binary64 still determines the rounded tail.
                var positive = $"--(IFERROR(SIGN({difference}),SIGN({value}))>0)";
                result = $"IF(SIGN({deviation})<=0,#NUM!,IF(ISNA({z}),{z},IF(ISERROR({z}),IF({cumulative}<>0,{positive},0),{distribution})))";
            }
        }

        coercionErrors.Reverse();
        if (literalError is not null) { eagerErrors.Add(literalError); }
        if (arrays.Count < 2) { eagerErrors.AddRange(coercionErrors); }
        else
        {
            result = PreserveErrors("args", coercionErrors, result);
            for (var left = 0; left < arrays.Count - 1; left++)
            {
                for (var right = left + 1; right < arrays.Count; right++)
                {
                    var a = arrays[left];
                    var b = arrays[right];
                    var stem = "a" + (left * 4 + right).ToString(CultureInfo.InvariantCulture);
                    result = KeepMissingArrayPositions(scope, stem, a.Value, b.Value, result, a.Extent, b.Extent);
                }
            }
        }
        result = PreserveErrors("err", eagerErrors, result);
        var expression = scope.Count == 0 ? result : scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        string Read(int index, string stem)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = call.Arguments[index];
            if (argument.Start == argument.End) { return "0"; }
            var (start, end) = Unwrap(argument);
            if (IsLiteralOperandError(argument))
            {
                literalError ??= tokens[start].Text;
                return "0";
            }
            if (NumericLogicalLiteral(start, end) is { } logical) { return logical; }
            if (TrySignedNumericLiteral(argument, out _)) { return scope.Bind(stem, Argument(argument)); }

            var (raw, reference) = BindWorksheetScalarOperand(scope, stem, argument, pointwise);
            if (reference is null)
            {
                var candidate = pointwise ? scope.Bind(stem + "scalar", ScalarResultError(raw)) : raw;
                eagerErrors.Add(scope.Bind(stem + "early", $"IF(ISREF({raw}),0,{candidate})"));
            }
            var number = BindCalcNumberWithBlankCells(scope, stem, raw, reference);
            coercionErrors.Add(number);
            if (pointwise && !IsScalarTest(argument)) { arrays.Add((raw, StaticOperandExtent(argument))); }
            return number;
        }

        string PreserveErrors(string stem, List<string> errors, string calculation)
        {
            if (errors.Count == 0) { return calculation; }
            var error = scope.Bind(stem, FirstExpressionError(errors));
            return $"IF(ISERROR({error}),{error},{calculation})";
        }
    }
}
