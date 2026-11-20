using System.Globalization;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private static bool IsCircularReciprocal(string name) => name is "COT" or "CSC" or "SEC";

    private string CompileCircularReciprocal(MappedCall call)
    {
        // Excel's native trigonometry has a smaller domain and can lose precision near poles.
        // Reduce the binary64 operand before using SIN, COS or TAN on [-π/4, π/4].
        const int wordBits = 22;
        const int radix = 1 << wordBits;
        const int mask = radix - 1;
        const int significandBits = 52;
        const int fractionWords = 8;
        const string limit = "POWER(2,64)";
        // floor((2/π) * 2^198), little-endian. Products and carries fit exactly in binary64.
        ReadOnlySpan<int> inverseHalfPi = [2363519, 1653827, 2984534, 908301, 3439949, 3942231, 1070247, 3597540, 2670176];
        var nested = InLetComposition();
        var prefix = CalendarPrefix(call, "_xlpm.t", nested);
        var scope = new LetScope(prefix, nested);
        var value = BindCalcScalarNumber(scope, "", call.Arguments[0], emptyTextIsZero: false);
        var magnitude = Bind("n", $"ABS({value})");
        var bounded = Bind("b", $"MAX(0.5,MIN({magnitude},{limit}))");

        // Log can round across a power of two. STANDARDIZE compares the exact difference,
        // including adjacent representable values that a worksheet comparison can equate.
        var guess = Bind("g", $"INT(LOG({bounded},2))");
        var below = DifferenceSign(bounded, $"POWER(2,{guess})");
        var above = DifferenceSign(bounded, $"POWER(2,{guess}+1)");
        var exponent = Bind("e", $"{guess}+IF({above}>=0,1,MIN(0,{below}))");
        var baseWord = Invariant(radix);
        var (upper, low) = Split("m", $"{bounded}/POWER(2,{exponent}-{significandBits})", baseWord, correctQuotient: true);
        var (high, middle) = Split("u", upper, baseWord);
        string[] significand = [low, middle, high];
        var product = new string[inverseHalfPi.Length + significand.Length];
        var carry = "0";
        for (var word = 0; word < product.Length - 1; word++)
        {
            List<string> terms = [carry];
            for (var limb = 0; limb < significand.Length; limb++)
            {
                var digit = word - limb;
                if ((uint)digit < (uint)inverseHalfPi.Length)
                { terms.Add(significand[limb] + "*" + Invariant(inverseHalfPi[digit])); }
            }
            (carry, product[word]) = Split("p" + Invariant(word), string.Join('+', terms), baseWord);
        }
        product[^1] = carry;

        // Locate the binary point in the fixed-point product. Only two bits of the integer
        // part are needed for the quadrant, possibly spanning the next word.
        var cut = Bind("t", $"{inverseHalfPi.Length * wordBits + significandBits}-{exponent}");
        var block = Bind("j", $"QUOTIENT({cut},{wordBits})");
        var offset = Bind("o", $"{cut}-{wordBits}*{block}");
        var scale = Bind("w", $"POWER(2,{offset})");
        var indices = string.Join(',', Enumerable.Range(1, product.Length + 1).Select(Invariant));
        var vector = Bind("vv", $"CHOOSE({{{indices}}},{string.Join(',', product)},0)");
        var (turns, partial) = Split("v", ProductWord(0), scale);
        var following = Bind("h", ProductWord(-1));
        var fraction = new string[fractionWords];
        for (var index = 0; index < fraction.Length; index++)
        { fraction[index] = Bind("k" + Invariant(index) + "w", ProductWord(index + 1)); }
        var roundUp = Bind("up", $"IF({offset}=0,{fraction[0]}>={radix / 2},{partial}>={scale}/2)");
        var quadrant = Bind("qu", $"IF({magnitude}<0.5,0,MOD({turns}+IF({offset}={wordBits - 1},2*MOD({following},2),0)+IF({roundUp},1,0),4))");

        // Complement the words before rounding to binary64 to retain the residual near a pole.
        var tail = string.Join('+', fraction.Select((word, index) => $"IF({roundUp},{mask}-{word},{word})/POWER(2,{wordBits * (index + 1)})"));
        var residual = $"(IF({roundUp},{scale}-1-{partial},{partial})+{tail}+IF({roundUp},POWER(2,-{wordBits * fractionWords}),0))/{scale}";
        var angle = Bind("z", $"IF({magnitude}<0.5,{magnitude},IF({roundUp},-1,1)*({residual})*PI()/2)");
        var evenQuadrant = $"MOD({quadrant},2)=0";
        var tangent = $"TAN({angle})";
        var sine = $"SIN({angle})";
        var cosine = $"COS({angle})";
        var result = call.Name switch
        {
            "COT" => $"SIGN({value})*IF({evenQuadrant},1/{tangent},-{tangent})",
            "CSC" => $"SIGN({value})*IF({quadrant}>=2,-1,1)/IF({evenQuadrant},{sine},{cosine})",
            _ => $"IF(OR({quadrant}=1,{quadrant}=2),-1,1)/IF({evenQuadrant},{cosine},{sine})"
        };
        if (call.Name != "SEC") { result = $"IF({magnitude}=0,#NUM!,{result})"; }
        var expression = scope.Finish(call, $"IF({DifferenceSign(magnitude, limit)}>0,#VALUE!,{result})");
        CheckNesting(expression, call.Name);
        return expression;

        string Bind(string name, string expression)
        {
            scope.Bind(name, expression);
            return scope.Prefix + name;
        }

        (string Quotient, string Remainder) Split(string name, string expression, string divisor, bool correctQuotient = false)
        {
            var number = Bind(name + "x", expression);
            var quotient = Bind(name + "q", $"QUOTIENT({number},{divisor})");
            // Calc can round the full significand's quotient to the next integer.
            if (!correctQuotient) { return (quotient, Bind(name + "r", $"MOD({number},{divisor})")); }
            quotient = Bind(name + "c", $"{quotient}+MIN(0,{DifferenceSign(number, $"{quotient}*{divisor}")})");
            return (quotient, Bind(name + "r", $"STANDARDIZE({number},{quotient}*{divisor},1)"));
        }

        string ProductWord(int relative)
        {
            var shift = 1 - relative;
            var index = shift > 0 ? block + "+" + Invariant(shift) : shift < 0 ? block + Invariant(shift) : block;
            return $"INDEX({vector},1,{index})";
        }

        static string DifferenceSign(string left, string right) => $"SIGN(STANDARDIZE({left},{right},1))";
        static string Invariant(int number) => number.ToString(CultureInfo.InvariantCulture);
    }
}
