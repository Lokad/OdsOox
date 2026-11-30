using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsStudentTest(string name) => name is "TTEST" or "COM.MICROSOFT.T.TEST";

    private string? CompileStudentTest(MappedCall call)
    {
        RequireArguments(call, 4);
        if (!CheckSingleWorksheetAreas(call, call.Name)) { return null; }

        var scope = new LetScope("_xlpm.tt" + call.Opening.ToString(CultureInfo.InvariantCulture) + ".", true, NextVariableBalanceBinding);
        var left = Sample(0, "left");
        var right = Sample(1, "right");
        var tailsLiteral = ExactSelector(2, 2);
        var kindLiteral = ExactSelector(3, 3);
        var (tailsRaw, _, tails) = Control(2, "tails", tailsLiteral);
        var (kindRaw, kindNumber, kind) = Control(3, "kind", kindLiteral);
        var x = left.Values;
        var y = right.Values;

        var result = kindLiteral switch
        {
            1 => Paired(),
            2 or 3 => Independent(),
            _ => $"IF({kind}=1,{Paired()},IF(OR({kind}=2,{kind}=3),{Independent()},#VALUE!))"
        };
        if (tailsLiteral is null) { result = $"IF(OR({tails}=1,{tails}=2),{result},#VALUE!)"; }
        // Evaluated argument errors precede coercion and domain checks.
        if (kindRaw is not null) { result = $"IF(ISERROR({kindRaw}),{kindRaw},IF(ISERROR({kindNumber}),{kindNumber},{result}))"; }
        if (tailsRaw is not null) { result = $"IF(ISERROR({tailsRaw}),{tailsRaw},{result})"; }
        result = PreserveComputedSampleError(call.Arguments[1], right.Raw, result);
        result = PreserveComputedSampleError(call.Arguments[0], left.Raw, result);
        var expression = scope.FinishCompact(call, result, CompactVariableBalanceBindings);
        if (namedDefinition)
        {
            // Defined names have no array-formula attribute to apply to the sample calculations.
            expression = $"SUMPRODUCT({expression})";
            call.GeneratedLet = null;
        }
        CheckNesting(expression, call.Name);
        arrayFormula = true;
        return expression;

        (string Raw, string Values, string Rows, string Columns) Sample(int index, string stem)
        {
            var operand = call.Arguments[index];
            var raw = scope.Bind(stem, Argument(operand), GeneratedLetOperand(operand) ?? GeneratedLetArithmetic(operand));
            var values = scope.Bind(stem + "Values", $"IF(ISBLANK({raw}),\"\",{NumericLogicals(raw)})");
            var extent = StaticOperandExtent(operand);
            return (raw, values, BindOperandExtent(scope, stem + "Rows", "ROWS", values, extent?.Rows),
                BindOperandExtent(scope, stem + "Columns", "COLUMNS", values, extent?.Columns));
        }

        int? ExactSelector(int index, int maximum)
            => TrySignedNumericLiteral(call.Arguments[index], out var value) && value >= 1 && value <= maximum
                && value == Math.Truncate(value) ? (int)value : null;

        (string? Raw, string? Number, string Selector) Control(int index, string stem, int? literal)
        {
            if (literal is { } known) { return (null, null, Dimension(known)); }
            var (raw, reference) = BindWorksheetScalarOperand(scope, stem, call.Arguments[index], pointwise: false);
            var number = BindCalcNumberWithBlankCells(scope, stem, raw, reference);
            // Four is already outside both selector domains.
            var bounded = scope.Bind("selector", $"MAX(0,MIN(4,{number}))");
            return (raw, number, BindApproximateFloorOfBoundedMagnitude(scope, "selector", bounded));
        }

        string Paired()
        {
            var sameShape = scope.Bind("same", $"AND({left.Rows}={right.Rows},{left.Columns}={right.Columns})");
            // A missing member excludes both positions before either sample value is inspected.
            var missing = scope.Bind("missing", $"IF({sameShape},{MissingPair(x, y)},1)");
            var errors = scope.Bind("pairedErrors", $"IF({missing},0,IF(ISERROR({x}),{x},IF(ISERROR({y}),{y},0)))");
            var count = scope.Bind("pairedCount", $"SUMPRODUCT(--({missing}=0))");
            var paired = $"IF({count}=0,#VALUE!,IF({count}=1,#DIV/0!,TTEST(IF({missing},\"\",{x}),IF({missing},\"\",{y}),{tails},1)))";
            paired = BindFirstColumnError(scope, errors, left.Rows, left.Columns, $"OR(ISERROR({errors}))", paired, "pair");
            return $"IF({sameShape},{paired},#VALUE!)";
        }

        string Independent()
        {
            var leftError = SampleError(left, "left");
            var rightError = SampleError(right, "right");
            var constant = $"AND(MAX({x})=MIN({x}),MAX({y})=MIN({y}))";
            var degenerate = $"IF({kind}=3,#VALUE!,IF(MAX({x})=MAX({y}),#NUM!,0))";
            var independent = $"IF(OR(COUNT({x})<2,COUNT({y})<2),#VALUE!,IF({constant},{degenerate},TTEST({x},{y},{tails},{kind})))";
            return $"IF(ISERROR({leftError}),{leftError},IF(ISERROR({rightError}),{rightError},{independent}))";
        }

        string SampleError((string Raw, string Values, string Rows, string Columns) sample, string stem)
        {
            var value = sample.Values;
            var error = BindFirstColumnError(scope, value, sample.Rows, sample.Columns, $"OR(ISERROR({value}))", "0", stem);
            return scope.Bind(stem + "Error", error);
        }

        string PreserveComputedSampleError((int Start, int End) argument, string value, string fallback)
        {
            var (first, last) = Unwrap(argument);
            if (last == first + 1 && tokens[first] is { Area: not null } or { ConstantArray: true }) { return fallback; }
            var error = scope.Bind("argumentError", $"IF(ISREF({value}),0,{ScalarResultError(value)})");
            return $"IF(ISERROR({error}),{error},{fallback})";
        }
    }
}
