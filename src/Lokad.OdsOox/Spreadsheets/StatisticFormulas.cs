using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct StatisticSample(string Expression, bool IsReferenceOrArray);

    private sealed class StatisticFormula(OpenFormula compiler, MappedCall call)
    {
        private readonly StringBuilder formula = new("_xlfn.LET(");
        private readonly List<(string Data, string Numeric)> samples = [];

        public void Bind(string name, string value)
        {
            formula.Append(name).Append(',').Append(value).Append(',');
            if (formula.Length > MaxFormulaLength)
            { compiler.Limit("A translated " + call.Name + " formula exceeds the XLSX formula-length bound."); }
        }

        public void AddNumericSample(string data, string mask)
        {
            Bind(mask, $"ISNUMBER({data})");
            samples.Add((data, mask));
        }

        public string Reduce(string function, Func<string, string, string> operand)
            => function + "(" + string.Join(',', samples.Select(sample => operand(sample.Data, sample.Numeric))) + ")";

        public string CountNumbers()
            => Reduce("SUM", (data, numeric) => $"SUMPRODUCT(IF({numeric},1,IF(ISERROR({data}),{data},0)))");

        public string Finish(string result)
        {
            var expression = formula.Append(result).Append(')').ToString();
            compiler.CheckNesting(expression, call.Name);
            compiler.arrayFormula = true;
            return expression;
        }
    }

    private List<StatisticSample>? StatisticSamples(string function, (int Start, int End) argument)
    {
        List<StatisticSample> samples = [];
        Stack<(int Start, int End)> pending = new();
        pending.Push(argument);
        while (pending.TryPop(out var part))
        {
            var (start, end) = Unwrap(part);
            var memberEnd = end;
            var depth = 0;
            var nestedUnion = false;
            for (var index = end - 1; index >= start; index--)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var token = tokens[index];
                if (token.Text == ")") { depth++; }
                else if (token.Text.EndsWith('(')) { depth--; }
                else if (token.UnionOperator)
                {
                    if (depth != 0) { nestedUnion = true; continue; }
                    pending.Push((index + 1, memberEnd));
                    memberEnd = index;
                }
            }
            if (memberEnd != end) { pending.Push((start, memberEnd)); continue; }
            if (nestedUnion)
            { Unsupported(function + " requires separate sample areas. A union embedded in another sample expression is omitted."); return null; }

            var member = new StringBuilder();
            for (var index = start; index < end; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var token = tokens[index];
                if (token.Area is { } area && !SameWorksheet(area))
                { Unsupported(function + " does not have a mapping for a sample spanning multiple worksheets."); return null; }
                // FinishArgument wraps a bare union for a single native argument. Each
                // extracted member is independently bound in LET and drops those outer flags.
                if (index == argument.Start) { token = token with { Before = false }; }
                if (index == argument.End - 1) { token = token with { After = false }; }
                AppendToken(member, token);
            }
            var isReferenceOrArray = end == start + 1 && (tokens[start].Area is not null || tokens[start].Text.StartsWith('{'));
            samples.Add(new(member.ToString(), isReferenceOrArray));
        }
        if (samples.Count == 1) { samples[0] = samples[0] with { Expression = StatisticData(argument, coerceText: false) }; }
        return samples;
    }
}
