using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    // A valid selection of k items contains a product at least as large as k!.
    private const int MaxPermutationProductCount = 170; // 171! exceeds binary64.

    private static bool IsCombinatorialFunction(string name) => name is "COMBIN" or "COMBINA" or "PERMUT" or "PERMUTATIONA";
    private static bool IsArrayCombinatorialFunction(string name) => name is "PERMUT" or "PERMUTATIONA";

    private string? CompileCombinatorialFunction(MappedCall call, ReadOnlySpan<char> remaining)
    {
        RequireArguments(call, 2);
        if (IsArrayCombinatorialFunction(call.Name) && InArrayCalculation()
            && (!IsScalarTest(call.Arguments[0]) || !IsScalarTest(call.Arguments[1])))
        { return CompileCombinatorialArray(call, remaining); }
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
            result = $"IF(OR({negative}),#VALUE!,{PermutationPower(n, k)})";
        }
        else
        {
            var outside = $"OR({negative},SIGN(STANDARDIZE({k},{n},1))>0)";
            result = call.Name == "PERMUT"
                ? $"IF({outside},#VALUE!,IF({k}=0,1,IF({k}>{MaxPermutationProductCount},#NUM!,PRODUCT(_xlfn.SEQUENCE({k},1,{n},-1)))))"
                : BindCombination(scope, n, k, outside, call.Name == "COMBINA");
        }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private string CompileCombinatorialArray(MappedCall call, ReadOnlySpan<char> remaining)
    {
        var repetition = call.Name == "PERMUTATIONA";
        double? fixedCount = !repetition && TrySignedNumericLiteral(call.Arguments[1], out var literal) && literal == Math.Truncate(literal)
            ? literal : null;
        var scope = repetition ? new LetScope(CalendarPrefix(call, PermutationArrayBindingPrefix, nested: true), nested: true)
            : new LetScope(PermutationProductBindingPrefix, true, NextPermutationBinding);
        var rawItems = BindOperand("n", call.Arguments[0]);
        if (fixedCount is { } count)
        { return Finish(BindFixedPermutationProduct(scope, call, BindCalcNumberWithBlankCells(scope, "n", rawItems), count)); }

        var rawChosen = BindOperand("k", call.Arguments[1]);
        var items = BindCalcNumberWithBlankCells(scope, "n", rawItems);
        var chosen = BindCalcNumberWithBlankCells(scope, "k", rawChosen);
        var first = DescribeCombinatorialOperand(call.Arguments[0], rawItems);
        var second = DescribeCombinatorialOperand(call.Arguments[1], rawChosen);
        var permutation = new LivePermutation(scope, scope.Count, items, chosen, first, second, !hasPermutationProduct);
        if (!repetition && FindPermutationProduct(call, remaining) is { } product)
        {
            var factor = new PermutationFactor(call, permutation);
            product.Factors.Add(factor);
            call.ProductFactor = factor;
            // The first factor retains its ordinary translation. Later factors
            // are rendered by the reducer after it checks the complete argument.
            if (product.Factors.Count > 1) { return ""; }
        }
        else if (!repetition && FindPermutationConsumer(call, remaining) is { } capture)
        {
            var parent = capture.Consumer;
            var prepared = new PermutationArgument(parent.Arguments.Count, permutation);
            if (capture.Earlier is { } earlier)
            {
                // The consumer renders both operands in one LET and applies
                // the formula limit to that expression.
                var shared = parent.SharedPermutations ??= [earlier];
                shared.Add(prepared);
                return "";
            }
            parent.FirstPermutation = prepared;
        }
        return RenderArrayPermutation(call, permutation, repetition);

        string BindOperand(string stem, (int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            // Calc imports a bare #REF! in a generated LET as an unknown name.
            return !repetition && end == start + 1 && tokens[start].Text == "#REF!"
                ? scope.Bind(stem + "raw", ReferenceErrorFormula)
                : BindCalcScalarOperand(scope, stem, argument);
        }

        string Finish(string result)
        {
            var expression = scope.Finish(call, result);
            CheckNesting(expression, call.Name);
            return expression;
        }
    }

    private string RenderArrayPermutation(MappedCall call, LivePermutation permutation, bool repetition)
    {
        var (scope, _, items, chosen, first, second, shortNames) = permutation;
        var n = BindApproximateNonnegativeFloor(scope, "n", items, Binary64IntegralLimit, pointwise: true);
        var k = BindApproximateNonnegativeFloor(scope, "k", chosen, Binary64IntegralLimit, pointwise: true);
        var number = repetition ? $"IF({NegativePermutationOperands(items, chosen)},#VALUE!,{PermutationPower(n, k)})"
            : GuardPermutationDomain(items, chosen, n, k, BindPermutationProduct(scope, n, k, shortNames, compact: false));
        var numberOrError = KeepCombinatorialCoercionError(items, chosen, number);
        var result = KeepCombinatorialEagerError(first, second, items, chosen, numberOrError);
        if (!first.IsScalar && !second.IsScalar
            && !(first.Extent is { } a && second.Extent is { } b && BroadcastCompatible(a.Rows, b.Rows) && BroadcastCompatible(a.Columns, b.Columns)))
        {
            result = KeepMissingArrayPositions(scope, items, chosen, result, null, null);
        }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private readonly record struct CombinatorialOperand(string Raw, string Reference, (int Rows, int Columns)? Extent,
        (int Rows, int Columns)? ComputedExtent, string? AreaText, bool IsScalar, bool IsLiteralError)
    {
        public bool IsArea => Extent is not null;
    }

    private CombinatorialOperand DescribeCombinatorialOperand((int Start, int End) argument, string raw)
    {
        var (start, end) = Unwrap(argument);
        // Calc's LET can coerce an INDEX result to a value, so test the call for reference identity.
        var reference = end == start + 1 && tokens[start].Text.StartsWith("INDEX(", StringComparison.Ordinal)
            ? tokens[start].Text : raw;
        var computed = end == start + 1 ? tokens[start].ComputedExtent : null;
        var extent = StaticOperandExtent(argument);
        return new(raw, reference, extent, computed, extent is not null ? tokens[start].Text : null,
            IsScalarTest(argument), IsLiteralOperandError(argument));
    }

    private static string NegativePermutationOperands(string items, string chosen) => $"(SIGN({items})<0)+(SIGN({chosen})<0)";

    private static string GuardPermutationDomain(string items, string chosen, string n, string k, string number)
        => $"IF({NegativePermutationOperands(items, chosen)}+(SIGN(STANDARDIZE({k},{n},1))>0),#VALUE!,{number})";

    // The count is coerced first. Scalar expression errors occur before matrix coercion.
    private static string KeepCombinatorialCoercionError(string items, string chosen, string number)
        => $"IF(ISERROR({chosen})+ISERROR({items}),IF(ISERROR({chosen}),{chosen},{items}),{number})";

    private static string KeepCombinatorialEagerError(CombinatorialOperand first, CombinatorialOperand second,
        string items, string chosen, string result)
    {
        if (!first.IsLiteralError) { return KeepEagerScalarError(first, chosen, result); }
        return KeepEagerScalarError(second, items, $"IF(1+ISERROR({chosen}),{first.Raw},0)");

        static string KeepEagerScalarError(CombinatorialOperand operand, string peer, string fallback)
        {
            if (operand.IsArea) { return fallback; }
            var error = PairedEagerOperandError(operand.Raw, peer, operand.Reference);
            if (!operand.IsScalar)
            {
                var shape = $"ISERROR({operand.Raw})";
                error = $"({error})*(IFERROR(ROWS({shape})*COLUMNS({shape}),1)=1)";
            }
            return $"IF({error},{operand.Raw},{fallback})";
        }
    }

    private string NextPermutationBinding()
    {
        // The compiler can merge adjacent LETs. Allocate distinct names across the entire formula.
        var index = permutationBindings++;
        if (index < 26) { return PermutationProductBindingPrefix + (char)('a' + index); }
        if (index < 52) { return ExtraPermutationProductBindingPrefix + (char)('a' + index - 26); }
        return ExtraPermutationProductBindingPrefix + "_" + index.ToString(CultureInfo.InvariantCulture);
    }

    private string BindFixedPermutationProduct(LetScope scope, MappedCall call, string items, double count)
    {
        if (count < 0) { return $"IF(ISERROR({items}),{items},#VALUE!)"; }
        if (count == 0) { return $"IF(SIGN({items})<0,#VALUE!,1)"; }
        var n = BindApproximateNonnegativeFloor(scope, "n", items, Binary64IntegralLimit, pointwise: true);
        var k = Argument(call.Arguments[1]);
        var outside = $"(SIGN({items})<0)+(SIGN(STANDARDIZE({k},{n},1))>0)";
        if (count > MaxPermutationProductCount) { return $"IF({outside},#VALUE!,#NUM!)"; }
        // Calc starts at n and then multiplies from the smallest remaining factor.
        var product = new StringBuilder(n);
        for (var offset = (int)count - 1; offset > 0; offset--)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            product.Append(CultureInfo.InvariantCulture, $"*({n}-{offset})");
        }
        return $"IF({outside},#VALUE!,{product})";
    }

    private string BindPermutationProduct(LetScope scope, string n, string k, bool shortNames, bool compact)
    {
        // Reserve three single-letter names for the first product's repeated operands.
        hasPermutationProduct = true;
        var basis = BindFactorOperand("j", n);
        var count = BindFactorOperand("u", k);
        var start = BindFactorOperand("w", $"{basis}-{count}");
        var factors = new StringBuilder(basis);
        for (var offset = 1; offset < MaxPermutationProductCount; offset++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            // Subtract once from the original base if rounding n-k might lose
            // a bit. A base above 2^53 already overflows at 20 factors.
            if (compact) { factors.Append("*("); }
            else { factors.Append(CultureInfo.InvariantCulture, $"*IF({count}>{offset},"); }
            if (offset < 20) { factors.Append(CultureInfo.InvariantCulture, $"{basis}+({offset}-{count})"); }
            else { factors.Append(CultureInfo.InvariantCulture, $"{start}+{offset}"); }
            if (compact) { factors.Append(CultureInfo.InvariantCulture, $")^({count}>{offset})"); }
            else { factors.Append(",1)"); }
        }
        var value = scope.Bind("product", factors.ToString());
        return $"IF({count}=0,1,IF({count}>{MaxPermutationProductCount},#NUM!,{value}))";

        string BindFactorOperand(string name, string expression)
            => shortNames ? scope.BindName("_xlpm." + name, expression) : scope.Bind(name, expression);
    }

    // Handle zero selections and zero or unit bases before the consumer applies POWER.
    private static string PermutationPower(string n, string k) => $"IF({k}=0,1,IF({n}<=1,{n},POWER({n},{k})))";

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
}
