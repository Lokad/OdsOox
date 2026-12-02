namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string PowerBindingPrefix = "_xlpm.pw";
    private const string PermutationArrayBindingPrefix = "_xlpm.pa";
    private const string PermutationProductBindingPrefix = "_xlpm.v";
    private const string ExtraPermutationProductBindingPrefix = "_xlpm.z";
    // Calc rejects CHOOSE with more value arms, even though XLSX can store more.
    private const int CalcChoiceArms = 30;
    private int deferredPowerChoiceCharacters;
    private bool rejectedPowerChoice;
    private bool expandedPowerChoiceOverlength;

    private readonly record struct PowerTextOperand(int Offset, LetDeclaration Declaration, string Original, string Replacement)
    {
        public int Growth => Replacement.Length - Original.Length;
    }

    private readonly record struct PowerTextSite(string Carrier, PowerTextOperand First, PowerTextOperand? Second, int Declarations)
    {
        public LetProgram? ChoiceProgram { get; init; }
        public string? NestedBaseCarrier { get; init; }
        public int Growth => First.Growth + (Second?.Growth ?? 0);
    }

    private struct PowerTextSites
    {
        private PowerTextSite? first;
        private PowerTextSite? second;
        private List<PowerTextSite>? additional;
        private int declarations;

        public bool OverBindingLimit { get; private set; }
        public readonly PowerTextSite? Single => second is null ? first : null;
        public readonly bool Multiple => second is not null;
        public readonly PowerTextSite Last => additional is { } rest ? rest[^1] : second ?? first.GetValueOrDefault();
        public readonly bool FitsEagerBindings => declarations <= MaxLetBindings;
        public readonly int Count => additional is { } rest ? rest.Count + 2 : Multiple ? 2 : first.HasValue ? 1 : 0;

        public void Add(PowerTextSite site)
        {
            if (site.Declarations > MaxLetBindings - declarations && site.ChoiceProgram is null)
            {
                this = default;
                OverBindingLimit = true;
                return;
            }
            declarations += site.Declarations;
            if (first is null) { first = site; }
            else if (second is null) { second = site; }
            else { (additional ??= []).Add(site); }
        }

        public readonly int IndexOf(string carrier)
        {
            if (first is { } a && ReferenceEquals(carrier, a.Carrier)) { return 0; }
            if (second is { } b && ReferenceEquals(carrier, b.Carrier)) { return 1; }
            if (additional is null) { return -1; }
            for (var index = 0; index < additional.Count; index++)
            {
                if (ReferenceEquals(carrier, additional[index].Carrier)) { return index + 2; }
            }
            return -1;
        }

        public readonly IEnumerable<PowerTextSite> Enumerate()
        {
            if (first is { } a) { yield return a; }
            if (second is { } b) { yield return b; }
            if (additional is null) { yield break; }
            foreach (var site in additional) { yield return site; }
        }

        public readonly string? NestedBaseAt(int index) => index switch
        {
            0 => first?.NestedBaseCarrier,
            1 => second?.NestedBaseCarrier,
            _ => additional?[index - 2].NestedBaseCarrier
        };
    }

    private static bool IsArithmeticBinding(LetDeclaration declaration) => declaration.Name.StartsWith(PowerBindingPrefix, StringComparison.Ordinal)
        || declaration.Name.StartsWith(ArabicBindingPrefix, StringComparison.Ordinal)
        || declaration.Name.StartsWith(DecimalBindingPrefix, StringComparison.Ordinal)
        || declaration.Name.StartsWith(SignedRadixBindingPrefix, StringComparison.Ordinal)
        || declaration.Name.StartsWith(ValueBindingPrefix, StringComparison.Ordinal)
        || declaration.Name.StartsWith(ByteCharacterBindingPrefix, StringComparison.Ordinal)
        || declaration.Name.StartsWith(ErrorFunctionBindingPrefix, StringComparison.Ordinal)
        || declaration.Name.StartsWith(FisherTransformBindingPrefix, StringComparison.Ordinal)
        || declaration.Name.StartsWith(DatabaseBindingPrefix, StringComparison.Ordinal)
        || declaration.Name.StartsWith(PermutationArrayBindingPrefix, StringComparison.Ordinal)
        || IsPermutationProductBinding(declaration);

    private static bool IsPermutationProductBinding(LetDeclaration declaration)
        => IsLongPermutationBinding(declaration.Name) || IsCompactPermutationBinding(declaration.Name);

    private static bool HasSeparateArithmeticScopes(string expression)
    {
        if (!expression.Contains(PowerBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(PermutationArrayBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(PermutationProductBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(ExtraPermutationProductBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(DepreciationBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(DecliningBalanceBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(VariableBalanceBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(ScalarComparisonBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(NumberValueBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(TimeValueBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(DateValueBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(RomanBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(ArabicBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(DecimalBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(BaseBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(SignedRadixBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(ValueBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(ByteCharacterBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(ErrorFunctionBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(FisherTransformBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(FixedFormatBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(CurrencyFormatBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(TextPictureBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(CompactPermutationBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(DeterminantBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(ChiSquareTestBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(ZTestBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(DatabaseBindingPrefix, StringComparison.Ordinal)
            && !expression.Contains(InverseBindingPrefix, StringComparison.Ordinal)) { return false; }
        var first = expression.IndexOf(LetOpen, StringComparison.Ordinal);
        return first >= 0 && expression.AsSpan(first + LetOpen.Length).Contains(LetOpen, StringComparison.Ordinal);
    }

    private string CombineArithmeticScopes(string expression, LetProgram? program, int prefixLength, string name)
        => program is not null && (HasSeparateArithmeticScopes(expression)
                || validationDateExpression && program.Declarations.Any(IsSharedDateValueBinding))
            ? RenderCombinedScope(program, prefixLength, name) ?? expression : expression;

    private void ReducePower(Frame frame, ref int callSequence, ref PowerTextSites powerText)
    {
        if (frame.Power < 0) { return; }
        var start = frame.TermStart < 0 ? frame.Start : frame.TermStart;
        RenderDeferredComparisons(start);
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
            if (CompileMatrixPower(call) is { } matrix) { ReplaceMapped(call, matrix); }
            return;
        }
        if (TryNativePower(call, out var result))
        {
            ReplaceMapped(call, TokenText((start, tokens.Count)));
            tokens[^1] = tokens[^1] with { AuthoredNumber = result };
            return;
        }
        var scalar = !InArrayCalculation() && IsScalarArithmetic(call.Arguments[0]) && IsScalarArithmetic(call.Arguments[1]);
        ComposedSwitch? switchSite = null;
        ReplaceMapped(call, CompileScalarPower(call, ref switchSite, ref powerText));
        if (scalar) { tokens[^1] = tokens[^1] with { ScalarPower = true }; }
    }

    private string CompilePower(MappedCall call, ref ComposedSwitch? switchSite, ref PowerTextSites powerText)
    {
        if (call.Arguments.Count != 2) { Invalid(); }
        if (IsMatrixPower(call))
        {
            if (CompileMatrixPower(call) is { } matrix) { return matrix; }
            var native = NativeCall(call.Name, call.Arguments.Select(TokenText));
            return InLetComposition() ? CompileComposedNative(call, call.Name, native) : native;
        }
        if (TryNativePower(call, out _)) { return NativeCall(call.Name, call.Arguments.Select(TokenText)); }
        return CompileScalarPower(call, ref switchSite, ref powerText);
    }

    private string CompileScalarPower(MappedCall call, ref ComposedSwitch? switchSite, ref PowerTextSites powerText)
    {
        // Number the bindings even at the root, where another caret can consume this term.
        var scope = new LetScope(CalendarPrefix(call, PowerBindingPrefix, nested: true), nested: true);
        var mayProjectText = !powerText.OverBindingLimit && !namedDefinition && !validationRange && !validationScalar && !InArrayCalculation();
        var directChoiceArm = mayProjectText && IsDirectPowerChoiceArm(call, powerText.Count);
        var switchText = switchSite is { } candidate && !InArrayCalculation()
            && !call.Arguments.Exists(static argument => argument.Start == argument.End) ? candidate.Carrier : null;
        var basis = BindPowerOperand(scope, "b", call.Arguments[0], switchText, out _, out var baseSite);
        var exponent = BindPowerOperand(scope, "e", call.Arguments[1], switchText, out _, out var exponentSite);
        var absoluteBase = BindPowerValue(scope, "a", $"ABS({basis.Number})");
        var absoluteExponent = BindPowerValue(scope, "x", $"ABS({exponent.Number})");
        var sign = BindPowerSign(call, scope, basis.Number, absoluteExponent, "1");
        var magnitude = BindPowerValue(scope, "m", $"POWER({absoluteBase},{exponent.Number})");
        // Calc's native POWER already reports the platform's range errors. Excel can
        // round a result below its normal range to zero, so retain the numeric error there.
        var belowNormal = $"{ComparePowerNumbers(magnitude, "POWER(2,-1022)")}<0";
        var underflowError = $"IF({belowNormal},NOT({CalcRegexAvailable}),FALSE())";
        var arithmetic = $"IFERROR(IF({underflowError},#NUM!,{sign}*{magnitude}),#NUM!)";
        var result = $"IF({absoluteExponent}=0,1,IF({absoluteBase}=0,IF({exponent.Number}<0,#NUM!,0),{arithmetic}))";
        result = SelectScalarPowerErrors(call, basis, exponent, result);
        string expression;
        if (switchSite is { } site && baseSite != exponentSite && (baseSite ? basis.Raw : exponent.Raw) is { } binding)
        {
            expression = scope.Finish(call, result, (binding, site.Carrier), out var offset);
            switchSite = offset >= 0 ? site with { Carrier = expression, Offset = offset + site.Offset } : null;
        }
        else if (directChoiceArm)
        {
            // These operands have no nested scopes to compose. Render once even
            // when the checked choice prefix has deferred separate LET overhead.
            expression = scope.Finish(result, logical: false, out var program);
            call.GeneratedLet = program;
        }
        else { expression = scope.Finish(call, result); }
        CheckNesting(expression, call.Name);
        if (mayProjectText
            && (basis.Raw is not null || exponent.Raw is not null)
            && ReadPowerTextSite(expression, call.GeneratedLet, scope.Prefix) is { } textSite)
        {
            if (directChoiceArm && textSite.Second is null
                && call.GeneratedLet is { Declarations: [var baseValue, var raw, _, var number, _, _, _] } choice
                && ReferenceEquals(number.Name, textSite.First.Declaration.Name)
                && ReferenceEquals(number.Value, textSite.First.Declaration.Value))
            {
                // Charge the operands while the complete choice can still share this scope.
                deferredPowerChoiceCharacters += expression.Length - baseValue.Value.Length - raw.Value.Length;
                textSite = textSite with { ChoiceProgram = choice };
            }
            powerText.Add(textSite with { NestedBaseCarrier = DirectNestedPowerBase(call, powerText.Last) });
        }
        return expression;
    }

    private string? DirectNestedPowerBase(MappedCall call, PowerTextSite previous)
    {
        // A direct child is flattened into its parent's LET. The preceding
        // site is that child only when the parent has a literal exponent.
        var (start, end) = Unwrap(call.Arguments[0]);
        var (exponentStart, exponentEnd) = Unwrap(call.Arguments[1]);
        return end == start + 1 && previous.NestedBaseCarrier is null && tokens[start].GeneratedLet is not null
            && ReferenceEquals(tokens[start].Text, previous.Carrier)
            && exponentEnd == exponentStart + 1 && tokens[exponentStart].Numeric
            && TryFiniteNumber(tokens[exponentStart].Text, out var exponent) && exponent > 0 && double.IsNormal(exponent)
            ? previous.Carrier : null;
    }

    private static PowerTextSite? ReadPowerTextSite(string expression, LetProgram? program, string prefix)
    {
        // The declarations are the exact chosen LET rendering. A split scope
        // and any later structural rewrite keep the original coercion.
        if (program is null || program.Declarations.Count > MaxLetBindings) { return null; }
        var basis = prefix + "bval";
        var exponent = prefix + "eval";
        PowerTextOperand? first = null;
        PowerTextOperand? second = null;
        var offset = LetOpen.Length;
        foreach (var declaration in program.Declarations)
        {
            offset += declaration.Name.Length + 1;
            if (declaration.Name == basis || declaration.Name == exponent)
            {
                var stem = declaration.Name[..^3];
                var raw = stem + "raw";
                var original = CoerceCalcScalarText(stem + "txt");
                var exact = declaration.Value.IndexOf(original, StringComparison.Ordinal);
                if (exact >= 0)
                {
                    var replacement = $"IF(IF(ISTEXT({raw}),{CalcRegexAvailable},FALSE()),{raw}*1,{original})";
                    var operand = new PowerTextOperand(offset + exact, declaration, original, replacement);
                    if (first is null) { first = operand; }
                    else { second = operand; }
                }
            }
            offset += declaration.Value.Length + 1;
        }
        return first is { } site ? new(expression, site, second, program.Declarations.Count) : null;
    }

    private bool IsDirectPowerChoiceCell((int Start, int End) argument)
        => argument.End == argument.Start + 1
            && tokens[argument.Start] is { ScalarCell: true, AuthoredReference: true, ContainsAbsentWorksheet: false,
                ResolvedReferenceError: false, Before: false, After: false } token
            && !token.Text.Contains('!') && !token.Text.Contains(':');

    private bool IsDirectPowerChoiceArm(MappedCall call, int precedingSites)
    {
        var (start, end) = call.Arguments[0];
        return !rejectedPowerChoice && frames.Count >= 2
            && frames[1] is { Opening: 0, Mapped: null, Separators: >= 1 and <= CalcChoiceArms } choice
            && choice.Separators == precedingSites + 1 && tokens[0].Text == "CHOOSE("
            && IsDirectPowerChoiceCell((1, 2)) && tokens[2].Text == "," && end == start + 1
            && tokens[start].Numeric && TryFiniteNumber(tokens[start].Text, out var value) && value > 0 && double.IsNormal(value)
            && IsDirectPowerChoiceCell(call.Arguments[1]);
    }

    private void FinishPowerChoiceArm(Frame frame, in PowerTextSites sites, bool retainsChoice)
    {
        if (deferredPowerChoiceCharacters == 0 || frame.Opening != 0 || tokens[0].Text != "CHOOSE(") { return; }
        var (start, end) = Unwrap((frame.Start, tokens.Count));
        if (retainsChoice && sites.Count == frame.Separators && end == start + 1
            && sites.Last.ChoiceProgram is { } choice
            && tokens[start] is { GeneratedLet: { } program, Before: false, After: false } token
            && ReferenceEquals(token.Text, sites.Last.Carrier) && ReferenceEquals(program, choice)) { return; }
        RestorePowerChoiceLength();
    }

    private void RestorePowerChoiceLength()
    {
        RequireOriginalPowerChoiceLength();
        deferredPowerChoiceCharacters = 0;
        rejectedPowerChoice = true;
        CheckLength();
    }

    private void RequireOriginalPowerChoiceLength()
    {
        if (expandedPowerChoiceOverlength) { Limit(FormulaLengthError); }
    }

    private string? RenderPowerTextChoice(in PowerTextSites sites)
    {
        // The root frame verified each whole arm against its original POWER carrier.
        // Use the native CHOOSE index in the shared program and coerce only the chosen cell.
        var count = sites.Count;
        if (deferredPowerChoiceCharacters == 0 || count < 2) { return null; }

        const string ordinal = "_xlpm.chindex";
        var basis = new string[count];
        var exponent = new string[count];
        LetProgram? first = null;
        PowerTextOperand conversion = default;
        var arm = 0;
        foreach (var site in sites.Enumerate())
        {
            if (site.ChoiceProgram is not { } program) { return null; }
            basis[arm] = program.Declarations[0].Value;
            exponent[arm] = program.Declarations[1].Value;
            if (arm == 0) { first = program; conversion = site.First; }
            arm++;
        }
        if (first is null) { return null; }

        var ordinals = string.Join(',', Enumerable.Range(1, count).Select(Dimension));
        var declarations = new List<LetDeclaration>(first.Declarations.Count + 1) { new(ordinal, $"CHOOSE({tokens[1].Text},{ordinals})") };
        declarations.AddRange(first.Declarations);
        declarations[1] = declarations[1] with { Value = $"CHOOSE({ordinal},{string.Join(',', basis)})" };
        declarations[2] = declarations[2] with { Value = $"CHOOSE({ordinal},{string.Join(',', exponent)})" };
        if (ReplacePowerTextBinding(declarations[4], conversion) is not { } numeric) { return null; }
        declarations[4] = numeric;
        var result = $"IF(ISERROR({ordinal}),{ordinal},{first.Result})";
        var candidate = RenderProgram(new(declarations, result));
        return candidate.Length <= MaxFormulaLength && FitsNesting(candidate, 0) ? candidate : null;
    }

    private static LetDeclaration? ReplacePowerTextBinding(LetDeclaration binding, PowerTextOperand operand)
    {
        var start = binding.Value.IndexOf(operand.Original, StringComparison.Ordinal);
        var end = start + operand.Original.Length;
        if (start < 0 || binding.Value.IndexOf(operand.Original, end, StringComparison.Ordinal) >= 0) { return null; }
        return binding with { Value = string.Concat(binding.Value.AsSpan(0, start), operand.Replacement, binding.Value.AsSpan(end)) };
    }

    private string? RenderPowerTextConcatenation(in PowerTextSites sites)
    {
        if (!sites.FitsEagerBindings || requiresSingleCellArray || Unwrap((0, tokens.Count)) != (0, tokens.Count)) { return null; }
        var count = sites.Count;
        Span<bool> seen = stackalloc bool[count];
        seen.Clear();
        var retained = 0;
        var retainedNestedBase = false;
        var concatenates = false;
        foreach (var token in tokens)
        {
            if (token.Before || token.After) { return null; }
            var site = sites.IndexOf(token.Text);
            if (site >= 0)
            {
                if (seen[site]) { return null; }
                seen[site] = true;
                retained++;
                if (sites.NestedBaseAt(site) is { } carrier)
                {
                    // The child's original token was consumed. Its bindings
                    // must still match exactly once in the joined program.
                    var child = sites.IndexOf(carrier);
                    if (retainedNestedBase || child < 0 || seen[child]) { return null; }
                    seen[child] = true;
                    retained++;
                    retainedNestedBase = true;
                }
            }
            else if (token.Text == "&") { concatenates = true; }
            else if (token.Text is not ("(" or ")") && !IsQuotedLiteral(token.Text)) { return null; }
        }
        if (!concatenates || retained != count
            || GeneratedLetArithmetic((0, tokens.Count), includeConstructedMatrices: false, includeTextConcatenation: true) is not { } joined
            || joined.Program.ArrayEagerError is not null || joined.Program.Declarations.Count > MaxLetBindings) { return null; }

        var declarations = joined.Program.Declarations.ToArray();
        foreach (var site in sites.Enumerate())
        {
            if (!Replace(site.First) || site.Second is { } other && !Replace(other)) { return null; }
        }

        var candidate = RenderProgram(joined.Program with { Declarations = declarations });
        return candidate.Length <= MaxFormulaLength && FitsNesting(candidate, 0) ? candidate : null;

        bool Replace(PowerTextOperand operand)
        {
            var index = -1;
            for (var i = 0; i < declarations.Length; i++)
            {
                var declaration = declarations[i];
                if (!ReferenceEquals(declaration.Name, operand.Declaration.Name)
                    || !ReferenceEquals(declaration.Value, operand.Declaration.Value)) { continue; }
                if (index >= 0) { return false; }
                index = i;
            }
            if (index < 0 || ReplacePowerTextBinding(declarations[index], operand) is not { } binding) { return false; }
            declarations[index] = binding;
            return true;
        }

        static bool IsQuotedLiteral(string text)
        {
            if (!text.StartsWith('"')) { return false; }
            var end = 0;
            SkipQuoted(text, ref end);
            return end == text.Length;
        }
    }

    private string? RenderPowerTextSite(string expression, PowerTextSite site, int offset, int switchOffset, int switchGrowth)
    {
        if (expression.Length > MaxFormulaLength - site.Growth) { return null; }
        var output = new System.Text.StringBuilder(expression.Length + site.Growth);
        var previous = 0;
        if (!Append(site.First) || site.Second is { } second && !Append(second)) { return null; }
        var candidate = output.Append(expression.AsSpan(previous)).ToString();
        return FitsNesting(candidate, 0) ? candidate : null;

        bool Append(PowerTextOperand site)
        {
            var start = offset + site.Offset;
            if (switchOffset < start) { start += switchGrowth; }
            if (start < previous || start > expression.Length - site.Original.Length
                || !expression.AsSpan(start, site.Original.Length).SequenceEqual(site.Original)) { return false; }
            output.Append(expression.AsSpan(previous, start - previous)).Append(site.Replacement);
            previous = start + site.Original.Length;
            return true;
        }
    }

    private string SelectScalarPowerErrors(MappedCall call, (string? Raw, string Number) basis,
        (string? Raw, string Number) exponent, string result)
    {
        var (rawBase, number) = basis;
        var (rawExponent, power) = exponent;
        result = $"IF(ISERROR({number})+ISERROR({power}),IF(ISERROR({power}),{power},{number}),{result})";
        if (rawBase is null) { return result; }
        if (!IsLiteralOperandError(call.Arguments[0])) { return PreserveEagerOperandError(call.Arguments[0], rawBase, result, power); }
        if (rawExponent is null) { return rawBase; }
        var computedExponent = IsLiteralOperandError(call.Arguments[1]) ? "FALSE()" : $"NOT(ISREF({rawExponent}))";
        return $"IF(ISERROR({rawExponent})*{computedExponent},{rawExponent},{rawBase})";
    }

    private string BindPowerSign(MappedCall call, LetScope scope, string basis, string absoluteExponent, string? allowOddRoots)
    {
        if (TrySignedNumericLiteral(call.Arguments[0], out var literalBase) && literalBase >= 0) { return "1"; }
        if (TrySignedNumericLiteral(call.Arguments[1], out var literalExponent) && Math.Truncate(literalExponent) == literalExponent)
        { return Math.Abs(literalExponent % 2) == 1 ? $"IF({basis}<0,-1,1)" : "1"; }

        var parityOperand = Bind("p", $"IF({ComparePowerNumbers(absoluteExponent, "POWER(2,53)")}<0,{absoluteExponent},0)");
        // The residual detects exact integers and parity even if the quotient rounds up.
        var residual = Bind("i", ParityResidual(parityOperand));
        var negativeResult = $"({ComparePowerNumbers($"ABS({residual})", "1")}=0)";
        if (allowOddRoots is not null) { negativeResult += "+" + OddRoot(); }
        return Bind("g", $"IF({basis}<0,IF(SIGN({residual})=0,1,IF({negativeResult},-1,#NUM!)),1)");

        string OddRoot()
        {
            // The reciprocal of an odd integer is also valid within Calc's comparison tolerance.
            // Larger positive denominators are always even in binary64.
            var invertible = $"({ComparePowerNumbers(absoluteExponent, "POWER(2,-53)")}>=0)*({absoluteExponent}<2)";
            var inverse = Bind("v", $"IF({invertible},1/{absoluteExponent},0)");
            var nearest = Bind("n", $"{inverse}+0.5");
            var bounded = Bind("b", $"IF({ComparePowerNumbers(nearest, Binary64IntegralLimit)}<0,{nearest},{Binary64IntegralLimit})");
            var floor = BindExactFloor(scope, "r", bounded, pointwise: true);
            var root = Bind("r", $"IF({ComparePowerNumbers(nearest, Binary64IntegralLimit)}>=0,{nearest},{floor})");
            var reciprocal = Bind("t", $"IF({root}=0,1,1/{root})");
            var smaller = Bind("s", $"IF({invertible},IF({absoluteExponent}<{reciprocal},{absoluteExponent},{reciprocal}),1)");
            var decade = Bind("d", $"INT(LOG10({smaller}))");
            var scale = Bind("k", $"POWER(10,{decade}-({ComparePowerNumbers(smaller, $"POWER(10,{decade})")}<0))");
            var binaryTolerance = Bind("u", $"{smaller}*POWER(2,-48)");
            var decimalTolerance = Bind("w", $"{scale}*5E-15");
            var tolerance = Bind("l", $"IF({binaryTolerance}>{decimalTolerance},{binaryTolerance},{decimalTolerance})");
            var odd = $"({ComparePowerNumbers($"ABS({ParityResidual(root)})", "1")}=0)*(ABS(STANDARDIZE({absoluteExponent},{reciprocal},1))<{tolerance})";
            return allowOddRoots == "1" ? odd : $"({allowOddRoots})*{odd}";
        }

        string Bind(string name, string value) => BindPowerValue(scope, name, value);
    }

    private (string? Raw, string Number) BindPowerOperand(LetScope scope, string stem, (int Start, int End) argument, out string? arrayError)
        => BindPowerOperand(scope, stem, argument, null, out arrayError, out _);

    private (string? Raw, string Number) BindPowerOperand(LetScope scope, string stem, (int Start, int End) argument,
        string? switchText, out string? arrayError, out bool retainsSwitch)
    {
        arrayError = null;
        retainsSwitch = false;
        if (argument.Start == argument.End) { return (null, "0"); }
        if (PowerOperandIncludesUnion(argument)) { return (null, "#VALUE!"); }
        if (TrySignedNumericLiteral(argument, out _)) { return (null, BindPowerValue(scope, stem + "val", TokenText(argument))); }
        var (start, end) = Unwrap(argument);
        if (end > start + 1 && !InArrayCalculation() && IsScalarArithmetic(argument))
        {
            var steps = ReadArithmeticSteps(argument.Start, argument.End, pointwise: false, out _);
            if (steps.Exists(static step => step.Operator is not ('\0' or 'p')))
            {
                // Excel rejects a binding name whose dotted prefix is another local name.
                var arithmeticScope = CreateScalarArithmeticScope(scope.Prefix + stem + "op.");
                var arithmetic = new ScalarArithmeticBindings(this, arithmeticScope);
                var operand = arithmetic.Bind(tokens, steps);
                var value = arithmetic.Number(operand);
                scope.Append(arithmeticScope, arithmeticScope.Count);
                return (operand.Raw, value);
            }
        }
        var (first, last, signed, negative) = UnwrapSignedOperand(argument);
        if (signed && last == first + 1)
        {
            var input = BindCalcScalarOperand(scope, stem, (first, last), out arrayError);
            var number = BindCalcNumberWithBlankCells(scope, stem, input);
            if (!negative) { return (input, number); }
            var negated = BindPowerValue(scope, stem + "neg", "-" + number);
            return (negated, negated);
        }
        retainsSwitch = switchText is not null && end == start + 1
            && tokens[start] is { Before: false, After: false, GeneratedLet: null } token && ReferenceEquals(token.Text, switchText);
        var raw = BindCalcScalarOperand(scope, stem, argument, retainsSwitch ? switchText : null, out arrayError);
        return (raw, BindCalcNumberWithBlankCells(scope, stem, raw));
    }

    private static string BindPowerValue(LetScope scope, string name, string value)
    {
        scope.Bind(name, value);
        return scope.Prefix + name;
    }

    private static string ComparePowerNumbers(string left, string right) => $"SIGN(STANDARDIZE({left},{right},1))";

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

    private bool TryNativePower(MappedCall call, out double value)
    {
        value = 0;
        if (!TrySignedNumericLiteral(call.Arguments[0], out var basis)
            || !TrySignedNumericLiteral(call.Arguments[1], out var exponent) || exponent != Math.Truncate(exponent)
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
