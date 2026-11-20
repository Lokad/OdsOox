namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string PowerBindingPrefix = "_xlpm.pw";

    private static bool HasSeparatePowerScopes(string expression)
    {
        if (!expression.Contains(PowerBindingPrefix, StringComparison.Ordinal)) { return false; }
        var first = expression.IndexOf(LetOpen, StringComparison.Ordinal);
        return first >= 0 && expression.AsSpan(first + LetOpen.Length).Contains(LetOpen, StringComparison.Ordinal);
    }

    private string CombinePowerScopes(string expression, LetProgram? program, int prefixLength, string name)
        => program is not null && HasSeparatePowerScopes(expression)
            ? RenderCombinedScope(program, prefixLength, name) ?? expression : expression;

    private void ReducePower(Frame frame, ref int callSequence)
    {
        if (frame.Power < 0) { return; }
        var start = frame.TermStart < 0 ? frame.Start : frame.TermStart;
        var prefixLength = characters;
        for (var index = start; index < tokens.Count; index++)
        {
            var token = tokens[index];
            prefixLength -= token.Text.Length + (token.Before ? 1 : 0) + (token.After ? 1 : 0);
        }
        var call = new MappedCall("POWER", start, callSequence++, prefixLength);
        call.Arguments.Add((start, frame.Power));
        call.Arguments.Add((frame.Power + 1, tokens.Count));
        if (IsMatrixPower(call))
        {
            if (CompileCroppedPower(call) is { } cropped) { ReplaceMapped(call, cropped); }
            return;
        }
        if (TryNativePower(call, out var result))
        {
            ReplaceMapped(call, TokenText((start, tokens.Count)));
            tokens[^1] = tokens[^1] with { AuthoredNumber = result };
            return;
        }
        ReplaceMapped(call, CompileScalarPower(call));
    }

    private string CompilePower(MappedCall call)
    {
        if (call.Arguments.Count != 2) { Invalid(); }
        if (IsMatrixPower(call))
        {
            if (CompileCroppedPower(call) is { } cropped) { return cropped; }
            var native = NativeCall(call.Name, call.Arguments.Select(TokenText));
            return InLetComposition() ? CompileComposedNative(call, call.Name, native) : native;
        }
        if (TryNativePower(call, out _)) { return NativeCall(call.Name, call.Arguments.Select(TokenText)); }
        return CompileScalarPower(call);
    }

    private string CompileScalarPower(MappedCall call)
    {
        // Number the bindings even at the root, where another caret can consume this term.
        var scope = new LetScope(CalendarPrefix(call, PowerBindingPrefix, nested: true), nested: true);
        var (rawBase, basis) = Operand(0, "b");
        var (rawExponent, exponent) = Operand(1, "e");
        var absoluteBase = Bind("a", $"ABS({basis})");
        var absoluteExponent = Bind("x", $"ABS({exponent})");
        var sign = PowerSign();
        var magnitude = Bind("m", $"POWER({absoluteBase},{exponent})");
        // The ungrouped Calc evaluator treats power range failures as #NUM!.
        var arithmetic = $"IFERROR(IF({Compare(magnitude, "POWER(2,-1022)")}<0,#NUM!,{sign}*{magnitude}),#NUM!)";
        var result = $"IF({absoluteExponent}=0,1,IF({absoluteBase}=0,IF({exponent}<0,#NUM!,0),{arithmetic}))";
        result = $"IF(ISERROR({basis})+ISERROR({exponent}),IF(ISERROR({exponent}),{exponent},{basis}),{result})";
        if (rawBase is not null)
        {
            if (IsLiteralOperandError(call.Arguments[0]))
            {
                if (rawExponent is null) { result = rawBase; }
                else
                {
                    var computedExponent = IsLiteralOperandError(call.Arguments[1]) ? "FALSE()" : $"NOT(ISREF({rawExponent}))";
                    result = $"IF(ISERROR({rawExponent})*{computedExponent},{rawExponent},{rawBase})";
                }
            }
            else { result = PreserveEagerOperandError(call.Arguments[0], rawBase, result, exponent); }
        }
        var expression = scope.Finish(call, result);
        CheckNesting(expression, call.Name);
        return expression;

        string PowerSign()
        {
            if (TryPowerLiteral(call.Arguments[0], out var literalBase) && literalBase >= 0) { return "1"; }
            if (TryPowerLiteral(call.Arguments[1], out var literalExponent) && Math.Truncate(literalExponent) == literalExponent)
            { return Math.Abs(literalExponent % 2) == 1 ? $"IF({basis}<0,-1,1)" : "1"; }

            var parityOperand = Bind("p", $"IF({Compare(absoluteExponent, "POWER(2,53)")}<0,{absoluteExponent},0)");
            // The residual detects exact integers and parity even if the quotient rounds up.
            var residual = Bind("i", ParityResidual(parityOperand));

            // The reciprocal of an odd integer is also valid within Calc's comparison tolerance.
            // Larger positive denominators are always even in binary64.
            var invertible = $"({Compare(absoluteExponent, "POWER(2,-53)")}>=0)*({absoluteExponent}<2)";
            var inverse = Bind("v", $"IF({invertible},1/{absoluteExponent},0)");
            var nearest = Bind("n", $"{inverse}+0.5");
            var bounded = Bind("b", $"IF({Compare(nearest, Binary64IntegralLimit)}<0,{nearest},{Binary64IntegralLimit})");
            var floor = BindNonnegativeFloor(scope, "r", bounded, pointwise: true);
            var root = Bind("r", $"IF({Compare(nearest, Binary64IntegralLimit)}>=0,{nearest},{floor})");
            var reciprocal = Bind("t", $"IF({root}=0,1,1/{root})");
            var smaller = Bind("s", $"IF({invertible},IF({absoluteExponent}<{reciprocal},{absoluteExponent},{reciprocal}),1)");
            var decade = Bind("d", $"INT(LOG10({smaller}))");
            var scale = Bind("k", $"POWER(10,{decade}-({Compare(smaller, $"POWER(10,{decade})")}<0))");
            var binaryTolerance = Bind("u", $"{smaller}*POWER(2,-48)");
            var decimalTolerance = Bind("w", $"{scale}*5E-15");
            var tolerance = Bind("l", $"IF({binaryTolerance}>{decimalTolerance},{binaryTolerance},{decimalTolerance})");
            var oddRoot = $"({Compare($"ABS({ParityResidual(root)})", "1")}=0)*(ABS(STANDARDIZE({absoluteExponent},{reciprocal},1))<{tolerance})";
            var oddInteger = $"({Compare($"ABS({residual})", "1")}=0)";
            return Bind("g", $"IF({basis}<0,IF(SIGN({residual})=0,1,IF({oddInteger}+{oddRoot},-1,#NUM!)),1)");
        }

        (string? Raw, string Number) Operand(int index, string stem)
        {
            var argument = call.Arguments[index];
            if (argument.Start == argument.End) { return (null, "0"); }
            if (PowerOperandIncludesUnion(argument)) { return (null, "#VALUE!"); }
            if (TryPowerLiteral(argument, out _)) { return (null, Bind(stem + "val", TokenText(argument))); }
            var (first, last, signed, negative) = UnwrapSignedOperand(argument);
            if (signed && last == first + 1)
            {
                var input = BindCalcScalarOperand(scope, stem, (first, last));
                var number = BindCalcNumberWithBlankCells(scope, stem, input);
                if (!negative) { return (input, number); }
                var negated = Bind(stem + "neg", "-" + number);
                return (negated, negated);
            }
            var raw = BindCalcScalarOperand(scope, stem, argument);
            return (raw, BindCalcNumberWithBlankCells(scope, stem, raw));
        }

        string Bind(string name, string value)
        {
            scope.Bind(name, value);
            return scope.Prefix + name;
        }

        static string ParityResidual(string value) => $"STANDARDIZE({value},2*QUOTIENT({value}/2,1),1)";
        static string Compare(string left, string right) => $"SIGN(STANDARDIZE({left},{right},1))";
    }

    private bool IsMatrixPower(MappedCall call)
        // Calc's scalar and matrix paths apply different domains and error rules.
        => InArrayCalculation() && (!IsScalarTest(call.Arguments[0]) || !IsScalarTest(call.Arguments[1]));

    private string? CompileCroppedPower(MappedCall call)
    {
        var (left, right) = (call.Arguments[0], call.Arguments[1]);
        if (IsScalarTest(left) || IsScalarTest(right) || PowerOperandIncludesUnion(left) || PowerOperandIncludesUnion(right)) { return null; }
        string expression;
        if (StaticOperandExtent(left) is { } a && StaticOperandExtent(right) is { } b)
        {
            if (BroadcastCompatible(a.Rows, b.Rows) && BroadcastCompatible(a.Columns, b.Columns)) { return null; }
            expression = FormattableString.Invariant($"_xlfn.TAKE(POWER({Argument(left)},{Argument(right)}),{Extent(a.Rows, b.Rows)},{Extent(a.Columns, b.Columns)})");
        }
        else
        {
            // Unknown extents stay live. Bind each operand once even when both axes need it.
            var scope = new LetScope(CalendarPrefix(call, PowerBindingPrefix, nested: true), nested: true);
            var basis = BindCalcScalarOperand(scope, "b", left);
            var exponent = BindCalcScalarOperand(scope, "e", right);
            expression = scope.Finish(call, $"_xlfn.TAKE(POWER({basis},{exponent}),{Overlap("r", "ROWS")},{Overlap("c", "COLUMNS")})");

            string Overlap(string stem, string dimension)
            {
                var (first, second) = BindOperandExtents(scope, stem, dimension, basis, exponent);
                return BroadcastOverlap(first, second);
            }
        }
        CheckNesting(expression, call.Name);
        return expression;

        static int Extent(int first, int second) => first == 1 || second == 1 ? Math.Max(first, second) : Math.Min(first, second);
    }

    private bool PowerOperandIncludesUnion((int Start, int End) argument)
    {
        var (start, end, _, _) = UnwrapSignedOperand(argument);
        var nesting = 0;
        for (var index = start; index < end; index++)
        {
            var token = tokens[index];
            if (token.UnionOperator && nesting == 0) { return true; }
            if (token.Text.EndsWith('(')) { nesting++; }
            if (token.Text == ")") { nesting--; }
        }
        return false;
    }

    private bool TryPowerLiteral((int Start, int End) argument, out double value)
    {
        var (first, last, _, negative) = UnwrapSignedOperand(argument);
        value = 0;
        if (last != first + 1 || !tokens[first].TryNumericLiteral(out value)) { return false; }
        if (negative) { value = -value; }
        return true;
    }

    private bool TryNativePower(MappedCall call, out double value)
    {
        value = 0;
        if (!TryPowerLiteral(call.Arguments[0], out var basis)
            || !TryPowerLiteral(call.Arguments[1], out var exponent) || exponent != Math.Truncate(exponent)
            || basis == 0 && exponent == 0) { return false; }
        // Both editors agree on normal binary powers and small exact integer results.
        // Keep the authored expression and retain its value for a following caret.
        if (basis != 0 && exponent is >= -1074 and <= 1074)
        {
            var magnitude = Math.Abs(basis);
            var binaryExponent = Math.ILogB(magnitude);
            var resultExponent = binaryExponent * exponent;
            if (binaryExponent >= -1022 && resultExponent is >= -1022 and <= 1023 && Math.ScaleB(1, binaryExponent) == magnitude)
            {
                value = Math.ScaleB(basis < 0 && Math.Abs(exponent % 2) == 1 ? -1 : 1, (int)resultExponent);
                return true;
            }
        }
        if (basis != Math.Truncate(basis) || exponent is < 0 or > 53) { return false; }
        value = Math.Pow(basis, exponent);
        return Math.Abs(value) <= 9007199254740992d;
    }
}
