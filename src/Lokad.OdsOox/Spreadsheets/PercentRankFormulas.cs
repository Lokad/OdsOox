using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompilePercentRank(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 3 || arguments[0].Start == arguments[0].End || arguments[1].Start == arguments[1].End)
        { Invalid(); }
        if (StatisticSamples(call.Name, arguments[0]) is not { } samples) { return null; }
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
        var formula = new StatisticFormula(this, call);
        formula.Bind(places, $"INT(({precision})*1)");
        formula.Bind(sought, $"({TokenText(arguments[1])})*1");
        for (var index = 0; index < samples.Count; index++)
        {
            var suffix = index.ToString(CultureInfo.InvariantCulture);
            var data = prefix + "d" + suffix;
            var numeric = prefix + "m" + suffix;
            formula.Bind(data, samples[index].Expression);
            formula.AddNumericSample(data, numeric);
        }

        // Count numbers and keep source errors in the calculation. The same type mask
        // excludes blanks, text and distinct logicals from the counts and both neighbors.
        formula.Bind(count, formula.CountNumbers());
        formula.Bind(below, formula.Reduce("SUM", (data, numeric) => $"SUMPRODUCT(IF({numeric},IF({data}<{sought},1,0),0))"));
        formula.Bind(highest, formula.Reduce("MAX", (data, numeric) => $"IF({numeric},{data},{sought})"));
        formula.Bind(lowest, formula.Reduce("MIN", (data, numeric) => $"IF({numeric},{data},{sought})"));
        formula.Bind(upper, formula.Reduce("MIN", (data, numeric) => $"IF({numeric},IF({data}>={sought},{data},{highest}),{highest})"));
        formula.Bind(lower, formula.Reduce("MAX", (data, numeric) => $"IF({numeric},IF({data}<{sought},{data},{lowest}),{lowest})"));

        // An exact tie takes the first position. An interpolated rank starts at
        // the last position below the sought value. Half-scale opposite signs
        // to avoid overflowing the distance between finite endpoints.
        var exclusive = call.Name == "COM.MICROSOFT.PERCENTRANK.EXC";
        var divisor = exclusive ? $"({count}+1)" : $"({count}-1)";
        var exact = exclusive ? $"({below}+1)/{divisor}" : $"{below}/{divisor}";
        var fraction = $"IF(AND({lower}<0,{upper}>0),({sought}/2-{lower}/2)/({upper}/2-{lower}/2),({sought}-{lower})/({upper}-{lower}))";
        var interpolated = exclusive ? $"({below}+{fraction})/{divisor}" : $"({below}-1+{fraction})/{divisor}";
        formula.Bind(rank, $"IF(OR({count}=0,{below}={count}),#VALUE!,IF({sought}={upper},IF({count}=1,1,{exact}),IF({below}=0,#VALUE!,{interpolated})))");
        formula.Bind(decimals, $"IF({rank}=0,0,{places}-1-INT(LOG10({rank})))");
        // The limit retains Calc's error when the decimal scale exceeds the finite exponent range.
        return formula.Finish($"IF(ISERROR({sought}),{sought},IF({places}<1,SQRT(-1),IF({decimals}>308,#NUM!,ROUND({rank},{decimals}))))");
    }
}
