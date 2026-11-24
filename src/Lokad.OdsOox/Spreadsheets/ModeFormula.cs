using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileMode(MappedCall call)
    {
        if (call.Arguments.Count == 1 && call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        var prefix = "_xlpm.mde" + call.Sequence.ToString(CultureInfo.InvariantCulture) + ".";
        var scope = new LetScope(prefix, InLetComposition());
        List<string> operands = [];
        List<string> eagerErrors = [];
        List<string> sampleErrors = [];
        string? literalError = null;
        foreach (var argument in call.Arguments)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (argument.Start == argument.End) { operands.Add("0"); continue; }
            if (IsLiteralOperandError(argument)) { literalError = tokens[Unwrap(argument).Start].Text; continue; }
            if (StatisticSamples(call.Name, argument) is not { } samples) { return null; }
            foreach (var sample in samples)
            {
                if (TryFiniteNumber(sample.Expression, out _)) { operands.Add(sample.Expression); continue; }

                var stem = "a" + operands.Count.ToString(CultureInfo.InvariantCulture);
                var generated = samples.Count == 1 ? GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument) : null;
                var raw = generated?.Program.ArrayEagerError is null ? scope.Bind(stem, sample.Expression, generated)
                    : BindReductionOperand(scope, stem, argument, generated);
                var values = $"IF(ISNUMBER({raw}),{raw},IF(ISLOGICAL({raw}),N({raw}),\"\"))";
                if (sample.Area is { } area && IsSingleCell(area))
                {
                    sampleErrors.Add(raw);
                    operands.Add($"TRANSPOSE({values})");
                    continue;
                }

                var rows = scope.Bind(stem + "r", $"IFERROR(ROWS({raw}),1)");
                var columns = scope.Bind(stem + "c", $"IFERROR(COLUMNS({raw}),1)");
                // Calc visits columns first. Excel's native MODE visits rows first.
                var error = BindFirstColumnError(scope, raw, rows, columns, $"OR(ISERROR({raw}))", "0", stem);
                if (!sample.IsReferenceOrArray)
                {
                    // An evaluated scalar string is an error. Reference and array samples skip text.
                    var sequence = scope.Bind(stem + "s", $"OR(ISREF({raw}),{rows}>1,{columns}>1)");
                    eagerErrors.Add(scope.Bind(stem + "e", generated?.Program.ArrayEagerError ?? $"IF({sequence},0,{raw})"));
                    error = $"IF({sequence},{error},IF(ISTEXT({raw}),#VALUE!,0))";
                }
                sampleErrors.Add(scope.Bind(stem + "f", error));
                // Excel and Calc both accept text placeholders inside array samples.
                var data = scope.Bind(stem + "v", values);
                operands.Add($"IF({rows}*{columns}=1,TRANSPOSE({data}),{data})");
            }
        }

        const int nativeArgumentLimit = 254;
        if (operands.Count > nativeArgumentLimit)
        {
            // Packing numeric literals changes neither their frequency nor the order of errors.
            var literals = operands.Where(operand => TryFiniteNumber(operand, out _)).ToArray();
            if (literals.Length > 1)
            {
                operands.RemoveAll(operand => TryFiniteNumber(operand, out _));
                operands.Add("{" + string.Join(',', literals) + "}");
            }
            if (operands.Count > nativeArgumentLimit) { Limit("A translated MODE exceeds Excel's 254-argument bound for MODE.MULT."); }
        }
        // Calc chooses the smallest tied mode. Excel's scalar modes choose the first.
        var native = operands.Count == 0 ? "#N/A" : "MIN(_xlfn.MODE.MULT(" + string.Join(',', operands) + "))";
        if (eagerErrors.Count != 0 || literalError is not null || sampleErrors.Count != 0)
        {
            // Computed errors take priority, then the last literal error, then errors read from samples.
            if (literalError is null) { eagerErrors.AddRange(sampleErrors); }
            else { eagerErrors.Add(literalError); }
            var error = scope.Bind("failure", FirstExpressionError(eagerErrors));
            native = $"IF(ISERROR({error}),{error},{native})";
        }
        var result = scope.Count == 0 ? native : scope.Finish(call, native);
        CheckNesting(result, call.Name);
        arrayFormula = true;
        return result;
    }
}
