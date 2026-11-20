namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private string? CompilePermutationWithRepetitions(MappedCall call)
    {
        RequireArguments(call, 2);
        if (!ScalarArguments(call)) { return null; }

        var nested = InLetComposition();
        var scope = new LetScope(CalendarPrefix(call, "_xlpm.pr.", nested), nested);
        var items = BindCalcScalarNumber(scope, "n", call.Arguments[0]);
        var chosen = BindCalcScalarNumber(scope, "k", call.Arguments[1]);
        var n = BindApproximateNonnegativeFloor(scope, "n", items);
        var k = BindApproximateNonnegativeFloor(scope, "k", chosen);
        // Handle 0^0 and zero or unit bases before POWER applies native domain checks.
        var expression = scope.Finish(call, $"IF(OR(SIGN({items})<0,SIGN({chosen})<0),#VALUE!,IF({k}=0,1,IF({n}<=1,{n},POWER({n},{k}))))");
        CheckNesting(expression, call.Name);
        return expression;
    }

    private static string BindApproximateNonnegativeFloor(LetScope scope, string stem, string value)
    {
        const string IntegerDouble = "4503599627370496"; // 2^52
        const string ApproximationLimit = "2199023255552"; // 2^41
        var prefix = scope.Prefix + stem;
        var magnitude = prefix + "arg";
        var bounded = prefix + "b";
        var scale = prefix + "s";
        var fraction = prefix + "frac";
        var dyadic = prefix + "d";

        scope.Bind(stem + "arg", $"ABS({value})");
        scope.Bind(stem + "b", $"MIN({magnitude},{IntegerDouble})");
        var floor = BindNonnegativeFloor(scope, stem, bounded);
        scope.Bind(stem + "s", $"POWER(10,14-INT(LOG10(MAX(0.1,{floor}))))");
        // Calc skips decimal approximation above 2^41 and for fractions with at most eleven binary places.
        scope.Bind(stem + "frac", $"STANDARDIZE({bounded},{floor},1)*2048");
        scope.Bind(stem + "d", $"SIGN(STANDARDIZE({fraction},QUOTIENT({fraction},1),1))=0");
        var crossed = RoundAcrossInteger(bounded, floor, scale);
        scope.Bind(stem + "whole", $"IF({magnitude}>={IntegerDouble},{magnitude},{floor}+IF(OR({magnitude}>{ApproximationLimit},{dyadic}),0,{crossed}))");
        return prefix + "whole";
    }
}
