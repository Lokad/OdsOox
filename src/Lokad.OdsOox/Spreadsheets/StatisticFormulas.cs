using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private readonly record struct StatisticSample(string Expression, bool IsReferenceOrArray)
    {
        public FormulaArea? Area { get; init; }
        public bool IsScalarCell { get; init; }
        public bool MayReturnReference { get; init; }
    }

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
        foreach (var (start, end, nestedUnion) in SampleMembers(argument))
        {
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
            var singleArea = end == start + 1 ? tokens[start].Area : null;
            var isReferenceOrArray = singleArea is not null || end == start + 1 && tokens[start].ConstantArray;
            samples.Add(new(member.ToString(), isReferenceOrArray)
            {
                Area = singleArea,
                IsScalarCell = end == start + 1 && tokens[start] is { ScalarCell: true, ExplicitRange: false },
                MayReturnReference = end == start + 1 && tokens[start].MayReturnReference
            });
        }
        if (samples.Count == 1) { samples[0] = samples[0] with { Expression = StatisticData(argument, coerceText: false) }; }
        return samples;
    }

    private IEnumerable<(int Start, int End, bool NestedUnion)> SampleMembers((int Start, int End) argument)
    {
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
            yield return (start, end, nestedUnion);
        }
    }

    private string? CompileTrimmedMean(MappedCall call, string fraction)
    {
        var argument = call.Arguments[0];
        var data = TokenText(argument);
        var literal = TryNumericLiteral(call.Arguments[1], out var value) && value is >= 0 and < 1;
        List<StatisticSample>? stack = null;
        if (HasSampleUnion())
        {
            if (StatisticSamples(call.Name, argument) is not { } samples) { return null; }
            var sheet = samples[0].Area?.First.Sheet ?? context.Sheet;
            if (samples.Any(sample => sample.Area is not { } area
                || !string.Equals(area.First.Sheet ?? context.Sheet, sheet, StringComparison.OrdinalIgnoreCase)))
            { stack = samples; }
        }

        if (literal && stack is null)
        {
            var expression = $"TRIMMEAN({data},{fraction})";
            CheckNesting(expression, call.Name);
            return expression;
        }

        var prefix = "_xlpm.trim" + call.Opening.ToString(CultureInfo.InvariantCulture) + ".";
        var formula = new StatisticFormula(this, call);
        var cutoff = prefix + "p";
        // The source checks the cutoff before the sample. Excel can return a sample
        // error first, even when the cutoff is invalid.
        if (!literal) { formula.Bind(cutoff, $"({fraction})*1"); }
        if (stack is not null)
        {
            long cells = 0;
            var columns = new List<string>();
            foreach (var sample in stack)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (sample.Area is { } area)
                {
                    var rows = area.First.Row == 0 ? SheetGeometry.MaxRows : Math.Abs(area.Last.Row - area.First.Row) + 1;
                    var width = area.First.Column == 0 ? SheetGeometry.MaxColumns : Math.Abs(area.Last.Column - area.First.Column) + 1;
                    cells += (long)rows * width;
                    if (cells > SheetGeometry.MaxRows)
                    { return UnsupportedReference("A stacked TRIMMEAN sample exceeds the XLSX array row bound."); }
                }

                // Pack ranges from separate sheets into one column, preserving
                // blanks as text and keeping sample errors.
                var name = prefix + "s" + columns.Count.ToString(CultureInfo.InvariantCulture);
                formula.Bind(name, sample.Expression);
                var packed = $"_xlfn.TOCOL(IF(ISBLANK({name}),\"\",{name}))";
                columns.Add(sample.Area is not null ? packed : $"IF(ISREF({name}),{packed},#VALUE!)");
            }
            data = "_xlfn.VSTACK(" + string.Join(',', columns) + ")";
        }
        var result = $"TRIMMEAN({data},{(literal ? fraction : cutoff)})";
        return formula.Finish(literal ? result : $"IF(OR({cutoff}<0,{cutoff}>=1),#NUM!,{result})");

        bool HasSampleUnion()
        {
            var (start, end) = Unwrap(argument);
            var depth = 0;
            for (var index = start; index < end; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var token = tokens[index];
                if (token.Text.EndsWith('(')) { depth++; }
                else if (token.Text == ")") { depth--; }
                else if (token.UnionOperator && depth == 0) { return true; }
            }
            return false;
        }
    }
}
