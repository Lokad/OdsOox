namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsCombinatorialFunction(string name) => name is "COMBIN" or "COMBINA" or "PERMUT" or "PERMUTATIONA";

    private string? CompileCombinatorialFunction(MappedCall call)
    {
        RequireArguments(call, 2);
        if (!ScalarArguments(call)) { return null; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.pr.", nested), nested);
        var items = BindCalcScalarNumber(scope, "n", call.Arguments[0], emptyTextIsZero: false);
        var chosen = BindCalcScalarNumber(scope, "k", call.Arguments[1], emptyTextIsZero: false);
        // Excel can shorten a decimal constant to 15 digits when reading the formula.
        scope.Bind("boundary", "POWER(2,52)");
        var boundary = scope.Prefix + "boundary";
        var n = BindApproximateNonnegativeFloor(scope, "n", items, boundary);
        var k = BindApproximateNonnegativeFloor(scope, "k", chosen, boundary);
        var negative = $"SIGN({items})<0,SIGN({chosen})<0";
        string result;
        if (call.Name == "PERMUTATIONA")
        {
            // Handle 0^0 and zero or unit bases before POWER applies native domain checks.
            result = $"IF(OR({negative}),#VALUE!,IF({k}=0,1,IF({n}<=1,{n},POWER({n},{k}))))";
        }
        else
        {
            var outside = $"OR({negative},SIGN(STANDARDIZE({k},{n},1))>0)";
            // At least k! factors are present. The smallest product for k=171 exceeds binary64.
            result = call.Name == "PERMUT"
                ? $"IF({outside},#VALUE!,IF({k}=0,1,IF({k}>170,#NUM!,PRODUCT(_xlfn.SEQUENCE({k},1,{n},-1)))))"
                : BindCombination(scope, n, k, outside, call.Name == "COMBINA");
        }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private static string BindCombination(LetScope scope, string n, string k, string outside, bool withRepetitions)
    {
        var invalid = scope.Prefix + "invalid";
        var total = scope.Prefix + "total";
        var count = scope.Prefix + "count";
        scope.Bind("invalid", outside);
        // COMBINA(n,k) counts selections from n+k-1. Guard the addition for an invalid k.
        scope.Bind("total", withRepetitions ? $"IF({invalid},0,{n}+({k}-1))" : n);
        scope.Bind("count", $"MIN({k},STANDARDIZE({total},{k},1))");
        var factors = BindBinomialFactors(scope, total, count);
        var atZero = withRepetitions ? $"IF({n}=0,0,1)" : "1";
        return $"IF({invalid},#VALUE!,IF({k}=0,{atZero},{factors}))";
    }

    private static string BindBinomialFactors(LetScope scope, string total, string count)
    {
        var index = scope.Prefix + "index";
        // Symmetry makes the smallest product for count=515 equal to C(1030,515), which overflows.
        scope.Bind("index", $"_xlfn.SEQUENCE(MAX(1,MIN({count},514)))");
        // SUMPRODUCT supplies array evaluation for the ratios in a scalar worksheet formula.
        return $"IF({count}=0,1,IF({count}>=515,#NUM!,SUMPRODUCT(PRODUCT(({total}-{count}+{index})/{index}))))";
    }

    private static string BindApproximateNonnegativeFloor(LetScope scope, string stem, string value, string boundary)
    {
        const string ApproximationLimit = "2199023255552"; // 2^41
        var prefix = scope.Prefix + stem;
        var magnitude = prefix + "arg";
        var bounded = prefix + "b";
        var scale = prefix + "s";
        var fraction = prefix + "frac";
        var dyadic = prefix + "d";

        scope.Bind(stem + "arg", $"ABS({value})");
        scope.Bind(stem + "b", $"MIN({magnitude},{boundary})");
        var floor = BindNonnegativeFloor(scope, stem, bounded);
        scope.Bind(stem + "s", $"POWER(10,14-INT(LOG10(MAX(0.1,{floor}))))");
        // Calc skips decimal approximation above 2^41 and for fractions with at most eleven binary places.
        scope.Bind(stem + "frac", $"STANDARDIZE({bounded},{floor},1)*2048");
        scope.Bind(stem + "d", $"SIGN(STANDARDIZE({fraction},QUOTIENT({fraction},1),1))=0");
        var crossed = RoundAcrossInteger(bounded, floor, scale);
        var integral = $"SIGN(STANDARDIZE({magnitude},{boundary},1))>=0";
        var aboveApproximation = $"SIGN(STANDARDIZE({magnitude},{ApproximationLimit},1))>0";
        scope.Bind(stem + "whole", $"IF({integral},{magnitude},{floor}+IF(OR({aboveApproximation},{dyadic}),0,{crossed}))");
        return prefix + "whole";
    }
}
