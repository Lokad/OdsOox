using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileIntegerReduction(MappedCall call)
    {
        if (call.Arguments.Count == 1 && call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        var multiple = call.Name == "LCM";
        var neutral = multiple ? "1" : "0";
        var prefix = "_xlpm.ir" + call.Sequence.ToString(CultureInfo.InvariantCulture) + "_";
        var scope = new LetScope(prefix, InLetComposition());
        var operands = new List<(string Raw, bool Sequence, bool Dynamic, bool DirectCell)>();
        var eager = "0";
        foreach (var argument in call.Arguments)
        {
            if (argument.Start == argument.End)
            {
                operands.Add(("0", false, false, false));
                continue;
            }
            if (StatisticSamples(call.Name, argument) is not { } samples) { return null; }
            foreach (var sample in samples)
            {
                var stem = "a" + operands.Count.ToString(CultureInfo.InvariantCulture);
                var generated = samples.Count == 1 ? GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument) : null;
                var raw = scope.Bind(stem, sample.Expression, generated);
                var sequence = sample.IsReferenceOrArray && !sample.IsScalarCell;
                var checkShape = sample.MayReturnReference && !sample.IsReferenceOrArray;
                operands.Add((raw, sequence, checkShape, sample.IsScalarCell));
                if (!sample.IsReferenceOrArray && !checkShape && !IsLiteralOperandError(argument))
                {
                    var error = scope.Bind(stem + "err", ScalarResultError(raw));
                    eager = scope.Bind(stem + "e", $"IF(ISERROR({eager}),{eager},IF(ISERROR({error}),{error},0))");
                }
            }
        }

        string result;
        if (operands.Count <= 2 && operands.All(operand => !operand.Sequence && !operand.Dynamic))
        {
            var left = Scalar(0);
            if (operands.Count == 1) { result = left; }
            else
            {
                var right = Scalar(1);
                result = Pair(scope, right, left);
                arrayFormula = true;
            }
        }
        else
        {
            var state = prefix + "state";
            var item = prefix + "item";
            var pair = new LetScope(prefix, false);
            var name = scope.Bind("step", $"_xlfn.LAMBDA({state},{item},{pair.Finish(Pair(pair, state, Round(pair, "n", item)), false, out _)})");
            result = neutral;
            for (var index = operands.Count - 1; index >= 0; index--)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var (raw, sequence, checkShape, directCell) = operands[index];
                var stem = "s" + index.ToString(CultureInfo.InvariantCulture);
                var isRange = $"OR(ISREF({raw}),IFERROR(ROWS({raw}),1)>1,IFERROR(COLUMNS({raw}),1)>1)";
                var normalized = $"IF(ISBLANK({raw})+ISTEXT({raw}),{neutral},{raw})";
                if (sequence || checkShape)
                {
                    var data = sequence ? normalized : $"IF({isRange},{normalized},IF(ISTEXT({raw}),{CoerceCalcScalarText($"TRIM({raw})")},{raw}))";
                    result = scope.Bind(stem, $"_xlfn.REDUCE({result},{data},{name})");
                }
                else
                {
                    var value = CoerceScalar(stem, raw, directCell);
                    result = scope.Bind(stem, $"{name}({result},{value})");
                }
            }
            arrayFormula = true;
        }
        if (multiple) { result = $"IF({result}=-1,#NUM!,{result})"; }
        if (eager != "0") { result = $"IF(ISERROR({eager}),{eager},{result})"; }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        string Scalar(int index)
        {
            var stem = "n" + index.ToString(CultureInfo.InvariantCulture);
            var (raw, _, _, directCell) = operands[index];
            return raw == "0" ? raw : Round(scope, stem, CoerceScalar(stem, raw, directCell));
        }

        string CoerceScalar(string stem, string raw, bool directCell)
        {
            if (raw == "0") { return raw; }
            if (directCell) { return BindCalcNumberWithBlankCells(scope, stem, raw, directReference: true); }
            var number = BindCalcScalarCoercion(scope, stem, raw);
            return scope.Bind(stem + "val", $"IF(OR(IFERROR(ROWS({raw}),1)>1,IFERROR(COLUMNS({raw}),1)>1),#VALUE!,{number})");
        }

        static string Round(LetScope steps, string stem, string value)
        {
            var whole = BindApproximateNonnegativeFloor(steps, stem, value, Binary64IntegralLimit);
            return steps.Bind(stem + "int", $"IF(SIGN({value})<0,#VALUE!,{whole})");
        }

        string Pair(LetScope steps, string accumulated, string value)
        {
            // Strip only integers, using 2^52 to recover an exact binary64 integer.
            // Scaling leaves at most 54 bits, including one bit for logarithm rounding.
            var useWide = steps.Bind("wide", $"AND({accumulated}>0,{value}>0,MAX({accumulated},{value})>=1E14)");
            var border = steps.Bind("bound", Binary64IntegralLimit);
            var powers = steps.Bind("powers", $"IF({useWide},POWER(2,_xlfn.SEQUENCE(56,1,0)),1)");
            var left = OddPart(steps, "p", accumulated, border, powers, useWide);
            var right = OddPart(steps, "q", value, border, powers, useWide);
            var wide = $"GCD({left},{right})*MIN({accumulated}/{left},{value}/{right})";
            var divisor = $"IF({useWide},{wide},GCD({accumulated},{value}))";
            var zero = $"OR({accumulated}=0,{value}=0)";
            string result = multiple
                // An overflow can still be followed by a zero. Track it separately from operand errors.
                ? $"IF({zero},0,IF({accumulated}=-1,-1,IFERROR({value}/{divisor}*{accumulated},-1)))"
                : $"IF({accumulated}=0,{value},IF({value}=0,{accumulated},{divisor}))";
            return steps.Bind("pair", $"IF(ISERROR({accumulated}),{accumulated},IF(ISERROR({value}),{value},{result}))");
        }

        static string OddPart(LetScope steps, string stem, string value, string border, string powers, string useWide)
        {
            var unit = steps.Bind(stem + "u", $"IF({useWide},{value}/POWER(2,MAX(0,INT(LOG({value},2))-53)),1)");
            var candidates = steps.Bind(stem + "q", $"{unit}/{powers}");
            var rounded = $"STANDARDIZE(STANDARDIZE({border},-{candidates},1),{border},1)";
            var integral = $"({candidates}>=1)*((SIGN(STANDARDIZE({candidates},{border},1))>=0)"
                + $"+(SIGN(STANDARDIZE({rounded},{candidates},1))=0))";
            return steps.Bind(stem + "o", $"MIN(IF({integral},{candidates},{unit}))");
        }
    }
}
