using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileXor(MappedCall call)
    {
        if (call.Arguments.Count == 1 && call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        var prefix = "_xlpm.xo" + call.Sequence.ToString(CultureInfo.InvariantCulture) + ".";
        var scope = new LetScope(prefix, InLetComposition());
        var authoredArray = InAuthoredArrayCalculation();
        var constants = 0;
        List<string> counts = [];
        List<string> eager = [];
        List<string> failures = [];
        string? literalError = null;
        foreach (var argument in call.Arguments)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (argument.Start == argument.End) { constants += 2; continue; }
            var (start, end) = Unwrap(argument);
            if (IsLiteralOperandError(argument)) { literalError = tokens[start].Text; continue; }
            if (NumericLogicalLiteral(start, end) is { } logical) { constants += logical == "0" ? 2 : 3; continue; }
            if (TrySignedNumericLiteral(argument, out var number)) { constants += number == 0 ? 2 : 3; continue; }
            if (end == start + 1 && tokens[start].Text.StartsWith('"')) { failures.Add("#VALUE!"); continue; }
            if (StatisticSamples(call.Name, argument) is not { } samples) { return null; }
            List<string> group = [];
            foreach (var sample in samples)
            {
                var stem = "a" + counts.Count.ToString(CultureInfo.InvariantCulture);
                var operand = samples.Count == 1 && !authoredArray && ExplicitArithmeticAreaCount(argument, pointwise: false) > 0
                    ? BindScalarArithmetic(start, end, stem) : sample.Expression;
                var raw = scope.Bind(stem, operand);
                var numeric = $"ISNUMBER({raw})";
                var logicalValue = $"ISLOGICAL({raw})";
                var valid = $"({numeric}+{logicalValue}>0)";
                var score = $"2*{valid}+{numeric}*({raw}<>0)+(1-{numeric})*{logicalValue}*({raw}=TRUE())";
                if (sample.Area is { } area && IsSingleCell(area))
                {
                    group.Add(raw);
                    counts.Add(score);
                    continue;
                }
                var rows = scope.Bind(stem + "r", $"IFERROR(ROWS({raw}),1)");
                var columns = scope.Bind(stem + "c", $"IFERROR(COLUMNS({raw}),1)");
                var isReference = sample.Area is not null ? "TRUE()" : sample.IsReferenceOrArray ? "FALSE()"
                    : scope.Bind(stem + "ref", $"ISREF({raw})");
                var bad = $"ISERROR({raw})";
                var mask = sample.Area is not null ? bad : $"(({bad}+(1-{isReference})*(1-{valid}))>0)";
                var size = scope.Bind(stem + "z", $"{rows}*{columns}");
                // AGGREGATE and SUMPRODUCT evaluate their array expressions locally. The authored
                // argument can still use ordinary scalar intersection before these reductions.
                var ordinal = scope.Bind(stem + "p", $"IF(SUMPRODUCT(--{mask}),IFERROR(_xlfn.AGGREGATE(15,6,({ColumnMajorPositions(rows, columns)})/{mask},1),{size}),{size})");
                var position = CashFlowCoordinates(ordinal, rows, columns, columnOrder: true, vector: false);
                var selected = scope.Bind(stem + "x", $"IF({ordinal}<{size},INDEX({raw},{position}),0)");
                var first = sample.Area is not null ? selected : $"IF({ordinal}<{size},IF(ISERROR({selected}),{selected},#VALUE!),0)";
                if (!sample.IsReferenceOrArray)
                {
                    var scalar = $"AND(NOT({isReference}),{rows}*{columns}=1)";
                    eager.Add(scope.Bind(stem + "e", $"IF({scalar},{raw},0)"));
                }
                group.Add(scope.Bind(stem + "f", first));
                counts.Add($"SUMPRODUCT({score})");
            }
            failures.Add(group.Count == 1 ? group[0] : FirstExpressionError(group));
        }

        // A qualifying value contributes two for false or three for true. Zero marks an empty sample.
        if (constants != 0) { counts.Add(constants.ToString(CultureInfo.InvariantCulture)); }
        var total = counts.Count switch { 0 => "0", 1 => counts[0], _ => "SUM(" + string.Join(',', counts) + ")" };
        if (counts.Count > 255) { Limit("A translated XOR exceeds the XLSX argument bound after splitting reference unions."); }
        // Calc evaluates computed arguments first, then reads arguments from right to left.
        // Union members and rectangular samples retain their own order.
        if (literalError is null)
        {
            failures.Reverse();
            eager.AddRange(failures);
        }
        else { eager.Add(literalError); }
        if (eager.Count != 0)
        {
            var error = scope.Bind("failure", FirstExpressionError(eager));
            total = $"IF(ISERROR({error}),{error},{total})";
        }
        var sum = scope.Bind("total", total);
        var expression = scope.FinishLogical(call, $"IF({sum}=0,#VALUE!,MOD({sum},2)<>0)");
        CheckNesting(expression, call.Name);
        return expression;

        string BindScalarArithmetic(int first, int last, string stem)
        {
            // Another argument may require an array formula. Resolve these ordinary
            // worksheet intersections explicitly so arithmetic retains its scalar inputs.
            Dictionary<string, string> selected = new(StringComparer.Ordinal);
            var expression = new StringBuilder();
            for (var index = first; index < last; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var token = tokens[index];
                if (token.Area is { } area && !IsSingleCell(area))
                {
                    if (!selected.TryGetValue(token.Text, out var value))
                    {
                        var name = stem + "i" + selected.Count.ToString(CultureInfo.InvariantCulture) + ".";
                        value = BindWorksheetCellIntersection(scope, name, token).Value;
                        selected.Add(token.Text, value);
                    }
                    token = token with { Text = value };
                }
                AppendToken(expression, token);
            }
            return expression.ToString();
        }
    }
}
