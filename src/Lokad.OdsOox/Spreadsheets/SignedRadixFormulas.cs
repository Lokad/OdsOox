using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string SignedRadixBindingPrefix = "_xlpm.sr";

    private static bool IsSignedRadixFunction(string name) => name is "BIN2DEC" or "BIN2HEX" or "BIN2OCT"
        or "DEC2BIN" or "DEC2HEX" or "DEC2OCT" or "HEX2BIN" or "HEX2DEC" or "HEX2OCT" or "OCT2BIN" or "OCT2DEC" or "OCT2HEX";

    private static bool HasSignedRadixSyntax(string formula) =>
        formula.Contains("2BIN(", StringComparison.OrdinalIgnoreCase) || formula.Contains("2DEC(", StringComparison.OrdinalIgnoreCase)
        || formula.Contains("2HEX(", StringComparison.OrdinalIgnoreCase) || formula.Contains("2OCT(", StringComparison.OrdinalIgnoreCase);

    private string? CompileSignedRadix(MappedCall call)
    {
        var sourceRadix = SignedRadix(call.Name.AsSpan(0, 3));
        var targetRadix = SignedRadix(call.Name.AsSpan(4));
        var acceptsWidth = targetRadix != 10;
        if (call.Arguments.Count < 1 || call.Arguments.Count > (acceptsWidth ? 2 : 1)
            || call.Arguments[0].Start == call.Arguments[0].End) { Invalid(); }
        if (!ScalarOperandsStayWithinSheets(call)) { return null; }
        if (namedDefinition || validationScalar || validationRange)
        { return UnsupportedReference(call.Name + " requires a worksheet formula to preserve array evaluation."); }

        var prefix = SignedRadixBindingPrefix + Dimension(call.Sequence) + "_";
        var binding = 0;
        var scope = new LetScope(prefix, nested: true, () => prefix + Dimension(binding++));
        var input = call.Arguments[0];
        var (start, end) = Unwrap(input);
        var constantMatrix = end == start + 1 && tokens[start].ConstantArray;
        var pointwise = InArrayCalculation() && (constantMatrix || end > start + 1 && !IsScalarTest(input));
        var (raw, reference) = ReadInput();
        var hasWidth = call.Arguments.Count == 2 && call.Arguments[1].Start != call.Arguments[1].End;
        var widthValue = hasWidth ? ReadWidth(call.Arguments[1]) : "\"\"";
        var result = "#VALUE!";
        if (widthValue != result)
        {
            var number = sourceRadix == 10 ? ReadDecimal() : ReadDigits();
            result = acceptsWidth ? FormatTarget(number) : number;
            result = $"IF(ISERROR({raw}),{raw},{result})";
        }
        if (hasWidth)
        {
            // The add-in reads the width before the number. An eager error
            // in the number expression can have occurred before either read.
            if (widthValue != "#VALUE!") { result = $"IF(ISERROR({widthValue}),{widthValue},{result})"; }
            if (reference is null)
            { result = PreserveEagerOperandError(input, raw, result, pointwise ? widthValue : null); }
        }
        usesGeneratedText |= acceptsWidth;
        requiresSingleCellArray = true;
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        (string Value, string? Reference) ReadInput()
        {
            // Calc's add-ins intersect worksheet references at the call site.
            // They can also apply pointwise to a constant matrix, which has no address.
            if (end == start + 1) { return BindWorksheetScalarOperand(scope, "v.", input, pointwise: false); }
            if (tokens.FindIndex(start, end - start, static token => token.Text.EndsWith('(')) >= 0)
            { return BindWorksheetScalarOperand(scope, "v.", input, pointwise); }
            StringBuilder? arguments = null;
            var next = start;
            for (var index = start; index < end; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var token = tokens[index];
                if (token.Area is not { } area || IsSingleCell(area)) { continue; }
                arguments ??= new();
                arguments.Append(TokenText((next, index)));
                arguments.Append(BindWorksheetScalarOperand(scope, "v" + Dimension(index - start) + ".", (index, index + 1), pointwise: false).Value);
                next = index + 1;
            }
            if (arguments is null) { return BindWorksheetScalarOperand(scope, "v.", input, pointwise); }
            arguments.Append(TokenText((next, end)));
            return (scope.Bind("input", arguments.ToString()), null);
        }

        string ReadWidth((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            if (end == start + 1 && tokens[start].Text.StartsWith('{')) { return "#VALUE!"; }
            var value = BindCalcScalarOperand(scope, "w.", argument);
            var size = $"IFERROR(ROWS({value})*COLUMNS({value}),1)";
            // Calc reads an empty literal cell as zero. A value expression can supply empty text.
            var selected = ReferenceSelectionTest(argument, includeAreas: true);
            var scalar = selected == "FALSE()" ? value
                : $"IF({selected},IF({value}=\"\",IF(IFERROR(_xlfn.ISFORMULA({Argument(argument)}),FALSE()),{value},0),{value}),{value})";
            return scope.Bind("w", $"IF({size}=1,{scalar},#VALUE!)");
        }

        string ReadDecimal()
        {
            var numericMatrix = constantMatrix && tokens[start].Text.AsSpan().IndexOfAny("\"#TF") < 0;
            var value = numericMatrix || IsNumericOperand(input)
                ? raw : BindSignedRadixNumber(scope, "n.", raw, reference, pointwise);
            var magnitude = scope.Bind("m", $"ABS({value})");
            var rounding = BindApproximateFloorOfMagnitude(scope, "nq.", magnitude, Binary64IntegralLimit, pointwise);
            var signed = $"SIGN({value})*{rounding}";
            if (targetRadix == 16)
            {
                // DEC2HEX floors negative fractions. The narrower add-ins take an integer argument.
                var residual = $"SIGN(STANDARDIZE({magnitude},{rounding},1))>0";
                var scale = BindIntegerScale(scope, "nh.", rounding, pointwise);
                var dyadic = BindDyadicFraction(scope, "nh.", magnitude, rounding, pointwise);
                var half = $"SIGN(STANDARDIZE({magnitude}*{scale},{rounding}*{scale}+0.5,1))>=0";
                signed = $"IF((SIGN({value})<0)*({residual}),-({rounding}+(({rounding}=0)+{dyadic}+({half})>0)),{signed})";
            }
            return scope.Bind("n", signed);
        }

        string ReadDigits()
        {
            var radix = Dimension(sourceRadix);
            var digits = scope.Bind("digits", $"IF(ISTEXT({raw}),{raw},IF(ISLOGICAL({raw}),IF({raw},\"1\",\"0\"),{raw}&\"\"))");
            var length = scope.Bind("len", $"LEN({digits})");
            // Sentinels force the native parser to reject whitespace and affixes.
            var parsed = scope.Bind("parsed", $"IF(({length}>10)+IF(ISNUMBER({raw}),SIGN({raw})<0,FALSE()),#VALUE!,IFERROR("
                + $"_xlfn.DECIMAL(\"1\"&{digits}&\"0\",{radix})/{radix}-{radix}^{length},#VALUE!))");
            var sign = $"{radix}^10/2";
            return scope.Bind("n", $"IF(({length}=10)*({parsed}>={sign}),{parsed}-{radix}^10,{parsed})");
        }

        string FormatTarget(string value)
        {
            var radix = Dimension(targetRadix);
            var width = "0";
            var invalidWidth = "";
            if (hasWidth)
            {
                var omitted = scope.Bind("omit", $"IF(ISTEXT({widthValue}),LEN({widthValue})=0,FALSE())");
                var coerced = BindSignedRadixNumber(scope, "p.", widthValue, null, pointwise: false);
                var valid = $"(SIGN(STANDARDIZE({coerced},1,1))>=0)*(SIGN(STANDARDIZE({coerced},11,1))<0)";
                var positive = scope.Bind("valid", $"IFERROR({valid},FALSE())");
                width = BindNonnegativeFloor(scope, "wq.", $"IF({positive},{coerced},0)");
                invalidWidth = $"+NOT({positive}+{omitted})";
            }
            var outside = $"({value}<-({radix}^10/2))+({value}>={radix}^10/2)";
            var digits = scope.Bind("text", $"_xlfn.BASE(IF({outside},0,IF({value}<0,{radix}^10+{value},{value})),{radix})");
            var tooShort = hasWidth ? $"+(({value}>=0)*({width}>0)*(LEN({digits})>{width}))" : "";
            var padded = hasWidth ? PadBaseDigits(digits, $"IF({value}<0,0,{width})") : digits;
            return $"IF({outside}{invalidWidth}{tooShort},#VALUE!,{padded})";
        }
    }

    private string BindSignedRadixNumber(LetScope scope, string stem, string raw, string? reference, bool pointwise)
    {
        var ordinary = BindNumeralNumber(scope, stem, raw, reference, pointwise);
        var text = scope.Bind(stem + "text", $"TRIM({raw})");
        var calc = scope.Bind(stem + "calc", CalcRegexAvailable);
        var grouped = Matches(@"\A[+-]?[0-9]{1,3}(?:,[0-9]{3})+(?:\.[0-9]+)?(?:[Ee][+-]?[0-9]+)?%?\z");
        var numeric = $"IFERROR({ordinary},IF({grouped},_xlfn.NUMBERVALUE({text},\".\",\",\"),#VALUE!))";
        if (!DateCalendarSupported) { return scope.Bind(stem + "num", $"IF(ISTEXT({raw}),{numeric},{ordinary})"); }
        var localDate = $"IF({calc},FALSE(),_xlfn.REGEXTEST({text},\"\\A[0-9]{{1,2}}/[0-9]{{1,2}}/[0-9]{{4}}\\z\",0))";
        var serial = scope.Bind(stem + "serial", $"DATEVALUE({text})");
        var date = $"IF(({serial}=60)+({serial}=0),#VALUE!,{serial}+({serial}<60))";
        return scope.Bind(stem + "num", $"IF(ISTEXT({raw}),IF({localDate},{date},{numeric}),{ordinary})");

        string Matches(string pattern)
            => $"IF({calc},{CalcRegex(text, $"\"{pattern}\"", "!")}=\"!\",_xlfn.REGEXTEST({text},\"{pattern}\",0))";
    }

    private static int SignedRadix(ReadOnlySpan<char> name) => name switch
    {
        "BIN" => 2,
        "OCT" => 8,
        "HEX" => 16,
        _ => 10
    };
}
