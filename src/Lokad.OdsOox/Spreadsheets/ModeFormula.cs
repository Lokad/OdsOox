using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileModeSingle(MappedCall call, ReadOnlySpan<char> remaining)
    {
        var numericPrefix = call.Opening == 2 && tokens[0].NumericLiteral && tokens[1].Text == "+";
        var numericSuffix = call.Opening == 0 && remaining.Length > 1 && remaining[0] == '+'
            && TryFiniteNumber(remaining[1..].Trim(), out _);
        var whole = frames.Count == 1 && (numericSuffix || remaining.IsEmpty && (call.Opening == 0 || numericPrefix));
        var modeErrorPrimary = frames.Count == 2 && frames[1].Opening == 0 && call.Opening == 1
            && tokens[0].Text == "IFERROR(" && HasNumericModeErrorFallback(remaining);
        if (!IsCalcWorksheetFormula() || !(whole || modeErrorPrimary))
        { return UnsupportedReference("MODE.SNGL requires a complete scalar worksheet formula authored by Calc."); }
        if (call.Arguments.Count != 1 || !IsLocalModeColumn(call.Arguments[0]))
        { return UnsupportedReference("MODE.SNGL requires one explicit local sample column."); }

        var sample = Argument(call.Arguments[0]);
        var scope = new LetScope("_xlpm.mode.", nested: false);
        var data = scope.Bind("data", sample);
        var (firstError, values) = BindModeColumn(scope, data);
        var native = $"_xlfn.MODE.SNGL({sample})";
        var projected = scope.Finish($"IF({firstError}>0,INDEX({data},{firstError},1),_xlfn.IFNA(_xlfn.MODE.SNGL({values}),#VALUE!))",
            logical: false, out _);
        var excel = $"IF(ROWS({sample})=1,IF(ISERROR({sample}),{sample},#VALUE!),{projected})";
        var result = RenderLiveModeColumn(sample, native, excel);
        CheckNesting(result, "MODE.SNGL");
        // An ordinary formula implicitly intersects the sample masks in Excel.
        requiresSingleCellArray = true;
        return result;
    }

    private static bool HasNumericModeErrorFallback(ReadOnlySpan<char> remaining)
    {
        // A cell fallback can make the array return a Boolean. Calc reopens it as a number.
        remaining = remaining.TrimEnd();
        return remaining.Length > 2 && remaining[0] == ';' && remaining[^1] == ')'
            && TryFiniteNumber(remaining[1..^1].Trim(), out _);
    }

    private bool IsLocalModeColumn((int Start, int End) argument)
        => SingleSheetFormulaColumn(argument) is { First.Sheet: null, Last.Sheet: null }
            || IsExplicitLocalRelativeSingleton(argument);

    private string? CompileModeVector(MappedCall call, ReadOnlySpan<char> remaining)
    {
        if (call.Opening != 0 || !remaining.IsEmpty || !calcProducer || namedDefinition || validationScalar || validationRange
            || authoredMatrix is not { Columns: 1, Rows: > 1 } matrix)
        { return UnsupportedReference("MODE.MULT requires a complete Calc formula in an authored vertical array."); }
        if (call.Arguments.Count != 1 || !IsLocalModeColumn(call.Arguments[0]))
        { return UnsupportedReference("MODE.MULT requires one explicit local sample column."); }

        var sample = Argument(call.Arguments[0]);
        const string tooLong = "MODE.MULT requires an authored array whose ordinal projection fits the XLSX formula-size bound.";
        // Excel uses these legacy ordinals in two branches. SEQUENCE makes
        // Calc resave the result as a dynamic array and can detach error-valued followers.
        var positionArray = new StringBuilder("{");
        for (var row = 1; row <= matrix.Rows; row++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (row > 1) { positionArray.Append(';'); }
            positionArray.Append(Dimension(row));
            if (positionArray.Length + 1 > MaxFormulaLength / 2) { return UnsupportedReference(tooLong); }
        }
        var positions = positionArray.Append('}').ToString();
        var scope = new LetScope("_xlpm.mode.", nested: false);
        var data = scope.Bind("data", sample);
        var ordinal = scope.Bind("pos", positions);
        var (firstError, values) = BindModeColumn(scope, data);
        var modes = scope.Bind("modes", $"_xlfn.IFNA(_xlfn.MODE.MULT({values}),#VALUE!)");
        var error = scope.Bind("error", $"INDEX({data},MAX(1,{firstError}),1)");
        // Several modes keep their first-appearance order and pad with #N/A.
        // One mode or a sample error fills the entire authored vertical block.
        var multiple = $"IF(ROWS({modes})=1,INDEX({modes},1,1)+0*{ordinal},IFERROR(INDEX({modes},{ordinal},1),NA()))";
        var projected = scope.Finish($"IF({firstError}>0,{error}+0*{ordinal},{multiple})", logical: false, out _);
        var singleton = $"IF({positions}>0,IF(ISERROR({sample}),{sample},#VALUE!),NA())";
        var excel = $"IF(ROWS({sample})=1,{singleton},{projected})";
        // Calc can save a shrunken column as a scalar reference. Its native
        // formula keeps the scalar array result and error semantics on reopen.
        var calc = $"_xlfn.MODE.MULT({sample})";
        var result = RenderLiveModeColumn(sample, calc, excel);
        if (result.Length > MaxFormulaLength) { return UnsupportedReference(tooLong); }
        CheckNesting(result, "MODE.MULT");
        return result;
    }

    private static (string FirstError, string Values) BindModeColumn(LetScope scope, string data)
    {
        var firstError = scope.Bind("first", $"_xlfn.IFNA(MATCH(TRUE,ISERROR({data}),0),0)");
        var values = scope.Bind("values", $"IF({AggregateNumericEligibility(data)},--{data},\"\")");
        return (firstError, values);
    }

    private static string RenderLiveModeColumn(string sample, string calc, string excel)
        => $"IF(IFERROR(ISREF({sample}),FALSE()),IF({NativeBaseSupportsWideValues},{calc},{excel}),{MissingAreaReferenceError})";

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
