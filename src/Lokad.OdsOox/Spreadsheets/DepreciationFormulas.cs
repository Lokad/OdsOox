namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsArrayDepreciation(string name) => name is "SLN" or "SYD";

    private bool IsDepreciationArea(FormulaArea area, bool pointwise)
        => (!pointwise || area is { First.Shape: 0, Last.Shape: 0 }) && !IsSingleCell(area) && SameWorksheet(area);

    private bool RegisterDepreciationArea(MappedCall? call, ReferenceEnd first, ReferenceEnd last)
    {
        if (call is null || !IsArrayDepreciation(call.Name) || namedDefinition || validationScalar || validationRange
            || !IsDepreciationArea(new(first, last), pointwise: false)) { return false; }
        if (first.Shape == 0 && DepreciationArrayConsumer(call) is { } reduction)
        {
            RegisterDepreciationArrayOperand(call, reduction);
            return true;
        }
        if (InAuthoredArrayCalculation()) { return false; }
        call.FinanceIntersectionCount++;
        return true;
    }

    private string? CompileArrayDepreciation(MappedCall call)
    {
        var references = call.Arguments.Select(ArrayReference).ToArray();
        var arithmetic = call.Arguments.Select(argument => DepreciationArithmeticAreaCount(argument, pointwise: true)).ToArray();
        if (references.Count(reference => reference is not null) + arithmetic.Sum() != call.FinanceArrayOperandCount)
        { return UnsupportedReference("Array depreciation requires each live INDEX slice or direct area as a complete operand or input to supported arithmetic."); }

        var scope = new LetScope(DepreciationBindingPrefix, nested: true, NextVariableBalanceBinding);
        var numbers = new string[references.Length];
        var eagerErrors = new List<(string Raw, string Condition)>();
        var sizes = new List<(int Slot, string Rows, string Columns)>();
        var indexed = false;
        for (var index = 0; index < references.Length; index++)
        {
            var argument = call.Arguments[index];
            var reference = references[index];
            var computed = arithmetic[index] > 0;
            if (reference is null && !computed && !ScalarArgument(call, argument)) { return null; }
            var (start, end) = Unwrap(argument);
            if (start == end) { numbers[index] = "0"; continue; }
            if (TrySignedNumericLiteral(argument, out _))
            {
                numbers[index] = Argument(argument);
                continue;
            }
            string raw;
            if (computed)
            {
                raw = BindDepreciationArithmetic(scope, start, end, pointwise: true, out var arithmeticError, out var usesIndex);
                indexed |= usesIndex;
                numbers[index] = raw;
                if (arithmeticError is not null) { eagerErrors.Add((arithmeticError, $"ISERROR({arithmeticError})")); }
            }
            else
            {
                var direct = end == start + 1 && tokens[start].Area is not null;
                raw = BindFinanceOperand(scope, "operand", argument, out var failure);
                numbers[index] = BindCalcNumberWithBlankCells(scope, "number", raw, reference ?? (direct ? raw : null));
                if (!direct && (failure ?? EagerOperandCondition(argument, raw, null)) is { } condition)
                { eagerErrors.Add((raw, condition)); }
            }
            if (reference is not null || computed)
            {
                sizes.Add((index, BindOperandExtent(scope, "rows", "ROWS", raw, null),
                    BindOperandExtent(scope, "columns", "COLUMNS", raw, null)));
            }
        }

        var rows = Maximum("rows", sizes.Select(size => size.Rows));
        var columns = Maximum("columns", sizes.Select(size => size.Columns));
        if (sizes.Count > 1)
        {
            // Each singleton axis broadcasts. Other exhausted axes contribute a coercion error.
            foreach (var (slot, height, width) in sizes)
            {
                var broadcast = $"0*_xlfn.SEQUENCE(IF({height}=1,{rows},{height}),IF({width}=1,{columns},{width}))";
                // Calc propagates an error passed directly as EXPAND's fill argument.
                var padded = scope.Bind("padded", $"_xlfn.EXPAND({numbers[slot]}+{broadcast},{rows},{columns},\"missing\")");
                numbers[slot] = scope.Bind("present", $"IF(ISTEXT({padded}),#VALUE!,{padded})");
            }
        }
        var result = BindDepreciation(scope, numbers[0], numbers[1], numbers[2],
            call.Name == "SYD" ? numbers[3] : null, pointwise: true, compactLiterals: indexed);
        foreach (var value in numbers) { result = $"IF(ISERROR({value}),{value},{result})"; }
        var eager = "0";
        for (var index = eagerErrors.Count - 1; index >= 0; index--)
        {
            var (raw, condition) = eagerErrors[index];
            eager = $"IF({condition},{raw},{eager})";
            result = $"IF({condition},{raw}+0*_xlfn.SEQUENCE({rows},{columns}),{result})";
        }
        var output = scope.Bind("value", result);
        scope.ArrayEagerError = $"IF({rows}*{columns}=1,{output},{eager})";
        var expression = scope.Finish(call, output, CompactVariableBalanceBindings);
        CheckNesting(expression, call.Name);
        return expression;

        string Maximum(string stem, IEnumerable<string> extents)
            => sizes.Count == 1 ? extents.First() : scope.Bind(stem, $"MAX({string.Join(',', extents)})");

        string? ArrayReference((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            if (end != start + 1) { return null; }
            var token = tokens[start];
            if (token.FinanceSlice is { } slice) { return slice.Reference(slice.Source); }
            return token.Area is { } area && IsDepreciationArea(area, pointwise: true) ? token.Text : null;
        }
    }

    private static string BindDepreciation(LetScope scope, string cost, string salvage, string life, string? period, bool pointwise,
        bool compactLiterals)
    {
        var (basis, basisPower) = compactLiterals && salvage == "0"
            ? BindNormalizedFinanceNumber(scope, "basis", cost, pointwise)
            : ScaledBasis();
        var (scaledLife, lifePower) = BindNormalizedFinanceNumber(scope, "life", life, pointwise);
        if (period is null)
        {
            var straightLine = BindRestoredFinanceValue(scope, $"{basis}/{scaledLife}", $"{basisPower}-{lifePower}");
            return $"IF(SIGN({life})=0,#DIV/0!,IFERROR({straightLine},#NUM!))";
        }

        var next = scope.Bind("next", $"STANDARDIZE(1,-{life},1)");
        var (scaledNext, nextPower) = BindNormalizedFinanceNumber(scope, "next", next, pointwise);
        var invalidLife = pointwise ? $"(SIGN({life})=0)+(SIGN({next})=0)" : $"OR(SIGN({life})=0,SIGN({next})=0)";
        if (compactLiterals && life == period)
        {
            // The remaining-life factor is exactly one when the period equals the life.
            var equalValue = BindRestoredFinanceValue(scope, $"2*{basis}/{scaledLife}/{scaledNext}", $"{basisPower}-{lifePower}-{nextPower}");
            return $"IF({invalidLife},#NUM!,IFERROR({equalValue},#NUM!))";
        }
        var (tail, tailPower, tailScale) = BindScaledFinanceDifference(scope, "tail", life, period, minimumUnit: true, pointwise);
        // Keep the error from subtracting the periods in case adding one cancels the leading difference.
        // Equal periods give a tail of exactly one even when its scaled value would be subnormal.
        var remainder = BindSumRemainder(scope, "tail", $"{life}/{tailScale}", $"-({period}/{tailScale})", tail);
        var equalPeriods = scope.Bind("equal", $"SIGN({tail})=0");
        var remaining = scope.Bind("remaining", $"IF({equalPeriods},1,STANDARDIZE(STANDARDIZE({tail},-1/{tailScale},1),-{remainder},1))");
        var (scaledRemaining, remainingPower) = BindNormalizedFinanceNumber(scope, "remaining", remaining, pointwise);
        var exponent = $"{basisPower}+{remainingPower}+IF({equalPeriods},0,{tailPower})-{lifePower}-{nextPower}";
        var value = BindRestoredFinanceValue(scope, $"2*{basis}*{scaledRemaining}/{scaledLife}/{scaledNext}", exponent);
        return $"IF({invalidLife},#NUM!,IFERROR({value},#NUM!))";

        (string Basis, string Power) ScaledBasis()
        {
            var (value, power, _) = BindScaledFinanceDifference(scope, "basis", cost, salvage, minimumUnit: false, pointwise);
            return (value, power);
        }
    }
}
