using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompileMean(MappedCall call)
    {
        List<StatisticSample> samples = [];
        foreach (var argument in call.Arguments)
        {
            if (StatisticSamples(call.Name, argument) is not { } group) { return null; }
            samples.AddRange(group);
        }

        var prefix = "_xlpm.mean" + call.Opening.ToString(CultureInfo.InvariantCulture) + ".";
        var count = prefix + "n";
        var lowest = prefix + "low";
        var highest = prefix + "high";
        var estimate = prefix + "avg";
        var formula = new StatisticFormula(this, call);
        var index = 0;
        foreach (var sample in CoalesceLiterals())
        {
            var suffix = (index++).ToString(CultureInfo.InvariantCulture);
            var data = prefix + "d" + suffix;
            if (sample.IsReferenceOrArray)
            {
                formula.Bind(data, sample.Expression);
            }
            else
            {
                var raw = prefix + "r" + suffix;
                formula.Bind(raw, sample.Expression);
                // Only direct scalar results coerce. A cell or array retains its
                // typed contents, even if it has just one element.
                var scalar = $"AND(NOT(ISREF({raw})),IFERROR(ROWS({raw}),1)=1,IFERROR(COLUMNS({raw}),1)=1)";
                formula.Bind(data, $"IF({scalar},IF(ISLOGICAL({raw}),{raw}*1,IF(ISTEXT({raw}),#VALUE!,{raw})),{raw})");
            }
            formula.AddNumericSample(data, prefix + "m" + suffix);
        }
        formula.Bind(count, formula.CountNumbers());
        formula.Bind(highest, formula.Reduce("MAX", (data, numeric) => $"IF({numeric},{data},0)"));
        formula.Bind(lowest, formula.Reduce("MIN", (data, numeric) => $"IF({numeric},{data},{highest})"));

        if (call.Name == "GEOMEAN")
        {
            // Average logarithms to avoid overflowing or underflowing a product.
            var logarithms = formula.Reduce("SUM", (data, numeric) => $"SUMPRODUCT(IF({numeric},LN(IF({data}>0,{data},1)),0))");
            formula.Bind(estimate, $"{logarithms}/{count}");
            var positive = $"IF({estimate}<=LN({lowest}),{lowest},IF({estimate}>=LN({highest}),{highest},EXP({estimate})))";
            return formula.Finish($"IF({count}=0,#NUM!,IF({lowest}<0,SQRT(-1),IF({lowest}=0,0,{positive})))");
        }

        // The smallest positive sample keeps every scaled reciprocal at most
        // one. The mean cannot exceed the greatest sample, even after rounding.
        var weights = formula.Reduce("SUM", (data, numeric) => $"SUMPRODUCT(IF({numeric},{lowest}/IF({data}>0,{data},1),0))");
        formula.Bind(estimate, $"{weights}/{count}");
        var harmonic = $"IF({estimate}<={lowest}/{highest},{highest},{lowest}/{estimate})";
        return formula.Finish($"IF({count}=0,#NUM!,IF({lowest}<=0,SQRT(-1),{harmonic}))");

        IEnumerable<StatisticSample> CoalesceLiterals()
        {
            for (var first = 0; first < samples.Count;)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var sample = samples[first];
                if (!TryFiniteNumber(sample.Expression, out _))
                {
                    yield return sample;
                    first++;
                    continue;
                }

                var end = first + 1;
                while (end < samples.Count && TryFiniteNumber(samples[end].Expression, out _))
                { context.CancellationToken.ThrowIfCancellationRequested(); end++; }
                var numbers = new StringBuilder("{").Append(sample.Expression);
                for (var next = first + 1; next < end; next++) { numbers.Append(',').Append(samples[next].Expression); }
                yield return new(numbers.Append('}').ToString(), true);
                first = end;
            }
        }
    }
}
