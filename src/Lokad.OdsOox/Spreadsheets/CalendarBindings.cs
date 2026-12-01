using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private const string LetOpen = "_xlfn.LET(";
    private const string CalendarBindingPrefix = "_xlpm.OdsOox.";
    private const string CompactCalendarBindingPrefix = "_xlpm.o.";
    private const int MaxLetBindings = 126;

    private sealed record LetProgram(IReadOnlyList<LetDeclaration> Declarations, string Result)
    {
        public bool CanEvaluateUnselected { get; init; }
        // An array consumer can need the scalar expression error before checking dimensions.
        public string? ArrayEagerError { get; init; }
        public string? ReferenceResult { get; init; }
        public string? LiteralErrorResult { get; init; }
        public FindOperands? FindInputs { get; init; }
        public bool LogicalResult { get; init; }
        public LiteralComparison? LiteralComparison { get; init; }
        public string? OffsetErrorProbe { get; init; }
    }
    private readonly record struct LetDeclaration(string Name, string Value)
    {
        public string? GuardBinding { get; init; }
    }
    private readonly record struct LetOperand(LetProgram Program, bool Negative)
    {
        public string Result => Negative ? "-(" + Program.Result + ")" : Program.Result;
    }

    private bool InLetComposition() => composeMatrix || frames.Exists(frame => frame.Mapped is { } call
        && (call.Name is "DATE" or "DATEDIF" or "DAYS360" or "YEARFRAC" or "EDATE" or "EOMONTH" or "DATEVALUE" or "TIMEVALUE" or Concatenate or LibreOfficeRegex or "FIND"
            || IsBusinessDayFunction(call.Name) || IsCalcCalendarAddIn(call.Name)
            || call.Name is "MODE" or "MULTINOMIAL" or "GCD" or "LCM" or "IRR" or "MIRR" or "XIRR" or "NPV" or "XNPV" or "FVSCHEDULE"
            || IsBitwiseOperation(call.Name) || UsesHyperbolicBindings(call.Name)
            || IsCircularReciprocal(call.Name)
            || IsFactorial(call.Name) || IsCombinatorialFunction(call.Name) || IsStepComparison(call.Name)
            || IsParityFunction(call.Name) || IsMappedTextFunction(call.Name) || IsQuotientFunction(call.Name)
            || IsDirectedRounding(call.Name) || IsScalarFinance(call.Name) || IsElementaryMath(call.Name) || IsDistributionFunction(call.Name)
            || IsSampleTest(call.Name) || IsZTest(call.Name)
            || namedReferenceSelector && IsReferenceOrdinal(call)
            || IsDatabaseCount(call.Name) && call.Arguments.Count == 1
            || ComposesNativeArguments(call.Name)
            || ComposesTextArguments(call.Name) || IsNumeralFunction(call.Name) || IsReferenceQuery(call.Name)
            || call.Name is "IF" or "IFERROR" or "MOD" or "OFFSET" or "POWER" or "TYPE" or "UNICODE" or "SUMPRODUCT" || HasMatrixOperands(call.Name)));

    private static bool ComposesNativeArguments(string name)
        => name is "ABS" or "SIGN" or "INT" or "TRUNC" or "ROUND" or "ROUNDUP" or "ROUNDDOWN"
            or "SIN" or "COS" or "TAN" or "ATAN" or "ATAN2" or "ISERROR" or "ISERR" or "ISNA"
            or "ISNUMBER" or "ISTEXT" or "ISLOGICAL" or "ISBLANK" or "ISNONTEXT"
            || IsNativeReductionFunction(name);

    private static bool IsNativeReductionFunction(string name)
        => name is "SUM" or "AVERAGE" or "MIN" or "MAX" or "COUNT" or "COUNTA" or "COUNTBLANK" or "PRODUCT" or "SUMSQ";

    private static bool ComposesTextArguments(ReadOnlySpan<char> name)
        => name is "LEN" or "EXACT" or "FIND" || IsNativeTextProducer(name);

    private static bool IsNativeTextProducer(ReadOnlySpan<char> name)
        => name is "LEFT" or "RIGHT" or "MID" or "LOWER" or "UPPER" or "TRIM" or "REPLACE" or "REPT" or "SUBSTITUTE" or Concat or TextJoin;

    private bool CompactCalendarBindings(MappedCall call)
        => UsesCompactBindings(call.Name) || frames.Exists(frame => frame.Mapped is { } parent && UsesCompactBindings(parent.Name));

    private static bool UsesCompactBindings(string name)
        => name is "DATEDIF" or "DAYS360" or "YEARFRAC" || IsBusinessDayFunction(name) || IsCalcCalendarAddIn(name);

    private static string CalendarPrefix(MappedCall call, string prefix, bool nested)
    {
        // Invocation order survives collapsed tokens and ignores authored trivia.
        var number = nested ? call.Sequence.ToString(CultureInfo.InvariantCulture) + "." : "";
        return prefix + number;
    }

    private LetScope CalendarScope(MappedCall call, string name)
    {
        var nested = InLetComposition();
        // Guarded branches repeat their names in each declaration. Use their
        // invocation number alone to leave room for both branches.
        var stem = frames.Exists(frame => frame.Mapped?.Name == "IF") ? "" : name + ".";
        var prefix = CompactCalendarBindings(call) ? CompactCalendarBindingPrefix : CalendarBindingPrefix + stem;
        return new(CalendarPrefix(call, prefix, nested), nested);
    }

    private void BindCalendarOperand(LetScope scope, string name, (int Start, int End) argument)
        => scope.Bind(name, Argument(argument), GeneratedLetOperand(argument));

    private string BindDateSerial(LetScope scope, string stem, (int Start, int End) argument, bool numeric, LetOperand? arithmetic)
    {
        var prefix = scope.Prefix + stem;
        if (numeric)
        {
            scope.Bind(stem + "number", Argument(argument), arithmetic ?? GeneratedLetOperand(argument));
            return prefix + "number";
        }
        BindCalendarOperand(scope, stem + "raw", argument);
        BindDateParameter(prefix, (name, expression) => scope.Bind(stem + name, expression));
        scope.Bind(stem + "serial", $"IF({prefix}iso,IF({prefix}year=0,#VALUE!,{prefix}number),{prefix}number)");
        return prefix + "serial";
    }

    private LetOperand? GeneratedLetArithmetic((int Start, int End) argument)
        => GeneratedLetArithmetic(argument, includeConstructedMatrices: false);

    private LetOperand? GeneratedLetArithmetic((int Start, int End) argument, bool includeConstructedMatrices)
        => GeneratedLetArithmetic(argument, includeConstructedMatrices, includeTextConcatenation: false);

    private LetOperand? GeneratedLetArithmetic((int Start, int End) argument, bool includeConstructedMatrices, bool includeTextConcatenation)
    {
        var (first, last) = Unwrap(argument);
        if (last - first < 2) { return null; }
        List<LetDeclaration> declarations = [];
        List<string>? eagerErrors = null;
        var expression = new StringBuilder();
        var hasRange = false;
        var textNumber = tokens.FindIndex(first, last - first, static token => token.GeneratedLet is not null
            && (token.Text.Contains(SignedRadixBindingPrefix, StringComparison.Ordinal)
                || token.Text.Contains(ValueBindingPrefix, StringComparison.Ordinal))) >= 0;
        var composeComparison = textNumber || InLegacyRegexChoiceOperand();
        var trackErrors = requiresSingleCellArray
            && tokens.FindIndex(first, last - first, static token => token.GeneratedLet?.ArrayEagerError is not null) >= 0;
        for (var index = first; index < last; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var token = tokens[index];
            if (token.Before || token.After) { return null; }
            if (trackErrors && ScalarArithmeticOperand(index) is { } end)
            {
                var name = NextVariableBalanceBinding();
                declarations.Add(new(name, TokenText((index, end))));
                (eagerErrors ??= []).Add(name);
                expression.Append(name);
                index = end - 1;
                continue;
            }
            if ((token.Numeric || textNumber || includeTextConcatenation && token.ReturnsText || token.MatrixValue == MatrixValueKind.Transposed
                || includeConstructedMatrices && token.MatrixValue == MatrixValueKind.Constructed) && token.GeneratedLet is { } operand)
            {
                declarations.AddRange(operand.Declarations);
                if (trackErrors && operand.ArrayEagerError is null)
                {
                    var value = NextVariableBalanceBinding();
                    declarations.Add(new(value, operand.Result));
                    (eagerErrors ??= []).Add(ScalarResultError(value));
                    expression.Append(value);
                }
                else
                {
                    if (operand.ArrayEagerError is { } eager) { (eagerErrors ??= []).Add(eager); }
                    expression.Append('(').Append(operand.Result).Append(')');
                }
            }
            else if (token.Text is "+" or "-" or "*" or "/" or "^" or "%" or "(" or ")" || token.NumericLiteral
                || includeTextConcatenation && (token.Text == "&" || token.ReturnsText || token.Text.StartsWith('"'))
                || IsError(token.Text) || textNumber && (token.ConstantArray || token.Text.StartsWith('"'))
                || composeComparison && token.Text is "=" or "<>" or "<" or "<=" or ">" or ">=")
            { expression.Append(token.Text); }
            else if (validationDateExpression && (token.ScalarCell || token.Numeric && token.Area is null))
            { expression.Append(token.Text); }
            else if (token.Area is { } area)
            {
                hasRange |= !IsSingleCell(area);
                expression.Append(token.Text);
            }
            else if (trackErrors && token.Numeric)
            {
                var value = NextVariableBalanceBinding();
                declarations.Add(new(value, token.Text));
                (eagerErrors ??= []).Add(ScalarResultError(value));
                expression.Append(value);
            }
            else { return null; }
        }
        if (hasRange && eagerErrors is null && !declarations.Exists(IsArithmeticBinding)) { return null; }
        if (declarations.Count == 0) { return null; }
        return new(new(declarations, expression.ToString())
        {
            ArrayEagerError = eagerErrors is null ? null : FirstExpressionError(eagerErrors)
        }, false);

        int? ScalarArithmeticOperand(int index)
        {
            var token = tokens[index];
            // Multiplication and division evaluate from the left. A scalar prefix is
            // eager before the first array factor, as is a separate scalar addend.
            var product = ReadScalarProduct(index);
            if (product is not null) { return product; }
            if (token.GroupEnd > index && token.GroupEnd < last && IsScalarTest((index, token.GroupEnd + 1)))
            {
                var (begin, end) = Unwrap((index, token.GroupEnd + 1));
                if (end != begin + 1 || tokens[begin].Area is null) { return token.GroupEnd + 1; }
            }
            return IsError(token.Text) ? index + 1 : null;
        }

        int? ReadScalarProduct(int start)
        {
            if (start != first && tokens[start - 1].Text != "("
                && (start < first + 2 || tokens[start - 1].Text is not ("+" or "-")
                    || tokens[start - 2].Text is "+" or "-" or "*" or "/" or "^" or "("))
            { return null; }
            var atom = ReadScalarAtom(start);
            if (atom == start) { return null; }
            var end = atom;
            while (end < last && tokens[end].Text is "*" or "/")
            {
                var right = ReadScalarAtom(end + 1);
                if (right == end + 1) { break; }
                end = right;
            }
            return end == atom ? null : end;
        }

        int ReadScalarAtom(int start)
        {
            var position = start;
            while (position < last && tokens[position].Text is "+" or "-") { position++; }
            if (position == last) { return start; }
            var token = tokens[position];
            if (token.GroupEnd > position && token.GroupEnd < last && IsScalarTest((position, token.GroupEnd + 1)))
            { position = token.GroupEnd + 1; }
            else if (token.NumericLiteral || IsError(token.Text) || token.Area is { } area && IsSingleCell(area))
            { position++; }
            else { return start; }
            while (position < last && tokens[position].Text == "%") { position++; }
            return position;
        }
    }

    private string BindGuardedScalarOperand(LetScope scope, (int Start, int End) argument, out string? error)
    {
        var operand = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
        if (operand is not { Program.ArrayEagerError: { } eager } generated)
        {
            error = null;
            return scope.Bind("raw", Argument(argument), operand);
        }

        // Bind the error guard and its declarations together even if LET needs another scope.
        foreach (var declaration in generated.Program.Declarations)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            scope.BindName(declaration.Name, declaration.Value);
        }
        error = scope.Bind("eager", eager);
        return scope.Bind("raw", generated.Result);
    }

    private LetOperand? GeneratedLetOperand((int Start, int End) argument)
    {
        var (first, last, signed, negative) = UnwrapSignedOperand(argument);
        // A signed conditional may return text. Keep its native unary coercion.
        if (last == first + 1 && tokens[first] is { GeneratedLet: { } program } token && (!signed || token.Numeric))
        { return new(program, negative); }
        return null;
    }

    private string? RenderCombinedScope(LetProgram program, int prefixLength, string name)
    {
        if (program.Declarations.Count > MaxLetBindings) { return null; }
        var formula = RenderProgram(program);
        if (program.LogicalResult) { formula = AsLogical(formula); }
        if (prefixLength + formula.Length > MaxFormulaLength) { return null; }
        CheckNesting(formula, name);
        return formula;
    }

    private static string RenderProgram(LetProgram program)
    {
        if (program.Declarations.Count == 0) { return program.Result; }
        var expression = new StringBuilder(LetOpen);
        HashSet<string>? declared = null;
        foreach (var declaration in program.Declarations)
        {
            if (KeepDateValueBinding(declaration, ref declared))
            { expression.Append(declaration.Name).Append(',').Append(declaration.Value).Append(','); }
        }
        return expression.Append(program.Result).Append(')').ToString();
    }

    private string CompileComposedIf(MappedCall call, ref ComposedSwitch? composedSwitch)
    {
        string original;
        var switchToken = composedSwitch is { } candidate ? FindNativeIfSwitchArm(call, candidate) : -1;
        if (switchToken >= 0 && composedSwitch is { } site)
        {
            var output = new StringBuilder();
            AppendTokens(output, call.Opening, switchToken);
            var offset = output.Length + (tokens[switchToken].Before ? 1 : 0) + site.Offset;
            AppendTokens(output, switchToken, tokens.Count);
            original = output.Append(')').ToString();
            // Only the original native IF can carry this site. Alternate IF
            // and scope renderers produce a different string and lose the site.
            composedSwitch = site with { Carrier = original, Offset = offset };
        }
        else
        {
            original = TokenText((call.Opening, tokens.Count));
            original += call.Arguments.Count == 1 && call.Arguments[0].Start != call.Arguments[0].End ? ",TRUE(),FALSE())" : ")";
        }
        if (call.Arguments.Count is < 1 or > 3 || call.Arguments[0].Start == call.Arguments[0].End) { return original; }
        var predicate = GeneratedLetOperand(call.Arguments[0]) ?? GeneratedLetArithmetic(call.Arguments[0]);
        var whenTrue = call.Arguments.Count >= 2 ? GeneratedLetOperand(call.Arguments[1]) : null;
        var whenFalse = call.Arguments.Count == 3 ? GeneratedLetOperand(call.Arguments[2]) : null;
        if (HasSeparateArithmeticScopes(original))
        {
            if (call.Arguments.Count >= 2) { whenTrue ??= GeneratedLetArithmetic(call.Arguments[1]); }
            if (call.Arguments.Count == 3) { whenFalse ??= GeneratedLetArithmetic(call.Arguments[2]); }
            if (KeepMixedConditional() is { } mixed) { return mixed; }
        }
        var textValue = InTextPictureValueOperand();
        if (predicate is null && (whenTrue is null && whenFalse is null && !InRegexTextOperand() && !InFindOperand() && !textValue
                || !IsScalarTest(call.Arguments[0]) && (!textValue || HasCalcArrayArgument(call.Arguments[0])))) { return original; }
        call.GeneratedLet = ComposeConditional(call, predicate, whenTrue, whenFalse, classifyType: false);
        if (call.GeneratedLet is { } program && predicate is { Program.LiteralComparison: { } comparison }
            && InnermostMappedCall() is { Name: "OFFSET", Arguments.Count: > 0 }
            && call.Arguments.Skip(1).All(IsConstantOffsetBranch))
        {
            // With constant numeric or logical arms, the condition's cell is
            // the only possible error source. A later position can be checked
            // without importing the same LET bindings a second time.
            var cell = comparison.Operands.Left.Cell ? comparison.Operands.Left.Raw : comparison.Operands.Right.Raw;
            call.GeneratedLet = program with { OffsetErrorProbe = $"ISERROR({cell})" };
        }
        return original;

        string? KeepMixedConditional()
        {
            if (predicate is not { Negative: false, Program.LiteralComparison: { } comparison } || call.Arguments.Count < 2) { return null; }
            var logicalTrue = ReturnsLogical(call.Arguments[1], whenTrue);
            var logicalFalse = call.Arguments.Count == 2 || ReturnsLogical(call.Arguments[2], whenFalse);
            if (logicalTrue == logicalFalse) { return null; }

            var tail = original.AsSpan("IF(".Length + TokenText(call.Arguments[0]).Length);
            var scope = tail.IndexOf(LetOpen, StringComparison.Ordinal);
            if (scope < 0 || tail[(scope + LetOpen.Length)..].Contains(LetOpen, StringComparison.Ordinal)) { return null; }
            var available = MaxFormulaLength - call.PrefixLength - "IF(".Length - tail.Length;
            var condition = InlineLiteralComparison(comparison, available);
            if (condition is null) { return null; }
            // A native outer IF preserves the selected result type in Calc.
            var formula = string.Concat("IF(", condition, tail);
            return FitsNesting(formula) ? formula : null;
        }
    }

    private int FindNativeIfSwitchArm(MappedCall call, ComposedSwitch site)
    {
        if (call.Arguments.Count != 3 || call.Arguments.Exists(static argument => argument.Start == argument.End)
            || !IsScalarTest(call.Arguments[0])) { return -1; }
        var (conditionStart, conditionEnd) = Unwrap(call.Arguments[0]);
        // A complete comparison keeps its own scope. Arithmetic over generated
        // scopes in the predicate has separate compatibility limits.
        if (conditionEnd - conditionStart > 1 && tokens.FindIndex(conditionStart, conditionEnd - conditionStart,
                static token => token.GeneratedLet is not null) >= 0) { return -1; }
        for (var arm = 1; arm < 3; arm++)
        {
            var (first, last) = Unwrap(call.Arguments[arm]);
            if (last == first + 1 && ReferenceEquals(tokens[first].Text, site.Carrier)
                && IsScalarTest(call.Arguments[3 - arm])) { return first; }
        }
        return -1;
    }

    private bool IsConstantOffsetBranch((int Start, int End) argument)
    {
        if (argument.Start == argument.End || TrySignedNumericLiteral(argument, out _)) { return true; }
        var (first, last) = Unwrap(argument);
        return NumericLogicalLiteral(first, last) is not null;
    }

    private LetProgram? ComposeConditional(MappedCall call, LetOperand? predicate, LetOperand? whenTrue, LetOperand? whenFalse,
        bool classifyType)
    {
        var requiredBindings = 1 + (predicate?.Program.Declarations.Count ?? 0) + BranchBindings(whenTrue) + BranchBindings(whenFalse);
        if (requiredBindings > MaxLetBindings) { return null; }

        var sheetSelection = !classifyType && InReferenceQueryBranch() && !InArrayCalculation();
        var trackReference = !classifyType && (InRegexTextOperand() || InFindOperand() || InTextPictureValueOperand() || IsZTestSampleSelection());
        var trueArgument = call.Arguments.Count >= 2 ? call.Arguments[1] : default;
        var falseArgument = call.Arguments.Count == 3 ? call.Arguments[2] : default;
        var logicalTrue = call.Arguments.Count == 1 || ReturnsLogical(trueArgument, whenTrue);
        var logicalFalse = call.Arguments.Count < 3 || ReturnsLogical(falseArgument, whenFalse);
        var logicalResult = !classifyType && logicalTrue && logicalFalse;
        // Calc treats a LET result as a number when a branch returns a logical.
        // Keep the native IF for mixed results involving an omitted position.
        var offsetPosition = InnermostMappedCall() is { Name: "OFFSET", Arguments.Count: > 0 };
        if (!classifyType && !offsetPosition && (trueArgument.Start == trueArgument.End || falseArgument.Start == falseArgument.End)
            && logicalTrue != logicalFalse) { return null; }
        var compact = CompactCalendarBindings(call);
        return Compose(compact) ?? (compact ? null : Compose(true));

        static int BranchBindings(LetOperand? branch) => branch is { } value ? value.Program.Declarations.Count + 1 : 0;

        LetProgram? Compose(bool shortNames)
        {
            var prefix = CalendarPrefix(call, shortNames ? CompactCalendarBindingPrefix : CalendarBindingPrefix, true);
            var selection = prefix + (shortNames ? "s" : "selected");
            var optionalBindings = MaxLetBindings - requiredBindings;
            List<LetDeclaration> declarations = [];
            if (predicate is { } condition) { declarations.AddRange(condition.Program.Declarations); }
            declarations.Add(new(selection, "IF(" + (predicate?.Result ?? Argument(call.Arguments[0])) + ",1,0)"));
            var chosen = Branch(whenTrue, trueArgument, "1", call.Arguments.Count == 1 ? "TRUE()" : "0");
            var alternate = Branch(whenFalse, falseArgument, "0", call.Arguments.Count < 3 ? "FALSE()" : "0");
            var result = "IF(" + selection + "," + chosen + "," + alternate + ")";
            if (classifyType) { result = $"IFERROR({result},16)"; }
            var reference = trackReference ? SelectTest(
                whenTrue?.Program.ReferenceResult ?? ReferenceSelectionTest(trueArgument, includeAreas: true),
                whenFalse?.Program.ReferenceResult ?? ReferenceSelectionTest(falseArgument, includeAreas: true)) : null;
            var literalError = trackReference ? SelectTest(
                whenTrue?.Program.LiteralErrorResult ?? (IsLiteralOperandError(trueArgument) ? "TRUE()" : "FALSE()"),
                whenFalse?.Program.LiteralErrorResult ?? (IsLiteralOperandError(falseArgument) ? "TRUE()" : "FALSE()")) : null;
            return LetOpen.Length + declarations.Sum(d => d.Name.Length + d.Value.Length + 2) + result.Length + 1 <= MaxFormulaLength
                ? new(declarations, result) { ReferenceResult = reference, LiteralErrorResult = literalError, LogicalResult = logicalResult } : null;

            string? SelectTest(string yes, string no)
            {
                if (yes == no) { return yes == "FALSE()" ? null : yes; }
                return $"IF({selection},{yes},{no})";
            }

            string Branch(LetOperand? operand, (int Start, int End) argument, string selected, string omitted)
            {
                if (operand is not { } branch) { return argument.Start == argument.End ? omitted : Argument(argument); }
                if (classifyType && branch.Program.Declarations.Count == 0) { return branch.Result; }
                if (!sheetSelection && branch.Program.CanEvaluateUnselected)
                {
                    declarations.AddRange(branch.Program.Declarations);
                    return branch.Result;
                }
                var guard = prefix + (shortNames ? "b" : "branch") + selected;
                // An invalid predicate selects neither branch and still reaches the
                // final IF as its original error.
                declarations.Add(new(guard, "IFERROR(" + selection + "=" + selected + ",FALSE())"));
                AppendGuardedBindings(declarations, branch.Program, guard, sheetSelection);
                return sheetSelection
                    ? BindRepeatedSheetValue(declarations, argument, branch.Result, guard, prefix + "v" + selected, ref optionalBindings)
                    : branch.Result;
            }
        }
    }

    private string? ComposeIfsPredicates(MappedCall call, LetOperand first, LetOperand second, bool useOrdinal)
    {
        var prefix = CalendarPrefix(call, "_xlpm.ifs.", nested: true);
        var initial = prefix + "first";
        var guard = prefix + "next";
        var later = prefix + "second";
        // Calc can lose a later LET scope in reopened XLSX. Keep both comparison
        // programs in one scope and evaluate the second only after a clean false.
        List<LetDeclaration> declarations = [.. first.Program.Declarations,
            new(initial, AsLogical(first.Result)), new(guard, $"IFERROR(NOT({initial}),FALSE())")];
        AppendGuardedBindings(declarations, second.Program, guard, guardIsBinding: true);
        declarations.Add(new(later, $"IF({guard},{AsLogical(second.Result)},FALSE())") { GuardBinding = guard });
        var whenFirst = Argument(call.Arguments[1]);
        var whenSecond = Argument(call.Arguments[3]);
        var fallback = Argument(call.Arguments[5]);
        if (!useOrdinal)
        {
            var result = FutureCall("IFS", [initial, whenFirst, later, whenSecond, "TRUE()", fallback]);
            return RenderCombinedScope(new(declarations, result), call.PrefixLength, call.Name);
        }
        // Calc can turn a LET's logical result into 0 or 1. Return the selected
        // arm from CHOOSE and limit the shared LET to selecting its ordinal.
        var ordinal = new LetProgram(declarations, $"IF({initial},1,IF({later},2,3))");
        var outerLength = "CHOOSE(,,,)".Length + whenFirst.Length + whenSecond.Length + fallback.Length;
        if (RenderCombinedScope(ordinal, call.PrefixLength + outerLength, call.Name) is not { } selector) { return null; }
        var formula = $"CHOOSE({selector},{whenFirst},{whenSecond},{fallback})";
        return FitsNesting(formula) ? formula : null;
    }

    private bool ReturnsLogical((int Start, int End) argument, LetOperand? operand)
    {
        if (operand is { Negative: false, Program.LogicalResult: true }) { return true; }
        var (first, last) = Unwrap(argument);
        return first != last && IsLogicalTypeOperand(first, last);
    }

    private bool IsScalarTest((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        for (var i = first; i < last; i++)
        {
            var token = tokens[i];
            if (token.ScalarComparison) { continue; }
            if (token.Area is { } area)
            {
                if (IsSingleCell(area)) { continue; }
                return false;
            }
            var text = token.Text;
            if (text is "(" or ")" or "%" or "+" or "-" or "*" or "/" or "^" or "&" or "=" or "<" or ">" or "<=" or ">=" or "<>"
                or "TRUE(" or "FALSE(" or "NA(" || text.StartsWith('"') || IsError(text) || token.NumericLiteral)
            { continue; }
            // Unresolved name geometry, reference operators and functions with
            // unqualified return shape keep the original array/lazy semantics.
            return false;
        }
        return true;
    }

    private string? CompileComposedIfError(MappedCall call)
    {
        var onlyNotAvailable = call.Name == "IFNA";
        var function = onlyNotAvailable ? "_xlfn.IFNA" : "IFERROR";
        var test = onlyNotAvailable ? "ISNA" : "ISERROR";
        var original = onlyNotAvailable ? CompileNativeScalar(call, 2, function) : TokenText((call.Opening, tokens.Count)) + ")";
        if (original is null || call.Arguments.Count != 2 || call.Arguments.Exists(arg => arg.Start == arg.End)) { return original; }
        var value = GeneratedLetOperand(call.Arguments[0]) ?? GeneratedLetArithmetic(call.Arguments[0]);
        var fallback = GeneratedLetOperand(call.Arguments[1]) ?? GeneratedLetArithmetic(call.Arguments[1]);
        var trackReference = InFindOperand() || InTextPictureValueOperand() || IsZTestSampleSelection();
        if (value is null && fallback is null && !trackReference) { return original; }
        List<LetDeclaration> declarations = [];
        if (value is { } primary) { declarations.AddRange(primary.Program.Declarations); }
        var operand = value?.Result ?? Argument(call.Arguments[0]);
        if (fallback is not null || trackReference)
        {
            var name = CalendarPrefix(call, "_xlpm.fe.", true) + "value";
            declarations.Add(new(name, operand));
            operand = name;
            if (fallback is { } alternate) { AppendGuardedBindings(declarations, alternate.Program, $"{test}({name})"); }
        }
        if (declarations.Count <= MaxLetBindings)
        {
            var reference = trackReference ? $"IF({test}({operand}),{Reference(fallback, 1)},{Reference(value, 0)})" : null;
            var literal = trackReference ? $"IF({test}({operand}),{Literal(fallback, 1)},{Literal(value, 0)})" : null;
            call.GeneratedLet = new(declarations, $"{function}({operand},{fallback?.Result ?? Argument(call.Arguments[1])})")
                { ReferenceResult = reference, LiteralErrorResult = literal };
        }
        return original;

        string Reference(LetOperand? source, int index) => source?.Program.ReferenceResult ?? ReferenceSelectionTest(call.Arguments[index], includeAreas: true);
        string Literal(LetOperand? source, int index) => source?.Program.LiteralErrorResult ?? (IsLiteralOperandError(call.Arguments[index]) ? "TRUE()" : "FALSE()");
    }

    private string CompileComposedNative(MappedCall call, string name, string original,
        Func<string[], string>? render, string omitted)
    {
        if (name is "ISBLANK" or "ISNUMBER" && call.Arguments.Count == 1 && LookupQuery(call) is { } lookup)
        { return lookup; }
        var arguments = new string[call.Arguments.Count];
        List<LetDeclaration> declarations = [];
        for (var index = 0; index < arguments.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = call.Arguments[index];
            var generated = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
            if (generated is { } operand) { declarations.AddRange(operand.Program.Declarations); }
            arguments[index] = generated?.Result ?? (argument.Start == argument.End ? omitted : TokenText(argument));
        }
        if (declarations.Count is > 0 and <= MaxLetBindings)
        {
            var result = (name is "AND" or "OR") && (ReferenceOrdinalContext() || call.Arguments.Any(arg => ReturnsLogical(arg, GeneratedLetOperand(arg))))
                ? OrderedLogicalResult(call, arguments, declarations)
                : render?.Invoke(arguments) ?? NativeCall(name, arguments);
            call.GeneratedLet = new(declarations, result) { LogicalResult = IsLogicalFunction(name) };
            usesGeneratedText |= IsNativeTextProducer(call.Name);
        }
        return original;
    }

    private string CompileComposedNative(MappedCall call, string name, string original)
        => CompileComposedNative(call, name, original, null, "");

    private string OrderedLogicalResult(MappedCall call, string[] arguments, List<LetDeclaration> declarations)
    {
        var name = call.Name;
        var neutral = name == "AND" ? "TRUE()" : "FALSE()";
        var prefix = CalendarPrefix(call, "_xlpm.lc.", nested: true);
        List<LetDeclaration> checks = [];
        List<string> expressions = [];
        List<string> nativeErrors = [];
        var ordered = (string[])arguments.Clone();
        var inspected = ReferenceOrdinalContext() ? call.LaterLogicalErrorInspector : LogicalErrorIsInspected();
        for (var index = 0; index < arguments.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = arguments[index];
            if (argument.Length == 0 || argument is "TRUE()" or "FALSE()" || TryFiniteNumber(argument, out _)) { continue; }
            var binding = prefix + Dimension(index);
            var (literal, computed, reference) = ClassifyLogicalArgument(call.Arguments[index]);
            string logical;
            if (literal) { logical = "#VALUE!"; }
            else if (computed)
            {
                var raw = binding + "v";
                checks.Add(new(raw, argument));
                if (!inspected) { expressions.Add(raw); }
                logical = $"IF(ISTEXT({raw}),#VALUE!,{name}({raw},{neutral}))";
            }
            else
            {
                // An identity lets native evaluation ignore text and blanks in a range.
                logical = $"{name}({argument},{neutral})";
            }
            checks.Add(new(binding, logical));
            ordered[index] = binding;
            (literal || computed || reference || inspected ? nativeErrors : expressions).Add(binding);
        }
        if (checks.Count < 2) { return NativeCall(name, arguments); }

        const int ErrorGroupSize = 16;
        // After the last error inspector, an expression failure stops Calc.
        // Earlier failures stay on the logical function's stack, read last first.
        var candidates = expressions.Concat(nativeErrors.AsEnumerable().Reverse());
        var groups = candidates.Chunk(ErrorGroupSize).ToArray();
        var failure = prefix + "error";
        if (groups.Length > 1)
        {
            for (var index = 0; index < groups.Length; index++)
            { checks.Add(new(prefix + "e" + Dimension(index), FirstExpressionError(groups[index]))); }
        }
        if (declarations.Count + checks.Count + 1 > MaxLetBindings) { return NativeCall(name, arguments); }
        var errors = groups.Length == 1 ? groups[0] : checks.Skip(checks.Count - groups.Length).Select(binding => binding.Name).ToArray();
        declarations.AddRange(checks);
        declarations.Add(new(failure, FirstExpressionError(errors)));
        return $"IF(ISERROR({failure}),{failure},{NativeCall(name, ordered)})";
    }

    private bool LogicalErrorIsInspected()
        => frames.Exists(frame => frame.Function && frame.Separators == 0 && tokens[frame.Opening].Text is
            "IFERROR(" or "IFNA(" or "ISERROR(" or "ISERR(" or "ISNA(" or "ERROR.TYPE(");

    private (bool LiteralText, bool ComputedText, bool Reference) ClassifyLogicalArgument((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        if (last != first + 1) { return default; }
        var token = tokens[first];
        return (token.AuthoredLiteral is not null || token.Text.StartsWith('"'),
            token is { ReturnsText: true, MayReturnReference: false }, token.Area is not null);
    }

    // Calc can display a logical returned by LET as a number.
    private static string AsLogical(string expression) => $"({expression}*1=1)";

    private static void AppendGuardedBindings(List<LetDeclaration> declarations, LetProgram program, string guard)
        => AppendGuardedBindings(declarations, program, guard, guardIsBinding: false);

    private static void AppendGuardedBindings(List<LetDeclaration> declarations, LetProgram program, string guard, bool guardIsBinding)
    {
        HashSet<string>? zeroWhenInactive = guardIsBinding ? [] : null;
        foreach (var declaration in program.Declarations)
        {
            // DATEVALUE shares constants and guards its raw input. Its derived
            // bindings only read the guarded input and local constants.
            if (IsSharedDateValueBinding(declaration))
            {
                if (!declarations.Exists(item => item.Name == declaration.Name)) { declarations.Add(declaration); }
            }
            else if (IsDerivedDateValueBinding(declaration)) { declarations.Add(declaration); }
            else
            {
                // An earlier local guard already becomes zero when the outer
                // branch is skipped. Reuse it for declarations it protects.
                declarations.Add(declaration.GuardBinding is { } inner && zeroWhenInactive?.Contains(inner) == true
                    ? declaration
                    : new(declaration.Name, $"IF({guard},{declaration.Value},0)") { GuardBinding = guardIsBinding ? guard : null });
                zeroWhenInactive?.Add(declaration.Name);
            }
        }
    }

    private (int First, int Last, bool Signed, bool Negative) UnwrapSignedOperand((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        var signed = false;
        var negative = false;
        while (first < last && tokens[first].Text is "+" or "-")
        {
            signed = true;
            negative ^= tokens[first].Text == "-";
            (first, last) = Unwrap((first + 1, last));
        }
        return (first, last, signed, negative);
    }

    private sealed class LetScope(string prefix, bool nested, Func<string>? allocateName)
    {
        private readonly List<Binding> bindings = [];
        private string? activeGuard;
        public LetScope(string prefix, bool nested) : this(prefix, nested, null) { }
        public string Prefix { get; } = prefix;
        public int Count => bindings.Count;
        public string? ArrayEagerError { get; set; }

        public void Append(LetScope source, int count)
        {
            for (var index = 0; index < count; index++) { bindings.Add(source.bindings[index]); }
        }

        public string Bind(string name, string expression) => Bind(name, expression, null);
        public string Bind(string name, string expression, LetOperand? operand)
            => Add(allocateName?.Invoke() ?? Prefix + name, expression, operand);
        public string BindName(string name, string expression) => Add(name, expression, null);

        public TResult WithGuard<TResult>(string expression, Func<TResult> compile)
        {
            if (allocateName is null) { throw new InvalidOperationException("Guarded bindings require a name allocator."); }
            // The new guard already includes its parent's condition. Each
            // branch declaration needs only the nearest guard.
            var previous = activeGuard;
            activeGuard = Bind("", expression);
            try { return compile(); }
            finally { activeGuard = previous; }
        }

        public TResult WithoutGuard<TResult>(Func<TResult> compile)
        {
            var previous = activeGuard;
            activeGuard = null;
            try { return compile(); }
            finally { activeGuard = previous; }
        }

        private string Add(string name, string expression, LetOperand? operand)
        {
            if (activeGuard is { } guard) { expression = $"IF({guard},{expression},0)"; }
            bindings.Add(new(name, expression, operand));
            return name;
        }

        public string Finish(MappedCall call, string result)
            => Finish(call, result, logical: false, null, preferCompact: false, null, out _);

        public string Finish(MappedCall call, string result, (string Name, string Value) binding, out int bindingOffset)
            => Finish(call, result, logical: false, null, preferCompact: false, binding, out bindingOffset);

        public string Finish(MappedCall call, string result, Func<LetProgram, LetProgram> compact)
            => Finish(call, result, logical: false, compact, preferCompact: false, null, out _);

        public string FinishCompact(MappedCall call, string result, Func<LetProgram, LetProgram> compact)
            => Finish(call, result, logical: false, compact, preferCompact: true, null, out _);

        // Calc can display a logical returned by LET as a number. Compare after LET to retain the logical type.
        public string FinishLogical(MappedCall call, string result)
            => Finish(call, result, logical: true, null, preferCompact: false, null, out _);

        public string Finish(string result, bool logical, out LetProgram? program)
            => Render(result, logical, compose: false, retainDeclarations: nested, null, out program, out _);

        private string Finish(MappedCall call, string result, bool logical, Func<LetProgram, LetProgram>? compact, bool preferCompact,
            (string Name, string Value)? binding, out int bindingOffset)
        {
            var formula = Render(result, logical, compose: true, retainDeclarations: nested || compact is not null, binding, out var program, out bindingOffset);
            call.GeneratedLet = nested ? program : null;
            if (preferCompact && Compact() is { } shorter) { bindingOffset = -1; return shorter; }
            if (Fits(formula)) { return formula; }
            formula = Render(result, logical, compose: false, retainDeclarations: nested, binding, out var separate, out bindingOffset);
            call.GeneratedLet = separate;
            if (Fits(formula) || preferCompact || Compact() is not { } compactFormula) { return formula; }
            bindingOffset = -1;
            return compactFormula;

            string? Compact()
            {
                if (compact is null || program is null || program.Declarations.Count > MaxLetBindings) { return null; }
                var reduced = compact(program);
                var candidate = RenderProgram(reduced);
                if (!Fits(candidate)) { return null; }
                call.GeneratedLet = nested ? reduced : null;
                return candidate;
            }

            bool Fits(string expression) => expression.Length + call.PrefixLength <= MaxFormulaLength;
        }

        private string Render(string result, bool logical, bool compose, bool retainDeclarations,
            (string Name, string Value)? trackedBinding, out LetProgram? program, out int bindingOffset)
        {
            var output = new StringBuilder(LetOpen);
            List<LetDeclaration>? declarations = retainDeclarations ? [] : null;
            var count = bindings.Count;
            var emitted = 0;
            var scopes = 1;
            var valueOffset = -1;
            HashSet<string>? declared = null;
            foreach (var binding in bindings)
            {
                var value = binding.Expression;
                if (compose && binding.Operand is { } operand && operand.Program.Declarations.Count <= MaxLetBindings - count)
                {
                    foreach (var declaration in operand.Program.Declarations) { Append(declaration); }
                    value = operand.Result;
                    count += operand.Program.Declarations.Count;
                }
                Append(new(binding.Name, value));
            }
            program = declarations is null ? null : new(declarations, logical ? AsLogical(result) : result)
            {
                ArrayEagerError = this.ArrayEagerError
            };
            // LET requires at least one declaration. Keep the result and its
            // composition metadata even when the scope has no bindings.
            bindingOffset = valueOffset;
            var expression = emitted == 0 ? result : output.Append(result).Append(')', scopes).ToString();
            return logical ? AsLogical(expression) : expression;

            void Append(LetDeclaration declaration)
            {
                if (!KeepDateValueBinding(declaration, ref declared)) { return; }
                if (emitted == MaxLetBindings)
                {
                    output.Append(LetOpen);
                    scopes++;
                    emitted = 0;
                }
                output.Append(declaration.Name).Append(',');
                if (trackedBinding is { } tracked && ReferenceEquals(declaration.Value, tracked.Value))
                {
                    // Track the original binding exactly once in this rendering.
                    valueOffset = valueOffset == -1 && ReferenceEquals(declaration.Name, tracked.Name) ? output.Length : -2;
                }
                output.Append(declaration.Value).Append(',');
                declarations?.Add(declaration);
                emitted++;
            }
        }

        private readonly record struct Binding(string Name, string Expression, LetOperand? Operand);
    }
}
