using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompilePercentRank(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 3 || arguments[0].Start == arguments[0].End || arguments[1].Start == arguments[1].End)
        { Invalid(); }
        if (PercentRankSamples(arguments[0]) is not { } samples) { return null; }
        var precision = arguments.Count == 2 ? "3"
            : arguments[2].Start == arguments[2].End ? "0" : TokenText(arguments[2]);
        var prefix = "_xlpm.pr" + call.Opening.ToString(CultureInfo.InvariantCulture) + ".";
        var places = prefix + "p";
        var sought = prefix + "x";
        var count = prefix + "n";
        var below = prefix + "b";
        var highest = prefix + "max";
        var lowest = prefix + "min";
        var upper = prefix + "hi";
        var lower = prefix + "lo";
        var rank = prefix + "rank";
        var decimals = prefix + "digits";
        var formula = new StringBuilder("_xlfn.LET(");
        var areas = new List<(string Data, string Numeric)>();
        Bind(places, $"INT(({precision})*1)");
        Bind(sought, $"({TokenText(arguments[1])})*1");
        for (var index = 0; index < samples.Count; index++)
        {
            var suffix = index.ToString(CultureInfo.InvariantCulture);
            var data = prefix + "d" + suffix;
            var numeric = prefix + "m" + suffix;
            Bind(data, samples[index]);
            Bind(numeric, $"ISNUMBER({data})");
            areas.Add((data, numeric));
        }

        // Count numbers and keep source errors in the calculation. The same type mask
        // excludes blanks, text and distinct logicals from the counts and both neighbors.
        Bind(count, AcrossSamples("SUM", (data, numeric) => $"SUMPRODUCT(IF({numeric},1,IF(ISERROR({data}),{data},0)))"));
        Bind(below, AcrossSamples("SUM", (data, numeric) => $"SUMPRODUCT(IF({numeric},IF({data}<{sought},1,0),0))"));
        Bind(highest, AcrossSamples("MAX", (data, numeric) => $"IF({numeric},{data},{sought})"));
        Bind(lowest, AcrossSamples("MIN", (data, numeric) => $"IF({numeric},{data},{sought})"));
        Bind(upper, AcrossSamples("MIN", (data, numeric) => $"IF({numeric},IF({data}>={sought},{data},{highest}),{highest})"));
        Bind(lower, AcrossSamples("MAX", (data, numeric) => $"IF({numeric},IF({data}<{sought},{data},{lowest}),{lowest})"));

        // An exact tie takes the first position. An interpolated rank starts at
        // the last position below the sought value. Half-scale opposite signs
        // to avoid overflowing the distance between finite endpoints.
        var exclusive = call.Name == "COM.MICROSOFT.PERCENTRANK.EXC";
        var divisor = exclusive ? $"({count}+1)" : $"({count}-1)";
        var exact = exclusive ? $"({below}+1)/{divisor}" : $"{below}/{divisor}";
        var fraction = $"IF(AND({lower}<0,{upper}>0),({sought}/2-{lower}/2)/({upper}/2-{lower}/2),({sought}-{lower})/({upper}-{lower}))";
        var interpolated = exclusive ? $"({below}+{fraction})/{divisor}" : $"({below}-1+{fraction})/{divisor}";
        Bind(rank, $"IF(OR({count}=0,{below}={count}),#VALUE!,IF({sought}={upper},IF({count}=1,1,{exact}),IF({below}=0,#VALUE!,{interpolated})))");
        Bind(decimals, $"IF({rank}=0,0,{places}-1-INT(LOG10({rank})))");
        // The limit retains Calc's error when the decimal scale exceeds the finite exponent range.
        formula.Append($"IF(ISERROR({sought}),{sought},IF({places}<1,SQRT(-1),IF({decimals}>308,#NUM!,ROUND({rank},{decimals})))))");
        var expression = formula.ToString();
        CheckNesting(expression, call.Name);
        arrayFormula = true;
        return expression;

        void Bind(string name, string value)
        {
            formula.Append(name).Append(',').Append(value).Append(',');
            if (formula.Length > MaxFormulaLength) { Limit("A translated percentage rank exceeds the XLSX formula-length bound."); }
        }

        string AcrossSamples(string function, Func<string, string, string> operand)
            => function + "(" + string.Join(',', areas.Select(area => operand(area.Data, area.Numeric))) + ")";
    }

    private List<string>? PercentRankSamples((int Start, int End) argument)
    {
        List<string> samples = [];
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
            { Unsupported("Percentage rank requires separate sample areas. A union embedded in another sample expression is omitted."); return null; }

            var member = new StringBuilder();
            for (var index = start; index < end; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var token = tokens[index];
                if (token.Area is { } area && !SameWorksheet(area))
                { Unsupported("Percentage rank does not have a mapping for a sample spanning multiple worksheets."); return null; }
                // FinishArgument wraps a bare union for a single native argument. Each
                // extracted member is independently bound in LET and drops those outer flags.
                if (index == argument.Start) { token = token with { Before = false }; }
                if (index == argument.End - 1) { token = token with { After = false }; }
                AppendToken(member, token);
            }
            samples.Add(member.ToString());
        }
        if (samples.Count == 1) { samples[0] = StatisticData(argument, coerceText: false); }
        return samples;
    }
}
