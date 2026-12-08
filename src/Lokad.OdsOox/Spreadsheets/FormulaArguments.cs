using System.Globalization;
using System.Text;

namespace Lokad.OdsOox;

internal sealed partial class OpenFormula
{
    private sealed record FormulaArea(ReferenceEnd First, ReferenceEnd Last);
    private sealed class MappedCall(string name, int opening, int sequence, int prefixLength)
    {
        public string Name { get; } = name;
        public int Opening { get; } = opening;
        public int Sequence { get; } = sequence;
        public int PrefixLength { get; } = prefixLength;
        public (int Opening, string Reference)? LiveNumericCriterion { get; set; }
        public (int Opening, string Reference)? EarlierLiveNumericCriterion { get; set; }
        public (int Opening, string Reference)? FirstLiveNumericCriterion { get; set; }
        public (int Opening, bool Grouped)? ExplicitDecimalCriterion { get; set; }
        public (int Opening, string Reference)? NumberValueTextInput { get; set; }
        public (int Opening, string Reference, string Native, string DecimalPoint, string Grouping)? LocalizedTextNumericCriterion { get; set; }
        public int? StackEagerFrom { get; set; }
        public bool LaterLogicalErrorInspector { get; init; }
        public bool FinanceIndex { get; init; }
        public bool HasFutureValueIrr { get; set; }
        public string[]? FutureValueRateOperands { get; set; }
        public bool OffsetSelector { get; init; }
        public bool ClassifiesFailedOffset { get; set; }
        public MathClassifierOperand? ClassifyingMathPrimary { get; set; }
        public bool OffsetArrayPredicate { get; set; }
        public bool LookupArrayResult { get; set; }
        public string? LegacyLookupDisplay { get; set; }
        public string? LookupArrayMaterialization { get; set; }
        public bool ScalarLookupResult { get; set; }
        public bool LookupKeyErrorInspected { get; set; }
        public string? LookupQuery { get; set; }
        public OffsetChoice? OffsetChoice { get; set; }
        public NativeReferenceCall? ReferenceCall { get; set; }
        public OffsetChoice? ProjectedListChoice { get; set; }
        public bool VectorListReference { get; set; }
        public WorksheetIndexUse WorksheetIndex { get; init; }
        public bool HasOrdinaryIndex { get; set; }
        public int ExplicitReferenceOperators { get; set; }
        public int NestedReferenceOperators { get; set; }
        public bool HasExplicitReferenceOperator => ExplicitReferenceOperators != 0;
        public bool HasNestedReferenceOperator => NestedReferenceOperators != 0;
        public bool IndexHasArea { get; set; }
        public CellProperty? CellQuery { get; set; }
        public string? FinanceSelectionFailure { get; set; }
        public string? ComparisonIndexReference { get; set; }
        public bool HasFinanceIndexProjection { get; set; }
        public FinanceIndexSlice? FinanceSlice { get; set; }
        public int FinanceArrayOperandCount { get; set; }
        public int FinanceIntersectionCount { get; set; }
        public bool HasArrayDepreciation { get; set; }
        public LetProgram? GeneratedLet { get; set; }
        public bool SortReturnsNumeric { get; set; }
        public FormulaPresenceStatus? PresenceStatus { get; set; }
        public PermutationArgument? FirstPermutation { get; set; }
        public List<PermutationArgument>? SharedPermutations { get; set; }
        public PermutationProduct? PermutationProduct { get; set; }
        public PermutationFactor? ProductFactor { get; set; }
        public List<(int Start, int End)> Arguments { get; } = [];
    }

    private (string Text, FormulaArea Area)? StaticArea((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end != start + 1 || tokens[start].Area is not { } area)
        { Unsupported("Matching functions currently require one explicit static worksheet reference per range argument."); return null; }
        if (!SameWorksheet(area))
        { Unsupported("Matching functions do not support three-dimensional worksheet ranges."); return null; }
        return (tokens[start].Text, area);
    }

    private (string Text, LookupRangeBounds? Bounds, FormulaArea? Direct)? ReadMatchingRange(
        (int Start, int End) argument, string function, string? unbounded)
    {
        var (start, end) = Unwrap(argument);
        var database = IsDatabaseFunction(function);
        if (database && end == start + 1 && tokens[start].OffsetReference)
        { return (tokens[start].Text, null, null); }
        if (end == start + 1 && tokens[start] is { DefinedName: true } name)
        {
            if (lookupNames.BindMatchingRange(name.Text, context.Sheet, database, qualifyLocal: database && namedDefinition,
                allowComputedReference: database) is { } bound)
            { return (bound.Reference, bound.Bounds, null); }
            UnsupportedReference($"A {function} name requires a fixed cell range in its visible scope.");
            return null;
        }
        if (StaticArea(argument) is not { } source) { return null; }
        var (text, reference) = source;
        if (reference.First.Shape != 0 && unbounded is not null) { UnsupportedReference(unbounded); return null; }
        var (left, top, right, bottom) = CriteriaBounds(reference);
        return (text, new(bottom - top + 1, right - left + 1, top, left), reference);
    }

    private bool SameWorksheet(FormulaArea area)
    {
        var first = area.First.Sheet ?? context.Sheet;
        return string.Equals(first, area.Last.Sheet ?? first, StringComparison.OrdinalIgnoreCase);
    }

    private FormulaArea? SingleSheetFormulaColumn((int Start, int End) argument)
    {
        var (first, last) = Unwrap(argument);
        return last == first + 1 && tokens[first] is
            { AuthoredReference: true, ContainsAbsentWorksheet: false, Area: { } area }
            && area.First.Shape == 0 && area.Last.Shape == 0 && area.First.Column == area.Last.Column
            && area.First.Row < area.Last.Row && SameWorksheet(area) ? area : null;
    }

    private bool IsExplicitLocalRelativeSingleton((int Start, int End) argument)
        => IsExplicitRelativeSingleton(argument, allowQualified: false);

    private bool IsExplicitRelativeSingleton((int Start, int End) argument, bool allowQualified)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1
            && tokens[start] is { ExplicitRange: true, AuthoredReference: true, ContainsAbsentWorksheet: false,
                Area: { First: { FixedColumn: false, FixedRow: false },
                    Last: { FixedColumn: false, FixedRow: false } } area }
            && (allowQualified ? SameWorksheet(area) : area is { First.Sheet: null, Last.Sheet: null })
            && IsSingleCell(area);
    }

    private const string RegexLiteralOperators = "\\.^$|?*+()[]{}";

    private string? RegexLiteral(string source, string role)
    {
        var result = new StringBuilder(source.Length);
        for (var index = 0; index < source.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var value = source[index];
            if (value == '\\')
            {
                if (++index == source.Length || !RegexLiteralOperators.Contains(source[index]))
                { return UnsupportedReference("This " + role + " uses a regular-expression escape without a literal mapping."); }
                result.Append(source[index]);
            }
            else if (RegexLiteralOperators.Contains(value))
            { return UnsupportedReference("This " + role + " uses a regular-expression operator without a literal mapping."); }
            else { result.Append(value); }
        }
        return result.ToString();
    }

    private string? MatchingPredicate(string range, string source, bool lookup, out int nesting)
    {
        nesting = 2;
        string? literal = source; string? pattern = null;
        if (MatchingSyntax == FormulaMatchSyntax.RegularExpression) { literal = RegexLiteral(source, "criterion"); }
        else if (MatchingSyntax == FormulaMatchSyntax.Wildcard) { (literal, pattern) = Wildcard(source); }
        if (literal is null) { return null; }
        if (pattern is null)
        {
            var key = MatchingSyntax == FormulaMatchSyntax.RegularExpression ? source : literal;
            if (key.Length == 0 || FiniteNumber(key) || char.IsAsciiDigit(key[0]) || key[0] is '+' or '-'
                || key.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || key.Equals("FALSE", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith('#') || key.Any(char.IsDigit) && key.Any(c => char.IsWhiteSpace(c) || c is '/' or ':' || !lookup && c == '-'))
            { return UnsupportedReference("This literal matching key can require locale-specific numeric, logical, error or date coercion and is omitted."); }
            return TextPredicate(range, literal);
        }
        nesting = 4;
        // SEARCH ignores control-character anchors in Excel. PCRE2 absolute anchors retain
        // whole-cell semantics, including newlines and supplementary Unicode characters.
        // ODF text conversion retains TRUE/FALSE for logical values.
        var text = "IF(ISLOGICAL(" + range + "),IF(" + range + ",\"TRUE\",\"FALSE\")," + range + ")&\"\"";
        return "IFERROR(NOT(ISBLANK(" + range + "))*_xlfn.REGEXTEST(" + text + "," + Quote(pattern) + ",1),0)";

        (string? Literal, string? Pattern) Wildcard(string value)
        {
            var decoded = new StringBuilder(value.Length); var regex = new StringBuilder("\\A"); var active = false;
            for (var i = 0; i < value.Length; i++)
            {
                context.CancellationToken.ThrowIfCancellationRequested(); var c = value[i];
                if (c == '~')
                {
                    if (!TryReadWildcardEscape(value, ref i, out c))
                    { UnsupportedReference("This wildcard escape has no qualified mapping; the matching formula is omitted."); return (null, null); }
                }
                else if (c is '*' or '?')
                { regex.Append(c == '*' ? "(?s:.*)" : "(?s:.)"); active = true; decoded.Append(c); continue; }
                decoded.Append(c);
                if ("\\.^$|?*+()[]{}".Contains(c)) { regex.Append('\\'); }
                regex.Append(c);
            }
            regex.Append("\\z"); return (decoded.ToString(), active ? regex.ToString() : null);
        }
        static string Quote(string text) => "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static bool TryReadWildcardEscape(ReadOnlySpan<char> source, ref int index, out char literal)
    {
        literal = ++index < source.Length ? source[index] : default;
        return literal is '*' or '?' or '~';
    }

    private static bool FiniteNumber(string source)
        => TryFiniteNumber(source, out _);

    private static bool TryFiniteNumber(ReadOnlySpan<char> source, out double number)
        => double.TryParse(source, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private (int Start, int End) Unwrap((int Start, int End) argument)
    {
        var (start, end) = argument;
        // Only remove an enclosing pair recorded by the parser. The end tokens of
        // (A1)+(B1) belong to different groups; removing them changes the expression.
        while (end - start >= 2 && tokens[start].GroupEnd == end - 1) { start++; end--; }
        return (start, end);
    }

    private bool IsSavedReferenceError((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return end == start + 1 && tokens[start].Text == "#REF!";
    }

    private bool TrySignedNumericLiteral((int Start, int End) argument, out double value)
    {
        var (first, last, _, negative) = UnwrapSignedOperand(argument);
        value = 0;
        if (last != first + 1 || !tokens[first].TryNumericLiteral(out value)) { return false; }
        if (negative) { value = -value; }
        return true;
    }

    private string? NumericLogicalLiteral(int start, int end)
        => end == start + 2 && tokens[start + 1].Text == ")"
            ? tokens[start].Text switch { "TRUE(" => "1", "FALSE(" => "0", _ => null } : null;

    private void ReplaceMapped(MappedCall call, string expression)
    {
        var calcSelector = ReferenceOrdinalContext() && expression.Contains(LetOpen, StringComparison.Ordinal)
            ? NativeCalcSelector(call) : null;
        var extent = call.Name switch
        {
            "ABS" or "SIGN" or "INT" when call.Arguments.Count == 1 && InArrayCalculation() => StaticOperandExtent(call.Arguments[0]),
            "INDEX" when expression.StartsWith("INDEX(", StringComparison.Ordinal) && InArrayCalculation() => StaticIndexExtent(call),
            XLookup when call.ScalarLookupResult => (1, 1),
            "CELL" => (1, 1),
            _ => null
        };
        var cashFlowSelection = call.Name == "INDEX" ? InnermostMappedCall() switch
        {
            { Name: "NPV", Arguments.Count: > 0 } => ReadCashFlowSelection(call, periodicReturn: false),
            var parent when IsCashFlowProjection(parent) => ReadCashFlowSelection(call, periodicReturn: true),
            _ => null
        } : null;
        // INDEX can also be mapped through array arithmetic. Apply the same scalar
        // reference handling there without changing the admission of array operands.
        var financeIndexSelection = call.Name == "INDEX" && expression.StartsWith("INDEX(", StringComparison.Ordinal)
            && IsFinanceIndexSelection(call);
        var unboundSumProduct = call.Name == "SUMPRODUCT" && (composeMatrix || expression.StartsWith("SUMPRODUCT(", StringComparison.Ordinal));
        var wideSumProduct = ClassifyWideSumProduct(call, expression);
        var mayReturnReference = tokens[call.Opening].MayReturnReference;
        var listOrdinalChoice = validationBareSelector && !call.OffsetSelector && call.Name is "IF" or "CHOOSE";
        var arrayListOrdinal = listOrdinalChoice && call.Arguments.Any(HasCalcArrayArgument);
        var positiveListOrdinal = listOrdinalChoice && !arrayListOrdinal
            && (call is { Name: "IF", Arguments.Count: 3 } or { Name: "CHOOSE", Arguments.Count: >= 2 })
            && call.Arguments.Skip(1).All(IsPositiveListOrdinal);
        var textChoices = call.Name is "IF" or "IFERROR" or "IFNA" or "CHOOSE"
            && (InRegexChoiceOperand() || InTextPictureChoiceOperand())
            ? ReadAuthoredTextChoices(call) : null;
        var typeOperand = frames.Exists(static frame => frame.Mapped?.Name == "TYPE");
        var conditionalType = call.Name == "IF" && typeOperand
            ? ClassifyConditionalType(call) : null;
        var valueIndex = call.Name == "INDEX" && typeOperand && ArrayOperandProducesValues(call.Arguments[0]);
        if (valueIndex) { mayReturnReference = false; }
        string? referenceTest = null;
        var (sheetSelection, scalarSheetSelector, singleSheetSelector) = CompileSheetSelection(call);
        if (mayReturnReference && ReferenceSelectionConsumer() is { } selectionConsumer)
        {
            var probability = IsDistributionFunction(selectionConsumer.Name);
            referenceTest = ConditionalReferenceTest(call, selectionConsumer.Name is "TYPE" or TextSplit
                || IsNumeralFunction(selectionConsumer.Name) || probability || IsZTest(selectionConsumer.Name));
            if (probability && referenceTest is not null && call.Arguments.All(IsScalarTest)) { extent = (1, 1); }
        }
        var numericRadixFallback = call.Name == "IFERROR" && (expression.Contains(BaseBindingPrefix, StringComparison.Ordinal)
            || expression.Contains(SignedRadixBindingPrefix, StringComparison.Ordinal)
            || expression.Contains(ValueBindingPrefix, StringComparison.Ordinal))
            && call.Arguments.All(IsNumericOperand);
        var selector = frames.Exists(static frame => frame.Mapped is
            { Name: Take or Drop or Expand or ChooseRows or ChooseColumns or ToCol or ToRow or WrapCols or WrapRows
                or TextBefore or TextAfter or TextSplit, Arguments.Count: > 0 });
        if (selector && call.Name is "IF" or "IFERROR" or "CHOOSE"
            && call.Arguments.Count > 0 && call.Arguments.All(argument => argument.Start != argument.End && IsScalarOrSingletonArray(argument)))
        { extent = (1, 1); }
        var mayReturnArray = arrayListOrdinal || composeMatrix && (selector || frames.Exists(static frame => frame.Mapped?.Name == Sequence))
            && call.Name is not ("SUM" or "AVERAGE" or "MIN" or "MAX" or "COUNT" or "COUNTA" or "COUNTBLANK"
                or "PRODUCT" or "SUMSQ" or "SUMPRODUCT" or "ROWS" or "COLUMNS" or "TYPE" or "MDETERM")
            && extent != (1, 1) && call.Arguments.Any(HasCalcArrayArgument);
        var lookupArrayResult = call.LookupArrayResult || authoredArray && call.Name switch
        {
            "IF" or "CHOOSE" => call.Arguments.Skip(1).Any(ReturnsLookupArray),
            "IFERROR" or "IFNA" => call.Arguments.Any(ReturnsLookupArray),
            _ => false
        };
        call.LegacyLookupDisplay ??= LegacyLookupBranchDisplay(call);
        var branchValues = valueIndex || call.Name is "IF" or "IFERROR" or "IFNA" or "CHOOSE"
            && frames.Exists(static frame => frame.Mapped?.Name is HStack or VStack or ToCol or ToRow or WrapCols or WrapRows)
            && call.Arguments.Count >= 2 && call.Arguments.Skip(call.Name is "IF" or "CHOOSE" ? 1 : 0).All(ArrayOperandProducesValues);
        var delimiterBranchText = frames.Exists(static frame => frame.Mapped?.Name is TextBefore or TextAfter or TextSplit)
            && (call is { Name: "IF", Arguments.Count: 3 } && call.Arguments.Skip(1).All(DelimiterOperandIsText)
                || call is { Name: "IFERROR" or "IFNA", Arguments.Count: 2 } && call.Arguments.All(DelimiterOperandIsText));
        int? splitTextBound = null;
        if (InTextSplit())
        {
            var branches = call.Name switch { "IF" when call.Arguments.Count == 3 => 1, "IFERROR" or "IFNA" when call.Arguments.Count == 2 => 0, _ => -1 };
            if (branches >= 0)
            {
                var values = call.Arguments.Skip(branches).ToArray();
                delimiterBranchText |= values.All(SplitDelimiterIsText);
                var lengths = values.Select(TextSplitMaximumLength).ToArray();
                if (lengths.All(static length => length is not null)) { splitTextBound = lengths.Max(); }
            }
        }
        var currencyBranch = call.Name is "IF" or "IFERROR" or "IFNA"
            && call.GeneratedLet is { } program && program.Declarations.Any(static binding => binding.Name.StartsWith(CurrencyFormatBindingPrefix, StringComparison.Ordinal))
            && (call.Name != "IF" || call.Arguments.Count == 3)
            && call.Arguments.Skip(call.Name == "IF" ? 1 : 0).All(IsTextChoice);
        ReplaceTail(call.Opening, expression, IsDateTimeFunction(call.Name) || IsBitwiseOperation(call.Name) || IsMappedScalarMath(call.Name) || IsElementaryMath(call.Name)
            || IsDistributionFunction(call.Name) || IsChiSquareTest(call.Name) || IsZTest(call.Name)
            || ComposesNativeArguments(call.Name) || IsReferenceQuery(call.Name)
            || unboundSumProduct || call.FinanceSelectionFailure is not null
            || call is { Name: "IF", GeneratedLet: not null, Arguments.Count: 3 }
                && IsNumericOperand(call.Arguments[1]) && IsNumericOperand(call.Arguments[2])
            || call.HasArrayDepreciation || numericRadixFallback || IsSignedRadixFunction(call.Name) && call.Name.EndsWith("DEC", StringComparison.Ordinal)
            || IsDatabaseFunction(call.Name)
            || call.CellQuery is CellProperty.Column or CellProperty.Row or CellProperty.Sheet
            || call.Name is "MOD" or "POWER" or "MULTINOMIAL" or "GCD" or "LCM" or "CODE" or "UNICODE" or "NUMBERVALUE"
                or "N" or "ERROR.TYPE" or "TYPE" or "FVSCHEDULE" or "LEN" or "FIND" or "ARABIC" or "DECIMAL" or "VALUE" or "MDETERM" or AuthoredAggregate,
            null, DeferredDateValueLength(expression, call.GeneratedLet));
        var returnsText = call.Name is "CHAR" or "DOLLAR" or "FIXED" or "TEXT" or "UNICHAR" or "ROMAN" or "BASE" or Concatenate or TextBefore or TextAfter or LibreOfficeRegex
            || call.CellQuery == CellProperty.Address
            || IsSignedRadixFunction(call.Name) && !call.Name.EndsWith("DEC", StringComparison.Ordinal) || delimiterBranchText || currencyBranch
            || call.GeneratedLet is not null && IsNativeTextProducer(call.Name);
        var returnsLogical = typeOperand && IsLogicalFunction(call.Name);
        var matrixValue = call.Name switch
        {
            "MUNIT" or "MMULT" or "FREQUENCY" or Sequence or Sort or Unique or Take or Drop or Expand
                or ChooseRows or ChooseColumns or HStack or VStack or ToCol or ToRow or WrapCols or WrapRows or TextSplit
                => MatrixValueKind.Constructed,
            "MINVERSE" => MatrixValueKind.Inverse,
            "TRANSPOSE" => MatrixValueKind.Transposed,
            _ => MatrixValueKind.None
        };
        if (call.GeneratedLet is not null || calcSelector is not null || call.PresenceStatus is not null || returnsText || returnsLogical || conditionalType is not null
            || textChoices is not null
            || matrixValue != MatrixValueKind.None || mayReturnArray || call.ProductFactor is not null
            || extent is not null || financeIndexSelection || mayReturnReference || branchValues || call.OffsetArrayPredicate
            || positiveListOrdinal || call.VectorListReference || lookupArrayResult || call.LookupQuery is not null
            || call.LegacyLookupDisplay is not null || wideSumProduct != WideSumProductResult.None)
        {
            tokens[^1] = tokens[^1] with
            {
                GeneratedLet = call.GeneratedLet, CalcSelector = calcSelector, SheetSelection = sheetSelection, ScalarSheetSelector = scalarSheetSelector,
                SingleSheetSelector = singleSheetSelector,
                ReturnsText = returnsText, ReturnsLogical = returnsLogical, ConditionalType = conditionalType, TextSplitLengthBound = splitTextBound,
                AuthoredTextChoices = textChoices,
                MaterializedValues = branchValues, MatrixValue = matrixValue, MayReturnArray = mayReturnArray,
                WideSumProduct = wideSumProduct,
                SortReturnsNumeric = call.SortReturnsNumeric,
                ProductFactor = call.ProductFactor, PresenceStatus = call.PresenceStatus,
                ComputedExtent = extent, FinanceIndexSelection = financeIndexSelection, FinanceSelectionFailure = call.FinanceSelectionFailure,
                FinanceSlice = call.FinanceSlice, MayReturnReference = mayReturnReference, ReferenceTest = referenceTest,
                OffsetReference = call.OffsetSelector || call.Name == "OFFSET", OffsetChoice = call.OffsetChoice, ReferenceCall = call.ReferenceCall,
                OffsetArrayPredicate = call.OffsetArrayPredicate,
                LookupArrayResult = lookupArrayResult,
                LegacyLookupDisplay = call.LegacyLookupDisplay,
                LookupArrayMaterialization = call.LookupArrayMaterialization,
                LookupQuery = call.LookupQuery,
                VectorListReference = call.VectorListReference, PositiveListOrdinal = positiveListOrdinal,
                ProjectedListChoice = call.ProjectedListChoice
            };
        }
        if (cashFlowSelection is not null)
        { tokens[^1] = tokens[^1] with { CashFlowSelection = cashFlowSelection }; }

        bool IsTextChoice((int Start, int End) argument)
        {
            var (first, last) = Unwrap(argument);
            return last == first + 1 && (tokens[first].ReturnsText || tokens[first].Text.StartsWith('"'));
        }
    }

    private string Argument((int Start, int End) argument) => TokenText(Unwrap(argument));

    private string TokenText((int Start, int End) argument)
    {
        var output = new StringBuilder();
        AppendTokens(output, argument.Start, argument.End);
        return output.ToString();
    }

    private void AppendTokens(StringBuilder output, int start, int end)
    {
        for (var index = start; index < end; index++) { AppendToken(output, tokens[index]); }
    }

    private void AppendToken(StringBuilder output, Token token)
    {
        var text = token.Text;
        if (text.Length == 0)
        {
            if (token.IndexComparison is not null) { Limit("A formula exceeds the XLSX 8192-character bound."); }
            if (token.ProductFactor is not { } factor) { throw new InvalidOperationException("A deferred permutation has no consumer."); }
            text = factor.Standalone ??= RenderArrayPermutation(factor.Call, factor.Value, repetition: false);
            if (output.Length + text.Length > MaxFormulaLength) { Limit("A formula exceeds the XLSX 8192-character bound."); }
        }
        if (token.Before) { output.Append('('); }
        output.Append(text);
        if (token.After) { output.Append(')'); }
    }

    private string? CompileAggregate(MappedCall call)
    {
        if (IsPairedStatistic(call.Name)) { return CompilePairedStatistic(call); }
        if (IsRank(call.Name)) { return CompileRank(call); }
        if (IsPercentRank(call.Name)) { return CompilePercentRank(call); }
        if (call.Name == "MODE") { return CompileMode(call); }
        if (call.Name == "XOR") { return CompileXor(call); }
        if (call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        if (IsMean(call.Name)) { return CompileMean(call); }
        if (call.Name == "SUMPRODUCT") { return CompileSumProduct(call); }
        if (IsOrderStatistic(call.Name))
        {
            if (call.Arguments.Count != 2) { Invalid(); }
            var rank = TokenText(call.Arguments[1]);
            if (IsQuantile(call.Name)) { return CompileQuantile(call, rank); }
            if (call.Name == "TRIMMEAN") { return CompileTrimmedMean(call, rank); }
            // ODF rounds before checking the rank bounds. Native SMALL/LARGE can reject
            // the original fractional value first, even when its rounded rank is valid.
            var expression = call.Name + "(" + TokenText(call.Arguments[0]) + ","
                + (call.Name == "SMALL" ? "INT(" + rank + ")" : "ROUNDUP(" + rank + ",0)") + ")";
            CheckNesting(expression, call.Name);
            return expression;
        }
        var function = call.Name == "SKEWP" ? "_xlfn.SKEW.P" : call.Name;
        var arguments = IncludesTextAndLogicals(call.Name) ? call.Arguments.Select(TypedArgument) : call.Arguments.Select(TokenText);
        return function + "(" + string.Join(',', arguments) + ")";

        string TypedArgument((int Start, int End) argument)
        {
            // Calc counts a literal string as zero, even if the string spells a number.
            var (start, end) = Unwrap(argument);
            return end == start + 1 && tokens[start].Text.StartsWith('"') ? "0" : TokenText(argument);
        }
    }

    private string CompileSumProduct(MappedCall call)
    {
        if (call.HasArrayDepreciation) { return CompileDepreciationSumProduct(call); }
        if (call.SharedPermutations is { } permutations) { return CompileSharedProducts(permutations, null); }
        if (call.PermutationProduct is { } product && IsCompletePermutationProduct(call, product))
        { return CompileSharedProducts(null, product); }
        var operands = new string[call.Arguments.Count];
        var valueArrays = call.Arguments.Any(ContainsValueArray);
        var numericWrapper = NumericWideSumProductOperand();
        var separateScopes = valueArrays || numericWrapper >= 0 || call.Arguments.Any(HasIndependentScopes);
        var inline = separateScopes || operands.Length > MaxLetBindings;
        var independentBase = separateScopes && call.Arguments.Any(argument =>
            tokens.Skip(argument.Start).Take(argument.End - argument.Start)
                .Any(token => token.Text.Contains(BaseBindingPrefix, StringComparison.Ordinal)));
        List<int> bound = [];
        for (var index = 0; index < operands.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = call.Arguments[index];
            if (index == numericWrapper) { operands[index] = "(" + TokenText(argument) + ")*1"; }
            else if (valueArrays && ContainsValueArray(argument) && NumericArrayExpression(argument)) { operands[index] = TokenText(argument); }
            else if (inline && DirectOperand(argument, independentBase || valueArrays) is { } direct) { operands[index] = direct; }
            else { bound.Add(index); }
        }

        LetScope? shared = null;
        if (!separateScopes && bound.Count is > 0 and <= MaxLetBindings)
        {
            // The opening index keeps the bindings of composed calls distinct.
            var prefix = "_xlpm.p" + call.Opening.ToString(CultureInfo.InvariantCulture) + ".";
            shared = new LetScope(prefix, InLetComposition());
        }
        // Separate scopes retain each operand's shape and avoid nested LETs when
        // one scope cannot hold all the bindings.
        foreach (var index in bound)
        {
            var scope = shared ?? new LetScope("_xlpm.", false);
            var stem = shared is null ? "p" : (index + 1).ToString(CultureInfo.InvariantCulture);
            var argument = call.Arguments[index];
            scope.Bind(stem, TokenText(argument), GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument));
            var operand = CoerceSumProductOperand(scope.Prefix + stem);
            operands[index] = shared is null ? scope.Finish(call, operand) : operand;
        }
        var native = NativeCall(call.Name, operands);
        var expression = shared?.Finish(call, native) ?? native;
        CheckNesting(expression, call.Name);
        arrayFormula = true;
        return expression;

        int NumericWideSumProductOperand()
        {
            if (call.Arguments.Count != 2 || call.Opening != 0 || frames.Count != 1
                || namedDefinition || validationRange || validationScalar) { return -1; }
            // This sibling is already a scalar numeric literal. Keep the
            // outer reduction, operand order and numeric/error result intact.
            if (TrySignedNumericLiteral(call.Arguments[1], out _) && IsNumericWrapper(call.Arguments[0])) { return 0; }
            return TrySignedNumericLiteral(call.Arguments[0], out _) && IsNumericWrapper(call.Arguments[1]) ? 1 : -1;

            bool IsNumericWrapper((int Start, int End) argument)
            {
                var (first, last) = Unwrap(argument);
                return last == first + 1 && tokens[first].WideSumProduct == WideSumProductResult.NumericChoice
                    || last == first + 3 && tokens[first].WideSumProduct == WideSumProductResult.Direct
                        && tokens[first + 1].Text == "+" && tokens[first + 2].NumericLiteral;
            }
        }

        string CompileSharedProducts(IReadOnlyList<PermutationArgument>? direct, PermutationProduct? product)
        {
            var scope = new LetScope(PermutationProductBindingPrefix, InLetComposition(), NextPermutationBinding);
            var inputs = new string[call.Arguments.Count];
            if (product is not null)
            {
                var members = product.Factors.Select(factor => factor.Value).ToArray();
                var values = BindSharedPermutations(scope, members, keepMissingPositions: true);
                inputs[product.Position] = values.Length == 2
                    ? MultiplyPermutations(scope, members[0], members[1], values[0].Value, values[1].Value)
                    : MultiplyPermutationChain(scope, call.Arguments[product.Position], members, values);
            }
            if (direct is not null)
            {
                var values = BindSharedPermutations(scope, direct.Select(operand => operand.Value).ToArray(), keepMissingPositions: false);
                for (var index = 0; index < direct.Count; index++)
                { inputs[direct[index].Position] = values[index].Value; }
            }
            for (var index = 0; index < inputs.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (inputs[index] is not null) { continue; }
                var argument = call.Arguments[index];
                inputs[index] = DirectOperand(argument, keepNumericMatrix: false) ?? CoerceSumProductOperand(scope.Bind("operand", TokenText(argument),
                    GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument)));
            }
            var formula = scope.Finish(call, NativeCall(call.Name, inputs), CompactPermutationBindings);
            CheckNesting(formula, call.Name);
            arrayFormula = true;
            return formula;
        }

        string? DirectOperand((int Start, int End) argument, bool keepNumericMatrix)
        {
            var (first, last, signed, _) = UnwrapSignedOperand(argument);
            if (!signed && NumericLogicalLiteral(first, last) is { } logical) { return logical; }
            if (last != first + 1) { return null; }
            var token = tokens[first];
            if (token.NumericLiteral) { return TokenText(argument); }
            if (HasIndependentScopes(argument)) { return "(" + TokenText(argument) + ")*1"; }
            if (signed) { return null; }
            // A separate LET around a numeric matrix can make Calc scalarize the
            // neighboring formatter. The matrix already has the required type.
            if (keepNumericMatrix && token.ConstantArray && token.Text.AsSpan().IndexOfAny("\"#TF") < 0)
            { return token.Text; }
            if (token.Text.StartsWith('"')) { return "0"; }
            if (IsError(token.Text)) { return token.Text; }
            return token.Area is null ? null : CoerceSumProductOperand(token.Text);
        }

        bool HasIndependentScopes((int Start, int End) argument)
        {
            var (first, last, _, _) = UnwrapSignedOperand(argument);
            return last == first + 1 && tokens[first] is { Numeric: true, GeneratedLet: null } token
                && token.Text.Contains(LetOpen, StringComparison.Ordinal);
        }

        bool ContainsValueArray((int Start, int End) argument)
            => tokens.FindIndex(argument.Start, argument.End - argument.Start, static token => token.GeneratedLet is null
                && token.Text.Contains(ValueBindingPrefix, StringComparison.Ordinal) && token.Text.Contains("_xlfn.MAP(", StringComparison.Ordinal)) >= 0;

        bool NumericArrayExpression((int Start, int End) argument)
            // A numeric operand can retain the inner MAP scope without wrapping it in another LET.
            => tokens.FindIndex(argument.Start, argument.End - argument.Start, static token => !token.Numeric
                && token.Text is not ("+" or "-" or "*" or "/" or "^" or "%" or "(" or ")")
                && !(token.ConstantArray && token.Text.AsSpan().IndexOfAny("\"#TF") < 0)) < 0;

    }

    private WideSumProductResult ClassifyWideSumProduct(MappedCall call, string expression)
    {
        if (call.Name == "SUMPRODUCT" && call.Arguments.Count > MaxLetBindings && call.GeneratedLet is null
            && expression.StartsWith("SUMPRODUCT(", StringComparison.Ordinal) && expression.Contains(LetOpen, StringComparison.Ordinal))
        { return WideSumProductResult.Direct; }
        if (call is not { Name: "IF", Arguments.Count: 3, GeneratedLet: null } || InnermostMappedCall()?.Name != "SUMPRODUCT"
            || !expression.StartsWith("IF(", StringComparison.Ordinal)) { return WideSumProductResult.None; }
        var (first, last) = Unwrap(call.Arguments[1]);
        // A text-producing IF arm needs the existing typed operand scope,
        // since multiplying that result by one can coerce or reject the text.
        return last == first + 1 && tokens[first].WideSumProduct == WideSumProductResult.Direct
            && IsNumericOrErrorResult(call.Arguments[2]) && IsScalarTest(call.Arguments[0])
            ? WideSumProductResult.NumericChoice : WideSumProductResult.None;
    }

    // ODF arrays count logicals and ignore text. Native N can scalarize an array.
    private static string CoerceSumProductOperand(string value) => $"IF(ISTEXT({value}),0,{value}*1)";

    private string CompileQuantile(MappedCall call, string rank)
    {
        var native = NativeStatisticName(call.Name);
        // Calc rounds the selector down before range validation. Native Excel truncates it.
        var selector = native.Contains("QUARTILE", StringComparison.Ordinal) ? "INT(" + rank + ")" : "(" + rank + ")*1";
        var formula = native + "(" + StatisticData(call.Arguments[0], coerceText: true) + "," + selector + ")";
        CheckNesting(formula, call.Name);
        return formula;
    }

    private string CompileRank(MappedCall call)
    {
        var arguments = call.Arguments;
        if (arguments.Count is < 2 or > 3 || arguments[0].Start == arguments[0].End || arguments[1].Start == arguments[1].End)
        { Invalid(); }
        var value = TokenText(arguments[0]);
        var data = StatisticData(arguments[1], coerceText: false);
        var order = arguments.Count == 3 && arguments[2].Start != arguments[2].End ? ",(" + TokenText(arguments[2]) + ")*1" : "";
        return NativeStatisticName(call.Name) + "((" + value + ")*1," + data + order + ")";
    }

    private string StatisticData((int Start, int End) argument, bool coerceText)
    {
        var data = TokenText(argument);
        var (start, end) = Unwrap(argument);
        // Direct logicals are numeric in Calc, while RANK keeps direct text in its sample as text.
        return (coerceText && end == start + 1 && tokens[start].Text.StartsWith('"'))
            || NumericLogicalLiteral(start, end) is not null
            ? "(" + data + ")*1" : data;
    }

    private static string NativeStatisticName(string name)
    {
        const string prefix = "COM.MICROSOFT.";
        return name.StartsWith(prefix, StringComparison.Ordinal) ? "_xlfn." + name[prefix.Length..] : name;
    }

    private string? CompileSubtotal(MappedCall call)
    {
        if (call.Arguments.Count < 2 || call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        if (!TryNumericLiteral(call.Arguments[0], out var code) || code != Math.Truncate(code)
            || code is not (>= 1 and <= 11 or >= 101 and <= 111))
        { return UnsupportedReference("SUBTOTAL requires a literal function code from 1–11 or 101–111."); }

        for (var i = 1; i < call.Arguments.Count; i++)
        {
            var (start, end) = Unwrap(call.Arguments[i]);
            if (end != start + 1 || tokens[start].Area is not { } area)
            { return UnsupportedReference("SUBTOTAL requires explicit worksheet references for its data arguments."); }
            var sheet = area.First.Sheet ?? context.Sheet;
            if (!string.Equals(sheet, area.Last.Sheet ?? sheet, StringComparison.OrdinalIgnoreCase))
            { return UnsupportedReference("SUBTOTAL cannot preserve a three-dimensional data argument."); }
            if (code <= 11 && filters.HasSubtotalVisibilityLoss(sheet, area.First.Row, area.Last.Row))
            { return UnsupportedReference("SUBTOTAL cannot distinguish manual and filter-hidden rows in this data range after conversion."); }
        }
        return "SUBTOTAL(" + code.ToString(CultureInfo.InvariantCulture) + "," + string.Join(',', call.Arguments.Skip(1).Select(TokenText)) + ")";
    }

    private string? CompileRegression(MappedCall call, bool wholeCell)
    {
        var coefficients = call.Name is "LINEST" or "LOGEST";
        var predictionVector = !coefficients && authoredMatrix is not null;
        var count = call.Arguments.Count;
        var unsupported = $"Unsupported formula function: {call.Name}.";
        if (!wholeCell || namedDefinition || validationScalar || validationRange
            || count < (coefficients || predictionVector ? 1 : 3) || count > 4)
        { return UnsupportedReference(unsupported); }

        var implicitPredictor = count < 2 || IsEmpty(1);
        var implicitPrediction = predictionVector && (count < 3 || IsEmpty(2));
        var pointTest = "";
        var multiplePredictors = false;
        var crossAxis = false;
        if (coefficients)
        {
            var intercept = call.Arguments.Count >= 3 ? TokenText(Unwrap(call.Arguments[2])) : "";
            var statistics = call.Arguments.Count == 4 ? TokenText(Unwrap(call.Arguments[3])) : "";
            if (intercept is not ("" or "TRUE()" or "FALSE()") || statistics is not ("" or "TRUE()" or "FALSE()")
                || CoefficientPredictors(statistics == "TRUE()" ? 5 : 1) is not { } predictors)
            { return UnsupportedReference(unsupported); }
            if (predictors > 64)
            { return UnsupportedReference($"{call.Name} exceeds Excel's 64-predictor limit."); }
        }
        else if (call.Arguments.Count == 4 && !LiteralIntercept(3))
        {
            return UnsupportedReference(unsupported);
        }
        else if (authoredMatrix is { } output)
        {
            // The qualified forms omit trailing operands or leave an empty slot before an authored operand.
            if (IsEmpty(count - 1) || PredictionPredictors(output) is not { } prediction)
            { return UnsupportedReference(unsupported); }
            var (predictors, oppositeAxis) = prediction;
            crossAxis = oppositeAxis;
            if (predictors > 64)
            { return UnsupportedReference($"{call.Name} exceeds Excel's 64-predictor limit."); }
            multiplePredictors = predictors > 1;
            if (!implicitPrediction) { pointTest = $",ISREF({TokenText(call.Arguments[2])})"; }
        }
        else
        {
            if (InArrayCalculation() || !IsLocalCriteriaVector(call.Arguments[0], out var height)
                || !IsLocalCriteriaVector(call.Arguments[1], out var predictorHeight) || height != predictorHeight)
            { return UnsupportedReference(unsupported); }

            var point = Unwrap(call.Arguments[2]);
            var livePoint = IsLiveAuthoredCell(point) && tokens[point.Start].Area is { First.Sheet: null };
            if (!livePoint && !TryNumericLiteral(point, out _)) { return UnsupportedReference(unsupported); }
            if (livePoint) { pointTest = $",ISREF({TokenText(point)})"; }
        }

        var knownY = TokenText(call.Arguments[0]);
        var native = NativeCall(call.Name, call.Arguments.Select((argument, index)
            => coefficients && index == 2 && argument.Start == argument.End ? "TRUE()" : TokenText(argument)));
        var predictorTest = implicitPredictor ? "" : $",ISREF({TokenText(call.Arguments[1])})";
        var liveRanges = implicitPredictor && pointTest.Length == 0 ? $"ISREF({knownY})"
            : $"AND(ISREF({knownY}){predictorTest}{pointTest})";
        var expression = $"IF(IFERROR({liveRanges},FALSE()),{native},{ReferenceErrorFormula})";
        CheckNesting(expression, call.Name);
        var deletion = predictionVector
            ? "A deleted training range can retain #REF! where Calc reopens the ODS with Err:502 or Err:504."
            : implicitPredictor ? "A deleted response range can reopen with a different error in XLSX and ODS."
            : "A deleted training range can retain #REF! where Calc reopens the ODS with Err:502.";
        if (predictionVector && !implicitPrediction)
        {
            deletion += multiplePredictors || crossAxis
                ? " A deleted prediction range can retain #REF! where Calc reopens the ODS with Err:502."
                : " A deleted prediction range retains #REF! through reopening.";
            if (multiplePredictors) { deletion += " Excel limits the fit to 64 predictors."; }
        }
        context.Unsupported($"{call.Name} retains the native fit, whose results can differ between editors for singular or nonnumeric data. {deletion}");
        return expression;

        int? CoefficientPredictors(int rows)
        {
            if (authoredMatrix is not { } matrix || matrix.Rows != rows || LocalExtent(call.Arguments[0]) is not { } response)
            { return null; }
            if (implicitPredictor)
            {
                return matrix.Columns == 2 && response is ({ Rows: > 1, Columns: 1 } or { Rows: 1, Columns: > 1 }) ? 1 : null;
            }
            if (LocalExtent(call.Arguments[1]) is not { } predictors
                || PredictorCount(response, predictors) is not { } predictorCount || matrix.Columns != predictorCount + 1)
            { return null; }
            return predictorCount;
        }

        (int Predictors, bool CrossAxis)? PredictionPredictors(MatrixExtent output)
        {
            if (LocalExtent(call.Arguments[0]) is not { } response) { return null; }
            var training = implicitPredictor ? response : LocalExtent(call.Arguments[1]);
            var points = implicitPrediction ? response : LocalExtent(call.Arguments[2]);
            if (training is not { } known || points is not { } prediction
                || PredictorCount(response, known) is not { } predictorCount
                || PredictorCount((output.Rows, output.Columns), prediction) != predictorCount)
            { return null; }
            var oppositeAxis = (response.Rows == 1) != (output.Rows == 1);
            if (oppositeAxis && (predictorCount != 1 || implicitPredictor || implicitPrediction))
            { return null; }
            return (predictorCount, oppositeAxis);
        }

        static int? PredictorCount((int Rows, int Columns) response, (int Rows, int Columns) predictors)
            => response switch
            {
                { Rows: > 1, Columns: 1 } when response.Rows == predictors.Rows => predictors.Columns,
                { Rows: 1, Columns: > 1 } when response.Columns == predictors.Columns => predictors.Rows,
                _ => null
            };

        bool IsEmpty(int index) => call.Arguments[index].Start == call.Arguments[index].End;

        (int Rows, int Columns)? LocalExtent((int Start, int End) argument)
        {
            var (start, end) = Unwrap(argument);
            if (end != start + 1 || tokens[start] is not
                { AuthoredReference: true, ContainsAbsentWorksheet: false,
                    Area: { First: { Sheet: null, Shape: 0 }, Last: { Sheet: null, Shape: 0 } } area }
                || area.First.Row > area.Last.Row || area.First.Column > area.Last.Column)
            { return null; }
            return (area.Last.Row - area.First.Row + 1, area.Last.Column - area.First.Column + 1);
        }

        bool LiteralIntercept(int index) => TokenText(Unwrap(call.Arguments[index])) is "TRUE()" or "FALSE()";
    }

    private string CompilePairedStatistic(MappedCall call)
    {
        var forecast = call.Name == "FORECAST";
        var pair = PairedDataOffset(call.Name);
        RequireArguments(call, pair + 2);
        // OpenFormula pairs positions in equally shaped arrays. Equal element counts
        // alone do not establish that correspondence. Keep both operands live.
        var prefix = "_xlpm.pair" + call.Opening.ToString(CultureInfo.InvariantCulture) + ".";
        var leftArgument = call.Arguments[pair];
        var rightArgument = call.Arguments[pair + 1];
        var shared = call.SharedPermutations;
        var leftOperand = shared is null ? ArithmeticOperand(leftArgument) : null;
        var rightOperand = shared is null ? ArithmeticOperand(rightArgument) : null;
        var pointOperand = forecast ? ArithmeticOperand(call.Arguments[0]) : null;
        var compact = shared is not null || UsesPermutationBindings(leftOperand) || UsesPermutationBindings(rightOperand) || UsesPermutationBindings(pointOperand);
        var scope = new LetScope(prefix, call.HasArrayDepreciation, call.HasArrayDepreciation ? NextVariableBalanceBinding : compact ? NextPermutationBinding : null);
        var (left, right, shape) = shared is { } permutations ? BindPair(permutations) : BindSeparate();
        var point = forecast ? scope.Bind("point", TokenText(call.Arguments[0]), pointOperand) : null;
        var pairedSquares = IsPairedSquare(call.Name);
        string expression;
        if (call.HasArrayDepreciation)
        {
            var result = BindDepreciationPair(scope, call, (left, leftOperand), (right, rightOperand), point);
            expression = scope.Finish(call, result, CompactVariableBalanceBindings);
        }
        else
        {
            var statistic = pairedSquares ? SumSquares() : $"{call.Name}({left},{right})";
            if (point is not null)
            {
                statistic = $"IF(AND(IFERROR(ROWS({point}),1)=1,IFERROR(COLUMNS({point}),1)=1),FORECAST({point},{left},{right}),CHOOSE(0,0))";
            }
            // Calc returns #VALUE! for mismatched squares and computed permutation arrays.
            var mismatch = pairedSquares || shared is not null ? "FIND(\"x\",\"\")" : "NA()";
            expression = scope.Finish(call, $"IF({shape},{statistic},{mismatch})");
        }
        CheckNesting(expression, call.Name);
        arrayFormula = true;
        return expression;

        LetOperand? ArithmeticOperand((int Start, int End) argument)
        {
            var generated = GeneratedLetOperand(argument) ?? GeneratedLetArithmetic(argument);
            return generated is { } value && (call.HasArrayDepreciation || value.Program.Declarations.Any(IsArithmeticBinding)) ? value : null;
        }

        static bool UsesPermutationBindings(LetOperand? operand)
            => operand is { } value && value.Program.Declarations.Any(IsPermutationProductBinding);

        (string Left, string Right, string SameShape) BindPair(IReadOnlyList<PermutationArgument> permutations)
        {
            var pair = BindSharedPermutations(scope, permutations.Select(operand => operand.Value).ToArray(), keepMissingPositions: false);
            var a = pair[0];
            var b = pair[1];
            return (a.Value, b.Value, $"AND({a.Rows}={b.Rows},{a.Columns}={b.Columns})");
        }

        (string Left, string Right, string SameShape) BindSeparate()
        {
            var a = BindArgument("left", leftArgument, leftOperand);
            var b = BindArgument("right", rightArgument, rightOperand);
            // Some consumers reject scalar values in ROWS/COLUMNS.
            return (a, b, $"AND(IFERROR(ROWS({a}),1)=IFERROR(ROWS({b}),1),IFERROR(COLUMNS({a}),1)=IFERROR(COLUMNS({b}),1))");
        }

        string BindArgument(string name, (int Start, int End) argument, LetOperand? operand)
            => call.HasArrayDepreciation ? BindReductionOperand(scope, name, argument, operand)
                : scope.Bind(name, TokenText(argument), operand);

        string SumSquares()
        {
            // SUMXMY2 subtracts first, using ordinary array arithmetic coercion.
            if (call.Name == "SUMXMY2") { return $"SUMSQ({left}-{right})"; }
            // Calc skips a position when either value is blank or text. Multiplication
            // includes logicals and preserves errors in the positions that remain.
            var skip = MissingPair(left, right);
            var sign = call.Name == "SUMX2MY2" ? '-' : '+';
            return $"SUM(IF({skip},0,{left}*{left}{sign}{right}*{right}))";
        }
    }

    private string CompileTime(MappedCall call)
    {
        var (hours, minutes, seconds) = ThreeArguments(call);
        // ODF TIME is a duration, including fractional/negative and multiple-day fields.
        // Divide first to avoid overflow from finite inputs multiplied into seconds.
        return "((" + hours + ")/24+(" + minutes + ")/1440+(" + seconds + ")/86400)";
    }

    private (string First, string Second, string Third) ThreeArguments(MappedCall call)
    {
        RequireArguments(call, 3);
        return (Argument(call.Arguments[0]), Argument(call.Arguments[1]), Argument(call.Arguments[2]));
    }

    private void RequireArguments(MappedCall call, int count)
    {
        if (call.Arguments.Count != count || call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
    }

    private bool IsCompleteErrorClassifierArgument(int opening, ReadOnlySpan<char> remaining)
        => CompleteArgumentFrame(opening, remaining) is { Separators: 0, Mapped.Name: "ERROR.TYPE" };

    private bool IsQualifiedClassifierScalar((int Start, int End) argument)
        => IsQualifiedClassifierConstant(argument) || IsLiveAuthoredCell(argument);

    private bool IsQualifiedClassifierConstant((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return TrySignedNumericLiteral((start, end), out _) || IsLiteralOneDividedByZero(start, end)
            || end == start + 1 && !tokens[start].ContainsAbsentWorksheet
                && (IsError(tokens[start].Text) || (tokens[start].AuthoredLiteral ?? tokens[start].Text).StartsWith('"'))
            || end == start + 2 && tokens[start].Text is ("TRUE(" or "FALSE(" or "NA(") && tokens[start + 1].Text == ")";
    }

    private bool IsLiteralOneDividedByZero(int start, int end)
        => end == start + 3 && tokens[start + 1].Text == "/"
            && tokens[start].TryNumericLiteral(out var numerator) && numerator == 1
            && tokens[start + 2].TryNumericLiteral(out var denominator) && denominator == 0;

    private string? CompileNativeScalar(MappedCall call, int arity, string nativeName)
    {
        RequireArguments(call, arity);
        if (!ScalarArguments(call)) { return null; }
        if (nativeName == "_xlfn.IFNA" && InnermostMappedCall()?.Name == "ERROR.TYPE")
        {
            var (start, end) = Unwrap(call.Arguments[0]);
            // IFNA passes either illegal OFFSET result through to the classifier.
            if (end == start + 1 && tokens[start] is { OffsetReference: true,
                Text: InvalidReferenceArgumentFormula or InvalidIndexAreaFormula })
            { return tokens[start].Text; }
        }
        string expression;
        if (nativeName == "ERROR.TYPE")
        {
            var operand = Argument(call.Arguments[0]);
            // Calc's illegal-reference-argument error has no standard classification.
            if (operand is InvalidReferenceArgumentFormula or "COLUMN(" + InvalidReferenceArgument + ")" or InvalidIndexAreaFormula)
            { return "NA()"; }
            expression = $"ERROR.TYPE({operand})";
        }
        else { expression = NativeCall(nativeName, call.Arguments.Select(Argument)); }
        return nativeName != "_xlfn.IFNA" && InLetComposition() ? CompileComposedNative(call, nativeName, expression) : expression;
    }

    private string CompileReferencePredicate(MappedCall call)
    {
        RequireArguments(call, 1);
        if (LookupQuery(call) is { } lookup) { return lookup; }
        var argument = call.Arguments[0];
        if (call.HasOrdinaryIndex)
        {
            call.GeneratedLet = GeneratedLetOperand(argument)?.Program;
            return TokenText(argument);
        }
        // ISREF accepts value and error expressions while preserving their live operands.
        if (call.Name == "ISREF" || IsLiteralOperandError(argument) || IsValueExpression(argument))
        {
            call.OffsetArrayPredicate = authoredArray && call.Name == "ISREF" && IsCompleteOffset(argument);
            return "ISREF(" + TokenText(argument) + ")";
        }
        // OpenFormula does not propagate errors from this predicate. Excel can
        // signal an invalid argument when a reference-valued expression fails.
        var (start, end) = Unwrap(argument);
        var operand = TokenText((start, end));
        if (end == start + 1 && tokens[start].Text == ReferenceErrorFormula) { return "ISREF(" + operand + ")"; }
        if (end == start + 1 && tokens[start].PresenceStatus is { } status)
        {
            requiresSingleCellArray |= status.ArrayFormula;
            var program = status.Program with { Result = $"MOD({status.Program.Result},2)" };
            var test = RenderCombinedScope(program, call.PrefixLength + 4, call.Name);
            if (test is null) { Limit("ISFORMULA with conditional references exceeds the XLSX formula bounds."); }
            call.GeneratedLet = program with { Result = $"({program.Result}=1)" };
            return $"({test}=1)";
        }
        var atom = end == start + 1 && IsReferenceAtom(tokens[start]);
        // INDEX with zero positions keeps the operand's extent and gives Excel a
        // reference-capable argument even when the expression evaluates to a value.
        if (!atom && !operand.StartsWith("INDEX(", StringComparison.Ordinal)) { operand = $"INDEX({operand},0,0)"; }
        var expression = TestFormulaPresence(operand);
        CheckNesting(expression, call.Name);
        return expression;

        bool IsValueExpression((int Start, int End) operand)
        {
            var (first, last) = Unwrap(operand);
            if (last == first + 2 && tokens[first].Text == "NA(" && tokens[first + 1].Text == ")") { return true; }
            var depth = 0;
            for (var index = first; index < last; index++)
            {
                var text = tokens[index].Text;
                if (text.EndsWith('(')) { depth++; }
                else if (text == ")") { depth--; }
                else if (depth == 0 && text is "+" or "-" or "*" or "/" or "^" or "%" or "&" or "=" or "<>" or "<" or ">" or "<=" or ">=")
                { return true; }
            }
            return false;
        }
    }

    private static string TestFormulaPresence(string reference) => $"IFERROR(_xlfn.ISFORMULA({reference}),FALSE())";

    private string? CompileBranches(MappedCall call, bool projectedMathBranches, ReadOnlySpan<char> remaining,
        ref (ComposedSwitch? Candidate, bool Seen) composedSwitch,
        ref (MappedCall? Owner, (ComposedSwitch? Candidate, bool Seen) Sites) pendingMappedSwitch)
    {
        var ifs = call.Name == Ifs;
        var count = call.Arguments.Count;
        if (ifs ? count < 2 || count % 2 != 0 : count < 3) { Invalid(); }
        if (count > 254) { return UnsupportedReference("SWITCH exceeds the XLSX limit of 126 value/result pairs."); }
        var name = ifs ? "IFS" : "SWITCH";
        for (var index = 0; index < count; index++)
        {
            var argument = call.Arguments[index];
            if (argument.Start == argument.End && !(ifs && index % 2 == 0))
            { return UnsupportedReference(name + " with an omitted argument has no qualified mapping."); }
        }
        if (ifs && count == 6 && !InArrayCalculation() && Argument(call.Arguments[4]) == "TRUE()"
            && GeneratedLetOperand(call.Arguments[0]) is { Negative: false, Program.LiteralComparison.Operator: "=" } first
            && GeneratedLetOperand(call.Arguments[2]) is { Negative: false, Program.LiteralComparison.Operator: "=" } second
            && IsQualifiedClassifierConstant(call.Arguments[1]) && IsQualifiedClassifierConstant(call.Arguments[3])
            && IsQualifiedClassifierConstant(call.Arguments[5]))
        {
            var useOrdinal = !(IsNumericOrErrorResult(call.Arguments[1]) && IsNumericOrErrorResult(call.Arguments[3])
                && IsNumericOrErrorResult(call.Arguments[5]));
            if (ComposeIfsPredicates(call, first, second, useOrdinal) is { } combined) { return combined; }
        }
        if (ifs && CompileDirectCellIfs(call) is { } direct) { return direct; }
        if (!ifs && IsLiveAuthoredCell(call.Arguments[0]))
        {
            MappedCall? parent = null;
            var ordinary = !projectedMathBranches && IsOrdinaryNumericSwitch(call, out parent);
            if (projectedMathBranches || ordinary && IsStandaloneSwitch(call, remaining))
            {
                var formula = RenderTypedSwitch(call.Arguments.Select(Argument).ToArray());
                var enclosingGroups = projectedMathBranches ? 0 : frames.Count - 1;
                if (formula.Length <= MaxFormulaLength - call.PrefixLength - enclosingGroups && FitsNesting(formula))
                { return formula; }
            }
            else if (ordinary && (parent is null || !composedSwitch.Seen))
            {
                // A native call keeps its own text token until an enclosing renderer
                // consumes it. Retain the same string instance as the site identity.
                if (parent is not null) { pendingMappedSwitch.Owner = parent; }
                ref var sites = ref (parent is null ? ref composedSwitch : ref pendingMappedSwitch.Sites);
                if (!sites.Seen)
                {
                    var arguments = call.Arguments.Select(Argument).ToArray();
                    var native = FutureCall("SWITCH", arguments);
                    sites = (new(native, 0, native.Length, arguments), true);
                    return native;
                }
                sites.Candidate = null;
            }
        }
        // Calc treats an omitted IFS condition as false.
        return FutureCall(name, call.Arguments.Select(argument => argument.Start == argument.End ? "0=1" : Argument(argument)));
    }

    private bool IsStandaloneSwitch(MappedCall call, ReadOnlySpan<char> remaining)
        => functions == 0 && call.Opening == frames.Count - 1 && remaining.IndexOfAnyExcept(") \t\r\n") < 0;

    private bool IsOrdinaryNumericSwitch(MappedCall call, out MappedCall? parent)
    {
        parent = null;
        if (namedDefinition || validationRange || validationScalar || InArrayCalculation()) { return false; }
        foreach (var frame in frames)
        {
            if (frame.Mapped is not { } mapped) { continue; }
            if (parent is not null || mapped is not ({ Name: "IF", Arguments.Count: 1 or 2 }
                    or { Name: "POWER", Arguments.Count: 0 or 1 })) { return false; }
            parent = mapped;
        }
        return HasNumericSwitchKeys(call) && (parent is null || call.Arguments.Skip(1).All(IsScalarTest));
    }

    private bool HasNumericSwitchKeys(MappedCall call)
    {
        for (var key = 1; key + 1 < call.Arguments.Count; key += 2)
        {
            if (!TrySignedNumericLiteral(call.Arguments[key], out _)) { return false; }
        }
        return true;
    }

    private static string RenderTypedSwitch(string[] arguments)
    {
        var cell = arguments[0];
        arguments[0] = $"IF(ISBLANK({cell}),\"\",IF(ISLOGICAL({cell}),--{cell},{cell}))";
        // Calc compares a text selector with the locale's rendering of each numeric key.
        // Keep native SWITCH for first-match order and lazy result selection.
        for (var key = 1; key + 1 < arguments.Length; key += 2)
        {
            var number = arguments[key];
            arguments[key] = $"IF(ISTEXT({cell}),({number})&\"\",{number})";
        }
        return FutureCall("SWITCH", arguments);
    }

    private string? CompileDirectCellIfs(MappedCall call)
    {
        var count = call.Arguments.Count;
        if (count is not (2 or 4 or 6) || InArrayCalculation()) { return null; }
        var cellConditionsEnd = count == 2 ? count : count - 2;
        if (count > 2 && Argument(call.Arguments[^2]) != "TRUE()") { return null; }
        var arguments = new string[count];
        for (var index = 0; index < count; index += 2)
        {
            var condition = call.Arguments[index];
            var result = call.Arguments[index + 1];
            var direct = index < cellConditionsEnd;
            if (direct && !IsLiveAuthoredCell(condition) || !IsQualifiedClassifierConstant(result)) { return null; }
            arguments[index] = direct ? CoerceIfsPredicate(Argument(condition)) : "TRUE()";
            arguments[index + 1] = Argument(result);
        }
        var formula = FutureCall("IFS", arguments);
        return call.PrefixLength + formula.Length <= MaxFormulaLength && FitsNesting(formula) ? formula : null;
    }

    private static string CoerceIfsPredicate(string cell)
    {
        // Preserve the predicate's numeric/logical values, blanks and errors.
        // Keep the text conversion inside the condition so native IFS retains selection and result types.
        var text = $"TRIM({cell})";
        return $"IF(ISTEXT({cell}),IF({text}=\"\",#VALUE!,{CoerceCalcScalarText(text)}),{cell})";
    }

    private bool IsNumericOrErrorResult((int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        return TrySignedNumericLiteral((start, end), out _) || IsLiteralOneDividedByZero(start, end)
            || end == start + 1 && !tokens[start].ContainsAbsentWorksheet && IsError(tokens[start].Text)
            || end == start + 2 && tokens[start].Text == "NA(" && tokens[start + 1].Text == ")";
    }

    private const string TextJoinLengthDiagnostic =
        "Preserving Calc TEXTJOIN payloads exceeds the XLSX 8192-character bound. Lossy conversion retains native TEXTJOIN.";

    private readonly record struct TextJoinBranch(string Carrier, string Replacement, bool Array);

    // A native reference predicate keeps the selector scalar even on a CSE cell.
    private bool IsWorksheetTextJoinSelector()
        => tokens.Count >= 5 && tokens[0].Text == "IF("
            && tokens[1].Text is ("ISBLANK(" or "ISERROR(" or "ISNA(")
            && IsLiveAuthoredCell((2, 3)) && tokens[2].Text.AsSpan().IndexOfAny('!', ':') < 0
            && tokens[3].Text == ")" && tokens[4].Text == ",";

    private bool IsWorksheetTextJoinArm(int opening)
    {
        if (frames.Count != 2 || frames[1] is not { Opening: 0 } parent
            || parent.Start != opening || !IsCalcWorksheetFormula())
        { return false; }

        return tokens[0].Text is "IFERROR(" or "IFNA("
            ? parent.Separators is 0 or 1
            : parent.Separators is 1 or 2 && IsWorksheetTextJoinSelector();
    }

    private string? CompileTextJoinConditional(Frame frame, ReadOnlySpan<char> remaining,
        TextJoinBranch? first, TextJoinBranch? second)
    {
        if (first is null && second is null || frame.Opening != 0 || !remaining.TrimStart().IsEmpty)
        { return null; }

        // Match complete arms by token identity before adding single-cell array metadata.
        string conditional;
        if (tokens[0].Text == "IF(")
        {
            if (frame is not { Separators: 2, Start: 7 } || tokens.Count != 8 || !IsWorksheetTextJoinSelector()
                || ReadArm(tokens[5], first) is not { } yes || ReadArm(tokens[7], second) is not { } no)
            { return null; }
            conditional = NativeCall("IF", [TokenText((1, 4)), yes, no]);
        }
        else
        {
            if (tokens[0].Text is not ("IFERROR(" or "IFNA(")
                || frame is not { Separators: 1, Start: 3 } || tokens.Count != 4
                || first is not { } primary || !ReferenceEquals(tokens[1].Text, primary.Carrier))
            { return null; }
            if (ReadArm(tokens[3], second) is not { } fallback)
            {
                if (IsLiveAuthoredCell((3, 4)) && tokens[3].Text.AsSpan().IndexOfAny('!', ':') < 0)
                {
                    context.Unsupported("The XLSX TEXTJOIN error handler can return a different type from Calc after reference deletion and reopening when the fallback is a live cell. Lossy conversion retains the native formula.");
                }
                return null;
            }
            var name = tokens[0].Text == "IFERROR(" ? "IFERROR" : "_xlfn.IFNA";
            conditional = NativeCall(name, [primary.Replacement, fallback]);
        }

        if (conditional.Length > MaxFormulaLength)
        {
            context.Unsupported(TextJoinLengthDiagnostic);
            return null;
        }
        CheckNesting(conditional, "TEXTJOIN");
        requiresSingleCellArray |= first is { Array: true } || second is { Array: true };
        return conditional;

        static string? ReadArm(Token token, TextJoinBranch? branch)
            => branch is { } join && ReferenceEquals(token.Text, join.Carrier) ? join.Replacement
                : token.Text.StartsWith('"') ? token.Text : null;
    }

    private string? CompileTextJoin(MappedCall call, bool wholeCell, bool conditionalArm,
        out (string Text, bool Array)? conditional)
    {
        conditional = null;
        if (call.Arguments.Count < 3 || call.Arguments.Any(argument => argument.Start == argument.End)) { Invalid(); }
        if (call.Arguments.Count > 254)
        { return UnsupportedReference("TEXTJOIN exceeds the XLSX limit of 252 text arguments."); }
        if (!ScalarArgument(call, call.Arguments[1])) { return null; }
        if (!CheckSingleWorksheetAreas(call, "TEXTJOIN")) { return null; }
        if ((wholeCell || conditionalArm) && calcProducer && !authoredArray && !namedDefinition && !validationRange && !validationScalar
            && TextLiteral(call.Arguments[0]) && NumericLogicalLiteral(call.Arguments[1].Start, call.Arguments[1].End) is not null)
        {
            if (CalcPayloads(out var singleCellArray, out var multipleFields) is { } qualified)
            {
                var normalized = FutureCall("TEXTJOIN", qualified);
                if (conditionalArm)
                { conditional = (normalized, singleCellArray); }
                else if (multipleFields && normalized.Length > MaxFormulaLength)
                { context.Unsupported(TextJoinLengthDiagnostic); }
                else
                {
                    CheckNesting(normalized, "TEXTJOIN");
                    // An ordinary cell formula causes Excel to intersect the range
                    // inside IF. The join still returns one text value in array mode.
                    requiresSingleCellArray |= singleCellArray;
                    return normalized;
                }
            }
        }

        var expression = FutureCall("TEXTJOIN", call.Arguments.Select(Argument));
        return CompileComposedNative(call, "_xlfn.TEXTJOIN", expression);

        string[]? CalcPayloads(out bool singleCellArray, out bool multipleFields)
        {
            singleCellArray = false;
            multipleFields = false;
            var operands = new string[call.Arguments.Count];
            operands[0] = Argument(call.Arguments[0]);
            operands[1] = Argument(call.Arguments[1]);
            var firstField = -1;
            for (var index = 2; index < operands.Length; index++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var argument = call.Arguments[index];
                var (start, end) = argument;
                if (NumericLogicalLiteral(start, end) is { } logical) { operands[index] = logical; }
                else if (TextLiteral(argument) || TrySignedNumericLiteral(argument, out _))
                { operands[index] = Argument(argument); }
                else if (end == start + 1)
                {
                    var token = tokens[start];
                    if (IsOrderedLocalRectangle(token))
                    { singleCellArray = true; }
                    else if (!(token is { ExplicitRange: false, Area.First.Sheet: null } && IsLiveAuthoredCell(argument)))
                    { return null; }

                    if (firstField < 0)
                    {
                        firstField = index;
                        operands[index] = token.Text;
                    }
                    else
                    {
                        multipleFields = true;
                        operands[index] = NormalizeLivePayload(token.Text);
                    }
                }
                else { return null; }
            }
            if (firstField >= 0)
            {
                var reference = operands[firstField];
                operands[firstField] = multipleFields || conditionalArm ? NormalizeLivePayload(reference) : NormalizePayload(reference);
            }
            else if (conditionalArm) { return null; }
            return operands;
        }

        static bool IsOrderedLocalRectangle(Token token)
            => token is { AuthoredReference: true, ContainsAbsentWorksheet: false, Area: { } area }
                && area.First is { Shape: 0, Sheet: null } && area.Last is { Shape: 0, Sheet: null }
                && area.Last.Row >= area.First.Row && area.Last.Column >= area.First.Column
                && (area.Last.Row > area.First.Row || area.Last.Column > area.First.Column);

        // Logical fields use Calc's 1/0 spelling. Keep physical blanks empty
        // in either skip-empty mode and preserve errors in their original field order.
        static string NormalizePayload(string reference)
            => NumericLogicals(reference, $"IF(ISBLANK({reference}),\"\",{reference})");

        // A deleted field must stay a reference error when Calc reopens the XLSX.
        static string NormalizeLivePayload(string reference)
            => $"IF(IFERROR(ISREF({reference}),FALSE()),{NormalizePayload(reference)},{ReferenceErrorFormula})";

        bool TextLiteral((int Start, int End) argument)
            => argument.End == argument.Start + 1 && tokens[argument.Start].Text.StartsWith('"');
    }

    private string? CompileConcat(MappedCall call)
    {
        const int NativeArguments = 253;
        if (!CheckSingleWorksheetAreas(call, "CONCAT")) { return null; }
        var arguments = call.Arguments.Select(argument => argument.Start == argument.End ? "\"\"" : Argument(argument)).ToArray();
        var expression = Render(arguments);
        if (arguments.Length > NativeArguments) { CheckNesting(expression, "CONCAT"); }
        return CompileComposedNative(call, "_xlfn.CONCAT", expression, Render, omitted: "\"\"");

        static string Render(string[] values)
        {
            if (values.Length <= NativeArguments) { return FutureCall("CONCAT", values); }
            // Group the initial operands to retain their order under the native arity limit.
            var prefix = values.Length - NativeArguments + 1;
            return FutureCall("CONCAT", values.Skip(prefix).Prepend(FutureCall("CONCAT", values.Take(prefix))));
        }
    }

    private string CompileConcatenate(MappedCall call)
    {
        List<LetDeclaration> declarations = [];
        var arguments = new string[call.Arguments.Count];
        for (var index = 0; index < arguments.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var argument = call.Arguments[index];
            if (GeneratedLetOperand(argument) is { } operand)
            {
                declarations.AddRange(operand.Program.Declarations);
                arguments[index] = operand.Result;
            }
            else { arguments[index] = TokenText(argument); }
        }

        var result = NativeCall(Concatenate, arguments);
        if (declarations.Count == 0) { return result; }
        // A single scope lets Calc import multiple generated arguments. Keep
        // native CONCATENATE for the ordering and coercion of the operands.
        var program = new LetProgram(declarations, result);
        if (RenderCombinedScope(program, call.PrefixLength, call.Name) is { } combined)
        {
            call.GeneratedLet = program;
            return combined;
        }
        return TokenText((call.Opening, tokens.Count)) + ")";
    }

    private bool CheckSingleWorksheetAreas(MappedCall call, string name)
    {
        foreach (var argument in call.Arguments)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var (start, end) = Unwrap(argument);
            if (end == start + 1 && tokens[start].Area is { } area && !SameWorksheet(area))
            {
                context.Unsupported(name + " has no qualified mapping for an area spanning multiple worksheets.");
                return false;
            }
        }
        return true;
    }

    private string? CompileIndirect(MappedCall call)
    {
        if (call.Arguments.Count is < 1 or > 2)
        { Invalid(); return null; }
        var address = Argument(call.Arguments[0]);
        if (address.Length == 0) { Invalid(); return null; }
        if (!ScalarArguments(call)) { return null; }
        var selector = call.Arguments.Count == 2 ? Argument(call.Arguments[1]) : "";
        if (StringReferences != StringReferenceSyntax.ExcelR1C1 && call.Arguments.Count == 1)
        { return NativeCall(call.Name, [address]); }

        // Calc's Excel R1C1 mode evaluates a present selector but always uses R1C1.
        // Keep the selector's errors live without changing the target workbook's default syntax.
        if (selector.Length == 0) { selector = "FALSE()"; }
        else if (StringReferences == StringReferenceSyntax.ExcelR1C1)
        { selector = NativeCall("IF", [selector, "FALSE()", "FALSE()"]); }
        var expression = NativeCall(call.Name, [address, selector]);
        CheckNesting(expression, call.Name);
        return expression;
    }

    private static string FutureCall(string name, IEnumerable<string> arguments) => NativeCall("_xlfn." + name, arguments);

    private static string NativeCall(string name, IEnumerable<string> arguments) => name + "(" + string.Join(',', arguments) + ")";

    private bool ScalarArguments(MappedCall call)
    {
        foreach (var argument in call.Arguments)
        {
            if (!ScalarArgument(call, argument)) { return false; }
        }
        return true;
    }

    private bool ScalarArgument(MappedCall call, (int Start, int End) argument)
    {
        var (start, end) = Unwrap(argument);
        if (end == start + 1 && tokens[start].Area is { } area && !IsSingleCell(area))
        { UnsupportedReference(call.Name + " arguments require scalar values; explicit area arguments have no qualified mapping."); return false; }
        return true;
    }

    private static bool IsSingleCell(FormulaArea area) => IsSingleCell(area.First, area.Last);

    private static bool IsSingleCell(ReferenceEnd first, ReferenceEnd last)
        => first.Shape == 0 && last.Shape == 0 && first.Row == last.Row && first.Column == last.Column
            && string.Equals(first.Sheet, last.Sheet, StringComparison.OrdinalIgnoreCase);

    private void CheckNesting(string expression, string name)
        => CheckNesting(expression, name, functions);

    internal void CheckNesting(string expression, string name, int outerDepth)
    {
        if (!FitsNesting(expression, outerDepth)) { Limit("A translated " + name + " formula exceeds the XLSX 64-function nesting bound."); }
    }

    private bool FitsNesting(string expression)
        => FitsNesting(expression, functions);

    private bool FitsNesting(string expression, int nested)
    {
        List<bool> groups = [];
        for (var index = 0; index < expression.Length;)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var c = expression[index];
            if (c is '"' or '\'')
            {
                SkipQuoted(expression, ref index);
                continue;
            }
            if (c == '(')
            {
                var function = index > 0 && (char.IsAsciiLetterOrDigit(expression[index - 1]) || expression[index - 1] is '_' or '.');
                groups.Add(function);
                if (function && ++nested > 64) { return false; }
            }
            else if (c == ')')
            {
                if (groups.Count == 0) { throw new InvalidOperationException("Unbalanced generated formula expression."); }
                if (groups[^1]) { nested--; } groups.RemoveAt(groups.Count - 1);
            }
            index++;
        }
        if (groups.Count != 0) { throw new InvalidOperationException("Unbalanced generated formula expression."); }
        return true;
    }

    private static string NumericPredicate(string range, string value, string comparison)
        => $"IFERROR({NumericComparisonPredicate(range, value, comparison)},0)";

    private static string NumericComparisonPredicate(string range, string value, string comparison)
        => $"({NumericCriteriaKey(range)})*({range}*1{comparison}({value}))";

    private static string NumericCriteriaKey(string range) => $"(ISNUMBER({range})+ISLOGICAL({range}))>0";

    private static string TextPredicate(string range, string value)
    {
        var quoted = "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        return "IFERROR(ISTEXT(" + range + ")*(" + range + "=" + quoted + "),0)";
    }
}
